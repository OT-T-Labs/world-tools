using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using Newtonsoft.Json.Linq;
using OTTLabs.Editor.MCP;
using Unity.Collections;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace OTTLabs.Editor.World
{
    /// <summary>
    /// The refill of light volume voxels that hold no light anyone should read. A lightmapper bakes every voxel of a
    /// volume like a light probe, so the voxels inside furniture, walls and slabs come out black (or lit by a lamp
    /// hidden in a slot), and the trilinear lookup pulls them into the surfaces beside them.
    ///
    /// A voxel is invalid when it lies inside a solid (four or more of its six axis rays hit a back face first), in a
    /// hollow of one piece of furniture (all six rays end on a surface, five on the same solid, floor to ceiling under
    /// 1.2 m, and all within the cavity length, or lower than 0.5 m whatever its length), or in a closed void shell.
    /// It takes the light of the sides it is near: along every axis the first valid voxel past the first surface,
    /// weighted 1 / distance to that surface squared. A refill may cross two front faces (a worktop on a carcass top).
    /// Voxels with no such side take the mean of their refilled neighbours in a few more passes. A voxel that only the
    /// outside reads (one of its surfaces within a voxel faces the open air and none faces a room, or it lies outside
    /// every room, and no voxel beside it is room air) never takes a voxel inside a room.
    ///
    /// The voxels a plant's surfaces read are free air, but a plant is a shadow caster and darkens them: they take the
    /// light of the free air around the plant, shell by shell inwards and never across a surface, unless they are as
    /// bright as that air already.
    ///
    /// The result goes back into the lightmapper's volume textures in place. Valid voxels never change and every value
    /// is rounded to the textures' precision at once, so a second run writes the same textures.
    /// </summary>
    internal static class WorldLightVolumes
    {
        // the six axes in the volume's grid: up, down, right, left, forward, back
        private static readonly Vector3Int[] Steps = { Vector3Int.up, Vector3Int.down, Vector3Int.right, Vector3Int.left, new Vector3Int(0, 0, 1), new Vector3Int(0, 0, -1) };
        private const float RayLength = 60f;
        private const int MaxHits = 6;                  // surfaces looked at along one refill segment
        private const int MaxFront = 2;                 // front faces a refill segment may cross
        private const int MaxSteps = 6;                 // voxels walked along an axis to the first valid one past the first surface
        private const int MaxRounds = 4;                // side rounds for the outdoor voxels: a refilled voxel is a source in the next
        private const float Skin = 0.03f;               // how far past a surface its side of the world is tested
        private const float CavityHeight = 1.2f;        // floor to ceiling of a hollow inside furniture
        private const float LowHollow = 0.5f;           // below this a hollow counts whatever its length
        private const byte Valid = 0, Solid = 1, Cavity = 2, Void = 3, Foliage = 4;
        private const int FoliagePasses = 16;           // shells walked inwards from the free air around a plant
        private static readonly string[] KindNames = { "valid", "solid", "cavity", "void", "foliage" };

        // the 26 neighbours, weighted 1 / distance in voxels
        private static readonly (Vector3Int o, float w)[] Neighbours =
            (from x in new[] { -1, 0, 1 } from y in new[] { -1, 0, 1 } from z in new[] { -1, 0, 1 }
             where x != 0 || y != 0 || z != 0
             select (new Vector3Int(x, y, z), 1f / Mathf.Sqrt(x * x + y * y + z * z))).ToArray();

        // ------------------------------------------------------------------ the volumes

        // One baked volume: the lightmapper's three textures and its voxel centres, min + (i + 0.5) * size / resolution,
        // turned about the bounds' centre with the volume's rotation.
        private sealed class Volume
        {
            public string name;
            public Texture3D[] tex;
            public int w, h, d;
            public Vector3 min, step, center;
            public Quaternion rot;
            public Bounds box;
            public int Count => w * h * d;
            public Vector3Int Cell(int i) { return new Vector3Int(i % w, i / w % h, i / (w * h)); }
            public bool In(Vector3Int c) { return c.x >= 0 && c.y >= 0 && c.z >= 0 && c.x < w && c.y < h && c.z < d; }
            public int Index(Vector3Int c) { return (c.z * h + c.y) * w + c.x; }
            public Vector3 Pos(int i)
            {
                Vector3Int c = Cell(i);
                var p = new Vector3(min.x + (c.x + 0.5f) * step.x, min.y + (c.y + 0.5f) * step.y, min.z + (c.z + 0.5f) * step.z);
                return rot * (p - center) + center;
            }
            public Vector3 Axis(int a) { return rot * (Vector3)Steps[a]; }
            public float StepLength(int a) { return a < 2 ? step.y : a < 4 ? step.x : step.z; }
        }

        // The volumes are VRC Light Volumes components with a Bakery volume each. Both are read by name, so the
        // package compiles without either.
        private static List<Volume> Volumes(JArray skipped, out string fault)
        {
            fault = null;
            var list = new List<Volume>();
            Type volumeType = OTTLabsMCPEditorUtil.FindTypeInAll("VRCLightVolumes.LightVolume");
            if (volumeType == null) { fault = "VRC Light Volumes is not installed"; return list; }
            FieldInfo bake = volumeType.GetField("Bake"), bakery = volumeType.GetField("BakeryVolume");
            if (bake == null || bakery == null) { fault = "This version of VRC Light Volumes has no Bake or BakeryVolume field (Bakery not installed?)"; return list; }
            foreach (Object found in Object.FindObjectsByType(volumeType, FindObjectsInactive.Include, FindObjectsSortMode.None).OrderBy(o => o.name, StringComparer.Ordinal))
            {
                var lv = (Component)found;
                var bv = bakery.GetValue(lv) as Component;
                if (!(bool)bake.GetValue(lv) || bv == null) continue;
                Type bt = bv.GetType();
                var tex = new[] { "bakedTexture0", "bakedTexture1", "bakedTexture2" }.Select(n => bt.GetField(n)?.GetValue(bv) as Texture3D).ToArray();
                if (tex.Any(t => t == null)) { skipped.Add(lv.name + ": not baked"); continue; }
                if (bt.GetField("rotateAroundY")?.GetValue(bv) is bool aroundY && aroundY) { skipped.Add(lv.name + ": volumes turned about y alone are not handled"); continue; }
                // half floats hold linear SH in every channel, so voxels average channel by channel
                if (tex.Any(t => t.format != TextureFormat.RGBAHalf || !t.isReadable || t.width != tex[0].width ||
                                 t.height != tex[0].height || t.depth != tex[0].depth))
                { skipped.Add(lv.name + ": textures not readable RGBAHalf of one size"); continue; }
                var b = (Bounds)bt.GetField("bounds").GetValue(bv);
                bool turned = bt.GetField("_rotateAroundXYZ")?.GetValue(bv) is bool xyz && xyz;
                var v = new Volume
                {
                    name = lv.name, tex = tex, w = tex[0].width, h = tex[0].height, d = tex[0].depth,
                    min = b.min, center = b.center, rot = turned ? bv.transform.rotation : Quaternion.identity,
                    step = new Vector3(b.size.x / tex[0].width, b.size.y / tex[0].height, b.size.z / tex[0].depth),
                };
                v.box = new Bounds(v.Pos(0), Vector3.zero);
                foreach (int x in new[] { 0, v.w - 1 }) foreach (int y in new[] { 0, v.h - 1 }) foreach (int z in new[] { 0, v.d - 1 })
                    v.box.Encapsulate(v.Pos(v.Index(new Vector3Int(x, y, z))));
                v.box.Expand(1f);
                list.Add(v);
            }
            if (list.Count == 0) fault = "No baked light volumes with readable half-float textures" + (skipped.Count > 0 ? ": " + string.Join("; ", skipped) : "");
            return list;
        }

        // the solids of every volume as mesh colliders in a preview physics scene: nothing in the edited scene changes
        private static Scene Colliders(List<Volume> vols, WorldLightVolumesSettings s, Dictionary<int, string> owner)
        {
            Scene scene = EditorSceneManager.NewPreviewScene();
            Bounds all = vols[0].box;
            foreach (Volume v in vols) all.Encapsulate(v.box);
            foreach (MeshRenderer r in WorldSolids.In(all, s.skipRoots))
            {
                var go = new GameObject(r.name) { hideFlags = HideFlags.HideAndDontSave };
                SceneManager.MoveGameObjectToScene(go, scene);
                go.transform.SetPositionAndRotation(r.transform.position, r.transform.rotation);
                go.transform.localScale = r.transform.lossyScale;
                var mc = go.AddComponent<MeshCollider>();
                mc.sharedMesh = r.GetComponent<MeshFilter>().sharedMesh;
                owner[mc.GetInstanceID()] = WorldSolids.PathOf(r.transform);
            }
            Physics.SyncTransforms();
            return scene;
        }

        // ------------------------------------------------------------------ rooms

        [Serializable] private class BoxList { public WorldLightVolumesSettings.Box[] indoors; }

        private static WorldLightVolumesSettings.Box[] Rooms(WorldLightVolumesSettings s, out string fault)
        {
            fault = null;
            var boxes = new List<WorldLightVolumesSettings.Box>(s.indoors ?? new WorldLightVolumesSettings.Box[0]);
            if (!string.IsNullOrEmpty(s.indoorsPath))
            {
                if (!File.Exists(s.indoorsPath)) { fault = "The light volume settings name a rooms file that is missing: " + s.indoorsPath; return null; }
                var doc = JsonUtility.FromJson<BoxList>(File.ReadAllText(s.indoorsPath));
                if (doc?.indoors != null) boxes.AddRange(doc.indoors);
            }
            return boxes.ToArray();
        }

        private static bool Indoors(WorldLightVolumesSettings.Box[] rooms, Vector3 p)
        {
            foreach (WorldLightVolumesSettings.Box b in rooms)
                if (p.x >= b.min.x && p.x <= b.max.x && p.y >= b.min.y && p.y <= b.max.y && p.z >= b.min.z && p.z <= b.max.z) return true;
            return false;
        }

        // ------------------------------------------------------------------ what each voxel is

        // The kind of every voxel and its six axis distances to the first surface (+infinity: none).
        private static byte[] Classify(Volume v, PhysicsScene ps, List<(string name, Bounds box)> voids, Dictionary<int, string> owner,
            WorldLightVolumesSettings.Box[] rooms, float cavity, float[] dist, Dictionary<string, int> byOwner, bool[] outdoor)
        {
            int n = v.Count;
            var kind = new byte[n];
            var qp = new QueryParameters(~0, false, QueryTriggerInteraction.Ignore, true);
            const int Batch = 1 << 15;
            var cmds = new NativeArray<RaycastCommand>(Batch * 6, Allocator.TempJob);
            var hits = new NativeArray<RaycastHit>(Batch * 6, Allocator.TempJob);
            try
            {
                for (int start = 0; start < n; start += Batch)
                {
                    int m = Mathf.Min(Batch, n - start);
                    for (int k = 0; k < m; k++)
                    {
                        Vector3 p = v.Pos(start + k);
                        for (int a = 0; a < 6; a++) cmds[k * 6 + a] = new RaycastCommand(ps, p, v.Axis(a), qp, RayLength);
                    }
                    RaycastCommand.ScheduleBatch(cmds.GetSubArray(0, m * 6), hits.GetSubArray(0, m * 6), 256, 1).Complete();
                    for (int k = 0; k < m; k++)
                    {
                        int i = start + k, back = 0, firstBack = 0, one = 0, same = 0;
                        float far = 0f;
                        bool facesOut = false, facesIn = false;
                        for (int a = 0; a < 6; a++)
                        {
                            RaycastHit hit = hits[k * 6 + a];
                            if (hit.colliderInstanceID == 0) { dist[i * 6 + a] = float.PositiveInfinity; far = float.PositiveInfinity; continue; }
                            dist[i * 6 + a] = hit.distance;
                            far = Mathf.Max(far, hit.distance);
                            if (Vector3.Dot(hit.normal, v.Axis(a)) > 0f)
                            {
                                back++; if (firstBack == 0) firstBack = hit.colliderInstanceID;
                                // a surface within one voxel reads this voxel: which side of the world does it face?
                                if (hit.distance < v.StepLength(a))
                                {
                                    if (Indoors(rooms, hit.point + v.Axis(a) * Skin)) facesIn = true; else facesOut = true;
                                }
                            }
                            int count = 0;
                            for (int b = 0; b < 6; b++) if (hits[k * 6 + b].colliderInstanceID == hit.colliderInstanceID) count++;
                            if (count > same) { same = count; one = hit.colliderInstanceID; }
                        }
                        string by = null;
                        if (back >= 4) { kind[i] = Solid; by = owner.TryGetValue(firstBack, out string o) ? o : "?"; }
                        // A hollow inside one piece of furniture: every axis ends on a surface, five of them on the same
                        // solid (a separate door may close the sixth), the space is far lower than a room, and close by,
                        // or as low as a plinth whatever its length.
                        else if (same >= 5 && !float.IsInfinity(far) && dist[i * 6] + dist[i * 6 + 1] < CavityHeight &&
                                 (far < cavity || dist[i * 6] + dist[i * 6 + 1] < LowHollow))
                        { kind[i] = Cavity; by = (owner.TryGetValue(one, out string o) ? o : "?") + " (cavity)"; }
                        else
                        {
                            Vector3 p = v.Pos(i);
                            foreach (var shell in voids) if (shell.box.Contains(p)) { kind[i] = Void; by = shell.name; break; }
                        }
                        if (by != null) byOwner[by] = byOwner.TryGetValue(by, out int c) ? c + 1 : 1;
                        outdoor[i] = kind[i] != Valid && !facesIn && (facesOut || !Indoors(rooms, v.Pos(i)));
                    }
                }
            }
            finally { cmds.Dispose(); hits.Dispose(); }
            // room air next to it: something indoors may read the voxel after all
            for (int i = 0; i < n; i++)
            {
                if (!outdoor[i]) continue;
                Vector3Int cell = v.Cell(i);
                foreach (var (o, w) in Neighbours)
                {
                    Vector3Int q = cell + o;
                    if (!v.In(q)) continue;
                    int j = v.Index(q);
                    if (kind[j] == Valid && Indoors(rooms, v.Pos(j))) { outdoor[i] = false; break; }
                }
            }
            return kind;
        }

        // The voxels a plant reads: the eight around every point of its surfaces, sampled at half a voxel. Only
        // free-air voxels change kind; the ones inside walls stay solid and refill as such.
        private static int MarkFoliage(Volume v, byte[] kind, HashSet<string> shaders, Dictionary<string, int> byPlant)
        {
            bool IsFoliage(Material m) => m != null && m.shader != null && shaders.Contains(m.shader.name);
            int marked = 0;
            Quaternion inv = Quaternion.Inverse(v.rot);
            foreach (MeshRenderer r in Object.FindObjectsByType<MeshRenderer>(FindObjectsInactive.Exclude, FindObjectsSortMode.InstanceID))
            {
                if (!r.enabled || !v.box.Intersects(r.bounds) || WorldSolids.EditorOnly(r.transform)) continue;
                Material[] mats = r.sharedMaterials;
                if (!mats.Any(IsFoliage)) continue;
                var mf = r.GetComponent<MeshFilter>();
                Mesh mesh = mf != null ? mf.sharedMesh : null;
                if (mesh == null) continue;
                Matrix4x4 l2w = r.transform.localToWorldMatrix;
                Vector3[] g = mesh.vertices;              // to grid coordinates: voxel centre i sits at i
                for (int k = 0; k < g.Length; k++)
                {
                    Vector3 p = inv * (l2w.MultiplyPoint3x4(g[k]) - v.center) + v.center - v.min;
                    g[k] = new Vector3(p.x / v.step.x - 0.5f, p.y / v.step.y - 0.5f, p.z / v.step.z - 0.5f);
                }
                int before = marked;
                for (int s = 0; s < mesh.subMeshCount; s++)
                {
                    if (!IsFoliage(mats[Mathf.Min(s, mats.Length - 1)])) continue;
                    int[] t = mesh.GetTriangles(s);
                    for (int k = 0; k < t.Length; k += 3)
                    {
                        Vector3 a = g[t[k]], ab = g[t[k + 1]] - a, ac = g[t[k + 2]] - a;
                        int n = Mathf.Clamp(Mathf.CeilToInt(Mathf.Max(ab.magnitude, ac.magnitude, (ab - ac).magnitude) * 2f), 1, 256);
                        for (int i = 0; i <= n; i++)
                            for (int j = 0; j <= n - i; j++)
                                marked += MarkAround(v, kind, a + ab * ((float)i / n) + ac * ((float)j / n));
                    }
                }
                if (marked > before) byPlant[WorldSolids.PathOf(r.transform)] = marked - before;
            }
            return marked;
        }

        private static int MarkAround(Volume v, byte[] kind, Vector3 g)
        {
            int x0 = Mathf.FloorToInt(g.x), y0 = Mathf.FloorToInt(g.y), z0 = Mathf.FloorToInt(g.z), n = 0;
            if (x0 < -1 || y0 < -1 || z0 < -1 || x0 >= v.w || y0 >= v.h || z0 >= v.d) return 0;
            for (int z = Mathf.Max(z0, 0); z <= z0 + 1 && z < v.d; z++)
                for (int y = Mathf.Max(y0, 0); y <= y0 + 1 && y < v.h; y++)
                    for (int x = Mathf.Max(x0, 0); x <= x0 + 1 && x < v.w; x++)
                    {
                        int i = (z * v.h + y) * v.w + x;
                        if (kind[i] == Valid) { kind[i] = Foliage; n++; }
                    }
            return n;
        }

        // ------------------------------------------------------------------ the refill

        // Per segment from a voxel to a source voxel: true when it crosses at most MaxFront front faces (a back face is
        // leaving a solid). open: true only when no surface at all lies between the two.
        private static bool[] Clear(Volume v, List<(int i, int j, float w)> pairs, PhysicsScene ps, bool open = false)
        {
            var clear = new bool[pairs.Count];
            var qp = new QueryParameters(~0, true, QueryTriggerInteraction.Ignore, true);
            const int Batch = 1 << 15;
            var cmds = new NativeArray<RaycastCommand>(Batch, Allocator.TempJob);
            var hits = new NativeArray<RaycastHit>(Batch * MaxHits, Allocator.TempJob);
            try
            {
                for (int start = 0; start < pairs.Count; start += Batch)
                {
                    int m = Mathf.Min(Batch, pairs.Count - start);
                    for (int k = 0; k < m; k++)
                    {
                        Vector3 a = v.Pos(pairs[start + k].i), dir = v.Pos(pairs[start + k].j) - a;
                        float len = dir.magnitude;
                        cmds[k] = new RaycastCommand(ps, a, dir / len, qp, len);
                    }
                    RaycastCommand.ScheduleBatch(cmds.GetSubArray(0, m), hits.GetSubArray(0, m * MaxHits), 64, MaxHits).Complete();
                    for (int k = 0; k < m; k++)
                    {
                        Vector3 dir = cmds[k].direction;
                        int front = 0, any = 0;
                        for (int s = 0; s < MaxHits; s++)
                        {
                            RaycastHit hit = hits[k * MaxHits + s];
                            if (hit.colliderInstanceID == 0) break;                    // a command's hits come first
                            any++;
                            if (Vector3.Dot(hit.normal, dir) < 0f) front++;
                        }
                        clear[start + k] = open ? any == 0 : front <= MaxFront;
                    }
                }
            }
            finally { cmds.Dispose(); hits.Dispose(); }
            return clear;
        }

        // weighted means of the clear pairs into the invalid voxels that got any; returns how many were filled
        private static int Blend(Volume v, List<(int i, int j, float w)> pairs, bool[] clear, Color[][] c, bool[] valid, ref int blocked)
        {
            int n = v.Count;
            var acc = new Color[3][];
            for (int t = 0; t < 3; t++) acc[t] = new Color[n];
            var wsum = new float[n];
            for (int k = 0; k < pairs.Count; k++)
            {
                if (!clear[k]) { blocked++; continue; }
                var (i, j, w) = pairs[k];
                for (int t = 0; t < 3; t++) acc[t][i] += c[t][j] * w;
                wsum[i] += w;
            }
            int filled = 0;
            for (int i = 0; i < n; i++)
            {
                if (valid[i] || wsum[i] <= 0f) continue;
                // at the textures' precision at once: every later shell, the brighter-than test and the next run then
                // see exactly what is stored, so a second run writes the same bytes
                for (int t = 0; t < 3; t++) c[t][i] = Half(acc[t][i] / wsum[i]);
                valid[i] = true;
                filled++;
            }
            return filled;
        }

        private static float Lum(Color k) { return 0.2126f * k.r + 0.7152f * k.g + 0.0722f * k.b; }
        private static float Half(float x) { return Mathf.HalfToFloat(Mathf.FloatToHalf(x)); }
        private static Color Half(Color k) { return new Color(Half(k.r), Half(k.g), Half(k.b), Half(k.a)); }

        // The voxels a plant reads take the light of the free air around it, shell by shell inwards, never across a
        // surface. A plant's shadow only darkens: a voxel as bright as that air, or brighter, keeps its baked light.
        private static JObject FillFoliage(Volume v, byte[] kind, Color[][] c, PhysicsScene ps)
        {
            int n = v.Count, blocked = 0, total = 0, reached = 0, pass = 0;
            bool[] done = kind.Select(k => k == Valid).ToArray();
            Color[][] baked = c.Select(t => (Color[])t.Clone()).ToArray();
            for (int i = 0; i < n; i++) if (kind[i] == Foliage) total++;
            var pairs = new List<(int i, int j, float w)>();
            for (; pass < FoliagePasses; pass++)
            {
                pairs.Clear();
                for (int i = 0; i < n; i++)
                {
                    if (kind[i] != Foliage || done[i]) continue;
                    Vector3Int cell = v.Cell(i);
                    foreach (var (o, w) in Neighbours)
                    {
                        Vector3Int q = cell + o;
                        if (v.In(q) && done[v.Index(q)]) pairs.Add((i, v.Index(q), w));
                    }
                }
                if (pairs.Count == 0) break;
                int got = Blend(v, pairs, Clear(v, pairs, ps, true), c, done, ref blocked);
                if (got == 0) break;
                reached += got;
            }
            var ratio = new List<float>();
            double sumWas = 0, sumNow = 0;
            int kept = 0;
            for (int i = 0; i < n; i++)
            {
                if (kind[i] != Foliage || !done[i]) continue;
                float was = Lum(baked[0][i]), now = Lum(c[0][i]);
                if (was >= now) { for (int t = 0; t < 3; t++) c[t][i] = baked[t][i]; kept++; continue; }
                sumWas += was; sumNow += now;
                ratio.Add(was / now);
            }
            ratio.Sort();
            int took = ratio.Count;
            return new JObject
            {
                ["voxels"] = total,
                ["tookTheAirsLight"] = took,
                ["meanBefore"] = took > 0 ? Math.Round(sumWas / took, 4) : 0,
                ["meanAfter"] = took > 0 ? Math.Round(sumNow / took, 4) : 0,
                ["bakedOverAir"] = new JObject
                {
                    ["p10"] = took > 0 ? Math.Round(ratio[took / 10], 2) : 0, ["p50"] = took > 0 ? Math.Round(ratio[took / 2], 2) : 0,
                    ["p90"] = took > 0 ? Math.Round(ratio[took * 9 / 10], 2) : 0,
                },
                ["keptTheirOwn"] = kept,
                ["notReached"] = total - reached,
                ["shells"] = pass,
            };
        }

        private static JObject Fill(Volume v, byte[] kind, float[] dist, bool[] outdoor, WorldLightVolumesSettings.Box[] rooms, Color[][] c, PhysicsScene ps, int passes)
        {
            int n = v.Count, blocked = 0, segments = 0, sides = 0, kept = 0;
            bool[] valid = kind.Select(k => k == Valid || k == Foliage).ToArray();   // the foliage voxels were refilled before
            var indoor = new bool[n];
            for (int i = 0; i < n; i++) indoor[i] = Indoors(rooms, v.Pos(i));
            // The sides: along each axis the first valid voxel past the first surface, weight 1 / distance to that
            // surface squared. After the first round only the outdoor voxels try again, with the voxels refilled so
            // far as sources.
            var pairs = new List<(int i, int j, float w)>();
            for (int round = 0; round < MaxRounds; round++)
            {
                pairs.Clear();
                for (int i = 0; i < n; i++)
                {
                    if (valid[i] || round > 0 && !outdoor[i]) continue;
                    Vector3Int cell = v.Cell(i);
                    for (int a = 0; a < 6; a++)
                    {
                        float d = dist[i * 6 + a];
                        if (float.IsInfinity(d)) continue;
                        for (int s = 1; s <= MaxSteps; s++)
                        {
                            Vector3Int q = cell + Steps[a] * s;
                            if (!v.In(q)) break;
                            int j = v.Index(q);
                            if (s * v.StepLength(a) <= d || !valid[j]) continue;
                            if (outdoor[i] && indoor[j]) { if (round == 0) kept++; break; }
                            float dd = Mathf.Max(d, 0.05f);
                            pairs.Add((i, j, 1f / (dd * dd)));
                            break;
                        }
                    }
                }
                if (pairs.Count == 0) break;
                segments += pairs.Count;
                int got = Blend(v, pairs, Clear(v, pairs, ps), c, valid, ref blocked);
                if (got == 0) break;
                sides += got;
            }
            // the rest from their refilled neighbours
            var byPass = new JArray();
            for (int it = 0; it < passes; it++)
            {
                pairs.Clear();
                for (int i = 0; i < n; i++)
                {
                    if (valid[i]) continue;
                    Vector3Int cell = v.Cell(i);
                    foreach (var (o, w) in Neighbours)
                    {
                        Vector3Int q = cell + o;
                        if (!v.In(q)) continue;
                        int j = v.Index(q);
                        if (valid[j] && !(outdoor[i] && indoor[j])) pairs.Add((i, j, w));
                    }
                }
                if (pairs.Count == 0) break;
                segments += pairs.Count;
                byPass.Add(Blend(v, pairs, Clear(v, pairs, ps), c, valid, ref blocked));
            }
            return new JObject
            {
                ["fromTheirSides"] = sides,
                ["fromNeighboursByPass"] = byPass,
                ["left"] = valid.Count(b => !b),
                ["segments"] = segments,
                ["segmentsBlocked"] = blocked,
                ["readFromOutsideOnly"] = outdoor.Count(b => b),
                ["indoorSidesKeptOut"] = kept,
            };
        }

        private static JArray Top(IEnumerable<KeyValuePair<string, int>> counts, int take)
        {
            var list = new JArray();
            foreach (var kv in counts.OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key, StringComparer.Ordinal).Take(take))
                list.Add(new JObject { ["path"] = kv.Key, ["voxels"] = kv.Value });
            return list;
        }

        // what a refill holds, as one number a volume: the same scene and settings give the same
        private static string Hash(Color[][] c)
        {
            using (var md5 = MD5.Create())
            {
                var bytes = new byte[c[0].Length * 16];
                foreach (Color[] t in c)
                {
                    for (int i = 0; i < t.Length; i++)
                    {
                        Buffer.BlockCopy(BitConverter.GetBytes(t[i].r), 0, bytes, i * 16, 4);
                        Buffer.BlockCopy(BitConverter.GetBytes(t[i].g), 0, bytes, i * 16 + 4, 4);
                        Buffer.BlockCopy(BitConverter.GetBytes(t[i].b), 0, bytes, i * 16 + 8, 4);
                        Buffer.BlockCopy(BitConverter.GetBytes(t[i].a), 0, bytes, i * 16 + 12, 4);
                    }
                    md5.TransformBlock(bytes, 0, bytes.Length, null, 0);
                }
                md5.TransformFinalBlock(new byte[0], 0, 0);
                return BitConverter.ToString(md5.Hash).Replace("-", "").ToLowerInvariant();
            }
        }

        /// <summary>
        /// Classifies every voxel and, with refill, computes the refill. With write it goes into the textures and the
        /// atlas is packed again; without, the answer says how it differs from what the textures hold.
        /// </summary>
        public static string Run(WorldLightVolumesSettings s, bool refill, bool write, int passes, float cavity, bool outdoorOnly, bool foliage, bool atlas)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return MCPEnvelope.Error("Stop play mode first", McpReason.InvalidParams, false);
            var skipped = new JArray();
            List<Volume> vols = Volumes(skipped, out string fault);
            if (fault != null) return MCPEnvelope.Error(fault, McpReason.NotFound, false);
            WorldLightVolumesSettings.Box[] rooms = Rooms(s, out fault);
            if (fault != null) return MCPEnvelope.Error(fault, McpReason.NotFound, false);
            var shaders = new HashSet<string>(s.foliageShaders ?? new string[0]);
            var owner = new Dictionary<int, string>();
            Stopwatch watch = Stopwatch.StartNew();
            Scene scene = Colliders(vols, s, owner);
            var volumes = new JArray();
            bool identical = true, wrote = false;
            try
            {
                PhysicsScene ps = scene.GetPhysicsScene();
                var voids = (s.voidShells ?? new string[0]).Select(p => MCPValueConverter.FindSceneObject(p)?.GetComponent<Renderer>()).Where(r => r != null)
                    .Select(r => (name: WorldSolids.PathOf(r.transform), box: r.bounds)).ToList();
                foreach (Volume v in vols)
                {
                    var byOwner = new Dictionary<string, int>();
                    var dist = new float[v.Count * 6];
                    var outdoor = new bool[v.Count];
                    byte[] kind = Classify(v, ps, voids, owner, rooms, cavity, dist, byOwner, outdoor);
                    var report = new JObject
                    {
                        ["name"] = v.name,
                        ["size"] = new JArray(v.w, v.h, v.d),
                        ["voxels"] = v.Count,
                        ["insideSolids"] = kind.Count(k => k == Solid),
                        ["inCavities"] = kind.Count(k => k == Cavity),
                        ["inVoidShells"] = kind.Count(k => k == Void),
                        ["bySolid"] = Top(byOwner, 14),
                    };
                    var byPlant = new Dictionary<string, int>();
                    int marked = foliage ? MarkFoliage(v, kind, shaders, byPlant) : 0;
                    report["readByGreenery"] = marked;
                    report["byPlant"] = Top(byPlant, 14);
                    volumes.Add(report);
                    if (!refill && marked == 0) continue;
                    Color[][] c = v.tex.Select(t => t.GetPixels()).ToArray();
                    Color[][] stored = c.Select(t => (Color[])t.Clone()).ToArray();
                    if (marked > 0) report["greenery"] = FillFoliage(v, kind, c, ps);
                    if (!refill) continue;
                    report["refill"] = Fill(v, kind, dist, outdoor, rooms, c, ps, passes);
                    if (outdoorOnly)
                        for (int i = 0; i < v.Count; i++)
                            if (!outdoor[i]) for (int t = 0; t < 3; t++) c[t][i] = stored[t][i];
                    int differ = 0;
                    float largest = 0f;
                    var differing = new List<(float d, int i)>();
                    for (int i = 0; i < v.Count; i++)
                    {
                        float most = 0f;
                        for (int t = 0; t < 3; t++)
                        {
                            Color a = c[t][i], b = stored[t][i];
                            float d = Mathf.Max(Mathf.Max(Mathf.Abs(a.r - b.r), Mathf.Abs(a.g - b.g)), Mathf.Max(Mathf.Abs(a.b - b.b), Mathf.Abs(a.a - b.a)));
                            most = Mathf.Max(most, d);
                        }
                        if (most <= 0f) continue;
                        differ++;
                        largest = Mathf.Max(largest, most);
                        differing.Add((most, i));
                    }
                    // where to look: the voxels that change most, with the light they hold and would hold
                    var where = new JArray();
                    foreach (var (d, i) in differing.OrderByDescending(x => x.d).ThenBy(x => x.i).Take(6))
                    {
                        Vector3Int cell = v.Cell(i);
                        Vector3 at = v.Pos(i);
                        where.Add(new JObject
                        {
                            ["voxel"] = new JArray(cell.x, cell.y, cell.z),
                            ["centre"] = new JArray(Math.Round(at.x, 2), Math.Round(at.y, 2), Math.Round(at.z, 2)),
                            ["kind"] = KindNames[kind[i]],
                            ["difference"] = Math.Round(d, 4),
                            ["lightStored"] = Math.Round(Lum(stored[0][i]), 4),
                            ["lightRefilled"] = Math.Round(Lum(c[0][i]), 4),
                        });
                    }
                    report["hash"] = Hash(c);
                    report["stored"] = new JObject { ["voxelsThatDiffer"] = differ, ["largestDifference"] = largest, ["largest"] = where };
                    if (differ > 0) identical = false;
                    if (!write || differ == 0) continue;
                    for (int t = 0; t < 3; t++)
                    {
                        v.tex[t].SetPixels(c[t]);
                        v.tex[t].Apply(false);
                        EditorUtility.SetDirty(v.tex[t]);
                        AssetDatabase.SaveAssetIfDirty(v.tex[t]);
                    }
                    report["written"] = new JArray(v.tex.Select(t => AssetDatabase.GetAssetPath(t)));
                    wrote = true;
                }
            }
            finally { EditorSceneManager.ClosePreviewScene(scene); }
            // The sums come first: a log that keeps only the head of an answer still says what happened.
            var result = new JObject();
            if (refill)
            {
                result["written"] = wrote;
                result["identical"] = identical;
                // the editor's light volume globals follow a new atlas only after a domain reload
                if (wrote && atlas) result["atlas"] = RegenerateAtlas();
            }
            long sumVoxels = 0, sumInside = 0, sumHollow = 0, sumChanged = 0, sumLeft = 0;
            foreach (JToken row in volumes)
            {
                sumVoxels += row["voxels"]?.Value<long>() ?? 0;
                sumInside += row["insideSolids"]?.Value<long>() ?? 0;
                sumHollow += row["inCavities"]?.Value<long>() ?? 0;
                sumChanged += row["stored"]?["voxelsThatDiffer"]?.Value<long>() ?? 0;
                sumLeft += row["refill"]?["left"]?.Value<long>() ?? 0;
            }
            result["voxels"] = sumVoxels;
            result["insideSolids"] = sumInside;
            result["inCavities"] = sumHollow;
            if (refill)
            {
                result["voxelsThatDiffer"] = sumChanged;
                result["left"] = sumLeft;
            }
            result["seconds"] = Math.Round(watch.Elapsed.TotalSeconds, 1);
            result["solids"] = owner.Count;
            result["cavity"] = cavity;
            result["rooms"] = rooms.Length;
            result["skipped"] = skipped;
            result["volumes"] = volumes;
            return MCPJson.Ok(result);
        }

        /// <summary>Asks VRC Light Volumes to pack its atlas again. It writes the asset a few editor ticks later.</summary>
        public static string RegenerateAtlas()
        {
            Type setupType = OTTLabsMCPEditorUtil.FindTypeInAll("VRCLightVolumes.LightVolumeSetup");
            if (setupType == null) return "VRC Light Volumes is not installed";
            Object setup = Object.FindObjectsByType(setupType, FindObjectsInactive.Include, FindObjectsSortMode.None).FirstOrDefault();
            if (setup == null) return "no LightVolumeSetup in the scene";
            MethodInfo generate = setupType.GetMethod("GenerateAtlas", Type.EmptyTypes);
            if (generate == null) return "this version of VRC Light Volumes has no GenerateAtlas";
            generate.Invoke(setup, null);
            return "atlas generation started";
        }

        /// <summary>Where VRC Light Volumes writes the atlas of the active scene.</summary>
        public static string AtlasPath()
        {
            Scene scene = SceneManager.GetActiveScene();
            if (string.IsNullOrEmpty(scene.path)) return null;
            return Path.GetDirectoryName(scene.path).Replace('\\', '/') + "/" + scene.name + "/VRCLightVolumes/LightVolumeAtlas.asset";
        }

        /// <summary>The newest write time of the lightmap files the active scene shows, or null when it shows none.</summary>
        public static DateTime? NewestLightmap()
        {
            DateTime? newest = null;
            foreach (LightmapData map in LightmapSettings.lightmaps)
            {
                string path = map.lightmapColor != null ? AssetDatabase.GetAssetPath(map.lightmapColor) : null;
                if (string.IsNullOrEmpty(path) || !File.Exists(path)) continue;
                DateTime written = File.GetLastWriteTimeUtc(path);
                if (newest == null || written > newest) newest = written;
            }
            return newest;
        }

        // world/light_volumes_atlas: the atlas file against the lightmaps, and the packing asked for.
        public static JObject Atlas(bool ifOlderThanLightmaps, bool check)
        {
            string path = AtlasPath();
            DateTime? written = path != null && File.Exists(path) ? File.GetLastWriteTimeUtc(path) : (DateTime?)null;
            DateTime? lightmaps = NewestLightmap();
            bool fresh = written != null && (lightmaps == null || written >= lightmaps);
            bool ask = !check && !(ifOlderThanLightmaps && fresh);
            return new JObject
            {
                ["atlas"] = ask ? RegenerateAtlas() : check ? "not asked for" : "newer than the lightmaps: not packed again",
                ["asked"] = ask,
                ["path"] = path,
                ["writtenUtc"] = written?.ToString("o"),
                ["lightmapsUtc"] = lightmaps?.ToString("o"),
                ["fresh"] = fresh,
            };
        }

        // ------------------------------------------------------------------ one voxel

        /// <summary>The voxel nearest to a point: its stored light, its six axis hits, its kind, and the side each axis would refill from.</summary>
        public static string Voxel(WorldLightVolumesSettings s, Vector3 p, float cavity, bool foliage)
        {
            var skipped = new JArray();
            List<Volume> vols = Volumes(skipped, out string fault);
            if (fault != null) return MCPEnvelope.Error(fault, McpReason.NotFound, false);
            WorldLightVolumesSettings.Box[] rooms = Rooms(s, out fault);
            if (fault != null) return MCPEnvelope.Error(fault, McpReason.NotFound, false);
            var shaders = new HashSet<string>(s.foliageShaders ?? new string[0]);
            var owner = new Dictionary<int, string>();
            Scene scene = Colliders(vols, s, owner);
            bool oldBack = Physics.queriesHitBackfaces;
            Physics.queriesHitBackfaces = true;
            var found = new JArray();
            try
            {
                PhysicsScene ps = scene.GetPhysicsScene();
                foreach (Volume v in vols)
                {
                    Vector3 l = Quaternion.Inverse(v.rot) * (p - v.center) + v.center - v.min;
                    var cell = new Vector3Int(Mathf.FloorToInt(l.x / v.step.x), Mathf.FloorToInt(l.y / v.step.y), Mathf.FloorToInt(l.z / v.step.z));
                    if (!v.In(cell)) continue;
                    int i = v.Index(cell);
                    Vector3 c = v.Pos(i);
                    var light = new JObject();
                    foreach (int dy in new[] { 1, 0, -1 })
                    {
                        Vector3Int q = cell + Vector3Int.up * dy;
                        if (!v.In(q)) continue;
                        var textures = new JArray();
                        foreach (Texture3D t in v.tex)
                        {
                            Color k = t.GetPixel(q.x, q.y, q.z);
                            textures.Add(new JArray(Math.Round(k.r, 3), Math.Round(k.g, 3), Math.Round(k.b, 3), Math.Round(k.a, 3)));
                        }
                        light[dy == 0 ? "here" : dy > 0 ? "up" : "down"] = textures;
                    }
                    var axes = new JArray();
                    for (int a = 0; a < 6; a++)
                    {
                        var axis = new JObject { ["axis"] = new JArray(Steps[a].x, Steps[a].y, Steps[a].z) };
                        if (ps.Raycast(c, v.Axis(a), out RaycastHit hit, RayLength, ~0, QueryTriggerInteraction.Ignore))
                        {
                            axis["distance"] = Math.Round(hit.distance, 3);
                            axis["face"] = Vector3.Dot(hit.normal, v.Axis(a)) > 0f ? "back" : "front";
                            axis["solid"] = owner.TryGetValue(hit.collider.GetInstanceID(), out string o) ? o : hit.collider.name;
                        }
                        axes.Add(axis);
                    }
                    var dist = new float[v.Count * 6];
                    var outdoor = new bool[v.Count];
                    byte[] kind = Classify(v, ps, new List<(string, Bounds)>(), owner, rooms, cavity, dist, new Dictionary<string, int>(), outdoor);
                    if (foliage) MarkFoliage(v, kind, shaders, new Dictionary<string, int>());
                    // the side a refill would take along each axis, and every surface on the way
                    var sides = new JArray();
                    for (int a = 0; a < 6 && kind[i] != Valid && kind[i] != Foliage; a++)
                    {
                        if (float.IsInfinity(dist[i * 6 + a])) continue;
                        for (int step = 1; step <= MaxSteps; step++)
                        {
                            Vector3Int q = cell + Steps[a] * step;
                            if (!v.In(q)) break;
                            int j = v.Index(q);
                            if (step * v.StepLength(a) <= dist[i * 6 + a] || kind[j] != Valid) continue;
                            Vector3 to = v.Pos(j);
                            var along = new List<RaycastHit>();
                            var cmd = new NativeArray<RaycastCommand>(1, Allocator.TempJob);
                            var res = new NativeArray<RaycastHit>(MaxHits, Allocator.TempJob);
                            try
                            {
                                cmd[0] = new RaycastCommand(ps, c, (to - c).normalized, new QueryParameters(~0, true, QueryTriggerInteraction.Ignore, true), (to - c).magnitude);
                                RaycastCommand.ScheduleBatch(cmd, res, 1, MaxHits).Complete();
                                for (int h = 0; h < MaxHits && res[h].colliderInstanceID != 0; h++) along.Add(res[h]);
                            }
                            finally { cmd.Dispose(); res.Dispose(); }
                            var surfaces = new JArray();
                            foreach (RaycastHit h in along.OrderBy(h => h.distance))
                                surfaces.Add(new JObject
                                {
                                    ["distance"] = Math.Round(h.distance, 3),
                                    ["face"] = Vector3.Dot(h.normal, to - c) > 0f ? "back" : "front",
                                    ["solid"] = owner.TryGetValue(h.colliderInstanceID, out string o) ? o : "?",
                                });
                            sides.Add(new JObject
                            {
                                ["axis"] = new JArray(Steps[a].x, Steps[a].y, Steps[a].z),
                                ["voxel"] = new JArray(q.x, q.y, q.z),
                                ["steps"] = step,
                                ["taken"] = !(outdoor[i] && Indoors(rooms, to)),
                                ["surfaces"] = surfaces,
                            });
                            break;
                        }
                    }
                    found.Add(new JObject
                    {
                        ["volume"] = v.name,
                        ["voxel"] = new JArray(cell.x, cell.y, cell.z),
                        ["centre"] = new JArray(Math.Round(c.x, 3), Math.Round(c.y, 3), Math.Round(c.z, 3)),
                        ["kind"] = KindNames[kind[i]],
                        ["readFromOutsideOnly"] = outdoor[i],
                        ["inARoom"] = Indoors(rooms, c),
                        ["light"] = light,
                        ["axes"] = axes,
                        ["distances"] = new JArray(Enumerable.Range(0, 6).Select(a => float.IsInfinity(dist[i * 6 + a]) ? (JToken)"none" : Math.Round(dist[i * 6 + a], 3))),
                        ["sides"] = sides,
                    });
                }
            }
            finally
            {
                Physics.queriesHitBackfaces = oldBack;
                EditorSceneManager.ClosePreviewScene(scene);
            }
            return MCPJson.Ok(new JObject { ["point"] = new JArray(p.x, p.y, p.z), ["voxels"] = found });
        }
    }
}
