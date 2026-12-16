using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using OTTLabs.Editor.MCP;
using UnityEditor;
using UnityEngine;
using static OTTLabs.Editor.MCP.OTTLabsMCPSchema;

namespace OTTLabs.Editor.World
{
    /// <summary>The world/sky_* and world/reflection_* endpoints and their menu items under OTT Labs > World Tools > Sky And Reflections.</summary>
    internal sealed class WorldSkyModule : IMcpModule, IMcpModuleRules
    {
        private const string Menu = WorldToolsWindow.WorldMenu + "Sky And Reflections/";

        private static readonly Dictionary<string, JObject> _annotations = new Dictionary<string, JObject>
        {
            ["world/sky_apply"]               = Annotations("Put The Sky On The Scene", readOnly: false, destructive: false, idempotent: true, openWorld: false),
            ["world/sky_bake"]                = Annotations("Bake The Sky's Reflection", readOnly: false, destructive: false, idempotent: true, openWorld: false),
            ["world/sky_state"]               = Annotations("What The Sky's Reflection Holds", readOnly: true, destructive: false, idempotent: true, openWorld: false),
            ["world/reflection_probes_setup"] = Annotations("Set Up The Reflection Probes", readOnly: false, destructive: false, idempotent: true, openWorld: false),
            ["world/reflection_anchors"]      = Annotations("Say Which Probe A Renderer Mirrors", readOnly: false, destructive: false, idempotent: true, openWorld: false),
        };

        public IReadOnlyDictionary<string, JObject> Annotations => _annotations;
        public IReadOnlyDictionary<string, (string when, Func<JObject, bool> defers)> Deferring { get; } =
            new Dictionary<string, (string when, Func<JObject, bool> defers)>();
        public IEnumerable<string> SceneWriters => new[] { "world/sky_apply", "world/reflection_probes_setup", "world/reflection_anchors" };

        private static JObject Returns(JObject tool, string returns) { tool["returns"] = returns; return tool; }

        private static JObject Props(JObject extra = null)
        {
            var props = new JObject { ["settings"] = Str("Path of the sky settings asset (default: the only one in the project)") };
            if (extra != null) foreach (var p in extra.Properties()) props[p.Name] = p.Value;
            return props;
        }

