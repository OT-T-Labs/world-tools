using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using OTTLabs.Editor.MCP;
using UnityEditor;
using UnityEngine;
using static OTTLabs.Editor.MCP.OTTLabsMCPSchema;

namespace OTTLabs.Editor.World
{
    /// <summary>The world/mesh_* endpoints and their menu items under OTT Labs > World Tools > Mesh Surgery.</summary>
    internal sealed class WorldSurgeryModule : IMcpModule, IMcpModuleRules
    {
        private const string Menu = WorldToolsWindow.WorldMenu + "Mesh Surgery/";

        private static readonly Dictionary<string, JObject> _annotations = new Dictionary<string, JObject>
        {
            ["world/mesh_cut"]         = Annotations("Cut Boxes Out Of A Mesh", readOnly: false, destructive: false, idempotent: true, openWorld: false),
            ["world/mesh_cut_restore"] = Annotations("Put A Cut Object's Own Mesh Back", readOnly: false, destructive: false, idempotent: true, openWorld: false),
            ["world/mesh_split"]       = Annotations("Split Off What Lies In A Box", readOnly: false, destructive: false, idempotent: false, openWorld: false),
            ["world/mesh_split_proof"] = Annotations("Prove That Parts Are The Whole Mesh", readOnly: true, destructive: false, idempotent: true, openWorld: false),
        };

        public IReadOnlyDictionary<string, JObject> Annotations => _annotations;
        public IReadOnlyDictionary<string, (string when, Func<JObject, bool> defers)> Deferring { get; } =
            new Dictionary<string, (string when, Func<JObject, bool> defers)>();
        public IEnumerable<string> SceneWriters => new[] { "world/mesh_cut", "world/mesh_cut_restore", "world/mesh_split" };

        private static JObject Returns(JObject tool, string returns) { tool["returns"] = returns; return tool; }

        public IEnumerable<JObject> Tools()
        {
            yield return Returns(T("world_mesh_cut", "world/mesh_cut",
                "Take away everything of an object's mesh that lies inside boxes of the world. Every triangle that " +
                "reaches into a box is cut along the box's six faces; the pieces inside go, the pieces outside keep " +
                "what the triangle carried (normals, tangents, colours, every uv in the form it had), so the baked " +
                "light of what stays is untouched. The result is a mesh asset of its own, filled in place when it is " +
                "there; the object's renderer and collider take it. The mesh that is cut is the one the object has " +
                "from its model (a model's instance knows it) or the one named in source, never the cut mesh itself, " +
                "so the same call makes the same cut again. whole: a triangle goes only when all its corners lie in " +
                "one box, and nothing is cut (for a collider that must lose faces without new edges). bare: positions " +
                "and triangles only, one submesh (a mesh for a collider alone). With write false nothing is changed " +
                "and the answer says how the cut differs from what is there.",
                Schema(new[] { "object" }, new JObject
                {
                    ["object"]     = Str("Hierarchy path of the object"),
                    ["box"]        = Any("One box of the world: {min: [x, y, z], max: [x, y, z]}, [[min], [max]] or six numbers"),
                    ["boxes"]      = ArrAny("Several boxes, each as box; they are cut one after the other"),
                    ["to"]         = Str("Asset path of the cut mesh (default: '<object> Cut.asset' in the settings' meshFolder)"),
                    ["source"]     = Str("Asset path of the model or mesh that is cut (default: the mesh the object has from its model, else the one it holds)"),
                    ["sourceMesh"] = Str("The mesh's name in source, where the file holds several"),
                    ["apply"]      = Str("What takes the cut mesh: both (default), renderer, collider, none"),
                    ["whole"]      = Bool("Remove only triangles that lie whole in one box, cut none (default false)"),
                    ["bare"]       = Bool("Write positions and triangles only, as one submesh (default false)"),
                    ["settings"]   = Str("Path of the mesh surgery settings asset (default: the only one in the project)"),
                    ["write"]      = Bool("Write the mesh and change the object (default true)"),
                })),
                "{written, identical, object, source, sourceMesh, to, trianglesCut, whollyInside, cornersAdded, trianglesBefore, trianglesAfter, differs[], text}");

            yield return Returns(T("world_mesh_cut_restore", "world/mesh_cut_restore",
                "Put the mesh an object is made of back on its mesh filter and its mesh collider: the mesh it has from " +
                "its model, or the one named in source. A collider without a mesh of its own from a model takes the " +
                "renderer's. The cut mesh's asset stays where it is.",
                Schema(new[] { "object" }, new JObject
                {
                    ["object"]     = Str("Hierarchy path of the object"),
                    ["source"]     = Str("Asset path of the model or mesh to put back (default: the mesh the object has from its model)"),
                    ["sourceMesh"] = Str("The mesh's name in source, where the file holds several"),
                    ["write"]      = Bool("Change the object (default true)"),
                })),
                "{written, identical, object, changed[], text}");

            yield return Returns(T("world_mesh_split", "world/mesh_split",
                "Make the triangles of an object that lie whole in a box of the world an object of their own beside " +
                "it: a thing that is no part of the first one gets its own name, bounds and place in the hierarchy. " +
                "The new object is a copy of the first with its materials, flags and settings; both meshes are new " +
                "assets that hold only the corners their triangles use, with every channel, the lightmap's uv among " +
                "them. The new renderer takes the first one's lightmap and its scale in it, and a row of its own in " +
                "Bakery's storage, so the baked light of both stays as it is. From then on a lightmap group has one " +
                "member more than its last bake knew. Nothing is done when an object of the new name stands beside " +
                "the first, or when no triangle lies in the box; it is refused when all do. With write false nothing " +
                "is changed and the answer counts.",
                Schema(new[] { "object", "box", "newName" }, new JObject
                {
                    ["object"]   = Str("Hierarchy path of the object"),
                    ["box"]      = Any("The box of the world: {min: [x, y, z], max: [x, y, z]}, [[min], [max]] or six numbers"),
                    ["newName"]  = Str("Name of the object the triangles in the box become"),
                    ["folder"]   = Str("Folder under Assets for the two meshes, '<object>.asset' and '<newName>.asset' (default: the settings' meshFolder)"),
                    ["margin"]   = Num("The box is grown by this on every side, metres (default: the settings' splitMargin, 0.002)"),
                    ["settings"] = Str("Path of the mesh surgery settings asset (default: the only one in the project)"),
                    ["write"]    = Bool("Write the meshes and change the scene (default true)"),
                })),
                "{written, nothingToDo, object, newName, moved, stay, meshes[], lightmap, storageRows, text}");

            yield return Returns(T("world_mesh_split_proof", "world/mesh_split_proof",
                "Whether every triangle of a mesh stands once in the scene objects named, with the same corners, " +
                "normals, uv and lightmap uv, each of the mesh's submeshes on one material, and all the objects in " +
                "one lightmap at one scale with a row each in Bakery's storage. Named without one of the parts it " +
                "fails. The text begins with PROOF OK or PROOF FAILED.",
                Schema(new[] { "source", "parts" }, new JObject
                {
                    ["source"]     = Str("Asset path of the model or mesh the parts were made of"),
                    ["sourceMesh"] = Str("The mesh's name in source, where the file holds several"),
                    ["parts"]      = ArrAny("Hierarchy paths of the objects that hold the mesh's parts"),
                })),
                "{ok, triangles, found, missing, notTheSources, twice, onAnotherMaterial, lightmap, oneLightmapAndScale, withoutStorageRow, text}");
        }

