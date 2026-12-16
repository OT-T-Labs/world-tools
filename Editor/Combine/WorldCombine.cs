using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using OTTLabs.WorldTools;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Group = OTTLabs.Editor.World.WorldCombineSettings.Group;

namespace OTTLabs.Editor.World
{
    /// <summary>
    /// Static props merged by cells. The placements in a cell of a group's grid become one LOD group whose level n is
    /// one mesh of every placement's level n, a submesh a material.
    ///   members: enabled, probe-lit MeshRenderers under a group's root on the settings' shaders, without movers on
    ///            them or above, not referenced by a script, no light meshes (_EM, _GL), no property blocks
    ///   cells:   by the placement's root (all its levels in one cell), the group's grid (cell x layer x cell metres),
    ///            and what must match to draw as one: probe and shadow settings, layer, the strongest reflection probe
    ///   sources: renderer off and, where the object holds nothing else, tagged EditorOnly (no build carries it); their
    ///            LOD groups off. A revert puts everything back as it was, prefab overrides too. Whatever reads the
    ///            placed props (a lightmap bake that skips EditorOnly objects, a tool that reads the sources) runs
    ///            reverted.
    ///   meshes:  in the settings' folder, named by a hash of what they hold; an existing one is reused, never
    ///            written over (a re-created asset at a used path is not the instance Unity keeps); an apply prunes
    ///            the rest.
    /// </summary>
    internal static class WorldCombine
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        // The settings of the call that runs: every entry of the module names them before it calls in.
        static WorldCombineSettings S;
        static HashSet<string> Shaders = new HashSet<string>(), Movers = new HashSet<string>();
        static string SidecarPath => S.recordPath;
        static string OutRoot => S.outRoot;
        static string AssetDir => S.meshFolder.Replace('\\', '/').TrimEnd('/');

        /// <summary>Names the settings the next calls run by; an error when they cannot be worked with.</summary>
        public static string Use(WorldCombineSettings s)
        {
            if (string.IsNullOrEmpty(s.outRoot)) return "The settings name no root object for the merged props (outRoot)";
            if (string.IsNullOrEmpty(s.recordPath)) return "The settings name no record file (recordPath)";
            if (string.IsNullOrEmpty(s.meshFolder) || !s.meshFolder.Replace('\\', '/').StartsWith("Assets/", StringComparison.Ordinal))
                return "The settings name no folder under Assets for the merged meshes (meshFolder)";
            S = s;
            Shaders = new HashSet<string>(s.shaders ?? new string[0]);
            Movers = new HashSet<string>(s.movers ?? new string[0]);
            return null;
        }

        class Recipe { public Group[] groups; }
        [Serializable] public class SourceRec { public string path; public string gid; public bool tagged; public string tagBefore; public bool tagOverridden; public bool enabledOverridden; }
        [Serializable] public class LodRec { public string path; public string gid; public bool overridden; }
        [Serializable] public class OutputRec { public string path; public string group; public int placements; public int renderersBefore; public int slotsBefore; public int slotsAfter; public string[] meshes; }
        [Serializable] public class Applied { public string date; public OutputRec[] outputs; public SourceRec[] sources; public LodRec[] lodGroups; }

        class Member
        {
            public MeshRenderer r; public Mesh mesh; public Material[] mats; public string path;
            public LODGroup lg; public int level = -1; public int maxLevel = -1; public Transform anchor;
        }

        static string Full(string rel) => Path.Combine(Directory.GetParent(Application.dataPath).FullName, rel);

        // placed props share their paths (every panel of a run of fence has the same one): the records name objects by
        // their GlobalObjectId, and the path is for reading only. A revert by path would put the first object of each
        // name back many times and leave the rest off.
        static string[] Gids(IList<UnityEngine.Object> objs)
        {
            var ids = new GlobalObjectId[objs.Count];
            GlobalObjectId.GetGlobalObjectIdsSlow(objs.ToArray(), ids);
            return ids.Select(i => i.ToString()).ToArray();
        }

        static UnityEngine.Object[] FromGids(IList<string> gids)
        {
            var ids = new GlobalObjectId[gids.Count];
            for (int i = 0; i < gids.Count; i++) GlobalObjectId.TryParse(gids[i], out ids[i]);
            var objs = new UnityEngine.Object[gids.Count];
            GlobalObjectId.GlobalObjectIdentifiersToObjectsSlow(ids, objs);
            return objs;
        }

        static string PathOf(Transform t)
        {
            var names = new List<string>();
            for (; t != null; t = t.parent) names.Add(t.name);
            names.Reverse();
            return string.Join("/", names);
        }

        static Transform Find(string path)
        {
            var parts = path.Split('/');
            var root = SceneManager.GetActiveScene().GetRootGameObjects().FirstOrDefault(g => g.name == parts[0]);
            if (root == null) return null;
            var t = root.transform;
            for (int i = 1; i < parts.Length && t != null; i++)
            {
                Transform next = null;
                for (int c = 0; c < t.childCount; c++)
                    if (t.GetChild(c).name == parts[i]) { next = t.GetChild(c); break; }
                t = next;
            }
            return t;
        }

        // objects a script holds (an Udon variable, a component field): such a renderer can be switched, moved or
        // re-materialled at runtime and must keep its own object; bake bookkeeping and the light volumes do not count
        static HashSet<UnityEngine.Object> Referenced()
        {
            var set = new HashSet<UnityEngine.Object>();
            foreach (var root in SceneManager.GetActiveScene().GetRootGameObjects())
                foreach (var mb in root.GetComponentsInChildren<MonoBehaviour>(true))
                {
                    if (mb == null) continue;
                    string tn = mb.GetType().FullName ?? "";
                    if (tn.StartsWith("ft", StringComparison.Ordinal) || tn.Contains("Bakery") || tn.Contains("MagicLightProbes") || tn.Contains("MLP")
                        || tn.Contains("LightVolume") || tn.Contains("VRCSceneDescriptor") || tn.Contains("PipelineManager")) continue;
                    var it = new SerializedObject(mb).GetIterator();
                    bool enter = true;
                    while (it.Next(enter))
                    {
                        enter = !(it.isArray && it.arraySize > 32 && !(it.arrayElementType ?? "").StartsWith("PPtr", StringComparison.Ordinal));
                        if (it.propertyType == SerializedPropertyType.ObjectReference && it.objectReferenceValue != null && it.name != "m_Script" && it.name != "m_GameObject")
                            set.Add(it.objectReferenceValue);
                    }
                }
            return set;
        }

