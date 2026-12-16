using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using OTTLabs.Editor.MCP;
using UnityEditor;
using UnityEngine;
using static OTTLabs.Editor.MCP.OTTLabsMCPSchema;

namespace OTTLabs.Editor.World
{
    /// <summary>The world/foliage_* endpoints and their menu items under OTT Labs > World Tools > Foliage.</summary>
    internal sealed class WorldFoliageModule : IMcpModule, IMcpModuleRules
    {
        private const string Menu = WorldToolsWindow.WorldMenu + "Foliage/";

        private static readonly Dictionary<string, JObject> _annotations = new Dictionary<string, JObject>
        {
            ["world/foliage_build"]  = Annotations("Build The Leaf Meshes", readOnly: false, destructive: false, idempotent: true, openWorld: false),
            ["world/foliage_sway"]   = Annotations("Check The Leaves' Boxes Against The Wind", readOnly: true, destructive: false, idempotent: true, openWorld: false),
            ["world/foliage_report"] = Annotations("What The Leaf Meshes Carry", readOnly: true, destructive: false, idempotent: true, openWorld: false),
        };

        public IReadOnlyDictionary<string, JObject> Annotations => _annotations;
        public IReadOnlyDictionary<string, (string when, Func<JObject, bool> defers)> Deferring { get; } =
            new Dictionary<string, (string when, Func<JObject, bool> defers)>();
        public IEnumerable<string> SceneWriters => new[] { "world/foliage_build" };

        private static JObject Returns(JObject tool, string returns) { tool["returns"] = returns; return tool; }

        private static JObject Props(JObject extra = null)
        {
            var props = new JObject { ["settings"] = Str("Path of the foliage settings asset (default: the only one in the project)") };
            if (extra != null) foreach (var p in extra.Properties()) props[p.Name] = p.Value;
            return props;
        }

        public IEnumerable<JObject> Tools()
        {
            yield return Returns(T("world_foliage_build", "world/foliage_build",
                "Make the scene's growth from the settings' model: one mesh asset and one renderer an area, in world " +
                "space, on the settings' material. The model's uv layers hold the leaf sheet (uv0), sway in metres and " +
                "phase (uv1), the root's x and z (uv2), the root's y and the kind (uv3); the mesh that is written holds " +
                "uv0 and uv1 as four numbers (sway, phase, 0 for no probe anchor, 1 for a solid part), which is what the " +
                "foliage shader reads. A plant of the settings' wallKinds without a collider within wallReach of its " +
                "root, and one of the groundKinds without a collider under its root, is left out. A mesh's box is wider " +
                "than its vertices by swayPad on every side. The renderers cast and receive shadows, blend reflection " +
                "probes, take light probes only where no light volume lights them, and carry no static flag but Occludee " +
                "Static: an area the call makes gets it, and on an area that is there it is left as it is, since the " +
                "occlusion step takes it from a renderer too long to be culled by its box. An area that is so already " +
                "is not touched; an object under the root and a mesh in the folder that no area names are removed. " +
                "With write false nothing is changed and the answer lists what differs.",
                Schema(null, Props(new JObject { ["write"] = Bool("Change the scene and the mesh assets (default true)") }))),
                "{written, identical, changes, renderers, triangles, withoutWall, withoutGround, areas[{area, mesh, triangles, withoutWall, withoutGround, differs[]}], removed[], strayMeshes[], text}");

            yield return Returns(T("world_foliage_sway", "world/foliage_sway",
                "Whether every leaf mesh under the settings' root has a box wider than its vertices by more than the " +
                "wind moves them: the largest sway weight of the mesh (uv1's first number, metres) times the material's " +
                "wind strength, the settings' swayPeak and strongestGain, against the least margin of the box. A leaf " +
                "that leaves its box is culled while it is in view. The text begins with ok or FAULT.",
                Schema(null, Props())),
                "{ok, meshes, largestSway, leastMargin, faults[], each[{name, sway, widerBy}], text}");

            yield return Returns(T("world_foliage_report", "world/foliage_report",
                "What the leaf meshes under the settings' root carry: triangles, how many numbers uv1 holds, the " +
                "largest sway, probe anchor and solid mark, the box; and how many triangles lie in each tile of the " +
                "leaf sheet (the settings' sheetColumns and sheetRows, the top row first).",
                Schema(null, Props())),
                "{root, meshes[{name, triangles, uv1Numbers, maxSway, maxAnchor, maxSolid, box}], triangles, sheet{columns, rows}, tiles[], text}");
        }

        public bool TryHandle(string path, JObject p, out string result)
        {
            using var progress = _annotations.ContainsKey(path) ? WorldProgress.ForEndpoint(path) : null;
            result = null;
            if (!_annotations.ContainsKey(path)) return false;
            var settings = WorldToolsSettings.Find<WorldFoliageSettings>(p, out string error);
            if (settings == null) { result = MCPEnvelope.Error(error, McpReason.NotFound, false); return true; }
            switch (path)
            {
                case "world/foliage_build": result = WorldFoliage.Build(settings, p["write"]?.Value<bool>() ?? true); break;
                case "world/foliage_sway": result = WorldFoliage.Sway(settings); break;
                default: result = WorldFoliage.Report(settings); break;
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

        [MenuItem(Menu + "Build The Leaf Meshes", false, 20)]
        private static void BuildMenu() => Say("world/foliage_build", new JObject());

        [MenuItem(Menu + "Compare The Scene With The Model", false, 21)]
        private static void CompareMenu() => Say("world/foliage_build", new JObject { ["write"] = false });

        [MenuItem(Menu + "Check The Boxes Against The Wind", false, 40)]
        private static void SwayMenu() => Say("world/foliage_sway", new JObject());

        [MenuItem(Menu + "Say What The Meshes Carry", false, 41)]
        private static void ReportMenu() => Say("world/foliage_report", new JObject());

        [MenuItem(Menu + "Select Settings", false, 60)]
        private static void SelectMenu()
        {
            var settings = WorldToolsSettings.Find<WorldFoliageSettings>(null, out string error);
            if (settings == null) { Debug.LogWarning("[World Tools] " + error); return; }
            Selection.activeObject = settings;
            EditorGUIUtility.PingObject(settings);
        }
    }
}
