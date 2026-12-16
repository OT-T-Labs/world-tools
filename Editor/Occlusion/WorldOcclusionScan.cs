using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json.Linq;
using OTTLabs.Editor.MCP;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace OTTLabs.Editor.World
{
    /// <summary>
    /// The false-cull scan: views from the poses a world gives, each rendered with occlusion culling off and on, and
    /// every view that differs rendered again three times at one shader time, off, on, off, with what moves by itself
    /// hidden. A pixel counts only where the two renders without culling agree and the one with it differs from both.
    /// The views are the OTT Labs MCP server's (audit/false_culls, render/shot), reached by name.
    /// </summary>
    internal static class WorldOcclusionScan
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        private const int MostPoses = 400;          // what one audit call takes
        private const int LongestBudgetMs = 120000;

        private static MethodInfo Server() =>
            OTTLabsMCPEditorUtil.FindTypeInAll("OTTLabs.Editor.MCP.OTTLabsMCPHandlers")?.GetMethod("HandleParsed",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static, null, new[] { typeof(string), typeof(JObject) }, null);

        private static JObject Call(MethodInfo server, string path, JObject body, out string error)
        {
            string answer = (string)server.Invoke(null, new object[] { path, body });
            JObject envelope = answer != null ? MCPJsonText.ParseObject(answer) : null;
            if (envelope?["success"]?.Value<bool>() != true)
            {
                error = path + ": " + (envelope?["error"] ?? "no answer");
                return null;
            }
            error = null;
            return envelope["result"] as JObject ?? new JObject();
        }

        // The poses of a call: given in it, or read from a JSON file that is a list or holds one under "poses".
        private static JArray Poses(JObject p, out JObject about, out string error)
        {
            about = p["about"] as JObject;
            error = null;
            if (p["poses"] is JArray given) return given;
            string path = p["posesPath"]?.ToString();
            if (string.IsNullOrEmpty(path)) { error = "poses or posesPath is required"; return null; }
            string file = WorldOcclusion.ProjectFile(path);
            if (!File.Exists(file)) { error = "No file " + path; return null; }
            try
            {
                JToken token = MCPJsonText.ParseToken(File.ReadAllText(file));
                if (token is JArray list) return list;
                if (about == null) about = token["about"] as JObject;
                if (token["poses"] is JArray inside) return inside;
                error = path + " holds no list of poses";
            }
            catch (Exception ex) { error = path + " is no JSON: " + ex.Message; }
            return null;
        }

        private static Color32[] View(MethodInfo server, WorldOcclusionSettings s, JToken position, float yaw, float pitch, bool occlusion, string file, out string error)
        {
            var body = new JObject
            {
                ["position"] = position, ["yaw"] = yaw, ["pitch"] = pitch, ["fov"] = s.fov, ["near"] = s.confirmNear,
                ["width"] = s.confirmWidth, ["height"] = s.confirmHeight, ["occlusion"] = occlusion,
                ["hide"] = new JArray((s.hideWhenConfirming ?? new string[0]).Where(h => !string.IsNullOrEmpty(h))), ["outPath"] = file,
            };
            if (Call(server, "render/shot", body, out error) == null) return null;
            var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave };
            try
            {
                if (!texture.LoadImage(File.ReadAllBytes(file))) { error = "render/shot wrote no picture at " + file; return null; }
                return texture.GetPixels32();
            }
            finally { Object.DestroyImmediate(texture); }
        }

        private static bool Differ(Color32 a, Color32 b, int threshold) =>
            Math.Abs(a.r - b.r) > threshold || Math.Abs(a.g - b.g) > threshold || Math.Abs(a.b - b.b) > threshold;

        // world/occlusion_scan
        public static string Scan(WorldOcclusionSettings s, JObject p)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return MCPEnvelope.Error("Not in play mode", McpReason.InvalidParams, false);
            JArray poses = Poses(p, out JObject about, out string posesError);
            if (poses == null) return MCPEnvelope.Error(posesError, McpReason.InvalidParams, false);
            MethodInfo server = Server();
            if (server == null)
                return MCPEnvelope.Error("The scan's views are rendered by the OTT Labs MCP server, which is not in this project", McpReason.NotFound, false);
            if (WorldOcclusion.DataOf(SceneManager.GetActiveScene()) == null)
                return MCPEnvelope.Error("The saved scene points at no baked occlusion data: bake first (world/occlusion_bake)", McpReason.NotFound, false);

            int total = poses.Count;
            int from = Mathf.Clamp(p["from"]?.Value<int>() ?? 0, 0, total);
            int count = Mathf.Clamp(p["count"]?.Value<int>() ?? 300, 1, MostPoses);
            bool record = p["record"]?.Value<bool>() ?? false;
            int budget = Mathf.Clamp(p["budgetMs"]?.Value<int>() ?? LongestBudgetMs, 500, LongestBudgetMs);
            var slice = new JArray(poses.Skip(from).Take(count));

            int rendered = 0;
            double msPerPose = 0;
            var hits = new List<JObject>();
            if (slice.Count > 0)
            {
                WorldProgress.Report("poses " + from + " to " + (from + slice.Count - 1) + " of " + total + ", culling off and on", total > 0 ? (float)from / total : 0f, true);
                JObject audit = Call(server, "audit/false_culls", new JObject
                {
                    ["poses"] = slice, ["maxPoses"] = MostPoses, ["budgetMs"] = budget, ["width"] = s.scanWidth, ["height"] = s.scanHeight, ["fov"] = s.fov,
                    ["threshold"] = s.threshold, ["minPixels"] = s.minPixels, ["max"] = MostPoses, ["severity"] = "info", ["_maxChars"] = 4000000,
                }, out string auditError);
                if (audit == null) return MCPEnvelope.Error(auditError, McpReason.Internal, false);
                WorldProgress.Report("judging the views that differ", -1f, true);
                if (WorldProgress.Cancelled) return MCPEnvelope.Error(WorldProgress.CancelledText + ": this slice is not counted", McpReason.InvalidParams, false);
                rendered = audit["counts"]?["rendered"]?.Value<int>() ?? 0;
                msPerPose = audit["counts"]?["msPerPose"]?.Value<double>() ?? 0;
                if (rendered == 0)
                    return MCPEnvelope.Error("No pose was rendered: " + (audit["summary"] ?? "the audit gave no reason"), McpReason.Internal, false, audit);
                foreach (JObject f in (audit["findings"] as JArray ?? new JArray()).OfType<JObject>())
                    if ((string)f["rule"] == "occlusion/false-cull" && ((string)f["severity"] == "error" || (string)f["severity"] == "warning")) hits.Add(f);
            }

            var confirmed = new JArray();
            if (hits.Count > 0)
            {
                string folder = WorldOcclusion.ProjectFile("Temp/WorldTools");
                Directory.CreateDirectory(folder);
                if (Call(server, "render/freeze", new JObject { ["time"] = s.holdTime, ["restoreAfter"] = 600 }, out string freezeError) == null)
                    return MCPEnvelope.Error(freezeError, McpReason.Internal, false);
                try
                {
                    int confirming = 0;
                    foreach (JObject hit in hits)
                    {
                        if (WorldProgress.Cancelled) return MCPEnvelope.Error(WorldProgress.CancelledText + ": this slice is not counted", McpReason.InvalidParams, false);
                        WorldProgress.Report("a view differs: rendering it three times (" + ++confirming + " of " + hits.Count + ")", -1f, true);
                        float yaw = hit["yaw"]?.Value<float>() ?? 0f, pitch = hit["pitch"]?.Value<float>() ?? 0f;
                        var views = new Color32[3][];
                        for (int k = 0; k < 3; k++)
                        {
                            string file = Path.Combine(folder, "occlusion_confirm_" + k + ".png").Replace('\\', '/');
                            views[k] = View(server, s, hit["position"], yaw, pitch, k == 1, file, out string viewError);
                            if (views[k] == null) return MCPEnvelope.Error(viewError, McpReason.Internal, false);
                        }
                        int pixels = 0;
                        for (int i = 0; i < views[0].Length; i++)
                            if (!Differ(views[0][i], views[2][i], s.threshold) && Differ(views[0][i], views[1][i], s.threshold) && Differ(views[2][i], views[1][i], s.threshold))
                                pixels++;
                        if (pixels < s.minPixels) continue;
                        confirmed.Add(new JObject
                        {
                            ["path"] = hit["path"], ["position"] = hit["position"], ["yaw"] = yaw, ["pitch"] = pitch,
                            ["scanPixels"] = hit["pixels"], ["pixels"] = pixels, ["message"] = hit["message"],
                        });
                    }
                }
                finally { Call(server, "render/unfreeze", new JObject(), out _); }
            }

            int next = from + rendered;
            var result = new JObject
            {
                ["from"] = from, ["count"] = slice.Count, ["rendered"] = rendered, ["next"] = next, ["total"] = total, ["done"] = next >= total,
                ["hits"] = hits.Count, ["unconfirmed"] = hits.Count - confirmed.Count, ["msPerPose"] = msPerPose, ["recorded"] = false, ["confirmed"] = confirmed,
            };
            if (record) result["recorded"] = Record(s, result, about, out string note) || Note(result, note);
            return MCPJson.Ok(result);
        }

        private static bool Note(JObject result, string note)
        {
            result["note"] = note;
            return false;
        }

        // A call's outcome added to the record of the bake it scanned; a call from the first pose starts the tally anew.
        private static bool Record(WorldOcclusionSettings s, JObject call, JObject about, out string note)
        {
            note = null;
            if (string.IsNullOrEmpty(s.recordPath)) { note = "The settings name no record (recordPath)"; return false; }
            JObject record = WorldOcclusion.ReadRecord(s);
            string fingerprint = WorldOcclusion.Fingerprint(s);
            if (record == null || (string)record["fingerprint"] != fingerprint)
            {
                note = "Not recorded: the scene is not what the recorded bake read, so this scan is of another state (world/occlusion_state)";
                return false;
            }
            int from = call["from"].Value<int>();
            if (from == 0)
            {
                foreach (string key in new[] { "poses", "rendered", "scan_hits", "false_culls", "scanned_to", "scan_complete", "scan_date" }) record.Remove(key);
                if (about != null) foreach (JProperty property in about.Properties()) record[property.Name] = property.Value;
            }
            else if ((record["scanned_to"]?.Value<int>() ?? -1) != from)
            {
                note = "Not recorded: the record's scan stands at pose " + (record["scanned_to"] ?? "none") + ", this call begins at " + from;
                return false;
            }
            var culls = record["false_culls"] as JArray ?? new JArray();
            foreach (JObject c in ((JArray)call["confirmed"]).OfType<JObject>())
                culls.Add(new JObject { ["path"] = c["path"], ["pixels"] = c["pixels"], ["message"] = c["message"], ["position"] = c["position"], ["yaw"] = c["yaw"], ["pitch"] = c["pitch"] });
            record["poses"] = call["total"];
            record["rendered"] = (record["rendered"]?.Value<int>() ?? 0) + call["rendered"].Value<int>();
            record["scan_hits"] = (record["scan_hits"]?.Value<int>() ?? 0) + call["hits"].Value<int>();
            record["scanned_to"] = call["next"];
            record["scan_complete"] = call["done"];
            record["scan_date"] = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss", IC);
            record["false_culls"] = culls;
            WorldOcclusion.WriteRecord(s, record);
            return true;
        }
    }
}
