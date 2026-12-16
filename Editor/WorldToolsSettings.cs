using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using OTTLabs.Editor.MCP;
using UnityEditor;
using UnityEngine;

namespace OTTLabs.Editor.World
{
    /// <summary>
    /// The settings assets of the tools: one ScriptableObject a tool and world. Finds the asset a call means, and reads
    /// and writes any of them as JSON through its serialized properties, an asset reference as the asset's path.
    /// </summary>
    internal static class WorldToolsSettings
    {
        private static readonly Dictionary<string, Type> _types = new Dictionary<string, Type>
        {
            ["rain"] = typeof(WorldRainSettings),
            ["vertex_ao"] = typeof(WorldVertexAOSettings),
            ["light_volumes"] = typeof(WorldLightVolumesSettings),
            ["atlas"] = typeof(WorldAtlasSettings),
            ["probes"] = typeof(WorldProbesSettings),
            ["exposure"] = typeof(WorldExposureSettings),
            ["wet_mask"] = typeof(WorldWetMaskSettings),
            ["weather"] = typeof(WorldWeatherSettings),
            ["lightmaps"] = typeof(WorldLightmapSettings),
            ["bake"] = typeof(WorldBakeSettings),
            ["occlusion"] = typeof(WorldOcclusionSettings),
            ["size"] = typeof(WorldSizeSettings),
            ["gate"] = typeof(WorldGateSettings),
            ["combine"] = typeof(WorldCombineSettings),
            ["diet"] = typeof(WorldDietSettings),
            ["build"] = typeof(WorldBuildSettings),
            ["sky"] = typeof(WorldSkySettings),
            ["foliage"] = typeof(WorldFoliageSettings),
            ["surgery"] = typeof(WorldSurgerySettings),
            ["hygiene"] = typeof(WorldHygieneSettings),
        };

        /// <summary>Every tool that has settings, with the assets of its type in the project.</summary>
        public static JArray List()
        {
            var list = new JArray();
            foreach (var pair in _types)
                list.Add(new JObject { ["tool"] = pair.Key, ["type"] = pair.Value.Name, ["assets"] = new JArray(Assets(pair.Value)) });
            return list;
        }

        public static string[] Assets(Type type) =>
            AssetDatabase.FindAssets("t:" + type.Name)
                .Select(AssetDatabase.GUIDToAssetPath)
                .Where(path => AssetDatabase.GetMainAssetTypeAtPath(path) == type)
                .OrderBy(path => path, StringComparer.Ordinal)
                .ToArray();

        /// <summary>The asset "settings" names, or the only one of its type in the project.</summary>
        public static T Find<T>(JObject p, out string error) where T : ScriptableObject
        {
            error = null;
            string path = p?["settings"]?.ToString();
            if (!string.IsNullOrEmpty(path))
            {
                var named = AssetDatabase.LoadAssetAtPath<T>(path);
                if (named == null) error = "No " + typeof(T).Name + " at " + path;
                return named;
            }
            string[] found = Assets(typeof(T));
            if (found.Length == 1) return AssetDatabase.LoadAssetAtPath<T>(found[0]);
            error = found.Length == 0
                ? "This project has no " + typeof(T).Name + ": create one with world/settings {create: true} or Assets > Create > OTT Labs > World Tools"
                : "This project has " + found.Length + " " + typeof(T).Name + " assets, name one in \"settings\": " + string.Join(", ", found);
            return null;
        }

