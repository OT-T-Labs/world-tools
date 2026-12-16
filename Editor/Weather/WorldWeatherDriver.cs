using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using OTTLabs.Editor.MCP;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using static OTTLabs.Editor.MCP.OTTLabsMCPSchema;
using Object = UnityEngine.Object;

namespace OTTLabs.Editor.World
{
    /// <summary>
    /// The weather driver in a scene: the package's UdonSharp behaviour OTTLabs.WorldTools.Udon.WorldWeather on the
    /// object the settings name, with every value the settings give it. UdonSharp is reached by name: the assembly
    /// does not reference it.
    /// </summary>
    internal static class WorldWeatherDriver
    {
        private const string DriverType = "OTTLabs.WorldTools.Udon.WorldWeather";

        /// <summary>One serialized value of the driver: how it compares with what the behaviour holds, and how it is set.</summary>
        private sealed class Field
        {
            public string name;
            public Func<SerializedProperty, bool> same;
            public Action<SerializedProperty> set;
            public JToken shown;
        }

        private static Field Int(string name, int v) => new Field { name = name, same = p => p.intValue == v, set = p => p.intValue = v, shown = v };
        private static Field Bool(string name, bool v) => new Field { name = name, same = p => p.boolValue == v, set = p => p.boolValue = v, shown = v };
        private static Field Float(string name, float v) => new Field { name = name, same = p => p.floatValue == v, set = p => p.floatValue = v, shown = v };
        private static Field Colour(string name, Color v) => new Field { name = name, same = p => p.colorValue == v, set = p => p.colorValue = v, shown = new JArray(v.r, v.g, v.b, v.a) };
        private static Field Vec(string name, Vector3 v) => new Field { name = name, same = p => p.vector3Value == v, set = p => p.vector3Value = v, shown = new JArray(v.x, v.y, v.z) };
        private static Field Ref(string name, Object v) => new Field
        {
            name = name, same = p => p.objectReferenceValue == v, set = p => p.objectReferenceValue = v,
            shown = v == null ? JValue.CreateNull() : (JToken)(v is Component c ? WorldSolids.PathOf(c.transform) : v is GameObject g ? WorldSolids.PathOf(g.transform) : v.name),
        };
        private static Field Refs(string name, Object[] v) => new Field
        {
            name = name,
            same = p => p.arraySize == v.Length && Enumerable.Range(0, v.Length).All(i => p.GetArrayElementAtIndex(i).objectReferenceValue == v[i]),
            set = p => { p.arraySize = v.Length; for (int i = 0; i < v.Length; i++) p.GetArrayElementAtIndex(i).objectReferenceValue = v[i]; },
            shown = new JArray(v.Select(o => o == null ? "(none)" : o is Component c ? WorldSolids.PathOf(c.transform) : o is GameObject g ? WorldSolids.PathOf(g.transform) : o.name)),
        };

        private static T At<T>(string path, List<string> missing, string what) where T : Component
        {
            if (string.IsNullOrEmpty(path)) return null;
            GameObject go = MCPValueConverter.FindSceneObject(path);
            T c = go != null ? go.GetComponent<T>() : null;
            if (c == null) missing.Add(what + ": no " + typeof(T).Name + " at " + path);
            return c;
        }

