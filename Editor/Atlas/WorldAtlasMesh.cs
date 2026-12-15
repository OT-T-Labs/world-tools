using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using OTTLabs.Editor.MCP;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;
using static OTTLabs.Editor.World.WorldAtlasManifest;

namespace OTTLabs.Editor.World
{
    // The meshes of the atlas: a mesh whose material slots are rows of the table carries the row in the vertex
    // colour's red and draws with one material. Green 255 says "stands still", blue how much the model itself keeps
    // the rain off a corner (0 = in the open), alpha the model's own shade.
    internal static partial class WorldAtlas
    {
        /// <summary>What a mesh on the atlas is made from.</summary>
        internal sealed class MeshJob
        {
            public Mesh source;
            /// <summary>The row of each slot; -1 in the split form for a slot that keeps its material.</summary>
            public int[] rows;
            /// <summary>Split form: the atlas material of each slot's row, 0 opaque, 1 cut-out, 2 cut-out seen from both sides.</summary>
            public int[] kinds;
            /// <summary>Split form: the decal pull of each slot.</summary>
            public float[] pulls;
            public bool split = true;
            /// <summary>Plain form: positions, normals and tangents go through this matrix.</summary>
            public Matrix4x4? toWorld;
            /// <summary>Plain form: the second uv set's x is the shelter. The split form always reads it.</summary>
            public bool shelter;
            /// <summary>Split form: a second uv set for a lightmap is unwrapped.</summary>
            public bool lightmapUv;
        }

        // The plain form: the vertices as they are, every slot in one submesh. For meshes whose rows share no vertex.
        private static void FillPlain(Mesh mesh, MeshJob job)
        {
            Mesh src = job.source;
            int n = src.vertexCount;
            var dry = new List<Vector2>();
            if (job.shelter) src.GetUVs(1, dry);
            bool hasDry = dry.Count == n;
            var colors = new Color32[n];
            for (int i = 0; i < n; i++) colors[i] = new Color32(0, 255, 0, 255);
            var tris = new List<int>();
            for (int sm = 0; sm < src.subMeshCount; sm++)
            {
                int[] t = src.GetTriangles(sm);
                foreach (int v in t) colors[v] = new Color32((byte)job.rows[sm], 255, hasDry ? (byte)Mathf.RoundToInt(Mathf.Clamp01(dry[v].x) * 255f) : (byte)0, 255);
                tris.AddRange(t);
            }
            var uv = new List<Vector2>();
            src.GetUVs(0, uv);
            Vector4[] tan = src.tangents;
            mesh.Clear();
            mesh.name = src.name;
            mesh.indexFormat = n > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16;
            if (job.toWorld.HasValue)
            {
                Matrix4x4 m = job.toWorld.Value;
                mesh.SetVertices(src.vertices.Select(v => m.MultiplyPoint3x4(v)).ToList());
                mesh.SetNormals(src.normals.Select(v => m.MultiplyVector(v).normalized).ToList());
                if (tan.Length == n) mesh.SetTangents(tan.Select(t => { Vector3 d = m.MultiplyVector(new Vector3(t.x, t.y, t.z)).normalized; return new Vector4(d.x, d.y, d.z, t.w); }).ToList());
            }
            else
            {
                mesh.SetVertices(src.vertices);
                mesh.SetNormals(src.normals);
                if (tan.Length == n) mesh.SetTangents(tan);
            }
            if (uv.Count == n) mesh.SetUVs(0, uv);
            mesh.colors32 = colors;
            // the wet layer reads a face frame from uv2 and uv3: zeros mean no frame, never other data
            var zero = new List<Vector4>(new Vector4[n]);
            mesh.SetUVs(2, zero);
            mesh.SetUVs(3, zero);
            mesh.SetTriangles(tris, 0, true);
            mesh.UploadMeshData(false);
        }

