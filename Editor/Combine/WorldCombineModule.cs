using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using OTTLabs.Editor.MCP;
using UnityEditor;
using UnityEngine;
using static OTTLabs.Editor.MCP.OTTLabsMCPSchema;

namespace OTTLabs.Editor.World
{
    /// <summary>The world/combine_* endpoints and their menu items under OTT Labs > World Tools > Static Combine.</summary>
    internal sealed class WorldCombineModule : IMcpModule, IMcpModuleRules
    {
        private const string Menu = WorldToolsWindow.WorldMenu + "Static Combine/";

        private static readonly Dictionary<string, JObject> _annotations = new Dictionary<string, JObject>
        {
            ["world/combine_plan"]    = Annotations("What A Static Combine Would Merge", readOnly: true, destructive: false, idempotent: true, openWorld: false),
            ["world/combine_apply"]   = Annotations("Merge Static Props By Cells", readOnly: false, destructive: false, idempotent: false, openWorld: false),
            ["world/combine_revert"]  = Annotations("Put The Merged Props Back", readOnly: false, destructive: false, idempotent: true, openWorld: false),
            ["world/combine_state"]   = Annotations("Whether The Props Are Merged", readOnly: true, destructive: false, idempotent: true, openWorld: false),
            ["world/combine_inspect"] = Annotations("Look Into A Static Combine", readOnly: true, destructive: false, idempotent: true, openWorld: false),
        };

        public IReadOnlyDictionary<string, JObject> Annotations => _annotations;
        public IReadOnlyDictionary<string, (string when, Func<JObject, bool> defers)> Deferring { get; } =
            new Dictionary<string, (string when, Func<JObject, bool> defers)>();
        public IEnumerable<string> SceneWriters => new[] { "world/combine_apply", "world/combine_revert" };

        private static JObject Returns(JObject tool, string returns) { tool["returns"] = returns; return tool; }

        private static JObject Props(JObject extra = null)
        {
            var props = new JObject { ["settings"] = Str("Path of the static combine settings asset (default: the only one in the project)") };
            if (extra != null) foreach (var p in extra.Properties()) props[p.Name] = p.Value;
            return props;
        }

        public IEnumerable<JObject> Tools()
        {
            yield return Returns(T("world_combine_plan", "world/combine_plan",
                "What world/combine_apply would do, without doing it. Members are the enabled, probe-lit mesh renderers " +
                "under a group's root whose materials are all on the settings' shaders, with no mover on them or above, " +
                "held by no script, no light mesh, no property block, and whole placements only (every level of a LOD " +
                "group qualifies or none). A cell holds the placements of one grid cell that draw alike (probe and shadow " +
                "settings, layer, the strongest reflection probe) and whose light and reflections stay what they were " +
                "when sampled once at the cell's centre. The text lists what was skipped and why, and each group's cells.",
                Schema(null, Props())),
                "{applied: false, slotsBefore, slotsAfter, text}");

            yield return Returns(T("world_combine_apply", "world/combine_apply",
                "Merge the static props by cells: each cell becomes one LOD group under the settings' outRoot whose " +
                "level n is one mesh of every placement's level n, a submesh a material. The sources' renderers go off, " +
                "an object that holds nothing else is tagged EditorOnly, their LOD groups go off, and the record file " +
                "takes what was done. The meshes lie in meshFolder, named by a hash of what they hold; the ones no " +
                "cell uses are deleted. Refused while a record exists: revert first. The scene is marked changed, not saved.",
                Schema(null, Props())),
                "{applied: true, slotsBefore, slotsAfter, text}");

            yield return Returns(T("world_combine_revert", "world/combine_revert",
                "Put every source back as the record says it was (renderer, tag, LOD group, prefab overrides too), remove " +
                "the merged objects and delete the record. Whatever reads the placed props runs reverted: a lightmap bake " +
                "that skips EditorOnly objects, a tool that reads the sources. The scene is marked changed, not saved.",
                Schema(null, Props())),
                "{reverted, text}");

            yield return Returns(T("world_combine_state", "world/combine_state",
                "Whether the props are merged: 'not combined' without a record, 'combined' when every recorded source is " +
                "there and off and every merged object is there, else 'stale: ...' with the counts of what is not.",
                Schema(null, Props())),
                "{state, combined}");

            yield return Returns(T("world_combine_inspect", "world/combine_inspect",
                "A look into a combine, as text. what: 'probes' (for the recorded sources whose path holds fragment: the " +
                "reflection probes Unity blends for the source and for its cell, the light probes' ambient at both " +
                "centres, the share of the probes in its light), 'coverage' (how the renderers without a lightmap take " +
                "their light: from the volumes alone or with their own probe sample mixed in, by area), 'lod_heights' " +
                "(the levels of the LOD groups whose path holds fragment), 'lod_reference' (LOD groups whose reference " +
                "point lies more than tolerance metres from their renderers), 'cell_lod' (a merged cell's LOD group " +
                "against the source groups in its bounds, for the cells whose path holds fragment).",
                Schema(new[] { "what" }, Props(new JObject
                {
                    ["what"]      = Str("probes, coverage, lod_heights, lod_reference or cell_lod"),
                    ["fragment"]  = Str("A part of a hierarchy path (default: empty, which matches every path)"),
                    ["tolerance"] = Num("Metres, for lod_reference (default 0.5)"),
                }))),
                "{what, text}");
        }

