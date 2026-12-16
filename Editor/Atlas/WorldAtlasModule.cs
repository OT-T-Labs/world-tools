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
    /// <summary>The world/atlas_* endpoints and their menu items under OTT Labs > World Tools > Atlas.</summary>
    internal sealed class WorldAtlasModule : IMcpModule, IMcpModuleRules
    {
        private const string Menu = WorldToolsWindow.WorldMenu + "Atlas/";

        private static readonly Dictionary<string, JObject> _annotations = new Dictionary<string, JObject>
        {
            ["world/atlas_report"] = Annotations("Atlas Report", readOnly: true, destructive: false, idempotent: true, openWorld: false),
            ["world/atlas_build"]  = Annotations("Build The Atlas", readOnly: false, destructive: true, idempotent: true, openWorld: false),
            ["world/atlas_mesh"]   = Annotations("Put A Mesh On The Atlas", readOnly: false, destructive: true, idempotent: true, openWorld: false),
            ["world/atlas_apply"]  = Annotations("Put The Atlas On The Scene", readOnly: false, destructive: true, idempotent: true, openWorld: false),
        };

        public IReadOnlyDictionary<string, JObject> Annotations => _annotations;
        public IReadOnlyDictionary<string, (string when, Func<JObject, bool> defers)> Deferring { get; } =
            new Dictionary<string, (string when, Func<JObject, bool> defers)>();
        public IEnumerable<string> SceneWriters => new[] { "world/atlas_apply" };

        private static JObject Returns(JObject tool, string returns) { tool["returns"] = returns; return tool; }

        private static JObject Props(JObject extra = null)
        {
            var props = new JObject { ["settings"] = Str("Path of the atlas settings asset (default: the only one in the project)") };
            if (extra != null) foreach (var p in extra.Properties()) props[p.Name] = p.Value;
            return props;
        }

        public IEnumerable<JObject> Tools()
        {
            yield return Returns(T("world_atlas_report", "world/atlas_report",
                "What the atlas manifest holds and what of it is built: the size classes with the slices, size, memory and " +
                "state of each array (current, stale: its pieces changed since it was built, missing), the pieces no row " +
                "uses, the rows by kind, the table, the atlas materials and the rows' own materials. With rows true, every " +
                "row with its piece, its kind, the materials it replaces and the model slots that become it.",
                Schema(null, Props(new JObject { ["rows"] = Bool("List every row (default false)") }))),
                "{manifest, classes[{name, size, channels{albedo, metallic, normal, emission (each {slices, size, state, megabytes})}}], megabytes, pieces, " +
                "piecesNoRowUses[], rows, highestRow, rowsByKind{<kind>: count}, rowsOnAtlasMeshes, slotNames, table{path, width, height} | \"none\", " +
                "atlasMaterials[{path, kind, dry, exists}], rowMaterials{count, missing[]}, rowList[{row, id, piece, kind, wet, material, pull, replaces[], slots[]}]?}");

            yield return Returns(T("world_atlas_build", "world/atlas_build",
                "Build the atlas from its manifest: one texture array a size class and channel from the piece pictures, the " +
                "table of 16 float texels a row, the six atlas materials (wet and dry; opaque, cut-out, cut-out seen from " +
                "both sides) and one material a row of the kinds that have a template. An array is built anew only when " +
                "its pieces changed; a material or the table that would come out the same is not touched. Building arrays " +
                "takes minutes: give the call a long wait. With write false nothing is written: the answer says how each " +
                "part would differ from what is there (an array by what it was built from, not texel by texel).",
                Schema(null, Props(new JObject
                {
                    ["write"] = Bool("Write the arrays, the table and the materials (default true)"),
                    ["force"] = Bool("Build every array anew, also those whose pieces did not change (default false)"),
                }))),
                "{written, identical, manifest, rows, arrays[{name, path, slices, size, state, megabytes}], megabytes, " +
                "table{path, width, height, existing: \"none\" | \"the same\" | \"differs: ...\"}, " +
                "materials{same, differ, created, changed[{path, what}]}, notSet[]}");

            yield return Returns(T("world_atlas_mesh", "world/atlas_mesh",
                "Make the atlas mesh of a mesh: the row of each material slot goes into the vertex colour's red, and the " +
                "slots become one submesh that draws with an atlas material. Form \"split\" (default): a vertex that two " +
                "rows share is given to each; a slot with row -1 keeps its material and follows as a submesh of its own; " +
                "the slots of each kind (0 opaque, 1 cut-out, 2 cut-out seen from both sides) become one submesh, in that " +
                "order; the second uv set's x becomes the shelter in blue, a third uv set's x the shade in alpha. Form " +
                "\"plain\": the vertices as they are, every slot in one submesh, for meshes whose rows share no vertex; " +
                "toWorld bakes a transform into it. The asset is written in place, and not touched when it holds the same " +
                "data. With write false nothing is written: the answer says how the asset there differs.",
                Schema(new[] { "source", "path", "rows" }, new JObject
                {
                    ["source"]     = new JObject { ["description"] = "The source mesh: an asset path, with #name for a mesh inside a model file (\"Assets/Models/Stand.fbx#Roof\"), or a mesh's instance id" },
                    ["path"]       = Str("The .asset path under Assets to write"),
                    ["rows"]       = new JObject { ["type"] = "array", ["items"] = new JObject { ["type"] = "integer" }, ["description"] = "The row of each submesh of the source, in order; -1 in the split form for a slot that keeps its material" },
                    ["form"]       = Str("\"split\" (default) or \"plain\""),
                    ["kinds"]      = new JObject { ["type"] = "array", ["items"] = new JObject { ["type"] = "integer" }, ["description"] = "Split form: the atlas material of each slot, 0 opaque, 1 cut-out, 2 cut-out seen from both sides (default all 0)" },
                    ["pulls"]      = new JObject { ["type"] = "array", ["items"] = new JObject { ["type"] = "number" }, ["description"] = "Split form: the decal pull of each slot, metres towards the camera (default all 0)" },
                    ["lightmapUv"] = Bool("Split form: unwrap a second uv set for a lightmap (default false)"),
                    ["shelter"]    = Bool("Plain form: the second uv set's x is the shelter (default false: it is something else, a lightmap's uv)"),
                    ["toWorld"]    = new JObject { ["type"] = "array", ["items"] = new JObject { ["type"] = "number" }, ["description"] = "Plain form: a matrix of 16 numbers, row by row, that positions, normals and tangents go through" },
                    ["write"]      = Bool("Write the mesh (default true)"),
                })),
                "{written, path, existing: \"none\" | \"the same\" | \"differs: ...\", vertices?, submeshes?, sourceVertices?}");

            yield return Returns(T("world_atlas_apply", "world/atlas_apply",
                "Put the atlas on the open scene. Under the settings' surface roots, a slot whose material is named in a " +
                "row's \"greybox\" takes that row's own material. Under the mesh roots, every mesh becomes an atlas mesh in " +
                "the plain form, each slot the row that names its material in \"props\" (or the fallback slot's row), and " +
                "draws with the opaque wet atlas material; a mesh on the atlas already is left alone. With write false " +
                "nothing changes: the answer counts what would.",
                Schema(null, Props(new JObject { ["write"] = Bool("Change the scene and write the meshes (default true)") }))),
                "{written, sceneChanged, slotsOnRowMaterials, slotsKept, keptMaterials[], meshesToTheAtlas, meshesOnTheAtlasAlready, " +
                "meshesWithASlotWithoutARow, withoutARow[], rootsNotFound[]}");
        }

        public bool TryHandle(string path, JObject p, out string result)
        {
            using var progress = _annotations.ContainsKey(path) ? WorldProgress.ForEndpoint(path) : null;
            if (!_annotations.ContainsKey(path)) { result = null; return false; }
            if (path == "world/atlas_mesh") { result = WorldAtlas.MeshEndpoint(p); return true; }
            var settings = WorldToolsSettings.Find<WorldAtlasSettings>(p, out string error);
            if (settings == null) { result = MCPEnvelope.Error(error, McpReason.NotFound, false); return true; }
            switch (path)
            {
                case "world/atlas_report": result = WorldAtlas.Report(settings, p["rows"]?.Value<bool>() ?? false); break;
                case "world/atlas_build":  result = WorldAtlas.Build(settings, p["write"]?.Value<bool>() ?? true, p["force"]?.Value<bool>() ?? false); break;
                default:                   result = WorldAtlas.Apply(settings, p["write"]?.Value<bool>() ?? true); break;
            }
            return true;
        }

        // ------------------------------------------------------------------ menu

        [MenuItem(Menu + "Report", false, 20)]
        private static void ReportMenu() => Run("world/atlas_report", new JObject());

        [MenuItem(Menu + "Compare With What Is Built", false, 21)]
        private static void CompareMenu() => Run("world/atlas_build", new JObject { ["write"] = false });

        [MenuItem(Menu + "Build", false, 22)]
        private static void BuildMenu() => Run("world/atlas_build", new JObject());

        [MenuItem(Menu + "Put On The Scene", false, 23)]
        private static void ApplyMenu() => Run("world/atlas_apply", new JObject());

        [MenuItem(Menu + "Select Settings", false, 40)]
        private static void SelectMenu()
        {
            var settings = WorldToolsSettings.Find<WorldAtlasSettings>(null, out string error);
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
