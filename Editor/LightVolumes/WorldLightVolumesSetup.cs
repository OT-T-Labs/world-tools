using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json.Linq;
using OTTLabs.Editor.MCP;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;
using VolumeBox = OTTLabs.Editor.World.WorldLightVolumesSettings.VolumeBox;

namespace OTTLabs.Editor.World
{
    /// <summary>
    /// The VRC Light Volumes of a world, from the boxes its settings name: one set-up object in Bakery mode, under it
    /// a volume a box with adaptive resolution, each baked by Bakery through a volume child of its own, and the
    /// weights that say which volume is read where two overlap. Running it again keeps the objects and puts the
    /// values back; a volume the settings no longer name is removed. VRC Light Volumes is reached by name.
    /// </summary>
    internal static class WorldLightVolumesSetup
    {
        [Serializable] private class VolumeList { public VolumeBox[] volumes; }

        private static List<VolumeBox> Boxes(WorldLightVolumesSettings s, out string fault)
        {
            fault = null;
            var boxes = new List<VolumeBox>(s.volumes ?? new VolumeBox[0]);
            if (!string.IsNullOrEmpty(s.volumesPath))
            {
                if (!File.Exists(s.volumesPath)) { fault = "The light volume settings name a volumes file that is missing: " + s.volumesPath; return null; }
                var doc = JsonUtility.FromJson<VolumeList>(File.ReadAllText(s.volumesPath));
                if (doc?.volumes != null) boxes.AddRange(doc.volumes);
            }
            if (boxes.Count == 0) { fault = "The light volume settings name no volume (volumes, volumesPath)"; return null; }
            foreach (VolumeBox b in boxes)
            {
                if (string.IsNullOrEmpty(b.name)) { fault = "A volume of the light volume settings has no name"; return null; }
                if (boxes.Count(q => q.name == b.name) > 1) { fault = "Two volumes of the light volume settings are named " + b.name; return null; }
                Vector3 size = b.max - b.min;
                if (size.x <= 0f || size.y <= 0f || size.z <= 0f || b.voxelsPerUnit <= 0f) { fault = b.name + ": a volume needs a box with room in it and voxels a metre above 0"; return null; }
            }
            return boxes;
        }

        private static T Get<T>(object o, string field) => (T)o.GetType().GetField(field).GetValue(o);

        private static void Put(object o, string field, object value)
        {
            FieldInfo f = o.GetType().GetField(field);
            f.SetValue(o, f.FieldType.IsEnum && value is string name ? Enum.Parse(f.FieldType, name) : value);
        }

        private static void Call(object o, string method) => o.GetType().GetMethod(method, Type.EmptyTypes).Invoke(o, null);

        // What a field holds against what it should hold, as a line for the answer.
        private static void Want<T>(object o, string field, T value, string who, List<string> changes)
        {
            object have = o.GetType().GetField(field)?.GetValue(o);
            if (have == null) { changes.Add(who + ": this version of VRC Light Volumes has no " + field); return; }
            if (have is float f && value is float g ? Mathf.Abs(f - g) > 1e-6f : !(have.GetType().IsEnum ? have.ToString().Equals(value as string) : have.Equals(value)))
                changes.Add(who + ": " + field + " " + have + " -> " + value);
        }

