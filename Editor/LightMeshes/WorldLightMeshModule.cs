using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using OTTLabs.Editor.MCP;
using OTTLabs.WorldTools;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using static OTTLabs.Editor.MCP.OTTLabsMCPSchema;

namespace OTTLabs.Editor.World
{
    /// <summary>
    /// The light mesh endpoints and their menu items under OTT Labs > World Tools > Light Meshes. The work is the
    /// API assembly's LightMeshes, which a world's builders call for the light meshes they make.
    /// </summary>
    internal sealed class WorldLightMeshModule : IMcpModule, IMcpModuleRules
    {
        private const string Menu = WorldToolsWindow.WorldMenu + "Light Meshes/";

        private static readonly Dictionary<string, JObject> _annotations = new Dictionary<string, JObject>
        {
            ["world/light_meshes"]          = Annotations("The Scene's Light Meshes", readOnly: true, destructive: false, idempotent: true, openWorld: false),
            ["world/light_mesh_configure"]  = Annotations("Make A Renderer A Light Mesh", readOnly: false, destructive: false, idempotent: true, openWorld: false),
            ["world/light_mesh_pane"]       = Annotations("Make A Lit Pane A Light Mesh", readOnly: false, destructive: false, idempotent: true, openWorld: false),
            ["world/light_mesh_mlp"]        = Annotations("Give A Light Mesh Its MLP Light", readOnly: false, destructive: false, idempotent: true, openWorld: false),
            ["world/lights_in_box"]         = Annotations("What Lights A Room", readOnly: true, destructive: false, idempotent: true, openWorld: false),
            ["world/light_probe_at"]        = Annotations("The Probes' Light At A Point", readOnly: true, destructive: false, idempotent: true, openWorld: false),
        };

        public IReadOnlyDictionary<string, JObject> Annotations => _annotations;
        public IReadOnlyDictionary<string, (string when, Func<JObject, bool> defers)> Deferring { get; } =
            new Dictionary<string, (string when, Func<JObject, bool> defers)>();
        public IEnumerable<string> SceneWriters => new[] { "world/light_mesh_configure", "world/light_mesh_pane", "world/light_mesh_mlp" };

        private static JObject Returns(JObject tool, string returns) { tool["returns"] = returns; return tool; }

        public IEnumerable<JObject> Tools()
        {
            yield return Returns(T("world_light_meshes", "world/light_meshes",
                "Every Bakery light mesh of the scene as text: its light (colour, intensity, samples far and near, " +
                "cutoff, self shadow), its renderer (materials, static flags, shadows, lightmap index, probes, layer, " +
                "triangles, bounds), its material's colour and intensity, and its MLP Light (type, trace points, " +
                "volume); then every MLP Light without a light mesh, and the Magic Light Probes volumes.",
                Schema(null, new JObject { ["filter"] = Str("A part of the hierarchy path (default: all)") })),
                "{text}");

            yield return Returns(T("world_light_mesh_configure", "world/light_mesh_configure",
                "Make one renderer a light mesh: its lightmap group selector goes (Bakery never lightmaps a light mesh), " +
                "its static flags are Contribute GI, Occludee, Batching and Reflection Probe, its materials go to " +
                "Bakery/Light with nothing of a lit shader left, it gets a BakeryLightMesh (colour and intensity are " +
                "written when it is made and kept afterwards; the sample caps hold after every call) and an MLP Light " +
                "with trace points. The renderer should hold the emitting faces only.",
                Schema(new[] { "path", "color", "intensity" }, new JObject
                {
                    ["path"]              = Str("Hierarchy path of the object"),
                    ["color"]             = ArrAny("The light's colour, [r, g, b] linear 0..1"),
                    ["intensity"]         = Num("The light's intensity in the bake"),
                    ["materialIntensity"] = Num("How bright the mesh itself shows when its material is set to Bakery/Light here (default 1)"),
                })),
                "{text}");

            yield return Returns(T("world_light_mesh_pane", "world/light_mesh_pane",
                "Make a pane that shines by its own picture the light it gives a bake: a BakeryLightMesh with the " +
                "picture as its texture on the renderer as it is. The material is not touched and the object is not " +
                "made static, so it is no geometry of the bake and its glow counts once.",
                Schema(new[] { "path", "color", "intensity" }, new JObject
                {
                    ["path"]      = Str("Hierarchy path of the object"),
                    ["color"]     = ArrAny("The light's colour, [r, g, b] linear 0..1"),
                    ["intensity"] = Num("The light's intensity in the bake"),
                    ["cutoff"]    = Num("How far the light reaches, metres (default 100)"),
                    ["texture"]   = Str("Asset path of the picture (default: the emission map of the renderer's first material; none gives a plain light)"),
                })),
                "{text}");

            yield return Returns(T("world_light_mesh_mlp", "world/light_mesh_mlp",
                "Give a light mesh its MLP Light as Magic Light Probes' inspector would: the volume that contains it, " +
                "that volume's first collision layer, Mesh, accurate trace, and trace points at the mesh's vertices. " +
                "Without them the probes are traced from one point at the world's origin.",
                Schema(new[] { "path" }, new JObject { ["path"] = Str("Hierarchy path of the object") })),
                "{text}");

            yield return Returns(T("world_lights_in_box", "world/lights_in_box",
                "What lights a room: the Bakery point lights, the light meshes and the emissive renderers in a box of world space, as text.",
                Schema(new[] { "box" }, new JObject { ["box"] = Any("The box: {min: [x, y, z], max: [x, y, z]}, [[min], [max]] or six numbers") })),
                "{text}");

            yield return Returns(T("world_light_probe_at", "world/light_probe_at",
                "The baked light probes' light at a point, interpolated as for a probe-lit renderer, and the nearest probes: " +
                "L0 and what an upward, a downward and four level normals see, linear.",
                Schema(new[] { "position" }, new JObject
                {
                    ["position"] = Vec3("The point, world space"),
                    ["nearest"]  = Int("How many of the nearest probes are listed (default 4)"),
                })),
                "{text}");
        }

