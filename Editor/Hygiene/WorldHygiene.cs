using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using OTTLabs.Editor.MCP;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace OTTLabs.Editor.World
{
    /// <summary>
    /// What a scene carries into a build for nothing, and what it lacks. A subtree is tagged EditorOnly only when it
    /// is provably bake or editor time only: every component in it is an editor-time one, it holds at least one of
    /// them, nothing that stays in the build references anything in it, and no Animator or Animation stands over it
    /// (a clip binds by path, not by reference). Beside that: the objects tools left behind outside the scene's
    /// hierarchy, and the meshes that lack a channel their shader reads.
    /// </summary>
    internal static class WorldHygiene
    {
        private const string Tag = "EditorOnly";

        private sealed class Rules
        {
            public HashSet<string> types;
            public HashSet<string> ignoredReferrers;
            public string[] namespaces;
            public List<Transform> keep;

            public bool IsEditorComponent(Component c)
            {
                if (c == null) return true;                 // a missing script: nothing to keep
                if (c is Transform) return true;
                Type type = c.GetType();
                if (types.Contains(type.Name)) return true;
                string ns = type.Namespace ?? "";
                foreach (string n in namespaces) if (n.Length > 0 && ns.Contains(n)) return true;
                if (c is Light light) return light.lightmapBakeType == LightmapBakeType.Baked;
                // A renderer that is switched off draws nothing; whatever would switch it on references it, and the
                // references are what keeps an object. Its mesh filter goes with it.
                if (c is Renderer r) return !r.enabled;
                if (c is MeshFilter) { var mr = c.GetComponent<Renderer>(); return mr == null || !mr.enabled; }
                return false;
            }

            // a component whose references say what must stay in the build
            public bool Refers(Component c) => c != null && !IsEditorComponent(c) && !ignoredReferrers.Contains(c.GetType().Name);

            public bool HasRealEditorComponent(GameObject go)
            {
                foreach (Component c in go.GetComponents<Component>())
                    if (c != null && !(c is Transform) && IsEditorComponent(c)) return true;
                return false;
            }

            public bool Kept(GameObject go)
            {
                foreach (Transform k in keep) if (go.transform == k || go.transform.IsChildOf(k)) return true;
                return false;
            }
        }

        private static Rules RulesOf(WorldHygieneSettings s)
        {
            var rules = new Rules
            {
                types = new HashSet<string>(s.editorTypes ?? new string[0]),
                ignoredReferrers = new HashSet<string>(s.ignoredReferrers ?? new string[0]),
                namespaces = s.editorNamespaces ?? new string[0],
                keep = new List<Transform>(),
            };
            foreach (string path in s.keep ?? new string[0])
            {
                GameObject go = string.IsNullOrEmpty(path) ? null : MCPValueConverter.FindSceneObject(path);
                if (go != null) rules.keep.Add(go.transform);
            }
            return rules;
        }

        private static List<GameObject> All()
        {
            var list = new List<GameObject>();
            foreach (GameObject root in SceneManager.GetActiveScene().GetRootGameObjects())
                foreach (Transform t in root.GetComponentsInChildren<Transform>(true)) list.Add(t.gameObject);
            return list;
        }

        private static GameObject ObjectOf(Object o) => o is GameObject g ? g : o is Component k && k != null ? k.gameObject : null;

        // Every object that a component which stays in the build references. A component's reference to its own
        // object does not count.
        private static HashSet<GameObject> Referenced(List<GameObject> all, Rules rules, out int scanned)
        {
            var set = new HashSet<GameObject>();
            scanned = 0;
            for (int i = 0; i < all.Count; i++)
            {
                if ((i & 0xff) == 0) WorldProgress.Report("who references whom: " + i + " of " + all.Count + " objects", 0.8f * i / all.Count);
                GameObject go = all[i];
                foreach (Component c in go.GetComponents<Component>())
                {
                    if (!rules.Refers(c)) continue;
                    scanned++;
                    SerializedProperty it = new SerializedObject(c).GetIterator();
                    while (it.Next(true))
                    {
                        if (it.propertyType != SerializedPropertyType.ObjectReference) continue;
                        GameObject g = ObjectOf(it.objectReferenceValue);
                        if (g != null && g != go) set.Add(g);
                    }
                }
            }
            return set;
        }

        private static bool Animated(GameObject go) =>
            go.GetComponentInParent<Animator>(true) != null || go.GetComponentInParent<Animation>(true) != null;

        private static bool Taggable(GameObject go, HashSet<GameObject> refd, Rules rules, Dictionary<GameObject, (bool ok, bool real)> memo, out bool hasReal)
        {
            if (memo.TryGetValue(go, out (bool ok, bool real) known)) { hasReal = known.real; return known.ok; }
            bool ok = !refd.Contains(go) && !rules.Kept(go) && !Animated(go) && go.GetComponents<Component>().All(rules.IsEditorComponent);
            bool real = rules.HasRealEditorComponent(go);
            if (ok)
                foreach (Transform child in go.transform)
                {
                    if (!Taggable(child.gameObject, refd, rules, memo, out bool childReal)) { ok = false; break; }
                    real |= childReal;
                }
            ok &= real;
            memo[go] = (ok, real);
            hasReal = real;
            return ok;
        }

        private static bool IsTracePoint(GameObject go, WorldHygieneSettings s)
        {
            if (string.IsNullOrEmpty(s.tracePointMark) || go.activeSelf || !go.name.Contains(s.tracePointMark) || go.transform.childCount != 0) return false;
            if (go.GetComponents<Component>().Length != 1 || go.transform.parent == null) return false;
            return go.transform.parent.GetComponents<Component>().Any(c => c != null && c.GetType().Name == s.tracePointOwner);
        }

        private static string Types(GameObject go, int most)
        {
            return string.Join(", ", go.GetComponentsInChildren<Component>(true).Where(c => c != null && !(c is Transform)).Select(c => c.GetType().Name)
                .GroupBy(n => n).OrderByDescending(g => g.Count()).Take(most).Select(g => g.Key + (g.Count() > 1 ? " x" + g.Count() : "")));
        }

        // world/hygiene_editoronly
        public static string EditorOnly(WorldHygieneSettings s, bool write, int list)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return MCPEnvelope.Error("Not in play mode", McpReason.InvalidParams, false);
            Regex flag;
            try { flag = string.IsNullOrEmpty(s.flagNames) ? null : new Regex(s.flagNames, RegexOptions.IgnoreCase); }
            catch (ArgumentException e) { return MCPEnvelope.Error("flagNames is no regular expression: " + e.Message, McpReason.InvalidParams, false); }
            Rules rules = RulesOf(s);
            List<GameObject> all = All();
            HashSet<GameObject> refd = Referenced(all, rules, out int scanned);
            var memo = new Dictionary<GameObject, (bool ok, bool real)>();
            WorldProgress.Report("what is bake time only", 0.85f);

            var tops = new List<GameObject>();
            foreach (GameObject go in all)
            {
                if (!Taggable(go, refd, rules, memo, out _)) continue;
                Transform parent = go.transform.parent;
                if (parent == null || !Taggable(parent.gameObject, refd, rules, memo, out _)) tops.Add(go);
            }
            var topSet = new HashSet<GameObject>(tops);
            bool UnderTop(GameObject go)
            {
                for (Transform t = go.transform; t != null; t = t.parent) if (topSet.Contains(t.gameObject)) return true;
                return false;
            }

            var tracePoints = new List<GameObject>();
            foreach (GameObject go in all)
                if (IsTracePoint(go, s) && !refd.Contains(go) && !rules.Kept(go) && !UnderTop(go)) tracePoints.Add(go);
            var leftovers = new List<(GameObject go, string why)>();
            var leftoverNotes = new JArray();
            foreach (string path in s.leftovers ?? new string[0])
            {
                GameObject go = string.IsNullOrEmpty(path) ? null : MCPValueConverter.FindSceneObject(path);
                string why = go == null ? "not in the scene" : go.activeSelf ? "active: not tagged" : Animated(go) ? "under an Animator: not tagged"
                    : go.GetComponentsInChildren<Transform>(true).Any(t => refd.Contains(t.gameObject)) ? "referenced: not tagged" : null;
                if (why == null)
                {
                    var mf = go.GetComponent<MeshFilter>();
                    leftovers.Add((go, "inactive leftover" + (mf != null && mf.sharedMesh != null ? ", mesh " + mf.sharedMesh.name + " of " + mf.sharedMesh.vertexCount + " corners" : "")));
                }
                else leftoverNotes.Add(path + ": " + why);
            }

            int changes = 0, objects = 0, alreadyTops = 0;
            var topList = new JArray();
            foreach (GameObject go in tops.OrderBy(g => g.CompareTag(Tag)).ThenBy(g => WorldSolids.PathOf(g.transform), StringComparer.Ordinal))
            {
                bool already = go.CompareTag(Tag);
                int inside = go.GetComponentsInChildren<Transform>(true).Length;
                if (!already) { changes++; objects += inside; } else alreadyTops++;
                if (topList.Count < list)
                    topList.Add(new JObject { ["path"] = WorldSolids.PathOf(go.transform), ["objects"] = inside, ["already"] = already, ["holds"] = Types(go, 6) });
                if (write && !already) { go.tag = Tag; EditorUtility.SetDirty(go); }
            }
            int traceNew = 0;
            foreach (GameObject go in tracePoints)
            {
                if (go.CompareTag(Tag)) continue;
                traceNew++; changes++; objects++;
                if (write) { go.tag = Tag; EditorUtility.SetDirty(go); }
            }
            var leftoverList = new JArray();
            foreach ((GameObject go, string why) in leftovers)
            {
                bool already = go.CompareTag(Tag);
                leftoverList.Add(new JObject { ["path"] = WorldSolids.PathOf(go.transform), ["already"] = already, ["why"] = why });
                if (already) continue;
                changes++; objects += go.GetComponentsInChildren<Transform>(true).Length;
                if (write) { go.tag = Tag; EditorUtility.SetDirty(go); }
            }
            if (write && changes > 0) EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());

            // what is tagged, by the first two names of its path
            var tagged = new SortedDictionary<string, int>(StringComparer.Ordinal);
            int taggedAll = 0;
            foreach (GameObject go in all)
            {
                if (!go.CompareTag(Tag)) continue;
                taggedAll++;
                string[] parts = WorldSolids.PathOf(go.transform).Split('/');
                string group = parts.Length > 1 ? parts[0] + "/" + parts[1] : parts[0];
                tagged[group] = tagged.TryGetValue(group, out int n) ? n + 1 : 1;
            }
            var flagged = new JArray();
            int flaggedAll = 0;
            if (flag != null)
                foreach (GameObject go in all)
                {
                    if (!flag.IsMatch(go.name) || Taggable(go, refd, rules, memo, out _) || UnderTop(go) || go.CompareTag(Tag)) continue;
                    flaggedAll++;
                    if (flagged.Count >= list) continue;
                    List<string> keeps = go.GetComponents<Component>().Where(c => c != null && !rules.IsEditorComponent(c)).Select(c => c.GetType().Name).ToList();
                    string why = refd.Contains(go) ? "referenced" : rules.Kept(go) ? "kept by the settings" : keeps.Count > 0 ? "has " + string.Join(", ", keeps) : "a child is needed, or it holds no editor-time component";
                    flagged.Add(new JObject { ["path"] = WorldSolids.PathOf(go.transform), ["inactive"] = !go.activeInHierarchy, ["why"] = why });
                }

            return MCPJson.Ok(new JObject
            {
                ["written"] = write && changes > 0,
                ["identical"] = changes == 0,
                ["changes"] = changes,
                ["objectsInThem"] = objects,
                ["componentsScanned"] = scanned,
                ["referencedObjects"] = refd.Count,
                ["subtrees"] = tops.Count,
                ["subtreesAlready"] = alreadyTops,
                ["tracePoints"] = tracePoints.Count,
                ["tracePointsNew"] = traceNew,
                ["leftovers"] = leftoverList,
                ["leftoverNotes"] = leftoverNotes,
                ["tagged"] = taggedAll,
                ["taggedBy"] = JObject.FromObject(tagged),
                ["top"] = topList,
                ["nameFlagged"] = flaggedAll,
                ["flagged"] = flagged,
                ["text"] = (changes == 0 ? "nothing to tag" : changes + (write ? " tagged EditorOnly" : " could be tagged EditorOnly") + " (" + objects + " objects in them)") + ": "
                    + tops.Count + " subtrees are bake or editor time only, " + tracePoints.Count + " trace points, " + leftovers.Count + " leftovers; " + taggedAll + " objects carry the tag"
                    + (write && changes > 0 ? " now" : ""),
            });
        }

        // world/hygiene_referrers: which components that stay in the build reference an object or anything under it
        public static string Referrers(WorldHygieneSettings s, string path, int list)
        {
            GameObject target = string.IsNullOrEmpty(path) ? null : MCPValueConverter.FindSceneObject(path);
            if (target == null) return MCPEnvelope.Error("No object " + path, McpReason.NotFound, false);
            Rules rules = RulesOf(s);
            var inside = new HashSet<GameObject>(target.GetComponentsInChildren<Transform>(true).Select(t => t.gameObject));
            var found = new JArray();
            int count = 0;
            List<GameObject> all = All();
            for (int i = 0; i < all.Count; i++)
            {
                if ((i & 0xff) == 0) WorldProgress.Report(i + " of " + all.Count + " objects", (float)i / all.Count);
                GameObject go = all[i];
                if (inside.Contains(go)) continue;
                foreach (Component c in go.GetComponents<Component>())
                {
                    if (!rules.Refers(c)) continue;
                    SerializedProperty it = new SerializedObject(c).GetIterator();
                    while (it.Next(true))
                    {
                        if (it.propertyType != SerializedPropertyType.ObjectReference) continue;
                        GameObject g = ObjectOf(it.objectReferenceValue);
                        if (g == null || !inside.Contains(g)) continue;
                        count++;
                        if (found.Count < list)
                            found.Add(new JObject { ["referrer"] = WorldSolids.PathOf(go.transform), ["component"] = c.GetType().Name, ["property"] = it.propertyPath, ["to"] = WorldSolids.PathOf(g.transform) });
                    }
                }
            }
            return MCPJson.Ok(new JObject
            {
                ["object"] = path, ["objects"] = inside.Count, ["references"] = count, ["referrers"] = found,
                ["text"] = count == 0 ? "nothing that stays in the build references " + path : count + " references into " + path,
            });
        }

        // world/hygiene_inactive: the topmost inactive subtrees that nothing outside them references
        public static string Inactive(WorldHygieneSettings s, int list)
        {
            Rules rules = RulesOf(s);
            List<GameObject> all = All();
            // who references whom, once: the referring object beside the one referred to
            var into = new Dictionary<GameObject, List<GameObject>>();
            for (int i = 0; i < all.Count; i++)
            {
                if ((i & 0xff) == 0) WorldProgress.Report("who references whom: " + i + " of " + all.Count + " objects", 0.9f * i / all.Count);
                GameObject go = all[i];
                foreach (Component c in go.GetComponents<Component>())
                {
                    if (!rules.Refers(c)) continue;
                    SerializedProperty it = new SerializedObject(c).GetIterator();
                    while (it.Next(true))
                    {
                        if (it.propertyType != SerializedPropertyType.ObjectReference) continue;
                        GameObject g = ObjectOf(it.objectReferenceValue);
                        if (g == null || g == go) continue;
                        if (!into.TryGetValue(g, out List<GameObject> from)) into[g] = from = new List<GameObject>();
                        from.Add(go);
                    }
                }
            }
            var found = new JArray();
            int count = 0, objects = 0;
            foreach (GameObject go in all)
            {
                if (go.activeSelf || (go.transform.parent != null && !go.transform.parent.gameObject.activeInHierarchy)) continue;
                var inside = new HashSet<GameObject>(go.GetComponentsInChildren<Transform>(true).Select(t => t.gameObject));
                bool fromOutside = false;
                foreach (GameObject member in inside)
                {
                    if (!into.TryGetValue(member, out List<GameObject> from)) continue;
                    if (from.Any(f => !inside.Contains(f))) { fromOutside = true; break; }
                }
                if (fromOutside) continue;
                count++;
                objects += inside.Count;
                if (found.Count < list)
                    found.Add(new JObject { ["path"] = WorldSolids.PathOf(go.transform), ["objects"] = inside.Count, ["editorOnly"] = go.CompareTag(Tag), ["holds"] = Types(go, 8) });
            }
            return MCPJson.Ok(new JObject
            {
                ["subtrees"] = count, ["objects"] = objects, ["inactive"] = found,
                ["text"] = count == 0 ? "no inactive subtree that nothing references" : count + " inactive subtrees that nothing outside them references (" + objects + " objects): a list to look at, not to tag blindly",
            });
        }

        // world/hygiene_leftovers: objects outside the scene's hierarchy or hidden in it, as tools leave them behind
        public static string Leftovers(JArray remove, bool write)
        {
            var names = new HashSet<string>((remove ?? new JArray()).Select(t => t.ToString()));
            var found = new JArray();
            var removed = new JArray();
            foreach (GameObject go in Resources.FindObjectsOfTypeAll<GameObject>().OrderBy(g => g.name, StringComparer.Ordinal))
            {
                if (go == null || go.transform.parent != null || EditorUtility.IsPersistent(go)) continue;
                bool noScene = !go.scene.IsValid();
                if (!noScene && go.hideFlags == HideFlags.None) continue;
                var components = new List<string>();
                foreach (Component c in go.GetComponents<Component>()) components.Add(c == null ? "Missing" : c.GetType().Name);
                bool goes = names.Contains(go.name);
                var row = new JObject
                {
                    ["name"] = go.name, ["scene"] = noScene ? null : go.scene.name, ["hideFlags"] = go.hideFlags.ToString(), ["active"] = go.activeSelf,
                    ["objects"] = go.GetComponentsInChildren<Transform>(true).Length, ["components"] = string.Join(", ", components),
                };
                if (goes && write)
                {
                    removed.Add(go.name);
                    go.hideFlags = HideFlags.None;
                    Object.DestroyImmediate(go);
                    continue;
                }
                if (goes) row["wouldRemove"] = true;
                found.Add(row);
            }
            return MCPJson.Ok(new JObject
            {
                ["written"] = removed.Count > 0, ["found"] = found.Count, ["removed"] = removed, ["objects"] = found,
                ["text"] = found.Count + " root objects outside the scene's hierarchy or hidden in it" + (removed.Count > 0 ? "; " + removed.Count + " removed" : ""),
            });
        }

        private static bool Matches(string rule, string shader) =>
            rule.EndsWith("*", StringComparison.Ordinal) ? shader.StartsWith(rule.Substring(0, rule.Length - 1), StringComparison.Ordinal) : rule == shader;

        private static bool Has(Mesh mesh, Mesh extra, VertexAttribute attribute, int dimension)
        {
            foreach (Mesh m in new[] { mesh, extra })
                if (m != null && m.HasVertexAttribute(attribute) && m.GetVertexAttributeDimension(attribute) >= dimension) return true;
            return false;
        }

        // What of a rule's needs a mesh lacks; extra: a renderer's own vertex streams, which stand in for the mesh's.
        private static List<string> Missing(string[] needs, Mesh mesh, Mesh extra, out string error)
        {
            error = null;
            var missing = new List<string>();
            foreach (string need in needs ?? new string[0])
            {
                string[] parts = need.Trim().ToLowerInvariant().Split(':');
                int dimension = 1;
                if (parts.Length > 1 && !int.TryParse(parts[1], out dimension)) { error = "A need is color, normal, tangent, uv0 to uv7, or uv1:4: " + need; return missing; }
                VertexAttribute attribute;
                if (parts[0] == "color" || parts[0] == "colour") attribute = VertexAttribute.Color;
                else if (parts[0] == "normal") attribute = VertexAttribute.Normal;
                else if (parts[0] == "tangent") attribute = VertexAttribute.Tangent;
                else if (parts[0].Length == 3 && parts[0].StartsWith("uv", StringComparison.Ordinal) && parts[0][2] >= '0' && parts[0][2] <= '7') attribute = VertexAttribute.TexCoord0 + (parts[0][2] - '0');
                else { error = "A need is color, normal, tangent, uv0 to uv7, or uv1:4: " + need; return missing; }
                if (!Has(mesh, extra, attribute, dimension)) missing.Add(need.Trim());
            }
            return missing;
        }

        // world/hygiene_channels: the meshes that lack a channel their shader reads
        public static string Channels(WorldHygieneSettings s, int list)
        {
            WorldHygieneSettings.ChannelRule[] rules = s.channelRules ?? new WorldHygieneSettings.ChannelRule[0];
            var findings = new JArray();
            var byShader = new SortedDictionary<string, int>(StringComparer.Ordinal);
            var checkedBy = new SortedDictionary<string, int>(StringComparer.Ordinal);
            int count = 0, renderers = 0;
            List<GameObject> all = All();
            for (int i = 0; i < all.Count; i++)
            {
                if ((i & 0xff) == 0) WorldProgress.Report(i + " of " + all.Count + " objects", (float)i / all.Count);
                var r = all[i].GetComponent<Renderer>();
                if (r == null) continue;
                Mesh mesh = r is SkinnedMeshRenderer skinned ? skinned.sharedMesh : all[i].GetComponent<MeshFilter>() != null ? all[i].GetComponent<MeshFilter>().sharedMesh : null;
                if (mesh == null) continue;
                Mesh extra = r is MeshRenderer mr ? mr.additionalVertexStreams : null;
                bool counted = false;
                foreach (Material m in r.sharedMaterials)
                {
                    if (m == null || m.shader == null) continue;
                    foreach (WorldHygieneSettings.ChannelRule rule in rules)
                    {
                        if (string.IsNullOrEmpty(rule.shader) || !Matches(rule.shader, m.shader.name)) continue;
                        if (!counted) { renderers++; counted = true; }
                        checkedBy[m.shader.name] = checkedBy.TryGetValue(m.shader.name, out int c0) ? c0 + 1 : 1;
                        List<string> missing = Missing(rule.needs, mesh, extra, out string error);
                        if (error != null) return MCPEnvelope.Error(error, McpReason.InvalidParams, false);
                        if (missing.Count == 0) continue;
                        count++;
                        byShader[m.shader.name] = byShader.TryGetValue(m.shader.name, out int n) ? n + 1 : 1;
                        if (findings.Count < list)
                            findings.Add(new JObject
                            {
                                ["renderer"] = WorldSolids.PathOf(r.transform), ["material"] = m.name, ["shader"] = m.shader.name,
                                ["mesh"] = mesh.name, ["missing"] = new JArray(missing),
                            });
                    }
                }
            }
            return MCPJson.Ok(new JObject
            {
                ["ok"] = count == 0,
                ["renderers"] = renderers,
                ["checked"] = JObject.FromObject(checkedBy),
                ["faults"] = count,
                ["byShader"] = JObject.FromObject(byShader),
                ["findings"] = findings,
                ["text"] = count == 0
                    ? "ok: " + renderers + " renderers on shaders with a rule, every mesh carries what its shader reads"
                    : "FAULT: " + count + " material slots draw a mesh that lacks a channel the shader reads (" + string.Join(", ", byShader.Select(p => p.Key + " x" + p.Value)) + ")",
            });
        }
    }
}
