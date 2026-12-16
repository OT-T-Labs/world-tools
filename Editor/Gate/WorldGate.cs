using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using OTTLabs.Editor.MCP;
using UnityEditor;
using UnityEngine;

namespace OTTLabs.Editor.World
{
    /// <summary>
    /// The release gate: what stops a test build (errors), what is listed (warnings), what stops a public upload only
    /// (blockers), and notes. The editor's state, the shaders, the VRChat SDK's validation and the audits are asked of
    /// the OTT Labs MCP server, reached by name; a world's own checks and the findings it waives are its settings.
    /// Nothing is changed.
    /// </summary>
    internal static class WorldGate
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        private sealed class Lists
        {
            public readonly JArray errors = new JArray(), warnings = new JArray(), blockers = new JArray(), notes = new JArray();

            public bool Add(string level, string text)
            {
                switch (level)
                {
                    case "error":   errors.Add(text); return true;
                    case "warning": warnings.Add(text); return true;
                    case "blocker": blockers.Add(text); return true;
                    case "note":    notes.Add(text); return true;
                    default:        return false;
                }
            }
        }

        private static MethodInfo Server() =>
            OTTLabsMCPEditorUtil.FindTypeInAll("OTTLabs.Editor.MCP.OTTLabsMCPHandlers")?.GetMethod("HandleParsed",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static, null, new[] { typeof(string), typeof(JObject) }, null);

        // An endpoint's result, or null and why.
        private static JObject Ask(MethodInfo server, string path, JObject body, out string error)
        {
            error = null;
            string answer;
            try { answer = (string)server.Invoke(null, new object[] { path, body ?? new JObject() }); }
            catch (Exception ex) { error = (ex.InnerException ?? ex).Message; return null; }
            JObject envelope = answer != null ? MCPJsonText.ParseObject(answer) : null;
            if (envelope?["success"]?.Value<bool>() == true) return envelope["result"] as JObject ?? new JObject { ["value"] = envelope["result"] };
            error = envelope?["error"]?.ToString() ?? "no answer";
            return null;
        }

        // A value of an answer as the text a condition reads: a string as it is, anything else as JSON writes it.
        private static string Text(JToken token)
        {
            if (token == null || token.Type == JTokenType.Null) return "";
            return token.Type == JTokenType.String ? (string)token : token.ToString(Formatting.None);
        }

        private static bool Holds(JObject when, string value)
        {
            if (when == null) return true;
            foreach (JProperty condition in when.Properties())
            {
                string text = condition.Value.ToString();
                bool ok;
                switch (condition.Name)
                {
                    case "equals":        ok = value == text; break;
                    case "notEquals":     ok = value != text; break;
                    case "contains":      ok = value.Contains(text); break;
                    case "notContains":   ok = !value.Contains(text); break;
                    case "startsWith":    ok = value.StartsWith(text, StringComparison.Ordinal); break;
                    case "notStartsWith": ok = !value.StartsWith(text, StringComparison.Ordinal); break;
                    default:              ok = false; break;
                }
                if (!ok) return false;
            }
            return true;
        }

        private static string Fill(string message, string value, JObject result) =>
            Regex.Replace(message ?? "", @"\{([A-Za-z0-9_.]+)\}", m =>
            {
                if (m.Groups[1].Value == "value") return value;
                JToken token = result?.SelectToken(m.Groups[1].Value);
                return token != null ? Text(token) : m.Value;
            });

        // One of a world's checks; a fault is a mistake in the settings, which refuses the whole gate.
        private static string Check(MethodInfo server, string json, Lists lists)
        {
            JObject check;
            try { check = MCPJsonText.ParseObject(json); }
            catch (Exception ex) { return "A check of the gate settings is no JSON object (" + ex.Message + "): " + json; }
            string name = check["name"]?.ToString() ?? (check["invoke"] ?? check["call"])?.ToString() ?? "check";
            string value, error;
            JObject result = null;
            if (check["invoke"] != null)
            {
                string full = check["invoke"].ToString();
                int dot = full.LastIndexOf('.');
                if (dot <= 0) return "The check '" + name + "': invoke is \"Namespace.Type.Method\"";
                JObject answer = Ask(server, "editor/invoke_static",
                    new JObject { ["type"] = full.Substring(0, dot), ["method"] = full.Substring(dot + 1), ["args"] = check["args"]?.DeepClone() ?? new JArray() }, out error);
                value = answer != null ? Text(answer["value"]) : "ERROR " + error;
            }
            else if (check["call"] != null)
            {
                result = Ask(server, check["call"].ToString(), check["body"]?.DeepClone() as JObject, out error);
                string field = check["field"]?.ToString();
                value = result == null ? "ERROR " + error : string.IsNullOrEmpty(field) ? result.ToString(Formatting.None) : Text(result.SelectToken(field));
            }
            else return "The check '" + name + "' has neither invoke nor call";
            if (check["firstLine"]?.Value<bool>() == true) value = value.Split('\n')[0].TrimEnd('\r');

            foreach (JObject one in (check["cases"] as JArray ?? new JArray()).OfType<JObject>())
            {
                if (!Holds(one["when"] as JObject, value)) continue;
                if (!lists.Add(one["level"]?.ToString(), Fill(one["message"]?.ToString(), value, result)))
                    return "The check '" + name + "': a case's level is error, warning, blocker or note";
                return null;
            }
            if (error != null) lists.errors.Add(name + ": " + value);
            return null;
        }

