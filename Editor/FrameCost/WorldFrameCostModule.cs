using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using OTTLabs.Editor.MCP;
using UnityEditor;
using UnityEngine;
using static OTTLabs.Editor.MCP.OTTLabsMCPSchema;

namespace OTTLabs.Editor.World
{
    /// <summary>The world/frame_* endpoints and their menu items under OTT Labs > World Tools > Frame Cost.</summary>
    internal sealed class WorldFrameCostModule : IMcpModule, IMcpModuleRules
    {
        private const string Menu = WorldToolsWindow.WorldMenu + "Frame Cost/";

        private static readonly Dictionary<string, JObject> _annotations = new Dictionary<string, JObject>
        {
            ["world/frame_time"]   = Annotations("Time A View", readOnly: true, destructive: false, idempotent: true, openWorld: false),
            ["world/frame_census"] = Annotations("What A View Has In Its Frustum", readOnly: true, destructive: false, idempotent: true, openWorld: false),
            ["world/frame_lods"]   = Annotations("Try LOD Distances In Play Mode", readOnly: false, destructive: false, idempotent: true, openWorld: false),
        };

        public IReadOnlyDictionary<string, JObject> Annotations => _annotations;
        public IReadOnlyDictionary<string, (string when, Func<JObject, bool> defers)> Deferring { get; } =
            new Dictionary<string, (string when, Func<JObject, bool> defers)>();
        public IEnumerable<string> SceneWriters => new string[0];

        private static JObject Returns(JObject tool, string returns) { tool["returns"] = returns; return tool; }

        private static JObject Paths(string description) =>
            new JObject { ["type"] = "array", ["description"] = description, ["items"] = new JObject { ["type"] = "string" } };

        private static JObject View(JObject extra)
        {
            var props = new JObject
            {
                ["position"] = Vec3("Where the eye is, world metres"),
                ["yaw"]      = Num("Degrees about the vertical (default 0: along +z)"),
                ["pitch"]    = Num("Degrees down from the level (default 0)"),
                ["fov"]      = Num("Vertical field of view, degrees (default 60)"),
            };
            foreach (var p in extra.Properties()) props[p.Name] = p.Value;
            return props;
        }

        public IEnumerable<JObject> Tools()
        {
            yield return Returns(T("world_frame_time", "world/frame_time",
                "How long one view takes to draw in the editor, in milliseconds a frame: a camera with the main camera's " +
                "settings (HDR, far clip, occlusion culling), MSAA 4 and no post-processing renders the pose in five " +
                "batches, each closed by a one-pixel read back that waits for the graphics card; the median counts. " +
                "CPU culling and draw submission are in the number, the editor's own frame is not, and other programs " +
                "that use the card disturb it: a relative measure, A against B in one sitting. With only, just the " +
                "renderers under those paths draw (what a group costs alone); with hide, those objects are off for the " +
                "call (what a group adds to the whole). Both are put back. Edit mode.",
                Schema(new[] { "position" }, View(new JObject
                {
                    ["width"]  = Int("Width of the target, pixels (default 1920)"),
                    ["height"] = Int("Height of the target, pixels (default 1080)"),
                    ["frames"] = Int("Renders in all, over five batches (default 50)"),
                    ["only"]   = Paths("Hierarchy paths: only the renderers under them draw"),
                    ["hide"]   = Paths("Hierarchy paths of objects that are inactive for the call"),
                }))),
                "{milliseconds, least, most, batches, framesABatch, width, height, onlyRenderers, hidden, settingsOf}");

            yield return Returns(T("world_frame_census", "world/frame_census",
                "What a view has in its frustum, by group: the renderers outside any LOD group (free: no level of " +
                "detail ever takes them away), how many of them are smaller on the screen than small, and the " +
                "renderers of LOD groups that the group shows or does not show at this distance (Unity's rule: the " +
                "group's size over the frustum's height, times the quality settings' LOD bias). A group is the first " +
                "two names of a hierarchy path, three under the paths of deeperUnder. Occlusion is not counted.",
                Schema(new[] { "position" }, View(new JObject
                {
                    ["aspect"]      = Num("Width over height of the view (default 16 / 9)"),
                    ["small"]       = Num("Share of the screen's height under which a free renderer counts as small (default 0.02)"),
                    ["deeperUnder"] = Paths("Hierarchy paths whose children are groups of their own"),
                }))),
                "{lodBias, small, free, freeAndSmall, lodShown, lodNotShown, groups[{group, free, freeAndSmall, lodShown, lodNotShown}]}");

            yield return Returns(T("world_frame_lods", "world/frame_lods",
                "A trial of LOD distances, in play mode only (what it changes goes with play mode). Every LOD group of " +
                "two levels and more gets screen heights: its last level ends at small, medium or large by the group's " +
                "size (under smallUnder metres, under mediumUnder, larger), the levels before it at lod1 and lod2. A " +
                "value left out keeps a group's own. Every trial starts from the groups' own values; reset puts them " +
                "back. A group keeps its own size and reference point through a trial (setting levels makes Unity " +
                "measure a group anew, which would move its changes of level by itself). Without any value nothing changes and the answer is a hash over the heights of all groups, to " +
                "tell two states apart (edit mode too).",
                Schema(null, new JObject
                {
                    ["small"]       = Num("Screen height at which a small group's last level ends"),
                    ["medium"]      = Num("The same for a medium group"),
                    ["large"]       = Num("The same for a large group"),
                    ["lod1"]        = Num("Screen height at which the first level ends"),
                    ["lod2"]        = Num("Screen height at which the second level ends, in groups of three and more"),
                    ["smallUnder"]  = Num("A group smaller than this many metres is small (default 0.8)"),
                    ["mediumUnder"] = Num("A group smaller than this many metres is medium (default 2.5)"),
                    ["reset"]       = Bool("Put every group back to its own values"),
                    ["list"]        = Int("With no value to set: list this many groups with their size and heights (default 0)"),
                    ["offset"]      = Int("The first group of the list (default 0)"),
                })),
                "{groups, changed, hash, reset?, list[{path, metres, heights[]}]?}");
        }