        private static string Refused(string text) => MCPEnvelope.Error(text, McpReason.InvalidParams, false);

        private static string Planned(string text, bool apply)
        {
            if (!text.StartsWith("COMBINE ", StringComparison.Ordinal)) return Refused(text);
            Match m = Regex.Match(text, @"near-level slots (\d+) -> (\d+)");
            return MCPJson.Ok(new JObject
            {
                ["applied"] = apply,
                ["slotsBefore"] = m.Success ? int.Parse(m.Groups[1].Value) : 0,
                ["slotsAfter"] = m.Success ? int.Parse(m.Groups[2].Value) : 0,
                ["text"] = text,
            });
        }

        public bool TryHandle(string path, JObject p, out string result)
        {
            using var progress = _annotations.ContainsKey(path) ? WorldProgress.ForEndpoint(path) : null;
            result = null;
            if (!_annotations.ContainsKey(path)) return false;
            var settings = WorldToolsSettings.Find<WorldCombineSettings>(p, out string error);
            if (settings == null) { result = MCPEnvelope.Error(error, McpReason.NotFound, false); return true; }
            error = WorldCombine.Use(settings);
            if (error != null) { result = Refused(error); return true; }
            switch (path)
            {
                case "world/combine_plan": result = Planned(WorldCombine.Report(), false); break;
                case "world/combine_apply": result = Planned(WorldCombine.Apply(), true); break;
                case "world/combine_revert":
                {
                    string text = WorldCombine.Revert();
                    result = text.StartsWith("REFUSED", StringComparison.Ordinal)
                        ? Refused(text)
                        : MCPJson.Ok(new JObject { ["reverted"] = text.StartsWith("reverted", StringComparison.Ordinal), ["text"] = text });
                    break;
                }
                case "world/combine_state":
                {
                    string state = WorldCombine.State();
                    result = MCPJson.Ok(new JObject { ["state"] = state, ["combined"] = state == "combined" });
                    break;
                }
                default:
                {
                    string what = p["what"]?.ToString() ?? "", fragment = p["fragment"]?.ToString() ?? "", text;
                    switch (what)
                    {
                        case "probes": text = WorldCombine.Probes(fragment); break;
                        case "coverage": text = WorldCombine.Coverage(); break;
                        case "lod_heights": text = WorldCombine.LodHeights(fragment); break;
                        case "lod_reference": text = WorldCombine.LodReferenceCheck(p["tolerance"]?.Value<float>() ?? 0.5f); break;
                        case "cell_lod": text = WorldCombine.CellLod(fragment); break;
                        default: result = Refused("what is one of: probes, coverage, lod_heights, lod_reference, cell_lod"); return true;
                    }
                    result = MCPJson.Ok(new JObject { ["what"] = what, ["text"] = text });
                    break;
                }
            }
            return true;
        }

        // ------------------------------------------------------------------ menu

        private static void Say(string path)
        {
            var envelope = McpToolClient.CallNow(path, new JObject());
            if (envelope?["success"]?.Value<bool>() != true) { Debug.LogError("[World Tools] " + path + ": " + envelope?["error"]); return; }
            JObject r = (JObject)envelope["result"];
            Debug.Log("[World Tools] " + path + ": " + (r["text"] ?? r["state"]));
        }

        [MenuItem(Menu + "Say What Would Merge", false, 20)]
        private static void PlanMenu() => Say("world/combine_plan");

        [MenuItem(Menu + "Merge The Props", false, 21)]
        private static void ApplyMenu() => Say("world/combine_apply");

        [MenuItem(Menu + "Put The Props Back", false, 22)]
        private static void RevertMenu() => Say("world/combine_revert");

        [MenuItem(Menu + "Say Whether The Props Are Merged", false, 23)]
        private static void StateMenu() => Say("world/combine_state");

        [MenuItem(Menu + "Select Settings", false, 40)]
        private static void SelectMenu()
        {
            var settings = WorldToolsSettings.Find<WorldCombineSettings>(null, out string error);
            if (settings == null) { Debug.LogWarning("[World Tools] " + error); return; }
            Selection.activeObject = settings;
            EditorGUIUtility.PingObject(settings);
        }
    }
}
