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
    /// <summary>The world/seen_scan endpoint and its menu item under OTT Labs > World Tools > Never Seen.</summary>
    internal sealed class WorldSeenModule : IMcpModule, IMcpModuleRules
    {
        private const string Menu = WorldToolsWindow.WorldMenu + "Never Seen/";
        private const string Views = "Temp/WorldTools/seen_views.png";

        private static readonly Dictionary<string, JObject> _annotations = new Dictionary<string, JObject>
        {
            ["world/seen_scan"] = Annotations("What Nobody Sees", readOnly: true, destructive: false, idempotent: true, openWorld: false),
        };

        public IReadOnlyDictionary<string, JObject> Annotations => _annotations;
        public IReadOnlyDictionary<string, (string when, Func<JObject, bool> defers)> Deferring { get; } =
            new Dictionary<string, (string when, Func<JObject, bool> defers)>();
        public IEnumerable<string> SceneWriters => new string[0];

        public IEnumerable<JObject> Tools()
        {
            JObject tool = T("world_seen_scan", "world/seen_scan",
                "What nobody sees from where players stand. At every spot six square views are rendered, a cube round " +
                "the eye, in which every judged thing draws its own number, every other opaque thing draws black and " +
                "hides what is behind it, and what is cut out or see-through hides nothing. For each thing: from how " +
                "many spots it shows, its most pixels in one view (with the spot and the view, north to down, where that " +
                "is: the place to go and look), its pixels in all. A thing never seen is a candidate " +
                "to remove; in doubt a thing counts as seen, so name what moves (hidesNothing, movingShaders): the views " +
                "draw it where it rests. Three ways to say what is judged, in any mix: things (each a name and the " +
                "objects that make it up), under (every LOD group below these objects is a thing, and every renderer " +
                "that belongs to none), parts (the faces of one mesh, sorted by the footprint their centre lies over: " +
                "for a mesh that holds many buildings). Of a LOD group the nearest level is drawn. The spots are the " +
                "caller's: eye positions on the routes and in the rooms, none inside a wall (world/occlusion_inside). " +
                "The scene is left as it was.",
                Schema(null, new JObject
                {
                    ["spots"]         = ArrAny("Eye positions: [[x, y, z], ...] or one flat list of numbers"),
                    ["spotsPath"]     = Str("Instead of spots: a JSON file, relative to the project folder, that is such a list or holds one under \"spots\""),
                    ["things"]        = ArrOf("object", "Things by name: [{name, paths: [hierarchy paths]}]; every mesh renderer under a path draws the thing's number"),
                    ["under"]         = StrArr("Hierarchy paths: every LOD group below is a thing, and every mesh renderer in no LOD group, named by its path"),
                    ["parts"]         = ArrOf("object", "Faces of one mesh as things: [{renderer: path, submesh | submeshes (default all), things: [{name, rect: [x0, z0, x1, z1]} or " +
                                                        "{name, centre: [x, z], half: [x, z], yaw: degrees about the up axis}]}]; " +
                                                        "a face belongs to the footprint that the point just behind its centre lies over (behind: metres against the way it faces, " +
                                                        "default 0.05: a wall stands on the edge of two footprints that touch); the smallest of several, the nearest when none"),
                    ["hidesNothing"]  = StrArr("Hierarchy paths whose renderers are not drawn in the views"),
                    ["movingShaders"] = StrArr("A renderer with a material whose shader's name contains one of these is not drawn in the views"),
                    ["size"]          = Int("Width and height of a view, pixels (default 256)"),
                    ["far"]           = Num("Far plane of the views, metres (default 6000)"),
                    ["fewBelow"]      = Int("A thing seen with fewer pixels than this in its best view is listed under fewList (default 4)"),
                    ["list"]          = Int("How many names and rows the answer lists at most (default 50)"),
                    ["report"]        = Str("A JSON file, relative to the project folder, for every thing's numbers"),
                    ["picture"]       = Str("A PNG file, relative to the project folder, for the six views of the first spot side by side: every number a colour, black what hides, grey what is empty"),
                }));
            tool["returns"] = "{spots, size, seconds, things, seen, neverSeen, few, fewBelow, notDrawn, hidNothing, report, picture, never[names], " +
                              "fewList[{name, drawn, seenFrom, maxPx, totalPx, bestSpot[3], bestView}], list[{name, drawn, seenFrom, maxPx, totalPx, bestSpot[3]?, bestView?}]}; " +
                              "drawn: the renderers that draw a thing, or the faces of a part";
            yield return tool;
        }

        public bool TryHandle(string path, JObject p, out string result)
        {
            using var progress = _annotations.ContainsKey(path) ? WorldProgress.ForEndpoint(path) : null;
            if (!_annotations.ContainsKey(path)) { result = null; return false; }
            result = WorldSeen.Scan(p);
            return true;
        }

        // ------------------------------------------------------------------ menu

        [MenuItem(Menu + "Judge The Selection From The Scene View", false, 20)]
        private static void SelectionMenu()
        {
            SceneView view = SceneView.lastActiveSceneView;
            GameObject[] chosen = Selection.gameObjects.Where(g => g.scene.IsValid()).ToArray();
            if (view == null || chosen.Length == 0)
            {
                Debug.LogWarning("[World Tools] Select the scene objects to judge, with a Scene view open: its eye is the spot");
                return;
            }
            Vector3 eye = view.camera.transform.position;
            var things = new JArray();
            foreach (GameObject go in chosen)
            {
                string at = WorldSolids.PathOf(go.transform);
                things.Add(new JObject { ["name"] = at, ["paths"] = new JArray(at) });
            }
            var envelope = McpToolClient.CallNow("world/seen_scan", new JObject
            {
                ["spots"] = new JArray(new JArray(eye.x, eye.y, eye.z)), ["things"] = things, ["picture"] = Views, ["list"] = 500,
            });
            if (envelope?["success"]?.Value<bool>() == true)
                Debug.Log("[World Tools] world/seen_scan from the Scene view's eye; the six views are " + Views + "\n" + envelope["result"].ToString(Formatting.Indented));
            else
                Debug.LogError("[World Tools] world/seen_scan: " + envelope?["error"]);
        }
    }
}
