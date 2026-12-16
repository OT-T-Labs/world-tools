using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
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
    /// Occlusion culling of a world: every renderer's occlusion flags by the settings' rule, the Occlusion Area over the
    /// volume eyes can be in, Umbra's values, the bake, and the fingerprint of what a bake reads, by which a bake that
    /// the scene has outgrown shows.
    /// </summary>
    internal static class WorldOcclusion
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        private const StaticEditorFlags Both = StaticEditorFlags.OccluderStatic | StaticEditorFlags.OccludeeStatic;

        /// <summary>Every renderer of the active scene, the switched-off ones too.</summary>
        internal static IEnumerable<Renderer> Renderers()
        {
            foreach (GameObject root in SceneManager.GetActiveScene().GetRootGameObjects())
                foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
                    yield return r;
        }

        internal static string ProjectFile(string path) =>
            Path.IsPathRooted(path) ? path : Path.Combine(Directory.GetParent(Application.dataPath).FullName, path);

        private static bool Occludes(WorldOcclusionSettings s, string path, Renderer r)
        {
            foreach (Material m in r.sharedMaterials)
                if (m == null || m.renderQueue >= s.solidBelowQueue) return false;
            foreach (WorldOcclusionSettings.Rule rule in s.occluders ?? new WorldOcclusionSettings.Rule[0])
            {
                if (string.IsNullOrEmpty(rule.prefix) || !path.StartsWith(rule.prefix, StringComparison.Ordinal)) continue;
                foreach (string end in rule.notEnding ?? new string[0])
                    if (!string.IsNullOrEmpty(end) && path.EndsWith(end, StringComparison.Ordinal)) return false;
                if (rule.only != null && rule.only.Length > 0)
                    return Array.IndexOf(rule.only, path.Substring(rule.prefix.Length)) >= 0;
                return true;
            }
            return false;
        }

        private static bool NeverCulled(WorldOcclusionSettings s, string path)
        {
            foreach (string prefix in s.neverCulled ?? new string[0])
                if (!string.IsNullOrEmpty(prefix) && path.StartsWith(prefix, StringComparison.Ordinal)) return true;
            return false;
        }

        private static string Flags(StaticEditorFlags flags)
        {
            bool occluder = (flags & StaticEditorFlags.OccluderStatic) != 0, occludee = (flags & StaticEditorFlags.OccludeeStatic) != 0;
            return occluder && occludee ? "occluder + occludee" : occluder ? "occluder" : occludee ? "occludee" : "none";
        }

        private static GameObject Area(WorldOcclusionSettings s) =>
            SceneManager.GetActiveScene().GetRootGameObjects().FirstOrDefault(g => g.name == s.areaName);

        // world/occlusion_prepare
        public static string Prepare(WorldOcclusionSettings s, bool write, int list)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return MCPEnvelope.Error("Not in play mode", McpReason.InvalidParams, false);
            if (string.IsNullOrEmpty(s.areaName)) return MCPEnvelope.Error("The settings name no area object (areaName)", McpReason.InvalidParams, false);
            Vector3 min = Vector3.Min(s.areaMin, s.areaMax), max = Vector3.Max(s.areaMin, s.areaMax);

            // an occluder with faces in an opening leaves the occluding to its stand-in
            bool Huge(Renderer r)
            {
                Vector3 size = r.bounds.size;
                return Mathf.Max(size.x, Mathf.Max(size.y, size.z)) >= s.hugeFrom;
            }
            List<WorldOcclusionStandIns.StandIn> needed = WorldOcclusionStandIns.Needed(s, (path, r) => !Huge(r) && Occludes(s, path, r), out string standInError);
            if (needed == null) return MCPEnvelope.Error(standInError, McpReason.InvalidParams, false);
            JArray standIns = WorldOcclusionStandIns.Apply(s, needed, write, out int standInChanges, out standInError);
            if (standIns == null) return MCPEnvelope.Error(standInError, McpReason.InvalidParams, false);
            var replaced = new HashSet<string>(needed.Select(n => n.occluder));

            int occluders = 0, occludees = 0, flagsChanged = 0, huge = 0, never = 0, neverChanged = 0;
            var changed = new JArray();
            foreach (Renderer r in Renderers())
            {
                GameObject go = r.gameObject;
                StaticEditorFlags was = GameObjectUtility.GetStaticEditorFlags(go), flags = was;
                string path = WorldSolids.PathOf(r.transform);
                // a stand-in's flags are its own step's; the ones the scene needs are counted below
                if (WorldOcclusionStandIns.Under(s, path)) continue;
                if (Huge(r))
                {
                    flags &= ~Both;
                    if ((was & Both) != 0) huge++;
                }
                else if (replaced.Contains(path)) flags = (flags & ~StaticEditorFlags.OccluderStatic) | StaticEditorFlags.OccludeeStatic;
                else if (Occludes(s, path, r)) flags |= Both;
                else flags &= ~StaticEditorFlags.OccluderStatic;
                // without the occludee flag Unity still culls a renderer by its box against the occluders while the
                // world runs: a renderer that is never to be culled needs that switched off as well
                bool uncullable = NeverCulled(s, path), byBox = uncullable && r.allowOcclusionWhenDynamic;
                if (uncullable)
                {
                    flags &= ~StaticEditorFlags.OccludeeStatic;
                    never++;
                }
                if ((flags & StaticEditorFlags.OccluderStatic) != 0) occluders++;
                if ((flags & StaticEditorFlags.OccludeeStatic) != 0) occludees++;
                if (flags == was && !byBox) continue;
                if (flags != was) flagsChanged++;
                if (byBox) neverChanged++;
                if (changed.Count < list)
                    changed.Add(new JObject
                    {
                        ["path"] = path,
                        ["from"] = Flags(was) + (byBox ? ", culled by its box at run time" : ""),
                        ["to"] = Flags(flags) + (uncullable ? ", never culled" : ""),
                    });
                if (!write) continue;
                if (flags != was) GameObjectUtility.SetStaticEditorFlags(go, flags);
                if (byBox)
                {
                    r.allowOcclusionWhenDynamic = false;
                    EditorUtility.SetDirty(r);
                }
            }

            occluders += needed.Count;

            var areaChanges = new JArray();
            GameObject area = Area(s);
            bool made = area == null;
            OcclusionArea oa = made ? null : area.GetComponent<OcclusionArea>();
            Vector3 centre = (min + max) * 0.5f, extent = max - min;
            if (made) areaChanges.Add("no object '" + s.areaName + "'");
            else
            {
                if (s.areaEditorOnly && !area.CompareTag("EditorOnly")) areaChanges.Add("tag " + area.tag + ", not EditorOnly");
                if (area.transform.position != Vector3.zero || area.transform.rotation != Quaternion.identity || area.transform.localScale != Vector3.one)
                    areaChanges.Add("its transform is moved, turned or scaled");
                if (oa == null) areaChanges.Add("no Occlusion Area component");
                else
                {
                    if (oa.center != centre) areaChanges.Add("centre " + oa.center.ToString("F2", IC) + ", not " + centre.ToString("F2", IC));
                    if (oa.size != extent) areaChanges.Add("size " + oa.size.ToString("F2", IC) + ", not " + extent.ToString("F2", IC));
                }
            }
            if (write && areaChanges.Count > 0)
            {
                if (made) area = new GameObject(s.areaName);
                if (s.areaEditorOnly) area.tag = "EditorOnly";
                area.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                area.transform.localScale = Vector3.one;
                if (oa == null) oa = area.GetComponent<OcclusionArea>();
                if (oa == null) oa = area.AddComponent<OcclusionArea>();
                oa.center = centre;
                oa.size = extent;
                EditorUtility.SetDirty(oa);
            }

            var valueChanges = new JArray();
            void Value(string name, float have, float want)
            {
                if (!Mathf.Approximately(have, want)) valueChanges.Add(new JObject { ["name"] = name, ["from"] = have, ["to"] = want });
            }
            Value("smallestOccluder", StaticOcclusionCulling.smallestOccluder, s.smallestOccluder);
            Value("smallestHole", StaticOcclusionCulling.smallestHole, s.smallestHole);
            Value("backfaceThreshold", StaticOcclusionCulling.backfaceThreshold, s.backfaceThreshold);
            if (write && valueChanges.Count > 0)
            {
                StaticOcclusionCulling.smallestOccluder = s.smallestOccluder;
                StaticOcclusionCulling.smallestHole = s.smallestHole;
                StaticOcclusionCulling.backfaceThreshold = s.backfaceThreshold;
            }

            bool identical = flagsChanged == 0 && neverChanged == 0 && standInChanges == 0 && areaChanges.Count == 0 && valueChanges.Count == 0;
            if (write && !identical) EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
            return MCPJson.Ok(new JObject
            {
                ["written"] = write && !identical,
                ["identical"] = identical,
                ["occluders"] = occluders,
                ["occludees"] = occludees,
                ["flagsChanged"] = flagsChanged,
                ["hugeCleared"] = huge,
                ["hugeFrom"] = s.hugeFrom,
                ["neverCulled"] = never,
                ["neverCulledChanged"] = neverChanged,
                ["standIns"] = standIns,
                ["standInsChanged"] = standInChanges,
                ["area"] = new JObject
                {
                    ["name"] = s.areaName, ["made"] = made && write, ["min"] = OTTLabsMCPSceneUtil.Vec(min), ["max"] = OTTLabsMCPSceneUtil.Vec(max), ["changes"] = areaChanges,
                },
                ["values"] = new JObject
                {
                    ["smallestOccluder"] = s.smallestOccluder, ["smallestHole"] = s.smallestHole, ["backfaceThreshold"] = s.backfaceThreshold, ["changes"] = valueChanges,
                },
                ["changed"] = changed,
            });
        }

        /// <summary>
        /// What a bake reads, as one hash: every renderer that is drawn and carries an occlusion flag (its path, its
        /// flags, its bounds to the centimetre), the areas and Umbra's values, all as the scene holds them.
        /// </summary>
        public static string Fingerprint(WorldOcclusionSettings s)
        {
            var sb = new StringBuilder();
            foreach (Renderer r in Renderers())
            {
                StaticEditorFlags f = GameObjectUtility.GetStaticEditorFlags(r.gameObject) & Both;
                if (f == 0 || !r.gameObject.activeInHierarchy || !r.enabled) continue;
                Bounds b = r.bounds;
                string path = WorldSolids.PathOf(r.transform);
                sb.Append(path).Append('|').Append((int)f).Append('|')
                  .Append(string.Format(IC, "{0:F2},{1:F2},{2:F2},{3:F2},{4:F2},{5:F2}", b.min.x, b.min.y, b.min.z, b.max.x, b.max.y, b.max.z));
                // a stand-in's openings do not show in its bounds: its line carries its mesh
                if (WorldOcclusionStandIns.Under(s, path)) sb.Append('|').Append(WorldOcclusionStandIns.HashOf(r));
                sb.Append('\n');
            }
            // the named area closes the text; any other area of the scene stands before it, by path
            string named = "no area";
            var others = new SortedDictionary<string, string>(StringComparer.Ordinal);
            foreach (GameObject root in SceneManager.GetActiveScene().GetRootGameObjects())
                foreach (OcclusionArea oa in root.GetComponentsInChildren<OcclusionArea>(false))
                {
                    Vector3 centre = oa.transform.position + oa.center, half = oa.size * 0.5f;
                    string box = string.Format(IC, "{0}|{1}", centre - half, centre + half);
                    if (oa.transform.parent == null && oa.name == s.areaName) named = box;
                    else others[WorldSolids.PathOf(oa.transform)] = box;
                }
            foreach (var other in others) sb.Append("area|").Append(other.Key).Append('|').Append(other.Value).Append('\n');
            sb.Append(string.Format(IC, "{0}|{1}|{2}|{3}", named, StaticOcclusionCulling.smallestOccluder, StaticOcclusionCulling.smallestHole,
                StaticOcclusionCulling.backfaceThreshold));
            using (MD5 md5 = MD5.Create())
                return BitConverter.ToString(md5.ComputeHash(Encoding.UTF8.GetBytes(sb.ToString()))).Replace("-", "").ToLowerInvariant();
        }

        /// <summary>
        /// The baked data the saved scene points at: its path, or null when the scene file names none or the file is
        /// gone. The scene file decides: after a save the editor's own count of the data reads 0.
        /// </summary>
        public static string DataOf(Scene scene)
        {
            if (string.IsNullOrEmpty(scene.path) || !File.Exists(scene.path)) return null;
            var head = new char[8192];
            int n;
            using (var reader = new StreamReader(scene.path)) n = reader.ReadBlock(head, 0, head.Length);
            Match m = Regex.Match(new string(head, 0, n), @"m_OcclusionCullingData:\s*\{fileID:\s*-?\d+,\s*guid:\s*([0-9a-f]{32})");
            if (!m.Success) return null;
            string path = AssetDatabase.GUIDToAssetPath(m.Groups[1].Value);
            return !string.IsNullOrEmpty(path) && File.Exists(path) ? path : null;
        }

        public static JObject ReadRecord(WorldOcclusionSettings s)
        {
            if (string.IsNullOrEmpty(s.recordPath)) return null;
            string file = ProjectFile(s.recordPath);
            if (!File.Exists(file)) return null;
            try { return MCPJsonText.ParseObject(File.ReadAllText(file)); }
            catch { return null; }
        }

        public static void WriteRecord(WorldOcclusionSettings s, JObject record)
        {
            string file = ProjectFile(s.recordPath);
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            File.WriteAllText(file, record.ToString(Formatting.Indented).Replace("\r\n", "\n") + "\n", new UTF8Encoding(false));
        }

        /// <summary>missing (no baked data), stale (the scene is not what the bake read) or current.</summary>
        public static string StateOf(WorldOcclusionSettings s, out string data, out string fingerprint, out JObject record)
        {
            data = DataOf(SceneManager.GetActiveScene());
            fingerprint = Fingerprint(s);
            record = ReadRecord(s);
            if (data == null) return "missing";
            return record != null && (string)record["fingerprint"] == fingerprint ? "current" : "stale";
        }

        // world/occlusion_state
        public static string State(WorldOcclusionSettings s)
        {
            string state = StateOf(s, out string data, out string fingerprint, out JObject record);
            var result = new JObject
            {
                ["state"] = state,
                ["data"] = data,
                ["dataBytes"] = data != null ? new FileInfo(data).Length : 0,
                ["dataWrittenUtc"] = data != null ? File.GetLastWriteTimeUtc(data).ToString("o") : null,
                ["fingerprint"] = fingerprint,
                ["recordPath"] = s.recordPath,
                ["recorded"] = record != null ? record["fingerprint"] : null,
                ["recordedDate"] = record != null ? record["date"] : null,
                ["scanComplete"] = record != null && record["scan_complete"]?.Value<bool>() != false && record["rendered"] != null,
                ["rendered"] = record?["rendered"],
                ["scanHits"] = record?["scan_hits"],
                ["falseCulls"] = (record?["false_culls"] as JArray)?.Count ?? 0,
            };
            return MCPJson.Ok(result);
        }

        // world/occlusion_bake
        public static string Bake(WorldOcclusionSettings s)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return MCPEnvelope.Error("Not in play mode", McpReason.InvalidParams, false);
            if (EditorApplication.isCompiling) return MCPEnvelope.Error("The editor is compiling", McpReason.Busy, true);
            if (StaticOcclusionCulling.isRunning) return MCPEnvelope.Error("An occlusion bake is running", McpReason.Busy, true);
            Scene scene = SceneManager.GetActiveScene();
            if (string.IsNullOrEmpty(scene.path)) return MCPEnvelope.Error("The active scene has no file: the baked data is kept beside it", McpReason.InvalidParams, false);

            WorldProgress.Report("the flags, the stand-ins, the area and Umbra's values", 0.05f, true);
            string prepared = Prepare(s, true, 0);
            JObject prepare = MCPJsonText.ParseObject(prepared);
            if (prepare["success"]?.Value<bool>() != true) return prepared;
            // the bake reads the saved scene's renderers, and the scene points at its data only once saved
            WorldProgress.Report("saving the scene", 0.15f, true);
            if (!EditorSceneManager.SaveScene(scene)) return MCPEnvelope.Error("The scene could not be saved before the bake", McpReason.Internal, false);
            WorldProgress.Report("Umbra computes the occlusion data", 0.3f, true);
            DateTime start = DateTime.UtcNow;
            bool computed = StaticOcclusionCulling.Compute();
            double seconds = (DateTime.UtcNow - start).TotalSeconds;
            WorldProgress.Report("saving the scene with its data", 0.9f, true);
            EditorSceneManager.SaveScene(scene);

            string data = DataOf(scene);
            bool fresh = data != null && File.GetLastWriteTimeUtc(data) >= start.AddSeconds(-1);
            var result = new JObject
            {
                ["baked"] = computed && fresh,
                ["seconds"] = Math.Round(seconds, 1),
                ["data"] = data,
                ["dataBytes"] = data != null ? new FileInfo(data).Length : 0,
                ["prepare"] = prepare["result"],
            };
            if (!computed || !fresh)
                return MCPEnvelope.Error("No new occlusion data after the bake" + (computed ? "" : " (Umbra's computation failed)") +
                    (data == null ? ": the saved scene points at none" : ": " + data + " is older than the bake"), McpReason.Internal, false, result);

            string fingerprint = Fingerprint(s);
            result["fingerprint"] = fingerprint;
            if (!string.IsNullOrEmpty(s.recordPath))
            {
                WriteRecord(s, new JObject
                {
                    ["date"] = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss", IC),
                    ["fingerprint"] = fingerprint,
                    ["umbra_data"] = new FileInfo(data).Length,
                    ["seconds"] = (int)Math.Round(seconds),
                    ["scan_complete"] = false,
                });
                result["record"] = s.recordPath;
            }
            return MCPJson.Ok(result);
        }
    }
}