        private static List<Field> Fields(WorldWeatherSettings s, Type behaviour, out string fault, List<string> missing)
        {
            fault = null;
            WorldRainSettings rain = s.rainSettings;
            if (rain == null) rain = WorldToolsSettings.Find<WorldRainSettings>(null, out _);
            MeshRenderer streaks = null, layer = null;
            Vector3 wind = new Vector3(0.35f, 1.8f, 5f), speed = new Vector3(10f, 13f, 16f);
            if (rain != null)
            {
                string[] paths = rain.renderers ?? new string[0];
                if (paths.Length > 0) streaks = At<MeshRenderer>(paths[0], missing, "the rain's streaks");
                if (paths.Length > 1) layer = At<MeshRenderer>(paths[1], missing, "the storm rain's layer");
                Material m = rain.material;
                if (m != null && m.HasProperty("_WindX") && m.HasProperty("_StormWindX") && m.HasProperty("_GaleWindX"))
                {
                    wind = new Vector3(m.GetFloat("_WindX"), m.GetFloat("_StormWindX"), m.GetFloat("_GaleWindX"));
                    speed = new Vector3(m.GetFloat("_Speed"), m.GetFloat("_StormSpeed"), m.GetFloat("_GaleSpeed"));
                }
            }
            var sheets = new List<Object>();
            foreach (string path in s.fogSheets ?? new string[0])
            {
                GameObject go = MCPValueConverter.FindSceneObject(path);
                if (go == null) missing.Add("a fog sheet: no object at " + path); else sheets.Add(go);
            }
            var listeners = new List<Object>();
            foreach (string path in s.listeners ?? new string[0])
            {
                GameObject go = MCPValueConverter.FindSceneObject(path);
                Component c = go != null ? go.GetComponent(behaviour) : null;
                if (c == null) missing.Add("a listener: no UdonSharp behaviour at " + path); else listeners.Add(c);
            }
            return new List<Field>
            {
                Int("rain", Mathf.Clamp(s.rain, 0, 3)), Bool("storm", s.storm), Bool("fog", s.fog), Float("trafficDensity", s.trafficDensity),
                Ref("rainRenderer", streaks), Ref("rainStormLayer", layer),
                Colour("rainColor", s.rainColor), Vec("rainAlpha", s.rainAlpha), Float("stormAlphaGain", s.stormAlphaGain), Vec("wind", wind), Vec("fallSpeed", speed),
                Refs("fogSheets", sheets.ToArray()),
                Ref("lightningLight", At<Light>(s.lightningLight, missing, "the lightning's light")),
                Float("lightningLightIntensity", s.lightningLightIntensity), Float("lightningLightPitch", s.lightningLightPitch),
                Float("stormMinInterval", s.stormInterval.x), Float("stormMaxInterval", s.stormInterval.y),
                Float("galeMinInterval", s.galeInterval.x), Float("galeMaxInterval", s.galeInterval.y),
                Ref("thunderSource", At<AudioSource>(s.thunderSource, missing, "the thunder's source")),
                Refs("thunderNear", (s.thunderNear ?? new AudioClip[0]).Cast<Object>().ToArray()), Refs("thunderFar", (s.thunderFar ?? new AudioClip[0]).Cast<Object>().ToArray()),
                Float("thunderVolume", s.thunderVolume), Float("undergroundBelowY", s.undergroundBelowY), Float("undergroundThunder", s.undergroundThunder),
                Refs("listeners", listeners.ToArray()), Bool("listenersPlayThunder", s.listenersPlayThunder),
                Bool("setQualityGlobals", s.setQualityGlobals), Float("depthOff", s.depthOff), Float("quality", s.quality),
            };
        }

        private static GameObject MakeObject(string path)
        {
            int cut = path.LastIndexOf('/');
            var go = new GameObject(cut < 0 ? path : path.Substring(cut + 1));
            if (cut > 0)
            {
                GameObject parent = MCPValueConverter.FindSceneObject(path.Substring(0, cut));
                if (parent == null) { Object.DestroyImmediate(go); return null; }
                go.transform.SetParent(parent.transform, false);
            }
            return go;
        }

        // world/weather_driver
        public static string Run(WorldWeatherSettings s, bool write)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return MCPEnvelope.Error("The editor is in play mode", McpReason.InvalidParams, false);
            if (string.IsNullOrEmpty(s.driverPath)) return MCPEnvelope.Error("The weather settings name no object for the driver", McpReason.InvalidParams, false);
            Type driver = OTTLabsMCPEditorUtil.FindTypeInAll(DriverType);
            Type behaviour = OTTLabsMCPEditorUtil.FindTypeInAll("UdonSharp.UdonSharpBehaviour");
            Type undo = OTTLabsMCPEditorUtil.FindTypeInAll("UdonSharpEditor.UdonSharpUndo");
            Type utility = OTTLabsMCPEditorUtil.FindTypeInAll("UdonSharpEditor.UdonSharpEditorUtility");
            if (driver == null || behaviour == null || undo == null || utility == null)
                return MCPEnvelope.Error("The weather driver is an UdonSharp behaviour: the VRChat Worlds SDK with UdonSharp is not in this project", McpReason.NotFound, false);

