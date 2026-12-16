using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using OTTLabs.Editor.MCP;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace OTTLabs.Editor.World
{
    /// <summary>
    /// Light probes without probes in the furniture. A probe calculation (Magic Light Probes) counts a collider as
    /// solid only when its object is static for the bake and on a layer of its mask, and it switches off every
    /// renderer that is not static while it runs: furniture lit by probes, static pieces on other layers and objects
    /// whose collider is off are free space to it and get probes inside them, which a lightmapper bakes black.
    /// Prepare() makes a proxy collider for each such renderer, Restore() removes them, and Clean() removes the probes
    /// that still sit inside closed geometry, inside a closed shell nobody enters, or on a mesh that emits light.
    /// </summary>
    internal static class WorldProbes
    {
        private static readonly Vector3[] Axes = { Vector3.up, Vector3.down, Vector3.right, Vector3.left, Vector3.forward, Vector3.back };

        [Serializable] private class BoxList { public WorldProbesSettings.Box[] probeVolumes; }

        private static LightProbeGroup Group(WorldProbesSettings s)
        {
            if (string.IsNullOrEmpty(s.group)) return null;
            return Object.FindObjectsByType<LightProbeGroup>(FindObjectsInactive.Include, FindObjectsSortMode.InstanceID).FirstOrDefault(g => g.name.Contains(s.group));
        }

        private static HashSet<string> SkipRoots(WorldProbesSettings s)
        {
            var skip = new HashSet<string>(s.skipRoots ?? new string[0]);
            if (!string.IsNullOrEmpty(s.proxyRoot)) skip.Add(s.proxyRoot);
            return skip;
        }

        // The box solids count in: round the settings' boxes and the group's probes, with the margin.
        private static bool Area(WorldProbesSettings s, LightProbeGroup g, out Bounds box, out string fault)
        {
            fault = null;
            box = default;
            var boxes = new List<WorldProbesSettings.Box>(s.area ?? new WorldProbesSettings.Box[0]);
            if (!string.IsNullOrEmpty(s.areaPath))
            {
                if (!File.Exists(s.areaPath)) { fault = "The light probe settings name an area file that is missing: " + s.areaPath; return false; }
                var doc = JsonUtility.FromJson<BoxList>(File.ReadAllText(s.areaPath));
                if (doc?.probeVolumes != null) boxes.AddRange(doc.probeVolumes);
            }
            var points = new List<Vector3>();
            if (g != null) foreach (Vector3 p in g.probePositions) points.Add(g.transform.TransformPoint(p));
            foreach (var b in boxes) { points.Add(b.min); points.Add(b.max); }
            if (points.Count == 0) { fault = "No area: the light probe settings name no box, and there is no probe group named like '" + s.group + "' with probes"; return false; }
            box = new Bounds(points[0], Vector3.zero);
            foreach (Vector3 p in points) box.Encapsulate(p);
            box.Expand(2f * Mathf.Max(0f, s.margin));
            return true;
        }

        // What the probe calculation itself takes for solid: static for the bake, on a layer of its mask, and with no
        // collider (it adds one) or an enabled one that is no trigger.
        private static bool Seen(WorldProbesSettings s, MeshRenderer r)
        {
            GameObject go = r.gameObject;
            if ((GameObjectUtility.GetStaticEditorFlags(go) & StaticEditorFlags.ContributeGI) == 0) return false;
            if ((s.solidLayers.value & (1 << go.layer)) == 0) return false;
            Collider[] cols = go.GetComponents<Collider>();
            return cols.Length == 0 || cols.Any(c => c.enabled && !c.isTrigger);
        }

        private static int FirstLayer(int mask)
        {
            for (int i = 0; i < 32; i++) if ((mask & (1 << i)) != 0) return i;
            return 0;
        }

        private static JArray Top(Dictionary<string, int> counts, int take, string key)
        {
            var list = new JArray();
            foreach (var kv in counts.OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key, StringComparer.Ordinal).Take(take))
                list.Add(new JObject { [key] = kv.Key, ["count"] = kv.Value });
            return list;
        }

        // world/probes_prepare
        public static string Prepare(WorldProbesSettings s)
        {
            if (string.IsNullOrEmpty(s.proxyRoot)) return MCPEnvelope.Error("The light probe settings name no proxy root", McpReason.InvalidParams, false);
            int removed = RemoveProxies(s);
            Physics.queriesHitBackfaces = ProjectHitsBackfaces();
            if (!Area(s, Group(s), out Bounds box, out string fault)) return MCPEnvelope.Error(fault, McpReason.InvalidParams, false);
            var root = new GameObject(s.proxyRoot) { hideFlags = HideFlags.DontSave };
            root.tag = "EditorOnly";
            int layer = FirstLayer(s.solidLayers.value);
            int made = 0, seen = 0;
            var byParent = new Dictionary<string, int>();
            foreach (MeshRenderer r in WorldSolids.In(box, SkipRoots(s)))
            {
                if (Seen(s, r)) { seen++; continue; }
                var go = new GameObject(r.name) { hideFlags = HideFlags.DontSave, layer = layer };
                go.transform.SetParent(root.transform, false);
                go.transform.SetPositionAndRotation(r.transform.position, r.transform.rotation);
                go.transform.localScale = r.transform.lossyScale;
                go.AddComponent<MeshCollider>().sharedMesh = r.GetComponent<MeshFilter>().sharedMesh;
                GameObjectUtility.SetStaticEditorFlags(go, StaticEditorFlags.ContributeGI);
                made++;
                string key = r.transform.parent != null ? r.transform.parent.name : r.name;
                byParent[key] = byParent.TryGetValue(key, out int c) ? c + 1 : 1;
            }
            Physics.SyncTransforms();
            return MCPJson.Ok(new JObject
            {
                ["proxies"] = made,
                ["solidsTheCalculationSees"] = seen,
                ["removedBefore"] = removed,
                ["root"] = s.proxyRoot,
                ["area"] = new JObject { ["min"] = Vec(box.min), ["max"] = Vec(box.max) },
                ["byParent"] = Top(byParent, 25, "parent"),
            });
        }

        // world/probes_restore
        public static string Restore(WorldProbesSettings s)
        {
            int removed = RemoveProxies(s);
            // the probe calculation leaves the back-face switch on; the project's setting is what the physics settings say
            Physics.queriesHitBackfaces = ProjectHitsBackfaces();
            Physics.SyncTransforms();
            return MCPJson.Ok(new JObject { ["removed"] = removed, ["queriesHitBackfaces"] = Physics.queriesHitBackfaces });
        }

        private static bool ProjectHitsBackfaces()
        {
            Object[] assets = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/DynamicsManager.asset");
            if (assets == null || assets.Length == 0) return false;
            SerializedProperty p = new SerializedObject(assets[0]).FindProperty("m_QueriesHitBackfaces");
            return p != null && p.boolValue;
        }

        private static int RemoveProxies(WorldProbesSettings s)
        {
            int n = 0;
            if (string.IsNullOrEmpty(s.proxyRoot)) return 0;
            foreach (GameObject go in Resources.FindObjectsOfTypeAll<GameObject>().Where(g => g.name == s.proxyRoot && g.scene.IsValid() && g.transform.parent == null).ToList())
            {
                n += go.transform.childCount;
                Object.DestroyImmediate(go);
            }
            return n;
        }

        private static JArray Vec(Vector3 v) => new JArray(Math.Round(v.x, 4), Math.Round(v.y, 4), Math.Round(v.z, 4));

        // world/probes_clean
        public static string Clean(WorldProbesSettings s, float lightRadius, bool write, int list)
        {
            LightProbeGroup g = Group(s);
            if (g == null) return MCPEnvelope.Error("No light probe group named like '" + s.group + "'", McpReason.NotFound, false);
            if (!Area(s, g, out Bounds box, out string fault)) return MCPEnvelope.Error(fault, McpReason.InvalidParams, false);
            Vector3[] local = g.probePositions;
            Vector3[] world = local.Select(p => g.transform.TransformPoint(p)).ToArray();
            Scene scene = EditorSceneManager.NewPreviewScene();
            bool oldBack = Physics.queriesHitBackfaces;
            var keep = new List<Vector3>(local.Length);
            var buriedIn = new Dictionary<string, int>();
            var nearLight = new Dictionary<string, int>();
            var removed = new JArray();
            int solids = 0, lights = 0, inShells = 0;
            try
            {
                PhysicsScene ps = scene.GetPhysicsScene();
                var owner = new Dictionary<Collider, string>();
                void Proxy(Renderer r, int layer)
                {
                    var go = new GameObject(r.name) { hideFlags = HideFlags.HideAndDontSave, layer = layer };
                    SceneManager.MoveGameObjectToScene(go, scene);
                    go.transform.SetPositionAndRotation(r.transform.position, r.transform.rotation);
                    go.transform.localScale = r.transform.lossyScale;
                    var mc = go.AddComponent<MeshCollider>();
                    mc.sharedMesh = r.GetComponent<MeshFilter>().sharedMesh;
                    owner[mc] = WorldSolids.PathOf(r.transform);
                }
                foreach (MeshRenderer r in WorldSolids.In(box, SkipRoots(s))) { Proxy(r, 0); solids++; }
                Type lightMesh = OTTLabsMCPEditorUtil.FindTypeInAll("BakeryLightMesh");
                if (lightMesh != null)
                    foreach (Object o in Object.FindObjectsByType(lightMesh, FindObjectsInactive.Exclude, FindObjectsSortMode.InstanceID))
                    {
                        var r = ((Component)o).GetComponent<MeshRenderer>();
                        if (r == null || !r.enabled) continue;
                        var filter = r.GetComponent<MeshFilter>();
                        if (filter == null || filter.sharedMesh == null) continue;
                        Proxy(r, 1);
                        lights++;
                    }
                Physics.SyncTransforms();
                Physics.queriesHitBackfaces = true;
                var voids = (s.voidShells ?? new string[0]).Select(p => MCPValueConverter.FindSceneObject(p)?.GetComponent<Renderer>()).Where(r => r != null)
                    .Select(r => (name: WorldSolids.PathOf(r.transform), box: r.bounds)).ToList();
                var hits = new Collider[4];
                void Gone(int i, string why, string by, Dictionary<string, int> tally)
                {
                    tally[by] = tally.TryGetValue(by, out int c) ? c + 1 : 1;
                    if (removed.Count < list) removed.Add(new JObject { ["at"] = Vec(world[i]), ["why"] = why, ["by"] = by });
                }
                for (int i = 0; i < world.Length; i++)
                {
                    Vector3 p = world[i];
                    var shell = voids.FirstOrDefault(v => v.box.Contains(p));
                    if (shell.name != null) { inShells++; Gone(i, "in a closed shell", shell.name, buriedIn); continue; }
                    // inside closed geometry: four or more of the six axis rays meet a back face first
                    int back = 0;
                    Collider first = null;
                    foreach (Vector3 d in Axes)
                        if (ps.Raycast(p, d, out RaycastHit h, 60f, 1 << 0, QueryTriggerInteraction.Ignore) && Vector3.Dot(h.normal, d) > 0f)
                        {
                            back++;
                            if (first == null) first = h.collider;
                        }
                    if (back >= 4) { Gone(i, "inside closed geometry", owner[first], buriedIn); continue; }
                    if (lightRadius > 0f && ps.OverlapSphere(p, lightRadius, hits, 1 << 1, QueryTriggerInteraction.Ignore) > 0)
                    {
                        Gone(i, "on a light mesh", owner[hits[0]], nearLight);
                        continue;
                    }
                    keep.Add(local[i]);
                }
            }
            finally
            {
                Physics.queriesHitBackfaces = oldBack;
                EditorSceneManager.ClosePreviewScene(scene);
            }
            int buried = buriedIn.Values.Sum(), near = nearLight.Values.Sum();
            bool changed = keep.Count != local.Length;
            if (write && changed)
            {
                Undo.RecordObject(g, "Clean light probes");
                g.probePositions = keep.ToArray();
                EditorUtility.SetDirty(g);
                EditorSceneManager.MarkSceneDirty(g.gameObject.scene);
            }
            return MCPJson.Ok(new JObject
            {
                ["written"] = write && changed,
                ["identical"] = !changed,
                ["group"] = WorldSolids.PathOf(g.transform),
                ["probes"] = local.Length,
                ["insideClosedGeometry"] = buried - inShells,
                ["inClosedShells"] = inShells,
                ["onALightMesh"] = near,
                ["kept"] = keep.Count,
                ["lightRadius"] = lightRadius,
                ["solids"] = solids,
                ["lightMeshes"] = lights,
                ["inside"] = Top(buriedIn, list, "path"),
                ["nearLight"] = Top(nearLight, list, "path"),
                ["removed"] = removed,
            });
        }
    }
}