        static bool HeldOrMoving(Transform t, HashSet<UnityEngine.Object> held, MeshRenderer r)
        {
            if (held.Contains(r) || held.Contains(r.GetComponent<MeshFilter>())) return true;
            for (var p = t; p != null; p = p.parent)
            {
                if (held.Contains(p) || held.Contains(p.gameObject)) return true;
                foreach (var c in p.GetComponents<Component>())
                    if (c != null && Movers.Contains(c.GetType().Name)) return true;
            }
            return false;
        }

        static bool Matches(Group g, string path)
        {
            if (!path.StartsWith(g.under + "/", StringComparison.Ordinal)) return false;
            if (g.include != null && g.include.Length > 0 && !g.include.Any(s => path.Contains(s))) return false;
            if (g.exclude != null && g.exclude.Any(s => path.Contains(s))) return false;
            return true;
        }

        static string ProbeKey(MeshRenderer r)
        {
            var list = new List<ReflectionProbeBlendInfo>();
            r.GetClosestReflectionProbes(list);
            string probe = list.Count > 0 && list[0].probe != null ? list[0].probe.name : "-";
            return string.Join("|", r.lightProbeUsage, r.reflectionProbeUsage, r.shadowCastingMode, r.receiveShadows, r.gameObject.layer,
                r.probeAnchor != null ? r.probeAnchor.GetInstanceID().ToString(Inv) : "-", probe);
        }

        static Dictionary<Group, List<Member>> Collect(Recipe recipe, StringBuilder log)
        {
            var held = Referenced();
            var lodOf = new Dictionary<Renderer, (LODGroup g, int level, int max)>();
            foreach (var root in SceneManager.GetActiveScene().GetRootGameObjects())
                foreach (var lg in root.GetComponentsInChildren<LODGroup>(true))
                {
                    var lods = lg.GetLODs();
                    for (int i = 0; i < lods.Length; i++)
                        foreach (var rr in lods[i].renderers)
                            if (rr != null) lodOf[rr] = (lg, i, lods.Length - 1);
                }
            var res = recipe.groups.ToDictionary(g => g, g => new List<Member>());
            var skip = new Dictionary<string, int>();
            void Skip(string why) { skip.TryGetValue(why, out int n); skip[why] = n + 1; }
            foreach (var root in SceneManager.GetActiveScene().GetRootGameObjects())
                foreach (var r in root.GetComponentsInChildren<MeshRenderer>(false))
                {
                    if (!r.enabled) continue;
                    string path = PathOf(r.transform);
                    var g = recipe.groups.FirstOrDefault(x => Matches(x, path));
                    if (g == null) continue;
                    if (r.CompareTag("EditorOnly") || r.GetComponentsInParent<Transform>(true).Any(t => t.CompareTag("EditorOnly"))) { Skip("EditorOnly"); continue; }
                    var mf = r.GetComponent<MeshFilter>();
                    if (mf == null || mf.sharedMesh == null) { Skip("no mesh"); continue; }
                    if (r.name.Contains("_EM") || r.name.Contains("_GL")) { Skip("light mesh"); continue; }
                    if (r.lightmapIndex >= 0 && r.lightmapIndex < 65534) { Skip("lightmapped"); continue; }
                    var mats = r.sharedMaterials;
                    if (mats.Length == 0 || mats.Any(m => m == null || m.shader == null || !Shaders.Contains(m.shader.name))) { Skip("a shader of its own"); continue; }
                    if (r.HasPropertyBlock()) { Skip("property block"); continue; }
                    if (HeldOrMoving(r.transform, held, r)) { Skip("held by a script or moving"); continue; }
                    var m = new Member { r = r, mesh = mf.sharedMesh, mats = mats, path = path };
                    if (lodOf.TryGetValue(r, out var l)) { m.lg = l.g; m.level = l.level; m.maxLevel = l.max; m.anchor = l.g.transform; }
                    else m.anchor = r.transform;
                    res[g].Add(m);
                }
            foreach (var g in recipe.groups)
            {
                var whole = new List<Member>();
                foreach (var grp in res[g].GroupBy(m => (UnityEngine.Object)m.lg ?? m.r))
                {
                    var lg = grp.First().lg;
                    if (lg != null)
                    {
                        var all = lg.GetLODs().SelectMany(l => l.renderers).Where(rr => rr != null && rr.enabled && rr.gameObject.activeInHierarchy).Distinct().ToList();
                        if (all.Count != grp.Count() || all.Any(rr => !grp.Any(m => m.r == rr))) { Skip("a level of the placement does not qualify"); continue; }
                    }
                    whole.AddRange(grp);
                }
                res[g] = whole;
            }
            foreach (var kv in skip.OrderByDescending(k => k.Value)) log.AppendFormat("  skipped {0}: {1}\n", kv.Key, kv.Value);
            return res;
        }

        class Cell { public string key; public string name; public Vector3 origin; public List<Member> members = new List<Member>(); }

        // a placement's size: its LOD group's world size, else its renderer's largest extent; a group's sizes (bounds
        // in metres) put small and large things into cells of their own, so a cell switches its level where each of
        // its placements would (a car beside a can would otherwise switch at the can's distance)
        static int SizeClass(Group g, Member m)
        {
            if (g.sizes == null || g.sizes.Length == 0) return 0;
            float s = m.lg != null ? m.lg.size * Mathf.Max(m.lg.transform.lossyScale.x, Mathf.Max(m.lg.transform.lossyScale.y, m.lg.transform.lossyScale.z))
                                   : Mathf.Max(m.r.bounds.size.x, Mathf.Max(m.r.bounds.size.y, m.r.bounds.size.z));
            int c = 0;
            while (c < g.sizes.Length && s >= g.sizes[c]) c++;
            return c;
        }

        static List<Cell> Cells(Group g, List<Member> members)
        {
            var cells = new Dictionary<string, Cell>();
            foreach (var m in members)
            {
                Vector3 p = m.lg != null ? m.lg.transform.position : m.r.bounds.center;
                int ix = Mathf.FloorToInt(p.x / g.cell), iy = Mathf.FloorToInt(p.y / g.layer), iz = Mathf.FloorToInt(p.z / g.cell);
                string key = string.Format(Inv, "{0}|{1}|{2}|s{3}|{4}", ix, iy, iz, SizeClass(g, m), ProbeKey(m.r));
                if (!cells.TryGetValue(key, out var c))
                {
                    c = new Cell { key = key, origin = new Vector3((ix + 0.5f) * g.cell, iy * g.layer, (iz + 0.5f) * g.cell) };
                    cells[key] = c;
                }
                c.members.Add(m);
            }
            int n = 0;
            foreach (var c in cells.Values.OrderBy(c => c.key, StringComparer.Ordinal))
                c.name = string.Format(Inv, "{0} {1:000} ({2:F0} {3:F0} {4:F0})", g.name, n++, c.origin.x, c.origin.y, c.origin.z);
            return cells.Values.ToList();
        }

