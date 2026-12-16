using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using OTTLabs.Editor.MCP;
using UnityEditor;
using UnityEngine;
using static OTTLabs.Editor.MCP.OTTLabsMCPSchema;

namespace OTTLabs.Editor.World
{
    /// <summary>The world/diet_* and world/shader_variants endpoints and their menu items under OTT Labs > World Tools > Diet.</summary>
    internal sealed class WorldDietModule : IMcpModule, IMcpModuleRules
    {
        private const string Menu = WorldToolsWindow.WorldMenu + "Diet/";

        private static readonly Dictionary<string, JObject> _annotations = new Dictionary<string, JObject>
        {
            ["world/diet_meshes"]     = Annotations("Mark Generated Meshes Not Readable", readOnly: false, destructive: false, idempotent: true, openWorld: false),
            ["world/diet_mips"]       = Annotations("Kaiser Mipmaps For The Scene's Textures", readOnly: false, destructive: false, idempotent: true, openWorld: false),
            ["world/shader_variants"] = Annotations("Compile A Shader's Variants As A Build Does", readOnly: true, destructive: false, idempotent: true, openWorld: false),
        };

        public IReadOnlyDictionary<string, JObject> Annotations => _annotations;
        public IReadOnlyDictionary<string, (string when, Func<JObject, bool> defers)> Deferring { get; } =
            new Dictionary<string, (string when, Func<JObject, bool> defers)>();
        public IEnumerable<string> SceneWriters => new string[0];

        private static JObject Returns(JObject tool, string returns) { tool["returns"] = returns; return tool; }

        public IEnumerable<JObject> Tools()
        {
            yield return Returns(T("world_diet_meshes", "world/diet_meshes",
                "Mark the mesh assets (.asset files) in the settings' meshFolders not readable where nothing needs them " +
                "readable: a build then stores their normals, tangents and uv0, uv2 and uv3 at half precision and keeps " +
                "no second copy in memory. Left readable: a mesh that a MeshCollider of the open scene uses, and a mesh " +
                "whose uv0, uv2 or uv3 reach beyond halfUvLimit. Editor code reads a mesh that is not readable all the " +
                "same. Tools that write meshes write them readable, so this runs before a build. With write false " +
                "nothing is changed and the answer counts.",
                Schema(null, new JObject
                {
                    ["settings"] = Str("Path of the diet settings asset (default: the only one in the project)"),
                    ["write"]    = Bool("Mark the meshes (default true)"),
                    ["list"]     = Int("How many of the marked meshes the answer names at most (default 0)"),
                })),
                "{written, marked, memoryMB, already, uvBeyondLimit, usedByCollider, halfUvLimit, meshes[], text}");

            yield return Returns(T("world_diet_mips", "world/diet_mips",
                "The textures under Assets that the open scene uses, have mipmaps and make them with the Box filter: " +
                "set to the Kaiser filter and imported again, which the VRChat SDK asks for (sharper at a distance). " +
                "Packages' textures are left alone. With write false nothing is changed and the answer lists them.",
                Schema(null, new JObject
                {
                    ["write"] = Bool("Set the filter and import again (default true)"),
                    ["list"]  = Int("How many textures the answer names at most (default 40)"),
                })),
                "{written, count, textures[], text}");

            yield return Returns(T("world_shader_variants", "world/shader_variants",
                "Compile a shader's variants as a Windows build does (Direct3D 11): every pass, vertex and fragment, for " +
                "each keyword set. An error in a variant the editor never drew shows only in a build's log, where the " +
                "variant then draws the error shader. sets: '|' between sets, a space between keywords; an empty set is " +
                "the one without keywords.",
                Schema(new[] { "shader" }, new JObject
                {
                    ["shader"] = Str("The shader: an asset path or its name"),
                    ["sets"]   = Str("The keyword sets (default: the set without keywords)"),
                })),
                "{shader, compiled, failed, failures[{subshader, pass, passName, stage, keywords, messages}], text}");
        }

        public bool TryHandle(string path, JObject p, out string result)
        {
            using var progress = _annotations.ContainsKey(path) ? WorldProgress.ForEndpoint(path) : null;
            result = null;
            if (!_annotations.ContainsKey(path)) return false;
            switch (path)
            {
                case "world/diet_meshes":
                {
                    var settings = WorldToolsSettings.Find<WorldDietSettings>(p, out string error);
                    result = settings == null
                        ? MCPEnvelope.Error(error, McpReason.NotFound, false)
                        : WorldDiet.Meshes(settings, p["write"]?.Value<bool>() ?? true, Mathf.Clamp(p["list"]?.Value<int>() ?? 0, 0, 5000));
                    break;
                }
                case "world/diet_mips":
                    result = WorldDiet.Mips(p["write"]?.Value<bool>() ?? true, Mathf.Clamp(p["list"]?.Value<int>() ?? 40, 0, 5000));
                    break;
                default:
                    result = WorldDiet.Variants(p["shader"]?.ToString(), p["sets"]?.ToString() ?? "");
                    break;
            }
            return true;
        }

        // ------------------------------------------------------------------ menu

        private static void Say(string path, JObject body)
        {
            var envelope = McpToolClient.CallNow(path, body);
            if (envelope?["success"]?.Value<bool>() != true) { Debug.LogError("[World Tools] " + path + ": " + envelope?["error"]); return; }
            Debug.Log("[World Tools] " + path + ": " + ((JObject)envelope["result"])["text"]);
        }

        [MenuItem(Menu + "Count The Meshes A Build Could Store Smaller", false, 20)]
        private static void CountMeshesMenu() => Say("world/diet_meshes", new JObject { ["write"] = false });

        [MenuItem(Menu + "Mark Those Meshes Not Readable", false, 21)]
        private static void MarkMeshesMenu() => Say("world/diet_meshes", new JObject());

        [MenuItem(Menu + "List The Scene's Textures On The Box Filter", false, 40)]
        private static void ListMipsMenu() => Say("world/diet_mips", new JObject { ["write"] = false });

        [MenuItem(Menu + "Set Them To The Kaiser Filter", false, 41)]
        private static void SetMipsMenu() => Say("world/diet_mips", new JObject());

        [MenuItem(Menu + "Select Settings", false, 60)]
        private static void SelectMenu()
        {
            var settings = WorldToolsSettings.Find<WorldDietSettings>(null, out string error);
            if (settings == null) { Debug.LogWarning("[World Tools] " + error); return; }
            Selection.activeObject = settings;
            EditorGUIUtility.PingObject(settings);
        }
    }
}
