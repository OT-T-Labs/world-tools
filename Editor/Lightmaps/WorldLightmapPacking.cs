using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using UnityEngine;

namespace OTTLabs.Editor.World
{
    /// <summary>
    /// What Bakery's two atlas packers give the members of a lightmap group, predicted before a bake: each run as
    /// Bakery runs it, on the members' lightmap UV bounds. Bakery's own packer ("Default") gives every member a
    /// rectangle of its bounds at one scale for all and keeps a texel square; its xatlas packer packs tighter and
    /// stretches the packed atlas onto the square lightmap, one factor an axis, which stretches every texel of a group
    /// whose atlas does not come out square.
    /// </summary>
    internal static class WorldLightmapPacking
    {
        /// <summary>A renderer as a packer sees it.</summary>
        public sealed class Member
        {
            public MeshRenderer r;
            /// <summary>Bakery's measure: twice the world area, times the renderer's scale in lightmap.</summary>
            public float area;
            /// <summary>The world area in square metres.</summary>
            public float world;
            /// <summary>Texels a metre at one texel to a UV unit.</summary>
            public float d1;
            /// <summary>The lightmap UVs' bounds: min x, min y, max x, max y.</summary>
            public Vector4 uvb;
        }

        public static Member Measure(MeshRenderer r)
        {
            var mf = r.GetComponent<MeshFilter>();
            Mesh mesh = mf != null ? mf.sharedMesh : null;
            if (mesh == null) return null;
            var uv = new List<Vector2>();
            mesh.GetUVs(1, uv);
            if (uv.Count == 0) mesh.GetUVs(0, uv);
            if (uv.Count == 0) return null;
            Vector3[] verts = mesh.vertices;
            Matrix4x4 l2w = r.transform.localToWorldMatrix;
            for (int i = 0; i < verts.Length; i++) verts[i] = l2w.MultiplyPoint3x4(verts[i]);
            float area = 0f;
            double world = 0, uvArea = 0;
            var b = new Vector4(1f, 1f, 0f, 0f);
            for (int s = 0; s < mesh.subMeshCount; s++)
            {
                if (mesh.GetTopology(s) != MeshTopology.Triangles) continue;
                int[] t = mesh.GetTriangles(s);
                for (int i = 0; i < t.Length; i += 3)
                {
                    float c = Vector3.Cross(verts[t[i + 1]] - verts[t[i]], verts[t[i + 2]] - verts[t[i]]).magnitude;
                    area += c;
                    world += c * 0.5;
                    Vector2 p = uv[t[i]], q = uv[t[i + 1]], w = uv[t[i + 2]];
                    uvArea += Math.Abs((q.x - p.x) * (w.y - p.y) - (q.y - p.y) * (w.x - p.x)) * 0.5;
                    Grow(ref b, p); Grow(ref b, q); Grow(ref b, w);
                }
            }
            return new Member { r = r, area = area * r.scaleInLightmap, world = (float)world, d1 = world > 0 ? (float)Math.Sqrt(uvArea / world) : 0f, uvb = b };
        }

        private static void Grow(ref Vector4 b, Vector2 u)
        {
            if (u.x < b.x) b.x = u.x;
            if (u.y < b.y) b.y = u.y;
            if (u.x > b.z) b.z = u.x;
            if (u.y > b.w) b.w = u.y;
        }

        // Bakery's atlas tree (ftBuildGraphics.AtlasNode)
        private sealed class Node
        {
            public Node c0, c1;
            public Rect rc;
            private bool used, leaf = true;

            public Node Insert(Rect rect)
            {
                if (!leaf) return c0.Insert(rect) ?? c1.Insert(rect);
                if (used) return null;
                if (!(rect.width <= rc.width && rect.height <= rc.height)) return null;
                if (rect.width == rc.width && rect.height == rc.height) { used = true; return this; }
                c0 = new Node(); c1 = new Node();
                float dw = rc.width - rect.width, dh = rc.height - rect.height;
                if (dw > dh)
                {
                    c0.rc = new Rect(rc.x, rc.y, rect.width, rc.height);
                    c1.rc = new Rect(rc.x + rect.width, rc.y, rc.width - rect.width, rc.height);
                }
                else
                {
                    c0.rc = new Rect(rc.x, rc.y, rc.width, rect.height);
                    c1.rc = new Rect(rc.x, rc.y + rect.height, rc.width, rc.height - rect.height);
                }
                leaf = false;
                return c0.Insert(rect);
            }
        }

