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
    /// <summary>The world/release_gate endpoint and its menu items under OTT Labs > World Tools > Release Gate.</summary>
    internal sealed class WorldGateModule : IMcpModule, IMcpModuleRules
    {
        private const string Menu = WorldToolsWindow.WorldMenu + "Release Gate/";

        private static readonly Dictionary<string, JObject> _annotations = new Dictionary<string, JObject>
        {
            ["world/release_gate"] = Annotations("What Stops A Build Or An Upload", readOnly: true, destructive: false, idempotent: true, openWorld: false),
        };

        public IReadOnlyDictionary<string, JObject> Annotations => _annotations;
        public IReadOnlyDictionary<string, (string when, Func<JObject, bool> defers)> Deferring { get; } =
            new Dictionary<string, (string when, Func<JObject, bool> defers)>();
        public IEnumerable<string> SceneWriters => new string[0];

        public IEnumerable<JObject> Tools()
        {
            JObject tool = T("world_release_gate", "world/release_gate",
                "What stops a test build of the world (errors), what is listed (warnings), what stops a public upload only " +
                "(blockers), and notes. In order: the editor (not in play mode, not compiling, no compile errors, the " +
                "world's scene open); the settings' checksBefore; shaders with errors; the VRChat SDK found and its " +
                "validation; every finding of the settings' audits by its own severity, a waived one as a note with " +
                "its reason; the settings' checksAfter; the GPU memory of what the scene references. A check of the " +
                "settings asks a static editor method or an endpoint and adds a line where its answer meets a case. " +
                "Nothing is changed. It takes as long as its audits and checks, minutes in a large world.",
                Schema(null, new JObject { ["settings"] = Str("Path of the release gate settings asset (default: the only one in the project)") }));
            tool["returns"] = "{ok, errors[], warnings[], blockers[], notes[], audits, seconds}";
            yield return tool;
        }

        public bool TryHandle(string path, JObject p, out string result)
        {
            using var progress = _annotations.ContainsKey(path) ? WorldProgress.ForEndpoint(path) : null;
            if (path != "world/release_gate") { result = null; return false; }
            var settings = WorldToolsSettings.Find<WorldGateSettings>(p, out string error);
            result = settings == null ? MCPEnvelope.Error(error, McpReason.NotFound, false) : WorldGate.Run(settings);
            return true;
        }

        // ------------------------------------------------------------------ menu

        [MenuItem(Menu + "Ask The Gate", false, 20)]
        private static void GateMenu()
        {
            var envelope = McpToolClient.CallNow("world/release_gate", new JObject());
            if (envelope?["success"]?.Value<bool>() != true) { Debug.LogError("[World Tools] world/release_gate: " + envelope?["error"]); return; }
            JObject r = (JObject)envelope["result"];
            string text = "[World Tools] the release gate: " + ((JArray)r["errors"]).Count + " errors, " + ((JArray)r["warnings"]).Count + " warnings, " +
                          ((JArray)r["blockers"]).Count + " upload blockers\n" + r.ToString(Formatting.Indented);
            if (r["ok"]?.Value<bool>() == true) Debug.Log(text);
            else Debug.LogError(text);
        }

        [MenuItem(Menu + "Select Settings", false, 40)]
        private static void SelectMenu()
        {
            var settings = WorldToolsSettings.Find<WorldGateSettings>(null, out string error);
            if (settings == null) { Debug.LogWarning("[World Tools] " + error); return; }
            Selection.activeObject = settings;
            EditorGUIUtility.PingObject(settings);
        }
    }
}
