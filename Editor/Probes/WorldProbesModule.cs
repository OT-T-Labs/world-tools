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
    /// <summary>The world/probes_* endpoints and their menu items under OTT Labs > World Tools > Light Probes.</summary>
    internal sealed class WorldProbesModule : IMcpModule, IMcpModuleRules
    {
        private const string Menu = WorldToolsWindow.WorldMenu + "Light Probes/";

        private static readonly Dictionary<string, JObject> _annotations = new Dictionary<string, JObject>
        {
            ["world/probes_setup"]   = Annotations("Set Up The Probe Groups", readOnly: false, destructive: false, idempotent: true, openWorld: false),
            ["world/probes_prepare"] = Annotations("Make Solid Proxies For The Probe Calculation", readOnly: false, destructive: false, idempotent: true, openWorld: false),
            ["world/probes_restore"] = Annotations("Remove The Solid Proxies", readOnly: false, destructive: false, idempotent: true, openWorld: false),
            ["world/probes_clean"]   = Annotations("Remove Probes Inside Geometry", readOnly: false, destructive: true, idempotent: true, openWorld: false),
        };

        public IReadOnlyDictionary<string, JObject> Annotations => _annotations;
        public IReadOnlyDictionary<string, (string when, Func<JObject, bool> defers)> Deferring { get; } =
            new Dictionary<string, (string when, Func<JObject, bool> defers)>();
        public IEnumerable<string> SceneWriters => new[] { "world/probes_setup", "world/probes_clean" };

        private static JObject Returns(JObject tool, string returns) { tool["returns"] = returns; return tool; }

        private static JObject Props(JObject extra = null)
        {
            var props = new JObject { ["settings"] = Str("Path of the light probe settings asset (default: the only one in the project)") };
            if (extra != null) foreach (var p in extra.Properties()) props[p.Name] = p.Value;
            return props;
        }

        public IEnumerable<JObject> Tools()
        {
            yield return Returns(T("world_probes_setup", "world/probes_setup",
                "Make the scene's Magic Light Probes groups what a list of places says: one group a place, made as " +
                "the tool's manager window makes it, standing in the middle of its box with its volume the box's " +
                "size, its spacing the place's (corner probes at the settings' share of it), the settings' " +
                "solidLayers as its collision mask and the settings' groupValues. A group made by code has never " +
                "been drawn by the tool's inspector, which hands a group its compute shaders and its work folder: " +
                "the step hands them over, and clears the marks a calculation that died leaves behind. A group that " +
                "the list does not name is removed; the tool's own root is tagged EditorOnly. The places are " +
                "volumes, or the entries of the settings' area file. lightMeshes: give every Bakery light mesh its " +
                "trace points anew, which a calculation needs and which makes new objects at every call. A group " +
                "that is so already is not touched; with write false nothing is changed and the answer lists what " +
                "differs. The probes themselves are calculated by the tool.",
                Schema(null, Props(new JObject
                {
                    ["volumes"]     = ArrAny("[{name, min: [x, y, z], max: [x, y, z], spacing}]: the places (default: the probeVolumes of the settings' area file)"),
                    ["lightMeshes"] = Bool("Give every Bakery light mesh its trace points anew (default false)"),
                    ["write"]       = Bool("Change the scene (default true)"),
                }))),
                "{written, identical, groups, changes[{group, differs[]}], removed[], toolsRootTagged, lightMeshesWithTracePoints, notOfThisVersion[], text}");

            yield return Returns(T("world_probes_prepare", "world/probes_prepare",
                "Before a light probe calculation (Magic Light Probes): a proxy collider for every opaque renderer the " +
                "calculation would not take for solid, so no probe is placed inside it. The calculation counts a " +
                "collider only when its object is static for the bake and on a layer of its mask, and it switches off " +
                "what is not static while it runs. The proxies stand under one root that is never saved with the scene; " +
                "nothing on the real objects changes. Proxies of an earlier call are removed first.",
                Schema(null, Props())),
                "{proxies, solidsTheCalculationSees, removedBefore, root, area{min[3], max[3]}, byParent[{parent, count}]}");

            yield return Returns(T("world_probes_restore", "world/probes_restore",
                "After the calculation: the proxies are removed and the physics switch for back faces is set to the " +
                "project's value again (the calculation leaves it on).",
                Schema(null, Props())),
                "{removed, queriesHitBackfaces}");

            yield return Returns(T("world_probes_clean", "world/probes_clean",
                "Remove the probes of the settings' group that hold no light anyone should read: inside closed geometry " +
                "(four or more of its six axis rays meet a back face first), inside a closed shell the settings name, or " +
                "within lightRadius of a mesh that emits into the bake (one probe on a lamp lights every tetrahedron it " +
                "is a corner of). A calculation never checks its probes near surfaces, in corners and on edges. With " +
                "write false nothing is changed: the answer says what would go.",
                Schema(null, Props(new JObject
                {
                    ["write"]       = Bool("Write the remaining probes back to the group (default true)"),
                    ["lightRadius"] = Num("Metres round a light mesh in which probes are removed (default: the settings'; 0: none)"),
                    ["list"]        = Int("How many solids, light meshes and removed probes the answer lists at most (default 30)"),
                }))),
                "{written, identical, group, probes, insideClosedGeometry, inClosedShells, onALightMesh, kept, lightRadius, solids, lightMeshes, " +
                "inside[{path, count}], nearLight[{path, count}], removed[{at[3], why, by}]}");
        }

        public bool TryHandle(string path, JObject p, out string result)
        {
            using var progress = _annotations.ContainsKey(path) ? WorldProgress.ForEndpoint(path) : null;
            if (!_annotations.ContainsKey(path)) { result = null; return false; }
            var settings = WorldToolsSettings.Find<WorldProbesSettings>(p, out string error);
            if (settings == null) { result = MCPEnvelope.Error(error, McpReason.NotFound, false); return true; }
            switch (path)
            {
                case "world/probes_setup": result = WorldProbesSetup.Setup(settings, p); break;
                case "world/probes_prepare": result = WorldProbes.Prepare(settings); break;
                case "world/probes_restore": result = WorldProbes.Restore(settings); break;
                default:
                    result = WorldProbes.Clean(settings, Mathf.Max(0f, p["lightRadius"]?.Value<float>() ?? settings.lightRadius), p["write"]?.Value<bool>() ?? true,
                        Mathf.Clamp(p["list"]?.Value<int>() ?? 30, 0, 100000));
                    break;
            }
            return true;
        }

        // ------------------------------------------------------------------ menu

        [MenuItem(Menu + "Make Solid Proxies", false, 20)]
        private static void PrepareMenu() => Run("world/probes_prepare", new JObject());

        [MenuItem(Menu + "Remove Solid Proxies", false, 21)]
        private static void RestoreMenu() => Run("world/probes_restore", new JObject());

        [MenuItem(Menu + "Compare: What A Cleaning Would Remove", false, 30)]
        private static void CompareMenu() => Run("world/probes_clean", new JObject { ["write"] = false });

        [MenuItem(Menu + "Clean", false, 31)]
        private static void CleanMenu() => Run("world/probes_clean", new JObject());

        [MenuItem(Menu + "Select Settings", false, 40)]
        private static void SelectMenu()
        {
            var settings = WorldToolsSettings.Find<WorldProbesSettings>(null, out string error);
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