        // world/settings
        public static string Handle(JObject p)
        {
            string tool = p["tool"]?.ToString();
            if (string.IsNullOrEmpty(tool)) return MCPJson.Ok(new JObject { ["tools"] = List() });
            if (!_types.TryGetValue(tool, out var type))
                return MCPEnvelope.Error("No tool '" + tool + "' with settings; there are: " + string.Join(", ", _types.Keys), McpReason.InvalidParams, false);

            string path = p["settings"]?.ToString();
            bool create = p["create"]?.Value<bool>() ?? false;
            ScriptableObject asset;
            bool created = false;
            if (create)
            {
                if (string.IsNullOrEmpty(path) || !path.EndsWith(".asset", StringComparison.Ordinal))
                    return MCPEnvelope.Error("create needs \"settings\": the .asset path to write", McpReason.InvalidParams, false);
                if (AssetDatabase.LoadMainAssetAtPath(path) != null)
                    return MCPEnvelope.Error("There is an asset at " + path + " already", McpReason.InvalidParams, false);
                string folderError = OTTLabsMCPEditorUtil.EnsureFolder(System.IO.Path.GetDirectoryName(path));
                if (folderError != null) return MCPEnvelope.Error(folderError, McpReason.InvalidParams, false);
                asset = ScriptableObject.CreateInstance(type);
                AssetDatabase.CreateAsset(asset, path);
                created = true;
            }
            else if (!string.IsNullOrEmpty(path))
            {
                asset = AssetDatabase.LoadAssetAtPath(path, type) as ScriptableObject;
                if (asset == null) return MCPEnvelope.Error("No " + type.Name + " at " + path, McpReason.NotFound, false);
            }
            else
            {
                string[] found = Assets(type);
                if (found.Length != 1)
                    return MCPEnvelope.Error(found.Length == 0
                        ? "This project has no " + type.Name + ": pass create and the path to write"
                        : "This project has " + found.Length + " " + type.Name + " assets, name one in \"settings\": " + string.Join(", ", found),
                        McpReason.NotFound, false);
                asset = AssetDatabase.LoadAssetAtPath(found[0], type) as ScriptableObject;
            }

            if (p["set"] is JObject set)
            {
                var so = new SerializedObject(asset);
                foreach (var value in set.Properties())
                {
                    var property = so.FindProperty(value.Name);
                    if (property == null || value.Name == "m_Script")
                        return Failed(asset, created, "No setting '" + value.Name + "'; there are: " + string.Join(", ", Names(so)));
                    string error = Write(property, value.Value);
                    if (error != null) return Failed(asset, created, value.Name + ": " + error);
                }
                so.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(asset);
            }
            AssetDatabase.SaveAssetIfDirty(asset);

            return MCPJson.Ok(new JObject
            {
                ["tool"]    = tool,
                ["path"]    = AssetDatabase.GetAssetPath(asset),
                ["created"] = created,
                ["values"]  = ToJson(asset),
            });
        }

        // Nothing of a refused call stays: a new asset is deleted, an existing one keeps its saved values.
        private static string Failed(ScriptableObject asset, bool created, string message)
        {
            if (created) AssetDatabase.DeleteAsset(AssetDatabase.GetAssetPath(asset));
            return MCPEnvelope.Error(message, McpReason.InvalidParams, false);
        }

        private static IEnumerable<string> Names(SerializedObject so)
        {
            var it = so.GetIterator();
            for (bool enter = true; it.NextVisible(enter); enter = false)
                if (it.name != "m_Script") yield return it.name;
        }

        public static JObject ToJson(ScriptableObject asset)
        {
            var so = new SerializedObject(asset);
            var result = new JObject();
            var it = so.GetIterator();
            for (bool enter = true; it.NextVisible(enter); enter = false)
                if (it.name != "m_Script") result[it.name] = Read(it);
            return result;
        }

        private static double R(float f) => Math.Round(f, 6);

        private static JToken Read(SerializedProperty p)
        {
            switch (p.propertyType)
            {
                case SerializedPropertyType.Integer: return p.longValue;
                case SerializedPropertyType.LayerMask: return p.intValue;
                case SerializedPropertyType.Boolean: return p.boolValue;
                case SerializedPropertyType.Float:   return R(p.floatValue);
                case SerializedPropertyType.String:  return p.stringValue;
                case SerializedPropertyType.Enum:
                    return p.enumValueIndex >= 0 && p.enumValueIndex < p.enumNames.Length ? p.enumNames[p.enumValueIndex] : (JToken)p.intValue;
                case SerializedPropertyType.ObjectReference:
                    return p.objectReferenceValue == null ? JValue.CreateNull() : (JToken)AssetDatabase.GetAssetPath(p.objectReferenceValue);
                case SerializedPropertyType.Rect:
                    var r = p.rectValue;
                    return new JObject { ["x"] = R(r.x), ["y"] = R(r.y), ["width"] = R(r.width), ["height"] = R(r.height) };
                case SerializedPropertyType.Bounds:
                    var box = p.boundsValue;
                    return new JObject
                    {
                        ["min"] = new JArray(R(box.min.x), R(box.min.y), R(box.min.z)),
                        ["max"] = new JArray(R(box.max.x), R(box.max.y), R(box.max.z)),
                    };
                case SerializedPropertyType.Vector2: return new JArray(R(p.vector2Value.x), R(p.vector2Value.y));
                case SerializedPropertyType.Vector3: return new JArray(R(p.vector3Value.x), R(p.vector3Value.y), R(p.vector3Value.z));
                case SerializedPropertyType.Vector4: return new JArray(R(p.vector4Value.x), R(p.vector4Value.y), R(p.vector4Value.z), R(p.vector4Value.w));
                case SerializedPropertyType.Color:   return new JArray(R(p.colorValue.r), R(p.colorValue.g), R(p.colorValue.b), R(p.colorValue.a));
                case SerializedPropertyType.Generic:
                    if (p.isArray)
                    {
                        var array = new JArray();
                        for (int i = 0; i < p.arraySize; i++) array.Add(Read(p.GetArrayElementAtIndex(i)));
                        return array;
                    }
                    var o = new JObject();
                    var it = p.Copy();
                    var end = p.GetEndProperty();
                    for (bool enter = true; it.NextVisible(enter) && !SerializedProperty.EqualContents(it, end); enter = false)
                        o[it.name] = Read(it);
                    return o;
                default:
                    return JValue.CreateNull();
            }
        }