        static int Placements(Cell c) => c.members.Select(m => (UnityEngine.Object)m.lg ?? m.r).Distinct().Count();

        // A merged renderer takes one light-probe sample, at its bounds' centre, where each placement took its own. The
        // shaders light a pixel from the VRC Light Volumes, and they take the renderer's probe sample only outside every
        // volume and, with SharpBounds off, in a volume's soft edge where no second volume covers the point
        // (LightVolumes.cginc LV_LightVolumeSH; replayed by LightVolumeCoverage.Share): 0 where the volumes light a point
        // alone, the share of the probes elsewhere. A placement stays in a cell only where that share times the change
        // of the probes' ambient (the luminance of the SH's constant term) between its own centre and the cell's is
        // within AmbientTolerance of its own ambient; the rest keep their own renderers. Twice, as the cell's bounds
        // shrink with what leaves it.
        const float AmbientTolerance = 0.12f;

        static float Ambient(Vector3 p)
        {
            LightProbes.GetInterpolatedProbe(p, null, out SphericalHarmonicsL2 sh);
            return 0.2126f * sh[0, 0] + 0.7152f * sh[1, 0] + 0.0722f * sh[2, 0];
        }

        // Reflections: Unity blends a renderer's two strongest reflection probes by weights it takes from the renderer's
        // bounds, and a cell's bounds are larger than a placement's: a wet, glossy prop takes glints of a second probe's
        // colour once merged, though its light matches. A placement stays only where the blend Unity gives
        // the cell's bounds differs from its own by at most ReflectionTolerance (half the summed weight differences).
        const float ReflectionTolerance = 0.1f;

        static Dictionary<int, float> Blend(Renderer r)
        {
            var list = new List<ReflectionProbeBlendInfo>();
            r.GetClosestReflectionProbes(list);
            var d = new Dictionary<int, float>();
            foreach (var b in list)
            {
                int id = b.probe != null ? b.probe.GetInstanceID() : 0;
                d[id] = (d.TryGetValue(id, out float w) ? w : 0f) + b.weight;
            }
            if (d.Count == 0) d[0] = 1f;                                            // the skybox
            return d;
        }

        static float BlendDistance(Dictionary<int, float> a, Dictionary<int, float> b)
        {
            float s = 0f;
            foreach (var k in a.Keys.Union(b.Keys))
                s += Mathf.Abs((a.TryGetValue(k, out float x) ? x : 0f) - (b.TryGetValue(k, out float y) ? y : 0f));
            return 0.5f * s;
        }

        // what Unity blends for a renderer of the cell's bounds: a hidden, undrawn cube scaled to them
        static Dictionary<int, float> BlendAt(Bounds bb, Renderer like)
        {
            var go = new GameObject("_combine_probe_test") { hideFlags = HideFlags.HideAndDontSave };
            try
            {
                go.transform.SetPositionAndRotation(bb.center, Quaternion.identity);
                go.transform.localScale = Vector3.Max(bb.size, Vector3.one * 0.001f);
                go.AddComponent<MeshFilter>().sharedMesh = Resources.GetBuiltinResource<Mesh>("Cube.fbx");
                var mr = go.AddComponent<MeshRenderer>();
                mr.forceRenderingOff = true;
                mr.reflectionProbeUsage = like.reflectionProbeUsage;
                mr.probeAnchor = like.probeAnchor;
                return Blend(mr);
            }
            finally { UnityEngine.Object.DestroyImmediate(go); }
        }

        static (int light, int reflection) KeepLitAlike(Cell c)
        {
            int light = 0, refl = 0;
            for (int pass = 0; pass < 2 && c.members.Count > 0; pass++)
            {
                var b = c.members[0].r.bounds;
                foreach (var m in c.members) b.Encapsulate(m.r.bounds);
                float cell = Ambient(b.center);
                var cellBlend = BlendAt(b, c.members[0].r);
                var gone = new HashSet<UnityEngine.Object>();
                foreach (var grp in c.members.GroupBy(m => (UnityEngine.Object)m.lg ?? m.r))
                {
                    var near = grp.OrderBy(m => m.level < 0 ? 0 : m.level).First();
                    if (BlendDistance(Blend(near.r), cellBlend) > ReflectionTolerance) { gone.Add(grp.Key); refl++; continue; }
                    float share = LightVolumeCoverage.Share(near.r.bounds);
                    if (share <= 0.001f) continue;                                  // the volumes light it alone
                    float own = Ambient(near.r.bounds.center);
                    if (share * Mathf.Abs(cell - own) > AmbientTolerance * Mathf.Max(own, 1e-5f)) { gone.Add(grp.Key); light++; }
                }
                if (gone.Count == 0) break;
                c.members = c.members.Where(m => !gone.Contains((UnityEngine.Object)m.lg ?? m.r)).ToList();
            }
            return (light, refl);
        }