        private static string Text(string text) => MCPJson.Ok(new JObject { ["text"] = text });

        private static bool Target(JObject p, out GameObject go, out string error)
        {
            go = MCPValueConverter.FindSceneObject(p["path"]?.ToString());
            error = go == null ? MCPEnvelope.Error("Object not found: " + p["path"], McpReason.NotFound, false) : null;
            return go != null;
        }

        private static bool Colour(JObject p, out Color color, out string error)
        {
            color = Color.white;
            error = null;
            if (p["color"] is JArray a && a.Count >= 3)
            {
                color = new Color(a[0].Value<float>(), a[1].Value<float>(), a[2].Value<float>(), 1f);
                return true;
            }
            error = MCPEnvelope.Error("color is [r, g, b]", McpReason.InvalidParams, false);
            return false;
        }

        public bool TryHandle(string path, JObject p, out string result)
        {
            using var progress = _annotations.ContainsKey(path) ? WorldProgress.ForEndpoint(path) : null;
            result = null;
            if (!_annotations.ContainsKey(path)) return false;
            switch (path)
            {
                case "world/light_meshes":
                    result = Text(LightMeshes.Report(p["filter"]?.ToString() ?? ""));
                    return true;
                case "world/lights_in_box":
                {
                    if (!OTTLabsMCPSceneUtil.TryBox(p["box"], out Bounds box, out string boxError)) { result = MCPEnvelope.Error(boxError, McpReason.InvalidParams, false); return true; }
                    result = Text(LightMeshes.LightsInBox(box.min.x, box.min.y, box.min.z, box.max.x, box.max.y, box.max.z));
                    return true;
                }
                case "world/light_probe_at":
                {
                    if (!OTTLabsMCPSceneUtil.TryVec3(p["position"], out Vector3 at)) { result = MCPEnvelope.Error("position is [x, y, z]", McpReason.InvalidParams, false); return true; }
                    result = Text(LightMeshes.ProbeAt(at.x, at.y, at.z, Mathf.Clamp(p["nearest"]?.Value<int>() ?? 4, 0, 64)));
                    return true;
                }
            }
            if (!Target(p, out GameObject go, out result)) return true;
            string text;
            if (path == "world/light_mesh_mlp") text = LightMeshes.InitMLP(go);
            else
            {
                if (!Colour(p, out Color color, out result)) return true;
                if (p["intensity"] == null) { result = MCPEnvelope.Error("intensity is required", McpReason.InvalidParams, false); return true; }
                float intensity = p["intensity"].Value<float>();
                if (path == "world/light_mesh_configure") text = LightMeshes.Configure(go, color, intensity, p["materialIntensity"]?.Value<float>() ?? 1f);
                else
                {
                    Texture2D texture = LightMeshes.EmissionMapOf(go.GetComponent<Renderer>());
                    string texturePath = p["texture"]?.ToString();
                    if (!string.IsNullOrEmpty(texturePath))
                    {
                        texture = AssetDatabase.LoadAssetAtPath<Texture2D>(texturePath);
                        if (texture == null) { result = MCPEnvelope.Error("No texture at " + texturePath, McpReason.NotFound, false); return true; }
                    }
                    text = LightMeshes.ConfigurePane(go, color, intensity, p["cutoff"]?.Value<float>() ?? 100f, texture);
                }
            }
            EditorSceneManager.MarkSceneDirty(go.scene);
            result = Text(text);
            return true;
        }

        // ------------------------------------------------------------------ menu

        [MenuItem(Menu + "List The Scene's Light Meshes", false, 20)]
        private static void ListMenu() => Debug.Log("[World Tools] light meshes:\n" + LightMeshes.Report(""));

        [MenuItem(Menu + "Give The Selection Its MLP Light", false, 40)]
        private static void MlpMenu()
        {
            foreach (GameObject go in Selection.gameObjects)
            {
                var envelope = McpToolClient.CallNow("world/light_mesh_mlp", new JObject { ["path"] = WorldSolids.PathOf(go.transform) });
                Debug.Log("[World Tools] " + go.name + ": " + (envelope?["success"]?.Value<bool>() == true ? ((JObject)envelope["result"])["text"] : envelope?["error"]));
            }
        }

        [MenuItem(Menu + "Give The Selection Its MLP Light", true)]
        private static bool MlpMenuValid() => Selection.gameObjects.Length > 0;
    }
}
