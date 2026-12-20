using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Unity.Collections;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace OTTLabs.Editor.World
{
    // The bake: the shade at every vertex, the refinement that adds vertices where the shade bends, and the mesh a
    // baked job becomes.
    internal static partial class WorldVertexAO
    {
        private static readonly CultureInfo CI = CultureInfo.InvariantCulture;

        /// <summary>The numbers of one bake, as the records keep them.</summary>
        [Serializable]
        internal class Params
        {
            public float radius = 0.25f, strength = 0.85f, floor = 0.25f, bias = 0.002f;
            public int rays = 192;
            public int passes = 5;
            public float tau = 0.03f;
            public int smooth = 2;
            public float minEdge = 0.015f;
            public float growth = 4f;
            // "text:vertices" entries, comma separated; the first whose text a renderer's path contains is its budget
            public string budgetUnder = "";
            public int budgetVerts = 0;
            public bool outside = true;
            public string filter = "";
            public bool copyEach = false;
        }

        private static Params ParamsOf(WorldVertexAOSettings s)
        {
            return new Params
            {
                radius = s.radius, strength = s.strength, floor = s.floor, bias = s.bias, rays = s.rays,
                passes = s.passes, tau = s.tau, smooth = s.smooth, minEdge = s.minEdge, growth = s.growth, copyEach = s.copyEachPlacement,
                budgetUnder = string.Join(",", (s.budgets ?? new WorldVertexAOSettings.Budget[0])
                    .Where(b => !string.IsNullOrEmpty(b.pathContains))
                    .Select(b => b.pathContains + ":" + b.addedVertices.ToString(CI))),
            };
        }

        // the vertices a renderer's copy may gain: the first budget entry its path contains, -1 for none
        private static int BudgetFor(Params p, string path)
        {
            if (string.IsNullOrEmpty(p.budgetUnder)) return -1;
            foreach (string entry in p.budgetUnder.Split(','))
            {
                string s = entry.Trim();
                if (s.Length == 0) continue;
                int colon = s.LastIndexOf(':'), n = p.budgetVerts;
                string fragment = s;
                if (colon > 0 && int.TryParse(s.Substring(colon + 1), NumberStyles.Integer, CI, out int v)) { fragment = s.Substring(0, colon); n = v; }
                if (n > 0 && path.IndexOf(fragment, StringComparison.OrdinalIgnoreCase) >= 0) return n;
            }
            return -1;
        }

        private static float RadicalInverse(uint i)
        {
            i = (i << 16) | (i >> 16);
            i = ((i & 0x55555555u) << 1) | ((i & 0xAAAAAAAAu) >> 1);
            i = ((i & 0x33333333u) << 2) | ((i & 0xCCCCCCCCu) >> 2);
            i = ((i & 0x0F0F0F0Fu) << 4) | ((i & 0xF0F0F0F0u) >> 4);
            i = ((i & 0x00FF00FFu) << 8) | ((i & 0xFF00FF00u) >> 8);
            return i * 2.3283064365386963e-10f;
        }

        // cosine-weighted directions over the hemisphere about +z (Hammersley)
        private static Vector3[] Hemisphere(int n)
        {
            var d = new Vector3[n];
            for (int i = 0; i < n; i++)
            {
                float u1 = (i + 0.5f) / n, u2 = RadicalInverse((uint)i);
                float r = Mathf.Sqrt(u1), phi = 2f * Mathf.PI * u2;
                d[i] = new Vector3(r * Mathf.Cos(phi), r * Mathf.Sin(phi), Mathf.Sqrt(Mathf.Max(0f, 1f - u1)));
            }
            return d;
        }

        /// <summary>One target mesh as lists, every channel, so that its edges can be split.</summary>
        private class Job
        {
            public MeshRenderer r;
            public Mesh src;
            public Matrix4x4 m2w, n2w;
            public List<Vector3> pos = new List<Vector3>(), nrm = new List<Vector3>();
            public List<Vector4> tan = new List<Vector4>();
            public List<Color> col = new List<Color>();
            public List<Vector4>[] uv = new List<Vector4>[8];
            public int[] uvDim = new int[8];
            public List<List<int>> tris = new List<List<int>>();
            public List<float> ao = new List<float>();
            public int startVerts, startTris;
            public int level;
            public int budget = int.MaxValue;
            public bool hasCol, hasTan;
            public Vector3 W(Vector3 p) { return m2w.MultiplyPoint3x4(p); }
            public Vector3 WN(Vector3 n) { Vector3 w = n2w.MultiplyVector(n); return w.sqrMagnitude > 1e-12f ? w.normalized : Vector3.up; }
        }

        private static Job Prepare(MeshRenderer r, Mesh src)
        {
            var j = new Job { r = r, src = src, m2w = r.localToWorldMatrix };
            j.n2w = j.m2w.inverse.transpose;
            src.GetVertices(j.pos);
            src.GetNormals(j.nrm);
            if (j.nrm.Count != j.pos.Count)
            {
                var tmp = UnityEngine.Object.Instantiate(src);
                tmp.RecalculateNormals();
                j.nrm.Clear();
                tmp.GetNormals(j.nrm);
                UnityEngine.Object.DestroyImmediate(tmp);
            }
            src.GetTangents(j.tan);
            j.hasTan = j.tan.Count == j.pos.Count;
            src.GetColors(j.col);
            j.hasCol = j.col.Count == j.pos.Count;
            if (!j.hasCol) { j.col.Clear(); for (int i = 0; i < j.pos.Count; i++) j.col.Add(Color.white); }
            for (int c = 0; c < 8; c++)
            {
                var attribute = (VertexAttribute)((int)VertexAttribute.TexCoord0 + c);
                if (!src.HasVertexAttribute(attribute)) continue;
                j.uvDim[c] = src.GetVertexAttributeDimension(attribute);
                j.uv[c] = new List<Vector4>();
                src.GetUVs(c, j.uv[c]);
            }
            for (int sm = 0; sm < src.subMeshCount; sm++) j.tris.Add(new List<int>(src.GetTriangles(sm)));
            j.startVerts = j.pos.Count;
            j.startTris = j.tris.Sum(t => t.Count) / 3;
            for (int i = 0; i < j.pos.Count; i++) j.ao.Add(-1f);
            return j;
        }

        // The shade at world points (position, normal). Points that share both are traced once, so the two sides of a
        // UV seam get one value. Every point casts the same pattern of rays about its normal: neighbours on a surface
        // then err alike and the error varies smoothly; a pattern turned a point would be noise that the refinement
        // chases. A hit at distance d occludes 1 - (d / radius)^2; back faces count.
        private static float[] TracePoints(List<(Vector3 p, Vector3 n)> pts, Params prm, int mask, ref long rays)
        {
            var res = new float[pts.Count];
            var index = new Dictionary<(long, long, long, int, int, int), int>();
            var uniq = new List<int>();
            var map = new int[pts.Count];
            for (int i = 0; i < pts.Count; i++)
            {
                Vector3 q = pts[i].p, n = pts[i].n;
                var key = ((long)Mathf.Round(q.x * 1e4f), (long)Mathf.Round(q.y * 1e4f), (long)Mathf.Round(q.z * 1e4f),
                           Mathf.RoundToInt(n.x * 50f), Mathf.RoundToInt(n.y * 50f), Mathf.RoundToInt(n.z * 50f));
                if (!index.TryGetValue(key, out int u)) { u = uniq.Count; index[key] = u; uniq.Add(i); }
                map[i] = u;
            }
            var ao = new float[uniq.Count];
            Vector3[] hemi = Hemisphere(prm.rays);
            var query = new QueryParameters(mask, false, QueryTriggerInteraction.Ignore, true);
            const int Chunk = 1 << 20;
            int per = Mathf.Max(1, Chunk / prm.rays);
            float r2 = prm.radius * prm.radius;
            var commands = new NativeArray<RaycastCommand>(per * prm.rays, Allocator.TempJob);
            var hits = new NativeArray<RaycastHit>(per * prm.rays, Allocator.TempJob);
            try
            {
                for (int start = 0; start < uniq.Count; start += per)
                {
                    int n = Mathf.Min(per, uniq.Count - start);
                    for (int k = 0; k < n; k++)
                    {
                        (Vector3 q, Vector3 nw) = pts[uniq[start + k]];
                        Vector3 o = q + nw * prm.bias;
                        Vector3 t = Vector3.Cross(Mathf.Abs(nw.y) < 0.9f ? Vector3.up : Vector3.right, nw).normalized;
                        Vector3 b = Vector3.Cross(nw, t);
                        for (int i = 0; i < prm.rays; i++)
                        {
                            Vector3 h = hemi[i];
                            commands[k * prm.rays + i] = new RaycastCommand(o, t * h.x + b * h.y + nw * h.z, query, prm.radius);
                        }
                    }
                    var sub = commands.GetSubArray(0, n * prm.rays);
                    var subHits = hits.GetSubArray(0, n * prm.rays);
                    RaycastCommand.ScheduleBatch(sub, subHits, 256, 1).Complete();
                    for (int k = 0; k < n; k++)
                    {
                        float occ = 0f;
                        for (int i = 0; i < prm.rays; i++)
                        {
                            RaycastHit hit = subHits[k * prm.rays + i];
                            if (hit.colliderInstanceID == 0) continue;
                            occ += 1f - Mathf.Min(hit.distance * hit.distance / r2, 1f);
                        }
                        ao[start + k] = Mathf.Max(prm.floor, 1f - prm.strength * occ / prm.rays);
                    }
                }
            }
            finally
            {
                commands.Dispose();
                hits.Dispose();
            }
            rays += (long)uniq.Count * prm.rays;
            for (int i = 0; i < pts.Count; i++) res[i] = ao[map[i]];
            return res;
        }

        private static (long, long, long) Q(Vector3 v) { return ((long)Mathf.Round(v.x * 1e5f), (long)Mathf.Round(v.y * 1e5f), (long)Mathf.Round(v.z * 1e5f)); }

        // an edge by the positions of its ends, unordered: every triangle on it splits it, also across split vertices
        private static ((long, long, long), (long, long, long)) GKey(Job j, int a, int b)
        {
            var qa = Q(j.pos[a]);
            var qb = Q(j.pos[b]);
            return qa.CompareTo(qb) <= 0 ? (qa, qb) : (qb, qa);
        }

        private static int Mid(Job j, int a, int b, float ao, Dictionary<(int, int), int> cache)
        {
            var key = a < b ? (a, b) : (b, a);
            if (cache.TryGetValue(key, out int m)) return m;
            m = j.pos.Count;
            j.pos.Add((j.pos[a] + j.pos[b]) * 0.5f);
            Vector3 n = j.nrm[a] + j.nrm[b];
            j.nrm.Add(n.sqrMagnitude > 1e-12f ? n.normalized : j.nrm[a]);
            if (j.hasTan)
            {
                Vector4 ta = j.tan[a], tb = j.tan[b];
                Vector3 t = (Vector3)ta + (Vector3)tb;
                t = t.sqrMagnitude > 1e-12f ? t.normalized : (Vector3)ta;
                j.tan.Add(new Vector4(t.x, t.y, t.z, ta.w));
            }
            j.col.Add((j.col[a] + j.col[b]) * 0.5f);
            for (int c = 0; c < 8; c++) if (j.uv[c] != null) j.uv[c].Add((j.uv[c][a] + j.uv[c][b]) * 0.5f);
            j.ao.Add(ao);
            cache[key] = m;
            return m;
        }

        // The levels of detail one after the other: a level's rays meet what has no levels and its own level only. A
        // far level's coarser shell lies millimetres over the near one's skin and would shade it almost black.
        private static void BakeLevels(List<Job> jobs, Params prm, int layer, StringBuilder log)
        {
            for (int level = 0; level <= 2; level++)
            {
                var part = jobs.Where(j => Mathf.Max(j.level, 0) == level).ToList();
                if (part.Count == 0) continue;
                log.AppendFormat(CI, "level {0}: {1} renderers\n", level, part.Count);
                BakeGroups(part, prm, LevelMask(layer, level), log, level);
            }
        }

        // The renderers of one source mesh are a group: they share the first member's geometry lists, so an edge split
        // for one is split for all, and each keeps its own shade (with copyEach every renderer is a group of its own). The shade at every vertex first; then, `passes` times,
        // the middle of every edge longer than minEdge is traced and the edge is split where that differs from the
        // blend of its ends by more than tau on any member (the middle keeps its traced value). A group stops at
        // `growth` times its vertices and at its budget, the edges with the largest error first.
        // An edge that a pass traced and left whole keeps its ends and its middle: it is traced once, not again in
        // every later pass. A split edge is gone for good (its halves and the new edges have new vertices), and a
        // group whose budget cut its splits short refines no further.
        private static void BakeGroups(List<Job> jobs, Params prm, int mask, StringBuilder log, int level)
        {
            long rays = 0;
            var groups = jobs.GroupBy(j => prm.copyEach ? (object)j : j.src).Select(g => g.ToList()).ToList();
            var groupOf = new Dictionary<Job, List<Job>>();
            var budget = new Dictionary<List<Job>, int>();
            foreach (var g in groups)
            {
                Job h = g[0];
                foreach (Job j in g.Skip(1)) { j.pos = h.pos; j.nrm = h.nrm; j.tan = h.tan; j.col = h.col; j.uv = h.uv; j.tris = h.tris; }
                foreach (Job j in g) groupOf[j] = g;
                budget[g] = g.Max(j => j.budget);
            }
            var traced = new Dictionary<List<Job>, HashSet<(int, int)>>();
            foreach (var g in groups) traced[g] = new HashSet<(int, int)>();
            Progress("level " + level + ": the vertices", 0f);
            var req = new List<(Job j, int v)>();
            foreach (Job j in jobs) for (int i = 0; i < j.pos.Count; i++) req.Add((j, i));
            float[] res = TracePoints(req.Select(q => (q.j.W(q.j.pos[q.v]), q.j.WN(q.j.nrm[q.v]))).ToList(), prm, mask, ref rays);
            for (int i = 0; i < req.Count; i++) req[i].j.ao[req[i].v] = res[i];
            for (int pass = 0; pass < prm.passes; pass++)
            {
                Progress("level " + level + ": refinement " + (pass + 1) + " of " + prm.passes, (pass + 1f) / (prm.passes + 1f));
                var mids = new List<(Job j, int a, int b)>();
                foreach (var g in groups)
                {
                    Job h = g[0];
                    if (h.pos.Count >= h.startVerts * prm.growth || h.pos.Count >= budget[g]) continue;
                    var seen = new HashSet<(int, int)>();
                    var done = traced[g];
                    var edges = new List<(int a, int b)>();
                    foreach (List<int> t in h.tris)
                        for (int k = 0; k < t.Count; k += 3)
                            for (int e = 0; e < 3; e++)
                            {
                                int a = t[k + e], b = t[k + (e + 1) % 3];
                                if (a > b) { int x = a; a = b; b = x; }
                                if (!seen.Add((a, b)) || done.Contains((a, b))) continue;
                                if (g.All(j => j.m2w.MultiplyVector(h.pos[a] - h.pos[b]).magnitude < prm.minEdge)) continue;
                                edges.Add((a, b));
                            }
                    foreach (Job j in g) foreach (var (a, b) in edges) mids.Add((j, a, b));
                    done.UnionWith(edges);
                }
                if (mids.Count == 0) break;
                float[] mres = TracePoints(mids.Select(m => (m.j.W((m.j.pos[m.a] + m.j.pos[m.b]) * 0.5f), m.j.WN(m.j.nrm[m.a] + m.j.nrm[m.b]))).ToList(), prm, mask, ref rays);
                var midAO = new Dictionary<(Job, int, int), float>();
                var errs = new Dictionary<List<Job>, Dictionary<((long, long, long), (long, long, long)), float>>();
                for (int i = 0; i < mids.Count; i++)
                {
                    (Job j, int a, int b) = mids[i];
                    midAO[(j, a, b)] = mres[i];
                    float err = Mathf.Abs(mres[i] - 0.5f * (j.ao[a] + j.ao[b]));
                    if (err <= prm.tau) continue;
                    var g = groupOf[j];
                    if (!errs.TryGetValue(g, out var d)) errs[g] = d = new Dictionary<((long, long, long), (long, long, long)), float>();
                    var key = GKey(j, a, b);
                    d[key] = Mathf.Max(d.TryGetValue(key, out float e0) ? e0 : 0f, err);
                }
                int split = 0;
                foreach (var kv in errs)
                {
                    var g = kv.Key;
                    Job h = g[0];
                    IEnumerable<KeyValuePair<((long, long, long), (long, long, long)), float>> pick = kv.Value;
                    if (budget[g] < int.MaxValue) pick = kv.Value.OrderByDescending(e => e.Value).Take(Mathf.Max(0, budget[g] - h.pos.Count));
                    var set = new HashSet<((long, long, long), (long, long, long))>(pick.Select(e => e.Key));
                    if (set.Count == 0) continue;
                    var cache = new Dictionary<(int, int), int>();
                    int M(int a, int b)
                    {
                        int lo = Mathf.Min(a, b), hi = Mathf.Max(a, b);
                        int before = h.pos.Count;
                        float hv = midAO.TryGetValue((h, lo, hi), out float f) ? f : 0.5f * (h.ao[a] + h.ao[b]);
                        int m = Mid(h, a, b, hv, cache);
                        if (h.pos.Count > before)
                            foreach (Job j in g.Skip(1)) j.ao.Add(midAO.TryGetValue((j, lo, hi), out float fj) ? fj : 0.5f * (j.ao[a] + j.ao[b]));
                        return m;
                    }
                    for (int sm = 0; sm < h.tris.Count; sm++)
                    {
                        List<int> t = h.tris[sm];
                        var nt = new List<int>(t.Count * 2);
                        for (int k = 0; k < t.Count; k += 3)
                        {
                            int[] v = { t[k], t[k + 1], t[k + 2] };
                            bool[] mk = { set.Contains(GKey(h, v[0], v[1])), set.Contains(GKey(h, v[1], v[2])), set.Contains(GKey(h, v[2], v[0])) };
                            int cnt = (mk[0] ? 1 : 0) + (mk[1] ? 1 : 0) + (mk[2] ? 1 : 0);
                            if (cnt == 0) { nt.Add(v[0]); nt.Add(v[1]); nt.Add(v[2]); continue; }
                            split++;
                            if (cnt == 3)
                            {
                                int c01 = M(v[0], v[1]), c12 = M(v[1], v[2]), c20 = M(v[2], v[0]);
                                nt.AddRange(new[] { v[0], c01, c20, c01, v[1], c12, c20, c12, v[2], c01, c12, c20 });
                                continue;
                            }
                            if (cnt == 1)
                            {
                                int e = mk[0] ? 0 : (mk[1] ? 1 : 2);
                                int A = v[e], B = v[(e + 1) % 3], C = v[(e + 2) % 3], cab = M(A, B);
                                nt.AddRange(new[] { A, cab, C, cab, B, C });
                                continue;
                            }
                            // two marked: turned so that the edges A-B and B-C are split and C-A is not
                            int f2 = !mk[2] ? 0 : (!mk[0] ? 1 : 2);
                            int A2 = v[f2], B2 = v[(f2 + 1) % 3], C2 = v[(f2 + 2) % 3];
                            int cAB = M(A2, B2), cBC = M(B2, C2);
                            nt.AddRange(new[] { cAB, B2, cBC, A2, cAB, cBC, A2, cBC, C2 });
                        }
                        h.tris[sm] = nt;
                    }
                }
                log.AppendFormat(CI, "  pass {0}: {1:N0} edge midpoints traced, {2:N0} triangles split\n", pass + 1, mids.Count, split);
                if (split == 0) break;
            }
            log.AppendFormat(CI, "traced {0:N0} rays ({1} models, {2} placements)\n", rays, groups.Count, jobs.Count);
            if (prm.smooth > 0) foreach (Job j in jobs) Smooth(j, prm.smooth);
        }

        // The shade blended with its mesh neighbours, half and half an iteration. Vertices that share a position and a
        // normal are one node; neighbours across a hard edge (normals more than 25 degrees apart) do not count.
        private static void Smooth(Job j, int iterations)
        {
            int nv = j.pos.Count;
            var node = new int[nv];
            var index = new Dictionary<((long, long, long), int, int, int), int>();
            var nodeN = new List<Vector3>();
            for (int i = 0; i < nv; i++)
            {
                Vector3 n = j.nrm[i];
                var key = (Q(j.pos[i]), Mathf.RoundToInt(n.x * 50f), Mathf.RoundToInt(n.y * 50f), Mathf.RoundToInt(n.z * 50f));
                if (!index.TryGetValue(key, out int g)) { g = nodeN.Count; index[key] = g; nodeN.Add(n); }
                node[i] = g;
            }
            int nn = nodeN.Count;
            var nbr = new HashSet<int>[nn];
            for (int g = 0; g < nn; g++) nbr[g] = new HashSet<int>();
            foreach (List<int> t in j.tris)
                for (int k = 0; k < t.Count; k += 3)
                    for (int e = 0; e < 3; e++)
                    {
                        int a = node[t[k + e]], b = node[t[k + (e + 1) % 3]];
                        if (a == b || Vector3.Dot(nodeN[a], nodeN[b]) < 0.906f) continue;
                        nbr[a].Add(b);
                        nbr[b].Add(a);
                    }
            var ao = new float[nn];
            var cnt = new int[nn];
            for (int i = 0; i < nv; i++) { ao[node[i]] += j.ao[i]; cnt[node[i]]++; }
            for (int g = 0; g < nn; g++) ao[g] /= Mathf.Max(1, cnt[g]);
            var next = new float[nn];
            for (int it = 0; it < iterations; it++)
            {
                for (int g = 0; g < nn; g++)
                {
                    if (nbr[g].Count == 0) { next[g] = ao[g]; continue; }
                    float m = 0f;
                    foreach (int b in nbr[g]) m += ao[b];
                    next[g] = 0.5f * ao[g] + 0.5f * m / nbr[g].Count;
                }
                var tmp = ao;
                ao = next;
                next = tmp;
            }
            for (int i = 0; i < nv; i++) j.ao[i] = ao[node[i]];
        }

        // A placement's vertex colours: the source's (white where it has none) with the shade multiplied into the
        // alpha. The alpha may hold a model's own shade already; the AO darkens that.
        private static Color32[] AOColours(Job j, out float meanAO, out float minAO)
        {
            int nv = j.pos.Count;
            var col = new Color32[nv];
            double sum = 0;
            minAO = 1f;
            for (int i = 0; i < nv; i++)
            {
                float a = j.ao[i] < 0f ? 1f : j.ao[i];
                sum += a;
                minAO = Mathf.Min(minAO, a);
                Color32 c = j.hasCol ? (Color32)j.col[i] : new Color32(255, 255, 255, 255);
                c.a = (byte)Mathf.Clamp(Mathf.RoundToInt(a * (j.hasCol ? c.a : 255)), 0, 255);
                col[i] = c;
            }
            meanAO = nv > 0 ? (float)(sum / nv) : 1f;
            return col;
        }

        // A baked job as a mesh in memory: the source's channels with the added vertices, the shade in the colour's
        // alpha. Bounds that the source was given beyond its vertices (for a vertex shader's reach) stay, where they
        // reach a millimetre further than the recalculated ones.
        private static Mesh BuildCopy(Job j, out float meanAO, out float minAO)
        {
            int nv = j.pos.Count;
            var mesh = new Mesh { name = j.src.name + " AO" };
            mesh.indexFormat = nv > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16;
            mesh.SetVertices(j.pos);
            mesh.SetNormals(j.nrm);
            if (j.hasTan) mesh.SetTangents(j.tan);
            mesh.SetColors(new List<Color32>(AOColours(j, out meanAO, out minAO)));
            for (int c = 0; c < 8; c++)
            {
                if (j.uv[c] == null) continue;
                if (j.uvDim[c] <= 2) mesh.SetUVs(c, j.uv[c].Select(q => new Vector2(q.x, q.y)).ToList());
                else if (j.uvDim[c] == 3) mesh.SetUVs(c, j.uv[c].Select(q => new Vector3(q.x, q.y, q.z)).ToList());
                else mesh.SetUVs(c, j.uv[c]);
            }
            mesh.subMeshCount = j.tris.Count;
            for (int sm = 0; sm < j.tris.Count; sm++) mesh.SetTriangles(j.tris[sm], sm, false);
            mesh.RecalculateBounds();
            var reach = mesh.bounds;
            var given = j.src.bounds;
            var beyond = Vector3.Max(given.max - reach.max, reach.min - given.min);
            if (Mathf.Max(beyond.x, Mathf.Max(beyond.y, beyond.z)) > 0.001f) { reach.Encapsulate(given); mesh.bounds = reach; }
            mesh.UploadMeshData(false);
            return mesh;
        }

        private static bool _progress;

        private static void Progress(string what, float fraction)
        {
            WorldProgress.Report(what, Mathf.Clamp01(fraction));
        }
    }
}
