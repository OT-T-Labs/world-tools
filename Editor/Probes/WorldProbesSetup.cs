using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json.Linq;
using OTTLabs.Editor.MCP;
using OTTLabs.WorldTools;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace OTTLabs.Editor.World
{
    /// <summary>
    /// The Magic Light Probes groups of a scene from a list of boxes: one group a place, made as the tool's own
    /// manager window makes it, placed and sized by its box, with the settings' values and the place's spacing. A
    /// group that is made by code has never been drawn by the tool's inspector, which is what hands a group its
    /// compute shaders and its work folder: the set-up hands them over. Magic Light Probes is reached by name.
    /// </summary>
    internal static class WorldProbesSetup
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        private const BindingFlags Members = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        private static Type Find(string fullName)
        {
            foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies())
            {
                Type t = a.GetType(fullName);
                if (t != null) return t;
            }
            return null;
        }

        private sealed class Volume
        {
            public string name;
            public Vector3 min, max;
            public float spacing;
        }

        private static bool TryPoint(JToken t, out Vector3 v)
        {
            v = Vector3.zero;
            if (t is JObject o && o["x"] != null && o["y"] != null && o["z"] != null) { v = new Vector3(o["x"].Value<float>(), o["y"].Value<float>(), o["z"].Value<float>()); return true; }
            return OTTLabsMCPSceneUtil.TryVec3(t, out v);
        }

        // The places: given in the call, or the entries of the settings' area file, each {name, min, max, spacing}.
        private static List<Volume> Volumes(WorldProbesSettings s, JToken given, out string error)
        {
            error = null;
            var list = new List<Volume>();
            JArray entries = given as JArray;
            if (entries == null)
            {
                if (string.IsNullOrEmpty(s.areaPath)) { error = "volumes is required: [{name, min, max, spacing}], or an area file in the settings (areaPath) whose probeVolumes carry a name and a spacing"; return null; }
                if (!File.Exists(s.areaPath)) { error = "The light probe settings name an area file that is missing: " + s.areaPath; return null; }
                try { entries = JObject.Parse(File.ReadAllText(s.areaPath))["probeVolumes"] as JArray; }
                catch (Exception e) { error = s.areaPath + " cannot be read: " + e.Message; return null; }
                if (entries == null) { error = s.areaPath + " has no probeVolumes"; return null; }
            }
            var names = new HashSet<string>();
            foreach (JToken t in entries)
            {
                var v = new Volume { name = t["name"]?.ToString(), spacing = t["spacing"]?.Value<float>() ?? 0f };
                if (string.IsNullOrEmpty(v.name) || !names.Add(v.name)) { error = "Every volume needs a name of its own"; return null; }
                if (!TryPoint(t["min"], out v.min) || !TryPoint(t["max"], out v.max)) { error = v.name + " needs min and max"; return null; }
                if (v.spacing <= 0f) { error = v.name + " needs a spacing in metres"; return null; }
                list.Add(v);
            }
            return list;
        }

        // What a serialized property holds, as text, and the text written into it by the property's own type.
        private static string Read(SerializedProperty p)
        {
            switch (p.propertyType)
            {
                case SerializedPropertyType.Boolean: return p.boolValue ? "true" : "false";
                case SerializedPropertyType.Float: return p.floatValue.ToString("R", IC);
                case SerializedPropertyType.String: return p.stringValue;
                default: return p.intValue.ToString(IC);          // whole numbers, enums by their number, layer masks
            }
        }

        private static bool Same(SerializedProperty p, string value, out string fault)
        {
            fault = null;
            try
            {
                switch (p.propertyType)
                {
                    case SerializedPropertyType.Boolean: return p.boolValue == Truth(value);
                    case SerializedPropertyType.Float: return p.floatValue == float.Parse(value, IC);
                    case SerializedPropertyType.String: return p.stringValue == value;
                    case SerializedPropertyType.Integer:
                    case SerializedPropertyType.Enum:
                    case SerializedPropertyType.LayerMask: return p.intValue == int.Parse(value, IC);
                    default: fault = p.propertyType + " is no kind of value this step writes"; return true;
                }
            }
            catch (FormatException) { fault = "'" + value + "' is no value for it (" + p.propertyType + ")"; return true; }
        }

        private static bool Truth(string value)
        {
            if (value == "1" || string.Equals(value, "true", StringComparison.OrdinalIgnoreCase)) return true;
            if (value == "0" || string.Equals(value, "false", StringComparison.OrdinalIgnoreCase)) return false;
            throw new FormatException();
        }

        private static void Write(SerializedProperty p, string value)
        {
            switch (p.propertyType)
            {
                case SerializedPropertyType.Boolean: p.boolValue = Truth(value); break;
                case SerializedPropertyType.Float: p.floatValue = float.Parse(value, IC); break;
                case SerializedPropertyType.String: p.stringValue = value; break;
                default: p.intValue = int.Parse(value, IC); break;
            }
        }

        private static T Get<T>(object o, string name)
        {
            FieldInfo f = o.GetType().GetField(name, Members);
            return f != null && f.GetValue(o) is T v ? v : default;
        }

        private static bool Has(object o, string name) => o.GetType().GetField(name, Members) != null;

        private static void Set(object o, string name, object value)
        {
            FieldInfo f = o.GetType().GetField(name, Members);
            if (f != null) f.SetValue(o, value);
        }

        // world/probes_setup
        public static string Setup(WorldProbesSettings s, JObject p)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return MCPEnvelope.Error("Not in play mode", McpReason.InvalidParams, false);
            Type groupType = Find("MagicLightProbes.MagicLightProbes"), manager = Find("MagicLightProbes.MLPManager");
            if (groupType == null || manager == null) return MCPEnvelope.Error("Magic Light Probes is not in the project", McpReason.NotFound, false);
            List<Volume> volumes = Volumes(s, p["volumes"], out string error);
            if (volumes == null) return MCPEnvelope.Error(error, McpReason.InvalidParams, false);
            bool write = p["write"]?.Value<bool>() ?? true, lightMeshes = p["lightMeshes"]?.Value<bool>() ?? false;

            string folder = (s.toolFolder ?? "").Replace('\\', '/').TrimEnd('/');
            var shaders = new Dictionary<string, ComputeShader>
            {
                ["calculateVolumeFilling"] = AssetDatabase.LoadAssetAtPath<ComputeShader>(folder + "/Passes/Compute Shaders/RecalculateVolumeFilling.compute"),
                ["calculateProbeSpacing"] = AssetDatabase.LoadAssetAtPath<ComputeShader>(folder + "/Passes/Compute Shaders/CalculateProbeSpacing.compute"),
                ["calculateDistanceFromGeometry"] = AssetDatabase.LoadAssetAtPath<ComputeShader>(folder + "/Passes/Compute Shaders/CalculateDistanceFromGeometry.compute"),
            };
            if (shaders.Values.Any(c => c == null))
                return MCPEnvelope.Error("Magic Light Probes' compute shaders are not under " + folder + "/Passes/Compute Shaders (the settings' toolFolder)", McpReason.NotFound, false);
            string workPath = Application.dataPath + folder.Substring("Assets".Length);
            var paths = new Dictionary<string, object>
            {
                ["dataPath"] = Application.dataPath, ["workPath"] = workPath, ["workPathFound"] = true, ["assetEditorPath"] = workPath + "/Editor/",
                // a calculation that died leaves these set, they are saved with the scene, and the next one is refused
                ["calculatingVolume"] = false, ["mainIteratorUpdate"] = false,
            };

            List<Component> all = Resources.FindObjectsOfTypeAll(groupType).Cast<Component>().Where(v => v.gameObject.scene.IsValid() && v.hideFlags == HideFlags.None).ToList();
            var wanted = new HashSet<string>(volumes.Select(v => v.name));
            var removed = new JArray();
            foreach (Component stray in all.Where(v => !wanted.Contains(v.name)).ToList())
            {
                removed.Add(stray.name);
                all.Remove(stray);
                if (write) Object.DestroyImmediate(stray.gameObject);
            }
            int layers = s.solidLayers;
            int firstLayer = 0;
            while (firstLayer < 31 && (layers & (1 << firstLayer)) == 0) firstLayer++;

            var report = new JArray();
            var unknown = new SortedSet<string>(StringComparer.Ordinal);
            var said = new List<string>();
            int changes = removed.Count;
            for (int i = 0; i < volumes.Count; i++)
            {
                Volume d = volumes[i];
                WorldProgress.Report(d.name, (float)i / volumes.Count);
                Vector3 centre = (d.min + d.max) * 0.5f, size = d.max - d.min;
                said.Add(string.Format(IC, "{0}: {1:F0} x {2:F0} x {3:F0} m at {4} m", d.name, size.x, size.y, size.z, d.spacing.ToString(IC)));
                Component group = all.FirstOrDefault(v => v.name == d.name);
                var differs = new List<string>();
                if (group == null)
                {
                    differs.Add("no group");
                    if (write)
                    {
                        // as the tool's manager window makes one
                        IList list = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(groupType));
                        foreach (Component c in all) list.Add(c);
                        MethodInfo add = manager.GetMethods(Members).FirstOrDefault(m => m.Name == "AddVolume" && m.GetParameters().Length == 3);
                        if (add == null) return MCPEnvelope.Error("Magic Light Probes has no MLPManager.AddVolume of three arguments", McpReason.NotFound, false);
                        int before = list.Count;
                        add.Invoke(null, new object[] { list, centre, 1f });
                        if (list.Count == before) return MCPEnvelope.Error("Magic Light Probes made no group for " + d.name, McpReason.InvalidParams, false);
                        group = (Component)list[list.Count - 1];
                        group.name = d.name;
                        all.Add(group);
                    }
                }
                if (group != null)
                {
                    Transform t = group.transform;
                    if (t.position != centre || t.rotation != Quaternion.identity || t.lossyScale != Vector3.one)
                    {
                        differs.Add("it stands at " + t.position.ToString("F3", IC));
                        if (write) { t.position = centre; t.rotation = Quaternion.identity; t.localScale = Vector3.one; }
                    }
                    GameObject box = Get<GameObject>(group, "probesVolume");
                    if (box != null)
                    {
                        if (box.name != d.name + " Volume") { differs.Add("its box is named " + box.name); if (write) box.name = d.name + " Volume"; }
                        Transform b = box.transform;
                        if (b.localPosition != Vector3.zero || b.localRotation != Quaternion.identity || b.localScale != size)
                        {
                            differs.Add("its box is " + b.localScale.ToString("F3", IC));
                            if (write) { b.localPosition = Vector3.zero; b.localRotation = Quaternion.identity; b.localScale = size; }
                        }
                    }
                    foreach (KeyValuePair<string, ComputeShader> pair in shaders)
                    {
                        if (!Has(group, pair.Key)) { unknown.Add(pair.Key); continue; }
                        if (Get<ComputeShader>(group, pair.Key) == pair.Value) continue;
                        differs.Add(pair.Key + " is not handed over");
                        if (write) Set(group, pair.Key, pair.Value);
                    }
                    foreach (KeyValuePair<string, object> pair in paths)
                    {
                        if (!Has(group, pair.Key)) { unknown.Add(pair.Key); continue; }
                        object have = group.GetType().GetField(pair.Key, Members).GetValue(group);
                        // the tool writes its folders with either slash: the same folder is no difference
                        if (Equals(have, pair.Value) || (have is string a && pair.Value is string b && a.Replace('\\', '/').TrimEnd('/') == b.Replace('\\', '/').TrimEnd('/'))) continue;
                        differs.Add(pair.Key + " " + (have ?? "none"));
                        if (write) Set(group, pair.Key, pair.Value);
                    }

                    var values = new List<KeyValuePair<string, string>>();
                    string spacing = d.spacing.ToString("R", IC), corner = Mathf.Max(s.cornerSpacingLeast, d.spacing * s.cornerSpacingShare).ToString("R", IC);
                    foreach (string name in new[] { "volumeSpacing", "lastVolumeSpacing", "cornersDetectionThreshold", "lastCornersDetectionThreshold" }) values.Add(new KeyValuePair<string, string>(name, spacing));
                    foreach (string name in new[] { "cornerProbesSpacing", "lastCornerProbesSpacing" }) values.Add(new KeyValuePair<string, string>(name, corner));
                    values.Add(new KeyValuePair<string, string>("layerMask", layers.ToString(IC)));
                    values.Add(new KeyValuePair<string, string>("firstCollisionLayer", firstLayer.ToString(IC)));
                    foreach (WorldProbesSettings.GroupValue v in s.groupValues ?? new WorldProbesSettings.GroupValue[0])
                        if (!string.IsNullOrEmpty(v.name)) values.Add(new KeyValuePair<string, string>(v.name, v.value ?? ""));
                    var so = new SerializedObject(group);
                    bool wrote = false;
                    foreach (KeyValuePair<string, string> v in values)
                    {
                        SerializedProperty property = so.FindProperty(v.Key);
                        if (property == null) { unknown.Add(v.Key); continue; }
                        if (Same(property, v.Value, out string fault))
                        {
                            if (fault != null) return MCPEnvelope.Error("groupValues: " + v.Key + ": " + fault, McpReason.InvalidParams, false);
                            continue;
                        }
                        differs.Add(v.Key + " " + Read(property));
                        if (write) { Write(property, v.Value); wrote = true; }
                    }
                    if (wrote) so.ApplyModifiedPropertiesWithoutUndo();
                    if (write && differs.Count > 0) EditorUtility.SetDirty(group);
                }
                if (differs.Count > 0) changes++;
                report.Add(new JObject { ["group"] = d.name, ["differs"] = new JArray(differs) });
            }

            // the tool's root is no part of a world: its box meshes would ship
            bool tagged = false;
            if (!string.IsNullOrEmpty(s.toolsRoot))
            {
                GameObject tools = SceneManager.GetActiveScene().GetRootGameObjects().FirstOrDefault(g => g.name == s.toolsRoot);
                if (tools != null && !tools.CompareTag("EditorOnly"))
                {
                    changes++;
                    tagged = true;
                    if (write) { tools.tag = "EditorOnly"; EditorUtility.SetDirty(tools); }
                }
            }
            // a light mesh needs its trace points, or the tool takes it for one point at the world's origin
            int meshes = -1;
            Type lightMesh = Find("BakeryLightMesh");
            if (write && lightMeshes && lightMesh != null)
            {
                meshes = 0;
                foreach (Component lm in Object.FindObjectsByType(lightMesh, FindObjectsInactive.Exclude, FindObjectsSortMode.None))
                    if (LightMeshes.InitMLP(lm.gameObject).Contains("trace points")) meshes++;
            }
            if (write && (changes > 0 || meshes >= 0)) EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());

            return MCPJson.Ok(new JObject
            {
                ["written"] = write && (changes > 0 || meshes >= 0),
                ["identical"] = changes == 0,
                ["groups"] = volumes.Count,
                ["changes"] = report,
                ["removed"] = removed,
                ["toolsRootTagged"] = tagged,
                ["lightMeshesWithTracePoints"] = meshes >= 0 ? meshes : (JToken)JValue.CreateNull(),
                ["notOfThisVersion"] = new JArray(unknown),
                ["text"] = "probe groups: " + volumes.Count + " | " + string.Join(" | ", said) + (meshes >= 0 ? " | light meshes with trace points: " + meshes : ""),
            });
        }
    }
}