        // one mesh of the parts (mesh, its matrix into the output's space, its slots): a submesh a material
        static Mesh Merge(List<(Mesh mesh, Matrix4x4 m, Material[] mats)> parts, out Material[] order, out string hash)
        {
            var pos = new List<Vector3>(); var nrm = new List<Vector3>(); var tan = new List<Vector4>(); var col = new List<Color32>();
            var uvs = new List<Vector4>[4]; var uvDim = new int[4];
            for (int c = 0; c < 4; c++)
            {
                uvs[c] = new List<Vector4>();
                foreach (var p in parts)
                    if (p.mesh.HasVertexAttribute(VertexAttribute.TexCoord0 + c)) uvDim[c] = Math.Max(uvDim[c], p.mesh.GetVertexAttributeDimension(VertexAttribute.TexCoord0 + c));
            }
            bool anyColor = parts.Any(p => p.mesh.HasVertexAttribute(VertexAttribute.Color));
            var byMat = new Dictionary<Material, List<int>>();
            var matOrder = new List<Material>();
            var tv = new List<Vector3>(); var tn = new List<Vector3>(); var tt = new List<Vector4>(); var tc = new List<Color32>(); var tu = new List<Vector4>();
            var tri = new List<int>();
            foreach (var p in parts)
            {
                int b = pos.Count;
                var mesh = p.mesh;
                mesh.GetVertices(tv);
                int n = tv.Count;
                var nm = p.m.inverse.transpose;
                bool flip = p.m.determinant < 0f;
                foreach (var v in tv) pos.Add(p.m.MultiplyPoint3x4(v));
                if (mesh.HasVertexAttribute(VertexAttribute.Normal)) { mesh.GetNormals(tn); foreach (var v in tn) nrm.Add(nm.MultiplyVector(v).normalized); }
                else for (int i = 0; i < n; i++) nrm.Add(Vector3.up);
                if (mesh.HasVertexAttribute(VertexAttribute.Tangent))
                {
                    mesh.GetTangents(tt);
                    foreach (var t in tt) { var d = p.m.MultiplyVector(new Vector3(t.x, t.y, t.z)).normalized; tan.Add(new Vector4(d.x, d.y, d.z, flip ? -t.w : t.w)); }
                }
                else for (int i = 0; i < n; i++) tan.Add(new Vector4(1, 0, 0, 1));
                if (mesh.HasVertexAttribute(VertexAttribute.Color)) { mesh.GetColors(tc); col.AddRange(tc); }
                else for (int i = 0; i < n; i++) col.Add(new Color32(255, 255, 255, 255));      // as a mesh without colours draws
                for (int c = 0; c < 4; c++)
                {
                    if (uvDim[c] == 0) continue;
                    if (mesh.HasVertexAttribute(VertexAttribute.TexCoord0 + c)) { mesh.GetUVs(c, tu); uvs[c].AddRange(tu); }
                    else for (int i = 0; i < n; i++) uvs[c].Add(Vector4.zero);
                }
                for (int s = 0; s < mesh.subMeshCount; s++)
                {
                    var mat = p.mats[Math.Min(s, p.mats.Length - 1)];
                    if (!byMat.TryGetValue(mat, out var list)) { byMat[mat] = list = new List<int>(); matOrder.Add(mat); }
                    mesh.GetTriangles(tri, s);
                    for (int i = 0; i < tri.Count; i += 3)
                    {
                        list.Add(b + tri[i]);
                        list.Add(b + (flip ? tri[i + 2] : tri[i + 1]));
                        list.Add(b + (flip ? tri[i + 1] : tri[i + 2]));
                    }
                }
            }
            var o = new Mesh { indexFormat = pos.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
            o.SetVertices(pos);
            o.SetNormals(nrm);
            o.SetTangents(tan);
            if (anyColor) o.SetColors(col);
            for (int c = 0; c < 4; c++)
            {
                if (uvDim[c] == 0) continue;
                if (uvDim[c] <= 2) o.SetUVs(c, uvs[c].Select(v => new Vector2(v.x, v.y)).ToList());
                else if (uvDim[c] == 3) o.SetUVs(c, uvs[c].Select(v => new Vector3(v.x, v.y, v.z)).ToList());
                else o.SetUVs(c, uvs[c]);
            }
            o.subMeshCount = matOrder.Count;
            for (int i = 0; i < matOrder.Count; i++) o.SetTriangles(byMat[matOrder[i]], i, false);
            o.RecalculateBounds();
            order = matOrder.ToArray();
            var sb = new StringBuilder();
            foreach (var p in parts) sb.Append(p.mesh.name).Append(p.mesh.vertexCount).Append(p.m.ToString("F4")).Append(string.Join(",", p.mats.Select(x => x.name)));
            using (var md5 = MD5.Create())
                hash = BitConverter.ToString(md5.ComputeHash(Encoding.UTF8.GetBytes(sb.ToString()))).Replace("-", "").Substring(0, 8).ToLowerInvariant();
            return o;
        }

        static Mesh Store(Mesh m, string name, HashSet<string> used)
        {
            if (!AssetDatabase.IsValidFolder(AssetDir))
            {
                Directory.CreateDirectory(Full(AssetDir));
                AssetDatabase.Refresh();
            }
            string path = AssetDir + "/" + name + ".asset";
            used.Add(path);
            var have = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (have != null) { UnityEngine.Object.DestroyImmediate(m); return have; }          // the same content: kept as it is
            m.name = name;
            AssetDatabase.CreateAsset(m, path);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            return AssetDatabase.LoadAssetAtPath<Mesh>(path);
        }

        static float Median(List<float> v) { v.Sort(); return v.Count == 0 ? 0f : v[v.Count / 2]; }

        // A cell leaves a level only where its last placement would. Unity measures a group's distance from its centre
        // and a placement stands up to r from the cell's: a placement's own switch distance (its size / height, metres
        // where lodBias / (2 tan(fov / 2)) = 1) plus r / LodK keeps every placement at its own level or finer, beside
        // the player too. The median of the placements' distances does not: a prop at a cell's edge switches beside a
        // player, and a cell whose placements never cull their last level is culled right after its previous switch
        // (the median of none). A level no placement leaves is not left by the cell either.
        const float LodK = 0.8f;   // VR's wide view: lodBias 2 / (2 tan(51 degrees))

        static float GroupSize(LODGroup g) => g.size * Mathf.Max(g.transform.lossyScale.x, Mathf.Max(g.transform.lossyScale.y, g.transform.lossyScale.z));

        static float[] CellHeights(List<Member> lodMembers, int count, float size, Vector3 centre)
        {
            var hs = new float[count];
            float prev = 1f;
            var groups = lodMembers.Select(m => m.lg).Distinct().ToList();
            for (int L = 0; L < count; L++)
            {
                float far = 0f;
                bool never = false;
                foreach (var grp in groups)
                {
                    var src = grp.GetLODs();
                    float h = src[Math.Min(L, src.Length - 1)].screenRelativeTransitionHeight;
                    if (h <= 1e-5f) { never = true; continue; }
                    float r = Vector3.Distance(grp.transform.TransformPoint(grp.localReferencePoint), centre);
                    far = Mathf.Max(far, GroupSize(grp) / h + r / LodK);
                }
                hs[L] = L == count - 1 && never ? 0f : Mathf.Clamp(size / Mathf.Max(far, 1e-3f), 1e-4f, prev * 0.98f);
                prev = Mathf.Max(hs[L], 1e-4f);
            }
            return hs;
        }

        public static string Report() => Run(false);
        public static string Apply() => Run(true);

        static string Run(bool apply)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return "REFUSED: the editor is in play mode";
            if (apply && File.Exists(Full(SidecarPath))) return "REFUSED: combined already (world/combine_revert first)";
            var recipe = new Recipe { groups = (S.groups ?? new Group[0]).Where(g => g != null && !string.IsNullOrEmpty(g.under)).ToArray() };
            var log = new StringBuilder();
            LightVolumeCoverage.Read();
            log.AppendFormat(Inv, "  light volumes: {0} (probes blend {1}, sharp bounds {2})\n", LightVolumeCoverage.Count, LightVolumeCoverage.ProbesBlend, LightVolumeCoverage.SharpBounds);
            var groups = Collect(recipe, log);
            var outputs = new List<OutputRec>(); var sources = new List<SourceRec>(); var lodRecs = new List<LodRec>();
            var sourceObjs = new List<GameObject>(); var lodObjs = new List<LODGroup>();
            var used = new HashSet<string>();
            int totalBefore = 0, totalAfter = 0;
            GameObject outRoot = null;
            foreach (var g in recipe.groups)
            {
                var cells = Cells(g, groups[g]);
                int gb = 0, ga = 0, made = 0, unlike = 0, unreflected = 0, neverCulled = 0;
                var firstCell = new List<float>(); var firstOwn = new List<float>();
                Transform gRoot = null;
                int cellAt = 0;
                foreach (var c in cells)
                {
                    WorldProgress.Report(g.name + ": cell " + ++cellAt + " of " + cells.Count, (float)cellAt / Mathf.Max(1, cells.Count));
                    if (Placements(c) < g.minMembers) continue;
                    var (lightApart, reflApart) = KeepLitAlike(c);
                    unlike += lightApart;
                    unreflected += reflApart;
                    if (Placements(c) < g.minMembers) continue;
                    var lodMembers = c.members.Where(m => m.lg != null).ToList();
                    var plain = c.members.Where(m => m.lg == null).ToList();
                    int maxLevel = lodMembers.Count > 0 ? lodMembers.Max(m => m.maxLevel) : -1;
                    int slotsBefore = c.members.Where(m => m.level <= 0).Sum(m => m.mats.Length);
                    var levels = new List<List<Member>>();
                    for (int L = 0; L <= maxLevel; L++)
                    {
                        var at = lodMembers.Where(m => m.level == Math.Min(L, m.maxLevel)).ToList();
                        levels.Add(at.Count > 0 || L == 0 ? at : levels[L - 1]);
                    }
                    if (levels.Count > 0 && levels[0].Count == 0) levels.RemoveAt(0);
                    if (levels.Count == 0 || levels.Any(l => l.Count == 0)) continue;
                    if (plain.Count > 0) levels.Add(plain);
                    int slotsAfter = 0;
                    var meshes = new List<string>();
                    GameObject cellGo = null;
                    var lodRenderers = new List<Renderer[]>();
                    for (int li = 0; li < levels.Count; li++)
                    {
                        bool isPlain = li == levels.Count - 1 && plain.Count > 0;
                        var origin = Matrix4x4.Translate(-c.origin);
                        var parts = levels[li].Select(m => (m.mesh, origin * m.r.localToWorldMatrix, m.mats)).ToList();
                        var mesh = Merge(parts, out var order, out var hash);
                        slotsAfter += li == 0 || isPlain ? order.Length : 0;
                        if (!apply) { UnityEngine.Object.DestroyImmediate(mesh); continue; }
                        string suffix = isPlain ? "plain" : "LOD" + li;
                        mesh = Store(mesh, c.name.Replace(" ", "_").Replace("(", "").Replace(")", "") + "_" + suffix + "_" + hash, used);
                        meshes.Add(AssetDatabase.GetAssetPath(mesh));
                        if (outRoot == null)
                        {
                            outRoot = SceneManager.GetActiveScene().GetRootGameObjects().FirstOrDefault(x => x.name == OutRoot) ?? new GameObject(OutRoot);
                        }
                        if (gRoot == null)
                        {
                            gRoot = outRoot.transform.Find(g.name);
                            if (gRoot == null) { gRoot = new GameObject(g.name).transform; gRoot.SetParent(outRoot.transform, false); }
                        }
                        if (cellGo == null)
                        {
                            cellGo = new GameObject(c.name);
                            cellGo.transform.SetParent(gRoot, false);
                            cellGo.transform.position = c.origin;
                        }
                        var like = levels[li][0].r;
                        var child = new GameObject(c.name + " " + suffix);
                        child.transform.SetParent(cellGo.transform, false);
                        child.layer = like.gameObject.layer;
                        child.AddComponent<MeshFilter>().sharedMesh = mesh;
                        var mr = child.AddComponent<MeshRenderer>();
                        mr.sharedMaterials = order;
                        mr.lightProbeUsage = like.lightProbeUsage;
                        mr.reflectionProbeUsage = like.reflectionProbeUsage;
                        mr.shadowCastingMode = like.shadowCastingMode;
                        mr.receiveShadows = like.receiveShadows;
                        mr.probeAnchor = like.probeAnchor;
                        GameObjectUtility.SetStaticEditorFlags(child, StaticEditorFlags.OccludeeStatic | StaticEditorFlags.ReflectionProbeStatic);
                        if (!isPlain) lodRenderers.Add(new Renderer[] { mr });
                    }
                    gb += slotsBefore; ga += slotsAfter;
                    if (lodMembers.Count > 0)
                    {
                        var bb = lodMembers[0].r.bounds;
                        foreach (var m in lodMembers) bb.Encapsulate(m.r.bounds);
                        float sz = Mathf.Max(bb.size.x, Mathf.Max(bb.size.y, bb.size.z));
                        var hs = CellHeights(lodMembers, levels.Count - (plain.Count > 0 ? 1 : 0), sz, bb.center);
                        firstCell.Add(sz / Mathf.Max(hs[0], 1e-4f));
                        foreach (var grp in lodMembers.Select(m => m.lg).Distinct())
                            firstOwn.Add(GroupSize(grp) / Mathf.Max(grp.GetLODs()[0].screenRelativeTransitionHeight, 1e-4f));
                        if (hs[hs.Length - 1] <= 0f) neverCulled++;
                    }
                    if (!apply) { made++; continue; }
                    cellGo.layer = levels[0][0].r.gameObject.layer;
                    GameObjectUtility.SetStaticEditorFlags(cellGo, StaticEditorFlags.OccludeeStatic | StaticEditorFlags.ReflectionProbeStatic);
                    if (lodRenderers.Count > 0)
                    {
                        // the size and reference point from the cell's own meshes (the children sit at the cell's
                        // origin): RecalculateBounds right after the renderers are made reads a fraction of the size,
                        // Unity puts the true one back later, and every switch would move out by that factor
                        var lg = cellGo.AddComponent<LODGroup>();
                        lg.fadeMode = LODFadeMode.None;
                        var lb = lodRenderers[0][0].GetComponent<MeshFilter>().sharedMesh.bounds;
                        foreach (var rs in lodRenderers) foreach (var rr in rs) lb.Encapsulate(rr.GetComponent<MeshFilter>().sharedMesh.bounds);
                        float cellSize = Mathf.Max(lb.size.x, Mathf.Max(lb.size.y, lb.size.z));
                        var hs = CellHeights(lodMembers, lodRenderers.Count, cellSize, cellGo.transform.TransformPoint(lb.center));
                        var lods = hs.Select((h, L) => new LOD(h, lodRenderers[L])).ToArray();
                        lg.SetLODs(lods);
                        lg.localReferencePoint = lb.center;
                        lg.size = cellSize;
                    }
                    // the sources: off, and out of every build where the object holds nothing else
                    foreach (var m in c.members)
                    {
                        var go = m.r.gameObject;
                        bool renderOnly = go.transform.childCount == 0 && go.GetComponents<Component>().All(x => x is Transform || x is MeshFilter || x is MeshRenderer);
                        var rec = new SourceRec { path = m.path, tagBefore = go.tag, tagged = renderOnly,
                            enabledOverridden = Overridden(m.r, "m_Enabled"), tagOverridden = Overridden(go, "m_TagString") };
                        m.r.enabled = false;
                        if (renderOnly) go.tag = "EditorOnly";
                        sources.Add(rec);
                        sourceObjs.Add(go);
                        PrefabUtility.RecordPrefabInstancePropertyModifications(m.r);
                        PrefabUtility.RecordPrefabInstancePropertyModifications(go);
                    }
                    foreach (var grp in lodMembers.Select(m => m.lg).Distinct())
                        if (grp.GetLODs().All(l => l.renderers.All(rr => rr == null || !rr.enabled)))
                        {
                            lodRecs.Add(new LodRec { path = PathOf(grp.transform), overridden = Overridden(grp, "m_Enabled") });
                            lodObjs.Add(grp);
                            grp.enabled = false;
                            PrefabUtility.RecordPrefabInstancePropertyModifications(grp);
                        }
                    outputs.Add(new OutputRec { path = PathOf(cellGo.transform), group = g.name, placements = Placements(c), renderersBefore = c.members.Count,
                                                slotsBefore = slotsBefore, slotsAfter = slotsAfter, meshes = meshes.ToArray() });
                    made++;
                }
                totalBefore += gb; totalAfter += ga;
                log.AppendFormat(Inv, "{0}: {1} members, {2} cells, {3} outputs; near-level slots {4} -> {5}; placements kept apart: {6} lit otherwise than their cell's centre, {7} reflecting another probe blend\n",
                    g.name, groups[g].Count, cells.Count, made, gb, ga, unlike, unreflected);
                if (firstCell.Count > 0)
                    log.AppendFormat(Inv, "  first level kept to (size / height, metres where lodBias / (2 tan(fov / 2)) = 1): cells median {0:F1}, max {1:F1}; their placements' own median {2:F1}, max {3:F1}; {4} cells never culled\n",
                        Median(firstCell), firstCell.Max(), Median(firstOwn), firstOwn.Max(), neverCulled);
            }
            if (apply)
            {
                var srcObjs = sourceObjs.Cast<UnityEngine.Object>().ToList();
                var sg = Gids(srcObjs);
                for (int i = 0; i < sources.Count; i++) sources[i].gid = sg[i];
                var lg2 = Gids(lodObjs.Cast<UnityEngine.Object>().ToList());
                for (int i = 0; i < lodRecs.Count; i++) lodRecs[i].gid = lg2[i];
                var applied = new Applied { date = DateTime.Now.ToString("s", Inv), outputs = outputs.ToArray(), sources = sources.ToArray(), lodGroups = lodRecs.ToArray() };
                File.WriteAllText(Full(SidecarPath), JsonUtility.ToJson(applied, true));
                int pruned = Prune(used);
                EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
                log.AppendFormat(Inv, "applied: {0} outputs, {1} sources off ({2} tagged EditorOnly), {3} LOD groups off; {4} old meshes pruned\n",
                    outputs.Count, sources.Count, sources.Count(s => s.tagged), lodRecs.Count, pruned);
            }
            return string.Format(Inv, "COMBINE {0}: near-level slots {1} -> {2}\n", apply ? "APPLIED" : "PLAN", totalBefore, totalAfter) + log;
        }

