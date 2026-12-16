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
    /// <summary>The world/exposure_* endpoints and their menu items under OTT Labs > World Tools > Rain Exposure.</summary>
    internal sealed class WorldExposureModule : IMcpModule, IMcpModuleRules
    {
        private const string Menu = WorldToolsWindow.WorldMenu + "Rain Exposure/";

        private static readonly Dictionary<string, JObject> _annotations = new Dictionary<string, JObject>
        {
            ["world/exposure_scan"]  = Annotations("What The Rain Reaches", readOnly: true, destructive: false, idempotent: true, openWorld: false),
            ["world/exposure_apply"] = Annotations("Dry Materials Where No Rain Reaches", readOnly: false, destructive: false, idempotent: true, openWorld: false),
        };

        public IReadOnlyDictionary<string, JObject> Annotations => _annotations;
        public IReadOnlyDictionary<string, (string when, Func<JObject, bool> defers)> Deferring { get; } =
            new Dictionary<string, (string when, Func<JObject, bool> defers)>();
        public IEnumerable<string> SceneWriters => new[] { "world/exposure_apply" };

        private static JObject Returns(JObject tool, string returns) { tool["returns"] = returns; return tool; }

        private static JObject Props(JObject extra = null)
        {
            var props = new JObject
            {
                ["settings"] = Str("Path of the rain exposure settings asset (default: the only one in the project)"),
                ["list"]     = Int("How many things and changes the answer lists at most (default 30)"),
                ["report"]   = Str("Where the report of every thing's numbers is written, relative to the project folder (default: the settings' reportPath; empty: none)"),
            };
            if (extra != null) foreach (var p in extra.Properties()) props[p.Name] = p.Value;
            return props;
        }

        private const string ScanReturns =
            "{written, identical, things, dry, renderers, renderersDry, toTheDryTwin, backToTheWetMaterial, sceneChanged, top, dryBelow, " +
            "blockingSubmeshes, blockingTriangles, rays, seconds, report?, changes[{path, to}], models{<model>: [things, dry]}, " +
            "list[{path, model, at[3], area, samples, open, roofed, others, dry}]}";

        public IEnumerable<JObject> Tools()
        {
            yield return Returns(T("world_exposure_scan", "world/exposure_scan",
                "What the rain reaches, thing by thing. Every thing of the active scene that is drawn by a material with " +
                "a wet layer (the settings' pairs; a renderer, or a LOD group with all its levels) is sampled over the " +
                "area of its near level, and from each point the rain's ways are followed up against what stops rain " +
                "(the rain settings' list, the thing itself included) to the rain's top. open is the share of the rain " +
                "that arrives, roofed the share of the surface with another thing straight above it, others the share " +
                "another thing stops; a thing is dry when open is under the settings' dryBelow. changes are the " +
                "renderers whose materials an apply would change. Nothing in the scene is changed; the report file is " +
                "written when one is named.",
                Schema(null, Props())),
                ScanReturns);

            yield return Returns(T("world_exposure_apply", "world/exposure_apply",
                "The scan, then the materials: a thing no rain reaches is drawn by the dry twin of its material (the " +
                "same material without the wet layer), every other thing by the wet one. A renderer of a prefab " +
                "instance is measured against its prefab's materials, so an override left from an earlier form of a " +
                "model is put right, and one that says what the prefab says is dropped. Run it after anything was " +
                "placed or built anew: a new instance comes with its prefab's wet material, and a new roof makes what " +
                "stands under it dry. With write false nothing is changed: that is world/exposure_scan.",
                Schema(null, Props(new JObject { ["write"] = Bool("Set the materials (default true)") }))),
                ScanReturns);
        }

        public bool TryHandle(string path, JObject p, out string result)
        {
            using var progress = _annotations.ContainsKey(path) ? WorldProgress.ForEndpoint(path) : null;
            if (!_annotations.ContainsKey(path)) { result = null; return false; }
            var settings = WorldToolsSettings.Find<WorldExposureSettings>(p, out string error);
            if (settings == null) { result = MCPEnvelope.Error(error, McpReason.NotFound, false); return true; }
            bool write = path == "world/exposure_apply" && (p["write"]?.Value<bool>() ?? true);
            result = WorldExposure.Run(settings, write, Mathf.Clamp(p["list"]?.Value<int>() ?? 30, 0, 1000000), p["report"]?.ToString());
            return true;
        }

        // ------------------------------------------------------------------ menu

        [MenuItem(Menu + "Scan", false, 20)]
        private static void ScanMenu() => Run("world/exposure_scan", new JObject());

        [MenuItem(Menu + "Apply", false, 21)]
        private static void ApplyMenu() => Run("world/exposure_apply", new JObject());

        [MenuItem(Menu + "Select Settings", false, 40)]
        private static void SelectMenu()
        {
            var settings = WorldToolsSettings.Find<WorldExposureSettings>(null, out string error);
            if (settings == null) { Debug.LogWarning("[World Tools] " + error); return; }
            Selection.activeObject = settings;
            EditorGUIUtility.PingObject(settings);
        }

        private static void Run(string path, JObject body)
        {
            var envelope = McpToolClient.CallNow(path, body);
            if (envelope?["success"]?.Value<bool>() == true)
                Debug.Log("[World Tools] " + path + "\n" + envelope["result"].ToString(Formatting.Indented));
            else
                Debug.LogError("[World Tools] " + path + ": " + envelope?["error"]);
        }
    }
}