        // The order both packers take the members in, and each member's share of the group (NormalizeHolderArea).
        private static List<Member> Order(List<Member> ms, out Dictionary<Member, float> share)
        {
            float sum = 0f;
            foreach (Member m in ms) sum += m.area * ((m.uvb.z - m.uvb.x) * (m.uvb.w - m.uvb.y));
            var a = new Dictionary<Member, float>();
            foreach (Member m in ms) a[m] = m.area * (1f / sum);
            share = a;
            return ms.OrderByDescending(m => a[m]).ThenByDescending(m => m.r.name, StringComparer.CurrentCulture).ToList();
        }

        // A member's rectangle before packing: its share as a square, drawn out to the shape of its UV bounds.
        private static void Shape(Member m, float share, out float w, out float h)
        {
            w = Mathf.Sqrt(share); h = w;
            float uw = m.uvb.z - m.uvb.x, uh = m.uvb.w - m.uvb.y;
            if (uw == 0f && uh == 0f) w = h = 0f;
            else if (uh / uw <= 1f) w /= uh / uw;
            else h *= uh / uw;
        }

        // The scale and offset that put a member's UV bounds on a rectangle of the atlas.
        private static Rect OnBounds(Member m, Rect rc)
        {
            float uw = m.uvb.z - m.uvb.x, uh = m.uvb.w - m.uvb.y;
            rc.x -= m.uvb.x * (rc.width / uw);
            rc.y -= m.uvb.y * (rc.height / uh);
            rc.width /= uw;
            rc.height /= uh;
            return rc;
        }

        /// <summary>
        /// The scale and offset Bakery's own packer gives each member of a packed group at a lightmap size: the members
        /// by area, shrunk by 0.75 until all fit, grown by 1.01 until one does not, the whole scaled by its longer side.
        /// Null and the reason when a member does not fit.
        /// </summary>
        public static Dictionary<MeshRenderer, Vector4> PackDefault(List<Member> ms, int res, int padTexels, out string fault)
        {
            fault = null;
            List<Member> order = Order(ms, out var a);
            var rects = new Dictionary<MeshRenderer, Rect>();
            float scale = 1f;
            bool repack = true, stage2 = false, final = false;
            int tries = 0;
            while (repack)
            {
                repack = false;
                var root = new Node { rc = new Rect(0f, 0f, 1f, 1f) };
                foreach (Member m in order)
                {
                    Shape(m, a[m], out float w, out float h);
                    float tw = Mathf.Max(Mathf.Min(w * scale, 1f), 1f / res), th = Mathf.Max(Mathf.Min(h * scale, 1f), 1f / res);
                    Node node = root.Insert(new Rect(0f, 0f, tw, th));
                    if (node == null)
                    {
                        if (!stage2)
                        {
                            if (++tries < 100) { repack = true; scale *= 0.75f; break; }
                        }
                        else { repack = true; scale /= 1.01f; final = true; tries = 0; break; }
                        fault = m.r.name + " does not fit";
                        return null;
                    }
                    float p = (float)padTexels / res;
                    rects[m.r] = OnBounds(m, new Rect(node.rc.x + p, node.rc.y + p, node.rc.width - p * 2f, node.rc.height - p * 2f));
                }
                if (final) { if (!repack) break; continue; }
                if (!repack && !stage2) { stage2 = true; repack = true; scale *= 1.01f; tries = 0; }
                else if (stage2)
                {
                    if (++tries == 100) break;
                    repack = true;
                    scale *= 1.01f;
                }
            }
            float maxx = 0f, maxy = 0f;
            foreach (Rect rc in rects.Values)
            {
                maxx = Mathf.Max(maxx, rc.x + rc.width);
                maxy = Mathf.Max(maxy, rc.y + rc.height);
            }
            float k = 1f / Mathf.Max(maxx, maxy);
            return rects.ToDictionary(q => q.Key, q => new Vector4(q.Value.width * k, q.Value.height * k, q.Value.x * k, q.Value.y * k));
        }

