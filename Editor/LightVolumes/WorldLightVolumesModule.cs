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
    /// <summary>The world/light_volumes_* endpoints and their menu items under OTT Labs > World Tools > Light Volumes.</summary>
    internal sealed class WorldLightVolumesModule : IMcpModule, IMcpModuleRules
    {
        private const string Menu = WorldToolsWindow.WorldMenu + "Light Volumes/";

        private static readonly Dictionary<string, JObject> _annotations = new Dictionary<string, JObject>
        {
            ["world/light_volumes_report"] = Annotations("Light Volume Voxels Report", readOnly: true, destructive: false, idempotent: true, openWorld: false),
            ["world/light_volumes_refill"] = Annotations("Refill Light Volume Voxels", readOnly: false, destructive: true, idempotent: true, openWorld: false),
            ["world/light_volumes_voxel"]  = Annotations("Light Volume Voxel At A Point", readOnly: true, destructive: false, idempotent: true, openWorld: false),
            ["world/light_volumes_atlas"]  = Annotations("Pack The Light Volume Atlas", readOnly: false, destructive: true, idempotent: true, openWorld: false),
        };

        public IReadOnlyDictionary<string, JObject> Annotations => _annotations;
        public IReadOnlyDictionary<string, (string when, Func<JObject, bool> defers)> Deferring { get; } =
            new Dictionary<string, (string when, Func<JObject, bool> defers)>();
        public IEnumerable<string> SceneWriters => new string[0];

        private static JObject Returns(JObject tool, string returns) { tool["returns"] = returns; return tool; }

        private static JObject Props(JObject extra = null)
        {
            var props = new JObject
            {
                ["settings"] = Str("Path of the light volume settings asset (default: the only one in the project)"),
                ["cavity"]   = Num("A hollow inside furniture counts when every surface around it is within this many metres (default: the settings')"),
                ["foliage"]  = Bool("The greenery pass (default: the settings')"),
            };
            if (extra != null) foreach (var p in extra.Properties()) props[p.Name] = p.Value;
            return props;
        }

        private const string VolumeReturns =
            "volumes[{name, size[3], voxels, insideSolids, inCavities, inVoidShells, bySolid[{path, voxels}], readByGreenery, byPlant[{path, voxels}], " +
            "greenery{voxels, tookTheAirsLight, meanBefore, meanAfter, bakedOverAir{p10, p50, p90}, keptTheirOwn, notReached, shells}?";

        public IEnumerable<JObject> Tools()
        {
            yield return Returns(T("world_light_volumes_report", "world/light_volumes_report",
                "The voxels of the baked light volumes that hold no light anyone should read: inside solids, in the hollows " +
                "of furniture, in closed void shells, each counted by the solid it lies in, and the free-air voxels a plant's " +
                "surfaces read, with how much darker than the air around the plant they are. Nothing is written.",
                Schema(null, Props())),
                "{solids, cavity, rooms, " + VolumeReturns + "}], skipped[], seconds}");

            yield return Returns(T("world_light_volumes_refill", "world/light_volumes_refill",
                "Refill those voxels: a voxel inside a solid takes the light of the air on the sides it is near, a voxel a " +
                "plant reads the light of the free air around the plant where it is darker. A voxel that only the outside " +
                "reads never takes light from inside a room of the settings. The result goes into the lightmapper's volume " +
                "textures in place and the light volume atlas is packed again; valid voxels never change, so a second run " +
                "writes nothing. Run it after every bake of the volumes. The shaders in the editor follow a new atlas only " +
                "after a domain reload. With write false nothing is written: the answer says how many voxels differ from " +
                "what the textures hold.",
                Schema(null, Props(new JObject
                {
                    ["write"]       = Bool("Write the textures and pack the atlas (default true)"),
                    ["passes"]      = Int("Rounds in which the voxels deep inside take the mean of their refilled neighbours, 0 to 8 (default: the settings')"),
                    ["outdoorOnly"] = Bool("Write only the voxels read from outside; the rest of the stored refill stays (default false)"),
                    ["atlas"]       = Bool("Pack the atlas after writing (default true)"),
                }))),
                "{written, identical, solids, cavity, rooms, " + VolumeReturns + ", refill{fromTheirSides, fromNeighboursByPass[], left, segments, segmentsBlocked, " +
                "readFromOutsideOnly, indoorSidesKeptOut}, hash, stored{voxelsThatDiffer, largestDifference, largest[{voxel[3], centre[3], kind, difference, lightStored, lightRefilled}]}, written[]?}], skipped[], seconds, atlas?}");

            yield return Returns(T("world_light_volumes_voxel", "world/light_volumes_voxel",
                "The voxel nearest to a world point, in every volume that holds the point: its stored light here and one " +
                "voxel up and down, what each of its six axes hits first (distance, front or back face, the solid), its " +
                "kind, and the side each axis would refill it from with every surface on the way.",
                Schema(new[] { "x", "y", "z" }, Props(new JObject { ["x"] = Num("World x"), ["y"] = Num("World y"), ["z"] = Num("World z") }))),
                "{point[3], voxels[{volume, voxel[3], centre[3], kind, readFromOutsideOnly, inARoom, light{up, here, down (each the three textures' rgba)}, " +
                "axes[{axis[3], distance?, face?, solid?}], distances[6], sides[{axis[3], voxel[3], steps, taken, surfaces[{distance, face, solid}]}]}]}");

            yield return Returns(T("world_light_volumes_atlas", "world/light_volumes_atlas",
                "Ask VRC Light Volumes to pack its atlas again from the volume textures. It writes the asset a few editor " +
                "ticks later.",
                Schema(null, new JObject())),
                "{atlas}");
        }

        public bool TryHandle(string path, JObject p, out string result)
        {
            if (!_annotations.ContainsKey(path)) { result = null; return false; }
            if (path == "world/light_volumes_atlas")
            {
                result = MCPJson.Ok(new JObject { ["atlas"] = WorldLightVolumes.RegenerateAtlas() });
                return true;
            }
            var settings = WorldToolsSettings.Find<WorldLightVolumesSettings>(p, out string error);
            if (settings == null) { result = MCPEnvelope.Error(error, McpReason.NotFound, false); return true; }
            float cavity = p["cavity"]?.Value<float>() ?? settings.cavity;
            bool foliage = p["foliage"]?.Value<bool>() ?? settings.foliage;
            switch (path)
            {
                case "world/light_volumes_report":
                    result = WorldLightVolumes.Run(settings, false, false, 0, cavity, false, foliage, false);
                    break;
                case "world/light_volumes_refill":
                    result = WorldLightVolumes.Run(settings, true, p["write"]?.Value<bool>() ?? true,
                        Mathf.Clamp(p["passes"]?.Value<int>() ?? settings.passes, 0, 8), cavity,
                        p["outdoorOnly"]?.Value<bool>() ?? false, foliage, p["atlas"]?.Value<bool>() ?? true);
                    break;
                default:
                    if (p["x"] == null || p["y"] == null || p["z"] == null) { result = MCPEnvelope.Error("x, y and z are required", McpReason.InvalidParams, false); break; }
                    result = WorldLightVolumes.Voxel(settings, new Vector3(p["x"].Value<float>(), p["y"].Value<float>(), p["z"].Value<float>()), cavity, foliage);
                    break;
            }
            return true;
        }

        // ------------------------------------------------------------------ menu

        [MenuItem(Menu + "Report", false, 20)]
        private static void ReportMenu() => Run("world/light_volumes_report", new JObject());

        [MenuItem(Menu + "Compare A Refill With The Textures", false, 21)]
        private static void CompareMenu() => Run("world/light_volumes_refill", new JObject { ["write"] = false });

        [MenuItem(Menu + "Refill", false, 22)]
        private static void RefillMenu() => Run("world/light_volumes_refill", new JObject());

        [MenuItem(Menu + "Pack The Atlas", false, 23)]
        private static void AtlasMenu() => Run("world/light_volumes_atlas", new JObject());

        [MenuItem(Menu + "Select Settings", false, 40)]
        private static void SelectMenu()
        {
            var settings = WorldToolsSettings.Find<WorldLightVolumesSettings>(null, out string error);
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
