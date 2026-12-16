using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json.Linq;
using OTTLabs.Editor.MCP;
using UnityEditor;
using UnityEngine;
using static OTTLabs.Editor.MCP.OTTLabsMCPSchema;

namespace OTTLabs.Editor.World
{
    /// <summary>
    /// The world/test_build_* and world/upload_plan endpoints and their menu items under OTT Labs > World Tools >
    /// Build. What touches the VRChat SDK lies in an assembly of its own, which is compiled only where the SDK is new
    /// enough, and is reached by name. The upload itself is that assembly's menu item and has no endpoint.
    /// </summary>
    internal sealed class WorldBuildModule : IMcpModule, IMcpModuleRules
    {
        private const string Menu = WorldToolsWindow.WorldMenu + "Build/";
        private const string SdkAssembly = "OttLabs.WorldTools.Sdk.Editor";
        private const string SdkNamespace = "OTTLabs.Editor.World.Sdk.";
        private const string NoSdk = "The build and upload steps are not compiled in this project: they need the VRChat Worlds SDK 3.11.0-beta.3 or newer";

        private static readonly Dictionary<string, JObject> _annotations = new Dictionary<string, JObject>
        {
            ["world/test_build_start"]  = Annotations("Start A Local Test Build", readOnly: false, destructive: false, idempotent: false, openWorld: false),
            ["world/test_build_status"] = Annotations("How The Test Build Stands", readOnly: true, destructive: false, idempotent: true, openWorld: false),
            ["world/upload_plan"]       = Annotations("What An Upload Would Send", readOnly: true, destructive: false, idempotent: true, openWorld: false),
        };

        public IReadOnlyDictionary<string, JObject> Annotations => _annotations;
        public IReadOnlyDictionary<string, (string when, Func<JObject, bool> defers)> Deferring { get; } =
            new Dictionary<string, (string when, Func<JObject, bool> defers)>();
        public IEnumerable<string> SceneWriters => new string[0];

        private static JObject Returns(JObject tool, string returns) { tool["returns"] = returns; return tool; }

        private static JObject Props() =>
            new JObject { ["settings"] = Str("Path of the build and upload settings asset (default: the only one in the project)") };

        public IEnumerable<JObject> Tools()
        {
            yield return Returns(T("world_test_build_start", "world/test_build_start",
                "Start a world build for a local test: the VRChat SDK's own build of the open scene. No client is " +
                "launched and nothing is uploaded. Refused in play mode, while a build runs, with another scene open " +
                "than the settings', with unsaved changes, and while the SDK panel has no builder (it must be logged " +
                "in). The call answers at once; the editor is then blocked while the SDK builds, so wait for the " +
                "bundle file and ask world/test_build_status after. Run the world's release gate first: an upload " +
                "sends only a build that the record of builds names without errors.",
                Schema(null, Props())),
                "{started, text}");

            yield return Returns(T("world_test_build_status", "world/test_build_status",
                "How the test build of this editor session stands: idle, building, done with the bundle's path, or " +
                "failed with the SDK's message.",
                Schema(null, new JObject())),
                "{status, bundle, message, text}");

            yield return Returns(T("world_upload_plan", "world/upload_plan",
                "What an upload would send now, or why it would be refused. Read-only: nothing is uploaded and VRChat " +
                "is not asked. Checked: the settings' AI usage disclosure, the open scene, the scene's one " +
                "PipelineManager, the SDK's last build of this editor session against the record of builds (it must " +
                "stand there without gate errors and without shader errors after the build), and for a new world its " +
                "name, picture and capacity. The upload itself has no endpoint: it is the menu item OTT Labs > World " +
                "Tools > Build > Upload World..., started by a person.",
                Schema(null, Props())),
                "{ready, refusals[], text}");
        }

