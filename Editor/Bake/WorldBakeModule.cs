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
    /// <summary>The world/bake_* endpoints and their menu items under OTT Labs > World Tools > Bake.</summary>
    internal sealed class WorldBakeModule : IMcpModule, IMcpModuleRules
    {
        private const string Menu = WorldToolsWindow.WorldMenu + "Bake/";

        private static readonly Dictionary<string, JObject> _annotations = new Dictionary<string, JObject>
        {
            ["world/bake_settings"] = Annotations("Give Bakery The World's Values", readOnly: false, destructive: false, idempotent: true, openWorld: false),
            ["world/bake_run"]      = Annotations("Run A Lightmap Bake With Its Follow-Up", readOnly: false, destructive: true, idempotent: false, openWorld: false),
            ["world/bake_verify"]   = Annotations("Check That A Bake Wrote Its Lightmaps", readOnly: true, destructive: false, idempotent: true, openWorld: false),
        };

        public IReadOnlyDictionary<string, JObject> Annotations => _annotations;
        public IReadOnlyDictionary<string, (string when, Func<JObject, bool> defers)> Deferring { get; } =
            new Dictionary<string, (string when, Func<JObject, bool> defers)>();
        public IEnumerable<string> SceneWriters => new[] { "world/bake_settings", "world/bake_run" };

        private static JObject Returns(JObject tool, string returns) { tool["returns"] = returns; return tool; }

        private static JObject Props(JObject extra = null)
        {
            var props = new JObject { ["settings"] = Str("Path of the bake settings asset (default: the only one in the project)") };
            if (extra != null) foreach (var p in extra.Properties()) props[p.Name] = p.Value;
            return props;
        }

        public IEnumerable<JObject> Tools()
        {
            yield return Returns(T("world_bake_settings", "world/bake_settings",
                "Give Bakery the values the world bakes with: every field of the scene's Bakery storage that the bake " +
                "settings name takes its value there (a field that is not named keeps its own), and, when the graphics " +
                "card's name contains the settings' text, Bakery's record of what the card runs takes the settings' " +
                "values: a bake started without Bakery's dialogs does not find that out by itself. The scene's storage " +
                "is made when missing. A scene that holds the values already is not touched; with write false nothing " +
                "is changed and the answer lists what would be.",
                Schema(null, Props(new JObject { ["write"] = Bool("Change the storages (default true)") }))),
                "{written, identical, storage, storageMade, values, changed[{name, from, to}], card{name, recordApplies, changed[{name, from, to}]}}");

            yield return Returns(T("world_bake_run", "world/bake_run",
                "Start a full Bakery bake with everything around it, as one editor pipeline (pipeline/run of the OTT " +
                "Labs MCP server: it runs in the editor, survives domain reloads, and pipeline/status {id} says where it " +
                "is). In order: not in play mode and no bake running; the world's `before` steps; no lightmap texel " +
                "shared by two places; the world's `setUp` steps; the texels of the next bake near square and dense " +
                "enough; the lights' samples clamped; save; the bake; every lightmap the scene shows rewritten and no " +
                "launch failure in the log; the light volume atlas (packed again when the bake's own packing was lost) " +
                "and the refill of the voxels inside solids; a domain reload; the reflection probes; the world's " +
                "`afterBake` steps; the vertex AO; the world's `last` steps; save; the baked texels. The run stops at " +
                "the first step that fails, and nothing is saved after a bake that did not write its lightmaps: open " +
                "the saved scene again then. With followUpOnly only what comes after a bake runs (for a bake that ran " +
                "some other way), with dryRun nothing runs and the answer holds the resolved steps. Do not touch the " +
                "editor while a bake runs.",
                Schema(null, Props(new JObject
                {
                    ["followUpOnly"] = Bool("Only the steps after a bake (default false)"),
                    ["dryRun"]       = Bool("Validate and answer the steps without running them (default false)"),
                }))),
                "{id, steps, status, note, followUpOnly, names[]}; dryRun: {dryRun, steps[], resolved, errors[], followUpOnly, names[]}");

            yield return Returns(T("world_bake_verify", "world/bake_verify",
                "Whether a bake wrote its lightmaps: every lightmap file the scene shows (colour, direction, shadow " +
                "mask) must have been written at or after the given moment. Bakery's \"rendering finished\" alone " +
                "proves nothing: a bake that fails to launch leaves the old files. Fails when a file is older, or when " +
                "the scene shows no lightmap at all.",
                Schema(new[] { "since" }, new JObject { ["since"] = Str("The moment the bake was started, as an ISO time (in a pipeline: ${start})") })),
                "{lightmaps, files, rewritten, oldestUtc, since, stale[]}");
        }

        public bool TryHandle(string path, JObject p, out string result)
        {
            using var progress = _annotations.ContainsKey(path) ? WorldProgress.ForEndpoint(path) : null;
            if (!_annotations.ContainsKey(path)) { result = null; return false; }
            if (path == "world/bake_verify")
            {
                result = WorldBake.Verify(p["since"]?.ToString());
                return true;
            }
            var settings = WorldToolsSettings.Find<WorldBakeSettings>(p, out string error);
            if (settings == null) { result = MCPEnvelope.Error(error, McpReason.NotFound, false); return true; }
            result = path == "world/bake_run"
                ? WorldBake.Run(settings, p["followUpOnly"]?.Value<bool>() ?? false, p["dryRun"]?.Value<bool>() ?? false)
                : WorldBake.Settings(settings, p["write"]?.Value<bool>() ?? true);
            return true;
        }

        // ------------------------------------------------------------------ menu

        [MenuItem(Menu + "Compare Bakery's Values With The Settings", false, 20)]
        private static void CompareMenu() => Run("world/bake_settings", new JObject { ["write"] = false });

        [MenuItem(Menu + "Give Bakery The Settings' Values", false, 21)]
        private static void SettingsMenu() => Run("world/bake_settings", new JObject());

        [MenuItem(Menu + "Show The Steps Of A Bake", false, 30)]
        private static void StepsMenu() => Run("world/bake_run", new JObject { ["dryRun"] = true });

        [MenuItem(Menu + "Run A Full Bake", false, 31)]
        private static void BakeMenu()
        {
            if (EditorUtility.DisplayDialog("Full bake", "Save the scene, bake every lightmap, light probe and light volume with Bakery and run the follow-up? " +
                                            "The editor is busy until it is through.", "Bake", "Cancel"))
                Run("world/bake_run", new JObject());
        }

        [MenuItem(Menu + "Run The Follow-Up Of A Bake", false, 32)]
        private static void FollowUpMenu() => Run("world/bake_run", new JObject { ["followUpOnly"] = true });

        [MenuItem(Menu + "Select Settings", false, 40)]
        private static void SelectMenu()
        {
            var settings = WorldToolsSettings.Find<WorldBakeSettings>(null, out string error);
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
