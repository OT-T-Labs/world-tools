using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using OTTLabs.Editor.MCP;
using UnityEditor;
using UnityEngine;
using static OTTLabs.Editor.MCP.OTTLabsMCPSchema;

namespace OTTLabs.Editor.World
{
    /// <summary>The world/hygiene_* endpoints and their menu items under OTT Labs > World Tools > Scene Hygiene.</summary>
    internal sealed class WorldHygieneModule : IMcpModule, IMcpModuleRules
    {
        private const string Menu = WorldToolsWindow.WorldMenu + "Scene Hygiene/";

        private static readonly Dictionary<string, JObject> _annotations = new Dictionary<string, JObject>
        {
            ["world/hygiene_editoronly"] = Annotations("Tag What Is Bake Time Only", readOnly: false, destructive: false, idempotent: true, openWorld: false),
            ["world/hygiene_referrers"]  = Annotations("Who References An Object", readOnly: true, destructive: false, idempotent: true, openWorld: false),
            ["world/hygiene_inactive"]   = Annotations("Inactive And Unreferenced", readOnly: true, destructive: false, idempotent: true, openWorld: false),
            ["world/hygiene_leftovers"]  = Annotations("Objects Tools Left Behind", readOnly: false, destructive: true, idempotent: true, openWorld: false),
            ["world/hygiene_channels"]   = Annotations("Meshes That Lack A Channel Their Shader Reads", readOnly: true, destructive: false, idempotent: true, openWorld: false),
        };

        public IReadOnlyDictionary<string, JObject> Annotations => _annotations;
        public IReadOnlyDictionary<string, (string when, Func<JObject, bool> defers)> Deferring { get; } =
            new Dictionary<string, (string when, Func<JObject, bool> defers)>();
        public IEnumerable<string> SceneWriters => new[] { "world/hygiene_editoronly" };

        private static JObject Returns(JObject tool, string returns) { tool["returns"] = returns; return tool; }

        private static JObject Props(JObject extra = null)
        {
            var props = new JObject { ["settings"] = Str("Path of the scene hygiene settings asset (default: the only one in the project)") };
            if (extra != null) foreach (var p in extra.Properties()) props[p.Name] = p.Value;
            return props;
        }

        public IEnumerable<JObject> Tools()
        {
            yield return Returns(T("world_hygiene_editoronly", "world/hygiene_editoronly",
                "Tag EditorOnly what a build carries for nothing: a build leaves a tagged object out. A subtree is " +
                "tagged only when it is provably bake or editor time only: every component in it is an editor-time " +
                "one (the settings' editorTypes and editorNamespaces, a Light that is Baked only, a renderer that is " +
                "switched off with its mesh filter), it holds at least one of them, nothing that stays in the build " +
                "references anything in it (every serialized object reference of every kept component of the scene " +
                "is read, but for the settings' ignoredReferrers), no Animator or Animation stands over it, and the " +
                "settings' keep does not name it. Beside " +
                "them: the trace points of a probe calculation (inactive, empty, by the settings' mark) and the " +
                "settings' leftovers that are inactive and unreferenced. The topmost such objects get the tag. With " +
                "write false nothing is changed and the answer says what would be tagged; it also counts what is " +
                "tagged by the first two names of its path and lists the objects whose names match flagNames with " +
                "what keeps each in the build.",
                Schema(null, Props(new JObject
                {
                    ["write"] = Bool("Tag the objects (default true)"),
                    ["list"]  = Int("How many subtrees and how many name-flagged objects the answer names at most (default 60)"),
                }))),
                "{written, identical, changes, objectsInThem, componentsScanned, referencedObjects, subtrees, subtreesAlready, tracePoints, tracePointsNew, leftovers[{path, already, why}], leftoverNotes[], tagged, taggedBy{}, top[{path, objects, already, holds}], nameFlagged, flagged[{path, inactive, why}], text}");

            yield return Returns(T("world_hygiene_referrers", "world/hygiene_referrers",
                "Which components that stay in the build reference an object or anything under it: the referrer's " +
                "path, its component, the property, and what it points at. What keeps a subtree from the tag.",
                Schema(new[] { "object" }, Props(new JObject
                {
                    ["object"] = Str("Hierarchy path of the object"),
                    ["list"]   = Int("How many references the answer names at most (default 60)"),
                }))),
                "{object, objects, references, referrers[{referrer, component, property, to}], text}");

            yield return Returns(T("world_hygiene_inactive", "world/hygiene_inactive",
                "The topmost inactive subtrees that nothing outside them references, so that nothing switches them " +
                "on: a list to look at. They ship with their meshes; one that is kept on purpose stays, one that is " +
                "a leftover goes into the settings' leftovers.",
                Schema(null, Props(new JObject { ["list"] = Int("How many subtrees the answer names at most (default 60)") }))),
                "{subtrees, objects, inactive[{path, objects, editorOnly, holds}], text}");

            yield return Returns(T("world_hygiene_leftovers", "world/hygiene_leftovers",
                "The root objects that are in no scene or carry hide flags: what a tool made for a bake, a preview or " +
                "a measurement and did not take away, beside the editor's own helpers. remove names the ones to " +
                "destroy, by their exact names; nothing else is touched.",
                Schema(null, new JObject
                {
                    ["remove"] = ArrAny("Names of listed root objects to destroy"),
                    ["write"]  = Bool("Destroy them (default true; without remove nothing is destroyed)"),
                })),
                "{written, found, removed[], objects[{name, scene, hideFlags, active, objects, components, wouldRemove}], text}");

            yield return Returns(T("world_hygiene_channels", "world/hygiene_channels",
                "The meshes that lack a channel their shader reads, by the settings' channelRules (a shader's name, " +
                "and what a mesh must carry: color, normal, tangent, uv0 to uv7, uv1:4 for a uv of at least four " +
                "numbers). A channel a mesh does not have reads as zeros, a colour as white, and a uv of two numbers " +
                "has a fourth of 1: the surface is then drawn by values nobody wrote. A renderer's own vertex streams " +
                "count as the mesh's. The text begins with ok or FAULT.",
                Schema(null, Props(new JObject { ["list"] = Int("How many findings the answer names at most (default 60)") }))),
                "{ok, renderers, checked{shader: slots}, faults, byShader{}, findings[{renderer, material, shader, mesh, missing[]}], text}");
        }