        public bool TryHandle(string path, JObject p, out string result)
        {
            using var progress = _annotations.ContainsKey(path) ? WorldProgress.ForEndpoint(path) : null;
            result = null;
            if (!_annotations.ContainsKey(path)) return false;
            switch (path)
            {
                case "world/mesh_cut": result = WorldSurgery.Cut(p); break;
                case "world/mesh_cut_restore": result = WorldSurgery.Restore(p); break;
                case "world/mesh_split": result = WorldSurgery.Split(p); break;
                default: result = WorldSurgery.SplitProof(p); break;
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

        private static string PathOf(Transform t) => WorldSolids.PathOf(t);

        // The active object is what is worked on; every other selected object gives a box, the one its renderers
        // and colliders fill.
        private static bool Selected(out string target, out JArray boxes)
        {
            target = null;
            boxes = new JArray();
            GameObject active = Selection.activeGameObject;
            if (active == null) { Debug.LogWarning("[World Tools] Select the object to work on, then add the objects whose boxes say where (the first one selected last, so that it is the active one)"); return false; }
            target = PathOf(active.transform);
            foreach (GameObject other in Selection.gameObjects.Where(g => g != active))
            {
                Bounds? box = null;
                foreach (Renderer r in other.GetComponentsInChildren<Renderer>()) { if (box == null) box = r.bounds; else { Bounds b = box.Value; b.Encapsulate(r.bounds); box = b; } }
                foreach (Collider c in other.GetComponentsInChildren<Collider>()) { if (box == null) box = c.bounds; else { Bounds b = box.Value; b.Encapsulate(c.bounds); box = b; } }
                if (box == null) continue;
                boxes.Add(new JObject { ["min"] = OTTLabsMCPSceneUtil.Vec(box.Value.min), ["max"] = OTTLabsMCPSceneUtil.Vec(box.Value.max) });
            }
            if (boxes.Count == 0) { Debug.LogWarning("[World Tools] Select a second object beside " + active.name + ": its box says where"); return false; }
            return true;
        }

        [MenuItem(Menu + "Say What A Cut By The Other Selected Objects' Boxes Would Take", false, 20)]
        private static void CutCompareMenu() { if (Selected(out string target, out JArray boxes)) Say("world/mesh_cut", new JObject { ["object"] = target, ["boxes"] = boxes, ["write"] = false }); }

        [MenuItem(Menu + "Cut The Active Object By The Other Selected Objects' Boxes", false, 21)]
        private static void CutMenu() { if (Selected(out string target, out JArray boxes)) Say("world/mesh_cut", new JObject { ["object"] = target, ["boxes"] = boxes }); }

        [MenuItem(Menu + "Put The Active Object's Own Mesh Back", false, 22)]
        private static void RestoreMenu()
        {
            if (Selection.activeGameObject == null) { Debug.LogWarning("[World Tools] Select the object"); return; }
            Say("world/mesh_cut_restore", new JObject { ["object"] = PathOf(Selection.activeGameObject.transform) });
        }

        [MenuItem(Menu + "Split Off What Lies In The Other Selected Object's Box", false, 40)]
        private static void SplitMenu()
        {
            if (!Selected(out string target, out JArray boxes)) return;
            Say("world/mesh_split", new JObject { ["object"] = target, ["box"] = boxes[0], ["newName"] = Selection.activeGameObject.name + " Part" });
        }

        [MenuItem(Menu + "Select Settings", false, 60)]
        private static void SelectMenu()
        {
            var settings = WorldToolsSettings.Find<WorldSurgerySettings>(null, out string error);
            if (settings == null) { Debug.LogWarning("[World Tools] " + error); return; }
            Selection.activeObject = settings;
            EditorGUIUtility.PingObject(settings);
        }
    }
}
