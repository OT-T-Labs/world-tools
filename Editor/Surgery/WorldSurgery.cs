using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Newtonsoft.Json.Linq;
using OTTLabs.Editor.MCP;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace OTTLabs.Editor.World
{
    /// <summary>
    /// Changes to a mesh that keep what its corners carry, so that the baked light of what stays is untouched: boxes
    /// of the world cut out of an object's mesh, and the triangles in a box made an object of their own that keeps
    /// the first one's lightmap. The result is always a mesh asset of its own; the mesh it was made from is not
    /// changed, so a cut can be made again.
    /// </summary>
    internal static class WorldSurgery
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        // ------------------------------------------------------------------ boxes

        // The corners as they are given: a Bounds would store centre and half size and give back limits that are a
        // float's rounding off the numbers.
        private static bool TryCorners(JToken token, out Vector3 lo, out Vector3 hi, out string error)
        {
            lo = hi = Vector3.zero;
            error = "a box is {min: [x, y, z], max: [x, y, z]}, [[min], [max]] or six numbers";
            float[] q = null;
            try
            {
                if (token is JObject o && o["min"] is JArray mn && o["max"] is JArray mx && mn.Count >= 3 && mx.Count >= 3)
                    q = mn.Take(3).Concat(mx.Take(3)).Select(x => x.Value<float>()).ToArray();
                else if (token is JArray a && a.Count == 2 && a[0] is JArray a0 && a[1] is JArray a1 && a0.Count >= 3 && a1.Count >= 3)
                    q = a0.Take(3).Concat(a1.Take(3)).Select(x => x.Value<float>()).ToArray();
                else if (token is JArray a6 && a6.Count == 6)
                    q = a6.Select(x => x.Value<float>()).ToArray();
                else if (token != null && token.Type == JTokenType.String)
                    q = token.ToString().Split(new[] { ' ', ',', ';' }, StringSplitOptions.RemoveEmptyEntries).Select(x => float.Parse(x, IC)).ToArray();
            }
            catch (Exception) { return false; }
            if (q == null || q.Length != 6) return false;
            lo = new Vector3(Mathf.Min(q[0], q[3]), Mathf.Min(q[1], q[4]), Mathf.Min(q[2], q[5]));
            hi = new Vector3(Mathf.Max(q[0], q[3]), Mathf.Max(q[1], q[4]), Mathf.Max(q[2], q[5]));
            error = null;
            return true;
        }

        private static bool TryBoxes(JObject p, out List<(Vector3 lo, Vector3 hi)> boxes, out string error)
        {
            boxes = new List<(Vector3, Vector3)>();
            error = null;
            if (p["boxes"] is JArray list)
            {
                foreach (JToken t in list)
                {
                    if (!TryCorners(t, out Vector3 lo, out Vector3 hi, out error)) return false;
                    boxes.Add((lo, hi));
                }
            }
            else if (p["box"] != null)
            {
                if (!TryCorners(p["box"], out Vector3 lo, out Vector3 hi, out error)) return false;
                boxes.Add((lo, hi));
            }
            if (boxes.Count == 0) error = "box or boxes is required: " + "a box is {min: [x, y, z], max: [x, y, z]}";
            return boxes.Count > 0;
        }

        // ------------------------------------------------------------------ a mesh's channels

        // Everything a mesh's corners carry, read once; corners can be added by blending three of them, and a new
        // mesh takes each channel in the form the first one had it.
        private sealed class Channels
        {
            public readonly List<Vector3> positions = new List<Vector3>();
            public readonly List<Vector3> normals = new List<Vector3>();
            public readonly List<Vector4> tangents = new List<Vector4>();
            public readonly List<Color> colours = new List<Color>();
            public bool colourBytes;
            public readonly int[] dims = new int[8];
            public readonly List<Vector4>[] uv = new List<Vector4>[8];

            public static Channels Of(Mesh m)
            {
                var c = new Channels();
                m.GetVertices(c.positions);
                m.GetNormals(c.normals);
                m.GetTangents(c.tangents);
                m.GetColors(c.colours);
                c.colourBytes = m.HasVertexAttribute(VertexAttribute.Color) && m.GetVertexAttributeFormat(VertexAttribute.Color) == VertexAttributeFormat.UNorm8;
                for (int ch = 0; ch < 8; ch++)
                {
                    VertexAttribute attribute = VertexAttribute.TexCoord0 + ch;
                    c.dims[ch] = m.HasVertexAttribute(attribute) ? m.GetVertexAttributeDimension(attribute) : 0;
                    c.uv[ch] = new List<Vector4>();
                    if (c.dims[ch] > 0) m.GetUVs(ch, c.uv[ch]);
                }
                return c;
            }

            // a corner inside the triangle a b c, by the weights w; its place is given, the rest is blended
            public int Blend(int a, int b, int c, Vector3 w, Vector3 position)
            {
                int index = positions.Count;
                positions.Add(position);
                if (normals.Count > 0) normals.Add((normals[a] * w.x + normals[b] * w.y + normals[c] * w.z).normalized);
                if (tangents.Count > 0) tangents.Add(tangents[a] * w.x + tangents[b] * w.y + tangents[c] * w.z);
                if (colours.Count > 0) colours.Add(colours[a] * w.x + colours[b] * w.y + colours[c] * w.z);
                for (int ch = 0; ch < 8; ch++)
                    if (uv[ch].Count > 0) uv[ch].Add(uv[ch][a] * w.x + uv[ch][b] * w.y + uv[ch][c] * w.z);
                return index;
            }

            // the corners named, in that order
            public Channels Subset(List<int> order)
            {
                var c = new Channels { colourBytes = colourBytes };
                int n = positions.Count;
                foreach (int i in order) c.positions.Add(positions[i]);
                if (normals.Count == n) foreach (int i in order) c.normals.Add(normals[i]);
                if (tangents.Count == n) foreach (int i in order) c.tangents.Add(tangents[i]);
                if (colours.Count == n) foreach (int i in order) c.colours.Add(colours[i]);
                for (int ch = 0; ch < 8; ch++)
                {
                    c.dims[ch] = dims[ch];
                    c.uv[ch] = new List<Vector4>();
                    if (uv[ch].Count == n) foreach (int i in order) c.uv[ch].Add(uv[ch][i]);
                }
                return c;
            }

            // A mesh is filled through its own calls, so that what is drawn and baked is what is stored.
            public void Write(Mesh dst, List<List<int>> subs, IndexFormat format, bool bare)
            {
                dst.Clear();
                dst.indexFormat = format;
                dst.SetVertices(positions);
                if (!bare)
                {
                    if (normals.Count == positions.Count) dst.SetNormals(normals);
                    if (tangents.Count == positions.Count) dst.SetTangents(tangents);
                    if (colours.Count == positions.Count)
                    {
                        if (colourBytes) dst.SetColors(colours.Select(c => (Color32)c).ToList());
                        else dst.SetColors(colours);
                    }
                    for (int ch = 0; ch < 8; ch++)
                    {
                        if (uv[ch].Count != positions.Count) continue;
                        if (dims[ch] == 2) dst.SetUVs(ch, uv[ch].Select(v => new Vector2(v.x, v.y)).ToList());
                        else if (dims[ch] == 3) dst.SetUVs(ch, uv[ch].Select(v => new Vector3(v.x, v.y, v.z)).ToList());
                        else dst.SetUVs(ch, uv[ch]);
                    }
                }
                dst.subMeshCount = subs.Count;
                for (int s = 0; s < subs.Count; s++) dst.SetTriangles(subs[s], s, false);
                dst.RecalculateBounds();
                dst.UploadMeshData(false);
            }
        }

        // ------------------------------------------------------------------ the cut

        // a corner of a piece: where it lies in the world, and its weights in the triangle the piece is of
        private struct P
        {
            public Vector3 w;
            public Vector3 b;
        }

        private static List<P> Clip(List<P> poly, int axis, float limit, bool keepBelow)
        {
            var o = new List<P>(poly.Count + 2);
            for (int i = 0; i < poly.Count; i++)
            {
                P a = poly[i], b = poly[(i + 1) % poly.Count];
                float da = keepBelow ? limit - a.w[axis] : a.w[axis] - limit, db = keepBelow ? limit - b.w[axis] : b.w[axis] - limit;
                if (da >= 0f) o.Add(a);
                if ((da > 0f && db < 0f) || (da < 0f && db > 0f))
                {
                    float t = da / (da - db);
                    o.Add(new P { w = Vector3.Lerp(a.w, b.w, t), b = Vector3.Lerp(a.b, b.b, t) });
                }
            }
            return o;
        }

        private static float Area(List<P> poly)
        {
            Vector3 s = Vector3.zero;
            for (int k = 1; k + 1 < poly.Count; k++) s += Vector3.Cross(poly[k].w - poly[0].w, poly[k + 1].w - poly[0].w);
            return s.magnitude * 0.5f;
        }

        private const float NoArea = 1e-10f;

        // What of a piece lies outside a box, as pieces: the piece is cut along the box's six faces, one after the
        // other. False when nothing of it lies inside: the piece then stays as it is.
        private static bool Carve(List<P> piece, Vector3 lo, Vector3 hi, out List<List<P>> outside)
        {
            outside = null;
            Vector3 mn = piece[0].w, mx = piece[0].w;
            for (int i = 1; i < piece.Count; i++) { mn = Vector3.Min(mn, piece[i].w); mx = Vector3.Max(mx, piece[i].w); }
            if (mx.x <= lo.x || mn.x >= hi.x || mx.y <= lo.y || mn.y >= hi.y || mx.z <= lo.z || mn.z >= hi.z) return false;
            List<P> rest = piece;
            var keep = new List<List<P>>();
            for (int f = 0; f < 6 && rest.Count >= 3; f++)
            {
                int axis = f / 2;
                bool low = f % 2 == 0;
                float limit = low ? lo[axis] : hi[axis];
                List<P> beyond = Clip(rest, axis, limit, low);
                if (beyond.Count >= 3) keep.Add(beyond);
                rest = Clip(rest, axis, limit, !low);
            }
            if (rest.Count < 3 || Area(rest) < NoArea) return false;
            outside = keep;
            return true;
        }

        private static bool Inside(Vector3 p, Vector3 lo, Vector3 hi) =>
            p.x >= lo.x && p.y >= lo.y && p.z >= lo.z && p.x <= hi.x && p.y <= hi.y && p.z <= hi.z;

        private static Mesh SourceOf(Component lead)
        {
            Object source = PrefabUtility.GetCorrespondingObjectFromSource(lead);
            Mesh own = source is MeshFilter f ? f.sharedMesh : source is MeshCollider c ? c.sharedMesh : null;
            if (own != null) return own;
            return lead is MeshFilter mf ? mf.sharedMesh : ((MeshCollider)lead).sharedMesh;
        }

        private static Mesh NamedMesh(string path, string name, out string error)
        {
            error = null;
            Mesh[] all = AssetDatabase.LoadAllAssetsAtPath(path).OfType<Mesh>().ToArray();
            if (all.Length == 0) { error = "No mesh in " + path; return null; }
            if (string.IsNullOrEmpty(name))
            {
                if (all.Length == 1) return all[0];
                error = path + " holds " + all.Length + " meshes: name one (sourceMesh)";
                return null;
            }
            Mesh named = all.FirstOrDefault(m => m.name == name);
            if (named == null) error = path + " holds no mesh " + name;
            return named;
        }

        private static string Folder(JObject p, out string error)
        {
            error = null;
            var settings = WorldToolsSettings.Find<WorldSurgerySettings>(p, out string none);
            if (settings == null) { error = none; return null; }
            string folder = (settings.meshFolder ?? "").Replace('\\', '/').TrimEnd('/');
            if (!folder.StartsWith("Assets/", StringComparison.Ordinal)) { error = "The settings name no folder under Assets for the meshes (meshFolder)"; return null; }
            return folder;
        }

        // world/mesh_cut
        public static string Cut(JObject p)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return MCPEnvelope.Error("Not in play mode", McpReason.InvalidParams, false);
            string path = p["object"]?.ToString();
            GameObject go = string.IsNullOrEmpty(path) ? null : MCPValueConverter.FindSceneObject(path);
            if (go == null) return MCPEnvelope.Error("No object " + path, McpReason.NotFound, false);
            if (!TryBoxes(p, out List<(Vector3 lo, Vector3 hi)> boxes, out string error)) return MCPEnvelope.Error(error, McpReason.InvalidParams, false);
            var mf = go.GetComponent<MeshFilter>();
            var mc = go.GetComponent<MeshCollider>();
            if (mf == null && mc == null) return MCPEnvelope.Error(path + " has no mesh filter and no mesh collider", McpReason.InvalidParams, false);
            string apply = (p["apply"]?.ToString() ?? "both").ToLowerInvariant();
            if (apply != "both" && apply != "renderer" && apply != "collider" && apply != "none")
                return MCPEnvelope.Error("apply is both, renderer, collider or none", McpReason.InvalidParams, false);
            bool toFilter = mf != null && (apply == "both" || apply == "renderer");
            bool toCollider = mc != null && (apply == "both" || apply == "collider");
            bool whole = p["whole"]?.Value<bool>() ?? false, bare = p["bare"]?.Value<bool>() ?? false, write = p["write"]?.Value<bool>() ?? true;

            string file = p["to"]?.ToString()?.Replace('\\', '/');
            if (string.IsNullOrEmpty(file))
            {
                string folder = Folder(p, out error);
                if (folder == null) return MCPEnvelope.Error(error + " (or name the mesh asset in to)", McpReason.NotFound, false);
                file = folder + "/" + go.name + " Cut.asset";
            }
            if (!file.StartsWith("Assets/", StringComparison.Ordinal) || !file.EndsWith(".asset", StringComparison.Ordinal))
                return MCPEnvelope.Error("to is the path of a mesh asset under Assets (.asset)", McpReason.InvalidParams, false);

            Mesh src;
            string sourcePath = p["source"]?.ToString();
            if (!string.IsNullOrEmpty(sourcePath))
            {
                src = NamedMesh(sourcePath, p["sourceMesh"]?.ToString(), out error);
                if (src == null) return MCPEnvelope.Error(error, McpReason.NotFound, false);
            }
            else src = SourceOf(mf != null ? (Component)mf : mc);
            if (src == null) return MCPEnvelope.Error(path + " holds no mesh", McpReason.InvalidParams, false);
            if (AssetDatabase.GetAssetPath(src) == file)
                return MCPEnvelope.Error(path + " holds its cut mesh and no other mesh is known for it: name the mesh it was cut from (source, sourceMesh)", McpReason.InvalidParams, false);

            Matrix4x4 l2w = go.transform.localToWorldMatrix, w2l = go.transform.worldToLocalMatrix;
            Channels data = Channels.Of(src);
            int before = data.positions.Count, cut = 0, gone = 0, trianglesBefore = 0, trianglesAfter = 0;
            var subs = new List<List<int>>();
            for (int s = 0; s < src.subMeshCount; s++)
            {
                int[] t = src.GetTriangles(s);
                var keep = new List<int>(t.Length);
                trianglesBefore += t.Length / 3;
                for (int i = 0; i < t.Length; i += 3)
                {
                    if ((i & 0xfff) == 0) WorldProgress.Report("submesh " + (s + 1) + " of " + src.subMeshCount, (s + (float)i / t.Length) / src.subMeshCount);
                    int ia = t[i], ib = t[i + 1], ic = t[i + 2];
                    Vector3 a = l2w.MultiplyPoint3x4(data.positions[ia]), b = l2w.MultiplyPoint3x4(data.positions[ib]), c = l2w.MultiplyPoint3x4(data.positions[ic]);
                    List<List<P>> pieces = null;      // null: the triangle as it is
                    bool emptied = false;
                    foreach ((Vector3 lo, Vector3 hi) in boxes)
                    {
                        if (whole)
                        {
                            if (Inside(a, lo, hi) && Inside(b, lo, hi) && Inside(c, lo, hi)) { pieces = new List<List<P>>(); emptied = true; break; }
                            continue;
                        }
                        if (pieces == null)
                        {
                            var triangle = new List<P> { new P { w = a, b = new Vector3(1, 0, 0) }, new P { w = b, b = new Vector3(0, 1, 0) }, new P { w = c, b = new Vector3(0, 0, 1) } };
                            if (!Carve(triangle, lo, hi, out List<List<P>> outside)) continue;
                            if (outside.Count == 0) emptied = true;
                            pieces = outside.Where(x => Area(x) >= NoArea).ToList();
                        }
                        else
                        {
                            var next = new List<List<P>>();
                            foreach (List<P> piece in pieces)
                            {
                                if (!Carve(piece, lo, hi, out List<List<P>> outside)) { next.Add(piece); continue; }
                                next.AddRange(outside.Where(x => Area(x) >= NoArea));
                            }
                            pieces = next;
                        }
                    }
                    if (pieces == null)
                    {
                        keep.Add(ia); keep.Add(ib); keep.Add(ic);
                        continue;
                    }
                    cut++;
                    if (emptied || pieces.Count == 0) gone++;
                    foreach (List<P> piece in pieces)
                    {
                        int first = data.positions.Count;
                        foreach (P corner in piece) data.Blend(ia, ib, ic, corner.b, w2l.MultiplyPoint3x4(corner.w));
                        for (int k = 1; k + 1 < piece.Count; k++) { keep.Add(first); keep.Add(first + k); keep.Add(first + k + 1); }
                    }
                }
                trianglesAfter += keep.Count / 3;
                subs.Add(keep);
            }
            int added = data.positions.Count - before;
            string summary = cut + " triangles cut (" + gone + " of them wholly inside), " + added + " corners added";
            if (cut == 0)
                return MCPJson.Ok(new JObject
                {
                    ["written"] = false, ["identical"] = true, ["object"] = path, ["source"] = AssetDatabase.GetAssetPath(src), ["sourceMesh"] = src.name, ["to"] = file,
                    ["trianglesCut"] = 0, ["whollyInside"] = 0, ["cornersAdded"] = 0, ["trianglesBefore"] = trianglesBefore, ["trianglesAfter"] = trianglesBefore,
                    ["differs"] = new JArray(),
                    ["text"] = "NOTHING TO CUT: no triangle of " + path + " reaches into " + (boxes.Count == 1 ? "the box" : "the boxes"),
                });

            if (bare)
            {
                var one = new List<int>();
                foreach (List<int> sub in subs) one.AddRange(sub);
                subs = new List<List<int>> { one };
            }
            var candidate = new Mesh { name = System.IO.Path.GetFileNameWithoutExtension(file), hideFlags = HideFlags.HideAndDontSave };
            data.Write(candidate, subs, data.positions.Count > 65000 ? IndexFormat.UInt32 : src.indexFormat, bare);
            Mesh asset = AssetDatabase.LoadAssetAtPath<Mesh>(file);
            var differs = new JArray();
            string meshDiffers = asset == null ? "no mesh " + file : WorldToolsCompare.Meshes(candidate, asset);
            if (meshDiffers != null) differs.Add(asset == null ? meshDiffers : "the mesh at " + file + " is not this cut: " + meshDiffers);
            if (toFilter && (asset == null || mf.sharedMesh != asset)) differs.Add("the mesh filter does not hold the cut mesh");
            if (toCollider && (asset == null || mc.sharedMesh != asset)) differs.Add("the mesh collider does not hold the cut mesh");

            if (write && differs.Count > 0)
            {
                if (asset == null)
                {
                    error = OTTLabsMCPEditorUtil.EnsureFolder(System.IO.Path.GetDirectoryName(file).Replace('\\', '/'));
                    if (error != null) { Object.DestroyImmediate(candidate); return MCPEnvelope.Error(error, McpReason.InvalidParams, false); }
                    candidate.hideFlags = HideFlags.None;
                    AssetDatabase.CreateAsset(candidate, file);
                    asset = candidate;
                    candidate = null;
                }
                else if (meshDiffers != null)
                {
                    data.Write(asset, subs, data.positions.Count > 65000 ? IndexFormat.UInt32 : src.indexFormat, bare);
                    EditorUtility.SetDirty(asset);
                    AssetDatabase.SaveAssetIfDirty(asset);
                }
                bool scene = false;
                if (toFilter && mf.sharedMesh != asset) { mf.sharedMesh = asset; EditorUtility.SetDirty(mf); scene = true; }
                if (toCollider && (mc.sharedMesh != asset || meshDiffers != null))
                {
                    // taken off and put on, so that the collider is made anew from the mesh
                    mc.sharedMesh = null;
                    mc.sharedMesh = asset;
                    EditorUtility.SetDirty(mc);
                    scene = true;
                }
                if (scene) EditorSceneManager.MarkSceneDirty(go.scene);
            }
            if (candidate != null) Object.DestroyImmediate(candidate);
            return MCPJson.Ok(new JObject
            {
                ["written"] = write && differs.Count > 0,
                ["identical"] = differs.Count == 0,
                ["object"] = path,
                ["source"] = AssetDatabase.GetAssetPath(src),
                ["sourceMesh"] = src.name,
                ["to"] = file,
                ["trianglesCut"] = cut,
                ["whollyInside"] = gone,
                ["cornersAdded"] = added,
                ["trianglesBefore"] = trianglesBefore,
                ["trianglesAfter"] = trianglesAfter,
                ["differs"] = differs,
                ["text"] = "CUT " + path + ": " + summary + " -> " + file,
            });
        }

        // world/mesh_cut_restore: the mesh a cut was made from back on the object
        public static string Restore(JObject p)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return MCPEnvelope.Error("Not in play mode", McpReason.InvalidParams, false);
            string path = p["object"]?.ToString();
            GameObject go = string.IsNullOrEmpty(path) ? null : MCPValueConverter.FindSceneObject(path);
            if (go == null) return MCPEnvelope.Error("No object " + path, McpReason.NotFound, false);
            var mf = go.GetComponent<MeshFilter>();
            var mc = go.GetComponent<MeshCollider>();
            if (mf == null && mc == null) return MCPEnvelope.Error(path + " has no mesh filter and no mesh collider", McpReason.InvalidParams, false);
            bool write = p["write"]?.Value<bool>() ?? true;
            Mesh named = null;
            string sourcePath = p["source"]?.ToString();
            if (!string.IsNullOrEmpty(sourcePath))
            {
                named = NamedMesh(sourcePath, p["sourceMesh"]?.ToString(), out string error);
                if (named == null) return MCPEnvelope.Error(error, McpReason.NotFound, false);
            }
            // a collider beside a renderer takes the renderer's mesh, as an object has it before a cut of its collider
            Mesh forFilter = mf != null ? named ?? SourceOf(mf) : null;
            Mesh forCollider = mc != null ? named ?? (PrefabUtility.GetCorrespondingObjectFromSource(mc) is MeshCollider own && own.sharedMesh != null ? own.sharedMesh : forFilter ?? mc.sharedMesh) : null;
            var changed = new JArray();
            if (mf != null && mf.sharedMesh != forFilter)
            {
                changed.Add("mesh filter: " + (mf.sharedMesh != null ? mf.sharedMesh.name : "none") + " -> " + forFilter.name);
                if (write) { mf.sharedMesh = forFilter; EditorUtility.SetDirty(mf); }
            }
            if (mc != null && mc.sharedMesh != forCollider)
            {
                changed.Add("mesh collider: " + (mc.sharedMesh != null ? mc.sharedMesh.name : "none") + " -> " + forCollider.name);
                if (write) { mc.sharedMesh = null; mc.sharedMesh = forCollider; EditorUtility.SetDirty(mc); }
            }
            if (write && changed.Count > 0) EditorSceneManager.MarkSceneDirty(go.scene);
            return MCPJson.Ok(new JObject
            {
                ["written"] = write && changed.Count > 0,
                ["identical"] = changed.Count == 0,
                ["object"] = path,
                ["changed"] = changed,
                ["text"] = changed.Count == 0 ? path + " holds the mesh it is made of" : path + ": " + string.Join("; ", changed.Select(c => c.ToString())),
            });
        }

        // ------------------------------------------------------------------ the split

        // A mesh filled with the triangles given, a list per submesh of the first: only the corners they use, with
        // every channel. A submesh left without a triangle is left out; the answer names the first one's submeshes
        // that the mesh holds, in its order. The channels are read before, so the mesh may be the first one itself.
        private static int[] FillSubset(Mesh dst, string name, Channels all, List<int>[] triangles)
        {
            var map = new Dictionary<int, int>();
            var order = new List<int>();
            var kept = new List<int>();
            var lists = new List<List<int>>();
            for (int s = 0; s < triangles.Length; s++)
            {
                if (triangles[s].Count == 0) continue;
                var t = new List<int>(triangles[s].Count);
                foreach (int i in triangles[s])
                {
                    if (!map.TryGetValue(i, out int k)) { k = order.Count; map[i] = k; order.Add(i); }
                    t.Add(k);
                }
                kept.Add(s);
                lists.Add(t);
            }
            all.Subset(order).Write(dst, lists, order.Count > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16, false);
            dst.name = name;
            return kept.ToArray();
        }

        private sealed class Storage
        {
            public Object target;
            public IList renderers, ids, scales, vertexOffsets, vertexColourMeshes;
        }

        // Bakery's record of which renderer has which lightmap, by name: a renderer without a row loses its baked
        // light when the scene is loaded.
        private static List<Storage> Storages()
        {
            var list = new List<Storage>();
            Type type = OTTLabsMCPEditorUtil.FindTypeInAll("ftLightmapsStorage");
            if (type == null) return list;
            IList Field(Object target, string name) => type.GetField(name)?.GetValue(target) as IList;
            foreach (Object target in Object.FindObjectsByType(type, FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                var s = new Storage
                {
                    target = target, renderers = Field(target, "bakedRenderers"), ids = Field(target, "bakedIDs"), scales = Field(target, "bakedScaleOffset"),
                    vertexOffsets = Field(target, "bakedVertexOffset"), vertexColourMeshes = Field(target, "bakedVertexColorMesh"),
                };
                if (s.renderers != null && s.ids != null && s.scales != null) list.Add(s);
            }
            return list;
        }

        // world/mesh_split
        public static string Split(JObject p)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return MCPEnvelope.Error("Not in play mode", McpReason.InvalidParams, false);
            string path = p["object"]?.ToString(), newName = p["newName"]?.ToString();
            GameObject go = string.IsNullOrEmpty(path) ? null : MCPValueConverter.FindSceneObject(path);
            if (go == null) return MCPEnvelope.Error("No object " + path, McpReason.NotFound, false);
            if (string.IsNullOrEmpty(newName) || newName.Contains("/")) return MCPEnvelope.Error("newName is required: the name of the object the triangles in the box become", McpReason.InvalidParams, false);
            if (!TryCorners(p["box"], out Vector3 lo, out Vector3 hi, out string error)) return MCPEnvelope.Error("box: " + error, McpReason.InvalidParams, false);
            bool write = p["write"]?.Value<bool>() ?? true;
            var settings = WorldToolsSettings.Find<WorldSurgerySettings>(p, out string none);
            string folder = p["folder"]?.ToString()?.Replace('\\', '/').TrimEnd('/');
            if (string.IsNullOrEmpty(folder))
            {
                folder = Folder(p, out error);
                if (folder == null) return MCPEnvelope.Error(error + " (or name the folder in folder)", McpReason.NotFound, false);
            }
            if (!folder.StartsWith("Assets/", StringComparison.Ordinal)) return MCPEnvelope.Error("folder is a folder under Assets", McpReason.InvalidParams, false);
            float margin = p["margin"]?.Value<float>() ?? (settings != null ? settings.splitMargin : 0.002f);

            Transform tr = go.transform;
            string Nothing(string why) => MCPJson.Ok(new JObject { ["written"] = false, ["nothingToDo"] = true, ["object"] = path, ["text"] = "NOTHING TO DO: " + why });
            bool taken = tr.parent != null ? tr.parent.Find(newName) != null : go.scene.GetRootGameObjects().Any(g => g.name == newName);
            if (taken) return Nothing(newName + " stands in the scene");
            var mf = go.GetComponent<MeshFilter>();
            var mr = go.GetComponent<MeshRenderer>();
            if (mf == null || mr == null || mf.sharedMesh == null) return MCPEnvelope.Error(path + " has no mesh", McpReason.InvalidParams, false);
            Mesh src = mf.sharedMesh;
            Material[] mats = mr.sharedMaterials;
            if (mats.Length != src.subMeshCount) return MCPEnvelope.Error(path + " has " + mats.Length + " materials on " + src.subMeshCount + " submeshes", McpReason.InvalidParams, false);

            Channels all = Channels.Of(src);
            Matrix4x4 l2w = tr.localToWorldMatrix;
            Vector3 low = lo - Vector3.one * margin, high = hi + Vector3.one * margin;
            var inBox = new bool[all.positions.Count];
            for (int i = 0; i < inBox.Length; i++) inBox[i] = Inside(l2w.MultiplyPoint3x4(all.positions[i]), low, high);
            var stay = new List<int>[src.subMeshCount];
            var move = new List<int>[src.subMeshCount];
            int moved = 0, left = 0;
            for (int s = 0; s < src.subMeshCount; s++)
            {
                stay[s] = new List<int>();
                move[s] = new List<int>();
                int[] t = src.GetTriangles(s);
                for (int i = 0; i < t.Length; i += 3)
                {
                    bool goes = inBox[t[i]] && inBox[t[i + 1]] && inBox[t[i + 2]];
                    List<int> to = goes ? move[s] : stay[s];
                    to.Add(t[i]); to.Add(t[i + 1]); to.Add(t[i + 2]);
                    if (goes) moved++; else left++;
                }
            }
            if (moved == 0) return Nothing("no triangle of " + go.name + " lies in the box");
            if (left == 0) return MCPEnvelope.Error("Every triangle of " + go.name + " lies in the box", McpReason.InvalidParams, false);

            List<Storage> storages = Storages();
            foreach (Storage st in storages)
                if (st.renderers.Contains(mr) && (st.ids.Count != st.renderers.Count || st.scales.Count != st.renderers.Count))
                    return MCPEnvelope.Error("Bakery's storage holds " + st.renderers.Count + " renderers, " + st.ids.Count + " lightmap numbers and " + st.scales.Count + " scales", McpReason.InvalidParams, false);

            string restPath = folder + "/" + go.name + ".asset", partPath = folder + "/" + newName + ".asset";
            bool patched = AssetDatabase.GetAssetPath(src) == restPath;
            if (!patched && AssetDatabase.LoadAssetAtPath<Mesh>(restPath) != null) return MCPEnvelope.Error(restPath + " exists and is not the mesh " + go.name + " shows", McpReason.InvalidParams, false);
            if (AssetDatabase.LoadAssetAtPath<Mesh>(partPath) != null) return MCPEnvelope.Error(partPath + " exists", McpReason.InvalidParams, false);

            if (!write)
                return MCPJson.Ok(new JObject
                {
                    ["written"] = false, ["object"] = path, ["newName"] = newName, ["moved"] = moved, ["stay"] = left,
                    ["meshes"] = new JArray(partPath, restPath), ["lightmap"] = mr.lightmapIndex, ["storageRows"] = storages.Count(st => st.renderers.Contains(mr)),
                    ["text"] = "WOULD PART: " + moved + " triangles of " + go.name + " become " + newName + "; " + left + " triangles stay; meshes " + partPath + " and " + restPath,
                });

            error = OTTLabsMCPEditorUtil.EnsureFolder(folder);
            if (error != null) return MCPEnvelope.Error(error, McpReason.InvalidParams, false);
            string srcName = src.name;
            var part = new Mesh();
            int[] partSlots = FillSubset(part, newName, all, move);
            Mesh rest = patched ? src : new Mesh();
            int[] restSlots = FillSubset(rest, srcName, all, stay);
            AssetDatabase.CreateAsset(part, partPath);
            if (!patched) AssetDatabase.CreateAsset(rest, restPath);
            else { EditorUtility.SetDirty(rest); AssetDatabase.SaveAssetIfDirty(rest); }

            GameObject twin = Object.Instantiate(go, tr.parent);
            twin.name = newName;
            twin.transform.SetSiblingIndex(tr.GetSiblingIndex() + 1);
            var tmf = twin.GetComponent<MeshFilter>();
            var tmr = twin.GetComponent<MeshRenderer>();
            tmf.sharedMesh = part;
            tmr.sharedMaterials = partSlots.Select(s => mats[s]).ToArray();
            mf.sharedMesh = rest;
            mr.sharedMaterials = restSlots.Select(s => mats[s]).ToArray();
            tmr.lightmapIndex = mr.lightmapIndex;
            tmr.lightmapScaleOffset = mr.lightmapScaleOffset;
            if (mr.HasPropertyBlock())
            {
                var block = new MaterialPropertyBlock();
                mr.GetPropertyBlock(block);
                tmr.SetPropertyBlock(block);
            }
            int rows = 0;
            foreach (Storage st in storages)
            {
                int i = st.renderers.IndexOf(mr);
                if (i < 0) continue;
                int n = st.renderers.Count;
                if (st.vertexOffsets != null && st.vertexOffsets.Count == n) st.vertexOffsets.Add(st.vertexOffsets[i]);
                if (st.vertexColourMeshes != null && st.vertexColourMeshes.Count == n) st.vertexColourMeshes.Add(st.vertexColourMeshes[i]);
                st.renderers.Add(tmr);
                st.ids.Add(st.ids[i]);
                st.scales.Add(st.scales[i]);
                EditorUtility.SetDirty(st.target);
                rows++;
            }
            EditorUtility.SetDirty(mf);
            EditorUtility.SetDirty(mr);
            EditorSceneManager.MarkSceneDirty(go.scene);
            string Names(MeshRenderer r) => string.Join("|", r.sharedMaterials.Select(m => m != null ? m.name : "-"));
            return MCPJson.Ok(new JObject
            {
                ["written"] = true, ["object"] = path, ["newName"] = newName, ["moved"] = moved, ["stay"] = left,
                ["meshes"] = new JArray(partPath, restPath), ["lightmap"] = tmr.lightmapIndex, ["storageRows"] = rows,
                ["text"] = string.Format(IC, "APART: {0} triangles of {1} are {2} ({3} corners, materials {4}); {5} triangles stay ({6} corners, materials {7}); lightmap {8}, rows in Bakery's storage {9}; meshes {10} and {11}",
                    moved, go.name, newName, part.vertexCount, Names(tmr), left, rest.vertexCount, Names(mr), tmr.lightmapIndex, rows, partPath, restPath),
            });
        }

        // world/mesh_split_proof: every triangle of a mesh stands once in the objects named, at the first one's place,
        // with the same corners, normals, uv and lightmap uv, each of its submeshes on one material, all in one
        // lightmap at one scale
        public static string SplitProof(JObject p)
        {
            string sourcePath = p["source"]?.ToString();
            if (string.IsNullOrEmpty(sourcePath)) return MCPEnvelope.Error("source is required: the asset path of the model or mesh the parts were made of", McpReason.InvalidParams, false);
            Mesh src = NamedMesh(sourcePath, p["sourceMesh"]?.ToString(), out string error);
            if (src == null) return MCPEnvelope.Error(error, McpReason.NotFound, false);
            if (!(p["parts"] is JArray parts) || parts.Count == 0) return MCPEnvelope.Error("parts is required: the hierarchy paths of the objects the mesh is in", McpReason.InvalidParams, false);

            List<KeyValuePair<string, int>> Keys(Mesh m, Matrix4x4 l2w)
            {
                Vector3[] v = m.vertices, n = m.normals;
                var u0 = new List<Vector2>();
                var u1 = new List<Vector2>();
                m.GetUVs(0, u0);
                m.GetUVs(1, u1);
                string Corner(int i)
                {
                    Vector3 q = l2w.MultiplyPoint3x4(v[i]);
                    Vector3 d = n.Length == v.Length ? l2w.MultiplyVector(n[i]) : Vector3.zero;
                    Vector2 a = u0.Count == v.Length ? u0[i] : Vector2.zero, b = u1.Count == v.Length ? u1[i] : Vector2.zero;
                    return string.Format(IC, "{0:F4} {1:F4} {2:F4} {3:F3} {4:F3} {5:F3} {6:F5} {7:F5} {8:F6} {9:F6}", q.x, q.y, q.z, d.x, d.y, d.z, a.x, a.y, b.x, b.y);
                }
                var list = new List<KeyValuePair<string, int>>();
                for (int s = 0; s < m.subMeshCount; s++)
                {
                    int[] t = m.GetTriangles(s);
                    for (int i = 0; i < t.Length; i += 3)
                    {
                        string[] k = { Corner(t[i]), Corner(t[i + 1]), Corner(t[i + 2]) };
                        int first = Array.IndexOf(k, k.OrderBy(x => x, StringComparer.Ordinal).First());
                        list.Add(new KeyValuePair<string, int>(k[first] + " | " + k[(first + 1) % 3] + " | " + k[(first + 2) % 3], s));
                    }
                }
                return list;
            }

            // the parts stand where the object stood that was split: the mesh is laid into the first part's place
            GameObject firstPart = MCPValueConverter.FindSceneObject(parts[0].ToString());
            if (firstPart == null) return MCPEnvelope.Error("No object " + parts[0] + " with a mesh", McpReason.NotFound, false);
            var want = new Dictionary<string, int>();
            foreach (KeyValuePair<string, int> k in Keys(src, firstPart.transform.localToWorldMatrix))
            {
                if (want.ContainsKey(k.Key)) return MCPEnvelope.Error("The mesh " + src.name + " holds a triangle twice: its parts cannot be told apart", McpReason.InvalidParams, false);
                want[k.Key] = k.Value;
            }
            List<Storage> storages = Storages();
            var seen = new HashSet<string>();
            var materialOf = new Dictionary<int, string>();
            int extra = 0, twice = 0, mixed = 0, noRow = 0, index = int.MinValue;
            Vector4 scale = Vector4.zero;
            bool oneMap = true;
            var names = new List<string>();
            foreach (JToken part in parts)
            {
                string partPath = part.ToString();
                GameObject go = MCPValueConverter.FindSceneObject(partPath);
                var mf = go != null ? go.GetComponent<MeshFilter>() : null;
                var mr = go != null ? go.GetComponent<MeshRenderer>() : null;
                if (mf == null || mr == null || mf.sharedMesh == null) return MCPEnvelope.Error("No object " + partPath + " with a mesh", McpReason.NotFound, false);
                names.Add(go.name);
                if (index == int.MinValue) { index = mr.lightmapIndex; scale = mr.lightmapScaleOffset; }
                else if (mr.lightmapIndex != index || (mr.lightmapScaleOffset - scale).magnitude > 1e-6f) oneMap = false;
                bool row = false;
                foreach (Storage st in storages)
                {
                    int i = st.renderers.IndexOf(mr);
                    if (i >= 0 && i < st.scales.Count && ((Vector4)st.scales[i] - mr.lightmapScaleOffset).magnitude < 1e-6f) row = true;
                }
                if (!row) noRow++;
                Material[] mats = mr.sharedMaterials;
                foreach (KeyValuePair<string, int> k in Keys(mf.sharedMesh, go.transform.localToWorldMatrix))
                {
                    if (!want.TryGetValue(k.Key, out int sub)) { extra++; continue; }
                    if (!seen.Add(k.Key)) { twice++; continue; }
                    string mat = k.Value < mats.Length && mats[k.Value] != null ? mats[k.Value].name : "-";
                    if (!materialOf.TryGetValue(sub, out string was)) materialOf[sub] = mat;
                    else if (was != mat) mixed++;
                }
            }
            int missing = want.Count - seen.Count;
            bool ok = missing == 0 && extra == 0 && twice == 0 && mixed == 0 && oneMap && noRow == 0 && index >= 0;
            return MCPJson.Ok(new JObject
            {
                ["ok"] = ok,
                ["triangles"] = want.Count,
                ["found"] = seen.Count,
                ["missing"] = missing,
                ["notTheSources"] = extra,
                ["twice"] = twice,
                ["onAnotherMaterial"] = mixed,
                ["lightmap"] = index,
                ["oneLightmapAndScale"] = oneMap,
                ["withoutStorageRow"] = noRow,
                ["text"] = (ok ? "PROOF OK: " : "PROOF FAILED: ") + want.Count + " triangles of the model's " + src.name + ", in " + string.Join(" + ", names) + ": "
                    + seen.Count + " found, " + missing + " missing, " + extra + " not the model's, " + twice + " twice, " + mixed + " on another material than their submesh's; lightmap "
                    + index + (oneMap ? ", one scale" : ", NOT one lightmap and scale") + ", objects without a row in Bakery's storage " + noRow,
            });
        }
    }
}