        public bool TryHandle(string path, JObject p, out string result)
        {
            using var progress = _annotations.ContainsKey(path) ? WorldProgress.ForEndpoint(path) : null;
            result = null;
            if (!_annotations.ContainsKey(path)) return false;
            int list = Mathf.Clamp(p["list"]?.Value<int>() ?? 60, 0, 5000);
            if (path == "world/hygiene_leftovers") { result = WorldHygiene.Leftovers(p["remove"] as JArray, p["write"]?.Value<bool>() ?? true); return true; }
            var settings = WorldToolsSettings.Find<WorldHygieneSettings>(p, out string error);
            if (settings == null) { result = MCPEnvelope.Error(error, McpReason.NotFound, false); return true; }
            switch (path)
            {
                case "world/hygiene_editoronly": result = WorldHygiene.EditorOnly(settings, p["write"]?.Value<bool>() ?? true, list); break;
                case "world/hygiene_referrers": result = WorldHygiene.Referrers(settings, p["object"]?.ToString(), list); break;
                case "world/hygiene_inactive": result = WorldHygiene.Inactive(settings, list); break;
                default: result = WorldHygiene.Channels(settings, list); break;
            }
            return true;
        }

        // ------------------------------------------------------------------ menu

        private static void Say(string path, JObject body)
        {
            var envelope = McpToolClient.CallNow(path, body);
            if (envelope?["success"]?.Value<bool>() != true) { Debug.LogError("[World Tools] " + path + ": " + envelope?["error"]); return; }
            Debug.Log("[World Tools] " + path + ": " + ((JObject)envelope["result"])["text"] + "\n" + envelope["result"]);
        }

        [MenuItem(Menu + "Say What Could Be Tagged EditorOnly", false, 20)]
        private static void ReportMenu() => Say("world/hygiene_editoronly", new JObject { ["write"] = false });

        [MenuItem(Menu + "Tag What Is Bake Time Only", false, 21)]
        private static void ApplyMenu() => Say("world/hygiene_editoronly", new JObject());

        [MenuItem(Menu + "Say Who References The Active Object", false, 22)]
        private static void ReferrersMenu()
        {
            if (Selection.activeGameObject == null) { Debug.LogWarning("[World Tools] Select the object"); return; }
            Say("world/hygiene_referrers", new JObject { ["object"] = WorldSolids.PathOf(Selection.activeGameObject.transform) });
        }

        [MenuItem(Menu + "List Inactive And Unreferenced Subtrees", false, 23)]
        private static void InactiveMenu() => Say("world/hygiene_inactive", new JObject());

        [MenuItem(Menu + "List Objects Tools Left Behind", false, 40)]
        private static void LeftoversMenu() => Say("world/hygiene_leftovers", new JObject { ["write"] = false });

        [MenuItem(Menu + "Check The Channels The Shaders Read", false, 41)]
        private static void ChannelsMenu() => Say("world/hygiene_channels", new JObject());

        [MenuItem(Menu + "Select Settings", false, 60)]
        private static void SelectMenu()
        {
            var settings = WorldToolsSettings.Find<WorldHygieneSettings>(null, out string error);
            if (settings == null) { Debug.LogWarning("[World Tools] " + error); return; }
            Selection.activeObject = settings;
            EditorGUIUtility.PingObject(settings);
        }
    }
}
