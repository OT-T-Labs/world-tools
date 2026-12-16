using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using OTTLabs.Editor.MCP;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;
using Member = OTTLabs.Editor.World.WorldLightmapPacking.Member;

namespace OTTLabs.Editor.World
{
    /// <summary>
    /// What a bake would get wrong in a lightmap, found before it runs. A texel belongs to one place: where the
    /// lightmap UVs of two charts of a renderer cover it, the bake writes one light for both and each shows the
    /// other's (Overlaps). A texel should be near square and dense enough for its group: a stretched one smears the
    /// light along its long side, and a wall narrower than a texel takes its neighbours' light (Texels).
    /// </summary>
    internal static class WorldLightmapChecks
    {
        private static double R(float f) => float.IsInfinity(f) || float.IsNaN(f) ? 0 : Math.Round(f, 4);

        private sealed class Chart
        {
            public Bounds box;
            public Vector3 normal;
            public int tris;
            private bool any;

            public void Add(Vector3 a, Vector3 b, Vector3 c)
            {
                if (!any) { box = new Bounds(a, Vector3.zero); any = true; }
                box.Encapsulate(a); box.Encapsulate(b); box.Encapsulate(c);
                normal += Vector3.Cross(b - a, c - a);
                tris++;
            }

            public JObject Say()
            {
                Vector3 n = normal.normalized;
                string face = Mathf.Abs(n.y) > 0.9f ? (n.y > 0 ? "up" : "down") : Mathf.Abs(n.x) > Mathf.Abs(n.z) ? (n.x > 0 ? "+x" : "-x") : (n.z > 0 ? "+z" : "-z");
                return new JObject
                {
                    ["min"] = new JArray(R(box.min.x), R(box.min.y), R(box.min.z)),
                    ["max"] = new JArray(R(box.max.x), R(box.max.y), R(box.max.z)),
                    ["facing"] = face,
                    ["triangles"] = tris,
                };
            }
        }

        private static int Find(int[] p, int i) { while (p[i] != i) { p[i] = p[p[i]]; i = p[i]; } return i; }

        private static bool Shown(Renderer r, out Texture2D map)
        {
            LightmapData[] maps = LightmapSettings.lightmaps;
            int li = r.lightmapIndex;
            map = li >= 0 && li < maps.Length ? maps[li].lightmapColor : null;
            return map != null;
        }

