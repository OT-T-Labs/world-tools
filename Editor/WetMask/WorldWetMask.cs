using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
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
    /// A wet mask baked from the scene, for the wet surface shaders: one RGBA texture in the layout of the surfaces
    /// that read it.
    ///   R  moss: at the settings' sources (a plant's root, a leaf on a wall), out of the corners between floor and
    ///      wall, and in patches on exposed ledges and walls, broken up by noise in world space
    ///   G  rain exposure: the share of rain directions (the calm wind, the storm wind, a cone round the calm one)
    ///      whose drop reaches the texel without meeting something first. A height buffer for each direction, in
    ///      "rain space" (x + y dx, z + y dz: constant along a drop's way), holds the highest point on every way
    ///   B  puddle depth: how early a floor texel floods, from two noise fields, the corners, dried stains and the
    ///      low spots of the ground, and only where the rain reaches the floor
    ///   A  corner: nearness of a floor texel to a wall, and of a wall texel to the floor below it
    /// </summary>
    internal static class WorldWetMask
    {
        private const int Chunk = 1 << 20;

        private sealed class Texels
        {
            public int n;
            public Vector3[] pos, nrm;
            public bool[] painted;
            public double area;
            public int count;
        }

        // ------------------------------------------------------------------ the surfaces and their texels

        private static List<MeshRenderer> Targets(WorldWetMaskSettings s, out string fault)
        {
            fault = null;
            var list = new List<MeshRenderer>();
            var seen = new HashSet<MeshRenderer>();
            foreach (string path in s.targets ?? new string[0])
            {
                GameObject go = MCPValueConverter.FindSceneObject(path);
                if (go == null) { fault = "No object at " + path + " (the wet mask settings' targets)"; return null; }
                foreach (MeshRenderer r in go.GetComponentsInChildren<MeshRenderer>(false))
                {
                    var mf = r.GetComponent<MeshFilter>();
                    if (!r.enabled || mf == null || mf.sharedMesh == null || !seen.Add(r)) continue;
                    list.Add(r);
                }
            }
            if (list.Count == 0) fault = "The wet mask settings name no surface with a mesh";
            return list;
        }

        // the triangles of the parts that read the mask, in the order of the mesh's parts
        private static int[] Triangles(WorldWetMaskSettings s, MeshRenderer r, Mesh mesh)
        {
            Material[] only = (s.onlyMaterials ?? new Material[0]).Where(m => m != null).ToArray();
            if (only.Length == 0) return mesh.triangles;
            Material[] ms = r.sharedMaterials;
            var list = new List<int>();
            for (int sub = 0; sub < mesh.subMeshCount; sub++)
            {
                Material m = ms.Length > 0 ? ms[Mathf.Min(sub, ms.Length - 1)] : null;
                if (m == null || Array.IndexOf(only, m) < 0 || mesh.GetTopology(sub) != MeshTopology.Triangles) continue;
                list.AddRange(mesh.GetTriangles(sub));
            }
            return list.ToArray();
        }

        private static Texels Rasterize(WorldWetMaskSettings s, List<MeshRenderer> targets, int n, out string fault)
        {
            fault = null;
            var t = new Texels { n = n, pos = new Vector3[n * n], nrm = new Vector3[n * n], painted = new bool[n * n] };
            bool above = s.mapping == WorldWetMaskSettings.Mapping.WorldXZ;
            foreach (MeshRenderer r in targets)
            {
                Mesh mesh = r.GetComponent<MeshFilter>().sharedMesh;
                Matrix4x4 l2w = r.transform.localToWorldMatrix;
                Matrix4x4 nrmM = l2w.inverse.transpose;
                Vector3[] mv = mesh.vertices;
                Vector3[] mn = mesh.normals;
                int[] mt = Triangles(s, r, mesh);
                var wv = new Vector3[mv.Length];
                var wn = new Vector3[mv.Length];
                bool normals = mn.Length == mv.Length;
                for (int i = 0; i < mv.Length; i++)
                {
                    wv[i] = l2w.MultiplyPoint3x4(mv[i]);
                    if (normals) wn[i] = nrmM.MultiplyVector(mn[i]).normalized;
                }
                Vector2[] muv;
                if (above)
                {
                    muv = new Vector2[mv.Length];
                    for (int i = 0; i < mv.Length; i++) muv[i] = new Vector2((wv[i].x - s.area.x) / s.area.width, (wv[i].z - s.area.y) / s.area.height);
                }
                else
                {
                    muv = s.mapping == WorldWetMaskSettings.Mapping.Uv1 ? mesh.uv2 : mesh.uv;
                    if (muv.Length != mv.Length) { fault = WorldSolids.PathOf(r.transform) + " has no " + (s.mapping == WorldWetMaskSettings.Mapping.Uv1 ? "second" : "first") + " uv set"; return null; }
                }
                for (int tri = 0; tri < mt.Length; tri += 3)
                {
                    int a = mt[tri], b = mt[tri + 1], c = mt[tri + 2];
                    Vector3 cross = Vector3.Cross(wv[b] - wv[a], wv[c] - wv[a]);
                    t.area += cross.magnitude * 0.5;
                    Vector3 na = wn[a], nb = wn[b], nc = wn[c];
                    if (!normals) na = nb = nc = cross.normalized;
                    Vector2 pa = muv[a] * n - Vector2.one * 0.5f, pb = muv[b] * n - Vector2.one * 0.5f, pc = muv[c] * n - Vector2.one * 0.5f;
                    float den = (pb.y - pc.y) * (pa.x - pc.x) + (pc.x - pb.x) * (pa.y - pc.y);
                    if (Mathf.Abs(den) < 1e-9f) continue;
                    int x0 = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(pa.x, Mathf.Min(pb.x, pc.x))));
                    int x1 = Mathf.Min(n - 1, Mathf.CeilToInt(Mathf.Max(pa.x, Mathf.Max(pb.x, pc.x))));
                    int y0 = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(pa.y, Mathf.Min(pb.y, pc.y))));
                    int y1 = Mathf.Min(n - 1, Mathf.CeilToInt(Mathf.Max(pa.y, Mathf.Max(pb.y, pc.y))));
                    for (int y = y0; y <= y1; y++)
                        for (int x = x0; x <= x1; x++)
                        {
                            float w0 = ((pb.y - pc.y) * (x - pc.x) + (pc.x - pb.x) * (y - pc.y)) / den;
                            float w1 = ((pc.y - pa.y) * (x - pc.x) + (pa.x - pc.x) * (y - pc.y)) / den;
                            float w2 = 1 - w0 - w1;
                            if (w0 < -1e-4f || w1 < -1e-4f || w2 < -1e-4f) continue;
                            int k = y * n + x;
                            Vector3 p = wv[a] * w0 + wv[b] * w1 + wv[c] * w2;
                            Vector3 nn = (na * w0 + nb * w1 + nc * w2).normalized;
                            if (above && t.painted[k])
                            {
                                // seen from above, a texel belongs to the face that looks up, and of two to the higher
                                bool up = nn.y > 0.7f, wasUp = t.nrm[k].y > 0.7f;
                                if (up != wasUp ? !up : p.y <= t.pos[k].y) continue;
                            }
                            t.painted[k] = true;
                            t.pos[k] = p;
                            t.nrm[k] = nn;
                        }
                }
            }
            for (int k = 0; k < t.painted.Length; k++) if (t.painted[k]) t.count++;
            if (t.count == 0) fault = "No texel of the mask lies on its surfaces (the mapping, or the area)";
            return t;
        }

        // ------------------------------------------------------------------ rain

        // (drift along x a metre of fall, drift along z, weight): the calm wind, the storm wind, a cone round the calm one
        private static Vector3[] RainDirections(WorldWetMaskSettings s, Material rain)
        {
            float wx = 0.35f, wz = 0.15f, sp = 10f, stormX = 1.8f, stormSp = 13f;
            if (rain != null)
            {
                if (rain.HasProperty("_WindX")) wx = rain.GetFloat("_WindX");
                if (rain.HasProperty("_WindZ")) wz = rain.GetFloat("_WindZ");
                if (rain.HasProperty("_Speed")) sp = Mathf.Max(1f, rain.GetFloat("_Speed"));
                if (rain.HasProperty("_StormWindX")) stormX = rain.GetFloat("_StormWindX");
                if (rain.HasProperty("_StormSpeed")) stormSp = Mathf.Max(1f, rain.GetFloat("_StormSpeed"));
            }
            var list = new List<Vector3>
            {
                new Vector3(wx / sp, wz / sp, 0.3f),
                new Vector3(stormX / stormSp, wz / stormSp, 0.15f),
            };
            for (int i = 0; i < 6; i++)
            {
                float a = i * Mathf.PI / 3f + 0.3f;
                list.Add(new Vector3(wx / sp + s.cone * Mathf.Cos(a), wz / sp + s.cone * Mathf.Sin(a), 0.55f / 6f));
            }
            return list.ToArray();
        }

        // What stops rain, as triangles in the world: the rain tool's list, near levels only, below the rain's top.
        private static Vector3[] BlockerTriangles(WorldRainSettings rain)
        {
            var points = new List<Vector3>();
            foreach (var group in WorldExposure.Blockers(rain).GroupBy(b => b.r))
            {
                var mf = group.Key.GetComponent<MeshFilter>();
                Mesh mesh = mf != null ? mf.sharedMesh : null;
                if (mesh == null) continue;
                Matrix4x4 m = group.Key.localToWorldMatrix;
                Vector3[] v = mesh.vertices;
                for (int i = 0; i < v.Length; i++) v[i] = m.MultiplyPoint3x4(v[i]);
                foreach (var b in group)
                {
                    if (b.sub >= mesh.subMeshCount || mesh.GetTopology(b.sub) != MeshTopology.Triangles) continue;
                    int[] t = mesh.GetTriangles(b.sub);
                    for (int i = 0; i + 2 < t.Length; i += 3)
                    {
                        Vector3 pa = v[t[i]], pb = v[t[i + 1]], pc = v[t[i + 2]];
                        if (pa.y > rain.top && pb.y > rain.top && pc.y > rain.top) continue;
                        points.Add(pa); points.Add(pb); points.Add(pc);
                    }
                }
            }
            return points.ToArray();
        }

        // The highest point on every drop's way of one direction. The ways are the lines x + y dx = const,
        // z + y dz = const; a point is exposed when nothing on its way lies above it. The lattice is that of all the
        // blockers; only the part of it the mask's surfaces need is held.
        private sealed class RainBuffer
        {
            private readonly float dx, dz, x0, z0, cell;
            private readonly int nx, nz, wx0, wz0, wnx, wnz;
            private readonly float[] top;

            public RainBuffer(float dx, float dz, Vector3[] tris, float cell, Texels texels)
            {
                this.dx = dx; this.dz = dz; this.cell = cell;
                float minX = float.MaxValue, minZ = float.MaxValue, maxX = float.MinValue, maxZ = float.MinValue;
                foreach (Vector3 p in tris)
                {
                    float kx = p.x + p.y * dx, kz = p.z + p.y * dz;
                    minX = Mathf.Min(minX, kx); maxX = Mathf.Max(maxX, kx);
                    minZ = Mathf.Min(minZ, kz); maxZ = Mathf.Max(maxZ, kz);
                }
                if (tris.Length == 0) { top = new float[0]; return; }
                x0 = minX - 1f; z0 = minZ - 1f;
                nx = Mathf.CeilToInt((maxX - minX + 2f) / cell); nz = Mathf.CeilToInt((maxZ - minZ + 2f) / cell);

                float tMinX = float.MaxValue, tMinZ = float.MaxValue, tMaxX = float.MinValue, tMaxZ = float.MinValue;
                for (int k = 0; k < texels.painted.Length; k++)
                {
                    if (!texels.painted[k]) continue;
                    Vector3 p = texels.pos[k];
                    float kx = p.x + p.y * dx, kz = p.z + p.y * dz;
                    tMinX = Mathf.Min(tMinX, kx); tMaxX = Mathf.Max(tMaxX, kx);
                    tMinZ = Mathf.Min(tMinZ, kz); tMaxZ = Mathf.Max(tMaxZ, kz);
                }
                // a sample lies up to 0.12 m off its texel along the normal and 0.12 m to its side
                const float margin = 0.6f;
                wx0 = Mathf.Clamp(Mathf.FloorToInt((tMinX - margin - x0) / cell), 0, nx);
                wz0 = Mathf.Clamp(Mathf.FloorToInt((tMinZ - margin - z0) / cell), 0, nz);
                int wx1 = Mathf.Clamp(Mathf.FloorToInt((tMaxX + margin - x0) / cell), -1, nx - 1);
                int wz1 = Mathf.Clamp(Mathf.FloorToInt((tMaxZ + margin - z0) / cell), -1, nz - 1);
                wnx = Mathf.Max(0, wx1 - wx0 + 1); wnz = Mathf.Max(0, wz1 - wz0 + 1);
                top = new float[(long)wnx * wnz];
                for (int i = 0; i < top.Length; i++) top[i] = float.NegativeInfinity;
                if (top.Length == 0) return;
                float reach = cell * 0.75f;
                for (int t = 0; t < tris.Length; t += 3)
                {
                    Vector3 a = tris[t], b = tris[t + 1], c = tris[t + 2];
                    var ka = new Vector2(a.x + a.y * dx, a.z + a.y * dz);
                    var kb = new Vector2(b.x + b.y * dx, b.z + b.y * dz);
                    var kc = new Vector2(c.x + c.y * dx, c.z + c.y * dz);
                    int ix0 = Mathf.Max(wx0, Mathf.FloorToInt((Mathf.Min(ka.x, Mathf.Min(kb.x, kc.x)) - reach - x0) / cell));
                    int ix1 = Mathf.Min(wx1, Mathf.FloorToInt((Mathf.Max(ka.x, Mathf.Max(kb.x, kc.x)) + reach - x0) / cell));
                    int iz0 = Mathf.Max(wz0, Mathf.FloorToInt((Mathf.Min(ka.y, Mathf.Min(kb.y, kc.y)) - reach - z0) / cell));
                    int iz1 = Mathf.Min(wz1, Mathf.FloorToInt((Mathf.Max(ka.y, Mathf.Max(kb.y, kc.y)) + reach - z0) / cell));
                    for (int iz = iz0; iz <= iz1; iz++)
                        for (int ix = ix0; ix <= ix1; ix++)
                        {
                            var q = new Vector2(x0 + (ix + 0.5f) * cell, z0 + (iz + 0.5f) * cell);
                            Vector3 w = Closest(q, ka, kb, kc, out float dist);
                            if (dist > reach) continue;
                            float y = a.y * w.x + b.y * w.y + c.y * w.z;
                            int k = (iz - wz0) * wnx + (ix - wx0);
                            if (y > top[k]) top[k] = y;
                        }
                }
            }

            public long Cells => top.LongLength;

            public float Top(Vector3 p)
            {
                if (top.Length == 0) return float.NegativeInfinity;
                int ix = Mathf.FloorToInt((p.x + p.y * dx - x0) / cell);
                int iz = Mathf.FloorToInt((p.z + p.y * dz - z0) / cell);
                if (ix < 0 || iz < 0 || ix >= nx || iz >= nz) return float.NegativeInfinity;
                ix -= wx0; iz -= wz0;
                if (ix < 0 || iz < 0 || ix >= wnx || iz >= wnz) return float.NegativeInfinity;
                return top[iz * wnx + ix];
            }
        }

        // closest point on a triangle in the plane (Ericson), as barycentric weights, and its distance
        private static Vector3 Closest(Vector2 p, Vector2 a, Vector2 b, Vector2 c, out float dist)
        {
            Vector2 ab = b - a, ac = c - a, ap = p - a;
            float d1 = Vector2.Dot(ab, ap), d2 = Vector2.Dot(ac, ap);
            Vector3 w;
            if (d1 <= 0 && d2 <= 0) w = new Vector3(1, 0, 0);
            else
            {
                Vector2 bp = p - b;
                float d3 = Vector2.Dot(ab, bp), d4 = Vector2.Dot(ac, bp);
                if (d3 >= 0 && d4 <= d3) w = new Vector3(0, 1, 0);
                else
                {
                    float vc = d1 * d4 - d3 * d2;
                    if (vc <= 0 && d1 >= 0 && d3 <= 0) { float v = d1 / (d1 - d3); w = new Vector3(1 - v, v, 0); }
                    else
                    {
                        Vector2 cp = p - c;
                        float d5 = Vector2.Dot(ab, cp), d6 = Vector2.Dot(ac, cp);
                        if (d6 >= 0 && d5 <= d6) w = new Vector3(0, 0, 1);
                        else
                        {
                            float vb = d5 * d2 - d1 * d6;
                            if (vb <= 0 && d2 >= 0 && d6 <= 0) { float v = d2 / (d2 - d6); w = new Vector3(1 - v, 0, v); }
                            else
                            {
                                float va = d3 * d6 - d5 * d4;
                                if (va <= 0 && (d4 - d3) >= 0 && (d5 - d6) >= 0)
                                {
                                    float v = (d4 - d3) / ((d4 - d3) + (d5 - d6));
                                    w = new Vector3(0, 1 - v, v);
                                }
                                else
                                {
                                    float den = va + vb + vc;
                                    if (Mathf.Abs(den) < 1e-12f) w = new Vector3(1, 0, 0);
                                    else { float v = vb / den, ww = vc / den; w = new Vector3(1 - v - ww, v, ww); }
                                }
                            }
                        }
                    }
                }
            }
            Vector2 cpt = a * w.x + b * w.y + c * w.z;
            dist = (p - cpt).magnitude;
            return w;
        }

        private static float[] Exposure(Texels t, Vector3[] dirs, RainBuffer[] buffers)
        {
            int n = t.n;
            var expo = new float[n * n];
            var jitter = new[] { new Vector2(0, 0), new Vector2(0.12f, 0.05f), new Vector2(-0.07f, 0.11f), new Vector2(-0.05f, -0.12f), new Vector2(0.09f, -0.08f) };
            Parallel.For(0, n, y =>
            {
                for (int x = 0; x < n; x++)
                {
                    int k = y * n + x;
                    if (!t.painted[k]) continue;
                    Vector3 nn = t.nrm[k];
                    if (nn.y < -0.3f) { expo[k] = 0; continue; }                 // undersides
                    bool floor = nn.y > 0.7f;
                    Vector3 q = t.pos[k] + nn * (floor ? 0.03f : 0.12f);
                    Vector3 side = floor ? Vector3.right : Vector3.Cross(Vector3.up, nn).normalized;
                    Vector3 side2 = floor ? Vector3.forward : Vector3.up;
                    float e = 0, wsum = 0;
                    foreach (Vector2 j in jitter)
                    {
                        Vector3 qj = q + side * j.x + side2 * (floor ? j.y : Mathf.Abs(j.y) * 0.5f);
                        for (int d = 0; d < dirs.Length; d++)
                        {
                            float w = dirs[d].z;
                            wsum += w;
                            if (buffers[d].Top(qj) <= qj.y + 0.02f) e += w;
                        }
                    }
                    expo[k] = e / wsum;
                }
            });
            return expo;
        }

        // ------------------------------------------------------------------ corners

        // A floor texel looks round for a wall, a wall texel down for the floor. What makes corners is put into a
        // physics scene of its own as mesh colliders: the scene's colliders are not asked.
        private static float[] Corners(WorldWetMaskSettings s, Texels t, List<MeshRenderer> targets, out int solids)
        {
            int n = t.n;
            var corner = new float[n * n];
            var made = new List<MeshRenderer>();
            if (s.cornerPaths != null && s.cornerPaths.Length > 0)
            {
                foreach (string path in s.cornerPaths)
                {
                    GameObject go = MCPValueConverter.FindSceneObject(path);
                    if (go == null) continue;
                    foreach (MeshRenderer r in go.GetComponentsInChildren<MeshRenderer>(false))
                    {
                        var mf = r.GetComponent<MeshFilter>();
                        if (r.enabled && mf != null && mf.sharedMesh != null && !made.Contains(r)) made.Add(r);
                    }
                }
                foreach (MeshRenderer r in targets) if (!made.Contains(r)) made.Add(r);
            }
            else
            {
                Bounds box = targets[0].bounds;
                foreach (MeshRenderer r in targets) box.Encapsulate(r.bounds);
                box.Expand(2f);
                made = WorldSolids.In(box, null);
                foreach (MeshRenderer r in targets) if (!made.Contains(r)) made.Add(r);
            }
            solids = made.Count;

            Scene scene = EditorSceneManager.NewPreviewScene();
            bool backfaces = Physics.queriesHitBackfaces;
            var cmds = new NativeArray<RaycastCommand>(Chunk, Allocator.TempJob);
            var hits = new NativeArray<RaycastHit>(Chunk, Allocator.TempJob);
            var owner = new int[Chunk];
            var floorRay = new bool[Chunk];
            var nearest = new float[n * n];
            try
            {
                foreach (MeshRenderer r in made)
                {
                    var go = new GameObject(r.name) { hideFlags = HideFlags.HideAndDontSave };
                    SceneManager.MoveGameObjectToScene(go, scene);
                    go.transform.SetPositionAndRotation(r.transform.position, r.transform.rotation);
                    go.transform.localScale = r.transform.lossyScale;
                    go.AddComponent<MeshCollider>().sharedMesh = r.GetComponent<MeshFilter>().sharedMesh;
                }
                Physics.SyncTransforms();
                Physics.queriesHitBackfaces = false;
                PhysicsScene ps = scene.GetPhysicsScene();
                var qp = new QueryParameters(~0, false, QueryTriggerInteraction.Ignore, false);
                var ring = new Vector3[8];
                for (int i = 0; i < 8; i++) ring[i] = new Vector3(Mathf.Cos(i * Mathf.PI / 4), 0, Mathf.Sin(i * Mathf.PI / 4));
                for (int k = 0; k < nearest.Length; k++) nearest[k] = s.floorCorner;
                int fill = 0;
                void Flush()
                {
                    if (fill == 0) return;
                    RaycastCommand.ScheduleBatch(cmds.GetSubArray(0, fill), hits.GetSubArray(0, fill), 256, 1).Complete();
                    for (int i = 0; i < fill; i++)
                    {
                        RaycastHit h = hits[i];
                        if (h.colliderInstanceID == 0) continue;
                        int k = owner[i];
                        if (floorRay[i]) { if (Mathf.Abs(h.normal.y) < 0.5f) nearest[k] = Mathf.Min(nearest[k], h.distance); }
                        else if (h.normal.y > 0.7f) { float c = 1 - h.distance / s.wallFoot; corner[k] = c * c; }
                    }
                    fill = 0;
                }
                for (int k = 0; k < n * n; k++)
                {
                    if (!t.painted[k]) continue;
                    Vector3 nn = t.nrm[k], p = t.pos[k];
                    if (nn.y > 0.7f)
                    {
                        Vector3 o = p + Vector3.up * 0.05f;
                        foreach (Vector3 r in ring)
                        {
                            if (fill == Chunk) Flush();
                            cmds[fill] = new RaycastCommand(ps, o, r, qp, s.floorCorner);
                            owner[fill] = k; floorRay[fill] = true;
                            fill++;
                        }
                    }
                    else if (nn.y > -0.3f && p.y < s.wallFootBelow)
                    {
                        if (fill == Chunk) Flush();
                        cmds[fill] = new RaycastCommand(ps, p + nn * 0.05f, Vector3.down, qp, s.wallFoot);
                        owner[fill] = k; floorRay[fill] = false;
                        fill++;
                    }
                }
                Flush();
                for (int k = 0; k < n * n; k++)
                {
                    if (!t.painted[k] || t.nrm[k].y <= 0.7f) continue;
                    float c = 1 - nearest[k] / s.floorCorner;
                    corner[k] = c * c;
                }
            }
            finally
            {
                cmds.Dispose(); hits.Dispose();
                Physics.queriesHitBackfaces = backfaces;
                EditorSceneManager.ClosePreviewScene(scene);
            }
            return corner;
        }

        // ------------------------------------------------------------------ moss sources and low spots

        private struct MossSource
        {
            public Vector3 p;
            public float invR2, invDown2, w;
        }

        [Serializable] private class SourceDef { public float x = 0, y = 0, z = 0, radius = 0.2f, down = 1f, weight = 0.5f; }
        [Serializable] private class SourceList { public SourceDef[] sources = null; }
        [Serializable] private class LowSpot { public float x = 0, z = 0, radius = 0.5f; }
        [Serializable] private class LowSpotList { public LowSpot[] lowSpots = null; }

        private sealed class SourceGrid
        {
            private readonly Dictionary<Vector3Int, List<MossSource>> cells = new Dictionary<Vector3Int, List<MossSource>>();
            private readonly float size;

            public SourceGrid(List<MossSource> src, float size)
            {
                this.size = size;
                foreach (MossSource s in src)
                {
                    Vector3Int k = Key(s.p);
                    if (!cells.TryGetValue(k, out var l)) cells[k] = l = new List<MossSource>();
                    l.Add(s);
                }
            }

            private Vector3Int Key(Vector3 p) => new Vector3Int(Mathf.FloorToInt(p.x / size), Mathf.FloorToInt(p.y / size), Mathf.FloorToInt(p.z / size));

            // gaussian bumps, stretched downward below a source: water runs down a wall
            public float Sum(Vector3 p)
            {
                Vector3Int c = Key(p);
                float s = 0;
                for (int z = -1; z <= 1; z++)
                    for (int y = -1; y <= 1; y++)
                        for (int x = -1; x <= 1; x++)
                        {
                            if (!cells.TryGetValue(new Vector3Int(c.x + x, c.y + y, c.z + z), out var l)) continue;
                            foreach (MossSource m in l)
                            {
                                float dx = p.x - m.p.x, dy = p.y - m.p.y, dz = p.z - m.p.z;
                                float q = (dx * dx + dz * dz) * m.invR2 + dy * dy * (dy < 0 ? m.invDown2 : m.invR2);
                                if (q < 9f) s += m.w * Mathf.Exp(-q);
                            }
                        }
                return s;
            }
        }

        private static List<MossSource> MossSources(WorldWetMaskSettings s, out string fault)
        {
            fault = null;
            var list = new List<MossSource>();
            if (string.IsNullOrEmpty(s.mossSourcesPath)) return list;
            if (!File.Exists(s.mossSourcesPath)) { fault = "The wet mask settings name a moss sources file that is missing: " + s.mossSourcesPath; return null; }
            var doc = JsonUtility.FromJson<SourceList>(File.ReadAllText(s.mossSourcesPath));
            foreach (SourceDef d in doc?.sources ?? new SourceDef[0])
            {
                float r = Mathf.Max(0.001f, d.radius), down = Mathf.Max(0.001f, d.down);
                list.Add(new MossSource { p = new Vector3(d.x, d.y, d.z), invR2 = 1f / (r * r), invDown2 = 1f / (r * r * down * down), w = d.weight });
            }
            return list;
        }

        private static LowSpot[] LowSpots(WorldWetMaskSettings s, out string fault)
        {
            fault = null;
            if (string.IsNullOrEmpty(s.lowSpotsPath)) return new LowSpot[0];
            if (!File.Exists(s.lowSpotsPath)) { fault = "The wet mask settings name a low spots file that is missing: " + s.lowSpotsPath; return null; }
            return JsonUtility.FromJson<LowSpotList>(File.ReadAllText(s.lowSpotsPath))?.lowSpots ?? new LowSpot[0];
        }

        // ------------------------------------------------------------------ helpers

        // a gaussian over floor texels only: in a uv layout the neighbours of a floor texel are often walls
        private static float[] MaskedBlur(float[] src, bool[] painted, Vector3[] nrm, int n, float sigma)
        {
            int r = Mathf.CeilToInt(sigma * 2.5f);
            var k = new float[2 * r + 1];
            for (int i = -r; i <= r; i++) k[i + r] = Mathf.Exp(-i * i / (2 * sigma * sigma));
            var ok = new bool[n * n];
            for (int i = 0; i < n * n; i++) ok[i] = painted[i] && nrm[i].y > 0.9f;
            var tmp = new float[n * n];
            var dst = new float[n * n];
            Parallel.For(0, n, y =>
            {
                for (int x = 0; x < n; x++)
                {
                    if (!ok[y * n + x]) continue;
                    float s = 0, w = 0;
                    for (int i = -r; i <= r; i++)
                    {
                        int xx = x + i;
                        if (xx < 0 || xx >= n || !ok[y * n + xx]) continue;
                        s += src[y * n + xx] * k[i + r]; w += k[i + r];
                    }
                    tmp[y * n + x] = w > 0 ? s / w : 0;
                }
            });
            Parallel.For(0, n, y =>
            {
                for (int x = 0; x < n; x++)
                {
                    if (!ok[y * n + x]) continue;
                    float s = 0, w = 0;
                    for (int i = -r; i <= r; i++)
                    {
                        int yy = y + i;
                        if (yy < 0 || yy >= n || !ok[yy * n + x]) continue;
                        s += tmp[yy * n + x] * k[i + r]; w += k[i + r];
                    }
                    dst[y * n + x] = w > 0 ? s / w : 0;
                }
            });
            return dst;
        }

        // the islands grow outward ring by ring: a new texel takes the mean of its painted neighbours
        private static void DilateInto(Color32[] px, bool[] painted, int n, int steps)
        {
            var done = (bool[])painted.Clone();
            var queued = new bool[n * n];
            var front = new List<int>();
            void Enqueue(int k)
            {
                int x = k % n, y = k / n;
                for (int j = -1; j <= 1; j++)
                    for (int i = -1; i <= 1; i++)
                    {
                        int xx = x + i, yy = y + j;
                        if (xx < 0 || yy < 0 || xx >= n || yy >= n) continue;
                        int kk = yy * n + xx;
                        if (done[kk] || queued[kk]) continue;
                        queued[kk] = true;
                        front.Add(kk);
                    }
            }
            for (int k = 0; k < n * n; k++) if (painted[k]) Enqueue(k);
            for (int s = 0; s < steps && front.Count > 0; s++)
            {
                int[] cur = front.ToArray();
                front.Clear();
                var val = new Color32[cur.Length];
                for (int f = 0; f < cur.Length; f++)
                {
                    int x = cur[f] % n, y = cur[f] / n;
                    int r = 0, g = 0, b = 0, a = 0, count = 0;
                    for (int j = -1; j <= 1; j++)
                        for (int i = -1; i <= 1; i++)
                        {
                            int xx = x + i, yy = y + j;
                            if (xx < 0 || yy < 0 || xx >= n || yy >= n) continue;
                            int kk = yy * n + xx;
                            if (!done[kk]) continue;
                            Color32 c = px[kk]; r += c.r; g += c.g; b += c.b; a += c.a; count++;
                        }
                    val[f] = count == 0 ? new Color32(0, 0, 0, 0) : new Color32((byte)(r / count), (byte)(g / count), (byte)(b / count), (byte)(a / count));
                }
                for (int f = 0; f < cur.Length; f++) { px[cur[f]] = val[f]; done[cur[f]] = true; }
                foreach (int k in cur) Enqueue(k);
            }
        }

        private static byte B(float v) => (byte)Mathf.Clamp(Mathf.RoundToInt(v * 255f), 0, 255);

        private static Color32[] LoadPng(string path, out int width, out int height)
        {
            var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false, true);
            tex.LoadImage(File.ReadAllBytes(path));
            width = tex.width; height = tex.height;
            Color32[] px = tex.GetPixels32();
            Object.DestroyImmediate(tex);
            return px;
        }

        private static byte[] Png(Color32[] px, int n)
        {
            var tex = new Texture2D(n, n, TextureFormat.RGBA32, false, true);
            tex.SetPixels32(px);
            tex.Apply(false);
            byte[] data = tex.EncodeToPNG();
            Object.DestroyImmediate(tex);
            return data;
        }

        // ------------------------------------------------------------------ one place

        // world/wet_mask_probe
        public static string Probe(WorldWetMaskSettings s, List<Vector2> places, int size, bool listWays)
        {
            WorldRainSettings rain = s.rain;
            if (rain == null)
            {
                rain = WorldToolsSettings.Find<WorldRainSettings>(null, out string error);
                if (rain == null) return MCPEnvelope.Error("What stops rain is the rain settings' list: " + error, McpReason.NotFound, false);
            }
            int n = Mathf.Clamp(size > 0 ? size : s.size, 16, 8192);
            List<MeshRenderer> targets = Targets(s, out string fault);
            if (fault != null) return MCPEnvelope.Error(fault, McpReason.NotFound, false);
            Texels t = Rasterize(s, targets, n, out fault);
            if (fault != null) return MCPEnvelope.Error(fault, McpReason.InvalidParams, false);
            bool above = s.mapping == WorldWetMaskSettings.Mapping.WorldXZ;
            float cell = Mathf.Max(0.005f, s.cell), reach = cell * 0.75f;
            Vector3[] dirs = RainDirections(s, rain.material);

            // the sample of each place: where the bake's middle sample of that texel lies
            var texel = new int[places.Count];
            var q = new Vector3[places.Count];
            for (int i = 0; i < places.Count; i++)
            {
                float u = above ? (places[i].x - s.area.x) / s.area.width : places[i].x, v = above ? (places[i].y - s.area.y) / s.area.height : places[i].y;
                int x = Mathf.FloorToInt(u * n), y = Mathf.FloorToInt(v * n);
                texel[i] = x < 0 || y < 0 || x >= n || y >= n || !t.painted[y * n + x] ? -1 : y * n + x;
                if (texel[i] < 0) continue;
                Vector3 nn = t.nrm[texel[i]];
                q[i] = t.pos[texel[i]] + nn * (nn.y > 0.7f ? 0.03f : 0.12f);
            }
            var top = new float[places.Count, dirs.Length];
            var by = new Renderer[places.Count, dirs.Length];
            for (int i = 0; i < places.Count; i++) for (int d = 0; d < dirs.Length; d++) top[i, d] = float.NegativeInfinity;
            foreach (var group in WorldExposure.Blockers(rain).GroupBy(b => b.r))
            {
                var mf = group.Key.GetComponent<MeshFilter>();
                Mesh mesh = mf != null ? mf.sharedMesh : null;
                if (mesh == null) continue;
                // a renderer whose bounds, moved along a rain way, never pass over a place is left out
                Bounds box = group.Key.bounds;
                var near = new List<int>();
                for (int i = 0; i < places.Count; i++)
                    if (texel[i] >= 0 && box.max.y > q[i].y)
                    {
                        float fall = box.max.y - q[i].y + 1f, slack = fall * 0.5f + 1f;
                        if (q[i].x > box.min.x - slack && q[i].x < box.max.x + slack && q[i].z > box.min.z - slack && q[i].z < box.max.z + slack) near.Add(i);
                    }
                if (near.Count == 0) continue;
                Matrix4x4 m = group.Key.localToWorldMatrix;
                Vector3[] v = mesh.vertices;
                for (int i = 0; i < v.Length; i++) v[i] = m.MultiplyPoint3x4(v[i]);
                foreach (var b in group)
                {
                    if (b.sub >= mesh.subMeshCount || mesh.GetTopology(b.sub) != MeshTopology.Triangles) continue;
                    int[] tri = mesh.GetTriangles(b.sub);
                    for (int k = 0; k + 2 < tri.Length; k += 3)
                    {
                        Vector3 pa = v[tri[k]], pb = v[tri[k + 1]], pc = v[tri[k + 2]];
                        if (pa.y > rain.top && pb.y > rain.top && pc.y > rain.top) continue;
                        for (int d = 0; d < dirs.Length; d++)
                        {
                            float dx = dirs[d].x, dz = dirs[d].y;
                            var ka = new Vector2(pa.x + pa.y * dx, pa.z + pa.y * dz);
                            var kb = new Vector2(pb.x + pb.y * dx, pb.z + pb.y * dz);
                            var kc = new Vector2(pc.x + pc.y * dx, pc.z + pc.y * dz);
                            float minX = Mathf.Min(ka.x, Mathf.Min(kb.x, kc.x)) - reach, maxX = Mathf.Max(ka.x, Mathf.Max(kb.x, kc.x)) + reach;
                            float minZ = Mathf.Min(ka.y, Mathf.Min(kb.y, kc.y)) - reach, maxZ = Mathf.Max(ka.y, Mathf.Max(kb.y, kc.y)) + reach;
                            foreach (int i in near)
                            {
                                var kq = new Vector2(q[i].x + q[i].y * dx, q[i].z + q[i].y * dz);
                                if (kq.x < minX || kq.x > maxX || kq.y < minZ || kq.y > maxZ) continue;
                                Vector3 w = Closest(kq, ka, kb, kc, out float dist);
                                if (dist > reach) continue;
                                float y = pa.y * w.x + pb.y * w.y + pc.y * w.z;
                                if (y > top[i, d]) { top[i, d] = y; by[i, d] = group.Key; }
                            }
                        }
                    }
                }
            }
            var list = new JArray();
            for (int i = 0; i < places.Count; i++)
            {
                var row = new JObject { ["place"] = new JArray(places[i].x, places[i].y) };
                if (texel[i] < 0) { row["onASurface"] = false; list.Add(row); continue; }
                Vector3 p = t.pos[texel[i]];
                row["onASurface"] = true;
                row["at"] = new JArray(Math.Round(p.x, 3), Math.Round(p.y, 3), Math.Round(p.z, 3));
                float e = 0, wsum = 0;
                var ways = new JArray();
                var stoppers = new Dictionary<string, float>();
                for (int d = 0; d < dirs.Length; d++)
                {
                    bool open = top[i, d] <= q[i].y + 0.02f;
                    wsum += dirs[d].z;
                    if (open) e += dirs[d].z;
                    var way = new JObject { ["drift"] = new JArray(Math.Round(dirs[d].x, 4), Math.Round(dirs[d].y, 4)), ["weight"] = Math.Round(dirs[d].z, 4), ["open"] = open };
                    if (!open)
                    {
                        string name = WorldSolids.PathOf(by[i, d].transform);
                        way["stoppedBy"] = name;
                        way["metresAbove"] = Math.Round(top[i, d] - p.y, 2);
                        stoppers[name] = stoppers.TryGetValue(name, out float had) ? had + dirs[d].z : dirs[d].z;
                    }
                    ways.Add(way);
                }
                row["exposure"] = Math.Round(e / wsum, 3);
                row["stoppedBy"] = new JArray(stoppers.OrderByDescending(kv => kv.Value).Select(kv => kv.Key));
                if (listWays) row["ways"] = ways;
                list.Add(row);
            }
            return MCPJson.Ok(new JObject { ["size"] = n, ["cell"] = cell, ["places"] = list });
        }

        // ------------------------------------------------------------------ the bake

        // world/wet_mask_bake
        public static string Bake(WorldWetMaskSettings s, bool write, int size, string compare, string difference)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return MCPEnvelope.Error("The editor is in play mode", McpReason.InvalidParams, false);
            if (string.IsNullOrEmpty(s.path) || !s.path.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
                return MCPEnvelope.Error("The wet mask settings name no .png path to write", McpReason.InvalidParams, false);
            if (s.mapping == WorldWetMaskSettings.Mapping.WorldXZ && (s.area.width <= 0f || s.area.height <= 0f))
                return MCPEnvelope.Error("The wet mask settings' area has no width or depth", McpReason.InvalidParams, false);
            WorldRainSettings rain = s.rain;
            if (rain == null)
            {
                rain = WorldToolsSettings.Find<WorldRainSettings>(null, out string error);
                if (rain == null) return MCPEnvelope.Error("What stops rain is the rain settings' list: " + error, McpReason.NotFound, false);
            }
            var sw = Stopwatch.StartNew();
            int n = Mathf.Clamp(size > 0 ? size : s.size, 16, 8192);
            List<MeshRenderer> targets = Targets(s, out string fault);
            if (fault != null) return MCPEnvelope.Error(fault, McpReason.NotFound, false);
            Texels t = Rasterize(s, targets, n, out fault);
            if (fault != null) return MCPEnvelope.Error(fault, McpReason.InvalidParams, false);
            List<MossSource> sources = MossSources(s, out fault);
            if (fault != null) return MCPEnvelope.Error(fault, McpReason.NotFound, false);
            LowSpot[] lowSpots = LowSpots(s, out fault);
            if (fault != null) return MCPEnvelope.Error(fault, McpReason.NotFound, false);
            Color32[] stainPx = null;
            int stainW = 0, stainH = 0;
            if (!string.IsNullOrEmpty(s.stainsPath))
            {
                if (!File.Exists(s.stainsPath)) return MCPEnvelope.Error("The wet mask settings name a stains picture that is missing: " + s.stainsPath, McpReason.NotFound, false);
                stainPx = LoadPng(s.stainsPath, out stainW, out stainH);
            }

            // ---- rain exposure
            float cell = Mathf.Max(0.005f, s.cell);
            Vector3[] dirs = RainDirections(s, rain.material);
            Vector3[] blockers = BlockerTriangles(rain);
            var buffers = new RainBuffer[dirs.Length];
            Parallel.For(0, dirs.Length, d => buffers[d] = new RainBuffer(dirs[d].x, dirs[d].y, blockers, cell, t));
            float[] expo = Exposure(t, dirs, buffers);
            long cells = buffers.Sum(b => b.Cells);
            buffers = null;

            // ---- corners
            float[] corner = Corners(s, t, targets, out int solids);

            // ---- stains
            var stain = new float[n * n];
            if (stainPx != null)
            {
                int channel = Mathf.Clamp(s.stainsChannel, 0, 3);
                float range = Mathf.Max(1e-4f, s.stainsRange);
                for (int k = 0; k < n * n; k++)
                {
                    if (!t.painted[k] || t.nrm[k].y < 0.9f) continue;
                    float u = (k % n + 0.5f) / n, v = (k / n + 0.5f) / n;
                    int sx = Mathf.Clamp((int)(u * stainW), 0, stainW - 1), sy = Mathf.Clamp((int)(v * stainH), 0, stainH - 1);
                    Color32 c = stainPx[sy * stainW + sx];
                    float value = (channel == 0 ? c.r : channel == 1 ? c.g : channel == 2 ? c.b : c.a) / 255f;
                    stain[k] = Mathf.Clamp01((value - s.stainsFrom) / range);
                }
            }
            float[] stainBlur = MaskedBlur(stain, t.painted, t.nrm, n, Mathf.Max(2f, 5f * n / 2048f));

            // ---- combine
            var grid = new SourceGrid(sources, 1f);
            var px = new Color32[n * n];
            Parallel.For(0, n, y =>
            {
                for (int x = 0; x < n; x++)
                {
                    int k = y * n + x;
                    if (!t.painted[k]) continue;
                    Vector3 p = t.pos[k], nn = t.nrm[k];
                    float e = expo[k], c = corner[k];

                    float sum = grid.Sum(p);
                    float big = WorldWetMaskNoise.Fbm(p * 0.9f, 3);
                    float fine = WorldWetMaskNoise.Fbm(p * 3.1f + new Vector3(17, 3, 9), 2);
                    if (nn.y > -0.3f)
                    {
                        sum += s.cornerMoss * c * Mathf.Lerp(0.35f, 1f, e) * (0.4f + big);                               // corners collect damp
                        if (nn.y > 0.7f && p.y > s.ledgeAbove) sum += s.ledgeMoss * e * Mathf.Max(0, big - 0.32f) * 2f;   // exposed ledges
                        if (nn.y <= 0.7f) sum += s.wallMoss * e * Mathf.Max(0, big - 0.62f) * 3f;                       // stray wall patches
                    }
                    float moss = 1 - Mathf.Exp(-sum * (0.55f + 0.9f * big) * (0.8f + 0.4f * fine));

                    float pud = 0;
                    if (nn.y > 0.9f)
                    {
                        float pool = WorldWetMaskNoise.Field(p.x, p.z, s.poolPeriod, 5);
                        float ragged = WorldWetMaskNoise.Field(p.x, p.z, s.raggedPeriod, 9);
                        float low = 0;
                        if (lowSpots.Length > 0)
                        {
                            foreach (LowSpot q in lowSpots)
                            {
                                float dx = (p.x - q.x) / q.radius, dz = (p.z - q.z) / q.radius;
                                float d2 = dx * dx + dz * dz;
                                if (d2 < 9f) low += Mathf.Exp(-d2);
                            }
                            low = s.lowSpotDepth * Mathf.Clamp01(low);
                        }
                        pud = Mathf.Clamp01(s.puddleBase + (pool - 0.5f) * 1.6f + (ragged - 0.5f) * 0.5f + 0.25f * c + 0.15f * (stainBlur[k] - 0.3f) + low);
                        pud *= Mathf.Clamp01((e - 0.45f) / 0.4f);
                    }
                    px[k] = new Color32(B(moss), B(e), B(pud), B(c));
                }
            });

            // ---- what the surfaces hold, before the mask grows past them
            double eSum = 0, mSum = 0;
            int pudN = 0, mossN = 0, floorN = 0, cornerN = 0;
            for (int k = 0; k < n * n; k++)
            {
                if (!t.painted[k]) continue;
                eSum += expo[k];
                mSum += px[k].r / 255.0;
                if (px[k].r > 128) mossN++;
                if (px[k].a > 0) cornerN++;
                if (t.nrm[k].y > 0.9f) { floorN++; if (px[k].b > 128) pudN++; }
            }
            var result = new JObject
            {
                ["path"] = s.path,
                ["size"] = n,
                ["surfaces"] = targets.Count,
                ["texels"] = t.count,
                ["squareMetres"] = Math.Round(t.area, 1),
                ["centimetresATexel"] = Math.Round(100.0 * Math.Sqrt(t.area / Math.Max(1, t.count)), 2),
                ["exposureMean"] = Math.Round(eSum / Math.Max(1, t.count), 4),
                ["mossMean"] = Math.Round(mSum / Math.Max(1, t.count), 4),
                ["mossOverHalf"] = Math.Round(mossN / (double)Math.Max(1, t.count), 4),
                ["floorTexels"] = floorN,
                ["floorUnderWaterAtHalf"] = Math.Round(pudN / (double)Math.Max(1, floorN), 4),
                ["inACorner"] = Math.Round(cornerN / (double)Math.Max(1, t.count), 4),
                ["rainDirections"] = dirs.Length,
                ["blockingTriangles"] = blockers.Length / 3,
                ["rainBufferCells"] = cells,
                ["cornerSolids"] = solids,
                ["mossSources"] = sources.Count,
                ["lowSpots"] = lowSpots.Length,
            };

            // ---- against a mask on disk, texel by texel on the surfaces
            string other = !string.IsNullOrEmpty(compare) ? compare : s.path;
            if (File.Exists(other))
            {
                Color32[] file = LoadPng(other, out int fw, out int fh);
                var cmp = new JObject { ["file"] = other };
                if (fw != n || fh != n) cmp["sizes"] = fw + " x " + fh + " against " + n + " x " + n;
                else
                {
                    var abs = new double[4];
                    var near = new int[4];
                    int bothOpen = 0, bothCovered = 0, bakedOpen = 0, bakedCovered = 0;
                    Color32[] diff = string.IsNullOrEmpty(difference) ? null : new Color32[n * n];
                    for (int k = 0; k < n * n; k++)
                    {
                        if (!t.painted[k]) continue;
                        Color32 a = px[k], b = file[k];
                        int dr = Math.Abs(a.r - b.r), dg = Math.Abs(a.g - b.g), db = Math.Abs(a.b - b.b), da = Math.Abs(a.a - b.a);
                        abs[0] += dr; abs[1] += dg; abs[2] += db; abs[3] += da;
                        if (dr <= 26) near[0]++; if (dg <= 26) near[1]++; if (db <= 26) near[2]++; if (da <= 26) near[3]++;
                        bool open = a.g >= 128, fileOpen = b.g >= 128;
                        if (open && fileOpen) bothOpen++; else if (!open && !fileOpen) bothCovered++; else if (open) bakedOpen++; else bakedCovered++;
                        if (diff != null)
                            diff[k] = open == fileOpen ? new Color32((byte)(open ? 70 : 20), (byte)(open ? 110 : 20), (byte)(open ? 70 : 20), 255)
                                : open ? new Color32(40, 90, 255, 255) : new Color32(255, 60, 40, 255);
                    }
                    double count = Math.Max(1, t.count);
                    string[] names = { "moss", "exposure", "puddle", "corner" };
                    for (int c = 0; c < 4; c++)
                        cmp[names[c]] = new JObject { ["meanDifference"] = Math.Round(abs[c] / count / 255.0, 4), ["within0.1"] = Math.Round(near[c] / count, 4) };
                    cmp["exposureAtHalf"] = new JObject
                    {
                        ["bothOpen"] = Math.Round(bothOpen / count, 4), ["bothCovered"] = Math.Round(bothCovered / count, 4),
                        ["openHereCoveredInTheFile"] = Math.Round(bakedOpen / count, 4), ["coveredHereOpenInTheFile"] = Math.Round(bakedCovered / count, 4),
                    };
                    if (diff != null)
                    {
                        string dir = Path.GetDirectoryName(difference);
                        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                        File.WriteAllBytes(difference, Png(diff, n));
                        cmp["difference"] = difference;
                    }
                }
                result["against"] = cmp;
            }

            DilateInto(px, t.painted, n, Mathf.Max(0, s.dilate));
            byte[] png = Png(px, n);
            bool same = File.Exists(s.path) && File.ReadAllBytes(s.path).SequenceEqual(png);
            result["identical"] = same;
            result["written"] = false;
            bool asset = s.path.StartsWith("Assets/", StringComparison.Ordinal) || s.path.StartsWith("Assets\\", StringComparison.Ordinal);
            if (write && !same)
            {
                if (asset)
                {
                    string folderError = OTTLabsMCPEditorUtil.EnsureFolder(Path.GetDirectoryName(s.path));
                    if (folderError != null) return MCPEnvelope.Error(folderError, McpReason.InvalidParams, false);
                }
                else if (!string.IsNullOrEmpty(Path.GetDirectoryName(s.path))) Directory.CreateDirectory(Path.GetDirectoryName(s.path));
                File.WriteAllBytes(s.path, png);
                if (asset) AssetDatabase.ImportAsset(s.path, ImportAssetOptions.ForceUpdate);
                result["written"] = true;
            }
            if (write && asset && AssetImporter.GetAtPath(s.path) is TextureImporter imp)
            {
                // a data map: linear, clamped, with mips, at its own size
                bool dirty = imp.sRGBTexture || imp.wrapMode != TextureWrapMode.Clamp || imp.maxTextureSize != n ||
                             imp.textureCompression != TextureImporterCompression.CompressedHQ || imp.alphaIsTransparency || !imp.mipmapEnabled;
                if (dirty)
                {
                    imp.sRGBTexture = false;
                    imp.alphaIsTransparency = false;
                    imp.wrapMode = TextureWrapMode.Clamp;
                    imp.maxTextureSize = n;
                    imp.mipmapEnabled = true;
                    imp.textureCompression = TextureImporterCompression.CompressedHQ;
                    imp.SaveAndReimport();
                    result["importSettingsSet"] = true;
                }
            }
            result["seconds"] = Math.Round(sw.Elapsed.TotalSeconds, 1);
            return MCPJson.Ok(result);
        }
    }
}