        // world/light_volumes_setup
        public static string Run(WorldLightVolumesSettings s, bool write)
        {
            Type setupType = OTTLabsMCPEditorUtil.FindTypeInAll("VRCLightVolumes.LightVolumeSetup");
            Type volumeType = OTTLabsMCPEditorUtil.FindTypeInAll("VRCLightVolumes.LightVolume");
            Type utils = OTTLabsMCPEditorUtil.FindTypeInAll("VRCLightVolumes.LVUtils");
            if (setupType == null || volumeType == null || utils == null) return MCPEnvelope.Error("VRC Light Volumes is not installed", McpReason.NotFound, false);
            MethodInfo setLossyScale = utils.GetMethod("SetLossyScale", BindingFlags.Public | BindingFlags.Static);
            if (setLossyScale == null) return MCPEnvelope.Error("This version of VRC Light Volumes has no LVUtils.SetLossyScale", McpReason.NotFound, false);
            if (EditorApplication.isPlayingOrWillChangePlaymode) return MCPEnvelope.Error("Not in play mode", McpReason.InvalidParams, false);
            List<VolumeBox> boxes = Boxes(s, out string fault);
            if (fault != null) return MCPEnvelope.Error(fault, McpReason.InvalidParams, false);
            string setupName = string.IsNullOrEmpty(s.setupName) ? "Light Volumes" : s.setupName;

            Scene active = SceneManager.GetActiveScene();
            Component[] setups = Object.FindObjectsByType(setupType, FindObjectsInactive.Include, FindObjectsSortMode.InstanceID).Cast<Component>().ToArray();
            Component setup = setups.FirstOrDefault(c => c.gameObject.scene == active) ?? setups.FirstOrDefault();

            // ---- what differs from the settings
            var changes = new List<string>();
            var names = new HashSet<string>(boxes.Select(b => b.name));
            if (setup == null) changes.Add("the set-up object " + setupName + " is made");
            else
            {
                if (setup.gameObject.name != setupName) changes.Add("the set-up's name " + setup.gameObject.name + " -> " + setupName);
                Want(setup, "BakingMode", "Bakery", "set-up", changes);
                Want(setup, "FixLightProbesL1", true, "set-up", changes);
                Want(setup, "Denoise", true, "set-up", changes);
                Want(setup, "LightProbesBlending", s.lightProbesBlending, "set-up", changes);
                Want(setup, "SharpBounds", s.sharpBounds, "set-up", changes);
                Want(setup, "AutoUpdateVolumes", false, "set-up", changes);
                if (Get<Object>(setup, "LightVolumeManager") == null) changes.Add("set-up: no manager");
                foreach (Transform child in setup.transform)
                    if (child.GetComponent(volumeType) != null && !names.Contains(child.name)) changes.Add(child.name + ": removed, the settings do not name it");
                var listed = Get<IList>(setup, "LightVolumes");
                var weights = Get<IList>(setup, "LightVolumesWeights");
                foreach (VolumeBox b in boxes)
                {
                    Transform t = setup.transform.Find(b.name);
                    Component lv = t != null ? t.GetComponent(volumeType) : null;
                    if (lv == null) { changes.Add(b.name + ": made"); continue; }
                    Vector3 centre = (b.min + b.max) * 0.5f, size = b.max - b.min;
                    if ((t.position - centre).sqrMagnitude > 1e-8f) changes.Add(b.name + ": position " + t.position + " -> " + centre);
                    if (Quaternion.Angle(t.rotation, Quaternion.identity) > 1e-3f) changes.Add(b.name + ": turned");
                    if ((t.lossyScale - size).sqrMagnitude > 1e-8f) changes.Add(b.name + ": size " + t.lossyScale + " -> " + size);
                    Want(lv, "Dynamic", false, b.name, changes);
                    Want(lv, "Additive", false, b.name, changes);
                    Want(lv, "Color", Color.white, b.name, changes);
                    Want(lv, "Intensity", 1f, b.name, changes);
                    Want(lv, "SmoothBlending", s.smoothBlending, b.name, changes);
                    Want(lv, "Bake", true, b.name, changes);
                    Want(lv, "PointLightShadows", false, b.name, changes);
                    Want(lv, "AdaptiveResolution", true, b.name, changes);
                    Want(lv, "VoxelsPerUnit", b.voxelsPerUnit, b.name, changes);
                    if (t.childCount == 0) changes.Add(b.name + ": no Bakery volume child");
                    int at = listed.IndexOf(lv);
                    if (at < 0 || at >= weights.Count) changes.Add(b.name + ": not in the set-up's list");
                    else if (Mathf.Abs((float)weights[at] - b.weight) > 1e-6f) changes.Add(b.name + ": weight " + weights[at] + " -> " + b.weight);
                }
            }

            // ---- put it right
            if (write && changes.Count > 0)
            {
                if (setup == null) setup = new GameObject(setupName).AddComponent(setupType);
                setup.gameObject.name = setupName;
                Put(setup, "BakingMode", "Bakery");
                Put(setup, "FixLightProbesL1", true);
                Put(setup, "Denoise", true);
                Put(setup, "LightProbesBlending", s.lightProbesBlending);
                Put(setup, "SharpBounds", s.sharpBounds);
                Put(setup, "AutoUpdateVolumes", false);
                Call(setup, "SetupDependencies");
                for (int i = setup.transform.childCount - 1; i >= 0; i--)
                {
                    Transform child = setup.transform.GetChild(i);
                    if (child.GetComponent(volumeType) != null && !names.Contains(child.name)) Object.DestroyImmediate(child.gameObject);
                }
                foreach (VolumeBox b in boxes)
                {
                    Transform t = setup.transform.Find(b.name);
                    GameObject go;
                    Component lv;
                    if (t == null)
                    {
                        go = new GameObject(b.name);
                        go.transform.SetParent(setup.transform, false);
                        lv = go.AddComponent(volumeType);
                        Call(lv, "Reset");
                    }
                    else
                    {
                        go = t.gameObject;
                        lv = go.GetComponent(volumeType);
                        if (lv == null) lv = go.AddComponent(volumeType);
                    }
                    go.transform.position = (b.min + b.max) * 0.5f;
                    go.transform.rotation = Quaternion.identity;
                    ParameterInfo[] ps = setLossyScale.GetParameters();
                    var args = new object[ps.Length];
                    args[0] = go.transform; args[1] = b.max - b.min;
                    for (int i = 2; i < ps.Length; i++) args[i] = ps[i].DefaultValue;
                    setLossyScale.Invoke(null, args);
                    Put(lv, "Dynamic", false);
                    Put(lv, "Additive", false);
                    Put(lv, "Color", Color.white);
                    Put(lv, "Intensity", 1f);
                    Put(lv, "SmoothBlending", s.smoothBlending);
                    Put(lv, "Bake", true);
                    Put(lv, "PointLightShadows", false);
                    Put(lv, "AdaptiveResolution", true);
                    Put(lv, "VoxelsPerUnit", b.voxelsPerUnit);
                    Call(lv, "SetupDependencies");
                    Call(lv, "RecalculateAdaptiveResolution");
                    Call(lv, "SetupBakeryDependencies");
                    EditorUtility.SetDirty(go);
                    EditorUtility.SetDirty(lv);
                }
                Call(setup, "RefreshVolumesList");
                var listed = Get<IList>(setup, "LightVolumes");
                var weights = Get<IList>(setup, "LightVolumesWeights");
                for (int i = 0; i < listed.Count && i < weights.Count; i++)
                    foreach (VolumeBox b in boxes)
                        if (listed[i] as Component != null && ((Component)listed[i]).gameObject.name == b.name) weights[i] = b.weight;
                Call(setup, "SyncUdonScript");
                EditorUtility.SetDirty(setup);
                EditorSceneManager.MarkSceneDirty(setup.gameObject.scene);
            }

            // ---- what stands
            var rows = new JArray();
            long voxels = 0;
            foreach (VolumeBox b in boxes)
            {
                Transform t = setup != null ? setup.transform.Find(b.name) : null;
                Component lv = t != null ? t.GetComponent(volumeType) : null;
                var row = new JObject { ["name"] = b.name, ["voxelsPerUnit"] = Math.Round(b.voxelsPerUnit, 4), ["weight"] = Math.Round(b.weight, 4) };
                if (lv != null)
                {
                    var res = Get<Vector3Int>(lv, "Resolution");
                    long n = (long)res.x * res.y * res.z;
                    voxels += n;
                    row["resolution"] = new JArray(res.x, res.y, res.z);
                    row["voxels"] = n;
                    row["bakeryVolume"] = t.childCount > 0;
                }
                rows.Add(row);
            }
            return MCPJson.Ok(new JObject
            {
                ["written"] = write && changes.Count > 0,
                ["identical"] = changes.Count == 0,
                ["setup"] = setup != null ? WorldSolids.PathOf(setup.transform) : null,
                ["manager"] = setup != null && Get<Object>(setup, "LightVolumeManager") != null,
                ["listed"] = setup != null ? Get<IList>(setup, "LightVolumes").Count : 0,
                ["voxels"] = voxels,
                ["changes"] = new JArray(changes),
                ["volumes"] = rows,
            });
        }
    }
}