        private static string Waived(WorldGateSettings s, JObject finding)
        {
            string rule = finding["rule"]?.ToString() ?? "", path = finding["path"]?.ToString() ?? "", message = finding["message"]?.ToString() ?? "";
            foreach (WorldGateSettings.Waiver w in s.waivers ?? new WorldGateSettings.Waiver[0])
            {
                if (w.rules == null || Array.IndexOf(w.rules, rule) < 0) continue;
                if (!string.IsNullOrEmpty(w.pathContains) && !path.Contains(w.pathContains)) continue;
                if (!string.IsNullOrEmpty(w.pathStartsWith) && !path.StartsWith(w.pathStartsWith, StringComparison.Ordinal)) continue;
                if (!string.IsNullOrEmpty(w.messageContains) && !message.Contains(w.messageContains)) continue;
                if (!string.IsNullOrEmpty(w.messageMatches) && !Regex.IsMatch(message, w.messageMatches)) continue;
                if (w.readersWithin != null && w.readersWithin.Length > 0)
                {
                    var readers = (finding["readers"] as JArray ?? new JArray()).Select(r => r.ToString());
                    if (readers.Any(r => Array.IndexOf(w.readersWithin, r) < 0)) continue;
                }
                return w.why ?? "";
            }
            // the audit keeps a shader's compile state by its file's time: a changed include leaves it stale, and
            // Unity's own answer decides
            if (rule == "shader/compile-errors")
            {
                Shader shader = AssetDatabase.LoadAssetAtPath<Shader>(path);
                if (shader == null) shader = Shader.Find(path);
                if (shader != null && !ShaderUtil.ShaderHasError(shader))
                    return "Unity says this shader has no error now (the audit's cache is keyed on the .shader file, not its includes)";
            }
            return null;
        }

        private const int AnswerHolds = 1000;     // the most findings one answer of an audit lists
        private const int MostCalls = 400;

        private static string Key(JObject f) => f["severity"] + "\n" + f["rule"] + "\n" + f["path"] + "\n" + f["message"];

        private static JObject AskAudit(MethodInfo server, string audit, string root)
        {
            var body = new JObject { ["max"] = 5000, ["severity"] = "warning", ["_maxChars"] = 8000000 };
            if (root != null) body["root"] = new JArray(root);
            return Ask(server, audit, body, out _);
        }

        /// <summary>
        /// Every finding of an audit. One answer lists the highest-ranked only; where it holds some back the audit is
        /// asked again object by object, from the scene's roots down into each object whose own answer is still cut,
        /// as far as the objects' names tell them apart. A finding counts as often as the whole scene's answer or the
        /// objects' answers together list it, whichever is more.
        /// </summary>
        private static List<JObject> All(MethodInfo server, string audit, JObject whole, out int total, out int calls)
        {
            List<JObject> top = (whole["findings"] as JArray ?? new JArray()).OfType<JObject>().ToList();
            total = whole["total"]?.Value<int>() ?? top.Count;
            calls = 0;
            if (total <= top.Count) return top;

            var below = new List<JObject>();
            var open = new Queue<Transform>(UnityEngine.SceneManagement.SceneManager.GetActiveScene().GetRootGameObjects().Select(g => g.transform));
            while (open.Count > 0 && calls < MostCalls)
            {
                Transform scope = open.Dequeue();
                string path = WorldSolids.PathOf(scope);
                // a path names one object only while no sibling shares its name
                if (MCPValueConverter.FindSceneObject(path) != scope.gameObject) continue;
                if (WorldProgress.Cancelled) break;
                WorldProgress.Report(audit + ", object by object: " + path);
                JObject answer = AskAudit(server, audit, path);
                calls++;
                if (answer == null) continue;
                List<JObject> own = (answer["findings"] as JArray ?? new JArray()).OfType<JObject>()
                    .Where(f => { string at = f["path"]?.ToString() ?? ""; return at == path || at.StartsWith(path + "/", StringComparison.Ordinal); }).ToList();
                bool cut = (answer["total"]?.Value<int>() ?? 0) > (answer["findings"] as JArray ?? new JArray()).Count;
                if (!cut || scope.childCount == 0)
                {
                    below.AddRange(own);
                    continue;
                }
                below.AddRange(own.Where(f => (string)f["path"] == path));
                foreach (Transform child in scope) open.Enqueue(child);
            }

            var counts = new Dictionary<string, (int n, List<JObject> from)>();
            foreach (List<JObject> source in new[] { top, below })
                foreach (IGrouping<string, JObject> group in source.GroupBy(Key))
                {
                    List<JObject> list = group.ToList();
                    if (!counts.TryGetValue(group.Key, out var have) || list.Count > have.n) counts[group.Key] = (list.Count, list);
                }
            // in the order of the whole scene's answer first, so the lines of the gate name the same examples
            var seen = new HashSet<string>();
            var all = new List<JObject>();
            foreach (JObject f in top.Concat(below))
                if (seen.Add(Key(f))) all.AddRange(counts[Key(f)].from);
            return all;
        }