        // The split form. A vertex that two rows share is given to each of them: the row is a vertex's colour, and
        // across a triangle between two rows it would run through every row that lies between them in the table.
        // The slots of a kind become one submesh, in the order opaque, cut-out, two-sided cut-out; the slots that keep
        // their material follow. The second uv set's x is the shelter and becomes the colour's blue; a third uv
        // set's x is the model's own shade, the alpha is 1 - x, times the source colours' alpha where it has colours.
        // A slot's decal pull goes to uv3 z, with the picture's layer (the second uv's y) in uv3 w.
        private static void FillSplit(Mesh mesh, MeshJob job)
        {
            Mesh src = job.source;
            var map = new Dictionary<long, int>();
            var from = new List<int>();
            var rowOf = new List<int>();
            var pullOf = new List<float>();
            int Take(int v, int row, float pull = 0f)
            {
                long key = ((long)(row + 1) << 32) | (uint)v;
                if (!map.TryGetValue(key, out int i)) { i = from.Count; map[key] = i; from.Add(v); rowOf.Add(row); pullOf.Add(pull); }
                return i;
            }
            var onAtlas = new SortedDictionary<int, List<int>>();
            var others = new List<int[]>();
            for (int sm = 0; sm < src.subMeshCount; sm++)
            {
                int[] t = src.GetTriangles(sm);
                if (job.rows[sm] < 0)
                {
                    var o = new int[t.Length];
                    for (int i = 0; i < t.Length; i++) o[i] = Take(t[i], -1);
                    others.Add(o);
                    continue;
                }
                int kind = job.kinds != null ? job.kinds[sm] : 0;
                float pull = job.pulls != null ? job.pulls[sm] : 0f;
                if (!onAtlas.TryGetValue(kind, out List<int> list)) onAtlas[kind] = list = new List<int>();
                foreach (int v in t) list.Add(Take(v, job.rows[sm], pull));
            }
            int n = from.Count;
            var uvSrc = new List<Vector2>();
            src.GetUVs(0, uvSrc);
            var drySrc = new List<Vector2>();
            src.GetUVs(1, drySrc);
            bool hasDry = drySrc.Count == src.vertexCount;
            var shadeSrc = new List<Vector2>();
            src.GetUVs(2, shadeSrc);
            bool hasShade = shadeSrc.Count == src.vertexCount;
            Vector4[] tanSrc = src.tangents;
            Vector3[] vertSrc = src.vertices;
            Vector3[] normSrc = src.normals;
            Color32[] colSrc = src.colors32;
            bool hasCol = colSrc != null && colSrc.Length == src.vertexCount;
            bool hasTan = tanSrc.Length == src.vertexCount, hasUv = uvSrc.Count == src.vertexCount, hasNorm = normSrc.Length == src.vertexCount;
            var verts = new Vector3[n];
            var normals = new Vector3[n];
            var tan = new Vector4[n];
            var uv = new List<Vector2>(n);
            var colors = new Color32[n];
            for (int i = 0; i < n; i++)
            {
                int v = from[i];
                verts[i] = vertSrc[v];
                if (hasNorm) normals[i] = normSrc[v];
                if (hasTan) tan[i] = tanSrc[v];
                uv.Add(hasUv ? uvSrc[v] : Vector2.zero);
                int alpha = hasShade ? Mathf.RoundToInt((1f - Mathf.Clamp01(shadeSrc[v].x)) * 255f) : 255;
                if (hasCol) alpha = alpha * colSrc[v].a / 255;
                colors[i] = new Color32((byte)Mathf.Max(rowOf[i], 0), 255, hasDry ? (byte)Mathf.RoundToInt(Mathf.Clamp01(drySrc[v].x) * 255f) : (byte)0, (byte)alpha);
            }
            mesh.Clear();
            mesh.name = src.name;
            mesh.indexFormat = n > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16;
            mesh.SetVertices(verts);
            if (hasNorm) mesh.SetNormals(normals);
            if (hasTan) mesh.SetTangents(tan);
            if (hasUv) mesh.SetUVs(0, uv);
            mesh.colors32 = colors;
            var zero = new List<Vector4>(new Vector4[n]);
            mesh.SetUVs(2, zero);
            var decal = new List<Vector4>(n);
            for (int i = 0; i < n; i++)
                decal.Add(pullOf[i] > 0f && hasDry ? new Vector4(0f, 0f, pullOf[i], drySrc[from[i]].y) : Vector4.zero);
            mesh.SetUVs(3, decal);
            int kinds = Mathf.Max(onAtlas.Count, 1);
            mesh.subMeshCount = kinds + others.Count;
            if (onAtlas.Count == 0) mesh.SetTriangles(new List<int>(), 0, true);
            int at = 0;
            foreach (var kv in onAtlas) mesh.SetTriangles(kv.Value, at++, true);
            for (int i = 0; i < others.Count; i++) mesh.SetTriangles(others[i], kinds + i, true);
            // the skin's uv lets loose pieces share a chart: a lightmap needs a second set of its own
            if (job.lightmapUv)
            {
                UnwrapParam.SetDefaults(out UnwrapParam unwrap);
                unwrap.packMargin = 0.02f;
                Unwrapping.GenerateSecondaryUVSet(mesh, unwrap);
            }
            mesh.RecalculateBounds();
            mesh.UploadMeshData(false);
        }

