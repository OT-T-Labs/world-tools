using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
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
    /// Vertex ambient occlusion for the renderers that have no lightmap. A lightmapped surface has its contact shade
    /// from the bake; what is lit by light volumes or probes sees only their coarse cells, so its insides, undersides
    /// and the corners where it meets walls and other things stay as bright as its open faces.
    ///
    /// A hemisphere of rays is traced at every vertex against the scene's solid geometry and the result goes into the
    /// alpha of the vertex colour; the shaders of the settings multiply their occlusion (the diffuse light of the
    /// volumes and the reflections) by it, scaled by the material's _VertexAO. A mesh without colours reads white.
    ///
    /// Targets: active mesh renderers that a build draws, without a lightmap, on those shaders, that nothing moves
    /// (a rigid body, an animator, a pickup, object sync, a property block, a behaviour's renderer or transform
    /// field) and whose mesh is not moved by its vertex shader. Casters: the opaque submeshes of every renderer near
    /// a target, lightmapped architecture included, as world-space colliders on free layers for the time of the bake.
    ///
    /// Props are low in polygons, so the bake adds vertices where the shade bends (see the bake). A model placed once
    /// gets a copy of its mesh. A model placed more than once shares one mesh among its placements, refined for all
    /// of them, and each placement carries its own shade in a colour stream (MeshRenderer.additionalVertexStreams,
    /// four bytes a vertex); the settings' copyEachPlacement gives every placement a copy of its own instead. The
    /// records file names every renderer, its source mesh and what was written for it.
    /// </summary>
    internal static partial class WorldVertexAO
    {
        internal const string DebugShader = "Hidden/OTT Labs/Vertex AO Debug";

        [Serializable] internal class Rec { public string path; public string id; public string mesh; public string ao; public string stream; }
        [Serializable] internal class RecList { public Params p = new Params(); public List<Rec> recs = new List<Rec>(); }

        /// <summary>One call's view of the scene and the settings.</summary>
        private sealed class Run
        {
            public WorldVertexAOSettings s;
            public string folder;
            public HashSet<string> shaders, colourBlind, notOccluding, always, ignoreBehaviours;
            public HashSet<int> alsoOccluding;
            public string[] still, moved;
            // A recorded renderer's source mesh. Filled for a bake that leaves the applied AO where it is: such a
            // renderer is then read as if the AO had been taken off first.
            public readonly Dictionary<MeshRenderer, Mesh> recorded = new Dictionary<MeshRenderer, Mesh>();
            public readonly Dictionary<Mesh, Bounds> vertexBox = new Dictionary<Mesh, Bounds>();
            public readonly Dictionary<Renderer, int> levelOf = new Dictionary<Renderer, int>();
            public Dictionary<Mesh, int> sharedBy;

            public Run(WorldVertexAOSettings settings)
            {
                s = settings;
                folder = (settings.meshFolder ?? "").Replace('\\', '/').TrimEnd('/');
                shaders = new HashSet<string>(settings.shaders ?? new string[0]);
                colourBlind = new HashSet<string>(settings.colourBlindShaders ?? new string[0]);
                notOccluding = new HashSet<string>(settings.notOccludingShaders ?? new string[0]);
                always = new HashSet<string>(settings.alwaysModels ?? new string[0]);
                ignoreBehaviours = new HashSet<string>(settings.ignoreBehaviours ?? new string[0]);
                alsoOccluding = new HashSet<int>(settings.alsoOccludingQueues ?? new int[0]);
                still = settings.stillPaths ?? new string[0];
                moved = settings.movedPaths ?? new string[0];
            }
        }

        // ------------------------------------------------------------------ helpers

        private static string PathOf(Transform t)
        {
            var parts = new List<string>();
            for (; t != null; t = t.parent) parts.Add(t.name);
            parts.Reverse();
            return string.Join("/", parts);
        }

        private static bool UnderEditorOnly(Transform t)
        {
            for (; t != null; t = t.parent) if (t.CompareTag("EditorOnly")) return true;
            return false;
        }

        private static bool Moves(Transform t)
        {
            for (; t != null; t = t.parent)
                if (t.GetComponent<Rigidbody>() != null || t.GetComponent<Animator>() != null ||
                    t.GetComponent("VRCPickup") != null || t.GetComponent("VRCObjectSync") != null) return true;
            return false;
        }

        private static bool Lightmapped(Renderer r) { return r.lightmapIndex >= 0 && r.lightmapIndex < 65534; }

        private static bool Still(Run run, Renderer r) => Array.IndexOf(run.still, PathOf(r.transform)) >= 0;

        private static bool Under(string[] paths, string path)
        {
            foreach (string p in paths)
                if (path.Length >= p.Length && path.StartsWith(p, StringComparison.Ordinal) && (path.Length == p.Length || path[p.Length] == '/')) return true;
            return false;
        }

        // What moves while the world runs is what the settings list, and what stands under it. No script is read for it.
        private static bool Moved(Run run, Renderer r) => run.moved.Length > 0 && Under(run.moved, PathOf(r.transform));

        private static bool IsAOMesh(Run run, Mesh m)
        {
            return m != null && run.folder.Length > 0 && AssetDatabase.GetAssetPath(m).StartsWith(run.folder + "/", StringComparison.Ordinal);
        }

        // the mesh a renderer shows once the applied AO is off it
        private static Mesh MeshOf(Run run, MeshRenderer r, MeshFilter filter)
        {
            if (filter == null) return null;
            return run.recorded.TryGetValue(r, out Mesh source) && IsAOMesh(run, filter.sharedMesh) ? source : filter.sharedMesh;
        }

        // A mesh that its vertex shader moves is no solid surface where its vertices lie: its triangles are packed data.
        // Such a mesh carries bounds far wider than its vertices, and that is the test: on two axes or more, by more
        // than 50 m plus twice the vertices' extent. A mesh with a pad of some metres around vertices that are where
        // they draw stays solid.
        private static bool VertexAnimated(Run run, Renderer r, Mesh m)
        {
            if (!run.vertexBox.TryGetValue(m, out Bounds box))
            {
                var v = new List<Vector3>();
                m.GetVertices(v);
                box = v.Count > 0 ? new Bounds(v[0], Vector3.zero) : new Bounds();
                foreach (Vector3 p in v) box.Encapsulate(p);
                run.vertexBox[m] = box;
            }
            Bounds local = r.localBounds;
            int wide = 0;
            for (int a = 0; a < 3; a++) if (local.size[a] - box.size[a] > 50f + 2f * box.size[a]) wide++;
            return wide >= 2;
        }

        private static IEnumerable<MeshRenderer> AllRenderers()
        {
            for (int s = 0; s < SceneManager.sceneCount; s++)
            {
                var scene = SceneManager.GetSceneAt(s);
                if (!scene.isLoaded) continue;
                foreach (GameObject root in scene.GetRootGameObjects())
                    foreach (MeshRenderer r in root.GetComponentsInChildren<MeshRenderer>(true))
                        if ((r.gameObject.hideFlags & HideFlags.DontSave) == 0) yield return r;
            }
        }

        // ------------------------------------------------------------------ scope

        private static Mesh SourceMesh(Run run, MeshRenderer r, MeshFilter filter)
        {
            var source = PrefabUtility.GetCorrespondingObjectFromSource(filter);
            return source != null && source.sharedMesh != null ? source.sharedMesh : MeshOf(run, r, filter);
        }

        // how many renderers show a renderer's source mesh
        private static int SharedBy(Run run, MeshRenderer r)
        {
            if (run.sharedBy == null)
            {
                run.sharedBy = new Dictionary<Mesh, int>();
                foreach (MeshRenderer q in AllRenderers())
                {
                    var f = q.GetComponent<MeshFilter>();
                    if (f == null || f.sharedMesh == null || !q.enabled || !q.gameObject.activeInHierarchy) continue;
                    Mesh m = SourceMesh(run, q, f);
                    run.sharedBy[m] = run.sharedBy.TryGetValue(m, out int n) ? n + 1 : 1;
                }
            }
            var filter = r.GetComponent<MeshFilter>();
            return filter != null && filter.sharedMesh != null && run.sharedBy.TryGetValue(SourceMesh(run, r, filter), out int k) ? k : 1;
        }

        // a model of the settings' list, within their area: it takes AO however often it stands
        private static bool Always(Run run, Renderer r)
        {
            if (run.always.Count == 0) return false;
            Vector3 c = r.bounds.center;
            if (run.s.alwaysArea.width > 0f && !run.s.alwaysArea.Contains(new Vector2(c.x, c.z))) return false;
            var t = r.transform.parent;
            for (int i = 0; i < 3 && t != null; i++, t = t.parent) if (run.always.Contains(t.name)) return true;
            return false;
        }

        private static bool InScope(Run run, MeshRenderer r)
        {
            var areas = run.s.areas;
            if (areas != null && areas.Length > 0)
            {
                Vector3 c = r.bounds.center;
                bool inside = false;
                foreach (Bounds area in areas) if (area.Contains(c)) { inside = true; break; }
                if (!inside) return false;
            }
            return run.s.maxShared <= 0 || SharedBy(run, r) <= run.s.maxShared || Always(run, r);
        }

        // The level of detail a renderer belongs to: -1 without a LOD group, else 0 to 2 (further levels count as 2).
        private static int LevelOf(Run run, Renderer r)
        {
            if (run.levelOf.TryGetValue(r, out int k)) return k;
            k = -1;
            var group = r.GetComponentInParent<LODGroup>();
            if (group != null)
            {
                var lods = group.GetLODs();
                for (int i = 0; i < lods.Length && k < 0; i++)
                    if (lods[i].renderers != null && Array.IndexOf(lods[i].renderers, r) >= 0) k = Mathf.Min(i, 2);
            }
            run.levelOf[r] = k;
            return k;
        }

        // the casters stand on four layers: what has no levels on `layer`, the levels 0 to 2 on the three below it
        private static int LevelLayer(Run run, int layer, Renderer r) { return layer - (LevelOf(run, r) + 1); }
        private static int LevelMask(int layer, int level) { return (1 << layer) | (1 << (layer - (Mathf.Max(level, 0) + 1))); }

        /// <summary>A scene object that a field of an UdonSharp behaviour names, with the renderers it stands for.</summary>
        private sealed class Named
        {
            public string behaviour, field, path;
            public List<Renderer> renderers;
        }

        // What the serialized fields of the scene's UdonSharp behaviours name: a renderer stands for itself, a transform
        // or an object for every renderer under it. A script may move, show or hide what it names, or only read it:
        // the fields do not say which. This is for the report, so that somebody decides; the bake does not use it.
        private static List<Named> NamedByBehaviours(Run run)
        {
            var list = new List<Named>();
            Type behaviour = OTTLabsMCPEditorUtil.FindTypeInAll("UdonSharp.UdonSharpBehaviour");
            if (behaviour == null) return list;
            foreach (Object o in Object.FindObjectsByType(behaviour, FindObjectsInactive.Include, FindObjectsSortMode.InstanceID))
            {
                if (o == null || run.ignoreBehaviours.Contains(o.GetType().Name)) continue;
                string owner = PathOf(((Component)o).transform) + " (" + o.GetType().Name + ")";
                for (Type type = o.GetType(); type != null && type != behaviour; type = type.BaseType)
                    foreach (FieldInfo f in type.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly))
                    {
                        if (f.IsNotSerialized || (!f.IsPublic && f.GetCustomAttribute<SerializeField>() == null)) continue;
                        object v = f.GetValue(o);
                        var things = new List<Object>();
                        if (v is Renderer || v is Transform || v is GameObject) things.Add((Object)v);
                        else if (v is Renderer[] || v is Transform[] || v is GameObject[]) things.AddRange((Object[])v);
                        foreach (Object thing in things)
                        {
                            if (thing == null) continue;
                            Transform at = thing is GameObject go ? go.transform : ((Component)thing).transform;
                            var renderers = thing is Renderer one ? new List<Renderer> { one } : at.GetComponentsInChildren<Renderer>(true).ToList();
                            if (renderers.Count > 0) list.Add(new Named { behaviour = owner, field = f.Name, path = PathOf(at), renderers = renderers });
                        }
                    }
            }
            return list;
        }

        private static bool OursAll(Run run, Material[] materials) =>
            materials.Any(m => run.shaders.Contains(m.shader.name)) &&
            materials.All(m => run.shaders.Contains(m.shader.name) || run.colourBlind.Contains(m.shader.name));

        private static List<MeshRenderer> Targets(Run run, string filter, Dictionary<string, int> skipped)
        {
            var list = new List<MeshRenderer>();
            run.vertexBox.Clear();
            void Skip(string why) { skipped[why] = skipped.TryGetValue(why, out int n) ? n + 1 : 1; }
            string[] skipPaths = run.s.skipPaths ?? new string[0], skipEndings = run.s.skipNameEndings ?? new string[0];
            foreach (MeshRenderer r in AllRenderers())
            {
                if (!r.enabled || !r.gameObject.activeInHierarchy || UnderEditorOnly(r.transform)) continue;
                var filterComponent = r.GetComponent<MeshFilter>();
                Mesh mesh = MeshOf(run, r, filterComponent);
                if (mesh == null) continue;
                Material[] materials = r.sharedMaterials;
                if (materials.Length == 0 || materials.Any(m => m == null || m.shader == null)) continue;
                if (skipPaths.Length > 0 && skipPaths.Any(p => PathOf(r.transform).StartsWith(p, StringComparison.Ordinal))) { Skip("left out by path"); continue; }
                if (skipEndings.Any(e => r.transform.name.EndsWith(e, StringComparison.Ordinal))) { Skip("left out by name"); continue; }
                bool ours = OursAll(run, materials);
                if (!InScope(run, r)) continue;
                if (Lightmapped(r)) { if (ours) Skip("lightmapped"); continue; }
                if (!ours) { Skip("no lightmap, other shaders (" + string.Join(", ", materials.Select(m => m.shader.name).Distinct()) + ")"); continue; }
                if (r.HasPropertyBlock() && !Still(run, r)) { Skip("property block (moves its vertices)"); continue; }
                if (Moved(run, r)) { Skip("moves while the world runs (the settings' movedPaths)"); continue; }
                if (VertexAnimated(run, r, mesh)) { Skip("moved by its vertex shader (bounds wider than its vertices)"); continue; }
                bool plain = mesh.blendShapeCount == 0 && mesh.bindposes.Length == 0;
                for (int sm = 0; sm < mesh.subMeshCount && plain; sm++) plain = mesh.GetTopology(sm) == MeshTopology.Triangles;
                if (!plain) { Skip("not a plain triangle mesh"); continue; }
                if (Moves(r.transform)) { Skip("moves (pickup, sync, rigid body, animator)"); continue; }
                if (!string.IsNullOrEmpty(filter) && PathOf(r.transform).IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0) continue;
                list.Add(r);
            }
            return list;
        }

        // ------------------------------------------------------------------ casters

        private static bool Occluding(Run run, Material m)
        {
            if (m == null || m.shader == null) return false;
            if (run.notOccluding.Contains(m.shader.name)) return false;
            int queue = m.renderQueue;
            return queue < run.s.occluderQueueBelow || run.alsoOccluding.Contains(queue);
        }

        // the highest layer with three free ones below it, or -1
        private static int FreeLayer()
        {
            var used = new HashSet<int>();
            for (int s = 0; s < SceneManager.sceneCount; s++)
            {
                var scene = SceneManager.GetSceneAt(s);
                if (!scene.isLoaded) continue;
                foreach (GameObject root in scene.GetRootGameObjects())
                    foreach (Transform t in root.GetComponentsInChildren<Transform>(true)) used.Add(t.gameObject.layer);
            }
            for (int l = 31; l >= 26; l--)
            {
                bool free = true;
                for (int k = 0; k < 4; k++) if (!string.IsNullOrEmpty(LayerMask.LayerToName(l - k)) || used.Contains(l - k)) free = false;
                if (free) return l;
            }
            return -1;
        }

        // world-space copies of the opaque submeshes of every renderer that touches the region, as mesh colliders
        private static List<GameObject> BuildOccluders(Run run, Bounds region, int layer, out int count, out long triangles)
        {
            var made = new List<GameObject>();
            count = 0;
            triangles = 0;
            run.vertexBox.Clear();
            foreach (MeshRenderer r in AllRenderers())
            {
                if (Moved(run, r)) continue;
                if (!r.enabled || !r.gameObject.activeInHierarchy || UnderEditorOnly(r.transform)) continue;
                if (!r.bounds.Intersects(region)) continue;
                Mesh mesh = MeshOf(run, r, r.GetComponent<MeshFilter>());
                if (mesh == null) continue;
                if ((r.HasPropertyBlock() && !Still(run, r)) || Moves(r.transform)) continue;
                if (VertexAnimated(run, r, mesh)) continue;
                Material[] materials = r.sharedMaterials;
                var indices = new List<int>();
                for (int s = 0; s < mesh.subMeshCount; s++)
                {
                    if (mesh.GetTopology(s) != MeshTopology.Triangles) continue;
                    Material m = materials.Length > 0 ? materials[Mathf.Min(s, materials.Length - 1)] : null;
                    if (!Occluding(run, m)) continue;
                    indices.AddRange(mesh.GetTriangles(s));
                }
                if (indices.Count == 0) continue;
                Vector3[] v = mesh.vertices;
                Matrix4x4 toWorld = r.localToWorldMatrix;
                for (int i = 0; i < v.Length; i++) v[i] = toWorld.MultiplyPoint3x4(v[i]);
                var worldMesh = new Mesh { name = "AO occluder " + r.name, hideFlags = HideFlags.HideAndDontSave };
                worldMesh.indexFormat = v.Length > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16;
                worldMesh.vertices = v;
                worldMesh.SetTriangles(indices, 0, true);
                var go = new GameObject("AO occluder " + r.name) { hideFlags = HideFlags.HideAndDontSave, layer = LevelLayer(run, layer, r) };
                go.AddComponent<MeshCollider>().sharedMesh = worldMesh;
                made.Add(go);
                count++;
                triangles += indices.Count / 3;
            }
            Physics.SyncTransforms();
            return made;
        }

        private static void DestroyOccluders(List<GameObject> made)
        {
            foreach (GameObject go in made)
            {
                if (go == null) continue;
                var collider = go.GetComponent<MeshCollider>();
                if (collider != null && collider.sharedMesh != null) Object.DestroyImmediate(collider.sharedMesh);
                Object.DestroyImmediate(go);
            }
        }

        // ------------------------------------------------------------------ records

        private static string Gid(Object o) { return o == null ? "" : GlobalObjectId.GetGlobalObjectIdSlow(o).ToString(); }

        private static Object FromGid(string s)
        {
            if (string.IsNullOrEmpty(s) || !GlobalObjectId.TryParse(s, out GlobalObjectId id)) return null;
            return GlobalObjectId.GlobalObjectIdentifierToObjectSlow(id);
        }

        private static RecList Load(WorldVertexAOSettings s)
        {
            if (string.IsNullOrEmpty(s.recordsPath) || !File.Exists(s.recordsPath)) return new RecList();
            return JsonUtility.FromJson<RecList>(File.ReadAllText(s.recordsPath)) ?? new RecList();
        }

        private static void Save(WorldVertexAOSettings s, RecList list)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(s.recordsPath));
            File.WriteAllText(s.recordsPath, JsonUtility.ToJson(list, true));
        }

        public static bool Applied(WorldVertexAOSettings s) { return !string.IsNullOrEmpty(s.recordsPath) && File.Exists(s.recordsPath); }

        private static string Check(WorldVertexAOSettings s, bool changes)
        {
            if (EditorApplication.isPlaying) return "Stop play mode first";
            if (string.IsNullOrEmpty(s.meshFolder) || !s.meshFolder.StartsWith("Assets/", StringComparison.Ordinal))
                return "The vertex AO settings name no meshFolder under Assets";
            if (string.IsNullOrEmpty(s.recordsPath)) return "The vertex AO settings name no recordsPath";
            if (changes && !string.IsNullOrEmpty(s.blockedByFile) && File.Exists(s.blockedByFile))
                return "Refused while " + s.blockedByFile + " exists: the outputs of the tool that wrote it draw in place of the sources. Revert that tool first.";
            return null;
        }

        // ------------------------------------------------------------------ report

        // one number for a set of objects: the same set gives the same
        private static string HashOf(IEnumerable<string> ids)
        {
            using (var md5 = System.Security.Cryptography.MD5.Create())
                return BitConverter.ToString(md5.ComputeHash(Encoding.UTF8.GetBytes(string.Join("\n", ids.OrderBy(x => x, StringComparer.Ordinal))))).Replace("-", "").ToLowerInvariant();
        }

        public static string Report(WorldVertexAOSettings s)
        {
            var run = new Run(s);
            RecList records = Load(s);
            foreach (Rec rec in records.recs)
                if (FromGid(rec.id) is MeshRenderer r && FromGid(rec.mesh) is Mesh m) run.recorded[r] = m;
            var skipped = new Dictionary<string, int>();
            List<MeshRenderer> targets = Targets(run, "", skipped);
            long vertices = targets.Sum(r => (long)MeshOf(run, r, r.GetComponent<MeshFilter>()).vertexCount);
            var largest = new JArray();
            foreach (MeshRenderer r in targets.OrderByDescending(r => r.GetComponent<MeshFilter>().sharedMesh.vertexCount).Take(25))
            {
                Mesh m = r.GetComponent<MeshFilter>().sharedMesh;
                largest.Add(new JObject { ["path"] = PathOf(r.transform), ["vertices"] = m.vertexCount, ["ao"] = IsAOMesh(run, m) || r.additionalVertexStreams != null });
            }
            var skippedJson = new JObject();
            foreach (var kv in skipped.OrderByDescending(k => k.Value)) skippedJson[kv.Key] = kv.Value;
            // is what the records name what the renderers show
            int inPlace = 0;
            var notInPlace = new JArray();
            foreach (Rec rec in records.recs)
            {
                var r = FromGid(rec.id) as MeshRenderer;
                var filter = r != null ? r.GetComponent<MeshFilter>() : null;
                Mesh wantMesh = string.IsNullOrEmpty(rec.ao) ? FromGid(rec.mesh) as Mesh : AssetDatabase.LoadAssetAtPath<Mesh>(rec.ao);
                Mesh wantStream = string.IsNullOrEmpty(rec.stream) ? null : AssetDatabase.LoadAssetAtPath<Mesh>(rec.stream);
                bool placed = filter != null && wantMesh != null && filter.sharedMesh == wantMesh &&
                              (wantStream != null ? r.additionalVertexStreams == wantStream : !IsAOMesh(run, r.additionalVertexStreams));
                if (placed) inPlace++;
                else if (notInPlace.Count < 20) notInPlace.Add(rec.path);
            }
            // What the settings list as moved, and what the scripts' fields name: the second is there to be decided
            // (moved, or still), it changes nothing by itself.
            List<MeshRenderer> movedList = AllRenderers().Where(r => Moved(run, r)).ToList();
            var known = new HashSet<string>(AllRenderers().Select(r => PathOf(r.transform)));
            var takes = new HashSet<Renderer>(targets);
            int fields = 0, decidedMoved = 0, decidedStill = 0, undecidedCount = 0;
            var undecided = new JArray();
            foreach (Named n in NamedByBehaviours(run))
            {
                fields++;
                int taking = n.renderers.Count(takes.Contains);
                if (Under(run.moved, n.path)) { decidedMoved++; continue; }
                if (n.renderers.All(r => Still(run, r))) { decidedStill++; continue; }
                if (taking == 0) continue;
                undecidedCount++;
                if (undecided.Count < 60)
                    undecided.Add(new JObject { ["behaviour"] = n.behaviour, ["field"] = n.field, ["names"] = n.path, ["renderers"] = n.renderers.Count, ["takeAO"] = taking });
            }
            return MCPJson.Ok(new JObject
            {
                ["moved"] = new JObject
                {
                    ["renderers"] = movedList.Count,
                    ["hash"] = HashOf(movedList.Select(r => Gid(r))),
                    ["pathsWithoutARenderer"] = new JArray(run.moved.Where(p => !known.Any(k => Under(new[] { p }, k)))),
                    ["alsoListedAsStill"] = new JArray(run.moved.Where(p => run.still.Any(q => Under(new[] { p }, q)))),
                },
                ["namedByBehaviours"] = new JObject
                {
                    ["fields"] = fields, ["decidedMoved"] = decidedMoved, ["decidedStill"] = decidedStill,
                    ["undecided"] = undecidedCount,
                    // the undecided things' own names, for a line of a gate
                    ["undecidedNames"] = string.Join(", ", undecided.Select(u => ((string)u["names"]).Substring(((string)u["names"]).LastIndexOf('/') + 1))
                        .Distinct().OrderBy(x => x, StringComparer.Ordinal).Take(8)),
                    ["undecidedList"] = undecided,
                },
                ["targetsHash"] = HashOf(targets.Select(r => Gid(r))),
                ["targets"]  = targets.Count,
                ["sourceVertices"] = vertices,
                ["applied"]  = Applied(s),
                ["records"]  = records.recs.Count,
                ["copies"]   = records.recs.Count(x => string.IsNullOrEmpty(x.stream)),
                ["streams"]  = records.recs.Count(x => !string.IsNullOrEmpty(x.stream)),
                ["recordsInPlace"] = inPlace,
                ["notInPlace"] = notInPlace,
                ["appliedWith"] = Applied(s) ? JObject.Parse(JsonUtility.ToJson(records.p)) : null,
                ["skipped"]  = skippedJson,
                ["largest"]  = largest,
            });
        }

        // ------------------------------------------------------------------ bake and apply

        /// <summary>
        /// Bakes the AO of every target. With write, the applied AO is taken off first and the result is written and
        /// recorded. Without, nothing changes: the bake reads the scene as if the applied AO were off, and the answer
        /// says how its result differs from what is applied.
        /// </summary>
        public static string Apply(WorldVertexAOSettings s, bool write, string filter, JObject overrides, bool progress)
        {
            string refusal = Check(s, write);
            if (refusal != null) return MCPEnvelope.Error(refusal, McpReason.InvalidParams, false);
            Params p = ParamsOf(s);
            if (overrides != null && overrides.Count > 0) JsonUtility.FromJsonOverwrite(overrides.ToString(Newtonsoft.Json.Formatting.None), p);
            p.filter = filter ?? "";
            p.rays = Mathf.Clamp(p.rays, 8, 1024);
            int layer = FreeLayer();
            if (layer < 0) return MCPEnvelope.Error("No four free layers in a row from 31 down for the ray colliders", McpReason.InvalidParams, false);

            var run = new Run(s);
            var log = new StringBuilder();
            RecList applied = Load(s);
            if (write)
            {
                if (Applied(s)) log.Append(RevertCore(s, run)).Append(" (before the new bake)\n");
            }
            else
            {
                foreach (Rec rec in applied.recs)
                    if (FromGid(rec.id) is MeshRenderer r && FromGid(rec.mesh) is Mesh m) run.recorded[r] = m;
            }

            var skipped = new Dictionary<string, int>();
            List<MeshRenderer> targets = Targets(run, p.filter, skipped);
            if (targets.Count == 0) return MCPJson.Ok(new JObject { ["written"] = false, ["targets"] = 0, ["log"] = log.ToString() });
            Bounds region = targets[0].bounds;
            foreach (MeshRenderer r in targets) region.Encapsulate(r.bounds);
            region.Expand(2f * p.radius + 0.1f);

            var started = DateTime.Now;
            _progress = progress;
            List<GameObject> occluders = BuildOccluders(run, region, layer, out int occluderCount, out long occluderTriangles);
            var result = new JObject { ["written"] = write, ["targets"] = targets.Count };
            try
            {
                result["casters"] = new JObject { ["renderers"] = occluderCount, ["triangles"] = occluderTriangles };
                var jobs = new List<Job>();
                foreach (MeshRenderer r in targets)
                {
                    Job j = Prepare(r, MeshOf(run, r, r.GetComponent<MeshFilter>()));
                    j.level = LevelOf(run, r);
                    int add = BudgetFor(p, PathOf(r.transform));
                    if (add > 0) j.budget = j.startVerts + add;
                    jobs.Add(j);
                }
                BakeLevels(jobs, p, layer, log);
                result["vertices"] = new JObject { ["before"] = jobs.Sum(j => (long)j.startVerts), ["after"] = jobs.Sum(j => (long)j.pos.Count) };
                result["triangles"] = new JObject { ["before"] = jobs.Sum(j => (long)j.startTris), ["after"] = jobs.Sum(j => j.tris.Sum(t => (long)t.Count) / 3) };

                if (write)
                {
                    Progress("writing", 1f);
                    var records = new RecList { p = p };
                    int undoGroup = Undo.GetCurrentGroup();
                    result["wrote"] = WriteShared(run, jobs, records, out double meanSum, out float darkest);
                    Undo.CollapseUndoOperations(undoGroup);
                    Save(s, records);
                    foreach (var scene in jobs.Select(j => j.r.gameObject.scene).Distinct()) EditorSceneManager.MarkSceneDirty(scene);
                    result["meanAO"] = Math.Round(meanSum / Mathf.Max(1, jobs.Count), 3);
                    result["darkest"] = Math.Round(darkest, 3);
                    result["records"] = s.recordsPath;
                }
                else
                {
                    Progress("comparing", 1f);
                    result["applied"] = Compare(run, jobs, applied, p);
                }
                var skippedJson = new JObject();
                foreach (var kv in skipped.OrderByDescending(k => k.Value)) skippedJson[kv.Key] = kv.Value;
                result["skipped"] = skippedJson;
                result["seconds"] = Math.Round((DateTime.Now - started).TotalSeconds, 1);
                result["log"] = log.ToString();
            }
            finally
            {
                DestroyOccluders(occluders);
                _progress = false;
            }
            return MCPJson.Ok(result);
        }

        // ------------------------------------------------------------------ taking it off

        public static string Revert(WorldVertexAOSettings s)
        {
            string refusal = Check(s, true);
            if (refusal != null) return MCPEnvelope.Error(refusal, McpReason.InvalidParams, false);
            if (!Applied(s)) return MCPJson.Ok(new JObject { ["applied"] = false, ["reverted"] = 0 });
            string line = RevertCore(s, new Run(s));
            return MCPJson.Ok(new JObject { ["applied"] = true, ["summary"] = line });
        }

        // the source meshes back on the recorded renderers, their streams off, the tool's meshes deleted, the records gone
        private static string RevertCore(WorldVertexAOSettings s, Run run)
        {
            RecList records = Load(s);
            int missing = 0;
            var scenes = new HashSet<Scene>();
            var without = new List<string>();
            // What each recorded renderer carries is read before any is changed: taking a prefab override back on one
            // component lets Unity merge the whole instance again, which can put a sibling back on its source mesh
            // before its turn comes.
            var work = new List<(MeshRenderer r, MeshFilter filter, Mesh mesh, bool stream, bool aoMesh)>();
            foreach (Rec rec in records.recs)
            {
                var r = FromGid(rec.id) as MeshRenderer;
                var filter = r != null ? r.GetComponent<MeshFilter>() : null;
                var mesh = FromGid(rec.mesh) as Mesh;
                if (filter == null || mesh == null) { missing++; continue; }
                bool stream = r.additionalVertexStreams != null && IsAOMesh(run, r.additionalVertexStreams);
                bool aoMesh = IsAOMesh(run, filter.sharedMesh);
                // a mesh that is not the tool's was put there by something else since the bake: it stays
                if (!stream && !aoMesh) { without.Add(rec.path); continue; }
                work.Add((r, filter, mesh, stream, aoMesh));
            }
            foreach (var w in work)
            {
                scenes.Add(w.r.gameObject.scene);
                if (w.stream) ClearStream(run, w.r);
                if (w.aoMesh) Restore(w.filter, w.mesh);
            }
            int ok = work.Count;
            int deleted = PruneAssets(run, records.recs, new List<Rec>());
            if (File.Exists(s.recordsPath)) File.Delete(s.recordsPath);
            foreach (Scene scene in scenes) EditorSceneManager.MarkSceneDirty(scene);
            string summary = string.Format(CI, "vertex AO reverted on {0} renderers ({1} not found), {2} meshes deleted", ok, missing, deleted);
            if (without.Count > 0) summary += string.Format(CI, "; {0} recorded renderers carried none of it any more: {1}", without.Count, string.Join(", ", without.Take(5)));
            return summary;
        }

        private static void Restore(MeshFilter filter, Mesh mesh)
        {
            Undo.RecordObject(filter, "Vertex AO revert");
            filter.sharedMesh = mesh;
            EditorUtility.SetDirty(filter);
            if (PrefabUtility.IsPartOfPrefabInstance(filter))
            {
                var source = PrefabUtility.GetCorrespondingObjectFromSource(filter);
                if (source != null && source.sharedMesh == mesh)
                    PrefabUtility.RevertPropertyOverride(new SerializedObject(filter).FindProperty("m_Mesh"), InteractionMode.AutomatedAction);
            }
        }

        /// <summary>
        /// The AO off the recorded renderers whose path contains the fragment, without a new bake: the source mesh back,
        /// the meshes deleted, the records out of the file. A disabled renderer keeps its record: it is the source of a
        /// combined mesh that holds its AO.
        /// </summary>
        public static string Drop(WorldVertexAOSettings s, string fragment)
        {
            string refusal = Check(s, false);
            if (refusal != null) return MCPEnvelope.Error(refusal, McpReason.InvalidParams, false);
            if (string.IsNullOrEmpty(fragment)) return MCPEnvelope.Error("fragment is required", McpReason.InvalidParams, false);
            var run = new Run(s);
            RecList records = Load(s);
            var keep = new List<Rec>();
            var kept = new JArray();
            var scenes = new HashSet<Scene>();
            foreach (Rec rec in records.recs)
            {
                if (rec.path.IndexOf(fragment, StringComparison.OrdinalIgnoreCase) < 0) { keep.Add(rec); continue; }
                var r = FromGid(rec.id) as MeshRenderer;
                var filter = r != null ? r.GetComponent<MeshFilter>() : null;
                var mesh = FromGid(rec.mesh) as Mesh;
                if (filter == null || mesh == null) { keep.Add(rec); kept.Add(new JObject { ["path"] = rec.path, ["why"] = "not found" }); continue; }
                if (!r.enabled) { keep.Add(rec); kept.Add(new JObject { ["path"] = rec.path, ["why"] = "disabled (the source of a combined mesh)" }); continue; }
                ClearStream(run, r);
                if (IsAOMesh(run, filter.sharedMesh)) Restore(filter, mesh);
                scenes.Add(r.gameObject.scene);
            }
            int total = records.recs.Count, dropped = total - keep.Count;
            if (dropped > 0)
            {
                PruneAssets(run, records.recs, keep);
                records.recs = keep;
                Save(s, records);
                foreach (Scene scene in scenes) EditorSceneManager.MarkSceneDirty(scene);
            }
            return MCPJson.Ok(new JObject { ["dropped"] = dropped, ["records"] = total, ["kept"] = kept });
        }

        /// <summary>For a look: the recorded renderers with their AO (true) or on their source meshes (false). The records stay.</summary>
        public static string Swap(WorldVertexAOSettings s, bool ao)
        {
            RecList records = Load(s);
            int n = 0;
            foreach (Rec rec in records.recs)
            {
                var r = FromGid(rec.id) as MeshRenderer;
                var filter = r != null ? r.GetComponent<MeshFilter>() : null;
                if (filter == null) continue;
                if (SwapOne(rec, r, filter, ao)) n++;
            }
            return MCPJson.Ok(new JObject { ["showing"] = ao ? "the AO" : "the source meshes", ["changed"] = n });
        }

        // ------------------------------------------------------------------ looking at it

        private static readonly Dictionary<MeshRenderer, Material[]> _debugSaved = new Dictionary<MeshRenderer, Material[]>();

        /// <summary>
        /// For a look: every recorded renderer drawn with the AO as grey, or its materials back. On a prefab instance
        /// the materials go back by taking the override off, so that no override of the prefab's own materials is left.
        /// </summary>
        public static string Debug(WorldVertexAOSettings s, bool on)
        {
            if (on)
            {
                var shader = Shader.Find(DebugShader);
                if (shader == null) return MCPEnvelope.Error("The shader " + DebugShader + " is missing", McpReason.NotFound, false);
                var material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
                foreach (Rec rec in Load(s).recs)
                {
                    var r = FromGid(rec.id) as MeshRenderer;
                    if (r == null || _debugSaved.ContainsKey(r)) continue;
                    _debugSaved[r] = r.sharedMaterials;
                    r.sharedMaterials = Enumerable.Repeat(material, r.sharedMaterials.Length).ToArray();
                }
                return MCPJson.Ok(new JObject { ["grey"] = true, ["renderers"] = _debugSaved.Count });
            }
            int n = 0;
            foreach (var kv in _debugSaved)
            {
                if (kv.Key == null) continue;
                kv.Key.sharedMaterials = kv.Value;
                if (PrefabUtility.IsPartOfPrefabInstance(kv.Key))
                    PrefabUtility.RevertPropertyOverride(new SerializedObject(kv.Key).FindProperty("m_Materials"), InteractionMode.AutomatedAction);
                n++;
            }
            _debugSaved.Clear();
            return MCPJson.Ok(new JObject { ["grey"] = false, ["renderers"] = n });
        }

        /// <summary>_VertexAO on every material of the open scenes that is on one of the settings' shaders: 1 the baked AO as it is, 0 none.</summary>
        public static string Strength(WorldVertexAOSettings s, float value)
        {
            var run = new Run(s);
            var materials = new HashSet<Material>();
            foreach (MeshRenderer r in AllRenderers())
                foreach (Material m in r.sharedMaterials)
                    if (m != null && m.shader != null && run.shaders.Contains(m.shader.name) && m.HasProperty("_VertexAO")) materials.Add(m);
            float old = materials.Count > 0 ? materials.First().GetFloat("_VertexAO") : -1f;
            foreach (Material m in materials) { m.SetFloat("_VertexAO", Mathf.Clamp01(value)); EditorUtility.SetDirty(m); }
            return MCPJson.Ok(new JObject { ["value"] = Mathf.Clamp01(value), ["materials"] = materials.Count, ["firstWas"] = old });
        }

        /// <summary>
        /// The AO a renderer draws with (lowest, mean and highest alpha, and by quarter of its height), and the settings'
        /// rays traced again from up to 24 vertices of its lowest quarter against fresh casters: how many hit, and what.
        /// </summary>
        public static string Stats(WorldVertexAOSettings s, string path)
        {
            var run = new Run(s);
            MeshRenderer r = null;
            foreach (MeshRenderer m in AllRenderers()) if (PathOf(m.transform) == path) { r = m; break; }
            if (r == null) return MCPEnvelope.Error("No mesh renderer at " + path, McpReason.NotFound, false);
            Mesh mesh = r.GetComponent<MeshFilter>().sharedMesh;
            var result = new JObject { ["path"] = path, ["mesh"] = mesh.name, ["vertices"] = mesh.vertexCount, ["aoMesh"] = IsAOMesh(run, mesh) };
            var col = ColoursDrawn(r, mesh);
            var v = new List<Vector3>();
            mesh.GetVertices(v);
            var normals = new List<Vector3>();
            mesh.GetNormals(normals);
            Matrix4x4 toWorld = r.localToWorldMatrix, normalToWorld = toWorld.inverse.transpose;
            Bounds b = r.bounds;
            if (col.Count == v.Count && v.Count > 0)
            {
                result["alpha"] = new JObject { ["min"] = col.Min(c => c.a), ["mean"] = Math.Round(col.Average(c => (double)c.a), 1), ["max"] = col.Max(c => c.a) };
                var bands = new JArray();
                for (int band = 0; band < 4; band++)
                {
                    float y0 = b.min.y + b.size.y * band / 4f, y1 = b.min.y + b.size.y * (band + 1) / 4f;
                    var a = new List<byte>();
                    for (int i = 0; i < v.Count; i++) { float y = toWorld.MultiplyPoint3x4(v[i]).y; if (y >= y0 && y <= y1 + 1e-4f) a.Add(col[i].a); }
                    if (a.Count > 0) bands.Add(new JObject { ["from"] = Math.Round(y0, 3), ["to"] = Math.Round(y1, 3), ["vertices"] = a.Count, ["min"] = a.Min(), ["mean"] = Math.Round(a.Average(x => (double)x), 1) });
                }
                result["byHeight"] = bands;
            }
            Params p = Applied(s) ? Load(s).p : ParamsOf(s);
            int layer = FreeLayer();
            if (layer < 0) { result["traced"] = "no free layers for the casters"; return MCPJson.Ok(result); }
            Bounds region = b;
            region.Expand(p.radius * 2f + 0.1f);
            List<GameObject> made = BuildOccluders(run, region, layer, out int count, out long triangles);
            bool backfaces = Physics.queriesHitBackfaces;
            Physics.queriesHitBackfaces = true;
            try
            {
                Vector3[] hemi = Hemisphere(p.rays);
                var firstHit = new Dictionary<string, int>();
                int points = 0;
                double sum = 0;
                int mask = LevelMask(layer, LevelOf(run, r));
                for (int i = 0; i < v.Count && points < 24; i++)
                {
                    Vector3 world = toWorld.MultiplyPoint3x4(v[i]);
                    if (world.y > b.min.y + b.size.y * 0.25f) continue;
                    Vector3 nw = normalToWorld.MultiplyVector(normals.Count == v.Count ? normals[i] : Vector3.up).normalized;
                    Vector3 o = world + nw * p.bias;
                    Vector3 t = Vector3.Cross(Mathf.Abs(nw.y) < 0.9f ? Vector3.up : Vector3.right, nw).normalized;
                    Vector3 bt = Vector3.Cross(nw, t);
                    float occ = 0f;
                    foreach (Vector3 h in hemi)
                    {
                        if (!Physics.Raycast(o, t * h.x + bt * h.y + nw * h.z, out RaycastHit hit, p.radius, mask, QueryTriggerInteraction.Ignore)) continue;
                        occ += 1f - Mathf.Min(hit.distance * hit.distance / (p.radius * p.radius), 1f);
                        string name = hit.collider.gameObject.name;
                        firstHit[name] = firstHit.TryGetValue(name, out int c) ? c + 1 : 1;
                    }
                    sum += Mathf.Max(p.floor, 1f - p.strength * occ / p.rays);
                    points++;
                }
                var hitJson = new JObject();
                foreach (var kv in firstHit.OrderByDescending(k => k.Value).Take(6)) hitJson[kv.Key] = kv.Value;
                result["traced"] = new JObject
                {
                    ["casters"] = count, ["casterTriangles"] = triangles, ["lowVertices"] = points,
                    ["meanAO"] = Math.Round(points > 0 ? sum / points : 1.0, 3), ["raysHit"] = hitJson,
                };
            }
            finally
            {
                Physics.queriesHitBackfaces = backfaces;
                DestroyOccluders(made);
            }
            return MCPJson.Ok(result);
        }

        /// <summary>The AO stored on the vertices inside a box of the world, per renderer and facing: one spot of a large or combined mesh.</summary>
        public static string StatsIn(Bounds box)
        {
            var renderers = new JArray();
            foreach (MeshRenderer r in AllRenderers())
            {
                if (!r.bounds.Intersects(box) || r.bounds.size.magnitude > 30f) continue;
                var filter = r.GetComponent<MeshFilter>();
                if (filter == null || filter.sharedMesh == null) continue;
                Mesh mesh = filter.sharedMesh;
                var v = new List<Vector3>();
                mesh.GetVertices(v);
                var col = ColoursDrawn(r, mesh);
                var normals = new List<Vector3>();
                mesh.GetNormals(normals);
                Matrix4x4 toWorld = r.localToWorldMatrix, normalToWorld = toWorld.inverse.transpose;
                var faces = new SortedDictionary<string, List<int>>();
                for (int i = 0; i < v.Count; i++)
                {
                    if (!box.Contains(toWorld.MultiplyPoint3x4(v[i]))) continue;
                    Vector3 n = normals.Count == v.Count ? normalToWorld.MultiplyVector(normals[i]).normalized : Vector3.zero;
                    string f = n.y > 0.7f ? "+y" : n.y < -0.7f ? "-y" : n.x > 0.7f ? "+x" : n.x < -0.7f ? "-x" : n.z > 0.7f ? "+z" : n.z < -0.7f ? "-z" : "slant";
                    if (!faces.TryGetValue(f, out var list)) faces[f] = list = new List<int>();
                    list.Add(col.Count == v.Count ? col[i].a : -1);
                }
                if (faces.Count == 0) continue;
                var facing = new JObject();
                foreach (var kv in faces)
                    facing[kv.Key] = new JObject { ["vertices"] = kv.Value.Count, ["min"] = kv.Value.Min(), ["mean"] = Math.Round(kv.Value.Average(a => (double)a)), ["max"] = kv.Value.Max() };
                renderers.Add(new JObject
                {
                    ["path"] = PathOf(r.transform), ["drawn"] = r.enabled && r.gameObject.activeInHierarchy, ["mesh"] = mesh.name,
                    ["colours"] = col.Count == v.Count, ["alphaByFacing"] = facing,
                });
            }
            return MCPJson.Ok(new JObject { ["renderers"] = renderers });
        }
    }
}
