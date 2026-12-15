using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Newtonsoft.Json.Linq;
using OTTLabs.Editor.MCP;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace OTTLabs.Editor.World
{
    // What a bake becomes in the project: mesh assets in the tool's folder, and the comparison of a bake with what is
    // applied.
    internal static partial class WorldVertexAO
    {
        private static string Slug(string s)
        {
            var sb = new StringBuilder();
            foreach (char c in s) sb.Append(char.IsLetterOrDigit(c) || c == ' ' || c == '_' || c == '-' ? c : '_');
            return sb.ToString().Trim();
        }

        private static string Hash(string s)
        {
            unchecked
            {
                ulong h = 1469598103934665603UL;
                foreach (char c in s) { h ^= c; h *= 1099511628211UL; }
                return (h & 0xFFFFFFFFUL).ToString("x8", CI);
            }
        }

        // a renderer's own asset (the copy of a model placed once, the colour stream of a placement) and the mesh the
        // placements of one source share
        private static string OwnPath(Run run, MeshRenderer r) { return run.folder + "/" + Slug(r.name) + " " + Hash(Gid(r)) + ".asset"; }
        private static string SharedPath(Run run, Mesh source) { return run.folder + "/" + Slug(source.name) + " " + Hash(Gid(source)) + " shared.asset"; }

        private static Mesh SaveMesh(Mesh mesh, string path)
        {
            if (AssetDatabase.LoadAssetAtPath<Mesh>(path) != null) AssetDatabase.DeleteAsset(path);
            AssetDatabase.CreateAsset(mesh, path);
            return mesh;
        }

        // the refined geometry of a group with the source's own colours: the mesh its placements share
        private static Mesh BuildShared(Job head)
        {
            var own = head.ao;
            head.ao = Enumerable.Repeat(1f, head.pos.Count).ToList();
            Mesh mesh = BuildCopy(head, out _, out _);
            head.ao = own;
            mesh.name = head.src.name + " AO shared";
            return mesh;
        }

        private static bool Refined(Job head)
        {
            return head.pos.Count != head.startVerts || head.tris.Sum(t => t.Count) / 3 != head.startTris;
        }

        private static Mesh BuildStream(Job j, Color32[] colours)
        {
            var stream = new Mesh { name = j.r.name + " AO stream" };
            stream.SetVertexBufferParams(colours.Length, new VertexAttributeDescriptor(VertexAttribute.Color, VertexAttributeFormat.UNorm8, 4));
            stream.SetVertexBufferData(colours, 0, 0, colours.Length);
            stream.UploadMeshData(false);
            return stream;
        }

        // The baked jobs into the scene. A model placed once: its copy. A model placed more than once: the mesh its
        // placements share (the source itself where nothing was split) and a colour stream a placement.
        private static JObject WriteShared(Run run, List<Job> jobs, RecList records, out double meanSum, out float darkest)
        {
            meanSum = 0;
            darkest = 1f;
            int copies = 0, streams = 0, shared = 0, onSource = 0;
            long streamBytes = 0;
            string folderError = OTTLabsMCPEditorUtil.EnsureFolder(run.folder);
            if (folderError != null) throw new InvalidOperationException(folderError);
            var written = new List<Mesh>();
            foreach (var group in jobs.GroupBy(j => j.pos))
            {
                var g = group.ToList();
                if (g.Count == 1)
                {
                    Job j = g[0];
                    var filter = j.r.GetComponent<MeshFilter>();
                    Mesh copy = SaveMesh(BuildCopy(j, out float mean, out float min), OwnPath(run, j.r));
                    written.Add(copy);
                    meanSum += mean;
                    darkest = Mathf.Min(darkest, min);
                    records.recs.Add(new Rec { path = PathOf(j.r.transform), id = Gid(j.r), mesh = Gid(j.src), ao = AssetDatabase.GetAssetPath(copy), stream = "" });
                    Undo.RecordObject(filter, "Vertex AO");
                    filter.sharedMesh = copy;
                    EditorUtility.SetDirty(filter);
                    copies++;
                    continue;
                }
                Job head = g[0];
                Mesh baseMesh = head.src;
                string basePath = "";
                if (Refined(head))
                {
                    basePath = SharedPath(run, head.src);
                    baseMesh = SaveMesh(BuildShared(head), basePath);
                    written.Add(baseMesh);
                    shared++;
                }
                else onSource++;
                foreach (Job j in g)
                {
                    Color32[] colours = AOColours(j, out float mean, out float min);
                    meanSum += mean;
                    darkest = Mathf.Min(darkest, min);
                    string path = OwnPath(run, j.r);
                    Mesh stream = SaveMesh(BuildStream(j, colours), path);
                    written.Add(stream);
                    streamBytes += 4L * colours.Length;
                    var filter = j.r.GetComponent<MeshFilter>();
                    records.recs.Add(new Rec { path = PathOf(j.r.transform), id = Gid(j.r), mesh = Gid(j.src), ao = basePath, stream = path });
                    Undo.RecordObject(filter, "Vertex AO");
                    Undo.RecordObject(j.r, "Vertex AO");
                    filter.sharedMesh = baseMesh;
                    j.r.additionalVertexStreams = stream;
                    EditorUtility.SetDirty(filter);
                    EditorUtility.SetDirty(j.r);
                    streams++;
                }
            }
            foreach (Mesh mesh in written) AssetDatabase.SaveAssetIfDirty(mesh);
            return new JObject
            {
                ["copies"] = copies, ["streams"] = streams, ["streamMegabytes"] = Math.Round(streamBytes / 1048576.0, 1),
                ["sharedMeshes"] = shared, ["placementsOnTheirSource"] = onSource,
            };
        }

        // ------------------------------------------------------------------ a bake against what is applied

        private sealed class Tally
        {
            public int same, differ, missing, unreadable;
            public JObject Json() => new JObject { ["same"] = same, ["differ"] = differ, ["missing"] = missing, ["unreadable"] = unreadable };
        }

        private static bool SameColours(List<Color32> a, Color32[] b)
        {
            if (a.Count != b.Length) return false;
            for (int i = 0; i < b.Length; i++)
                if (a[i].r != b[i].r || a[i].g != b[i].g || a[i].b != b[i].b || a[i].a != b[i].a) return false;
            return true;
        }

        // null when two meshes hold the same data, else what differs first (an asset's name is its file's: not compared)
        private static string MeshDifference(Mesh a, Mesh b)
        {
            if (a.vertexCount != b.vertexCount) return "vertex count " + a.vertexCount + " / " + b.vertexCount;
            if (a.subMeshCount != b.subMeshCount) return "submeshes";
            if (a.indexFormat != b.indexFormat) return "index format";
            for (int s = 0; s < a.subMeshCount; s++)
                if (!a.GetTriangles(s).SequenceEqual(b.GetTriangles(s))) return "triangles of submesh " + s;
            var va = new List<Vector3>();
            var vb = new List<Vector3>();
            a.GetVertices(va); b.GetVertices(vb);
            if (!va.SequenceEqual(vb)) return "positions";
            a.GetNormals(va); b.GetNormals(vb);
            if (!va.SequenceEqual(vb)) return "normals";
            var ta = new List<Vector4>();
            var tb = new List<Vector4>();
            a.GetTangents(ta); b.GetTangents(tb);
            if (!ta.SequenceEqual(tb)) return "tangents";
            var ca = new List<Color32>();
            var cb = new List<Color32>();
            a.GetColors(ca); b.GetColors(cb);
            if (!SameColours(ca, cb.ToArray())) return "colours";
            for (int c = 0; c < 8; c++)
            {
                var attribute = (VertexAttribute)((int)VertexAttribute.TexCoord0 + c);
                if (a.HasVertexAttribute(attribute) != b.HasVertexAttribute(attribute)) return "uv" + c + " present";
                if (!a.HasVertexAttribute(attribute)) continue;
                if (a.GetVertexAttributeDimension(attribute) != b.GetVertexAttributeDimension(attribute)) return "uv" + c + " dimension";
                a.GetUVs(c, ta); b.GetUVs(c, tb);
                if (!ta.SequenceEqual(tb)) return "uv" + c;
            }
            if (!a.bounds.center.Equals(b.bounds.center) || !a.bounds.extents.Equals(b.bounds.extents)) return "bounds";
            return null;
        }

        private static void CompareMesh(Mesh built, string path, Tally tally, JArray examples)
        {
            var existing = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            try
            {
                if (existing == null) { tally.missing++; Example(examples, path, "no such asset"); return; }
                if (!existing.isReadable) { tally.unreadable++; return; }
                string difference = MeshDifference(built, existing);
                if (difference == null) tally.same++;
                else { tally.differ++; Example(examples, path, difference); }
            }
            finally
            {
                Object.DestroyImmediate(built);
            }
        }

        private static void Example(JArray examples, string path, string what)
        {
            if (examples.Count < 20) examples.Add(new JObject { ["path"] = path, ["what"] = what });
        }

        // How a bake differs from the applied one: every mesh it would write against the asset at its path, every
        // record against the recorded one, the numbers of the bake against the recorded numbers.
        private static JObject Compare(Run run, List<Job> jobs, RecList applied, Params p)
        {
            var copies = new Tally();
            var shared = new Tally();
            var streams = new Tally();
            var records = new Tally();
            var examples = new JArray();
            var byId = new Dictionary<string, Rec>();
            foreach (Rec rec in applied.recs) byId[rec.id] = rec;
            var expected = new HashSet<string>();

            void CheckRecord(Job j, string ao, string stream)
            {
                string id = Gid(j.r);
                expected.Add(id);
                if (!byId.TryGetValue(id, out Rec rec)) { records.missing++; Example(examples, PathOf(j.r.transform), "no record"); return; }
                bool same = rec.path == PathOf(j.r.transform) && rec.mesh == Gid(j.src) && (rec.ao ?? "") == ao && (rec.stream ?? "") == stream;
                if (same) records.same++;
                else { records.differ++; Example(examples, rec.path, "record"); }
            }

            foreach (var group in jobs.GroupBy(j => j.pos))
            {
                var g = group.ToList();
                if (g.Count == 1)
                {
                    string path = OwnPath(run, g[0].r);
                    CompareMesh(BuildCopy(g[0], out _, out _), path, copies, examples);
                    CheckRecord(g[0], path, "");
                    continue;
                }
                Job head = g[0];
                string basePath = "";
                if (Refined(head))
                {
                    basePath = SharedPath(run, head.src);
                    CompareMesh(BuildShared(head), basePath, shared, examples);
                }
                foreach (Job j in g)
                {
                    string path = OwnPath(run, j.r);
                    Color32[] colours = AOColours(j, out _, out _);
                    var existing = AssetDatabase.LoadAssetAtPath<Mesh>(path);
                    if (existing == null) { streams.missing++; Example(examples, path, "no such asset"); }
                    else if (!existing.isReadable) streams.unreadable++;
                    else
                    {
                        var stored = new List<Color32>();
                        existing.GetColors(stored);
                        if (SameColours(stored, colours)) streams.same++;
                        else { streams.differ++; Example(examples, path, stored.Count != colours.Length ? "vertex count " + colours.Length + " / " + stored.Count : "colours"); }
                    }
                    CheckRecord(j, basePath, path);
                }
            }

            int extra = applied.recs.Count(rec => !expected.Contains(rec.id));
            Params was = applied.p ?? new Params();
            string filter = p.filter;
            bool sameNumbers;
            try
            {
                p.filter = was.filter;
                sameNumbers = JsonUtility.ToJson(p) == JsonUtility.ToJson(was);
            }
            finally { p.filter = filter; }

            bool identical = copies.differ + copies.missing + shared.differ + shared.missing + streams.differ + streams.missing +
                             records.differ + records.missing + extra == 0 && sameNumbers &&
                             copies.unreadable + shared.unreadable + streams.unreadable == 0;
            return new JObject
            {
                ["identical"] = identical,
                ["copies"] = copies.Json(),
                ["sharedMeshes"] = shared.Json(),
                ["streams"] = streams.Json(),
                ["records"] = records.Json(),
                ["recordsWithoutATarget"] = extra,
                ["sameNumbers"] = sameNumbers,
                ["examples"] = examples,
            };
        }

        // ------------------------------------------------------------------ streams and assets

        // takes the tool's colour stream off a renderer (another tool's stays); true when there was one
        private static bool ClearStream(Run run, MeshRenderer r)
        {
            if (r == null || r.additionalVertexStreams == null || !IsAOMesh(run, r.additionalVertexStreams)) return false;
            Undo.RecordObject(r, "Vertex AO revert");
            r.additionalVertexStreams = null;
            EditorUtility.SetDirty(r);
            if (PrefabUtility.IsPartOfPrefabInstance(r))
                PrefabUtility.RevertPropertyOverride(new SerializedObject(r).FindProperty("m_AdditionalVertexStreams"), InteractionMode.AutomatedAction);
            return true;
        }

        // deletes the meshes of the records in `all` that no record in `keep` uses any more (a shared mesh stays while
        // one placement keeps it); only inside the tool's folder
        private static int PruneAssets(Run run, List<Rec> all, List<Rec> keep)
        {
            var still = new HashSet<string>(keep.SelectMany(k => new[] { k.ao, k.stream }).Where(p => !string.IsNullOrEmpty(p)));
            var kept = new HashSet<Rec>(keep);
            var gone = new HashSet<string>();
            foreach (Rec rec in all)
            {
                if (kept.Contains(rec)) continue;
                foreach (string p in new[] { rec.ao, rec.stream })
                    if (!string.IsNullOrEmpty(p) && p.StartsWith(run.folder + "/", StringComparison.Ordinal) && !still.Contains(p)) gone.Add(p);
            }
            int n = 0;
            foreach (string p in gone) if (AssetDatabase.LoadAssetAtPath<Mesh>(p) != null && AssetDatabase.DeleteAsset(p)) n++;
            return n;
        }

        // one record with its AO (its copy or shared mesh, and its stream) or on its source alone
        private static bool SwapOne(Rec rec, MeshRenderer r, MeshFilter filter, bool ao)
        {
            var source = FromGid(rec.mesh) as Mesh;
            Mesh target = ao ? (string.IsNullOrEmpty(rec.ao) ? source : AssetDatabase.LoadAssetAtPath<Mesh>(rec.ao)) : source;
            Mesh stream = ao && !string.IsNullOrEmpty(rec.stream) ? AssetDatabase.LoadAssetAtPath<Mesh>(rec.stream) : null;
            if (target == null || (filter.sharedMesh == target && r.additionalVertexStreams == stream)) return false;
            filter.sharedMesh = target;
            r.additionalVertexStreams = stream;
            return true;
        }

        // the colours a renderer draws with: its stream's where it has one of the mesh's vertex count, else the mesh's
        private static List<Color32> ColoursDrawn(MeshRenderer r, Mesh m)
        {
            var colours = new List<Color32>();
            Mesh stream = r != null ? r.additionalVertexStreams : null;
            if (stream != null && stream.vertexCount == m.vertexCount) stream.GetColors(colours);
            else m.GetColors(colours);
            return colours;
        }
    }
}