        private static void Fill(Mesh mesh, MeshJob job)
        {
            if (job.split) FillSplit(mesh, job); else FillPlain(mesh, job);
        }

        private static string CheckJob(MeshJob job)
        {
            if (job.source == null) return "No source mesh";
            int slots = job.source.subMeshCount;
            if (job.rows == null || job.rows.Length != slots) return "rows needs one number a submesh of the source (" + slots + ")";
            if (job.kinds != null && job.kinds.Length != slots) return "kinds needs one number a submesh of the source (" + slots + ")";
            if (job.pulls != null && job.pulls.Length != slots) return "pulls needs one number a submesh of the source (" + slots + ")";
            for (int i = 0; i < slots; i++)
            {
                if (job.rows[i] > 255 || job.rows[i] < -1) return "Row " + job.rows[i] + ": a mesh carries a row in a byte";
                if (job.rows[i] < 0 && !job.split) return "The plain form puts every slot on the atlas: no row may be -1";
            }
            return null;
        }

        /// <summary>
        /// Writes the mesh of a job to an asset path, in place when the asset exists. When the asset holds the same
        /// data already it is not touched. Answers what was there: "none", "the same" or "differs: what".
        /// </summary>
        public static Mesh PutMesh(MeshJob job, string path, bool write, out string existingState)
        {
            var existing = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (existing == null)
            {
                existingState = "none";
                var made = new Mesh();
                Fill(made, job);
                if (!write) { Object.DestroyImmediate(made); return null; }
                AssetDatabase.CreateAsset(made, path);
                AssetDatabase.SaveAssetIfDirty(made);
                return made;
            }
            // an asset marked not readable for the build is read by the editor all the same
            var trial = new Mesh();
            try
            {
                Fill(trial, job);
                string difference = WorldToolsCompare.Meshes(trial, existing);
                existingState = difference == null ? "the same" : "differs: " + difference;
            }
            finally
            {
                Object.DestroyImmediate(trial);
            }
            if (!write || existingState == "the same") return existing;
            Fill(existing, job);
            EditorUtility.SetDirty(existing);
            AssetDatabase.SaveAssetIfDirty(existing);
            return existing;
        }

        // "source": an instance id, or an asset path with "#name" for a mesh inside a model file
        private static Mesh SourceMesh(JToken token, out string error)
        {
            error = null;
            if (token == null) { error = "source is required: an asset path (\"Assets/Models/Stand.fbx#Roof\") or a mesh's instance id"; return null; }
            if (token.Type == JTokenType.Integer)
            {
                var byId = EditorUtility.InstanceIDToObject(token.Value<int>()) as Mesh;
                if (byId == null) error = "No mesh has the instance id " + token;
                return byId;
            }
            string text = token.ToString();
            int hash = text.LastIndexOf('#');
            string path = hash < 0 ? text : text.Substring(0, hash);
            string name = hash < 0 ? null : text.Substring(hash + 1);
            Mesh[] meshes = AssetDatabase.LoadAllAssetsAtPath(path).OfType<Mesh>().ToArray();
            if (meshes.Length == 0) { error = "No mesh in " + path; return null; }
            if (name == null)
            {
                if (meshes.Length > 1) error = path + " holds " + meshes.Length + " meshes, name one after #: " + string.Join(", ", meshes.Take(12).Select(m => m.name));
                return meshes.Length == 1 ? meshes[0] : null;
            }
            Mesh named = meshes.FirstOrDefault(m => m.name == name);
            if (named == null) error = "No mesh '" + name + "' in " + path + "; there are: " + string.Join(", ", meshes.Take(12).Select(m => m.name));
            return named;
        }