        /// <summary>
        /// The scale and offset Bakery's xatlas packer gives each member of a packed group at a lightmap size, without
        /// hole filling: each member a rectangle of its UV bounds, packed by xatlas, the packed atlas normalised an axis.
        /// Null and the reason when xatlas cannot be called or makes more than one atlas.
        /// </summary>
        public static Dictionary<MeshRenderer, Vector4> PackXatlas(List<Member> ms, int res, out string fault)
        {
            WorldLightmapBakery.Xatlas x = WorldLightmapBakery.Packing(out fault);
            if (x == null) return null;
            int pad = WorldLightmapBakery.XatlasPadding;
            bool align = WorldLightmapBakery.XatlasBlockAlign;
            List<Member> order = Order(ms, out var a);
            IntPtr atlas = x.Create();
            var result = new Dictionary<MeshRenderer, Vector4>();
            try
            {
                int[] quad = { 0, 1, 2, 2, 3, 0 };
                foreach (Member m in order)
                {
                    Shape(m, a[m], out float w, out float h);
                    var uv = new[] { new Vector2(0f, 0f), new Vector2(w, 0f), new Vector2(w, h), new Vector2(0f, h) };
                    GCHandle pin = GCHandle.Alloc(uv, GCHandleType.Pinned);
                    int err;
                    try { err = x.AddUVMesh(atlas, 4, pin.AddrOfPinnedObject(), 6, quad, false); }
                    finally { pin.Free(); }
                    if (err != 0) { fault = "xatlas refused " + m.r.name + " (" + err + ")"; return null; }
                }
                x.Pack(atlas, 4096, 0f, res, 0, pad, x.BruteForce, align);
                int count = x.AtlasCount(atlas);
                if (count != 1) { fault = "xatlas made " + count + " atlases"; return null; }
                x.Normalize(atlas, new int[count], WorldLightmapBakery.XatlasPreferDensity);
                for (int i = 0; i < order.Count; i++)
                {
                    Member m = order[i];
                    int nv = x.VertexCount(atlas, i), ni = x.IndexCount(atlas, i);
                    var uv = new Vector2[nv];
                    var xr = new int[nv];
                    var ix = new int[ni];
                    GCHandle hu = GCHandle.Alloc(uv, GCHandleType.Pinned), hx = GCHandle.Alloc(xr, GCHandleType.Pinned), hi = GCHandle.Alloc(ix, GCHandleType.Pinned);
                    try { x.GetData(atlas, i, hu.AddrOfPinnedObject(), hx.AddrOfPinnedObject(), hi.AddrOfPinnedObject()); }
                    finally { hu.Free(); hx.Free(); hi.Free(); }
                    float minU = float.MaxValue, minV = float.MaxValue, maxU = -float.MaxValue, maxV = -float.MaxValue;
                    foreach (Vector2 p in uv)
                    {
                        minU = Mathf.Min(minU, p.x); minV = Mathf.Min(minV, p.y);
                        maxU = Mathf.Max(maxU, p.x); maxV = Mathf.Max(maxV, p.y);
                    }
                    Rect rc = OnBounds(m, new Rect(minU, minV, maxU - minU, maxV - minV));
                    result[m.r] = new Vector4(rc.width, rc.height, rc.x, rc.y);
                }
            }
            finally { x.Clear(atlas); }
            return result;
        }

        /// <summary>Texels a metre and how much taller than wide a texel is, for a scale and offset on a lightmap of w by h.</summary>
        public static void Texel(Member m, Vector4 so, float w, float h, out float density, out float tall)
        {
            density = m.d1 * Mathf.Sqrt(so.x * w * so.y * h);
            tall = so.x > 0f ? so.y * h / (so.x * w) : float.PositiveInfinity;
        }

        /// <summary>Texels a metre along a texel's longer side: the density that counts for what a lightmap can hold.</summary>
        public static float CoarseOf(Member m, Vector4 so, float w, float h, out float tall)
        {
            Texel(m, so, w, h, out float d, out tall);
            return d / Mathf.Sqrt(Mathf.Max(tall, 1f / tall));
        }

        /// <summary>
        /// A group's texels a metre in the coarser direction, the members' logarithms weighted by their area: what the
        /// choice of a packer and of a lightmap size compares.
        /// </summary>
        public static float Coarse(List<Member> ms, Dictionary<MeshRenderer, Vector4> plan, int res)
        {
            if (plan == null) return 0f;
            double sw = 0, sl = 0;
            foreach (Member m in ms)
            {
                if (!plan.TryGetValue(m.r, out Vector4 so)) return 0f;
                float d = CoarseOf(m, so, res, res, out _);
                if (d <= 0f) continue;
                sw += m.area; sl += m.area * Math.Log(d);
            }
            return sw > 0 ? (float)Math.Exp(sl / sw) : 0f;
        }
    }
}