        private static MethodInfo Sdk(string type, string method)
        {
            foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
                if (assembly.GetName().Name == SdkAssembly)
                    return assembly.GetType(SdkNamespace + type)?.GetMethod(method, BindingFlags.Public | BindingFlags.Static);
            return null;
        }

        private static string Call(string type, string method, params object[] args)
        {
            MethodInfo m = Sdk(type, method);
            if (m == null) return null;
            try { return (string)m.Invoke(null, args); }
            catch (TargetInvocationException e) { return "FAILED: " + (e.InnerException ?? e).Message; }
        }

        public bool TryHandle(string path, JObject p, out string result)
        {
            using var progress = _annotations.ContainsKey(path) ? WorldProgress.ForEndpoint(path) : null;
            result = null;
            if (!_annotations.ContainsKey(path)) return false;
            if (path == "world/test_build_status")
            {
                string status = Call("WorldSdkBuild", "Status");
                if (status == null) { result = MCPEnvelope.Error(NoSdk, McpReason.NotFound, false); return true; }
                string word = status.Split(' ')[0], rest = status.Length > word.Length ? status.Substring(word.Length + 1) : "";
                result = MCPJson.Ok(new JObject
                {
                    ["status"] = word,
                    ["bundle"] = word == "done" ? rest : null,
                    ["message"] = word == "failed" ? rest : null,
                    ["text"] = status,
                });
                return true;
            }
            var settings = WorldToolsSettings.Find<WorldBuildSettings>(p, out string error);
            if (settings == null) { result = MCPEnvelope.Error(error, McpReason.NotFound, false); return true; }
            if (path == "world/test_build_start")
            {
                string text = Call("WorldSdkBuild", "Start", settings.scenePath ?? "");
                if (text == null) result = MCPEnvelope.Error(NoSdk, McpReason.NotFound, false);
                else if (!text.StartsWith("build started", StringComparison.Ordinal)) result = MCPEnvelope.Error(text, McpReason.InvalidParams, false);
                else result = MCPJson.Ok(new JObject { ["started"] = true, ["text"] = text });
                return true;
            }
            string plan = Call("WorldSdkUpload", "Plan", settings);
            if (plan == null) { result = MCPEnvelope.Error(NoSdk, McpReason.NotFound, false); return true; }
            result = MCPJson.Ok(new JObject
            {
                ["ready"] = plan.StartsWith("READY", StringComparison.Ordinal),
                ["refusals"] = new JArray(plan.Split('\n').TakeWhile(l => !l.StartsWith("build ", StringComparison.Ordinal) && !l.StartsWith("upload blockers", StringComparison.Ordinal))
                    .Where(l => l.StartsWith("  - ", StringComparison.Ordinal)).Select(l => l.Substring(4).TrimEnd())),
                ["text"] = plan,
            });
            return true;
        }

        // ------------------------------------------------------------------ menu

        private static void Say(string path)
        {
            var envelope = McpToolClient.CallNow(path, new JObject());
            if (envelope?["success"]?.Value<bool>() != true) { Debug.LogError("[World Tools] " + path + ": " + envelope?["error"]); return; }
            Debug.Log("[World Tools] " + path + ": " + ((JObject)envelope["result"])["text"]);
        }

        [MenuItem(Menu + "Start A Local Test Build", false, 20)]
        private static void StartMenu() => Say("world/test_build_start");

        [MenuItem(Menu + "Say How The Test Build Stands", false, 21)]
        private static void StatusMenu() => Say("world/test_build_status");

        [MenuItem(Menu + "Say What An Upload Would Send", false, 40)]
        private static void PlanMenu() => Say("world/upload_plan");

        [MenuItem(Menu + "Select Settings", false, 80)]
        private static void SelectMenu()
        {
            var settings = WorldToolsSettings.Find<WorldBuildSettings>(null, out string error);
            if (settings == null) { Debug.LogWarning("[World Tools] " + error); return; }
            Selection.activeObject = settings;
            EditorGUIUtility.PingObject(settings);
        }
    }
}