        // world/atlas_mesh
        public static string MeshEndpoint(JObject p)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return MCPEnvelope.Error("Stop play mode first", McpReason.InvalidParams, false);
            var job = new MeshJob { source = SourceMesh(p["source"], out string sourceError) };
            if (job.source == null) return MCPEnvelope.Error(sourceError, McpReason.NotFound, false);
            string path = p["path"]?.ToString();
            if (string.IsNullOrEmpty(path) || !path.StartsWith("Assets/", StringComparison.Ordinal) || !path.EndsWith(".asset", StringComparison.Ordinal))
                return MCPEnvelope.Error("path is required: the .asset under Assets to write", McpReason.InvalidParams, false);
            string form = p["form"]?.ToString() ?? "split";
            if (form != "split" && form != "plain") return MCPEnvelope.Error("form is \"split\" or \"plain\"", McpReason.InvalidParams, false);
            job.split = form == "split";
            try
            {
                job.rows = (p["rows"] as JArray)?.Select(t => t.Value<int>()).ToArray();
                job.kinds = (p["kinds"] as JArray)?.Select(t => t.Value<int>()).ToArray();
                job.pulls = (p["pulls"] as JArray)?.Select(t => t.Value<float>()).ToArray();
                if (p["toWorld"] is JArray matrix)
                {
                    if (matrix.Count != 16) return MCPEnvelope.Error("toWorld is 16 numbers, row by row", McpReason.InvalidParams, false);
                    var m = new Matrix4x4();
                    for (int i = 0; i < 16; i++) m[i / 4, i % 4] = matrix[i].Value<float>();
                    job.toWorld = m;
                }
            }
            catch (Exception e) when (e is FormatException || e is InvalidCastException || e is OverflowException)
            {
                return MCPEnvelope.Error("rows, kinds, pulls and toWorld are arrays of numbers", McpReason.InvalidParams, false);
            }
            job.shelter = p["shelter"]?.Value<bool>() ?? false;
            job.lightmapUv = p["lightmapUv"]?.Value<bool>() ?? false;
            if (!job.split && (job.kinds != null || job.pulls != null || job.lightmapUv))
                return MCPEnvelope.Error("kinds, pulls and lightmapUv belong to the split form", McpReason.InvalidParams, false);
            if (job.split && job.toWorld.HasValue) return MCPEnvelope.Error("toWorld belongs to the plain form", McpReason.InvalidParams, false);
            string fault = CheckJob(job);
            if (fault != null) return MCPEnvelope.Error(fault, McpReason.InvalidParams, false);

            bool write = p["write"]?.Value<bool>() ?? true;
            if (write)
            {
                string folderError = OTTLabsMCPEditorUtil.EnsureFolder(Path.GetDirectoryName(path).Replace('\\', '/'));
                if (folderError != null) return MCPEnvelope.Error(folderError, McpReason.InvalidParams, false);
            }
            Mesh mesh = PutMesh(job, path, write, out string existing);
            var report = new JObject { ["written"] = write && existing != "the same", ["path"] = path, ["existing"] = existing };
            if (mesh != null)
            {
                report["vertices"] = mesh.vertexCount;
                report["submeshes"] = mesh.subMeshCount;
                report["sourceVertices"] = job.source.vertexCount;
            }
            return MCPJson.Ok(report);
        }

        // ------------------------------------------------------------------ apply

        private static string PathOf(Transform t)
        {
            var parts = new List<string>();
            for (; t != null; t = t.parent) parts.Add(t.name);
            parts.Reverse();
            return string.Join("/", parts);
        }

