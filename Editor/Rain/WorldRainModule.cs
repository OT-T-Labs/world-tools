using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using OTTLabs.Editor.MCP;
using UnityEditor;
using UnityEngine;
using static OTTLabs.Editor.MCP.OTTLabsMCPSchema;

namespace OTTLabs.Editor.World
{
    /// <summary>The world/rain_* endpoints and their menu items under OTT Labs > World Tools > Rain.</summary>
    internal sealed class WorldRainModule : IMcpModule, IMcpModuleRules
    {
        private const string Menu = WorldToolsWindow.WorldMenu + "Rain/";

        private static readonly Dictionary<string, JObject> _annotations = new Dictionary<string, JObject>
        {
            ["world/rain_stop_maps"] = Annotations("Bake Rain Stop Maps", readOnly: false, destructive: true, idempotent: true, openWorld: false),
            ["world/rain_tile_mesh"] = Annotations("Build Rain Tile Mesh", readOnly: false, destructive: true, idempotent: true, openWorld: false),
            ["world/rain_use_tile"]  = Annotations("Use Rain Tile Mesh", readOnly: false, destructive: false, idempotent: true, openWorld: false),
            ["world/rain_probe"]     = Annotations("Probe Rain Stops", readOnly: true, destructive: false, idempotent: true, openWorld: false),
            ["world/rain_preview"]   = Annotations("Preview Rain Stop Maps", readOnly: false, destructive: false, idempotent: true, openWorld: false),
        };

        public IReadOnlyDictionary<string, JObject> Annotations => _annotations;
        public IReadOnlyDictionary<string, (string when, Func<JObject, bool> defers)> Deferring { get; } =
            new Dictionary<string, (string when, Func<JObject, bool> defers)>();
        public IEnumerable<string> SceneWriters => new[] { "world/rain_use_tile" };

        private static JObject Returns(JObject tool, string returns) { tool["returns"] = returns; return tool; }

        private static JObject Props(JObject extra = null)
        {
            var props = new JObject { ["settings"] = Str("Path of the rain settings asset (default: the only one in the project)") };
            if (extra != null) foreach (var p in extra.Properties()) props[p.Name] = p.Value;
            return props;
        }

        public IEnumerable<JObject> Tools()
        {
            yield return Returns(T("world_rain_stop_maps", "world/rain_stop_maps",
                "Bake the rain's stop maps from the open scene: per texel the height at which a falling drop meets its first " +
                "surface, for the calm, storm and gale winds of the rain material, over the near and the far area of the rain " +
                "settings. Writes the two map assets in place and names them in the material. Run it after geometry changed " +
                "where rain falls. With write false nothing is written: the answer says how a bake would differ from the maps " +
                "that are there.",
                Schema(null, Props(new JObject { ["write"] = Bool("Write the maps and the material (default true)") }))),
                "{written, blockers{submeshes, renderers, skipped}, winds[{name, x, z, fallSpeed}], near, far (each {path, width, height, texel, " +
                "area{x, z, width, depth}, megabytes, calmHitShare, existing: {changedTexels, hitOrMissChanged, largestChange} | \"none\" | text})}");

            yield return Returns(T("world_rain_tile_mesh", "world/rain_tile_mesh",
                "Build the mesh of the rain that follows the camera from the drop sets of the rain settings, and write the " +
                "sets' sizes into the rain material. The same seed and sets give the same mesh. With write false nothing is " +
                "written: the answer says whether the mesh that is there is the same.",
                Schema(null, Props(new JObject { ["write"] = Bool("Write the mesh and the material (default true)") }))),
                "{written, path, drops, vertices, sets[{count, tile, height, fadeInFrom, fadeInTo}], existing: \"none\" | \"the same\" | \"differs\"}");

            yield return Returns(T("world_rain_use_tile", "world/rain_use_tile",
                "Put the tile mesh on the rain renderers the settings name and switch the material to the rain that follows " +
                "the camera. What is so already is left alone.",
                Schema(null, Props())),
                "{renderers[{path, mesh?, changed?, error?}], sceneChanged, materialChanged}");

            yield return Returns(T("world_rain_probe", "world/rain_probe",
                "The height at which rain stops over a place, read from the baked maps as the shader reads them, for each wind. " +
                "null where nothing stops it.",
                Schema(new[] { "x", "z" }, Props(new JObject { ["x"] = Num("World x"), ["z"] = Num("World z") }))),
                "{x, z, stops{near, far (each {calm, storm, gale} | text)}}");

            yield return Returns(T("world_rain_preview", "world/rain_preview",
                "Write the calm channel of both stop maps as grey PNG pictures: black at low, white at high, dark red where " +
                "nothing stops the rain.",
                Schema(null, Props(new JObject
                {
                    ["folder"] = Str("Folder for the pictures (default Temp/WorldTools/Rain)"),
                    ["low"]    = Num("Height drawn black, metres (default -5)"),
                    ["high"]   = Num("Height drawn white, metres (default 30)"),
                }))),
                "{low, high, files[]}");
        }

        public bool TryHandle(string path, JObject p, out string result)
        {
            using var progress = _annotations.ContainsKey(path) ? WorldProgress.ForEndpoint(path) : null;
            if (!_annotations.ContainsKey(path)) { result = null; return false; }
            var settings = WorldToolsSettings.Find<WorldRainSettings>(p, out string error);
            if (settings == null) { result = MCPEnvelope.Error(error, McpReason.NotFound, false); return true; }
            switch (path)
            {
                case "world/rain_stop_maps": result = WorldRain.StopMaps(settings, p["write"]?.Value<bool>() ?? true); break;
                case "world/rain_tile_mesh": result = WorldRain.TileMesh(settings, p["write"]?.Value<bool>() ?? true); break;
                case "world/rain_use_tile":  result = WorldRain.UseTile(settings); break;
                case "world/rain_probe":
                    if (p["x"] == null || p["z"] == null) { result = MCPEnvelope.Error("x and z are required", McpReason.InvalidParams, false); break; }
                    result = WorldRain.Probe(settings, p["x"].Value<float>(), p["z"].Value<float>());
                    break;
                default:
                    result = WorldRain.Preview(settings, p["folder"]?.ToString() ?? "Temp/WorldTools/Rain",
                        p["low"]?.Value<float>() ?? -5f, p["high"]?.Value<float>() ?? 30f);
                    break;
            }
            return true;
        }

        // ------------------------------------------------------------------ menu

        [MenuItem(Menu + "Bake Stop Maps", false, 20)]
        private static void BakeMenu() => Run("world/rain_stop_maps");

        [MenuItem(Menu + "Build Tile Mesh", false, 21)]
        private static void MeshMenu() => Run("world/rain_tile_mesh");

        [MenuItem(Menu + "Use Tile On The Rain Renderers", false, 22)]
        private static void UseMenu() => Run("world/rain_use_tile");

        [MenuItem(Menu + "Select Settings", false, 40)]
        private static void SelectMenu()
        {
            var settings = WorldToolsSettings.Find<WorldRainSettings>(null, out string error);
            if (settings == null) { Debug.LogWarning("[World Tools] " + error); return; }
            Selection.activeObject = settings;
            EditorGUIUtility.PingObject(settings);
        }

        private static void Run(string path)
        {
            var envelope = McpToolClient.CallNow(path, new JObject());
            if (envelope?["success"]?.Value<bool>() == true)
                Debug.Log("[World Tools] " + path + "\n" + envelope["result"].ToString(Formatting.Indented));
            else
                Debug.LogError("[World Tools] " + path + ": " + envelope?["error"]);
        }
    }
}