        static bool Overridden(UnityEngine.Object o, string prop)
        {
            if (!PrefabUtility.IsPartOfPrefabInstance(o)) return false;
            var mods = PrefabUtility.GetPropertyModifications(o);
            if (mods == null) return false;
            var src = PrefabUtility.GetCorrespondingObjectFromSource(o);
            return mods.Any(x => x.target == src && x.propertyPath == prop);
        }

        static int Prune(HashSet<string> used)
        {
            if (!AssetDatabase.IsValidFolder(AssetDir)) return 0;
            int n = 0;
            foreach (var guid in AssetDatabase.FindAssets("t:Mesh", new[] { AssetDir }))
            {
                string p = AssetDatabase.GUIDToAssetPath(guid);
                if (!used.Contains(p) && AssetDatabase.DeleteAsset(p)) n++;
            }
            return n;
        }

        static void Restore(UnityEngine.Object o, string prop, bool wasOverridden, Action setBack)
        {
            if (!wasOverridden && PrefabUtility.IsPartOfPrefabInstance(o))
            {
                var so = new SerializedObject(o);
                var sp = so.FindProperty(prop);
                if (sp != null) { PrefabUtility.RevertPropertyOverride(sp, InteractionMode.AutomatedAction); return; }
            }
            setBack();
        }

