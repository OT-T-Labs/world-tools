using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using OTTLabs.Editor.MCP;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;
using Member = OTTLabs.Editor.World.WorldLightmapPacking.Member;

namespace OTTLabs.Editor.World
{
    /// <summary>
    /// A world's Bakery lightmap groups: one lightmap a group, its size from the surface it holds and the density it
    /// aims at, its packer chosen and not left to Bakery's Auto. One object takes its own lightmap UVs as they are, at
    /// the smallest size that gives its aim. Several are packed by Bakery's own packer, which keeps a texel square,
    /// unless xatlas gives finer texels in their coarser direction by the settings' gain; both are predicted as Bakery
    /// runs them. Which renderer belongs to which group is the caller's to say.
    /// </summary>
    internal static class WorldLightmapGroups
    {
        private sealed class Plan
        {
            public string name, assetPath, packing;
            public Object existing;
            public List<MeshRenderer> renderers = new List<MeshRenderer>();
            public List<Member> members;
            public float area, aim, got, other;
            public int size, mode, packer, givenSize;
            public string givenPacking;
        }

        private static double R(float f) => float.IsInfinity(f) || float.IsNaN(f) ? 0 : Math.Round(f, 4);

        private static MeshRenderer Renderer(JToken member, out string fault)
        {
            fault = null;
            Object o = member.Type == JTokenType.Integer
                ? EditorUtility.InstanceIDToObject(member.Value<int>())
                : MCPValueConverter.FindSceneObject(member.ToString());
            GameObject go = o as GameObject ?? (o as Component)?.gameObject;
            var r = go != null ? go.GetComponent<MeshRenderer>() : null;
            if (r == null) fault = "No mesh renderer at " + member;
            return r;
        }

        // The size and the packer of a group, from its members as they stand.
        private static string Size(WorldLightmapSettings s, Plan p)
        {
            p.members = p.renderers.Select(WorldLightmapPacking.Measure).Where(m => m != null).ToList();
            p.area = p.members.Sum(m => m.world);
            p.aim = s.AimOf(p.name);
            string given = (p.givenPacking ?? "").ToLowerInvariant();
            if (given != "" && given != "own" && given != "default" && given != "xatlas")
                return p.name + ": packing is \"own\", \"default\" or \"xatlas\"";
            if (p.givenSize <= 0 && p.aim <= 0f) return p.name + ": the settings name no aim for this group, and the call gives no size";
            bool own = given == "own" || (given == "" && p.renderers.Count == 1);
            if (own && p.renderers.Count > 1) return p.name + ": " + p.renderers.Count + " objects cannot share one lightmap on their own UVs";
            int smallest = Mathf.Max(1, s.smallest), largest = Mathf.Max(smallest, s.largest);
            int res = p.givenSize > 0 ? p.givenSize : smallest;
            if (own)
            {
                if (p.givenSize <= 0)
                    while (res < largest && p.members.Count == 1 && p.members[0].d1 * res < p.aim) res *= 2;
                p.mode = WorldLightmapBakery.OwnUvs;
                p.packer = WorldLightmapBakery.DefaultPacker;
                p.packing = "own UVs";
                p.got = p.members.Count == 1 ? p.members[0].d1 * res : 0f;
            }
            else
            {
                if (p.givenSize <= 0)
                    while (res < largest && Mathf.Sqrt(res * (float)res * s.packedShare / Mathf.Max(p.area, 1f)) < p.aim) res *= 2;
                float d = WorldLightmapPacking.Coarse(p.members, WorldLightmapPacking.PackDefault(p.members, res, WorldLightmapBakery.DefaultPadding, out _), res);
                float x = WorldLightmapPacking.Coarse(p.members, WorldLightmapPacking.PackXatlas(p.members, res, out _), res);
                bool useX = given == "xatlas" || (given == "" && x > d * s.xatlasGain);
                p.mode = WorldLightmapBakery.Packed;
                p.packer = useX ? WorldLightmapBakery.XatlasPacker : WorldLightmapBakery.DefaultPacker;
                p.packing = useX ? "xatlas" : "Default packer";
                p.got = useX ? x : d;
                p.other = useX ? d : x;
            }
            p.size = res;
            return null;
        }