        // The texels two charts of one renderer share, and the pairs of charts that share them, the most texels first.
        // A chart is what hangs together by shared vertices; two triangles of one chart only meet at an edge.
        private static JObject One(MeshRenderer r, int pairsListed, int unbakedSize)
        {
            var mf = r.GetComponent<MeshFilter>();
            Mesh mesh = mf != null ? mf.sharedMesh : null;
            if (mesh == null) return null;
            var uv = new List<Vector2>();
            mesh.GetUVs(1, uv);
            if (uv.Count == 0) mesh.GetUVs(0, uv);
            if (uv.Count == 0) return null;
            int W = unbakedSize, H = unbakedSize;
            bool shown = Shown(r, out Texture2D map);
            if (shown) { W = map.width; H = map.height; }
            // without a lightmap of its own yet: its whole lightmap UV square
            Vector4 so = shown ? r.lightmapScaleOffset : new Vector4(1f, 1f, 0f, 0f);
            Vector3[] verts = mesh.vertices;
            Matrix4x4 l2w = r.transform.localToWorldMatrix;
            var tri = new List<int>();
            for (int s = 0; s < mesh.subMeshCount; s++)
                if (mesh.GetTopology(s) == MeshTopology.Triangles) tri.AddRange(mesh.GetTriangles(s));
            int T = tri.Count / 3;
            int[] parent = Enumerable.Range(0, verts.Length).ToArray();
            for (int t = 0; t < T; t++)
            {
                int a = Find(parent, tri[3 * t]), b = Find(parent, tri[3 * t + 1]), c = Find(parent, tri[3 * t + 2]);
                parent[b] = a; parent[Find(parent, c)] = a;
            }
            var owner = new int[W * H];
            for (int i = 0; i < owner.Length; i++) owner[i] = -1;
            var pairs = new Dictionary<long, int>();
            var chartOf = new int[T];
            for (int t = 0; t < T; t++) chartOf[t] = Find(parent, tri[3 * t]);
            int shared = 0;
            var p = new Vector2[3];
            for (int t = 0; t < T; t++)
            {
                for (int k = 0; k < 3; k++)
                {
                    Vector2 q = uv[tri[3 * t + k]];
                    p[k] = new Vector2((q.x * so.x + so.z) * W, (q.y * so.y + so.w) * H);
                }
                float area = (p[1].x - p[0].x) * (p[2].y - p[0].y) - (p[1].y - p[0].y) * (p[2].x - p[0].x);
                if (Mathf.Abs(area) < 1e-9f) continue;
                int x0 = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(p[0].x, Mathf.Min(p[1].x, p[2].x)))), x1 = Mathf.Min(W - 1, Mathf.CeilToInt(Mathf.Max(p[0].x, Mathf.Max(p[1].x, p[2].x))));
                int y0 = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(p[0].y, Mathf.Min(p[1].y, p[2].y)))), y1 = Mathf.Min(H - 1, Mathf.CeilToInt(Mathf.Max(p[0].y, Mathf.Max(p[1].y, p[2].y))));
                for (int y = y0; y <= y1; y++)
                    for (int x = x0; x <= x1; x++)
                    {
                        float cx = x + 0.5f, cy = y + 0.5f;
                        float w0 = ((p[2].x - p[1].x) * (cy - p[1].y) - (p[2].y - p[1].y) * (cx - p[1].x)) / area;
                        float w1 = ((p[0].x - p[2].x) * (cy - p[2].y) - (p[0].y - p[2].y) * (cx - p[2].x)) / area;
                        float w2 = 1f - w0 - w1;
                        if (w0 < 0f || w1 < 0f || w2 < 0f) continue;
                        int i = y * W + x;
                        if (owner[i] < 0) { owner[i] = t; continue; }
                        int u = chartOf[owner[i]], v = chartOf[t];
                        if (u == v) continue;
                        long key = ((long)Math.Min(u, v) << 32) | (uint)Math.Max(u, v);
                        pairs.TryGetValue(key, out int n);
                        pairs[key] = n + 1;
                        shared++;
                    }
            }
            if (shared == 0) return null;
            var charts = new Dictionary<int, Chart>();
            for (int t = 0; t < T; t++)
            {
                if (!charts.TryGetValue(chartOf[t], out Chart ch)) charts[chartOf[t]] = ch = new Chart();
                ch.Add(l2w.MultiplyPoint3x4(verts[tri[3 * t]]), l2w.MultiplyPoint3x4(verts[tri[3 * t + 1]]), l2w.MultiplyPoint3x4(verts[tri[3 * t + 2]]));
            }
            var list = new JArray();
            foreach (var kv in pairs.OrderByDescending(q => q.Value).ThenBy(q => q.Key).Take(pairsListed))
                list.Add(new JObject { ["texels"] = kv.Value, ["a"] = charts[(int)(kv.Key >> 32)].Say(), ["b"] = charts[(int)(kv.Key & 0xffffffff)].Say() });
            return new JObject
            {
                ["path"] = WorldSolids.PathOf(r.transform),
                ["shared"] = shared,
                ["width"] = W,
                ["height"] = H,
                ["lightmapped"] = shown,
                ["chartPairs"] = pairs.Count,
                ["pairs"] = list,
            };
        }

        // world/lightmap_overlaps
        public static string Overlaps(string root, int pairsListed, int unbakedSize, int list)
        {
            IEnumerable<MeshRenderer> rs;
            if (string.IsNullOrEmpty(root)) rs = Object.FindObjectsByType<MeshRenderer>(FindObjectsInactive.Exclude, FindObjectsSortMode.InstanceID);
            else
            {
                GameObject go = MCPValueConverter.FindSceneObject(root);
                if (go == null) return MCPEnvelope.Error("No object at " + root, McpReason.NotFound, false);
                rs = go.GetComponentsInChildren<MeshRenderer>(false);
            }
            int seen = 0, first = 0, shared = 0;
            var bad = new List<JObject>();
            foreach (MeshRenderer r in rs)
            {
                if (!r.enabled || (GameObjectUtility.GetStaticEditorFlags(r.gameObject) & StaticEditorFlags.ContributeGI) == 0) continue;
                bool baked = r.lightmapIndex >= 0 && r.lightmapIndex < 0xFFFE;
                if (!baked)
                {
                    // what the next bake lightmaps for the first time: in a group, taking a lightmap
                    Component sel = WorldLightmapBakery.Fault == null ? WorldLightmapBakery.SelectorOf(r) : null;
                    if (sel == null || WorldLightmapBakery.GroupOf(sel, out _) == null || r.receiveGI != ReceiveGI.Lightmaps || r.scaleInLightmap <= 0f) continue;
                    first++;
                }
                seen++;
                JObject one = One(r, pairsListed, unbakedSize);
                if (one == null) continue;
                shared += one["shared"].Value<int>();
                bad.Add(one);
            }
            return MCPJson.Ok(new JObject
            {
                ["ok"] = bad.Count == 0,
                ["checked"] = seen,
                ["withoutLightmapYet"] = first,
                ["overlapping"] = bad.Count,
                ["sharedTexels"] = shared,
                ["renderers"] = new JArray(bad.OrderByDescending(o => o["shared"].Value<int>()).ThenBy(o => o["path"].ToString(), StringComparer.Ordinal).Take(list)),
            });
        }

        /// <summary>A lightmap group of the scene: its asset and the renderers the next bake packs into it.</summary>
        public sealed class GroupMembers
        {
            public Object asset;
            public string name;
            public List<MeshRenderer> renderers = new List<MeshRenderer>();
        }

        /// <summary>The scene's groups by their selectors: enabled renderers that take a lightmap and are static for the bake.</summary>
        public static List<GroupMembers> Groups(WorldLightmapSettings s)
        {
            var groups = new Dictionary<Object, GroupMembers>();
            foreach (Object o in Object.FindObjectsByType(WorldLightmapBakery.Selector, FindObjectsInactive.Exclude, FindObjectsSortMode.InstanceID))
            {
                var sel = (Component)o;
                var r = sel.GetComponent<MeshRenderer>();
                Object g = WorldLightmapBakery.GroupOf(sel, out bool active);
                if (r == null || !r.enabled || !active || g == null || r.receiveGI != ReceiveGI.Lightmaps) continue;
                if ((GameObjectUtility.GetStaticEditorFlags(r.gameObject) & StaticEditorFlags.ContributeGI) == 0) continue;
                if (!WorldLightmapBakery.Group.IsInstanceOfType(g)) continue;
                if (!groups.TryGetValue(g, out GroupMembers members)) groups[g] = members = new GroupMembers { asset = g, name = s.NameOf(g.name) };
                members.renderers.Add(r);
            }
            return groups.Values.OrderBy(q => q.asset.name, StringComparer.Ordinal).ToList();
        }

        private static bool Square(float tall, float within) => tall <= within && tall >= 1f / within;

        // world/lightmap_texels
        public static string Texels(WorldLightmapSettings s, bool baked, int list)
        {
            string missing = WorldLightmapBakery.Fault;
            if (missing != null) return MCPEnvelope.Error(missing, McpReason.NotFound, false);
            int pad = WorldLightmapBakery.DefaultPadding;
            float within = Mathf.Max(1f, s.squareWithin);
            var lines = new JArray();
            var faults = new List<string>();
            int members = 0, bakedCount = 0, groupCount = 0;
            foreach (GroupMembers group in Groups(s))
            {
                groupCount++;
                Object g = group.asset;
                string cls = group.name;
                float aim = s.AimOf(cls);
                int size = WorldLightmapBakery.Size(g), mode = WorldLightmapBakery.Mode(g), packer = WorldLightmapBakery.Packer(g);
                List<Member> ms = group.renderers.Select(WorldLightmapPacking.Measure).Where(m => m != null).ToList();
                members += ms.Count;
                Dictionary<MeshRenderer, Vector4> plan = null;
                string how;
                if (mode == WorldLightmapBakery.OwnUvs)
                {
                    how = "own UVs";
                    plan = ms.ToDictionary(m => m.r, m => new Vector4(1f, 1f, 0f, 0f));
                    if (ms.Count > 1) faults.Add(cls + ": " + ms.Count + " objects on their own UVs share one lightmap");
                }
                else if (mode == WorldLightmapBakery.Packed && packer == WorldLightmapBakery.DefaultPacker)
                {
                    how = "Default packer";
                    plan = WorldLightmapPacking.PackDefault(ms, size, pad, out string why);
                    if (plan == null) faults.Add(cls + ": " + why);
                }
                else if (mode == WorldLightmapBakery.Packed)
                {
                    how = packer == WorldLightmapBakery.AutoPacker ? "xatlas (Auto)" : "xatlas";
                    plan = WorldLightmapPacking.PackXatlas(ms, size, out string why);
                    if (plan == null) faults.Add(cls + ": " + why);
                }
                else
                {
                    how = "mode " + mode;
                    faults.Add(cls + ": a group baked to vertices is not predicted");
                }
                var rows = new JArray();
                foreach (Member m in ms.OrderByDescending(q => q.area))
                {
                    var row = new JObject { ["path"] = WorldSolids.PathOf(m.r.transform) };
                    if (plan != null && plan.TryGetValue(m.r, out Vector4 so))
                    {
                        float d = WorldLightmapPacking.CoarseOf(m, so, size, size, out float tall);
                        row["next"] = new JObject { ["texelsAMetre"] = R(d), ["tall"] = R(tall) };
                        if (!baked && !Square(tall, within)) faults.Add(Say("{0}: a texel {1:F2} times as high as wide", m.r.name, tall));
                        if (!baked && aim > 0f && d < aim * s.densityShare) faults.Add(Say("{0}: {1:F1} texels a metre, aim {2:F0}", m.r.name, d, aim));
                    }
                    if (Shown(m.r, out Texture2D tex))
                    {
                        bakedCount++;
                        float d = WorldLightmapPacking.CoarseOf(m, m.r.lightmapScaleOffset, tex.width, tex.height, out float tall);
                        row["baked"] = new JObject { ["texelsAMetre"] = R(d), ["tall"] = R(tall) };
                        if (baked && !Square(tall, within)) faults.Add(Say("{0}: a baked texel {1:F2} times as high as wide", m.r.name, tall));
                        if (baked && aim > 0f && d < aim * s.densityShare) faults.Add(Say("{0}: {1:F1} baked texels a metre, aim {2:F0}", m.r.name, d, aim));
                    }
                    rows.Add(row);
                }
                lines.Add(new JObject
                {
                    ["group"] = cls,
                    ["asset"] = AssetDatabase.GetAssetPath(g),
                    ["packing"] = how,
                    ["size"] = size,
                    ["aim"] = R(aim),
                    ["members"] = ms.Count,
                    ["area"] = R(ms.Sum(m => m.world)),
                    ["lightmaps"] = new JArray(ms.Select(m => m.r.lightmapIndex).Distinct().OrderBy(i => i)),
                    ["list"] = new JArray(rows.Take(list)),
                });
            }
            return MCPJson.Ok(new JObject
            {
                ["ok"] = faults.Count == 0,
                ["baked"] = baked,
                ["groups"] = groupCount,
                ["members"] = members,
                ["withLightmap"] = bakedCount,
                ["faults"] = new JArray(faults),
                ["list"] = lines,
            });
        }

        private static string Say(string format, params object[] args) => string.Format(System.Globalization.CultureInfo.InvariantCulture, format, args);

        private static JArray V(Vector4 v) => new JArray(R(v.x), R(v.y), R(v.z), R(v.w));

        // world/lightmap_replay
        public static string Replay(JArray paths, int size)
        {
            var rs = new List<MeshRenderer>();
            foreach (JToken p in paths)
            {
                GameObject go = MCPValueConverter.FindSceneObject(p.ToString().Trim());
                if (go == null) return MCPEnvelope.Error("No object at " + p, McpReason.NotFound, false);
                rs.AddRange(go.GetComponentsInChildren<MeshRenderer>(false).Where(r => r.enabled && r.lightmapIndex >= 0 && r.lightmapIndex < 0xFFFE));
            }
            List<Member> ms = rs.Distinct().Select(WorldLightmapPacking.Measure).Where(m => m != null).ToList();
            if (ms.Count == 0) return MCPEnvelope.Error("No lightmapped renderer under these paths", McpReason.NotFound, false);
            var x = WorldLightmapPacking.PackXatlas(ms, size, out string fx);
            var d = WorldLightmapPacking.PackDefault(ms, size, WorldLightmapBakery.DefaultPadding, out string fd);
            var rows = new JArray();
            foreach (Member m in ms.OrderByDescending(q => q.area))
            {
                var row = new JObject { ["path"] = WorldSolids.PathOf(m.r.transform), ["baked"] = V(m.r.lightmapScaleOffset) };
                if (x != null) row["xatlas"] = V(x[m.r]);
                if (d != null) row["default"] = V(d[m.r]);
                rows.Add(row);
            }
            var result = new JObject
            {
                ["renderers"] = ms.Count,
                ["size"] = size,
                ["xatlasTexelsAMetre"] = R(WorldLightmapPacking.Coarse(ms, x, size)),
                ["defaultTexelsAMetre"] = R(WorldLightmapPacking.Coarse(ms, d, size)),
                ["list"] = rows,
            };
            if (fx != null) result["xatlasFault"] = fx;
            if (fd != null) result["defaultFault"] = fd;
            return MCPJson.Ok(result);
        }
    }
}
