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
    /// <summary>The world/vertex_ao_* endpoints and their menu items under OTT Labs > World Tools > Vertex AO.</summary>
    internal sealed class WorldVertexAOModule : IMcpModule, IMcpModuleRules
    {
        private const string Menu = WorldToolsWindow.WorldMenu + "Vertex AO/";

        private static readonly Dictionary<string, JObject> _annotations = new Dictionary<string, JObject>
        {
            ["world/vertex_ao_report"]   = Annotations("Vertex AO Report", readOnly: true, destructive: false, idempotent: true, openWorld: false),
            ["world/vertex_ao_apply"]    = Annotations("Bake Vertex AO", readOnly: false, destructive: true, idempotent: true, openWorld: false),
            ["world/vertex_ao_revert"]   = Annotations("Revert Vertex AO", readOnly: false, destructive: true, idempotent: true, openWorld: false),
            ["world/vertex_ao_drop"]     = Annotations("Drop Vertex AO Records", readOnly: false, destructive: true, idempotent: true, openWorld: false),
            ["world/vertex_ao_swap"]     = Annotations("Show Vertex AO Or Sources", readOnly: false, destructive: false, idempotent: true, openWorld: false),
            ["world/vertex_ao_debug"]    = Annotations("Show Vertex AO As Grey", readOnly: false, destructive: false, idempotent: true, openWorld: false),
            ["world/vertex_ao_strength"] = Annotations("Set Vertex AO Strength", readOnly: false, destructive: false, idempotent: true, openWorld: false),
            ["world/vertex_ao_stats"]    = Annotations("Vertex AO Of A Renderer Or Place", readOnly: true, destructive: false, idempotent: true, openWorld: false),
        };

        public IReadOnlyDictionary<string, JObject> Annotations => _annotations;
        public IReadOnlyDictionary<string, (string when, Func<JObject, bool> defers)> Deferring { get; } =
            new Dictionary<string, (string when, Func<JObject, bool> defers)>();
        public IEnumerable<string> SceneWriters => new[]
        {
            "world/vertex_ao_apply", "world/vertex_ao_revert", "world/vertex_ao_drop", "world/vertex_ao_swap", "world/vertex_ao_debug",
        };

        private static JObject Returns(JObject tool, string returns) { tool["returns"] = returns; return tool; }

        private static JObject Props(JObject extra = null)
        {
            var props = new JObject { ["settings"] = Str("Path of the vertex AO settings asset (default: the only one in the project)") };
            if (extra != null) foreach (var p in extra.Properties()) props[p.Name] = p.Value;
            return props;
        }

        public IEnumerable<JObject> Tools()
        {
            yield return Returns(T("world_vertex_ao_report", "world/vertex_ao_report",
                "What the vertex AO would take and what is applied: the renderers that are targets by the settings, why " +
                "others are not, the records of the applied bake and its numbers, whether every recorded renderer shows what its " +
                "record names, the largest targets. What moves while the world runs takes no AO; that is decided in the " +
                "settings' movedPaths, not read off scripts. namedByBehaviours is the list to decide from: scene objects " +
                "that a serialized field of an UdonSharp behaviour names and that take AO, without a decision (movedPaths " +
                "for what moves, appears or goes; stillPaths for what stands). Decide them before an upload.",
                Schema(null, Props())),
                "{moved{renderers, hash, pathsWithoutARenderer[], alsoListedAsStill[]}, namedByBehaviours{fields, decidedMoved, decidedStill, undecided, " +
                "undecidedList[{behaviour, field, names, renderers, takeAO}]}, targetsHash, targets, sourceVertices, applied, records, copies, streams, " +
                "recordsInPlace, notInPlace[], appliedWith{radius, ...}?, skipped{<why>: count}, largest[{path, vertices, ao}]}");

            yield return Returns(T("world_vertex_ao_apply", "world/vertex_ao_apply",
                "Bake the vertex ambient occlusion of every renderer without a lightmap that the settings take: rays from " +
                "every vertex against the scene's solid geometry, vertices added where the shade bends, the result in the " +
                "vertex colour's alpha. A model placed once gets a mesh copy; a model placed more than once one shared mesh " +
                "and a colour stream a placement. The applied AO is taken off first. The call runs for minutes in a large " +
                "scene and answers when it is through: give it a long wait. Run it after a lighting bake and whenever what " +
                "stands near the targets changed, with a mesh combiner reverted. With write false nothing changes: the bake " +
                "reads the scene as if the applied AO were off and the answer says how its result differs from what is applied.",
                Schema(null, Props(new JObject
                {
                    ["write"]   = Bool("Take the applied AO off, write the meshes and the records (default true)"),
                    ["filter"]  = Str("Only targets whose hierarchy path contains this (a trial: the applied AO of everything else goes too)"),
                    ["numbers"] = Obj("Numbers that replace the settings' for this call: radius, strength, floor, bias, rays, passes, tau, smooth, minEdge, growth"),
                    ["progress"] = Bool("Taken and ignored: the editor's progress bar shows while it runs either way"),
                }))),
                "{written, targets, casters{renderers, triangles}, vertices{before, after}, triangles{before, after}, seconds, skipped{<why>: count}, log, " +
                "wrote{copies, streams, streamMegabytes, sharedMeshes, placementsOnTheirSource}?, meanAO?, darkest?, records?, " +
                "applied{identical, copies, sharedMeshes, streams, records (each {same, differ, missing}), recordsWithoutATarget, sameNumbers, examples[{path, what}]}?}");

            yield return Returns(T("world_vertex_ao_revert", "world/vertex_ao_revert",
                "Take the applied vertex AO off: the source meshes back on the recorded renderers, their colour streams off, " +
                "the tool's meshes deleted, the records file gone. Before anything rebuilds the models it was baked on.",
                Schema(null, Props())),
                "{applied, summary?}");

            yield return Returns(T("world_vertex_ao_drop", "world/vertex_ao_drop",
                "Take the AO off the recorded renderers whose hierarchy path contains a fragment, without a new bake.",
                Schema(new[] { "fragment" }, Props(new JObject { ["fragment"] = Str("A piece of the hierarchy path, upper and lower case alike") }))),
                "{dropped, records, kept[{path, why}]}");

            yield return Returns(T("world_vertex_ao_swap", "world/vertex_ao_swap",
                "For a look or a pair of renders: the recorded renderers with their AO (ao true) or on their source meshes " +
                "(ao false). The records stay; leave the scene with ao true.",
                Schema(new[] { "ao" }, Props(new JObject { ["ao"] = Bool("true: the AO; false: the source meshes") }))),
                "{showing, changed}");

            yield return Returns(T("world_vertex_ao_debug", "world/vertex_ao_debug",
                "For a look: every recorded renderer drawn with its AO as grey (on true), or its own materials back (on false). " +
                "Switch it off before the scene is saved.",
                Schema(new[] { "on" }, Props(new JObject { ["on"] = Bool("true: grey; false: the materials back") }))),
                "{grey, renderers}");

            yield return Returns(T("world_vertex_ao_strength", "world/vertex_ao_strength",
                "Set _VertexAO on every material of the open scenes that is on one of the settings' shaders: 1 the baked AO " +
                "as it is, 0 none. The materials are changed, as an edit in the inspector would.",
                Schema(new[] { "value" }, Props(new JObject { ["value"] = Num("0 to 1") }))),
                "{value, materials, firstWas}");

            yield return Returns(T("world_vertex_ao_stats", "world/vertex_ao_stats",
                "The AO that is stored. With path: one renderer's alpha (lowest, mean, highest, and by quarter of its " +
                "height), and the settings' rays traced again from the vertices of its lowest quarter (how many hit, and " +
                "what). With min and max: the alpha of every vertex inside that box of the world, per renderer and facing.",
                Schema(null, Props(new JObject
                {
                    ["path"] = Str("Hierarchy path of a mesh renderer"),
                    ["min"]  = Vec3("Least corner of a box of the world"),
                    ["max"]  = Vec3("Greatest corner of the box"),
                }))),
                "{path, mesh, vertices, aoMesh, alpha{min, mean, max}?, byHeight[]?, traced} | {renderers[{path, drawn, mesh, colours, alphaByFacing}]}");
        }

        public bool TryHandle(string path, JObject p, out string result)
        {
            using var progress = _annotations.ContainsKey(path) ? WorldProgress.ForEndpoint(path) : null;
            if (!_annotations.ContainsKey(path)) { result = null; return false; }
            var settings = WorldToolsSettings.Find<WorldVertexAOSettings>(p, out string error);
            if (settings == null) { result = MCPEnvelope.Error(error, McpReason.NotFound, false); return true; }
            switch (path)
            {
                case "world/vertex_ao_report": result = WorldVertexAO.Report(settings); break;
                case "world/vertex_ao_apply":
                    result = WorldVertexAO.Apply(settings, p["write"]?.Value<bool>() ?? true, p["filter"]?.ToString(), p["numbers"] as JObject,
                                                 p["progress"]?.Value<bool>() ?? false);
                    break;
                case "world/vertex_ao_revert": result = WorldVertexAO.Revert(settings); break;
                case "world/vertex_ao_drop":   result = WorldVertexAO.Drop(settings, p["fragment"]?.ToString()); break;
                case "world/vertex_ao_swap":
                    result = p["ao"] == null ? Missing("ao") : WorldVertexAO.Swap(settings, p["ao"].Value<bool>());
                    break;
                case "world/vertex_ao_debug":
                    result = p["on"] == null ? Missing("on") : WorldVertexAO.Debug(settings, p["on"].Value<bool>());
                    break;
                case "world/vertex_ao_strength":
                    result = p["value"] == null ? Missing("value") : WorldVertexAO.Strength(settings, p["value"].Value<float>());
                    break;
                default:
                    if (!string.IsNullOrEmpty(p["path"]?.ToString())) result = WorldVertexAO.Stats(settings, p["path"].ToString());
                    else if (OTTLabsMCPSceneUtil.TryVec3(p["min"], out Vector3 min) && OTTLabsMCPSceneUtil.TryVec3(p["max"], out Vector3 max))
                    {
                        var box = new Bounds();
                        box.SetMinMax(min, max);
                        result = WorldVertexAO.StatsIn(box);
                    }
                    else result = MCPEnvelope.Error("path, or min and max, is required", McpReason.InvalidParams, false);
                    break;
            }
            return true;
        }

        private static string Missing(string name) => MCPEnvelope.Error(name + " is required", McpReason.InvalidParams, false);

        // ------------------------------------------------------------------ menu

        [MenuItem(Menu + "Bake And Apply", false, 60)]
        private static void BakeMenu()
        {
            if (!EditorUtility.DisplayDialog("Vertex AO", "Bake the vertex AO of the open scene? The applied AO is taken off first. " +
                                             "This runs for minutes in a large scene.", "Bake", "Cancel")) return;
            Run("world/vertex_ao_apply", new JObject { ["progress"] = true });
        }

        [MenuItem(Menu + "Compare A Bake With What Is Applied", false, 61)]
        private static void CompareMenu() => Run("world/vertex_ao_apply", new JObject { ["write"] = false, ["progress"] = true });

        [MenuItem(Menu + "Revert", false, 62)]
        private static void RevertMenu()
        {
            if (EditorUtility.DisplayDialog("Vertex AO", "Take the applied vertex AO off and delete its meshes?", "Revert", "Cancel"))
                Run("world/vertex_ao_revert", new JObject());
        }

        [MenuItem(Menu + "Report", false, 63)]
        private static void ReportMenu() => Run("world/vertex_ao_report", new JObject());

        [MenuItem(Menu + "Show As Grey", false, 80)]
        private static void GreyMenu() => Run("world/vertex_ao_debug", new JObject { ["on"] = true });

        [MenuItem(Menu + "Show Materials Again", false, 81)]
        private static void MaterialsMenu() => Run("world/vertex_ao_debug", new JObject { ["on"] = false });

        [MenuItem(Menu + "Show Source Meshes", false, 82)]
        private static void SourcesMenu() => Run("world/vertex_ao_swap", new JObject { ["ao"] = false });

        [MenuItem(Menu + "Show AO Meshes", false, 83)]
        private static void MeshesMenu() => Run("world/vertex_ao_swap", new JObject { ["ao"] = true });

        [MenuItem(Menu + "Select Settings", false, 100)]
        private static void SelectMenu()
        {
            var settings = WorldToolsSettings.Find<WorldVertexAOSettings>(null, out string error);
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
