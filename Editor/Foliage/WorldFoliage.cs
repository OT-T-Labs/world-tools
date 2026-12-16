using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Newtonsoft.Json.Linq;
using OTTLabs.Editor.MCP;
using OTTLabs.WorldTools;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace OTTLabs.Editor.World
{
    /// <summary>
    /// A world's growth in its scene: one renderer an area, one material. A model file holds uv1 as two numbers and
    /// the foliage shader reads four (sway in metres, phase, probe anchor, solid part); a missing fourth reads as 1,
    /// which draws every leaf as a solid quad. So the meshes are made here from the model's: in world space, uv1 as
    /// four numbers, the box wider than the vertices by what the wind moves them, and without the plants that
    /// nothing holds (a wall behind what grows on one, ground under what stands).
    /// </summary>
    internal static class WorldFoliage
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        private sealed class Area
        {
            public readonly List<Vector3> positions = new List<Vector3>();
            public readonly List<Vector3> normals = new List<Vector3>();
            public readonly List<Vector4> tangents = new List<Vector4>();
            public readonly List<Vector2> uv = new List<Vector2>();
            public readonly List<Vector4> sway = new List<Vector4>();
            public readonly List<int> triangles = new List<int>();
            public int noWall, noGround;
        }

        private static string Check(WorldFoliageSettings s)
        {
            if (s.model == null) return "The settings name no model (model)";
            if (s.material == null || s.material.shader == null) return "The settings name no material with a shader (material)";
            if (string.IsNullOrEmpty(s.root)) return "The settings name no scene object for the areas (root)";
            if (string.IsNullOrEmpty(s.meshFolder) || !s.meshFolder.Replace('\\', '/').StartsWith("Assets/", StringComparison.Ordinal))
                return "The settings name no folder under Assets for the meshes (meshFolder)";
            return null;
        }

        private static Transform Root(string path, bool make)
        {
            string[] parts = path.Split('/');
            GameObject top = SceneManager.GetActiveScene().GetRootGameObjects().FirstOrDefault(g => g.name == parts[0]);
            if (top == null)
            {
                if (!make) return null;
                top = new GameObject(parts[0]);
            }
            Transform t = top.transform;
            for (int i = 1; i < parts.Length; i++)
            {
                Transform child = t.Find(parts[i]);
                if (child == null)
                {
                    if (!make) return null;
                    child = new GameObject(parts[i]).transform;
                    child.SetParent(t, false);
                }
                t = child;
            }
            return t;
        }

        // One area's mesh in world space: uv1 as four numbers, and the triangles of a plant that nothing holds left
        // out. A plant is judged once, by its root and kind.
        private static Area Fit(Mesh src, Matrix4x4 toWorld, WorldFoliageSettings s, out string error)
        {
            error = null;
            Vector3[] pos = src.vertices;
            Vector3[] nrm = src.normals;
            Vector4[] tan = src.tangents;
            var uv0 = new List<Vector2>(); src.GetUVs(0, uv0);
            var sway = new List<Vector2>(); src.GetUVs(1, sway);
            var rootXZ = new List<Vector2>(); src.GetUVs(2, rootXZ);
            var tag = new List<Vector2>(); src.GetUVs(3, tag);
            if (nrm.Length != pos.Length || tan.Length != pos.Length || uv0.Count != pos.Length || sway.Count != pos.Length || rootXZ.Count != pos.Length || tag.Count != pos.Length)
            {
                error = src.name + ": normals, tangents and the four uv layers (leaf sheet, sway and phase, root x and z, root y and kind) are not all there";
                return null;
            }
            int solid = Mathf.Max(1, s.solidFrom);
            var wall = new HashSet<int>(s.wallKinds ?? new int[0]);
            var ground = new HashSet<int>(s.groundKinds ?? new int[0]);
            int layers = s.solidLayers;
            int[] tri = src.triangles;
            var map = new int[pos.Length];
            for (int i = 0; i < map.Length; i++) map[i] = -1;
            var area = new Area();
            var verdict = new Dictionary<Vector4, bool>();
            for (int t = 0; t < tri.Length; t += 3)
            {
                int a = tri[t];
                int kind = Mathf.RoundToInt(tag[a].y) % solid;
                bool onWall = wall.Contains(kind);
                if (onWall || ground.Contains(kind))
                {
                    var rootPoint = new Vector3(rootXZ[a].x, tag[a].x, rootXZ[a].y);
                    var key = new Vector4(rootPoint.x, rootPoint.y, rootPoint.z, kind);
                    if (!verdict.TryGetValue(key, out bool held))
                    {
                        held = onWall
                            ? Physics.CheckSphere(rootPoint, s.wallReach, layers, QueryTriggerInteraction.Ignore)
                            : Physics.Raycast(rootPoint + Vector3.up * s.groundAbove, Vector3.down, s.groundAbove + s.groundBelow, layers, QueryTriggerInteraction.Ignore);
                        verdict[key] = held;
                    }
                    if (!held)
                    {
                        if (onWall) area.noWall++; else area.noGround++;
                        continue;
                    }
                }
                for (int k = 0; k < 3; k++)
                {
                    int v = tri[t + k];
                    if (map[v] < 0)
                    {
                        map[v] = area.positions.Count;
                        area.positions.Add(toWorld.MultiplyPoint3x4(pos[v]));
                        area.normals.Add(toWorld.MultiplyVector(nrm[v]).normalized);
                        Vector3 tg = toWorld.MultiplyVector(new Vector3(tan[v].x, tan[v].y, tan[v].z)).normalized;
                        area.tangents.Add(new Vector4(tg.x, tg.y, tg.z, tan[v].w));
                        area.uv.Add(uv0[v]);
                        area.sway.Add(new Vector4(sway[v].x, sway[v].y, 0f, Mathf.RoundToInt(tag[v].y) >= solid ? 1f : 0f));
                    }
                    area.triangles.Add(map[v]);
                }
            }
            return area;
        }

        // A mesh is filled through its own calls, so that what is drawn is what is stored.
        private static void Fill(Mesh mesh, Area area, float pad)
        {
            mesh.Clear();
            mesh.indexFormat = area.positions.Count > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16;
            mesh.SetVertices(area.positions);
            mesh.SetNormals(area.normals);
            mesh.SetTangents(area.tangents);
            mesh.SetUVs(0, area.uv);
            mesh.SetUVs(1, area.sway);
            mesh.SetTriangles(area.triangles, 0, true);
            Bounds b = mesh.bounds;
            b.Expand(pad * 2f);
            mesh.bounds = b;
            mesh.UploadMeshData(false);
        }

        // world/foliage_build
        public static string Build(WorldFoliageSettings s, bool write)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return MCPEnvelope.Error("Not in play mode", McpReason.InvalidParams, false);
            string error = Check(s);
            if (error != null) return MCPEnvelope.Error(error, McpReason.InvalidParams, false);
            string folder = s.meshFolder.Replace('\\', '/').TrimEnd('/');
            if (write)
            {
                error = OTTLabsMCPEditorUtil.EnsureFolder(folder);
                if (error != null) return MCPEnvelope.Error(error, McpReason.InvalidParams, false);
            }
            Physics.SyncTransforms();
            Transform root = Root(s.root, write);
            bool sceneChanged = false;
            if (root != null && write && (root.position != Vector3.zero || root.rotation != Quaternion.identity || root.lossyScale != Vector3.one))
            {
                root.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                root.localScale = Vector3.one;
                sceneChanged = true;
            }

            MeshFilter[] sources = s.model.GetComponentsInChildren<MeshFilter>(true).Where(f => f.sharedMesh != null).OrderBy(f => f.name, StringComparer.Ordinal).ToArray();
            var report = new JArray();
            var kept = new HashSet<string>();
            var names = new HashSet<string>();
            int changes = 0, triangles = 0, noWall = 0, noGround = 0;
            for (int i = 0; i < sources.Length; i++)
            {
                MeshFilter source = sources[i];
                WorldProgress.Report(source.name, (float)i / sources.Length);
                Area area = Fit(source.sharedMesh, source.transform.localToWorldMatrix, s, out error);
                if (error != null) return MCPEnvelope.Error(error, McpReason.InvalidParams, false);
                noWall += area.noWall;
                noGround += area.noGround;
                if (area.triangles.Count == 0) continue;
                if (!names.Add(source.name)) return MCPEnvelope.Error("Two meshes of the model are named " + source.name + ": an area needs a name of its own", McpReason.InvalidParams, false);
                string path = folder + "/" + source.name + ".asset";
                kept.Add(path);
                triangles += area.triangles.Count / 3;

                var candidate = new Mesh { name = source.name, hideFlags = HideFlags.HideAndDontSave };
                Fill(candidate, area, s.swayPad);
                Mesh asset = AssetDatabase.LoadAssetAtPath<Mesh>(path);
                var differs = new List<string>();
                string meshDiffers = asset == null ? "no mesh " + path : WorldToolsCompare.Meshes(candidate, asset);
                if (meshDiffers != null) differs.Add(asset == null ? meshDiffers : "its mesh is not the model's: " + meshDiffers);

                Transform child = root != null ? root.Find(source.name) : null;
                MeshFilter mf = child != null ? child.GetComponent<MeshFilter>() : null;
                MeshRenderer mr = child != null ? child.GetComponent<MeshRenderer>() : null;
                if (child == null) differs.Add("no object");
                else if (mf == null || mr == null) differs.Add("no mesh filter or renderer");
                else
                {
                    if (child.position != Vector3.zero || child.rotation != Quaternion.identity || child.lossyScale != Vector3.one) differs.Add("its transform is moved, turned or scaled");
                    if (mf.sharedMesh == null || mf.sharedMesh != asset) differs.Add("it does not hold its mesh");
                    if (mr.sharedMaterials.Length != 1 || mr.sharedMaterial != s.material) differs.Add("its material is not the settings'");
                    if (mr.shadowCastingMode != ShadowCastingMode.On) differs.Add("shadows " + mr.shadowCastingMode);
                    if (!mr.receiveShadows) differs.Add("it receives no shadows");
                    if (mf.sharedMesh != null && mr.lightProbeUsage != LightVolumeCoverage.Usage(mr)) differs.Add("light probes " + mr.lightProbeUsage);
                    if (mr.reflectionProbeUsage != ReflectionProbeUsage.BlendProbes) differs.Add("reflection probes " + mr.reflectionProbeUsage);
                    StaticEditorFlags others = GameObjectUtility.GetStaticEditorFlags(child.gameObject) & ~StaticEditorFlags.OccludeeStatic;
                    if (others != 0) differs.Add("static flags other than Occludee Static: " + others);
                }
                if (differs.Count > 0) changes++;
                report.Add(new JObject
                {
                    ["area"] = source.name,
                    ["mesh"] = path,
                    ["triangles"] = area.triangles.Count / 3,
                    ["withoutWall"] = area.noWall,
                    ["withoutGround"] = area.noGround,
                    ["differs"] = new JArray(differs),
                });
                if (!write || differs.Count == 0)
                {
                    Object.DestroyImmediate(candidate);
                    continue;
                }

                if (asset == null)
                {
                    candidate.hideFlags = HideFlags.None;
                    AssetDatabase.CreateAsset(candidate, path);
                    asset = candidate;
                }
                else
                {
                    Object.DestroyImmediate(candidate);
                    if (meshDiffers != null)
                    {
                        Fill(asset, area, s.swayPad);
                        EditorUtility.SetDirty(asset);
                        AssetDatabase.SaveAssetIfDirty(asset);
                    }
                }
                GameObject go = child != null ? child.gameObject : new GameObject(source.name);
                go.transform.SetParent(root, false);
                go.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                go.transform.localScale = Vector3.one;
                if (mf == null) mf = go.GetComponent<MeshFilter>();
                if (mf == null) mf = go.AddComponent<MeshFilter>();
                mf.sharedMesh = asset;
                if (mr == null) mr = go.GetComponent<MeshRenderer>();
                if (mr == null) mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterials = new[] { s.material };
                mr.shadowCastingMode = ShadowCastingMode.On;
                mr.receiveShadows = true;
                mr.lightProbeUsage = LightVolumeCoverage.Usage(mr);
                mr.reflectionProbeUsage = ReflectionProbeUsage.BlendProbes;
                // An area that is made here is an occludee by its box, which is wider than the wind's sway. On an area
                // that is there the flag is left as it is: the occlusion step takes it from a renderer too long to be
                // culled by its box.
                GameObjectUtility.SetStaticEditorFlags(go, child == null ? StaticEditorFlags.OccludeeStatic
                    : GameObjectUtility.GetStaticEditorFlags(go) & StaticEditorFlags.OccludeeStatic);
                EditorUtility.SetDirty(go);
                sceneChanged = true;
            }

            var removed = new JArray();
            if (root != null)
                for (int i = root.childCount - 1; i >= 0; i--)
                {
                    Transform child = root.GetChild(i);
                    if (names.Contains(child.name)) continue;
                    changes++;
                    removed.Add(WorldSolids.PathOf(child));
                    if (!write) continue;
                    Object.DestroyImmediate(child.gameObject);
                    sceneChanged = true;
                }
            var strays = new JArray();
            if (AssetDatabase.IsValidFolder(folder))
                foreach (string guid in AssetDatabase.FindAssets("t:Mesh", new[] { folder }))
                {
                    string path = AssetDatabase.GUIDToAssetPath(guid);
                    if (kept.Contains(path)) continue;
                    changes++;
                    strays.Add(path);
                    if (write) AssetDatabase.DeleteAsset(path);
                }
            if (sceneChanged) EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());

            return MCPJson.Ok(new JObject
            {
                ["written"] = write && changes > 0,
                ["identical"] = changes == 0,
                ["changes"] = changes,
                ["renderers"] = names.Count,
                ["triangles"] = triangles,
                ["withoutWall"] = noWall,
                ["withoutGround"] = noGround,
                ["areas"] = report,
                ["removed"] = removed,
                ["strayMeshes"] = strays,
                ["text"] = "renderers " + names.Count + ", triangles " + triangles + ", dropped: without a wall " + noWall + ", without ground " + noGround,
            });
        }

        private static List<(MeshFilter filter, MeshRenderer renderer)> Leaves(WorldFoliageSettings s, out Transform root)
        {
            var list = new List<(MeshFilter, MeshRenderer)>();
            root = Root(s.root, false);
            if (root == null) return list;
            foreach (MeshFilter mf in root.GetComponentsInChildren<MeshFilter>(true))
                if (mf.sharedMesh != null) list.Add((mf, mf.GetComponent<MeshRenderer>()));
            return list;
        }

        // world/foliage_sway: is every leaf mesh's box wider than its vertices by more than the wind moves them?
        public static string Sway(WorldFoliageSettings s)
        {
            if (string.IsNullOrEmpty(s.root)) return MCPEnvelope.Error("The settings name no scene object for the areas (root)", McpReason.InvalidParams, false);
            var faults = new JArray();
            var meshes = new JArray();
            float most = 0f, least = float.MaxValue;
            int n = 0;
            List<(MeshFilter filter, MeshRenderer renderer)> leaves = Leaves(s, out Transform root);
            foreach ((MeshFilter mf, MeshRenderer mr) in leaves)
            {
                Mesh m = mf.sharedMesh;
                if (mr == null || mr.sharedMaterial == null) continue;
                var pos = new List<Vector3>(); m.GetVertices(pos);
                var uv1 = new List<Vector4>(); m.GetUVs(1, uv1);
                if (pos.Count == 0 || uv1.Count != pos.Count) { faults.Add(mf.name + " cannot be read"); continue; }
                var ext = new Bounds(pos[0], Vector3.zero);
                float weight = 0f;
                for (int i = 0; i < pos.Count; i++) { ext.Encapsulate(pos[i]); weight = Mathf.Max(weight, uv1[i].x); }
                Vector3 lo = ext.min - m.bounds.min, hi = m.bounds.max - ext.max;
                float wider = Mathf.Min(Mathf.Min(lo.x, lo.y, lo.z), Mathf.Min(hi.x, hi.y, hi.z));
                float strength = !string.IsNullOrEmpty(s.windProperty) && mr.sharedMaterial.HasProperty(s.windProperty) ? mr.sharedMaterial.GetFloat(s.windProperty) : 1f;
                float sway = weight * strength * s.swayPeak * s.strongestGain;
                most = Mathf.Max(most, sway);
                least = Mathf.Min(least, wider);
                n++;
                meshes.Add(new JObject { ["name"] = mf.name, ["sway"] = Math.Round(sway, 4), ["widerBy"] = Math.Round(wider, 4) });
                if (sway > wider) faults.Add(string.Format(IC, "{0} sways {1:0.00} m in the strongest wind, its box is wider by {2:0.00} m", mf.name, sway, wider));
            }
            string text = root == null ? "ok: no object " + s.root
                : faults.Count > 0 ? "FAULT: " + string.Join("; ", faults.Select(f => f.ToString())) + " (the settings' swayPad, then world/foliage_build)"
                : string.Format(IC, "ok: {0} leaf meshes, the largest sway in the strongest wind {1:0.00} m, the boxes wider by {2:0.00} m or more", n, most, n > 0 ? least : 0f);
            return MCPJson.Ok(new JObject
            {
                ["ok"] = faults.Count == 0,
                ["meshes"] = n,
                ["largestSway"] = Math.Round(most, 4),
                ["leastMargin"] = n > 0 ? Math.Round(least, 4) : 0,
                ["faults"] = faults,
                ["each"] = meshes,
                ["text"] = text,
            });
        }

        // world/foliage_report: what the scene's leaf meshes carry in uv1, and how many of their triangles lie in each
        // tile of the leaf sheet
        public static string Report(WorldFoliageSettings s)
        {
            if (string.IsNullOrEmpty(s.root)) return MCPEnvelope.Error("The settings name no scene object for the areas (root)", McpReason.InvalidParams, false);
            List<(MeshFilter filter, MeshRenderer renderer)> leaves = Leaves(s, out Transform root);
            if (root == null) return MCPEnvelope.Error("No object " + s.root + " (world/foliage_build makes it)", McpReason.NotFound, false);
            int columns = Mathf.Max(1, s.sheetColumns), rows = Mathf.Max(1, s.sheetRows);
            var count = new int[columns * rows];
            var meshes = new JArray();
            var sb = new StringBuilder();
            int triangles = 0;
            foreach ((MeshFilter mf, MeshRenderer _) in leaves)
            {
                Mesh m = mf.sharedMesh;
                var uv1 = new List<Vector4>(); m.GetUVs(1, uv1);
                float maxSway = 0f, maxAnchor = 0f, maxSolid = 0f;
                foreach (Vector4 v in uv1) { maxSway = Mathf.Max(maxSway, v.x); maxAnchor = Mathf.Max(maxAnchor, Mathf.Abs(v.z)); maxSolid = Mathf.Max(maxSolid, Mathf.Abs(v.w)); }
                int numbers = m.GetVertexAttributeDimension(VertexAttribute.TexCoord1);
                int tris = (int)(m.GetIndexCount(0) / 3);
                triangles += tris;
                var uv = new List<Vector2>(); m.GetUVs(0, uv);
                int[] tri = m.triangles;
                for (int t = 0; t < tri.Length; t += 3)
                {
                    Vector2 c = (uv[tri[t]] + uv[tri[t + 1]] + uv[tri[t + 2]]) / 3f;
                    int col = Mathf.Clamp((int)(c.x * columns), 0, columns - 1);
                    int row = rows - 1 - Mathf.Clamp((int)(c.y * rows), 0, rows - 1);
                    count[row * columns + col]++;
                }
                meshes.Add(new JObject
                {
                    ["name"] = mf.name,
                    ["triangles"] = tris,
                    ["uv1Numbers"] = numbers,
                    ["maxSway"] = Math.Round(maxSway, 4),
                    ["maxAnchor"] = maxAnchor,
                    ["maxSolid"] = maxSolid,
                    ["box"] = OTTLabsMCPSceneUtil.Vec(m.bounds.size),
                });
                sb.Append(mf.name).Append(": ").Append(tris).Append(" triangles, uv1 of ").Append(numbers).Append(" numbers, sway up to ")
                  .Append(maxSway.ToString("0.000", IC)).Append(" m, anchor ").Append(maxAnchor.ToString(IC)).Append(", solid ").Append(maxSolid.ToString(IC))
                  .Append(", box ").Append(m.bounds.size.x.ToString("0.0", IC)).Append(" x ").Append(m.bounds.size.y.ToString("0.0", IC)).Append(" x ")
                  .Append(m.bounds.size.z.ToString("0.0", IC)).Append(" | ");
            }
            return MCPJson.Ok(new JObject
            {
                ["root"] = s.root,
                ["meshes"] = meshes,
                ["triangles"] = triangles,
                ["sheet"] = new JObject { ["columns"] = columns, ["rows"] = rows },
                ["tiles"] = new JArray(count),
                ["text"] = sb.ToString(),
            });
        }
    }
}