        public IEnumerable<JObject> Tools()
        {
            yield return Returns(T("world_sky_apply", "world/sky_apply",
                "Put the settings' sky on the scene: the skybox material, the fog (exponential squared, the settings' " +
                "density, the sky's haze colour times fogOfHaze), the main camera clearing to the skybox, and the " +
                "sky's baked cubemap as the scene's custom reflection. The reflection is baked first when it is missing " +
                "or stale (world/sky_state says how that is judged). A scene that is so already is not touched; with write false nothing " +
                "is changed and the answer lists what differs.",
                Schema(null, Props(new JObject { ["write"] = Bool("Change the scene (default true)") }))),
                "{written, identical, differs[], sky, fogDensity, reflection, baked{...}, text}");

            yield return Returns(T("world_sky_bake", "world/sky_bake",
                "Bake the sky alone into a cubemap with mipmaps: six faces from eyeHeight over the origin, nothing but " +
                "the skybox drawn, the settings' bakeGlobals held meanwhile (a sky without what moves). The faces are " +
                "converted to linear light when storedEncoded is set. The asset is made anew, never written in place: a " +
                "cubemap in use as the scene's reflection would leave every metal black until the scene is loaded " +
                "again; world/sky_apply puts the new one on the scene. The mean luminance of the four side faces goes " +
                "to the settings' horizonMaterials and horizonFile. to: another asset path, for a trial that tells the " +
                "horizon to nobody.",
                Schema(null, Props(new JObject
                {
                    ["size"] = Int("The cubemap's face size, a power of two (default: the settings')"),
                    ["to"]   = Str("Another asset path under Assets than the settings' reflectionPath (default: none)"),
                }))),
                "{path, size, horizon, bottomAsRendered[3], toldTheHorizon, text}");

            yield return Returns(T("world_sky_state", "world/sky_state",
                "What the sky's baked reflection holds: its size, each face's mean colour, the mean luminance of the " +
                "side faces, a hash of every pixel, what the horizon's readers hold, the scene's reflection texture, " +
                "and whether it is stale: a bake leaves a hash of the sky material and of the settings that shape the " +
                "cubemap in the asset's meta file, and the cubemap is stale when they are no longer what was baked; a " +
                "cubemap without that record goes by the two files' times.",
                Schema(null, Props(new JObject { ["of"] = Str("Another cubemap asset than the settings' (default: none)") }))),
                "{path, size, stale, staleJudged, faceMeans{face: [r, g, b]}, horizon, pixelsHash, horizonReaders[{material, value}], sceneReflection, text}");

            yield return Returns(T("world_reflection_probes_setup", "world/reflection_probes_setup",
                "Make the scene's reflection probes what a list says: one a place, by its box, baked, HDR, with box " +
                "projection, clearing to the skybox. A probe of a room outweighs one outdoors (importance 2 against 1) " +
                "and blends over less. A probe under the holder that the list does not name is removed. Probes that " +
                "are so already are not touched; with write false nothing is changed and the answer lists what differs. " +
                "The probes are baked with the scene's lighting.",
                Schema(new[] { "holder", "probes" }, new JObject
                {
                    ["holder"]   = Str("Hierarchy path of the object the probes lie under; it is made when missing"),
                    ["probes"]   = ArrAny("[{name, position: [x, y, z], min: [x, y, z], max: [x, y, z], resolution, outdoors}]: where the probe stands and the box it projects by, world space"),
                    ["indoor"]   = Obj("{importance, blendDistance, farClip} of a room's probe (default 2, 0.5, 80)"),
                    ["outdoor"]  = Obj("{importance, blendDistance, farClip} of a probe outdoors (default 1, 1.5, 400)"),
                    ["nearClip"] = Num("Near clip plane, metres (default 0.1)"),
                    ["write"]    = Bool("Change the scene (default true)"),
                })),
                "{written, identical, probes, outdoors, changes[{probe, differs[]}]}");

            yield return Returns(T("world_reflection_anchors", "world/reflection_anchors",
                "Say which probe a renderer mirrors, where Unity's own choice (the probe the bounds meet best, one a " +
                "renderer) is wrong: a mesh that runs through several places would mirror one room everywhere. set " +
                "names renderers one by one: with a probe the renderer mirrors that probe alone, without one it " +
                "mirrors none (the scene's own reflection) or, with otherwise BlendProbes, what its bounds meet. " +
                "byBox takes every mesh renderer under the given objects: one that lies whole in a room's box (grown " +
                "by margin) mirrors that room's probe, the first that holds it, and any other mirrors none.",
                Schema(new[] { "holder" }, new JObject
                {
                    ["holder"] = Str("Hierarchy path of the object the probes lie under"),
                    ["set"]    = ArrAny("[{renderer: path, probe: name or null, otherwise: Off | BlendProbes}]"),
                    ["byBox"]  = Obj("{under: [paths], rooms: [probe names, in the order they are tried], margin: metres (default 0.5)}"),
                    ["write"]  = Bool("Change the scene (default true)"),
                    ["list"]   = Int("How many changed renderers the answer names at most (default 30)"),
                })),
                "{written, identical, changes, named, inARoom, inNoRoom, notFound[], changed[{renderer, probe}]}");
        }

        public bool TryHandle(string path, JObject p, out string result)
        {
            using var progress = _annotations.ContainsKey(path) ? WorldProgress.ForEndpoint(path) : null;
            result = null;
            if (!_annotations.ContainsKey(path)) return false;
            if (path == "world/reflection_probes_setup") { result = WorldReflectionProbes.Setup(p); return true; }
            if (path == "world/reflection_anchors") { result = WorldReflectionProbes.Anchors(p); return true; }
            var settings = WorldToolsSettings.Find<WorldSkySettings>(p, out string error);
            if (settings == null) { result = MCPEnvelope.Error(error, McpReason.NotFound, false); return true; }
            switch (path)
            {
                case "world/sky_apply": result = WorldSky.Apply(settings, p["write"]?.Value<bool>() ?? true); break;
                case "world/sky_bake": result = WorldSky.Bake(settings, p["size"]?.Value<int>() ?? settings.size, p["to"]?.ToString()); break;
                default: result = WorldSky.State(settings, p["of"]?.ToString()); break;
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

        [MenuItem(Menu + "Put The Sky On The Scene", false, 20)]
        private static void ApplyMenu() => Say("world/sky_apply", new JObject());

        [MenuItem(Menu + "Compare The Scene With The Sky Settings", false, 21)]
        private static void CompareMenu() => Say("world/sky_apply", new JObject { ["write"] = false });

        [MenuItem(Menu + "Bake The Sky's Reflection", false, 40)]
        private static void BakeMenu() => Say("world/sky_bake", new JObject());

        [MenuItem(Menu + "Say What The Reflection Holds", false, 41)]
        private static void StateMenu() => Say("world/sky_state", new JObject());

        [MenuItem(Menu + "Select Settings", false, 60)]
        private static void SelectMenu()
        {
            var settings = WorldToolsSettings.Find<WorldSkySettings>(null, out string error);
            if (settings == null) { Debug.LogWarning("[World Tools] " + error); return; }
            Selection.activeObject = settings;
            EditorGUIUtility.PingObject(settings);
        }
    }
}
