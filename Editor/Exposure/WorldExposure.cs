using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json.Linq;
using OTTLabs.Editor.MCP;
using Unity.Collections;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace OTTLabs.Editor.World
{
    /// <summary>
    /// What the rain reaches, thing by thing. Every thing drawn by a material with a wet layer (a renderer, or a LOD
    /// group with all its levels) is sampled on its near level, evenly over its area; from just off each point the
    /// rain's ways are followed up, a straight one and a ring of slanted ones, each counting by how squarely its rain
    /// would strike the face. What stops a way is what stops the falling rain (the rain tool's list), the thing itself
    /// included; a way is open when it meets nothing below the rain's top. A thing whose open share is under the
    /// settings' dryBelow is drawn by the dry twin of its material, every other thing by the wet one, where the mesh's
    /// own shelter and the world's dry volumes decide face by face.
    /// </summary>
    internal static class WorldExposure
    {
        private static readonly CultureInfo CI = CultureInfo.InvariantCulture;

        private sealed class Thing
        {
            public Transform key;
            public string path, model;
            public List<MeshRenderer> all = new List<MeshRenderer>(), near = new List<MeshRenderer>();
            public HashSet<Renderer> lod0;
            public float area;
            public double potential, arriving, others;      // others: stopped by another thing than itself
            public double roofed;                           // the area with another thing straight over it
            public int samples;
            public Vector3 centre;
            public bool dry, wasDry;
        }

        private sealed class Twins
        {
            public readonly List<Material> wet = new List<Material>(), dry = new List<Material>();
            public bool Has(Material m) => m != null && (wet.Contains(m) || dry.Contains(m));
            public bool IsDry(Material m) => m != null && dry.Contains(m);
            public Material Twin(Material m, bool toDry)
            {
                int i = wet.IndexOf(m);
                if (i < 0) i = dry.IndexOf(m);
                return i < 0 ? m : (toDry ? dry[i] : wet[i]);
            }
        }

        private static (Vector3 way, float weight)[] Ways(WorldExposureSettings s)
        {
            var list = new List<(Vector3, float)> { (Vector3.up, s.straightWeight) };
            float sin = Mathf.Sin(s.slant * Mathf.Deg2Rad), cos = Mathf.Cos(s.slant * Mathf.Deg2Rad);
            for (int k = 0; k < s.slantedWays; k++)
            {
                float a = 2f * Mathf.PI * k / s.slantedWays;
                list.Add((new Vector3(sin * Mathf.Cos(a), cos, sin * Mathf.Sin(a)), 1f));
            }
            return list.ToArray();
        }

        private static Twins Pairs(WorldExposureSettings s, out string fault)
        {
            var t = new Twins();
            foreach (var p in s.pairs ?? new WorldExposureSettings.Pair[0])
                if (p.wet != null && p.dry != null) { t.wet.Add(p.wet); t.dry.Add(p.dry); }
            fault = t.wet.Count == 0 ? "The rain exposure settings name no material with its dry twin" : null;
            return t;
        }

        private static List<Thing> Things(Twins twins)
        {
            var byKey = new Dictionary<Transform, Thing>();
            var list = new List<Thing>();
            foreach (GameObject root in SceneManager.GetActiveScene().GetRootGameObjects())
                foreach (MeshRenderer r in root.GetComponentsInChildren<MeshRenderer>(false))
                {
                    if (!r.enabled || (r.gameObject.hideFlags & HideFlags.DontSave) != 0 || WorldSolids.EditorOnly(r.transform)) continue;
                    Material[] ms = r.sharedMaterials;
                    if (!ms.Any(m => twins.Has(m))) continue;
                    var mf = r.GetComponent<MeshFilter>();
                    if (mf == null || mf.sharedMesh == null) continue;
                    var lg = r.GetComponentInParent<LODGroup>();
                    Transform key = lg != null ? lg.transform : r.transform;
                    if (!byKey.TryGetValue(key, out Thing g))
                    {
                        g = new Thing { key = key, path = WorldSolids.PathOf(key) };
                        GameObject src = PrefabUtility.GetCorrespondingObjectFromSource(key.gameObject);
                        g.model = src != null ? src.name : key.name;
                        if (lg != null)
                        {
                            LOD[] lods = lg.GetLODs();
                            g.lod0 = lods.Length > 0 ? new HashSet<Renderer>(lods[0].renderers.Where(x => x != null)) : new HashSet<Renderer>();
                        }
                        byKey[key] = g;
                        list.Add(g);
                    }
                    g.all.Add(r);
                    if (g.lod0 == null || g.lod0.Contains(r)) g.near.Add(r);
                    if (ms.Any(m => twins.IsDry(m))) g.wasDry = true;
                }
            foreach (Thing g in list) if (g.near.Count == 0) g.near.AddRange(g.all);
            // two things of one name at one place in the tree are told apart by their order there
            var seen = new Dictionary<string, int>();
            foreach (Thing g in list.OrderBy(x => x.path, StringComparer.Ordinal).ThenBy(x => x.key.GetSiblingIndex()))
            {
                seen[g.path] = seen.TryGetValue(g.path, out int n) ? n + 1 : 1;
                if (seen[g.path] > 1) g.path += " #" + seen[g.path].ToString(CI);
            }
            return list.OrderBy(x => x.path, StringComparer.Ordinal).ToList();
        }

        /// <summary>What stops rain: the rain tool's list, its near levels only.</summary>
        internal static List<(Renderer r, int sub)> Blockers(WorldRainSettings rain)
        {
            var far = new HashSet<Renderer>();
            foreach (LODGroup lg in Object.FindObjectsByType<LODGroup>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            {
                LOD[] lods = lg.GetLODs();
                if (lods.Length < 2) continue;
                var near = new HashSet<Renderer>(lods[0].renderers.Where(x => x != null));
                for (int i = 1; i < lods.Length; i++)
                    foreach (Renderer r in lods[i].renderers) if (r != null && !near.Contains(r)) far.Add(r);
            }
            var list = new List<(Renderer, int)>();
            foreach (var d in WorldRain.Blockers(rain, out _))
                if (!far.Contains(d.renderer)) list.Add((d.renderer, d.submesh));
            return list;
        }

        /// <summary>A layer no object of the active scene is on and that has no name, from 31 down to 23; -1 when there is none.</summary>
        internal static int FreeLayer()
        {
            var used = new HashSet<int>();
            foreach (GameObject g in SceneManager.GetActiveScene().GetRootGameObjects())
                foreach (Transform t in g.GetComponentsInChildren<Transform>(true)) used.Add(t.gameObject.layer);
            for (int l = 31; l >= 23; l--) if (string.IsNullOrEmpty(LayerMask.LayerToName(l)) && !used.Contains(l)) return l;
            return -1;
        }

        private static List<GameObject> BuildColliders(List<(Renderer r, int sub)> blockers, int layer, Dictionary<int, Renderer> ofCollider, out long tris)
        {
            var made = new List<GameObject>();
            tris = 0;
            foreach (var grp in blockers.GroupBy(b => b.r))
            {
                var mf = grp.Key.GetComponent<MeshFilter>();
                Mesh mesh = mf != null ? mf.sharedMesh : null;
                if (mesh == null) continue;
                var idx = new List<int>();
                foreach (var b in grp)
                    if (b.sub < mesh.subMeshCount && mesh.GetTopology(b.sub) == MeshTopology.Triangles) idx.AddRange(mesh.GetTriangles(b.sub));
                if (idx.Count == 0) continue;
                Vector3[] v = mesh.vertices;
                Matrix4x4 m = grp.Key.localToWorldMatrix;
                for (int i = 0; i < v.Length; i++) v[i] = m.MultiplyPoint3x4(v[i]);
                var wm = new Mesh { name = "Rain blocker " + grp.Key.name, hideFlags = HideFlags.HideAndDontSave };
                wm.indexFormat = v.Length > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16;
                wm.vertices = v;
                wm.SetTriangles(idx, 0, true);
                var go = new GameObject("Rain blocker " + grp.Key.name) { hideFlags = HideFlags.HideAndDontSave, layer = layer };
                var mc = go.AddComponent<MeshCollider>();
                mc.sharedMesh = wm;
                ofCollider[mc.GetInstanceID()] = grp.Key;
                made.Add(go);
                tris += idx.Count / 3;
            }
            Physics.SyncTransforms();
            return made;
        }

        private static void DestroyColliders(List<GameObject> made)
        {
            foreach (GameObject go in made)
            {
                if (go == null) continue;
                var mc = go.GetComponent<MeshCollider>();
                if (mc != null && mc.sharedMesh != null) Object.DestroyImmediate(mc.sharedMesh);
                Object.DestroyImmediate(go);
            }
        }

        private static float Halton(int i, int b)
        {
            float f = 1f, r = 0f;
            for (i += 1; i > 0; i /= b) { f /= b; r += f * (i % b); }
            return r;
        }

        // The sample points of a thing: evenly over the area of its near level's faces on a judged material, each with
        // its face's normal.
        private static void Sample(WorldExposureSettings s, Thing g, Twins twins, List<Vector3> pts, List<Vector3> nrm, out float each)
        {
            var a = new List<Vector3>(); var b = new List<Vector3>(); var c = new List<Vector3>(); var n = new List<Vector3>();
            var cum = new List<float>();
            float total = 0f;
            var bounds = new Bounds();
            bool first = true;
            foreach (MeshRenderer r in g.near)
            {
                if (first) { bounds = r.bounds; first = false; } else bounds.Encapsulate(r.bounds);
                Mesh mesh = r.GetComponent<MeshFilter>().sharedMesh;
                Vector3[] v = mesh.vertices;
                Matrix4x4 m = r.localToWorldMatrix;
                float flip = m.determinant < 0f ? -1f : 1f;
                for (int i = 0; i < v.Length; i++) v[i] = m.MultiplyPoint3x4(v[i]);
                Material[] ms = r.sharedMaterials;
                for (int sub = 0; sub < mesh.subMeshCount; sub++)
                {
                    Material mat = ms.Length > 0 ? ms[Mathf.Min(sub, ms.Length - 1)] : null;
                    if (mat == null || !twins.Has(mat) || mesh.GetTopology(sub) != MeshTopology.Triangles) continue;
                    int[] t = mesh.GetTriangles(sub);
                    for (int i = 0; i + 2 < t.Length; i += 3)
                    {
                        Vector3 pa = v[t[i]], pb = v[t[i + 1]], pc = v[t[i + 2]];
                        Vector3 cr = Vector3.Cross(pb - pa, pc - pa);
                        float ar = 0.5f * cr.magnitude;
                        if (ar < 1e-9f) continue;
                        total += ar;
                        a.Add(pa); b.Add(pb); c.Add(pc); n.Add(cr.normalized * flip); cum.Add(total);
                    }
                }
            }
            g.area = total;
            g.centre = bounds.center;
            int count = total > 0f ? Mathf.Clamp(Mathf.RoundToInt(total * s.density), s.minSamples, s.maxSamples) : 0;
            g.samples = count;
            each = count > 0 ? total / count : 0f;
            for (int k = 0; k < count; k++)
            {
                float u = (k + 0.5f) / count * total;
                int lo = 0, hi = cum.Count - 1;
                while (lo < hi) { int mid = (lo + hi) / 2; if (cum[mid] < u) lo = mid + 1; else hi = mid; }
                float su = Mathf.Sqrt(Halton(k, 2)), r2 = Halton(k, 3);
                pts.Add(a[lo] * (1f - su) + b[lo] * (su * (1f - r2)) + c[lo] * (su * r2));
                nrm.Add(n[lo]);
            }
        }

        private static string Measure(WorldExposureSettings s, WorldRainSettings rain, List<Thing> things, Twins twins, JObject note)
        {
            List<(Renderer r, int sub)> blockers = Blockers(rain);
            int layer = FreeLayer();
            if (layer < 0) return "No free layer for the rain's blockers: layers 23 to 31 are all named or in use";
            float sky = rain.top;
            (Vector3 way, float weight)[] ways = Ways(s);
            var sw = Stopwatch.StartNew();
            var ofCollider = new Dictionary<int, Renderer>();
            List<GameObject> made = BuildColliders(blockers, layer, ofCollider, out long tris);
            var thingOf = new Dictionary<Renderer, int>();
            for (int gi = 0; gi < things.Count; gi++) foreach (MeshRenderer r in things[gi].all) thingOf[r] = gi;
            bool backfaces = Physics.queriesHitBackfaces;
            Physics.queriesHitBackfaces = true;
            long rays = 0;
            const int Chunk = 1 << 20;
            var cmds = new NativeArray<RaycastCommand>(Chunk, Allocator.TempJob);
            var hits = new NativeArray<RaycastHit>(Chunk, Allocator.TempJob);
            var owner = new int[Chunk];
            var worth = new float[Chunk];
            try
            {
                var qp = new QueryParameters(1 << layer, false, QueryTriggerInteraction.Ignore, true);
                int fill = 0;
                void Flush()
                {
                    if (fill == 0) return;
                    RaycastCommand.ScheduleBatch(cmds.GetSubArray(0, fill), hits.GetSubArray(0, fill), 256, 1).Complete();
                    for (int i = 0; i < fill; i++)
                    {
                        int id = hits[i].colliderInstanceID;
                        bool own = id != 0 && ofCollider.TryGetValue(id, out Renderer by) && thingOf.TryGetValue(by, out int g2) && g2 == owner[i];
                        if (worth[i] < 0f) { if (id != 0 && !own) things[owner[i]].roofed -= worth[i]; }
                        else if (id == 0) things[owner[i]].arriving += worth[i];
                        else if (!own) things[owner[i]].others += worth[i];
                    }
                    rays += fill;
                    fill = 0;
                }
                var pts = new List<Vector3>(); var nrm = new List<Vector3>();
                for (int gi = 0; gi < things.Count; gi++)
                {
                    pts.Clear(); nrm.Clear();
                    Sample(s, things[gi], twins, pts, nrm, out float each);
                    for (int k = 0; k < pts.Count; k++)
                    {
                        // a roof over the air in front of the face counts as area (worth below 0)
                        Vector3 air = pts[k] + nrm[k] * s.roofProbe;
                        if (air.y < sky)
                        {
                            if (fill == Chunk) Flush();
                            cmds[fill] = new RaycastCommand(air, Vector3.up, qp, sky - air.y);
                            owner[fill] = gi; worth[fill] = -each;
                            fill++;
                        }
                        Vector3 o = pts[k] + nrm[k] * s.offFace;
                        foreach (var (way, weight) in ways)
                        {
                            float f = weight * Vector3.Dot(way, nrm[k]);
                            if (f <= 0f) continue;
                            things[gi].potential += f * each;
                            if (o.y >= sky) { things[gi].arriving += f * each; continue; }
                            if (fill == Chunk) Flush();
                            cmds[fill] = new RaycastCommand(o, way, qp, (sky - o.y) / way.y);
                            owner[fill] = gi; worth[fill] = f * each;
                            fill++;
                        }
                    }
                }
                Flush();
            }
            finally
            {
                cmds.Dispose(); hits.Dispose();
                Physics.queriesHitBackfaces = backfaces;
                DestroyColliders(made);
            }
            foreach (Thing g in things) g.dry = g.potential <= 0.0 || g.arriving / g.potential < s.dryBelow;
            note["blockingSubmeshes"] = blockers.Count;
            note["blockingTriangles"] = tris;
            note["rays"] = rays;
            note["seconds"] = Math.Round(sw.Elapsed.TotalSeconds, 1);
            return null;
        }

        private static double Open(Thing g) => g.potential > 0.0 ? g.arriving / g.potential : 0.0;
        private static double Roofed(Thing g) => g.area > 0f ? g.roofed / g.area : 0.0;
        private static double Others(Thing g) => g.potential > 0.0 ? g.others / g.potential : 0.0;

        private static void WriteReport(WorldExposureSettings s, float sky, List<Thing> things, string file)
        {
            var sb = new StringBuilder();
            int dry = things.Count(g => g.dry), rDry = things.Where(g => g.dry).Sum(g => g.all.Count), rAll = things.Sum(g => g.all.Count);
            sb.Append("{\n  \"tool\": \"world/exposure\", \"dry_below\": ").Append(s.dryBelow.ToString(CI)).Append(", \"sky\": ").Append(sky.ToString(CI))
              .Append(",\n  \"things\": ").Append(things.Count).Append(", \"dry\": ").Append(dry).Append(", \"renderers\": ").Append(rAll).Append(", \"renderers_dry\": ").Append(rDry)
              .Append(",\n  \"models\": {");
            int k = 0;
            foreach (var m in things.GroupBy(g => g.model).OrderBy(m => m.Key, StringComparer.Ordinal))
                sb.Append(k++ > 0 ? ", " : "").Append('"').Append(m.Key.Replace("\"", "'")).Append("\": [").Append(m.Count()).Append(", ").Append(m.Count(g => g.dry)).Append(']');
            sb.Append("},\n  \"list\": [\n");
            for (int i = 0; i < things.Count; i++)
            {
                Thing g = things[i];
                sb.Append("    {\"path\": \"").Append(g.path.Replace("\"", "'")).Append("\", \"model\": \"").Append(g.model.Replace("\"", "'")).Append("\", \"at\": [")
                  .Append(g.centre.x.ToString("F1", CI)).Append(", ").Append(g.centre.y.ToString("F1", CI)).Append(", ").Append(g.centre.z.ToString("F1", CI))
                  .Append("], \"area\": ").Append(g.area.ToString("F2", CI)).Append(", \"open\": ").Append(Open(g).ToString("F3", CI))
                  .Append(", \"roofed\": ").Append(Roofed(g).ToString("F3", CI)).Append(", \"others\": ").Append(Others(g).ToString("F3", CI))
                  .Append(", \"dry\": ").Append(g.dry ? "true" : "false").Append('}').Append(i + 1 < things.Count ? ",\n" : "\n");
            }
            sb.Append("  ]\n}\n");
            string dir = Path.GetDirectoryName(file);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(file, sb.ToString());
        }

        // world/exposure_scan and world/exposure_apply
        public static string Run(WorldExposureSettings s, bool write, int list, string report)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return MCPEnvelope.Error("The editor is in play mode", McpReason.InvalidParams, false);
            Twins twins = Pairs(s, out string fault);
            if (fault != null) return MCPEnvelope.Error(fault, McpReason.InvalidParams, false);
            WorldRainSettings rain = s.rain;
            if (rain == null)
            {
                rain = WorldToolsSettings.Find<WorldRainSettings>(null, out string error);
                if (rain == null) return MCPEnvelope.Error("What stops rain is the rain settings' list: " + error, McpReason.NotFound, false);
            }
            List<Thing> things = Things(twins);
            var result = new JObject();
            fault = Measure(s, rain, things, twins, result);
            if (fault != null) return MCPEnvelope.Error(fault, McpReason.InvalidParams, false);

            int toDry = 0, toWet = 0;
            var changes = new JArray();
            foreach (Thing g in things)
                foreach (MeshRenderer r in g.all)
                {
                    // What the renderer should show: its prefab's materials (its own, where it is no prefab's), a judged
                    // material changed for the twin the thing needs. Measured against the prefab, not against what the
                    // renderer shows: an override left from an earlier form of the model is put right.
                    Material[] was = r.sharedMaterials;
                    var src = PrefabUtility.GetCorrespondingObjectFromSource(r);
                    Material[] want = src != null ? src.sharedMaterials : (Material[])was.Clone();
                    for (int i = 0; i < want.Length; i++)
                        if (twins.Has(want[i])) want[i] = twins.Twin(want[i], g.dry);
                    if (was.SequenceEqual(want)) continue;
                    if (g.dry) toDry++; else toWet++;
                    if (changes.Count < list) changes.Add(new JObject { ["path"] = WorldSolids.PathOf(r.transform), ["to"] = g.dry ? "dry" : "wet" });
                    if (!write) continue;
                    if (src != null && want.SequenceEqual(src.sharedMaterials))
                    {
                        // back to what its prefab says: no override stays behind
                        PrefabUtility.RevertPropertyOverride(new SerializedObject(r).FindProperty("m_Materials"), InteractionMode.AutomatedAction);
                        if (r.sharedMaterials.SequenceEqual(want)) continue;
                    }
                    r.sharedMaterials = want;
                    if (src != null) PrefabUtility.RecordPrefabInstancePropertyModifications(r);
                    EditorUtility.SetDirty(r);
                }
            bool sceneChanged = write && toDry + toWet > 0;
            if (sceneChanged) EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());

            string file = report ?? s.reportPath;
            if (!string.IsNullOrEmpty(file)) WriteReport(s, rain.top, things, file);

            int dry = things.Count(g => g.dry);
            var models = new JObject();
            foreach (var m in things.GroupBy(g => g.model).OrderBy(m => m.Key, StringComparer.Ordinal))
                models[m.Key] = new JArray(m.Count(), m.Count(g => g.dry));
            var listed = new JArray();
            foreach (Thing g in things.Take(list))
                listed.Add(new JObject
                {
                    ["path"] = g.path, ["model"] = g.model, ["at"] = new JArray(Math.Round(g.centre.x, 1), Math.Round(g.centre.y, 1), Math.Round(g.centre.z, 1)),
                    ["area"] = Math.Round(g.area, 2), ["samples"] = g.samples, ["open"] = Math.Round(Open(g), 3), ["roofed"] = Math.Round(Roofed(g), 3),
                    ["others"] = Math.Round(Others(g), 3), ["dry"] = g.dry,
                });
            result["written"] = write;
            result["identical"] = toDry + toWet == 0;
            result["things"] = things.Count;
            result["dry"] = dry;
            result["renderers"] = things.Sum(g => g.all.Count);
            result["renderersDry"] = things.Where(g => g.dry).Sum(g => g.all.Count);
            result["toTheDryTwin"] = toDry;
            result["backToTheWetMaterial"] = toWet;
            result["sceneChanged"] = sceneChanged;
            result["top"] = rain.top;
            result["dryBelow"] = s.dryBelow;
            if (!string.IsNullOrEmpty(file)) result["report"] = file;
            result["changes"] = changes;
            result["models"] = models;
            result["list"] = listed;
            return MCPJson.Ok(result);
        }
    }
}
