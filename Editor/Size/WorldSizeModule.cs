using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using OTTLabs.Editor.MCP;
using UnityEditor;
using UnityEngine;
using static OTTLabs.Editor.MCP.OTTLabsMCPSchema;

namespace OTTLabs.Editor.World
{
    /// <summary>The size endpoints and their menu items under OTT Labs > World Tools > Size.</summary>
    internal sealed class WorldSizeModule : IMcpModule, IMcpModuleRules
    {
        private const string Menu = WorldToolsWindow.WorldMenu + "Size/";

        private static readonly Dictionary<string, JObject> _annotations = new Dictionary<string, JObject>
        {
            ["world/build_report"]       = Annotations("What The Last Build Holds", readOnly: true, destructive: false, idempotent: true, openWorld: false),
            ["world/size_limits"]        = Annotations("The SDK's Size Limits", readOnly: true, destructive: false, idempotent: true, openWorld: false),
            ["world/size_groups"]        = Annotations("What Each Group Costs In The Download", readOnly: false, destructive: false, idempotent: true, openWorld: false),
            ["world/size_compare"]       = Annotations("Two Builds' Assets Compared", readOnly: true, destructive: false, idempotent: true, openWorld: false),
            ["world/renderer_inventory"] = Annotations("Every Renderer As A Line", readOnly: true, destructive: false, idempotent: true, openWorld: false),
        };

        public IReadOnlyDictionary<string, JObject> Annotations => _annotations;
        public IReadOnlyDictionary<string, (string when, Func<JObject, bool> defers)> Deferring { get; } =
            new Dictionary<string, (string when, Func<JObject, bool> defers)>();
        public IEnumerable<string> SceneWriters => new string[0];

        private static JObject Returns(JObject tool, string returns) { tool["returns"] = returns; return tool; }

        public IEnumerable<JObject> Tools()
        {
            yield return Returns(T("world_build_report", "world/build_report",
                "What the last build of this project holds, from the editor's own report of it: the uncompressed bytes of " +
                "every packed asset, summed by type and by asset, and the shaders. A world's download is the bundle " +
                "file, smaller than this sum. Ask right after a build: any later build of asset bundles replaces the " +
                "report. With out, report.txt (the text) and assets.tsv (bytes, types and path of every asset, largest " +
                "first: what world/size_compare and world/size_groups read) are written into that folder.",
                Schema(null, new JObject
                {
                    ["out"]  = Str("A folder, relative to the project folder, for report.txt and assets.tsv"),
                    ["list"] = Int("How many types, assets and shaders the answer lists at most (default 30)"),
                })),
                "{result, platform, ended, seconds, uncompressedBytes, uncompressedMB, assets, shaders, out, byType[{type, bytes}], largest[{bytes, path}], largestShaders[{bytes, path}], text}");

            yield return Returns(T("world_size_limits", "world/size_limits",
                "The VRChat SDK's content size limits, read from the constants of its assemblies.",
                Schema(null, new JObject())),
                "{limits[{type, name, bytes, mb}], text}");

            yield return Returns(T("world_size_groups", "world/size_groups",
                "What each group of a build's assets costs in the download. The settings' groups sort the assets of a " +
                "build's assets.tsv by type and path; each group is built alone as a bundle with the build's compression " +
                "into the out folder, and its file's size is its share. The shares add up to more than the world's " +
                "bundle, which stores once what groups repeat. Shaders, materials and scenes are left out. It takes as " +
                "long as building those assets; the editor's report of the last build is kept through it.",
                Schema(new[] { "tsv", "out" }, new JObject
                {
                    ["settings"] = Str("Path of the size settings asset (default: the only one in the project)"),
                    ["tsv"]      = Str("A build's assets.tsv, relative to the project folder"),
                    ["out"]      = Str("A folder for the trial bundles, relative to the project folder (outside Assets)"),
                })),
                "{assets, uncompressedBytes, bundleBytes, seconds, out, groups[{name, assets, uncompressedBytes, bundleBytes}], text}");

            yield return Returns(T("world_size_compare", "world/size_compare",
                "Two builds' assets side by side: what grew, shrank, came and went, largest change first, from their " +
                "assets.tsv files.",
                Schema(new[] { "old", "new" }, new JObject
                {
                    ["old"]  = Str("The earlier build: its folder or its assets.tsv, relative to the project folder"),
                    ["new"]  = Str("The later build, likewise"),
                    ["list"] = Int("How many changes the answer lists at most (default 40)"),
                })),
                "{oldBytes, newBytes, deltaBytes, oldAssets, newAssets, changed, added, removed, changes[{deltaBytes, path}]}");

            yield return Returns(T("world_renderer_inventory", "world/renderer_inventory",
                "Every renderer of the active scene as a line of a tab-separated file, the switched-off ones too: path, " +
                "shipped (drawn, and under no EditorOnly tag), static flags, lightmap index, light probe and reflection " +
                "probe usage, shadows, LOD level (-1: in no LOD group), mesh, vertices, triangles, then each slot as " +
                "material|shader|queue. For diffs between two states of a scene, and for sums no audit gives.",
                Schema(new[] { "out" }, new JObject { ["out"] = Str("The file to write, relative to the project folder") })),
                "{renderers, shipped, slots, shippedTriangles, out}");
        }

        public bool TryHandle(string path, JObject p, out string result)
        {
            using var progress = _annotations.ContainsKey(path) ? WorldProgress.ForEndpoint(path) : null;
            switch (path)
            {
                case "world/build_report":       result = WorldSize.BuildReport(p); return true;
                case "world/size_limits":        result = WorldSize.Limits(); return true;
                case "world/size_compare":       result = WorldSize.Compare(p); return true;
                case "world/renderer_inventory": result = WorldSize.Inventory(p); return true;
                case "world/size_groups":
                    var settings = WorldToolsSettings.Find<WorldSizeSettings>(p, out string error);
                    result = settings == null ? MCPEnvelope.Error(error, McpReason.NotFound, false) : WorldSize.Groups(settings, p);
                    return true;
                default: result = null; return false;
            }
        }

        // ------------------------------------------------------------------ menu

        [MenuItem(Menu + "Report The Last Build", false, 20)]
        private static void ReportMenu() => Say("world/build_report");

        [MenuItem(Menu + "Show The SDK's Size Limits", false, 21)]
        private static void LimitsMenu() => Say("world/size_limits");

        [MenuItem(Menu + "Select Settings", false, 40)]
        private static void SelectMenu()
        {
            var settings = WorldToolsSettings.Find<WorldSizeSettings>(null, out string error);
            if (settings == null) { Debug.LogWarning("[World Tools] " + error); return; }
            Selection.activeObject = settings;
            EditorGUIUtility.PingObject(settings);
        }

        private static void Say(string path)
        {
            var envelope = McpToolClient.CallNow(path, new JObject());
            if (envelope?["success"]?.Value<bool>() == true)
                Debug.Log("[World Tools] " + path + "\n" + envelope["result"]?["text"]);
            else
                Debug.LogError("[World Tools] " + path + ": " + envelope?["error"]);
        }
    }
}
