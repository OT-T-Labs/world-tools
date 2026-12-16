using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using Newtonsoft.Json.Linq;
using OTTLabs.Editor.MCP;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace OTTLabs.Editor.World
{
    /// <summary>
    /// Occluder stand-ins. Where one sees through an occluder whose mesh is whole, the bake would hold what is behind
    /// it for hidden. The settings name such openings as boxes; an occluder with faces in a box gets a stand-in, its
    /// mesh in world space without what lies in the boxes, on an object that is tagged EditorOnly, occludes and is
    /// never drawn, and the occluder itself stops occluding.
    /// </summary>
    internal static class WorldOcclusionStandIns
    {
        public const string ShaderName = "Hidden/OTT Labs/Occluder Stand-in";
        private const string MaterialName = "Occluder Stand-in.mat";
        // a face piece smaller than this, square metres, is a clipping's rounding and is dropped
        private const float LeastArea = 1e-8f;
        private const float Skin = 0.001f;

        /// <summary>What a prepare found for one occluder that reaches into an opening.</summary>
        public sealed class StandIn
        {
            public string occluder, name, meshPath;
            public List<Vector3> vertices;
            public List<int> triangles;
            public int cut;
            public double areaBefore, areaAfter;
            public bool changed;
        }

        public static bool Under(WorldOcclusionSettings s, string path) =>
            !string.IsNullOrEmpty(s.standInRoot) && (path == s.standInRoot || path.StartsWith(s.standInRoot + "/", StringComparison.Ordinal));

        private static List<Bounds> Boxes(WorldOcclusionSettings s)
        {
            var boxes = new List<Bounds>();
            foreach (WorldOcclusionSettings.Opening o in s.openings ?? new WorldOcclusionSettings.Opening[0])
            {
                Vector3 min = Vector3.Min(o.min, o.max), max = Vector3.Max(o.min, o.max);
                if (max.x - min.x <= 0f || max.y - min.y <= 0f || max.z - min.z <= 0f) continue;
                // a face that lies in a wall of the box, such as the side of a shaft the box spans, stays: the box is
                // cut a millimetre smaller than it is given
                if (max.x - min.x <= 2f * Skin || max.y - min.y <= 2f * Skin || max.z - min.z <= 2f * Skin) continue;
                var b = new Bounds();
                b.SetMinMax(min + Vector3.one * Skin, max - Vector3.one * Skin);
                boxes.Add(b);
            }
            return boxes;
        }

        private static double Area(List<Vector3> poly)
        {
            Vector3 sum = Vector3.zero;
            for (int i = 1; i + 1 < poly.Count; i++) sum += Vector3.Cross(poly[i] - poly[0], poly[i + 1] - poly[0]);
            return sum.magnitude * 0.5;
        }

        // The part of a convex polygon on one side of the plane axis = at: the side below it, or the side above.
        // A corner on the plane belongs to both.
        private static List<Vector3> Side(List<Vector3> poly, int axis, float at, bool below)
        {
            var part = new List<Vector3>(poly.Count + 2);
            for (int i = 0; i < poly.Count; i++)
            {
                Vector3 a = poly[i], b = poly[(i + 1) % poly.Count];
                float da = a[axis] - at, db = b[axis] - at;
                bool ina = below ? da <= 0f : da >= 0f, inb = below ? db <= 0f : db >= 0f;
                if (ina) part.Add(a);
                if ((da < 0f && db > 0f) || (da > 0f && db < 0f))
                {
                    Vector3 cross = a + (b - a) * (da / (da - db));
                    cross[axis] = at;
                    part.Add(cross);
                }
            }
            return part;
        }

        // What of a convex polygon lies outside a box: the part beyond each of the box's six planes in turn is kept,
        // the rest goes on to the next plane, and what is left after the sixth lies in the box.
        private static void Outside(List<Vector3> poly, Bounds box, List<List<Vector3>> kept)
        {
            List<Vector3> rest = poly;
            for (int axis = 0; axis < 3 && rest.Count >= 3; axis++)
            {
                List<Vector3> beyond = Side(rest, axis, box.min[axis], true);
                if (beyond.Count >= 3 && Area(beyond) > LeastArea) kept.Add(beyond);
                rest = Side(rest, axis, box.min[axis], false);
                if (rest.Count < 3) break;
                beyond = Side(rest, axis, box.max[axis], false);
                if (beyond.Count >= 3 && Area(beyond) > LeastArea) kept.Add(beyond);
                rest = Side(rest, axis, box.max[axis], true);
            }
        }

        private static string Hash(IList<Vector3> vertices, IList<int> triangles)
        {
            var bytes = new byte[vertices.Count * 12 + triangles.Count * 4];
            var floats = new float[vertices.Count * 3];
            for (int i = 0; i < vertices.Count; i++) { floats[i * 3] = vertices[i].x; floats[i * 3 + 1] = vertices[i].y; floats[i * 3 + 2] = vertices[i].z; }
            Buffer.BlockCopy(floats, 0, bytes, 0, floats.Length * 4);
            var ints = triangles as int[] ?? triangles.ToArray();
            Buffer.BlockCopy(ints, 0, bytes, floats.Length * 4, ints.Length * 4);
            using (MD5 md5 = MD5.Create()) return BitConverter.ToString(md5.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
        }

        /// <summary>The hash of a stand-in's mesh as the scene holds it, for the fingerprint of what a bake reads.</summary>
        public static string HashOf(Renderer r)
        {
            MeshFilter mf = r.GetComponent<MeshFilter>();
            Mesh mesh = mf != null ? mf.sharedMesh : null;
            if (mesh == null) return "no mesh";
            try { return Hash(mesh.vertices, mesh.triangles); }
            catch (Exception) { return "unread"; }
        }

        private static string FileName(string name)
        {
            foreach (char c in System.IO.Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
            return name;
        }

        /// <summary>
        /// The stand-ins the scene needs, by the settings: one for every renderer the caller names as an occluder
        /// whose mesh has faces in an opening. Nothing is written.
        /// </summary>
        public static List<StandIn> Needed(WorldOcclusionSettings s, Func<string, Renderer, bool> occludes, out string error)
        {
            error = null;
            var found = new List<StandIn>();
            List<Bounds> boxes = Boxes(s);
            if (boxes.Count == 0) return found;
            if (string.IsNullOrEmpty(s.standInRoot)) { error = "The settings name no root object for the stand-ins (standInRoot)"; return null; }
            if (string.IsNullOrEmpty(s.standInFolder) || !s.standInFolder.Replace('\\', '/').StartsWith("Assets/", StringComparison.Ordinal))
            {
                error = "The settings have openings and no folder under Assets for the stand-ins' meshes (standInFolder)";
                return null;
            }
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (Renderer r in WorldOcclusion.Renderers())
            {
                string path = WorldSolids.PathOf(r.transform);
                if (Under(s, path) || !(r is MeshRenderer) || !occludes(path, r)) continue;
                Bounds rb = r.bounds;
                if (!boxes.Any(b => b.Intersects(rb))) continue;
                MeshFilter mf = r.GetComponent<MeshFilter>();
                Mesh mesh = mf != null ? mf.sharedMesh : null;
                if (mesh == null) continue;
                Vector3[] local;
                int[] tris;
                try { local = mesh.vertices; tris = mesh.triangles; }
                catch (Exception e) { error = "The mesh of " + path + " cannot be read: " + e.Message; return null; }
                Matrix4x4 toWorld = r.localToWorldMatrix;
                var world = new Vector3[local.Length];
                for (int i = 0; i < local.Length; i++) world[i] = toWorld.MultiplyPoint3x4(local[i]);

                var standIn = new StandIn { occluder = path, vertices = new List<Vector3>(world.Length), triangles = new List<int>(tris.Length) };
                var index = new Dictionary<Vector3, int>();
                int Corner(Vector3 p)
                {
                    if (!index.TryGetValue(p, out int k)) { k = standIn.vertices.Count; standIn.vertices.Add(p); index[p] = k; }
                    return k;
                }
                var pieces = new List<List<Vector3>>();
                var next = new List<List<Vector3>>();
                for (int t = 0; t + 2 < tris.Length; t += 3)
                {
                    Vector3 a = world[tris[t]], b = world[tris[t + 1]], c = world[tris[t + 2]];
                    var tb = new Bounds(a, Vector3.zero);
                    tb.Encapsulate(b);
                    tb.Encapsulate(c);
                    pieces.Clear();
                    pieces.Add(new List<Vector3> { a, b, c });
                    double before = Area(pieces[0]);
                    bool touched = false;
                    foreach (Bounds box in boxes)
                    {
                        if (!box.Intersects(tb)) continue;
                        next.Clear();
                        foreach (List<Vector3> piece in pieces) Outside(piece, box, next);
                        pieces.Clear();
                        pieces.AddRange(next);
                        touched = true;
                    }
                    double after = touched ? pieces.Sum(p => Area(p)) : before;
                    standIn.areaBefore += before;
                    standIn.areaAfter += after;
                    // a face that only touches a box comes back whole: it stays the triangle it was
                    if (!touched || before - after <= LeastArea)
                    {
                        standIn.triangles.Add(Corner(a)); standIn.triangles.Add(Corner(b)); standIn.triangles.Add(Corner(c));
                        continue;
                    }
                    standIn.cut++;
                    foreach (List<Vector3> piece in pieces)
                        for (int i = 1; i + 1 < piece.Count; i++)
                        {
                            standIn.triangles.Add(Corner(piece[0])); standIn.triangles.Add(Corner(piece[i])); standIn.triangles.Add(Corner(piece[i + 1]));
                        }
                }
                if (standIn.cut == 0) continue;
                string name = r.name;
                for (int n = 2; !names.Add(name); n++) name = r.name + " " + n;
                standIn.name = name;
                standIn.meshPath = s.standInFolder.Replace('\\', '/').TrimEnd('/') + "/" + FileName(name) + ".asset";
                found.Add(standIn);
            }
            return found;
        }

        private static GameObject Root(WorldOcclusionSettings s) =>
            SceneManager.GetActiveScene().GetRootGameObjects().FirstOrDefault(g => g.name == s.standInRoot);

        private static bool SameMesh(Mesh mesh, StandIn standIn)
        {
            if (mesh == null || mesh.vertexCount != standIn.vertices.Count) return false;
            try { return Hash(mesh.vertices, mesh.triangles) == Hash(standIn.vertices, standIn.triangles); }
            catch (Exception) { return false; }
        }

        /// <summary>
        /// The scene against the stand-ins it needs: each one's mesh asset, object and flags, and no object under
        /// the root that is not needed. With write the scene and the assets are made so. The answer lists what
        /// differs; changes counts it.
        /// </summary>
        public static JArray Apply(WorldOcclusionSettings s, List<StandIn> needed, bool write, out int changes, out string error)
        {
            error = null;
            changes = 0;
            var report = new JArray();
            GameObject root = Root(s);
            if (needed.Count == 0)
            {
                if (root != null && Under(s, root.name))
                {
                    changes++;
                    report.Add(new JObject { ["standIn"] = root.name, ["change"] = "no opening needs it: removed" });
                    if (write) Object.DestroyImmediate(root);
                }
                return report;
            }

            Material material = null;
            string materialPath = s.standInFolder.Replace('\\', '/').TrimEnd('/') + "/" + MaterialName;
            if (write)
            {
                error = OTTLabsMCPEditorUtil.EnsureFolder(s.standInFolder.Replace('\\', '/').TrimEnd('/'));
                if (error != null) return null;
                Shader shader = Shader.Find(ShaderName);
                if (shader == null) { error = "The shader " + ShaderName + " is not in the project"; return null; }
                material = AssetDatabase.LoadAssetAtPath<Material>(materialPath);
                if (material == null)
                {
                    material = new Material(shader) { name = System.IO.Path.GetFileNameWithoutExtension(MaterialName) };
                    AssetDatabase.CreateAsset(material, materialPath);
                }
                else if (material.shader != shader)
                {
                    material.shader = shader;
                    EditorUtility.SetDirty(material);
                }
                if (root == null) root = new GameObject(s.standInRoot);
                if (!root.CompareTag("EditorOnly")) root.tag = "EditorOnly";
                root.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                root.transform.localScale = Vector3.one;
            }

            foreach (StandIn standIn in needed)
            {
                var differs = new List<string>();
                Mesh mesh = AssetDatabase.LoadAssetAtPath<Mesh>(standIn.meshPath);
                if (mesh == null) differs.Add("no mesh " + standIn.meshPath);
                else if (!SameMesh(mesh, standIn)) differs.Add("its mesh is not the occluder's without the openings");
                Transform child = root != null ? root.transform.Find(standIn.name) : null;
                MeshFilter mf = child != null ? child.GetComponent<MeshFilter>() : null;
                MeshRenderer mr = child != null ? child.GetComponent<MeshRenderer>() : null;
                if (child == null) differs.Add("no object");
                else
                {
                    if (child.position != Vector3.zero || child.rotation != Quaternion.identity || child.lossyScale != Vector3.one) differs.Add("its transform is moved, turned or scaled");
                    if (!child.CompareTag("EditorOnly")) differs.Add("tag " + child.tag + ", not EditorOnly");
                    if (mf == null || mr == null) differs.Add("no mesh filter or renderer");
                    else
                    {
                        if (mf.sharedMesh == null || mf.sharedMesh != mesh) differs.Add("it does not hold its mesh");
                        Material have = mr.sharedMaterials.Length == 1 ? mr.sharedMaterial : null;
                        if (have == null || have.shader == null || have.shader.name != ShaderName) differs.Add("its material draws");
                        if (!mr.enabled || !child.gameObject.activeInHierarchy) differs.Add("switched off: the bake does not read it");
                    }
                    if (GameObjectUtility.GetStaticEditorFlags(child.gameObject) != StaticEditorFlags.OccluderStatic) differs.Add("its static flags are not Occluder Static alone");
                }
                standIn.changed = differs.Count > 0;
                if (standIn.changed) changes++;
                report.Add(new JObject
                {
                    ["occluder"] = standIn.occluder,
                    ["standIn"] = s.standInRoot + "/" + standIn.name,
                    ["mesh"] = standIn.meshPath,
                    ["triangles"] = standIn.triangles.Count / 3,
                    ["cutTriangles"] = standIn.cut,
                    ["areaOpened"] = Math.Round(standIn.areaBefore - standIn.areaAfter, 4),
                    ["differs"] = new JArray(differs),
                });
                if (!write || !standIn.changed) continue;

                // a mesh asset is filled through its own calls, so that what is drawn and baked is what is stored
                bool fresh = mesh == null;
                if (fresh) mesh = new Mesh { name = standIn.name };
                if (fresh || !SameMesh(mesh, standIn))
                {
                    mesh.Clear();
                    mesh.indexFormat = standIn.vertices.Count > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16;
                    mesh.SetVertices(standIn.vertices);
                    mesh.SetTriangles(standIn.triangles, 0, true);
                    mesh.UploadMeshData(false);
                    if (fresh) AssetDatabase.CreateAsset(mesh, standIn.meshPath); else EditorUtility.SetDirty(mesh);
                }
                GameObject go = child != null ? child.gameObject : new GameObject(standIn.name);
                go.transform.SetParent(root.transform, false);
                go.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                go.transform.localScale = Vector3.one;
                go.tag = "EditorOnly";
                go.SetActive(true);
                if (mf == null) mf = go.GetComponent<MeshFilter>();
                if (mf == null) mf = go.AddComponent<MeshFilter>();
                mf.sharedMesh = mesh;
                if (mr == null) mr = go.GetComponent<MeshRenderer>();
                if (mr == null) mr = go.AddComponent<MeshRenderer>();
                mr.enabled = true;
                mr.sharedMaterials = new[] { material };
                mr.shadowCastingMode = ShadowCastingMode.Off;
                mr.receiveShadows = false;
                mr.lightProbeUsage = LightProbeUsage.Off;
                mr.reflectionProbeUsage = ReflectionProbeUsage.Off;
                GameObjectUtility.SetStaticEditorFlags(go, StaticEditorFlags.OccluderStatic);
                EditorUtility.SetDirty(go);
            }

            if (root != null)
            {
                var wanted = new HashSet<string>(needed.Select(n => n.name));
                for (int i = root.transform.childCount - 1; i >= 0; i--)
                {
                    Transform child = root.transform.GetChild(i);
                    if (wanted.Contains(child.name)) continue;
                    changes++;
                    report.Add(new JObject { ["standIn"] = s.standInRoot + "/" + child.name, ["change"] = "no opening needs it: removed" });
                    if (write) Object.DestroyImmediate(child.gameObject);
                }
            }
            if (write && changes > 0) AssetDatabase.SaveAssets();
            return report;
        }
    }
}