        private static string[] Strings(JToken t) => t is JArray a ? a.Select(x => x.ToString()).Where(x => x.Length > 0).ToArray() : new string[0];

        private static bool Position(JObject p, out Vector3 at)
        {
            at = Vector3.zero;
            if (!(p["position"] is JArray a) || a.Count < 3) return false;
            at = new Vector3(a[0].Value<float>(), a[1].Value<float>(), a[2].Value<float>());
            return true;
        }

        public bool TryHandle(string path, JObject p, out string result)
        {
            using var progress = _annotations.ContainsKey(path) ? WorldProgress.ForEndpoint(path) : null;
            if (!_annotations.ContainsKey(path)) { result = null; return false; }
            if (path == "world/frame_lods")
            {
                bool reset = p["reset"]?.Value<bool>() ?? false;
                bool set = !reset && (p["small"] != null || p["medium"] != null || p["large"] != null || p["lod1"] != null || p["lod2"] != null);
                result = WorldFrameCost.Lods(set, reset, p["small"]?.Value<float>() ?? -1f, p["medium"]?.Value<float>() ?? -1f, p["large"]?.Value<float>() ?? -1f,
                    p["lod1"]?.Value<float>() ?? 0f, p["lod2"]?.Value<float>() ?? 0f, p["smallUnder"]?.Value<float>() ?? 0.8f, p["mediumUnder"]?.Value<float>() ?? 2.5f,
                    Mathf.Clamp(p["list"]?.Value<int>() ?? 0, 0, 100000), Mathf.Max(0, p["offset"]?.Value<int>() ?? 0));
                return true;
            }
            if (!Position(p, out Vector3 at)) { result = MCPEnvelope.Error("position is required: [x, y, z]", McpReason.InvalidParams, false); return true; }
            float yaw = p["yaw"]?.Value<float>() ?? 0f, pitch = p["pitch"]?.Value<float>() ?? 0f, fov = Mathf.Clamp(p["fov"]?.Value<float>() ?? 60f, 1f, 179f);
            if (path == "world/frame_time")
                result = WorldFrameCost.Time(at, yaw, pitch, fov, Mathf.Clamp(p["width"]?.Value<int>() ?? 1920, 16, 8192), Mathf.Clamp(p["height"]?.Value<int>() ?? 1080, 16, 8192),
                    Mathf.Clamp(p["frames"]?.Value<int>() ?? 50, 5, 5000), Strings(p["only"]), Strings(p["hide"]));
            else
                result = WorldFrameCost.Census(at, yaw, pitch, fov, Mathf.Max(0.01f, p["aspect"]?.Value<float>() ?? 16f / 9f), p["small"]?.Value<float>() ?? 0.02f, Strings(p["deeperUnder"]));
            return true;
        }

        // ------------------------------------------------------------------ menu

        private static JObject SceneViewPose()
        {
            SceneView view = SceneView.lastActiveSceneView;
            if (view == null || view.camera == null) return null;
            Transform t = view.camera.transform;
            Vector3 e = t.rotation.eulerAngles;
            return new JObject
            {
                ["position"] = new JArray(t.position.x, t.position.y, t.position.z),
                ["yaw"] = e.y, ["pitch"] = e.x > 180f ? e.x - 360f : e.x, ["fov"] = view.camera.fieldOfView,
            };
        }

        [MenuItem(Menu + "Time The Scene View", false, 20)]
        private static void TimeMenu() => Run("world/frame_time");

        [MenuItem(Menu + "Census Of The Scene View", false, 21)]
        private static void CensusMenu() => Run("world/frame_census");

        private static void Run(string path)
        {
            JObject body = SceneViewPose();
            if (body == null) { Debug.LogWarning("[World Tools] No scene view to take the pose from"); return; }
            var envelope = McpToolClient.CallNow(path, body);
            if (envelope?["success"]?.Value<bool>() == true)
                Debug.Log("[World Tools] " + path + "\n" + envelope["result"].ToString(Formatting.Indented));
            else
                Debug.LogError("[World Tools] " + path + ": " + envelope?["error"]);
        }
    }
}
