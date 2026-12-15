using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using OTTLabs.Editor.MCP;
using UnityEditor;
using PackageInfo = UnityEditor.PackageManager.PackageInfo;

namespace OTTLabs.Editor.World
{
    /// <summary>Where the package lives and what it finds installed beside it.</summary>
    internal static class WorldToolsPackage
    {
        public const string Name = "de.ott-labs.world-tools";
        public const string Root = "Packages/" + Name;
        public const string ShaderFolder = Root + "/Shaders";

        public static string Version => PackageInfo.FindForAssetPath(Root)?.version;

        /// <summary>
        /// What the tools and shaders work with. A package is found by its folder, an Asset Store product by a type
        /// of its own, since it has no package to ask for.
        /// </summary>
        private static readonly (string key, string package, string type, string usedFor)[] _stacks =
        {
            ("lightVolumes",     "red.sim.lightvolumes",          null,                  "the light of every surface without a lightmap"),
            ("vertexDrive",      "de.ott-labs.ott-vertex-drive",  null,                  "the traffic shaders"),
            ("bakery",           null,                            "ftRenderLightmap",    "baked light, MonoSH, light meshes; OTT Labs/Wet Facade includes its shader code"),
            ("magicLightProbes", null,                            "MagicLightProbes",    "light probe placement"),
            ("vrchatWorlds",     "com.vrchat.worlds",             null,                  "world builds and Udon"),
            ("udonSharp",        null,                            "UdonSharpBehaviour",  "the runtime behaviours"),
            ("mcpServer",        "de.ott-labs.ottlabs-mcp",       null,                  "serving the world/* endpoints to agents"),
        };

        public static JObject Stacks()
        {
            var result = new JObject();
            foreach (var stack in _stacks)
            {
                var entry = new JObject();
                if (stack.package != null)
                {
                    var info = PackageInfo.FindForAssetPath("Packages/" + stack.package);
                    entry["installed"] = info != null;
                    if (info != null) entry["version"] = info.version;
                }
                else
                {
                    entry["installed"] = OTTLabsMCPEditorUtil.FindTypeInAll(stack.type) != null;
                }
                entry["usedFor"] = stack.usedFor;
                result[stack.key] = entry;
            }
            return result;
        }

        /// <summary>The shader and include files of the package, as asset paths.</summary>
        public static List<string> ShaderFiles(bool includes)
        {
            var files = new List<string>();
            if (!AssetDatabase.IsValidFolder(ShaderFolder)) return files;
            foreach (string guid in AssetDatabase.FindAssets("", new[] { ShaderFolder }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                bool wanted = includes
                    ? path.EndsWith(".cginc") || path.EndsWith(".hlsl")
                    : path.EndsWith(".shader");
                if (wanted) files.Add(path);
            }
            files.Sort(System.StringComparer.Ordinal);
            return files;
        }
    }
}