            GameObject go = MCPValueConverter.FindSceneObject(s.driverPath);
            Component proxy = go != null ? go.GetComponent(driver) : null;
            bool madeObject = false, added = false;
            if (write && go == null)
            {
                go = MakeObject(s.driverPath);
                if (go == null) return MCPEnvelope.Error("No object to put the driver under: " + s.driverPath, McpReason.NotFound, false);
                madeObject = true;
            }
            if (write && proxy == null)
            {
                MethodInfo add = undo.GetMethod("AddComponent", new[] { typeof(GameObject), typeof(Type) });
                proxy = add?.Invoke(null, new object[] { go, driver }) as Component;
                if (proxy == null) return MCPEnvelope.Error("UdonSharp did not add the driver to " + s.driverPath, McpReason.InvalidParams, false);
                added = true;
            }
            var missing = new List<string>();
            List<Field> fields = Fields(s, behaviour, out string fault, missing);
            if (fault != null) return MCPEnvelope.Error(fault, McpReason.InvalidParams, false);

            var differs = new JArray();
            var values = new JObject();
            foreach (Field f in fields) values[f.name] = f.shown;
            var noField = new JArray();
            if (proxy != null)
            {
                var so = new SerializedObject(proxy);
                foreach (Field f in fields)
                {
                    SerializedProperty p = so.FindProperty(f.name);
                    if (p == null) { noField.Add(f.name); continue; }
                    if (f.same(p)) continue;
                    differs.Add(f.name);
                    if (write) f.set(p);
                }
                if (write && differs.Count > 0) so.ApplyModifiedPropertiesWithoutUndo();
            }
            string sync = null;
            bool changed = madeObject || added || (write && differs.Count > 0);
            if (write && proxy != null)
            {
                // nothing of the weather is synced: every player has their own
                object ub = utility.GetMethod("GetBackingUdonBehaviour", new[] { behaviour })?.Invoke(null, new object[] { proxy });
                if (ub == null) return MCPEnvelope.Error("The driver has no backing UdonBehaviour: compile UdonSharp (udon/compile) and call again", McpReason.InvalidParams, false);
                // UdonSharp's own set-up of a behaviour: among other things it hides the backing behaviour in the inspector
                MethodInfo setup = utility.GetMethod("RunBehaviourSetup", BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static, null, new[] { behaviour }, null);
                HideFlags shown = ((Object)ub).hideFlags;
                setup?.Invoke(null, new object[] { proxy });
                if (((Object)ub).hideFlags != shown) changed = true;
                PropertyInfo method = ub.GetType().GetProperty("SyncMethod");
                if (method != null)
                {
                    object none = Enum.Parse(method.PropertyType, "None");
                    if (!Equals(method.GetValue(ub), none)) { method.SetValue(ub, none); EditorUtility.SetDirty((Object)ub); changed = true; }
                    sync = method.GetValue(ub).ToString();
                }
                if (changed)
                {
                    MethodInfo copy = utility.GetMethods(BindingFlags.Public | BindingFlags.Static)
                        .FirstOrDefault(m => m.Name == "CopyProxyToUdon" && m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType == behaviour);
                    copy?.Invoke(null, new object[] { proxy });
                    EditorUtility.SetDirty(proxy);
                    EditorSceneManager.MarkSceneDirty(go.scene);
                }
            }
            var result = new JObject
            {
                ["driver"] = s.driverPath,
                ["exists"] = proxy != null,
                ["madeObject"] = madeObject,
                ["added"] = added,
                ["written"] = write && changed,
                ["identical"] = proxy != null && differs.Count == 0 && !added && !madeObject,
                ["differs"] = differs,
                ["missing"] = new JArray(missing),
                ["sceneChanged"] = write && changed,
                ["values"] = values,
            };
            if (noField.Count > 0) result["fieldsTheBehaviourLacks"] = noField;
            if (sync != null) result["sync"] = sync;
            return MCPJson.Ok(result);
        }
    }

    /// <summary>The world/weather_driver endpoint and its menu items under OTT Labs > World Tools > Weather Driver.</summary>
    internal sealed class WorldWeatherDriverModule : IMcpModule, IMcpModuleRules
    {
        private const string Menu = WorldToolsWindow.WorldMenu + "Weather Driver/";

        private static readonly Dictionary<string, JObject> _annotations = new Dictionary<string, JObject>
        {
            ["world/weather_driver"] = Annotations("Set Up The Weather Driver", readOnly: false, destructive: false, idempotent: true, openWorld: false),
        };

        public IReadOnlyDictionary<string, JObject> Annotations => _annotations;
        public IReadOnlyDictionary<string, (string when, Func<JObject, bool> defers)> Deferring { get; } =
            new Dictionary<string, (string when, Func<JObject, bool> defers)>();
        public IEnumerable<string> SceneWriters => new[] { "world/weather_driver" };

        public IEnumerable<JObject> Tools()
        {
            JObject tool = T("world_weather_driver", "world/weather_driver",
                "Put the weather driver into the scene and give it the settings' values. The driver is the UdonSharp " +
                "behaviour OTTLabs.WorldTools.Udon.WorldWeather: at run time it sets the weather globals the package's " +
                "shaders read (rain level, storm, fog, traffic, the lightning's flash), switches the rain's streaks and the " +
                "fog's sheets, strikes at random while the storm is on and plays the thunder or hands it to its listeners. " +
                "Other behaviours set it with _SetRain, _SetStorm, _SetFog and _SetTraffic. The object the settings name " +
                "is made when it is missing, the behaviour is added when the object has none, and the rain's winds and " +
                "speeds are read off the rain material. With write false nothing is changed: the answer names the values " +
                "that differ from the settings.",
                Schema(null, new JObject
                {
                    ["settings"] = Str("Path of the weather settings asset (default: the only one in the project)"),
                    ["write"]    = Bool("Change the scene (default true)"),
                }));
            tool["returns"] = "{driver, exists, madeObject, added, written, identical, differs[], missing[], sceneChanged, values{<field>: value}, fieldsTheBehaviourLacks[]?, sync?}";
            yield return tool;
        }

        public bool TryHandle(string path, JObject p, out string result)
        {
            if (!_annotations.ContainsKey(path)) { result = null; return false; }
            var settings = WorldToolsSettings.Find<WorldWeatherSettings>(p, out string error);
            if (settings == null) { result = MCPEnvelope.Error(error, McpReason.NotFound, false); return true; }
            result = WorldWeatherDriver.Run(settings, p["write"]?.Value<bool>() ?? true);
            return true;
        }

        [MenuItem(Menu + "Compare With The Settings", false, 20)]
        private static void CompareMenu() => Run(new JObject { ["write"] = false });

        [MenuItem(Menu + "Set Up", false, 21)]
        private static void SetUpMenu() => Run(new JObject());

        [MenuItem(Menu + "Select Settings", false, 40)]
        private static void SelectMenu()
        {
            var settings = WorldToolsSettings.Find<WorldWeatherSettings>(null, out string error);
            if (settings == null) { Debug.LogWarning("[World Tools] " + error); return; }
            Selection.activeObject = settings;
            EditorGUIUtility.PingObject(settings);
        }

        private static void Run(JObject body)
        {
            var envelope = McpToolClient.CallNow("world/weather_driver", body);
            if (envelope?["success"]?.Value<bool>() == true)
                Debug.Log("[World Tools] world/weather_driver\n" + envelope["result"].ToString(Formatting.Indented));
            else
                Debug.LogError("[World Tools] world/weather_driver: " + envelope?["error"]);
        }
    }
}