        /// <summary>
        /// Puts the atlas on the scene: under the surface roots a slot whose material a row names in "greybox" takes
        /// the row's own material; under the mesh roots every mesh becomes an atlas mesh in the plain form, each slot
        /// the row that names its material in "props", and draws with the opaque wet atlas material.
        /// </summary>
        public static string Apply(WorldAtlasSettings s, bool write)
        {
            string fault = Check(s);
            if (fault != null) return MCPEnvelope.Error(fault, McpReason.InvalidParams, false);
            Spec spec = Load(s, out string manifestError);
            if (spec == null) return MCPEnvelope.Error(manifestError, McpReason.NotFound, false);
            var replaces = new Dictionary<string, Material>();
            var rowOfSlot = new Dictionary<string, int>();
            foreach (RowDef r in spec.rows)
            {
                var own = AssetDatabase.LoadAssetAtPath<Material>(RowMaterialPath(s, r.id));
                foreach (string name in r.greybox ?? new string[0]) if (own != null) replaces[name] = own;
                foreach (string name in r.props ?? new string[0]) rowOfSlot[name] = r.row;
            }
            var atlas = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath(s, 0, false));
            var dryAtlas = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath(s, 0, true));
            if (atlas == null) return MCPEnvelope.Error("No atlas material at " + MaterialPath(s, 0, false) + ": world/atlas_build first", McpReason.NotFound, false);
            bool hasMeshRoots = (s.meshRoots ?? new string[0]).Length > 0;
            int fallbackRow = -1;
            if (hasMeshRoots)
            {
                if (string.IsNullOrEmpty(s.meshFolder) || !s.meshFolder.StartsWith("Assets/", StringComparison.Ordinal))
                    return MCPEnvelope.Error("The atlas settings name no meshFolder under Assets", McpReason.InvalidParams, false);
                if (!string.IsNullOrEmpty(s.fallbackSlot) && !rowOfSlot.TryGetValue(s.fallbackSlot, out fallbackRow))
                    return MCPEnvelope.Error("No row names the fallback slot '" + s.fallbackSlot + "' in \"props\"", McpReason.InvalidParams, false);
            }

            var missingRoots = new JArray();
            int slots = 0, kept = 0;
            var keptNames = new SortedSet<string>();
            var scenes = new HashSet<UnityEngine.SceneManagement.Scene>();
            foreach (string rootPath in s.surfaceRoots ?? new string[0])
            {
                GameObject root = MCPValueConverter.FindSceneObject(rootPath);
                if (root == null) { missingRoots.Add(rootPath); continue; }
                foreach (MeshRenderer r in root.GetComponentsInChildren<MeshRenderer>(true))
                {
                    Material[] ms = r.sharedMaterials;
                    bool change = false;
                    for (int i = 0; i < ms.Length; i++)
                    {
                        if (ms[i] == null) continue;
                        if (replaces.TryGetValue(ms[i].name, out Material m)) { ms[i] = m; slots++; change = true; }
                        else { kept++; keptNames.Add(ms[i].name); }
                    }
                    if (!change || !write) continue;
                    Undo.RecordObject(r, "Atlas surfaces");
                    r.sharedMaterials = ms;
                    EditorUtility.SetDirty(r);
                    scenes.Add(r.gameObject.scene);
                }
            }

            int meshes = 0, onAtlas = 0, withoutRow = 0;
            var noRow = new JArray();
            if (hasMeshRoots && write)
            {
                string folderError = OTTLabsMCPEditorUtil.EnsureFolder(s.meshFolder);
                if (folderError != null) return MCPEnvelope.Error(folderError, McpReason.InvalidParams, false);
            }
            foreach (string rootPath in s.meshRoots ?? new string[0])
            {
                GameObject root = MCPValueConverter.FindSceneObject(rootPath);
                if (root == null) { missingRoots.Add(rootPath); continue; }
                foreach (MeshFilter mf in root.GetComponentsInChildren<MeshFilter>(true))
                {
                    var r = mf.GetComponent<MeshRenderer>();
                    if (r == null || mf.sharedMesh == null) continue;
                    Material[] ms = r.sharedMaterials;
                    // a mesh on the atlas has lost its slots: its rows cannot be read again
                    if (ms.Length == 1 && (ms[0] == atlas || (dryAtlas != null && ms[0] == dryAtlas))) { onAtlas++; continue; }
                    var rows = new int[ms.Length];
                    bool ok = true;
                    for (int i = 0; i < ms.Length; i++)
                    {
                        if (ms[i] != null && rowOfSlot.TryGetValue(ms[i].name, out int row)) { rows[i] = row; continue; }
                        rows[i] = fallbackRow;
                        if (fallbackRow < 0) ok = false;
                    }
                    if (!ok || rows.Length != mf.sharedMesh.subMeshCount)
                    {
                        withoutRow++;
                        if (noRow.Count < 20) noRow.Add(PathOf(mf.transform));
                        continue;
                    }
                    meshes++;
                    if (!write) continue;
                    var job = new MeshJob { source = mf.sharedMesh, rows = rows, split = false };
                    Mesh mesh = PutMesh(job, s.meshFolder + "/" + mf.name + ".asset", true, out _);
                    Undo.RecordObject(mf, "Atlas mesh");
                    Undo.RecordObject(r, "Atlas mesh");
                    mf.sharedMesh = mesh;
                    r.sharedMaterials = new[] { atlas };
                    EditorUtility.SetDirty(mf);
                    EditorUtility.SetDirty(r);
                    scenes.Add(r.gameObject.scene);
                }
            }
            foreach (var scene in scenes) EditorSceneManager.MarkSceneDirty(scene);
            return MCPJson.Ok(new JObject
            {
                ["written"] = write,
                ["sceneChanged"] = scenes.Count > 0,
                ["slotsOnRowMaterials"] = slots,
                ["slotsKept"] = kept,
                ["keptMaterials"] = new JArray(keptNames),
                ["meshesToTheAtlas"] = meshes,
                ["meshesOnTheAtlasAlready"] = onAtlas,
                ["meshesWithASlotWithoutARow"] = withoutRow,
                ["withoutARow"] = noRow,
                ["rootsNotFound"] = missingRoots,
            });
        }
    }
}
