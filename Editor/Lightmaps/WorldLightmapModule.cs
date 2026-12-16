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
    /// <summary>The world/lightmap_* endpoints and their menu items under OTT Labs > World Tools > Lightmaps.</summary>
    internal sealed class WorldLightmapModule : IMcpModule, IMcpModuleRules
    {
        private const string Menu = WorldToolsWindow.WorldMenu + "Lightmaps/";

        private static readonly Dictionary<string, JObject> _annotations = new Dictionary<string, JObject>
        {
            ["world/lightmap_overlaps"] = Annotations("Find Lightmap Texels Two Places Share", readOnly: true, destructive: false, idempotent: true, openWorld: false),
            ["world/lightmap_texels"]   = Annotations("Check The Lightmaps' Texels", readOnly: true, destructive: false, idempotent: true, openWorld: false),
            ["world/lightmap_replay"]   = Annotations("Run Both Atlas Packers On Renderers", readOnly: true, destructive: false, idempotent: true, openWorld: false),
            ["world/lightmap_groups"]   = Annotations("Size And Assign The Lightmap Groups", readOnly: false, destructive: false, idempotent: true, openWorld: false),
        };

        public IReadOnlyDictionary<string, JObject> Annotations => _annotations;
        public IReadOnlyDictionary<string, (string when, Func<JObject, bool> defers)> Deferring { get; } =
            new Dictionary<string, (string when, Func<JObject, bool> defers)>();
        public IEnumerable<string> SceneWriters => new[] { "world/lightmap_groups" };

        private static JObject Returns(JObject tool, string returns) { tool["returns"] = returns; return tool; }

        private static JObject Arr(string description, JObject items) =>
            new JObject { ["type"] = "array", ["description"] = description, ["items"] = items };

        private static JObject Props(JObject extra = null)
        {
            var props = new JObject { ["settings"] = Str("Path of the lightmap settings asset (default: the only one in the project)") };
            if (extra != null) foreach (var p in extra.Properties()) props[p.Name] = p.Value;
            return props;
        }

        public IEnumerable<JObject> Tools()
        {
            yield return Returns(T("world_lightmap_overlaps", "world/lightmap_overlaps",
                "Before a bake: every renderer whose lightmap UVs put two of its charts on the same texels. A texel " +
                "belongs to one place; where two charts cover it the bake writes one light for both, and each shows the " +
                "other's (dark and pale rectangles on a wall). Every lightmapped renderer is rasterised at its " +
                "lightmap's own size with its scale and offset, a renderer the next bake lightmaps for the first time " +
                "on its whole UV square. A chart is what hangs together by shared vertices. Overlaps between renderers " +
                "are the packer's to avoid and are not looked for.",
                Schema(null, new JObject
                {
                    ["root"]        = Str("Only the renderers under this object (default: the whole scene)"),
                    ["pairs"]       = Int("Chart pairs listed for a renderer, the most shared texels first (default 6)"),
                    ["unbakedSize"] = Int("The lightmap size a renderer without a lightmap yet is rasterised at (default 1024)"),
                    ["list"]        = Int("Renderers listed at most (default 100)"),
                })),
                "{ok, checked, withoutLightmapYet, overlapping, sharedTexels, renderers[{path, shared, width, height, lightmapped, chartPairs, " +
                "pairs[{texels, a{min[3], max[3], facing, triangles}, b{...}}]}]}");

            yield return Returns(T("world_lightmap_texels", "world/lightmap_texels",
                "Lightmap texels near square and dense enough, for every Bakery lightmap group of the scene. Each " +
                "member's texels a metre along a texel's longer side and how much taller than wide a texel is, as the " +
                "next bake will pack it (its own UVs, Bakery's own packer or xatlas, each run as Bakery runs it) and as " +
                "the last bake did (the renderer's scale and offset on its lightmap). A fault is a texel longer one way " +
                "than the settings allow, or a member below the settings' share of its group's aim. With baked false " +
                "the prediction is judged (before a bake), with baked true what the last bake gave (after it).",
                Schema(null, Props(new JObject
                {
                    ["baked"] = Bool("Judge what the last bake gave, not what the next will (default false)"),
                    ["list"]  = Int("Members listed for a group at most, the largest first (default 400)"),
                }))),
                "{ok, baked, groups, members, withLightmap, faults[], list[{group, asset, packing, size, aim, members, area, lightmaps[], " +
                "list[{path, next{texelsAMetre, tall}, baked{texelsAMetre, tall}}]}]}");

            yield return Returns(T("world_lightmap_replay", "world/lightmap_replay",
                "Bakery's two atlas packers run on the lightmapped renderers under the given objects at a lightmap " +
                "size, beside the scale and offset each renderer has from the last bake: how the prediction of " +
                "world/lightmap_texels is checked against a bake, and what another packer or size would give.",
                Schema(new[] { "paths", "size" }, new JObject
                {
                    ["paths"] = Arr("Hierarchy paths; every lightmapped renderer under them is a member", Str("Path")),
                    ["size"]  = Int("The lightmap's size in texels"),
                })),
                "{renderers, size, xatlasTexelsAMetre, defaultTexelsAMetre, xatlasFault?, defaultFault?, list[{path, baked[4], xatlas[4], default[4]}]}");

            yield return Returns(T("world_lightmap_groups", "world/lightmap_groups",
                "Give the scene its Bakery lightmap groups: for every group named, an asset in the settings' folder " +
                "with a size and a packer, and a selector on every member that names it. One object keeps its own " +
                "lightmap UVs at the smallest size that reaches the group's aim; several are packed at the smallest " +
                "size that reaches it at the settings' packed share, by Bakery's own packer (square texels) unless " +
                "xatlas is finer by the settings' gain. Which renderer is in which group is the caller's to say; " +
                "without groups the scene's own (by its selectors) are sized again. Nothing else on a renderer is " +
                "changed: whether it takes a lightmap at all is set before this is called. A call that changes nothing " +
                "marks nothing dirty; with write false nothing is changed and the answer says what would be.",
                Schema(null, Props(new JObject
                {
                    ["groups"] = Arr("The groups: {name, members: [a hierarchy path or a renderer's instance id each], size?: a fixed lightmap size, " +
                                     "packing?: \"own\", \"default\" or \"xatlas\"}", new JObject { ["type"] = "object" }),
                    ["write"]  = Bool("Write the assets and the selectors (default true)"),
                    ["prune"]  = Bool("Delete the group assets in the settings' folder that this call does not name (default false)"),
                    ["list"]   = Int("Members without lightmap UVs listed at most (default 100)"),
                }))),
                "{written, identical, groups[{group, asset, created, members, area, size, packing, texelsAMetre, otherPacker, aim, changed[]?}], " +
                "groupsCreated, groupsChanged, selectorsAdded, selectorsChanged, otherGroupsInTheFolder[], otherGroupsRemoved, withoutLightmapUv[]}");
        }

        public bool TryHandle(string path, JObject p, out string result)
        {
            using var progress = _annotations.ContainsKey(path) ? WorldProgress.ForEndpoint(path) : null;
            if (!_annotations.ContainsKey(path)) { result = null; return false; }
            switch (path)
            {
                case "world/lightmap_overlaps":
                    result = WorldLightmapChecks.Overlaps(p["root"]?.ToString(), Mathf.Clamp(p["pairs"]?.Value<int>() ?? 6, 1, 1000),
                        Mathf.Clamp(p["unbakedSize"]?.Value<int>() ?? 1024, 16, 8192), Mathf.Clamp(p["list"]?.Value<int>() ?? 100, 0, 100000));
                    return true;
                case "world/lightmap_replay":
                    if (!(p["paths"] is JArray paths) || paths.Count == 0 || p["size"] == null)
                    {
                        result = MCPEnvelope.Error("paths (an array of hierarchy paths) and size are needed", McpReason.InvalidParams, false);
                        return true;
                    }
                    result = WorldLightmapChecks.Replay(paths, Mathf.Clamp(p["size"].Value<int>(), 16, 8192));
                    return true;
            }
            var settings = WorldToolsSettings.Find<WorldLightmapSettings>(p, out string error);
            if (settings == null) { result = MCPEnvelope.Error(error, McpReason.NotFound, false); return true; }
            if (path == "world/lightmap_texels")
                result = WorldLightmapChecks.Texels(settings, p["baked"]?.Value<bool>() ?? false, Mathf.Clamp(p["list"]?.Value<int>() ?? 400, 0, 100000));
            else
                result = WorldLightmapGroups.Assign(settings, p["groups"] as JArray, p["write"]?.Value<bool>() ?? true, p["prune"]?.Value<bool>() ?? false,
                    Mathf.Clamp(p["list"]?.Value<int>() ?? 100, 0, 100000));
            return true;
        }

        // ------------------------------------------------------------------ menu

        [MenuItem(Menu + "Check: Texels Two Places Share", false, 20)]
        private static void OverlapsMenu() => Run("world/lightmap_overlaps", new JObject());

        [MenuItem(Menu + "Check: Texels Of The Next Bake", false, 21)]
        private static void NextMenu() => Run("world/lightmap_texels", new JObject { ["list"] = 0 });

        [MenuItem(Menu + "Check: Texels Of The Last Bake", false, 22)]
        private static void BakedMenu() => Run("world/lightmap_texels", new JObject { ["baked"] = true, ["list"] = 0 });

        [MenuItem(Menu + "Compare: What Sizing The Groups Again Would Change", false, 30)]
        private static void CompareMenu() => Run("world/lightmap_groups", new JObject { ["write"] = false });

        [MenuItem(Menu + "Size The Scene's Groups Again", false, 31)]
        private static void GroupsMenu() => Run("world/lightmap_groups", new JObject());

        [MenuItem(Menu + "Select Settings", false, 40)]
        private static void SelectMenu()
        {
            var settings = WorldToolsSettings.Find<WorldLightmapSettings>(null, out string error);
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