        private static bool Set(SerializedObject so, string name, int value, List<string> changed)
        {
            SerializedProperty p = so.FindProperty(name);
            if (p == null || p.intValue == value) return false;
            changed?.Add(name + " " + p.intValue + " -> " + value);
            p.intValue = value;
            return true;
        }

        private static bool Set(SerializedObject so, string name, bool value)
        {
            SerializedProperty p = so.FindProperty(name);
            if (p == null || p.boolValue == value) return false;
            p.boolValue = value;
            return true;
        }

        // world/lightmap_groups
        public static string Assign(WorldLightmapSettings s, JArray groups, bool write, bool prune, int list)
        {
            string missing = WorldLightmapBakery.Fault;
            if (missing != null) return MCPEnvelope.Error(missing, McpReason.NotFound, false);
            bool hasFolder = !string.IsNullOrEmpty(s.groupFolder) && s.groupFolder.StartsWith("Assets", StringComparison.Ordinal);
            if (!hasFolder && (groups != null || prune))
                return MCPEnvelope.Error("The lightmap settings name no folder under Assets for the group assets (groupFolder)", McpReason.InvalidParams, false);
            string folder = hasFolder ? s.groupFolder.TrimEnd('/') : null;
            if (EditorApplication.isPlayingOrWillChangePlaymode) return MCPEnvelope.Error("Not in play mode", McpReason.InvalidParams, false);

            var plans = new List<Plan>();
            if (groups == null)
            {
                // the groups as the scene's selectors give them, each on the asset it has
                foreach (WorldLightmapChecks.GroupMembers g in WorldLightmapChecks.Groups(s))
                    plans.Add(new Plan { name = g.name, renderers = g.renderers, existing = g.asset });
            }
            else
            {
                var taken = new Dictionary<MeshRenderer, string>();
                foreach (JToken token in groups)
                {
                    if (!(token is JObject o) || string.IsNullOrEmpty(o["name"]?.ToString()) || !(o["members"] is JArray members))
                        return MCPEnvelope.Error("A group is {name, members: [a hierarchy path or an instance id each], size?, packing?}", McpReason.InvalidParams, false);
                    var plan = new Plan { name = o["name"].ToString(), givenSize = o["size"]?.Value<int>() ?? 0, givenPacking = o["packing"]?.ToString() };
                    if (plans.Any(q => q.name == plan.name)) return MCPEnvelope.Error("The group " + plan.name + " is named twice", McpReason.InvalidParams, false);
                    foreach (JToken member in members)
                    {
                        MeshRenderer r = Renderer(member, out string fault);
                        if (r == null) return MCPEnvelope.Error(plan.name + ": " + fault, McpReason.NotFound, false);
                        if (taken.TryGetValue(r, out string other))
                            return MCPEnvelope.Error(WorldSolids.PathOf(r.transform) + " is in two groups: " + other + " and " + plan.name, McpReason.InvalidParams, false);
                        taken[r] = plan.name;
                        plan.renderers.Add(r);
                    }
                    if (plan.renderers.Count == 0) return MCPEnvelope.Error("The group " + plan.name + " has no member", McpReason.InvalidParams, false);
                    plans.Add(plan);
                }
            }
            plans.Sort((a, b) => string.CompareOrdinal(a.name, b.name));
            foreach (Plan p in plans)
            {
                string fault = Size(s, p);
                if (fault != null) return MCPEnvelope.Error(fault, McpReason.InvalidParams, false);
                p.assetPath = p.existing != null ? AssetDatabase.GetAssetPath(p.existing) : folder + "/" + s.groupPrefix + p.name + ".asset";
            }

            if (write && groups != null)
            {
                string folderError = OTTLabsMCPEditorUtil.EnsureFolder(folder);
                if (folderError != null) return MCPEnvelope.Error(folderError, McpReason.InvalidParams, false);
            }

            Type groupType = WorldLightmapBakery.Group, selectorType = WorldLightmapBakery.Selector;
            var rows = new JArray();
            var noUv = new SortedSet<string>(StringComparer.Ordinal);
            var dirtyScenes = new HashSet<Scene>();
            int created = 0, changedAssets = 0, added = 0, changedSelectors = 0;
            foreach (Plan p in plans)
            {
                Object asset = p.existing ?? AssetDatabase.LoadAssetAtPath(p.assetPath, groupType);
                bool isNew = asset == null;
                var changes = new List<string>();
                if (isNew)
                {
                    created++;
                    if (write)
                    {
                        asset = ScriptableObject.CreateInstance(groupType);
                        asset.name = s.groupPrefix + p.name;
                    }
                }
                if (asset != null)
                {
                    var so = new SerializedObject(asset);
                    bool changed = Set(so, "resolution", p.size, changes);
                    changed |= Set(so, "mode", p.mode, changes);
                    changed |= Set(so, "atlasPacker", p.packer, changes);
                    changed |= Set(so, "isImplicit", false);
                    if (changed && !isNew) changedAssets++;
                    if (write)
                    {
                        // A new asset takes its values before it becomes a file, a changed one is saved at once: what
                        // waits unsaved in memory is read back from its file when the next asset is created.
                        if (changed) so.ApplyModifiedPropertiesWithoutUndo();
                        if (isNew) AssetDatabase.CreateAsset(asset, p.assetPath);
                        else if (changed)
                        {
                            EditorUtility.SetDirty(asset);
                            AssetDatabase.SaveAssetIfDirty(asset);
                        }
                    }
                }
                foreach (MeshRenderer r in p.renderers)
                {
                    Mesh mesh = r.GetComponent<MeshFilter>() != null ? r.GetComponent<MeshFilter>().sharedMesh : null;
                    if (mesh != null && !mesh.HasVertexAttribute(VertexAttribute.TexCoord1)) noUv.Add(WorldSolids.PathOf(r.transform));
                    Component sel = r.GetComponent(selectorType);
                    if (sel == null)
                    {
                        added++;
                        if (!write) continue;
                        sel = r.gameObject.AddComponent(selectorType);
                        dirtyScenes.Add(r.gameObject.scene);
                    }
                    var so = new SerializedObject(sel);
                    SerializedProperty to = so.FindProperty("lmgroupAsset");
                    bool changed = false;
                    // an asset that is not written yet cannot be named: every selector of a new group counts as changed
                    if (asset == null || to.objectReferenceValue != asset) { changed = true; if (asset != null) to.objectReferenceValue = asset; }
                    changed |= Set(so, "active", true);
                    changed |= Set(so, "instanceResolutionOverride", false);
                    if (!changed) continue;
                    changedSelectors++;
                    if (!write) continue;
                    so.ApplyModifiedPropertiesWithoutUndo();
                    EditorUtility.SetDirty(sel);
                    dirtyScenes.Add(r.gameObject.scene);
                }
                var row = new JObject
                {
                    ["group"] = p.name,
                    ["asset"] = p.assetPath,
                    ["created"] = isNew,
                    ["members"] = p.renderers.Count,
                    ["area"] = R(p.area),
                    ["size"] = p.size,
                    ["packing"] = p.packing,
                    ["texelsAMetre"] = R(p.got),
                    ["otherPacker"] = R(p.other),
                    ["aim"] = R(p.aim),
                };
                if (changes.Count > 0 && !isNew) row["changed"] = new JArray(changes);
                rows.Add(row);
            }

            var keep = new HashSet<string>(plans.Select(p => p.assetPath), StringComparer.Ordinal);
            var others = new JArray();
            foreach (string guid in hasFolder && AssetDatabase.IsValidFolder(folder) ? AssetDatabase.FindAssets("t:" + groupType.Name, new[] { folder }) : new string[0])
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (keep.Contains(path) || AssetDatabase.GetMainAssetTypeAtPath(path) != groupType) continue;
                others.Add(path);
                if (write && prune) AssetDatabase.DeleteAsset(path);
            }

            if (write)
                foreach (Scene scene in dirtyScenes) EditorSceneManager.MarkSceneDirty(scene);
            bool identical = created == 0 && changedAssets == 0 && added == 0 && changedSelectors == 0 && (!prune || others.Count == 0);
            return MCPJson.Ok(new JObject
            {
                ["written"] = write && !identical,
                ["identical"] = identical,
                ["groups"] = rows,
                ["groupsCreated"] = created,
                ["groupsChanged"] = changedAssets,
                ["selectorsAdded"] = added,
                ["selectorsChanged"] = changedSelectors,
                ["otherGroupsInTheFolder"] = others,
                ["otherGroupsRemoved"] = write && prune && others.Count > 0,
                ["withoutLightmapUv"] = new JArray(noUv.Take(list)),
            });
        }
    }
}