        private static string Write(SerializedProperty p, JToken v)
        {
            try
            {
                switch (p.propertyType)
                {
                    case SerializedPropertyType.Integer: p.longValue = v.Value<long>(); return null;
                    case SerializedPropertyType.LayerMask: p.intValue = v.Value<int>(); return null;
                    case SerializedPropertyType.Boolean: p.boolValue = v.Value<bool>(); return null;
                    case SerializedPropertyType.Float:   p.floatValue = v.Value<float>(); return null;
                    case SerializedPropertyType.String:  p.stringValue = v.Type == JTokenType.Null ? "" : v.ToString(); return null;
                    case SerializedPropertyType.Enum:
                        int index = v.Type == JTokenType.Integer ? v.Value<int>() : Array.IndexOf(p.enumNames, v.ToString());
                        if (index < 0 || index >= p.enumNames.Length) return "one of " + string.Join(", ", p.enumNames);
                        p.enumValueIndex = index;
                        return null;
                    case SerializedPropertyType.ObjectReference:
                        if (v.Type == JTokenType.Null || v.ToString().Length == 0) { p.objectReferenceValue = null; return null; }
                        string assetPath = v.ToString();
                        // the file's main object first: a model file holds its parts as objects of the same type
                        var main = AssetDatabase.LoadMainAssetAtPath(assetPath);
                        if (main != null)
                        {
                            p.objectReferenceValue = main;
                            if (p.objectReferenceValue == main) return null;
                        }
                        foreach (var candidate in AssetDatabase.LoadAllAssetsAtPath(assetPath))
                        {
                            if (candidate == null) continue;
                            p.objectReferenceValue = candidate;
                            if (p.objectReferenceValue == candidate) return null;
                        }
                        return "no asset of the setting's type at " + assetPath;
                    case SerializedPropertyType.Rect:
                        if (v is JArray ra && ra.Count == 4)
                            p.rectValue = new Rect(ra[0].Value<float>(), ra[1].Value<float>(), ra[2].Value<float>(), ra[3].Value<float>());
                        else if (v is JObject ro)
                            p.rectValue = new Rect(ro["x"].Value<float>(), ro["y"].Value<float>(), ro["width"].Value<float>(), ro["height"].Value<float>());
                        else return "a rect is {x, y, width, height} or [x, y, width, height]";
                        return null;
                    case SerializedPropertyType.Bounds:
                        if (!(v is JObject bo) || !(bo["min"] is JArray) || !(bo["max"] is JArray)) return "a box is {min: [x, y, z], max: [x, y, z]}";
                        var bounds = new Bounds();
                        bounds.SetMinMax(new Vector3(F(bo["min"], 0), F(bo["min"], 1), F(bo["min"], 2)), new Vector3(F(bo["max"], 0), F(bo["max"], 1), F(bo["max"], 2)));
                        p.boundsValue = bounds;
                        return null;
                    case SerializedPropertyType.Vector2: p.vector2Value = new Vector2(F(v, 0), F(v, 1)); return null;
                    case SerializedPropertyType.Vector3: p.vector3Value = new Vector3(F(v, 0), F(v, 1), F(v, 2)); return null;
                    case SerializedPropertyType.Vector4: p.vector4Value = new Vector4(F(v, 0), F(v, 1), F(v, 2), F(v, 3)); return null;
                    case SerializedPropertyType.Color:   p.colorValue = new Color(F(v, 0), F(v, 1), F(v, 2), ((JArray)v).Count > 3 ? F(v, 3) : 1f); return null;
                    case SerializedPropertyType.Generic:
                        if (p.isArray)
                        {
                            if (!(v is JArray items)) return "an array";
                            p.arraySize = items.Count;
                            for (int i = 0; i < items.Count; i++)
                            {
                                string error = Write(p.GetArrayElementAtIndex(i), items[i]);
                                if (error != null) return "[" + i + "] " + error;
                            }
                            return null;
                        }
                        if (!(v is JObject fields)) return "an object";
                        foreach (var field in fields.Properties())
                        {
                            var child = p.FindPropertyRelative(field.Name);
                            if (child == null) return "no field '" + field.Name + "'";
                            string error = Write(child, field.Value);
                            if (error != null) return field.Name + ": " + error;
                        }
                        return null;
                    default:
                        return "a setting of this kind cannot be written";
                }
            }
            catch (Exception ex)
            {
                return ex.Message;
            }
        }

        private static float F(JToken v, int i) => ((JArray)v)[i].Value<float>();
    }
}