        private sealed class Tally
        {
            public string severity, rule, example, message = "";
            public int count, waived;
            // how many findings each waiver's reason covers, the reasons in the order they came up
            public readonly List<string> reasons = new List<string>();
            public readonly Dictionary<string, int> byReason = new Dictionary<string, int>();
        }

        // world/release_gate
        public static string Run(WorldGateSettings s)
        {
            MethodInfo server = Server();
            if (server == null)
                return MCPEnvelope.Error("The gate asks the OTT Labs MCP server's audits, which are not in this project", McpReason.NotFound, false);
            DateTime start = DateTime.UtcNow;
            var lists = new Lists();

            JObject state = Ask(server, "editor/state", null, out string stateError);
            if (state == null) return MCPEnvelope.Error("editor/state: " + stateError, McpReason.Internal, false);
            if (state["isPlaying"]?.Value<bool>() == true) lists.errors.Add("the editor is in play mode");
            if (state["isCompiling"]?.Value<bool>() == true || state["isUpdating"]?.Value<bool>() == true) lists.errors.Add("the editor is compiling or importing");
            int compileErrors = state["compileErrors"]?.Value<int>() ?? 0;
            if (compileErrors > 0) lists.errors.Add(compileErrors + " compile errors");
            string open = state["activeScene"]?["path"]?.ToString();
            if (!string.IsNullOrEmpty(s.scenePath) && open != s.scenePath) lists.errors.Add("the open scene is " + open + ", not the world's");
            if (state["activeScene"]?["isDirty"]?.Value<bool>() == true) lists.notes.Add("the scene has unsaved changes (a build saves it first)");

            WorldProgress.Report("the world's checks before the audits", 0.02f, true);
            foreach (string check in s.checksBefore ?? new string[0])
            {
                if (string.IsNullOrWhiteSpace(check)) continue;
                string fault = Check(server, check, lists);
                if (fault != null) return MCPEnvelope.Error(fault, McpReason.InvalidParams, false);
            }

            WorldProgress.Report("shaders with errors, the VRChat SDK and its validation", 0.05f, true);
            JObject shaders = Ask(server, "shader/errors", null, out string shaderError);
            if (shaders == null) lists.errors.Add("shader/errors: " + shaderError);
            else
                foreach (JToken shader in shaders["shaders"] as JArray ?? new JArray())
                    lists.errors.Add("shader error: " + (shader.Type == JTokenType.String ? (string)shader : (shader["shader"] ?? shader["name"])?.ToString() ?? shader.ToString(Formatting.None)));

            JObject sdk = Ask(server, "vrchat/info", null, out _) ?? new JObject();
            if (sdk["sdkFound"]?.Value<bool>() != true) lists.errors.Add("the VRChat SDK is not found");
            if (sdk["sdkPanelOpen"]?.Value<bool>() != true) lists.notes.Add("the SDK panel is closed: the build opens it, it must be logged in");
            JObject validation = Ask(server, "vrchat/validate", null, out _) ?? new JObject();
            foreach (JToken issue in validation["issues"] as JArray ?? new JArray())
            {
                string text = issue.Type == JTokenType.String ? (string)issue : issue.ToString(Formatting.None);
                lists.errors.Add("SDK validation: " + (issue.Type == JTokenType.String || text.Length <= 200 ? text : text.Substring(0, 200)));
            }

            int asked = 0;
            foreach (string audit in s.audits ?? new string[0])
            {
                if (string.IsNullOrWhiteSpace(audit)) continue;
                if (WorldProgress.Cancelled) return MCPEnvelope.Error(WorldProgress.CancelledText + ": the gate judged " + asked + " of its audits", McpReason.InvalidParams, false);
                WorldProgress.Report(audit + " (" + (asked + 1) + " of " + s.audits.Length + ")", 0.1f + 0.78f * asked / Mathf.Max(1, s.audits.Length), true);
                asked++;
                JObject result = Ask(server, audit, new JObject { ["max"] = 5000, ["severity"] = "warning", ["_maxChars"] = 8000000 }, out string auditError);
                if (result == null) { lists.errors.Add(audit + " did not answer: " + auditError); continue; }
                var by = new List<Tally>();
                List<JObject> findings = All(server, audit, result, out int total, out int calls);
                // What could not be reached is said; an error-level finding that was not judged is an error of the gate.
                int errorsInAll = result["bySeverity"]?["error"]?.Value<int>() ?? 0, errorsSeen = findings.Count(f => (string)f["severity"] == "error");
                if (errorsInAll > errorsSeen)
                    lists.errors.Add(audit + ": " + errorsInAll + " error-level findings, of which " + errorsSeen + " could be read and judged");
                else if (total > findings.Count)
                    lists.notes.Add(audit + ": " + findings.Count + " of " + total + " findings read and judged; " + (total - findings.Count) + " lower-ranked warnings not seen");
                else if (calls > 0)
                    lists.notes.Add(audit + ": all " + total + " findings read, object by object (" + calls + " more calls: one answer holds " + AnswerHolds + " at most)");
                foreach (JObject finding in findings)
                {
                    string severity = finding["severity"]?.ToString(), rule = finding["rule"]?.ToString();
                    Tally tally = by.FirstOrDefault(t => t.severity == severity && t.rule == rule);
                    if (tally == null) by.Add(tally = new Tally { severity = severity, rule = rule });
                    tally.count++;
                    string why = Waived(s, finding);
                    if (why != null)
                    {
                        tally.waived++;
                        if (!tally.byReason.ContainsKey(why))
                        {
                            tally.byReason[why] = 0;
                            tally.reasons.Add(why);
                        }
                        tally.byReason[why]++;
                    }
                    else if (tally.example == null)
                    {
                        tally.example = finding["path"]?.ToString() ?? "";
                        tally.message = finding["message"]?.ToString() ?? "";
                    }
                }
                foreach (Tally tally in by.OrderBy(t => t.severity != "error").ThenBy(t => t.rule ?? "", StringComparer.Ordinal))
                {
                    int live = tally.count - tally.waived;
                    foreach (string why in tally.reasons) lists.notes.Add(tally.rule + ": " + tally.byReason[why] + " waived (" + why + ")");
                    if (live == 0) continue;
                    string message = tally.message.Length > 160 ? tally.message.Substring(0, 160) : tally.message;
                    (tally.severity == "error" ? lists.errors : lists.warnings).Add(tally.rule + " x" + live + " (" + audit + "): " + tally.example + ": " + message);
                }
            }

            WorldProgress.Report("the world's checks after the audits", 0.9f, true);
            foreach (string check in s.checksAfter ?? new string[0])
            {
                if (string.IsNullOrWhiteSpace(check)) continue;
                string fault = Check(server, check, lists);
                if (fault != null) return MCPEnvelope.Error(fault, McpReason.InvalidParams, false);
            }

            JObject memory = Ask(server, "audit/memory", new JObject { ["max"] = 1 }, out _);
            if (memory != null)
                lists.notes.Add("GPU memory of what the scene references: " + Text(memory["gpuMB"]) + " MB, readable mesh / texture copies " + Text(memory["readableMB"]) + " MB (" +
                    string.Join(", ", (memory["categories"] as JArray ?? new JArray()).Select(c =>
                        c["category"] + " " + Math.Round(c["mb"]?.Value<double>() ?? 0, MidpointRounding.ToEven).ToString("0", IC))) + ")");

            return MCPJson.Ok(new JObject
            {
                ["ok"] = lists.errors.Count == 0,
                ["errors"] = lists.errors, ["warnings"] = lists.warnings, ["blockers"] = lists.blockers, ["notes"] = lists.notes,
                ["audits"] = asked, ["seconds"] = Math.Round((DateTime.UtcNow - start).TotalSeconds),
            });
        }
    }
}
