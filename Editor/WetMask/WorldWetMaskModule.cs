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
    /// <summary>The world/wet_mask_* endpoints and the menu items under OTT Labs > World Tools > Wet Mask.</summary>
    internal sealed class WorldWetMaskModule : IMcpModule, IMcpModuleRules
    {
        private const string Menu = WorldToolsWindow.WorldMenu + "Wet Mask/";

        private static readonly Dictionary<string, JObject> _annotations = new Dictionary<string, JObject>
        {
            ["world/wet_mask_bake"] = Annotations("Bake A Wet Mask From The Scene", readOnly: false, destructive: true, idempotent: true, openWorld: false),
            ["world/wet_mask_probe"] = Annotations("What Stops The Rain Over A Place", readOnly: true, destructive: false, idempotent: true, openWorld: false),
        };

        public IReadOnlyDictionary<string, JObject> Annotations => _annotations;
        public IReadOnlyDictionary<string, (string when, Func<JObject, bool> defers)> Deferring { get; } =
            new Dictionary<string, (string when, Func<JObject, bool> defers)>();
        public IEnumerable<string> SceneWriters => new string[0];

        private static JObject Returns(JObject tool, string returns) { tool["returns"] = returns; return tool; }

        public IEnumerable<JObject> Tools()
        {
            yield return Returns(T("world_wet_mask_bake", "world/wet_mask_bake",
                "Bake the wet mask of the settings' surfaces from the scene: R moss (at the settings' sources, out of " +
                "corners, in patches on exposed ledges and walls), G rain exposure (the share of eight rain directions, " +
                "from the rain material's winds, whose drop reaches the texel past what stops rain), B puddle depth (two " +
                "noise fields, corners, dried stains, low spots; only where rain reaches a floor), A nearness of a " +
                "corner between floor and wall. The mask lies in the first or second uv set of the surfaces, or over " +
                "world x and z seen from above. Bake again after the surfaces, what stands over them, the plants or the " +
                "rain's wind changed. With write false nothing is written. Either way the answer compares the bake with " +
                "the mask on disk (or the file named in compare), texel by texel on the surfaces.",
                Schema(null, new JObject
                {
                    ["settings"]   = Str("Path of the wet mask settings asset (default: the only one in the project)"),
                    ["write"]      = Bool("Write the mask and set its import settings (default true)"),
                    ["size"]       = Int("Side of the mask in texels (default: the settings')"),
                    ["compare"]    = Str("A mask of the same size to compare the bake with, relative to the project folder (default: the mask on disk)"),
                    ["difference"] = Str("Where a picture of the compared exposure is written: grey where both agree (lighter: open), red where this bake is covered and the file open, blue the other way round"),
                })),
                "{path, size, surfaces, texels, squareMetres, centimetresATexel, exposureMean, mossMean, mossOverHalf, floorTexels, floorUnderWaterAtHalf, " +
                "inACorner, rainDirections, blockingTriangles, rainBufferCells, cornerSolids, mossSources, lowSpots, against{file, sizes? | moss{meanDifference, " +
                "within0.1}, exposure{...}, puddle{...}, corner{...}, exposureAtHalf{bothOpen, bothCovered, openHereCoveredInTheFile, " +
                "coveredHereOpenInTheFile}, difference?}?, identical, written, importSettingsSet?, seconds}");

            yield return Returns(T("world_wet_mask_probe", "world/wet_mask_probe",
                "Why a place of a wet mask is dry or wet: for each place, the point of the mask's surfaces it lies on, and " +
                "for each of the eight rain directions whether its drop arrives, and if not, which renderer stops it and " +
                "how far above the surface. A place is world x and z for a mask seen from above, u and v for a mask in " +
                "a uv set. The exposure is that of the middle sample of the texel; the bake takes five. Nothing is written.",
                Schema(new[] { "places" }, new JObject
                {
                    ["settings"] = Str("Path of the wet mask settings asset (default: the only one in the project)"),
                    ["places"]   = new JObject { ["type"] = "array", ["description"] = "Places as [x, z] or [u, v] pairs", ["items"] = new JObject { ["type"] = "array", ["items"] = new JObject { ["type"] = "number" } } },
                    ["size"]     = Int("Side of the mask in texels the places are looked up in (default: the settings')"),
                    ["ways"]     = Bool("List every rain direction of every place (default true); false for many places"),
                })),
                "{size, cell, places[{place[2], onASurface, at[3]?, exposure?, stoppedBy[] (renderers, the one that stops most first)?, " +
                "ways[{drift[2], weight, open, stoppedBy?, metresAbove?}]?}]}");
        }

        public bool TryHandle(string path, JObject p, out string result)
        {
            using var progress = _annotations.ContainsKey(path) ? WorldProgress.ForEndpoint(path) : null;
            if (!_annotations.ContainsKey(path)) { result = null; return false; }
            var settings = WorldToolsSettings.Find<WorldWetMaskSettings>(p, out string error);
            if (settings == null) { result = MCPEnvelope.Error(error, McpReason.NotFound, false); return true; }
            if (path == "world/wet_mask_probe")
            {
                var places = new List<Vector2>();
                if (p["places"] is JArray array)
                    foreach (JToken place in array)
                        if (place is JArray pair && pair.Count >= 2) places.Add(new Vector2(pair[0].Value<float>(), pair[1].Value<float>()));
                result = places.Count == 0
                    ? MCPEnvelope.Error("places is required: [[x, z], ...] or [[u, v], ...]", McpReason.InvalidParams, false)
                    : WorldWetMask.Probe(settings, places, p["size"]?.Value<int>() ?? 0, p["ways"]?.Value<bool>() ?? true);
                return true;
            }
            result = WorldWetMask.Bake(settings, p["write"]?.Value<bool>() ?? true, p["size"]?.Value<int>() ?? 0, p["compare"]?.ToString(), p["difference"]?.ToString());
            return true;
        }

        // ------------------------------------------------------------------ menu

        [MenuItem(Menu + "Compare A Bake With The Mask", false, 20)]
        private static void CompareMenu() => Run(new JObject { ["write"] = false });

        [MenuItem(Menu + "Bake", false, 21)]
        private static void BakeMenu() => Run(new JObject());

        [MenuItem(Menu + "Select Settings", false, 40)]
        private static void SelectMenu()
        {
            var settings = WorldToolsSettings.Find<WorldWetMaskSettings>(null, out string error);
            if (settings == null) { Debug.LogWarning("[World Tools] " + error); return; }
            Selection.activeObject = settings;
            EditorGUIUtility.PingObject(settings);
        }

        private static void Run(JObject body)
        {
            var envelope = McpToolClient.CallNow("world/wet_mask_bake", body);
            if (envelope?["success"]?.Value<bool>() == true)
                Debug.Log("[World Tools] world/wet_mask_bake\n" + envelope["result"].ToString(Formatting.Indented));
            else
                Debug.LogError("[World Tools] world/wet_mask_bake: " + envelope?["error"]);
        }
    }
}
