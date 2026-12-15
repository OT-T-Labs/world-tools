using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using OTTLabs.Editor.MCP;
using UnityEngine;
using static OTTLabs.Editor.MCP.OTTLabsMCPSchema;

namespace OTTLabs.Editor.World
{
    /// <summary>
    /// The world/* endpoints: every step of the World Tools that the windows run, and that agents run through the
    /// OTTLabs MCP Server when it is installed.
    /// </summary>
    internal sealed class WorldToolsModule : IMcpModule, IMcpModuleRules
    {
        private static readonly Dictionary<string, JObject> _annotations = new Dictionary<string, JObject>
        {
            ["world/status"]  = Annotations("World Tools Status", readOnly: true, destructive: false, idempotent: true, openWorld: false),
            ["world/shaders"] = Annotations("World Tools Shaders", readOnly: true, destructive: false, idempotent: true, openWorld: false),
        };

        private static readonly Dictionary<string, (string when, Func<JObject, bool> defers)> _deferring =
            new Dictionary<string, (string when, Func<JObject, bool> defers)>();

        public IReadOnlyDictionary<string, JObject> Annotations => _annotations;
        public IReadOnlyDictionary<string, (string when, Func<JObject, bool> defers)> Deferring => _deferring;
        public IEnumerable<string> SceneWriters => Array.Empty<string>();

        private static JObject Returns(JObject tool, string returns) { tool["returns"] = returns; return tool; }

        public IEnumerable<JObject> Tools()
        {
            yield return Returns(T("world_status", "world/status",
                "The World Tools in this project: the package's version, what it finds installed beside it (VRC Light " +
                "Volumes, Bakery, Magic Light Probes, OTT Vertex Drive, the VRChat Worlds SDK, UdonSharp, the MCP server), " +
                "how many of its shaders compile, and its endpoints.",
                Schema()),
                "{package{name, version, path}, unity, stacks{<name>{installed, version?, usedFor}}, " +
                "shaders{count, withErrors, includes}, endpoints[{path, title}]}");

            yield return Returns(T("world_shaders", "world/shaders",
                "The package's shaders as this project sees them: name, file, compile errors, and how many material " +
                "assets under Assets each one draws. Materials whose shader is missing are listed by path: they draw " +
                "magenta. Run it after the package was installed, updated or moved.",
                Schema(null, new JObject
                {
                    ["materials"]  = Bool("Count the project's material assets per shader and list those without a shader (default true)"),
                    ["maxMissing"] = Int("Materials without a shader listed by path (default 50)"),
                })),
                "{folder, count, withErrors, includes, materials{inProject, onPackage, shaderMissing, missing[]}?, " +
                "shaders[{file, name, errors[]?, warnings?, materials?}]}");
        }

        public bool TryHandle(string path, JObject p, out string result)
        {
            switch (path)
            {
                case "world/status":  result = Status(); return true;
                case "world/shaders": result = Shaders(p); return true;
                default:              result = null; return false;
            }
        }

        private string Status()
        {
            var shaders = WorldToolsShaders.Report(false, 0);
            var endpoints = new JArray();
            foreach (var pair in _annotations)
                endpoints.Add(new JObject { ["path"] = pair.Key, ["title"] = pair.Value["title"] });

            return MCPJson.Ok(new JObject
            {
                ["package"] = new JObject
                {
                    ["name"]    = WorldToolsPackage.Name,
                    ["version"] = WorldToolsPackage.Version,
                    ["path"]    = WorldToolsPackage.Root,
                },
                ["unity"]  = Application.unityVersion,
                ["stacks"] = WorldToolsPackage.Stacks(),
                ["shaders"] = new JObject
                {
                    ["count"]      = shaders["count"],
                    ["withErrors"] = shaders["withErrors"],
                    ["includes"]   = shaders["includes"],
                },
                ["endpoints"] = endpoints,
            });
        }

        private static string Shaders(JObject p)
        {
            bool materials = p["materials"]?.Value<bool>() ?? true;
            int maxMissing = p["maxMissing"]?.Value<int>() ?? 50;
            if (maxMissing < 0) return MCPEnvelope.Error("maxMissing must be 0 or more", McpReason.InvalidParams, false);
            return MCPJson.Ok(WorldToolsShaders.Report(materials, maxMissing));
        }
    }
}