        public static string Revert()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return "REFUSED: the editor is in play mode";
            if (!File.Exists(Full(SidecarPath))) return "nothing combined";
            var a = JsonUtility.FromJson<Applied>(File.ReadAllText(Full(SidecarPath)));
            int back = 0, missing = 0;
            var srcObjs = FromGids(a.sources.Select(s => s.gid).ToList());
            for (int i = 0; i < a.sources.Length; i++)
            {
                var s = a.sources[i];
                var go = srcObjs[i] as GameObject;
                if (go == null) { missing++; continue; }
                var r = go.GetComponent<MeshRenderer>();
                if (r != null) Restore(r, "m_Enabled", s.enabledOverridden, () => r.enabled = true);
                if (s.tagged) Restore(go, "m_TagString", s.tagOverridden, () => go.tag = s.tagBefore);
                back++;
            }
            WorldProgress.Report(a.lodGroups.Length + " LOD groups on again", 0.7f, true);
            var lodObjs = FromGids(a.lodGroups.Select(l => l.gid).ToList());
            for (int i = 0; i < a.lodGroups.Length; i++)
            {
                var lg = lodObjs[i] as LODGroup;
                var l = a.lodGroups[i];
                if (lg != null) Restore(lg, "m_Enabled", l.overridden, () => lg.enabled = true);
            }
            var root = SceneManager.GetActiveScene().GetRootGameObjects().FirstOrDefault(x => x.name == OutRoot);
            if (root != null) UnityEngine.Object.DestroyImmediate(root);
            File.Delete(Full(SidecarPath));
            EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
            return string.Format(Inv, "reverted: {0} sources back, {1} LOD groups on, {2} outputs removed{3}", back, a.lodGroups.Length, a.outputs.Length,
                missing > 0 ? string.Format(Inv, "; {0} sources not found (rebuilt since)", missing) : "");
        }

        // what lights a source and the cell that holds it: the reflection probes Unity blends for each and the light
        // probes' ambient (the SH's constant term) at each one's centre (a merged cell samples once, at its centre)
        public static string Probes(string fragment)
        {
            if (!File.Exists(Full(SidecarPath))) return "not combined";
            var a = JsonUtility.FromJson<Applied>(File.ReadAllText(Full(SidecarPath)));
            var objs = FromGids(a.sources.Select(s => s.gid).ToList());
            var outs = new List<MeshRenderer>();
            var root = SceneManager.GetActiveScene().GetRootGameObjects().FirstOrDefault(x => x.name == OutRoot);
            if (root != null) outs.AddRange(root.GetComponentsInChildren<MeshRenderer>(true));
            var sb = new StringBuilder();
            string Blend(Renderer r)
            {
                var list = new List<ReflectionProbeBlendInfo>();
                r.GetClosestReflectionProbes(list);
                return string.Join(", ", list.Select(b => (b.probe != null ? b.probe.name : "?") + " " + b.weight.ToString("F2", Inv)));
            }
            string Ambient(Vector3 p, Renderer r)
            {
                LightProbes.GetInterpolatedProbe(p, r, out SphericalHarmonicsL2 sh);
                return string.Format(Inv, "({0:F3} {1:F3} {2:F3})", sh[0, 0], sh[1, 0], sh[2, 0]);
            }
            int n = 0;
            for (int i = 0; i < a.sources.Length && n < 12; i++)
            {
                if (!a.sources[i].path.Contains(fragment) || !(objs[i] is GameObject go)) continue;
                var r = go.GetComponent<MeshRenderer>();
                if (r == null) continue;
                bool was = r.enabled;
                r.enabled = true;
                var c = r.bounds.center;
                sb.AppendFormat(Inv, "source {0}\n  probes {1}\n  ambient {2}\n  share of its probe sample in its light (light volumes): {3:F2}\n",
                    a.sources[i].path, Blend(r), Ambient(c, r), LightVolumeCoverage.Share(r.bounds));
                r.enabled = was;
                var o = outs.Where(x => x.bounds.Contains(c)).OrderBy(x => x.bounds.size.sqrMagnitude).FirstOrDefault();
                if (o != null) sb.AppendFormat("  its cell {0}\n  probes {1}\n  ambient at the cell's centre {2}\n", PathOf(o.transform), Blend(o), Ambient(o.bounds.center, o));
                n++;
            }
            return sb.Length > 0 ? sb.ToString() : "no source matches " + fragment;
        }

        // How the shipped renderers without a lightmap take their light: from the volumes alone, or with their own probe
        // sample mixed in (outside every volume, or in a volume's soft edge that no second volume covers), by LightVolumeCoverage
        // at their vertices (up to 400 a mesh); by area (the first two names of the path), the worst listed
        static IEnumerable<(MeshRenderer r, string path, float mean, float max, int n, bool read)> Unlit()
        {
            LightVolumeCoverage.Read();
            foreach (var root in SceneManager.GetActiveScene().GetRootGameObjects())
                foreach (var r in root.GetComponentsInChildren<MeshRenderer>(false))
                {
                    if (!r.enabled) continue;
                    bool editorOnly = false;
                    for (var t = r.transform; t != null && !editorOnly; t = t.parent) editorOnly = t.CompareTag("EditorOnly");
                    if (editorOnly || (r.lightmapIndex >= 0 && r.lightmapIndex < 65534)) continue;
                    if (r.GetComponent<MeshFilter>()?.sharedMesh == null) continue;
                    if (r.lightProbeUsage == LightProbeUsage.Off) { yield return (r, PathOf(r.transform), 0f, 0f, 0, false); continue; }
                    var s = LightVolumeCoverage.AtVertices(r);
                    yield return (r, PathOf(r.transform), s.mean, s.max, s.n, s.read);
                }
        }

        public static string Coverage()
        {
            LightVolumeCoverage.Read();
            var sb = new StringBuilder();
            sb.AppendFormat(Inv, "light volumes: {0} (probes blend {1}, sharp bounds {2})\n", LightVolumeCoverage.Count, LightVolumeCoverage.ProbesBlend, LightVolumeCoverage.SharpBounds);
            var areas = new SortedDictionary<string, int[]>();
            var worst = new List<(float mean, float max, int n, string path)>();
            int[] total = new int[6];
            foreach (var u in Unlit())
            {
                string area = string.Join("/", u.path.Split('/').Take(2));
                if (!areas.TryGetValue(area, out var c)) areas[area] = c = new int[6];
                // [0] renderers, [1] probe usage off, [2] volumes alone, [3] soft edge, [4] outside every volume (a vertex), [5] vertices read
                c[0]++; total[0]++;
                if (u.r.lightProbeUsage == LightProbeUsage.Off) { c[1]++; total[1]++; continue; }
                if (u.read) { c[5]++; total[5]++; }
                int k = u.max <= 0.001f ? 2 : u.max >= 0.999f ? 4 : 3;
                c[k]++; total[k]++;
                if (k > 2) worst.Add((u.mean, u.max, u.n, u.path));
            }
            sb.AppendFormat(Inv, "renderers without a lightmap: {0}; probe usage off {1}; lit by the volumes alone {2}; in a soft edge {3}; a vertex outside every volume {4} (vertices read for {5})\n",
                total[0], total[1], total[2], total[3], total[4], total[5]);
            foreach (var kv in areas.OrderByDescending(x => x.Value[3] + x.Value[4]).ThenByDescending(x => x.Value[0]))
                sb.AppendFormat(Inv, "  {0}: {1} | off {2} | alone {3} | edge {4} | outside {5}\n", kv.Key, kv.Value[0], kv.Value[1], kv.Value[2], kv.Value[3], kv.Value[4]);
            sb.Append("the most probe light (mean share at the vertices, max, vertices):\n");
            foreach (var w in worst.OrderByDescending(x => x.mean).Take(40))
                sb.AppendFormat(Inv, "  {0:F2} {1:F2} {2,4} {3}\n", w.mean, w.max, w.n, w.path);
            return sb.ToString();
        }

        // the levels of the LOD groups whose path holds a fragment: heights, and the distance each is left at (size /
        // height, metres where lodBias / (2 tan(fov / 2)) = 1)
        public static string LodHeights(string fragment)
        {
            var sb = new StringBuilder();
            int n = 0;
            foreach (var root in SceneManager.GetActiveScene().GetRootGameObjects())
                foreach (var lg in root.GetComponentsInChildren<LODGroup>(true))
                {
                    string p = PathOf(lg.transform);
                    if (!p.Contains(fragment) || n++ >= 6) continue;
                    sb.AppendFormat(Inv, "{0} (enabled {1}, size {2:F2}): {3}\n", p, lg.enabled, GroupSize(lg),
                        string.Join(", ", lg.GetLODs().Select(l => string.Format(Inv, "{0:F4} -> {1:F1} m", l.screenRelativeTransitionHeight,
                            l.screenRelativeTransitionHeight > 0 ? GroupSize(lg) / l.screenRelativeTransitionHeight : float.PositiveInfinity))));
                }
            return sb.Length > 0 ? sb.ToString() : "no LOD group matches " + fragment;
        }

        // LOD groups whose reference point (Unity measures a group's distance from it) lies away from their renderers
        public static string LodReferenceCheck(float tolerance)
        {
            var bad = new List<(float d, string line)>();
            int n = 0;
            foreach (var root in SceneManager.GetActiveScene().GetRootGameObjects())
                foreach (var lg in root.GetComponentsInChildren<LODGroup>(true))
                {
                    var rs = lg.GetLODs().SelectMany(l => l.renderers).Where(r => r != null).ToList();
                    if (rs.Count == 0) continue;
                    n++;
                    var bb = rs[0].bounds;
                    foreach (var r in rs) bb.Encapsulate(r.bounds);
                    var p = lg.transform.TransformPoint(lg.localReferencePoint);
                    float d = Vector3.Distance(p, bb.center);
                    float sizeNow = Mathf.Max(bb.size.x, Mathf.Max(bb.size.y, bb.size.z));
                    if (d > tolerance || Mathf.Abs(GroupSize(lg) - sizeNow) > Mathf.Max(tolerance, 0.25f * sizeNow))
                        bad.Add((d, string.Format(Inv, "{0}: reference point {1} is {2:F2} m from its renderers' centre {3}; size {4:F2}, renderers' {5:F2}; lossy scale {6}",
                            PathOf(lg.transform), p, d, bb.center, GroupSize(lg), sizeNow, lg.transform.lossyScale)));
                }
            return string.Format(Inv, "{0} of {1} LOD groups off by more than {2} m (or their size by a quarter):\n", bad.Count, n, tolerance)
                   + string.Join("\n", bad.OrderByDescending(b => b.d).Take(40).Select(b => b.line));
        }

        // a merged cell's LOD group against the source groups whose reference points lie in its bounds
        public static string CellLod(string fragment)
        {
            if (!File.Exists(Full(SidecarPath))) return "not combined";
            var a = JsonUtility.FromJson<Applied>(File.ReadAllText(Full(SidecarPath)));
            var srcGroups = FromGids(a.lodGroups.Select(l => l.gid).ToList()).OfType<LODGroup>().ToList();
            var root = SceneManager.GetActiveScene().GetRootGameObjects().FirstOrDefault(x => x.name == OutRoot);
            if (root == null) return "no " + OutRoot;
            var sb = new StringBuilder();
            foreach (var lg in root.GetComponentsInChildren<LODGroup>(true).Where(l => PathOf(l.transform).Contains(fragment)).Take(2))
            {
                var c = lg.transform.TransformPoint(lg.localReferencePoint);
                var rs = lg.GetLODs().SelectMany(l => l.renderers).Where(r => r != null).ToList();
                var bb = rs[0].bounds;
                foreach (var r in rs) bb.Encapsulate(r.bounds);
                sb.AppendFormat(Inv, "{0}: size {1:F2}, reference point {2}, renderers' bounds {3} to {4}, heights {5}\n", PathOf(lg.transform), lg.size, c, bb.min, bb.max,
                    string.Join(", ", lg.GetLODs().Select(l => l.screenRelativeTransitionHeight.ToString("F4", Inv))));
                var near = bb; near.Expand(4f);
                foreach (var g in srcGroups.Where(g => near.Contains(g.transform.TransformPoint(g.localReferencePoint))).Take(30))
                {
                    var p = g.transform.TransformPoint(g.localReferencePoint);
                    var h = g.GetLODs();
                    sb.AppendFormat(Inv, "  {0}: size {1:F2}, reference point {2}, r {3:F1}, first level to {4:F1}, last height {5:F4}\n", PathOf(g.transform), GroupSize(g), p,
                        Vector3.Distance(p, c), GroupSize(g) / Mathf.Max(h[0].screenRelativeTransitionHeight, 1e-5f), h[h.Length - 1].screenRelativeTransitionHeight);
                }
            }
            return sb.ToString();
        }

        public static string State()
        {
            if (!File.Exists(Full(SidecarPath))) return "not combined";
            var a = JsonUtility.FromJson<Applied>(File.ReadAllText(Full(SidecarPath)));
            int gone = 0, drawn = 0, outs = 0;
            foreach (var o in FromGids(a.sources.Select(s => s.gid).ToList()))
            {
                var go = o as GameObject;
                if (go == null) gone++;
                else if (go.GetComponent<MeshRenderer>() is MeshRenderer r && r.enabled) drawn++;
            }
            foreach (var o in a.outputs) if (Find(o.path) == null) outs++;
            return gone + drawn + outs == 0 ? "combined" : string.Format(Inv, "stale: {0} sources gone, {1} drawn again, {2} outputs gone", gone, drawn, outs);
        }
    }
}
