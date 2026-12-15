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
    /// <summary>
    /// The weather for a look in the editor. At runtime a world's weather driver sets the shader globals that
    /// WeatherState.cginc and RainState.cginc read; in edit mode nobody does, and every shader shows its default (heavy
    /// rain, a gusty wind, the usual lightning, fog, normal traffic). The preview sets the globals for a state as if
    /// it had stood for long, so nothing fades; clearing them returns to the default. Nothing is saved: the globals
    /// live in the editor's graphics state.
    ///
    /// The channels: rain 0 off, 0.45 light, 1 heavy, 1.45 storm; wind 0.6 calm, 1 gusty, 2.2 gale; lightning 0 none,
    /// 1 the usual, 2.5 lots; traffic 0 to 1.43 (a density over 0.7); fog 1 on, 0.5 off. What the wet surfaces read
    /// is the rain's off-ness: 0 heavy and storm, 0.5 light, 1 off.
    /// </summary>
    internal sealed class WorldWeatherPreview : IMcpModule, IMcpModuleRules
    {
        private const string Menu = WorldToolsWindow.WorldMenu + "Weather Preview/";
        private const float LongAgo = -100000f;
        private const float Fade = 12f;
        private static readonly float[] RainAmount = { 0f, 0.45f, 1f, 1.45f };
        private static readonly float[] RainOff = { 1f, 0.5f, 0f, 0f };
        private static readonly float[] Traffic = { 0f, 0.4f / 0.7f, 1f, 1f / 0.7f };
        private static readonly string[] Levels = { "off", "light", "heavy", "storm" };

        private static readonly Dictionary<string, JObject> _annotations = new Dictionary<string, JObject>
        {
            ["world/weather_preview"] = Annotations("Preview The Weather", readOnly: false, destructive: false, idempotent: true, openWorld: false),
            ["world/weather_state"]   = Annotations("Weather The Shaders See", readOnly: true, destructive: false, idempotent: true, openWorld: false),
        };

        public IReadOnlyDictionary<string, JObject> Annotations => _annotations;
        public IReadOnlyDictionary<string, (string when, Func<JObject, bool> defers)> Deferring { get; } =
            new Dictionary<string, (string when, Func<JObject, bool> defers)>();
        public IEnumerable<string> SceneWriters => Array.Empty<string>();

        private static JObject Returns(JObject tool, string returns) { tool["returns"] = returns; return tool; }

        public IEnumerable<JObject> Tools()
        {
            yield return Returns(T("world_weather_preview", "world/weather_preview",
                "Set the weather the shaders show in the editor, as if it had stood for long: by level (rain off, light, " +
                "heavy or storm, with the storm switch, fog and traffic as a weather driver maps them) or by the channels' " +
                "own numbers. clear returns to the shaders' default. For looks and renders in edit mode; nothing is saved, " +
                "and entering play mode hands the weather to the world's driver.",
                Schema(null, new JObject
                {
                    ["level"]     = Str("The rain level", Levels),
                    ["storm"]     = Bool("The storm switch: wind and lightning (default true)"),
                    ["fogOn"]     = Bool("Fog on (default true)"),
                    ["trafficLevel"] = Int("Far traffic 0 to 3 (default 2, normal)"),
                    ["rain"]      = Num("Rain amount instead of a level: 0 off, 0.45 light, 1 heavy, 1.45 storm"),
                    ["wind"]      = Num("Wind: 0.6 calm, 1 gusty, 2.2 gale (default 1)"),
                    ["lightning"] = Num("Lightning: 0 none, 1 the usual, 2.5 lots (default 1)"),
                    ["traffic"]   = Num("Far traffic: 0 to 1.43 (default 1)"),
                    ["fog"]       = Num("Fog: 1 on, 0.5 off (default 1)"),
                    ["rainOff"]   = Num("With rain: what the wet surfaces read, 0 heavy, 0.5 light, 1 off (default 1 - rain)"),
                    ["clear"]     = Bool("Clear the preview: the shaders' default"),
                })),
                "{set, rain, wind, lightning, traffic, fog, rainOff} | {set: false}");

            yield return Returns(T("world_weather_state", "world/weather_state",
                "The weather globals as they stand and what the shaders make of them now: whether a weather is set at all, " +
                "the channels after their fade, the rain per speed class of the wet surfaces, the lightning flash.",
                Schema()),
                "{set, now{rain, wind, lightning, traffic, fog}, rainNow{impacts, running, staying}, flash, globals{...}}");
        }

        public bool TryHandle(string path, JObject p, out string result)
        {
            switch (path)
            {
                case "world/weather_preview": result = Preview(p); return true;
                case "world/weather_state":   result = State(); return true;
                default:                      result = null; return false;
            }
        }

        private static string Preview(JObject p)
        {
            if (p["clear"]?.Value<bool>() == true)
            {
                Shader.SetGlobalFloat("_UdonRainOff", 0f);
                Shader.SetGlobalVector("_UdonRainFrom", Vector4.zero);
                Shader.SetGlobalFloat("_UdonRainAt", 0f);
                Shader.SetGlobalVector("_UdonWeatherTo", Vector4.zero);
                Shader.SetGlobalVector("_UdonWeatherFrom", Vector4.zero);
                Shader.SetGlobalVector("_UdonWeather2To", Vector4.zero);
                Shader.SetGlobalVector("_UdonWeather2From", Vector4.zero);
                Shader.SetGlobalFloat("_UdonWeatherAt", 0f);
                Shader.SetGlobalFloat("_UdonWeatherClock", 0f);
                SceneView.RepaintAll();
                return MCPJson.Ok(new JObject { ["set"] = false });
            }

            float rain, wind, lightning, traffic, fog, off;
            string level = p["level"]?.ToString();
            if (!string.IsNullOrEmpty(level))
            {
                int index = Array.IndexOf(Levels, level);
                if (index < 0) return MCPEnvelope.Error("level is one of " + string.Join(", ", Levels), McpReason.InvalidParams, false);
                bool storm = p["storm"]?.Value<bool>() ?? true;
                int trafficLevel = Mathf.Clamp(p["trafficLevel"]?.Value<int>() ?? 2, 0, 3);
                rain = RainAmount[index];
                off = RainOff[index];
                wind = index == 3 ? 2.2f : (storm ? 1f : 0.6f);
                lightning = storm ? (index == 3 ? 2.5f : 1f) : 0f;
                traffic = Traffic[trafficLevel];
                fog = (p["fogOn"]?.Value<bool>() ?? true) ? 1f : 0.5f;
            }
            else if (p["rain"] != null)
            {
                rain = p["rain"].Value<float>();
                wind = p["wind"]?.Value<float>() ?? 1f;
                lightning = p["lightning"]?.Value<float>() ?? 1f;
                traffic = p["traffic"]?.Value<float>() ?? 1f;
                fog = p["fog"]?.Value<float>() ?? 1f;
                off = Mathf.Clamp01(p["rainOff"]?.Value<float>() ?? 1f - rain);
            }
            else return MCPEnvelope.Error("level, rain or clear is required", McpReason.InvalidParams, false);

            var to = new Vector4(rain, wind, lightning, 1f);
            var to2 = new Vector4(traffic, fog, 0f, 0f);
            Shader.SetGlobalVector("_UdonWeatherFrom", to);
            Shader.SetGlobalVector("_UdonWeatherTo", to);
            Shader.SetGlobalVector("_UdonWeather2From", to2);
            Shader.SetGlobalVector("_UdonWeather2To", to2);
            // the change lies far in the past, so every channel is at its target, and the wind clock reads wind x time
            Shader.SetGlobalFloat("_UdonWeatherAt", LongAgo);
            Shader.SetGlobalFloat("_UdonWeatherClock", LongAgo * wind);
            Shader.SetGlobalFloat("_UdonRainOff", off);
            Shader.SetGlobalVector("_UdonRainFrom", new Vector4(off, off, off, 0f));
            Shader.SetGlobalFloat("_UdonRainAt", LongAgo);
            SceneView.RepaintAll();
            return MCPJson.Ok(new JObject
            {
                ["set"] = true, ["rain"] = R(rain), ["wind"] = R(wind), ["lightning"] = R(lightning), ["traffic"] = R(traffic), ["fog"] = R(fog),
                ["rainOff"] = R(off),
            });
        }

        private static double R(float f) => Math.Round(f, 3);

        // the shaders' own reckoning, with the clock they read (the engine's time in edit mode, the level's time in play mode)
        private static string State()
        {
            Vector4 from = Shader.GetGlobalVector("_UdonWeatherFrom"), to = Shader.GetGlobalVector("_UdonWeatherTo");
            Vector4 from2 = Shader.GetGlobalVector("_UdonWeather2From"), to2 = Shader.GetGlobalVector("_UdonWeather2To");
            float at = Shader.GetGlobalFloat("_UdonWeatherAt");
            float t = Application.isPlaying ? Time.timeSinceLevelLoad : Time.time;
            bool set = to.w >= 0.5f;
            float k = Mathf.Clamp01((t - at) / Fade);
            Vector4 now = set ? Vector4.Lerp(from, to, k) : Vector4.one;
            float traffic = set ? Mathf.Lerp(from2.x, to2.x, k) : 1f;
            float fog = set ? Mathf.Lerp(from2.y, to2.y, k) : 1f;

            float rainOff = Mathf.Clamp01(Shader.GetGlobalFloat("_UdonRainOff"));
            Vector4 rainFrom = Shader.GetGlobalVector("_UdonRainFrom");
            float rainAt = Shader.GetGlobalFloat("_UdonRainAt");
            float RainNow(float fromOff, float wetting, float drying)
            {
                fromOff = Mathf.Clamp01(fromOff);
                float duration = rainOff < fromOff ? wetting : drying;
                return 1f - Mathf.Lerp(fromOff, rainOff, Mathf.Clamp01((t - rainAt) / duration));
            }

            return MCPJson.Ok(new JObject
            {
                ["set"] = set,
                ["now"] = new JObject { ["rain"] = R(now.x), ["wind"] = R(now.y), ["lightning"] = R(now.z), ["traffic"] = R(traffic), ["fog"] = R(fog) },
                ["rainNow"] = new JObject
                {
                    ["impacts"] = R(RainNow(rainFrom.x, 2f, 4f)), ["running"] = R(RainNow(rainFrom.y, 8f, 25f)), ["staying"] = R(RainNow(rainFrom.z, 20f, 90f)),
                },
                ["flash"] = R(Shader.GetGlobalFloat("_UdonLightningFlash")),
                ["globals"] = new JObject
                {
                    ["_UdonWeatherTo"] = OTTLabsMCPSceneUtil.Vec(to), ["_UdonWeatherFrom"] = OTTLabsMCPSceneUtil.Vec(from),
                    ["_UdonWeather2To"] = OTTLabsMCPSceneUtil.Vec(to2), ["_UdonWeather2From"] = OTTLabsMCPSceneUtil.Vec(from2),
                    ["_UdonWeatherAt"] = at, ["_UdonWeatherClock"] = Shader.GetGlobalFloat("_UdonWeatherClock"),
                    ["_UdonRainOff"] = rainOff, ["_UdonRainFrom"] = OTTLabsMCPSceneUtil.Vec(rainFrom), ["_UdonRainAt"] = rainAt,
                },
                ["clock"] = Math.Round(t, 2),
            });
        }

        // ------------------------------------------------------------------ menu

        [MenuItem(Menu + "Rain Off", false, 120)]
        private static void OffMenu() => Run(new JObject { ["level"] = "off" });

        [MenuItem(Menu + "Light Rain", false, 121)]
        private static void LightMenu() => Run(new JObject { ["level"] = "light" });

        [MenuItem(Menu + "Heavy Rain", false, 122)]
        private static void HeavyMenu() => Run(new JObject { ["level"] = "heavy" });

        [MenuItem(Menu + "Storm", false, 123)]
        private static void StormMenu() => Run(new JObject { ["level"] = "storm" });

        [MenuItem(Menu + "Clear (The Shaders' Default)", false, 140)]
        private static void ClearMenu() => Run(new JObject { ["clear"] = true });

        private static void Run(JObject body)
        {
            var envelope = McpToolClient.CallNow("world/weather_preview", body);
            if (envelope?["success"]?.Value<bool>() == true)
                Debug.Log("[World Tools] world/weather_preview " + envelope["result"].ToString(Formatting.None));
            else
                Debug.LogError("[World Tools] world/weather_preview: " + envelope?["error"]);
        }
    }

    /// <summary>
    /// A lightning flash is a peak that a weather driver raises and lets decay. A play session stopped during a strike
    /// leaves it standing, and everything the flash lights stays white in the editor: it goes back to none whenever
    /// the editor is in edit mode again. The other weather globals are states and stay as a session left them.
    /// </summary>
    [InitializeOnLoad]
    internal static class WorldWeatherFlashReset
    {
        static WorldWeatherFlashReset()
        {
            EditorApplication.playModeStateChanged += state =>
            {
                if (state == PlayModeStateChange.EnteredEditMode) Shader.SetGlobalFloat("_UdonLightningFlash", 0f);
            };
            if (!EditorApplication.isPlayingOrWillChangePlaymode) Shader.SetGlobalFloat("_UdonLightningFlash", 0f);
        }
    }
}
