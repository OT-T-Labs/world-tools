using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEditor.Rendering;
using UnityEngine;

namespace OTTLabs.Editor.World
{
    /// <summary>
    /// The package's shaders as the project sees them: which compile, and how many of the project's materials each
    /// one draws. A material whose shader is gone is listed by name: it draws magenta in the world.
    /// </summary>
    internal static class WorldToolsShaders
    {
        private const string ErrorShader = "Hidden/InternalErrorShader";

        public static JObject Report(bool countMaterials, int maxMissing)
        {
            var shaders = new JArray();
            var byShader = new Dictionary<Shader, JObject>();
            int withErrors = 0;

            foreach (string path in WorldToolsPackage.ShaderFiles(false))
            {
                var shader = AssetDatabase.LoadAssetAtPath<Shader>(path);
                var entry = new JObject { ["file"] = path.Substring(WorldToolsPackage.ShaderFolder.Length + 1) };
                if (shader == null)
                {
                    entry["errors"] = new JArray("not imported as a shader");
                    withErrors++;
                    shaders.Add(entry);
                    continue;
                }

                entry["name"] = shader.name;
                var errors = new JArray();
                int warnings = 0;
                foreach (var message in ShaderUtil.GetShaderMessages(shader))
                {
                    if (message.severity == ShaderCompilerMessageSeverity.Error)
                        errors.Add(message.message + " (line " + message.line + ")");
                    else
                        warnings++;
                }
                if (errors.Count > 0 || !shader.isSupported)
                {
                    if (errors.Count == 0) errors.Add("not supported on this graphics device");
                    entry["errors"] = errors;
                    withErrors++;
                }
                if (warnings > 0) entry["warnings"] = warnings;
                if (countMaterials) entry["materials"] = 0;
                byShader[shader] = entry;
                shaders.Add(entry);
            }

            var report = new JObject
            {
                ["folder"]     = WorldToolsPackage.ShaderFolder,
                ["count"]      = shaders.Count,
                ["withErrors"] = withErrors,
                ["includes"]   = WorldToolsPackage.ShaderFiles(true).Count,
            };

            if (countMaterials)
            {
                int total = 0, onPackage = 0, missingCount = 0;
                var missing = new JArray();
                foreach (string guid in AssetDatabase.FindAssets("t:Material", new[] { "Assets" }))
                {
                    string path = AssetDatabase.GUIDToAssetPath(guid);
                    if (!path.EndsWith(".mat")) continue;
                    var material = AssetDatabase.LoadAssetAtPath<Material>(path);
                    if (material == null) continue;
                    total++;
                    var shader = material.shader;
                    if (shader == null || shader.name == ErrorShader)
                    {
                        missingCount++;
                        if (missing.Count < maxMissing) missing.Add(path);
                        continue;
                    }
                    if (byShader.TryGetValue(shader, out var entry))
                    {
                        entry["materials"] = (int)entry["materials"] + 1;
                        onPackage++;
                    }
                }
                report["materials"] = new JObject
                {
                    ["inProject"]     = total,
                    ["onPackage"]     = onPackage,
                    ["shaderMissing"] = missingCount,
                    ["missing"]       = missing,
                };
            }

            report["shaders"] = shaders;
            return report;
        }
    }
}
