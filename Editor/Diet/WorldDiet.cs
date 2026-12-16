using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Newtonsoft.Json.Linq;
using OTTLabs.Editor.MCP;
using UnityEditor;
using UnityEditor.Rendering;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace OTTLabs.Editor.World
{
    /// <summary>
    /// What a build carries without need: mesh assets left readable (a build then stores their normals, tangents
    /// and uvs at full precision and keeps a second copy in memory), and textures whose mipmaps are made with the Box
    /// filter where the VRChat SDK asks for Kaiser. And a check that belongs before a build: a shader's variants
    /// compiled as a build compiles them.
    /// </summary>
    internal static class WorldDiet
    {
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        private static string MB(long bytes) => (bytes / 1048576.0).ToString("F1", Inv);

        // world/diet_meshes
        public static string Meshes(WorldDietSettings s, bool write, int list)
        {
            var folders = (s.meshFolders ?? new string[0]).Where(f => !string.IsNullOrEmpty(f)).Select(f => f.Replace('\\', '/').TrimEnd('/')).ToArray();
            foreach (string folder in folders)
                if (!AssetDatabase.IsValidFolder(folder))
                    return MCPEnvelope.Error("No folder " + folder + " (meshFolders)", McpReason.InvalidParams, false);
            var colliders = new HashSet<Mesh>(Object.FindObjectsByType<MeshCollider>(FindObjectsInactive.Include, FindObjectsSortMode.None)
                .Where(c => c.sharedMesh != null).Select(c => c.sharedMesh));
            int set = 0, already = 0, wide = 0, collider = 0;
            long bytes = 0;
            var uvs = new List<Vector4>();
            var marked = new JArray();
            string[] guids = folders.Length > 0 ? AssetDatabase.FindAssets("t:Mesh", folders) : new string[0];
            int at = 0;
            if (guids.Length > 0)
                foreach (string guid in guids)
                {
                    WorldProgress.Report("mesh " + ++at + " of " + guids.Length, (float)at / guids.Length);
                    string path = AssetDatabase.GUIDToAssetPath(guid);
                    if (!path.EndsWith(".asset", StringComparison.Ordinal)) continue;
                    var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(path);
                    if (mesh == null) continue;
                    if (!mesh.isReadable) { already++; continue; }
                    if (colliders.Contains(mesh)) { collider++; continue; }
                    float reach = 0f;
                    foreach (int channel in new[] { 0, 2, 3 })
                    {
                        mesh.GetUVs(channel, uvs);
                        foreach (Vector4 u in uvs) reach = Mathf.Max(reach, Mathf.Max(Mathf.Max(Mathf.Abs(u.x), Mathf.Abs(u.y)), Mathf.Max(Mathf.Abs(u.z), Mathf.Abs(u.w))));
                    }
                    if (reach > s.halfUvLimit) { wide++; continue; }
                    set++;
                    bytes += UnityEngine.Profiling.Profiler.GetRuntimeMemorySizeLong(mesh);
                    if (marked.Count < list) marked.Add(path);
                    if (!write) continue;
                    var so = new SerializedObject(mesh);
                    so.FindProperty("m_IsReadable").boolValue = false;
                    so.ApplyModifiedPropertiesWithoutUndo();
                }
            if (write && set > 0) AssetDatabase.SaveAssets();
            return MCPJson.Ok(new JObject
            {
                ["written"] = write && set > 0,
                ["marked"] = set,
                ["memoryMB"] = Math.Round(bytes / 1048576.0, 1),
                ["already"] = already,
                ["uvBeyondLimit"] = wide,
                ["usedByCollider"] = collider,
                ["halfUvLimit"] = s.halfUvLimit,
                ["meshes"] = marked,
                ["text"] = string.Format(Inv, "MESHES {0}: {1} marked not readable ({2} MB in memory), {3} were already, left readable: {4} with uv beyond {5}, {6} used by a mesh collider",
                    write ? "APPLIED" : "COUNTED", set, MB(bytes), already, wide, s.halfUvLimit, collider),
            });
        }

        // world/diet_mips
        public static string Mips(bool write, int list)
        {
            Scene scene = SceneManager.GetActiveScene();
            Object[] deps = EditorUtility.CollectDependencies(scene.GetRootGameObjects().Cast<Object>().ToArray());
            var paths = new SortedSet<string>();
            foreach (Object o in deps)
            {
                if (!(o is Texture2D)) continue;
                string path = AssetDatabase.GetAssetPath(o);
                // a package's textures are read-only
                if (string.IsNullOrEmpty(path) || !path.StartsWith("Assets/", StringComparison.Ordinal)) continue;
                if (AssetImporter.GetAtPath(path) is TextureImporter importer && importer.mipmapEnabled && importer.mipmapFilter == TextureImporterMipFilter.BoxFilter)
                    paths.Add(path);
            }
            if (write && paths.Count > 0)
            {
                AssetDatabase.StartAssetEditing();
                try
                {
                    int at = 0;
                    foreach (string path in paths)
                    {
                        WorldProgress.Report("texture " + ++at + " of " + paths.Count + ": " + path, (float)at / paths.Count);
                        var importer = (TextureImporter)AssetImporter.GetAtPath(path);
                        importer.mipmapFilter = TextureImporterMipFilter.KaiserFilter;
                        importer.SaveAndReimport();
                    }
                }
                finally { AssetDatabase.StopAssetEditing(); }
            }
            return MCPJson.Ok(new JObject
            {
                ["written"] = write && paths.Count > 0,
                ["count"] = paths.Count,
                ["textures"] = new JArray(paths.Take(list)),
                ["text"] = string.Format(Inv, "{0} textures of the scene with mipmaps and the Box filter{1}\n", paths.Count, write ? ": set to Kaiser" : "")
                           + string.Join("\n", paths.Take(write ? 0 : 40)),
            });
        }

        // world/shader_variants
        public static string Variants(string shaderPath, string sets)
        {
            if (string.IsNullOrEmpty(shaderPath)) return MCPEnvelope.Error("shader is required: an asset path or a shader's name", McpReason.InvalidParams, false);
            Shader shader = AssetDatabase.LoadAssetAtPath<Shader>(shaderPath) ?? Shader.Find(shaderPath);
            if (shader == null) return MCPEnvelope.Error("no shader " + shaderPath, McpReason.NotFound, false);
            ShaderData data = ShaderUtil.GetShaderData(shader);
            var sb = new StringBuilder();
            var failures = new JArray();
            int failed = 0, compiled = 0;
            for (int s = 0; s < data.SubshaderCount; s++)
            {
                ShaderData.Subshader sub = data.GetSubshader(s);
                for (int p = 0; p < sub.PassCount; p++)
                {
                    ShaderData.Pass pass = sub.GetPass(p);
                    foreach (string set in (sets ?? "").Split('|'))
                    {
                        WorldProgress.Report("subshader " + s + ", pass " + p + " (" + pass.Name + "), keywords [" + set + "]", (float)compiled / Mathf.Max(compiled + 1, 8));
                        string[] keywords = set.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                        foreach (ShaderType stage in new[] { ShaderType.Vertex, ShaderType.Fragment })
                        {
                            if (!pass.HasShaderStage(stage)) continue;
                            ShaderData.VariantCompileInfo info = pass.CompileVariant(stage, keywords, ShaderCompilerPlatform.D3D, BuildTarget.StandaloneWindows64);
                            compiled++;
                            if (info.Success) continue;
                            failed++;
                            string messages = string.Join(" / ", info.Messages.Select(m => m.message).Distinct().Take(2));
                            sb.AppendFormat("FAILED subshader {0} pass {1} ({2}) {3} [{4}]: {5}\n", s, p, pass.Name, stage, set, messages);
                            failures.Add(new JObject { ["subshader"] = s, ["pass"] = p, ["passName"] = pass.Name, ["stage"] = stage.ToString(), ["keywords"] = set, ["messages"] = messages });
                        }
                    }
                }
            }
            return MCPJson.Ok(new JObject
            {
                ["shader"] = shader.name,
                ["compiled"] = compiled,
                ["failed"] = failed,
                ["failures"] = failures,
                ["text"] = string.Format(Inv, "{0}: {1} variants compiled, {2} failed\n", shader.name, compiled, failed) + sb,
            });
        }
    }
}
