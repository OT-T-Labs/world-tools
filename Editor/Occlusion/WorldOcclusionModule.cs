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
    /// <summary>The world/occlusion_* endpoints and their menu items under OTT Labs > World Tools > Occlusion.</summary>
    internal sealed class WorldOcclusionModule : IMcpModule, IMcpModuleRules
    {
        private const string Menu = WorldToolsWindow.WorldMenu + "Occlusion/";

        private static readonly Dictionary<string, JObject> _annotations = new Dictionary<string, JObject>
        {
            ["world/occlusion_prepare"]  = Annotations("Occlusion Flags, Area And Values", readOnly: false, destructive: false, idempotent: true, openWorld: false),
            ["world/occlusion_state"]    = Annotations("Whether The Occlusion Bake Is Current", readOnly: true, destructive: false, idempotent: true, openWorld: false),
            ["world/occlusion_bake"]     = Annotations("Bake Occlusion Culling", readOnly: false, destructive: true, idempotent: false, openWorld: false),
            ["world/occlusion_scan"]     = Annotations("Look For False Culls", readOnly: false, destructive: false, idempotent: true, openWorld: false),
            ["world/occlusion_inside"]   = Annotations("Eyes Inside Solid Architecture", readOnly: true, destructive: false, idempotent: true, openWorld: false),
            ["world/occlusion_blockers"] = Annotations("Occluders Between An Eye And A Box", readOnly: true, destructive: false, idempotent: true, openWorld: false),
        };

        public IReadOnlyDictionary<string, JObject> Annotations => _annotations;
        public IReadOnlyDictionary<string, (string when, Func<JObject, bool> defers)> Deferring { get; } =
            new Dictionary<string, (string when, Func<JObject, bool> defers)>();
        public IEnumerable<string> SceneWriters => new[] { "world/occlusion_prepare", "world/occlusion_bake" };

        private static JObject Returns(JObject tool, string returns) { tool["returns"] = returns; return tool; }

        private static JObject Props(JObject extra = null)
        {
            var props = new JObject { ["settings"] = Str("Path of the occlusion settings asset (default: the only one in the project)") };
            if (extra != null) foreach (var p in extra.Properties()) props[p.Name] = p.Value;
            return props;
        }

        public IEnumerable<JObject> Tools()
        {
            yield return Returns(T("world_occlusion_prepare", "world/occlusion_prepare",
                "Set what an occlusion bake reads, by the settings. Every renderer of the active scene: one whose bounds " +
                "are hugeFrom metres long or longer loses both occlusion flags; one that the occluder rules name and " +
                "whose materials are all solid becomes occluder and occludee; any other loses the occluder flag and " +
                "keeps its occludee flag as it is. One that the settings' neverCulled names (path prefixes) loses the " +
                "occludee flag and is not culled by its box at run time either (Dynamic Occlusion off): what is seen " +
                "through an opening the occluders' meshes do not have. An occluder with faces in one of the settings' " +
                "openings (boxes) loses the occluder flag to a stand-in: a copy of its mesh in world space without " +
                "what lies in the boxes, a mesh asset in standInFolder on an object under standInRoot that is tagged " +
                "EditorOnly, occludes and is never drawn. The Occlusion Area (a root object, EditorOnly) spans the settings' " +
                "volume, and Umbra's three values are the settings'. A scene that is so already is not touched; with " +
                "write false nothing is changed and the answer lists what would be.",
                Schema(null, Props(new JObject
                {
                    ["write"] = Bool("Change the scene (default true)"),
                    ["list"]  = Int("How many renderers whose flags change the answer lists at most (default 30)"),
                }))),
                "{written, identical, occluders, occludees, flagsChanged, hugeCleared, hugeFrom, neverCulled, neverCulledChanged, standIns[{occluder, standIn, mesh, triangles, cutTriangles, areaOpened, differs[]}], standInsChanged, area{name, made, min[3], max[3], changes[]}, " +
                "values{smallestOccluder, smallestHole, backfaceThreshold, changes[{name, from, to}]}, changed[{path, from, to}]}");

            yield return Returns(T("world_occlusion_state", "world/occlusion_state",
                "Whether the baked occlusion data fits the scene: missing (the saved scene points at no data), stale (the " +
                "scene is not what the recorded bake read) or current. The fingerprint is a hash of every renderer " +
                "that is drawn and carries an occlusion flag (path, flags, bounds to the centimetre), the areas and " +
                "Umbra's values; the settings' record holds the one of the last bake, with what its false-cull scan " +
                "found.",
                Schema(null, Props())),
                "{state, data, dataBytes, dataWrittenUtc, fingerprint, recordPath, recorded, recordedDate, scanComplete, rendered, scanHits, falseCulls}");

            yield return Returns(T("world_occlusion_bake", "world/occlusion_bake",
                "Bake occlusion culling: what world/occlusion_prepare does, a save of the scene, Umbra's computation " +
                "(the call answers when it is through), a second save, and the proof that the saved scene points at " +
                "data written by this bake. The settings' record takes the bake's fingerprint and loses the scan of " +
                "the bake before: look for false culls next (world/occlusion_scan). Saves the active scene twice.",
                Schema(null, Props())),
                "{baked, seconds, data, dataBytes, fingerprint, record, prepare{...}}");

            yield return Returns(T("world_occlusion_scan", "world/occlusion_scan",
                "Look for what the baked data hides in plain view. A slice of the poses (from, count; at most 400 a " +
                "call) is rendered small with culling off and on by the MCP server's audit/false_culls; every view " +
                "that differs is rendered again three times at one shader time, off, on, off, with the settings' " +
                "hideWhenConfirming hidden, and counts as a false cull from minPixels pixels on that agree between " +
                "the two renders without culling and differ in the one with it. Answer next is the pose to go on " +
                "from (a call renders fewer poses than asked when its time runs out), done whether all are through. " +
                "Poses must stand in the open: a view from inside a wall sees rooms through their back faces, which " +
                "the bake may hide rightly (world/occlusion_inside tells). With record the outcome is added to the " +
                "settings' record, a call from pose 0 starting its tally anew; nothing is recorded when the scene is " +
                "not what the recorded bake read.",
                Schema(null, Props(new JObject
                {
                    ["poses"]     = ArrAny("The poses: each [x, y, z] or {position: [x, y, z], yaw, pitch}"),
                    ["posesPath"] = Str("Instead of poses: a JSON file, relative to the project folder, that is such a list or holds one under \"poses\" (and may hold \"about\")"),
                    ["from"]      = Int("The first pose of this call (default 0)"),
                    ["count"]     = Int("How many poses this call takes (default 300, at most 400)"),
                    ["budgetMs"]  = Int("The longest the small views of this call may take (default and most 120000)"),
                    ["record"]    = Bool("Add the outcome to the settings' record (default false)"),
                    ["about"]     = Any("With record, at pose 0: an object whose values are kept in the record beside the tally (how the poses were made)"),
                }))),
                "{from, count, rendered, next, total, done, hits, unconfirmed, msPerPose, recorded, note?, confirmed[{path, position[3], yaw, pitch, scanPixels, pixels, message}]}");

            yield return Returns(T("world_occlusion_inside", "world/occlusion_inside",
                "Whether eyes stand in the open or inside solid architecture: 26 rays from each eye against the " +
                "occluders, back faces hit; the share of the rays that meet a back face first, or -1 where no ray " +
                "meets anything. An eye above the limit stands in a wall, in a pier or under a floor, and is no place " +
                "to look for false culls from.",
                Schema(new[] { "eyes" }, Props(new JObject
                {
                    ["eyes"]  = ArrAny("The positions: [[x, y, z], ...] or one flat list of numbers"),
                    ["limit"] = Num("The share above which an eye counts as inside (default: the settings' insideLimit, 0.25 without settings)"),
                }))),
                "{eyes, limit, inside, sawNothing, occluders, shares[]}");

            yield return Returns(T("world_occlusion_blockers", "world/occlusion_blockers",
                "Which occluders stand between an eye and the renderers in a box: rays from the eye to vertices of " +
                "every renderer there that is no occluder itself, against the occluders with back faces hit. An " +
                "occluder met at a back face first is seen from behind: it is not drawn on the screen and still solid " +
                "for the bake, which is how a false cull comes about. openEdges are the edges of its mesh with one " +
                "face only.",
                Schema(new[] { "eye", "box" }, new JObject
                {
                    ["eye"]      = Vec3("The eye, world space"),
                    ["box"]      = Any("The box: {min: [x, y, z], max: [x, y, z]}, [[min], [max]] or six numbers"),
                    ["rays"]     = Int("Rays to each renderer at most (default 64)"),
                    ["examples"] = Int("How many renderers behind an occluder the answer names at most (default 10)"),
                })),
                "{eye[3], rays, clear, occluders, blockers[{occluder, backFaceFirst, frontFaceFirst, openEdges, behind[{face, path, hit[3], triangle}]}]}");
        }

        public bool TryHandle(string path, JObject p, out string result)
        {
            using var progress = _annotations.ContainsKey(path) ? WorldProgress.ForEndpoint(path) : null;
            if (!_annotations.ContainsKey(path)) { result = null; return false; }
            if (path == "world/occlusion_blockers")
            {
                result = WorldOcclusionProbe.Blockers(p);
                return true;
            }
            // the eyes' test reads the scene's flags alone: settings are asked for the limit only, and may be missing
            if (path == "world/occlusion_inside" && p["limit"] != null)
            {
                result = WorldOcclusionProbe.Inside(p, p["limit"].Value<float>());
                return true;
            }
            var settings = WorldToolsSettings.Find<WorldOcclusionSettings>(p, out string error);
            if (settings == null)
            {
                result = path == "world/occlusion_inside" && p["settings"] == null
                    ? WorldOcclusionProbe.Inside(p, 0.25f)
                    : MCPEnvelope.Error(error, McpReason.NotFound, false);
                return true;
            }
            switch (path)
            {
                case "world/occlusion_prepare": result = WorldOcclusion.Prepare(settings, p["write"]?.Value<bool>() ?? true, Mathf.Clamp(p["list"]?.Value<int>() ?? 30, 0, 5000)); break;
                case "world/occlusion_state":   result = WorldOcclusion.State(settings); break;
                case "world/occlusion_bake":    result = WorldOcclusion.Bake(settings); break;
                case "world/occlusion_scan":    result = WorldOcclusionScan.Scan(settings, p); break;
                default:                        result = WorldOcclusionProbe.Inside(p, settings.insideLimit); break;
            }
            return true;
        }

        // ------------------------------------------------------------------ menu

        [MenuItem(Menu + "Say Whether The Bake Is Current", false, 20)]
        private static void StateMenu() => Run("world/occlusion_state", new JObject());

        [MenuItem(Menu + "Compare Flags, Area And Values With The Settings", false, 21)]
        private static void CompareMenu() => Run("world/occlusion_prepare", new JObject { ["write"] = false });

        [MenuItem(Menu + "Set Flags, Area And Values", false, 22)]
        private static void PrepareMenu() => Run("world/occlusion_prepare", new JObject());

        [MenuItem(Menu + "Bake", false, 30)]
        private static void BakeMenu()
        {
            if (EditorUtility.DisplayDialog("Occlusion bake", "Set the occlusion flags, the area and Umbra's values, save the scene and bake occlusion culling? " +
                                            "The editor is busy until it is through.", "Bake", "Cancel"))
                Run("world/occlusion_bake", new JObject());
        }

        [MenuItem(Menu + "Select Settings", false, 40)]
        private static void SelectMenu()
        {
            var settings = WorldToolsSettings.Find<WorldOcclusionSettings>(null, out string error);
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
