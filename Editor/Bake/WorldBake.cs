using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json.Linq;
using OTTLabs.Editor.MCP;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace OTTLabs.Editor.World
{
    /// <summary>
    /// Bakery's values for a bake, from the bake settings: the fields of the scene's storage that a bake reads, and
    /// Bakery's record of what the graphics card runs. Bakery is reached by name.
    /// </summary>
    internal static class WorldBake
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        private static Type Find(string name) => OTTLabsMCPEditorUtil.FindTypeInAll(name);

        /// <summary>The Bakery storage of the active scene, or null when the scene has none yet.</summary>
        private static Component SceneStorage()
        {
            Type type = Find("ftLightmapsStorage");
            if (type == null) return null;
            Scene active = SceneManager.GetActiveScene();
            return Object.FindObjectsByType(type, FindObjectsInactive.Include, FindObjectsSortMode.InstanceID)
                .Cast<Component>().FirstOrDefault(c => c.gameObject.scene == active);
        }

        private static object Parse(Type type, string text)
        {
            text = (text ?? "").Trim();
            if (type == typeof(string)) return text;
            if (type == typeof(bool))
            {
                if (text == "1" || string.Equals(text, "true", StringComparison.OrdinalIgnoreCase)) return true;
                if (text == "0" || string.Equals(text, "false", StringComparison.OrdinalIgnoreCase)) return false;
                throw new FormatException("true or false");
            }
            if (type.IsEnum) return Enum.Parse(type, text, true);
            if (type == typeof(int)) return int.Parse(text, IC);
            if (type == typeof(float)) return float.Parse(text, IC);
            return Convert.ChangeType(text, type, IC);
        }

        private static string Text(object value) =>
            value is float f ? f.ToString("R", IC) : value is bool b ? (b ? "true" : "false") : Convert.ToString(value, IC);

        // The fields of a storage that differ from the listed values; set when write is on. Null and a fault when a
        // field is not there or a value cannot be read.
        private static JArray Apply(Object target, WorldBakeSettings.Value[] values, string card, bool write, out string fault)
        {
            fault = null;
            var changed = new JArray();
            var todo = new List<(FieldInfo field, object value)>();
            foreach (WorldBakeSettings.Value v in values ?? new WorldBakeSettings.Value[0])
            {
                if (string.IsNullOrEmpty(v.name)) continue;
                FieldInfo f = target.GetType().GetField(v.name, BindingFlags.Public | BindingFlags.Instance);
                if (f == null) { fault = target.GetType().Name + " has no field '" + v.name + "'"; return null; }
                object want;
                try { want = Parse(f.FieldType, (v.value ?? "").Replace("{card}", card)); }
                catch (Exception ex) { fault = v.name + ": '" + v.value + "' is no " + f.FieldType.Name + " (" + ex.Message + ")"; return null; }
                object have = f.GetValue(target);
                if (Equals(have, want)) continue;
                changed.Add(new JObject { ["name"] = v.name, ["from"] = Text(have), ["to"] = Text(want) });
                todo.Add((f, want));
            }
            if (write && todo.Count > 0)
            {
                foreach (var (field, value) in todo) field.SetValue(target, value);
                EditorUtility.SetDirty(target);
            }
            return changed;
        }

        // world/bake_settings
        public static string Settings(WorldBakeSettings s, bool write)
        {
            Type render = Find("ftRenderLightmap");
            if (render == null) return MCPEnvelope.Error("Bakery is not in this project (no ftRenderLightmap)", McpReason.NotFound, false);
            if (EditorApplication.isPlayingOrWillChangePlaymode) return MCPEnvelope.Error("Not in play mode", McpReason.InvalidParams, false);
            if (render.GetField("bakeInProgress", BindingFlags.Public | BindingFlags.Static)?.GetValue(null) is bool baking && baking)
                return MCPEnvelope.Error("A bake is running", McpReason.Busy, true);

            Component storage = SceneStorage();
            bool made = false;
            if (storage == null && write)
            {
                // Bakery makes the scene's storage as it does when its window opens
                MethodInfo find = render.GetMethod("FindRenderSettingsStorage", BindingFlags.Public | BindingFlags.Static);
                storage = find?.Invoke(null, new object[] { null }) as Component;
                made = storage != null;
            }
            var result = new JObject { ["storage"] = storage != null ? WorldSolids.PathOf(storage.transform) : null, ["storageMade"] = made };
            JArray changed = new JArray();
            if (storage != null)
            {
                changed = Apply(storage, s.bakery, "", write, out string fault);
                if (fault != null) return MCPEnvelope.Error(fault, McpReason.InvalidParams, false);
                if (write && (changed.Count > 0 || made))
                {
                    EditorSceneManager.MarkSceneDirty(storage.gameObject.scene);
                    // the open Bakery window shows and bakes with what it loaded
                    object window = render.GetField("instance", BindingFlags.Public | BindingFlags.Static)?.GetValue(null);
                    if (window as Object != null) render.GetMethod("LoadRenderSettings", Type.EmptyTypes)?.Invoke(window, null);
                }
            }
            result["values"] = (s.bakery ?? new WorldBakeSettings.Value[0]).Length;
            result["changed"] = changed;

            string card = SystemInfo.graphicsDeviceName;
            bool matches = !string.IsNullOrEmpty(s.cardNameContains) && card.Contains(s.cardNameContains);
            var cardChanged = new JArray();
            if (matches)
            {
                Object global = Find("ftLightmaps")?.GetMethod("GetGlobalStorage", BindingFlags.Public | BindingFlags.Static)?.Invoke(null, null) as Object;
                if (global == null) return MCPEnvelope.Error("Bakery's global storage is not there", McpReason.NotFound, false);
                cardChanged = Apply(global, s.cardRecord, card, write, out string fault);
                if (fault != null) return MCPEnvelope.Error(fault, McpReason.InvalidParams, false);
                if (write && cardChanged.Count > 0) AssetDatabase.SaveAssetIfDirty(global);
            }
            result["card"] = new JObject { ["name"] = card, ["recordApplies"] = matches, ["changed"] = cardChanged };

            bool identical = storage != null && !made && changed.Count == 0 && cardChanged.Count == 0;
            result["identical"] = identical;
            result["written"] = write && !identical;
            return MCPJson.Ok(result);
        }

        // world/bake_verify: every lightmap file the scene shows was written at or after a moment.
        public static string Verify(string since)
        {
            if (!DateTime.TryParse(since, IC, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out DateTime from))
                return MCPEnvelope.Error("since is a time, for example 2026-01-31T12:00:00Z", McpReason.InvalidParams, false);
            var files = new SortedSet<string>(StringComparer.Ordinal);
            foreach (LightmapData map in LightmapSettings.lightmaps)
                foreach (Texture2D texture in new[] { map.lightmapColor, map.lightmapDir, map.shadowMask })
                {
                    string path = texture != null ? AssetDatabase.GetAssetPath(texture) : null;
                    if (!string.IsNullOrEmpty(path) && System.IO.File.Exists(path)) files.Add(path);
                }
            var stale = new JArray();
            DateTime? oldest = null;
            foreach (string path in files)
            {
                DateTime written = System.IO.File.GetLastWriteTimeUtc(path);
                if (oldest == null || written < oldest) oldest = written;
                if (written < from) stale.Add(path);
            }
            var result = new JObject
            {
                ["lightmaps"] = LightmapSettings.lightmaps.Length,
                ["files"] = files.Count,
                ["rewritten"] = files.Count - stale.Count,
                ["oldestUtc"] = oldest?.ToString("o"),
                ["since"] = from.ToString("o"),
                ["stale"] = stale,
            };
            if (files.Count == 0)
                return MCPEnvelope.Error("The scene shows no lightmap: the bake did not apply", McpReason.NotFound, false, result);
            if (stale.Count > 0)
                return MCPEnvelope.Error(stale.Count + " of " + files.Count + " lightmap files the scene shows are older than the bake: it did not write them", McpReason.NotFound, false, result);
            return MCPJson.Ok(result);
        }

        // ------------------------------------------------------------------ the chain

        private static JObject Call(string name, string path, JObject body = null, JObject expect = null)
        {
            var step = new JObject { ["name"] = name, ["call"] = path };
            if (body != null && body.Count > 0) step["body"] = body;
            if (expect != null) step["expect"] = expect;
            return step;
        }

        // The settings a tool's step names: the asset the bake settings point at, or none (the only one in the project).
        private static JObject Of(ScriptableObject settings, JObject more = null)
        {
            var body = new JObject();
            if (settings != null) body["settings"] = AssetDatabase.GetAssetPath(settings);
            if (more != null) foreach (JProperty p in more.Properties()) body[p.Name] = p.Value;
            return body;
        }

        // The world's own steps of one stage, as the settings hold them: JSON objects, one a step.
        private static string World(JArray steps, string[] entries, string stage)
        {
            int n = 0;
            foreach (string text in entries ?? new string[0])
            {
                if (string.IsNullOrWhiteSpace(text)) continue;
                n++;
                JObject step;
                try { step = MCPJsonText.ParseObject(text); }
                catch (Exception ex) { return "The bake settings' step " + n + " of '" + stage + "' is no JSON object: " + ex.Message; }
                if (step["name"] == null) step["name"] = stage + " " + n;
                steps.Add(step);
            }
            return null;
        }

        /// <summary>
        /// The steps of a bake, in order: the checks before it, the bake, the proof that it wrote its lightmaps, and
        /// everything Bakery does not do. post leaves out all that comes before the bake's end.
        /// </summary>
        public static JArray Steps(WorldBakeSettings s, bool post, out string fault)
        {
            var steps = new JArray();
            steps.Add(Call("not in play mode", "editor/play_status", null, new JObject { ["isPlaying"] = false }));
            steps.Add(new JObject { ["name"] = "no bake running", ["poll"] = "bakery/status", ["every"] = 5, ["timeout"] = 10, ["until"] = new JObject { ["inProgress"] = false } });
            if (!post)
            {
                if ((fault = World(steps, s.before, "before")) != null) return null;
                steps.Add(Call("no lightmap texel shared by two places", "world/lightmap_overlaps", null, new JObject { ["ok"] = true }));
                if ((fault = World(steps, s.setUp, "set-up")) != null) return null;
                steps.Add(Call("texels of the next bake", "world/lightmap_texels", Of(s.lightmaps, new JObject { ["list"] = 0 }), new JObject { ["ok"] = true }));
                if (s.lightSamples > 0)
                    steps.Add(Call("light samples", "bakery/light_samples", new JObject { ["max"] = s.lightSamples, ["apply"] = true, ["limit"] = 1 }));
                steps.Add(Call("save before the bake", "editor/save", new JObject { ["assets"] = true }, new JObject { ["saved"] = true }));
                steps.Add(Call("bake", "bakery/bake", null, new JObject { ["baking"] = true }));
                steps.Add(new JObject
                {
                    ["name"] = "bake running", ["poll"] = "bakery/status", ["every"] = 20, ["timeout"] = Mathf.Max(60f, s.bakeTimeout),
                    ["after"] = "\"inProgress\":true", ["afterTimeout"] = 300, ["until"] = new JObject { ["inProgress"] = false },
                });
                steps.Add(Call("not cancelled", "bakery/status", null, new JObject { ["userCanceled"] = false }));
                steps.Add(Call("every lightmap rewritten", "world/bake_verify", new JObject { ["since"] = "${start}" }));
                steps.Add(new JObject { ["name"] = "no launch failure in the log", ["logs"] = "launch failed", ["max"] = 0 });
            }
            if (s.refillLightVolumes)
            {
                string atlas = WorldLightVolumes.AtlasPath();
                // VRC Light Volumes packs its atlas by itself after a bake, some editor ticks later
                if (!post && atlas != null)
                    steps.Add(new JObject { ["name"] = "light volume atlas after the bake", ["wait_files"] = new JArray(atlas), ["newerThan"] = "pipeline", ["timeout"] = 120, ["optional"] = true });
                steps.Add(Call("light volume atlas, packed again when it is stale", "world/light_volumes_atlas", new JObject { ["ifOlderThanLightmaps"] = true }));
                steps.Add(new JObject
                {
                    ["name"] = "light volume atlas written", ["poll"] = "world/light_volumes_atlas", ["body"] = new JObject { ["check"] = true },
                    ["every"] = 3, ["timeout"] = 120, ["until"] = new JObject { ["fresh"] = true },
                });
                JObject refill = Call("light volume refill", "world/light_volumes_refill", Of(s.lightVolumes));
                refill["timeout"] = 1800;
                steps.Add(refill);
                // the refill packs the atlas again when it wrote a texture
                if (atlas != null)
                    steps.Add(new JObject { ["name"] = "light volume atlas after the refill", ["wait_files"] = new JArray(atlas), ["newerThan"] = "step", ["timeout"] = 90, ["optional"] = true });
            }
            // the editor's light volume globals follow a new atlas only after a domain reload
            steps.Add(new JObject { ["name"] = "reload", ["call"] = "editor/recompile", ["reload"] = true });
            steps.Add(new JObject { ["name"] = "compiled", ["wait_compile"] = true, ["timeout"] = 900 });
            if (s.reflectionProbes)
            {
                JObject probes = Call("reflection probes", "lighting/bake_reflection_probes", new JObject { ["mode"] = "all" });
                probes["idempotent"] = true;
                probes["optional"] = true;
                steps.Add(probes);
            }
            if ((fault = World(steps, s.afterBake, "after the bake")) != null) return null;
            if (s.vertexAO)
            {
                JObject ao = Call("vertex AO", "world/vertex_ao_apply", Of(s.vertexAOSettings), new JObject { ["written"] = true });
                ao["timeout"] = 3600;
                steps.Add(ao);
            }
            if ((fault = World(steps, s.last, "last")) != null) return null;
            JObject save = Call("save after the bake", "editor/save", new JObject { ["assets"] = true }, new JObject { ["saved"] = true });
            save["idempotent"] = true;
            steps.Add(save);
            steps.Add(Call("texels of the bake", "world/lightmap_texels", Of(s.lightmaps, new JObject { ["baked"] = true, ["list"] = 0 }), new JObject { ["ok"] = true }));
            fault = null;
            return steps;
        }

        // world/bake_run
        public static string Run(WorldBakeSettings s, bool post, bool dryRun)
        {
            JArray steps = Steps(s, post, out string fault);
            if (fault != null) return MCPEnvelope.Error(fault, McpReason.InvalidParams, false);
            // The pipelines are the MCP server's own, not a module's: its dispatcher is found by name.
            MethodInfo handle = Find("OTTLabs.Editor.MCP.OTTLabsMCPHandlers")?.GetMethod("HandleParsed",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static, null, new[] { typeof(string), typeof(JObject) }, null);
            if (handle == null)
                return MCPEnvelope.Error("The chain runs as an editor pipeline of the OTT Labs MCP server, which is not in this project", McpReason.NotFound, false);
            string answer = (string)handle.Invoke(null, new object[] { "pipeline/run", new JObject { ["steps"] = steps, ["stopOnError"] = true, ["dryRun"] = dryRun } });
            JObject envelope = answer != null ? MCPJsonText.ParseObject(answer) : null;
            if (envelope?["success"]?.Value<bool>() != true)
                return MCPEnvelope.Error("The chain was not started: " + (envelope?["error"] ?? "pipeline/run gave no answer"), McpReason.InvalidParams, false);
            var result = envelope["result"] as JObject ?? new JObject();
            result["followUpOnly"] = post;
            result["names"] = new JArray(steps.Select(step => step["name"]));
            return MCPJson.Ok(result);
        }
    }
}
