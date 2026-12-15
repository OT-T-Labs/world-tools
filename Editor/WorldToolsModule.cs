using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using OTTLabs.Editor.MCP;
using UnityEngine;
using static OTTLabs.Editor.MCP.OTTLabsMCPSchema;

namespace OTTLabs.Editor.World
{
    /// <summary>
    /// The endpoints of the package as a whole: its state in the project, its shaders, the tools' settings assets. Each
    /// tool has a module of its own beside this one; the windows run their endpoints, and agents do through the OTTLabs
    /// MCP Server when it is installed.
    /// </summary>
    internal sealed class WorldToolsModule : IMcpModule, IMcpModuleRules
    {
        private static readonly Dictionary<string, JObject> _annotations = new Dictionary<string, JObject>
        {
            ["world/status"]   = Annotations("World Tools Status", readOnly: true, destructive: false, idempotent: true, openWorld: false),
            ["world/shaders"]  = Annotations("World Tools Shaders", readOnly: true, destructive: false, idempotent: true, openWorld: false),
            ["world/settings"] = Annotations("World Tools Settings", readOnly: false, destructive: false, idempotent: true, openWorld: false),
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
                "how many of its shaders compile, the settings assets of its tools, and its endpoints.",
                Schema()),
                "{package{name, version, path}, unity, stacks{<name>{installed, version?, usedFor}}, " +
                "shaders{count, withErrors, includes}, settings[{tool, type, assets[]}], endpoints[{path, title}]}");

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

            yield return Returns(T("world_settings", "world/settings",
                "The settings asset of a tool: what the tool needs to know of this world (paths, areas, object names). " +
                "Without tool: every tool that has settings and its assets. With tool: the values of its asset; set " +
                "changes the named ones (an asset reference is the asset's path, a rect is {x, y, width, height}); create " +
                "writes a new asset at settings first. A call that is refused changes nothing.",
                Schema(null, new JObject
                {
                    ["tool"]     = Str("The tool, for example rain"),
                    ["settings"] = Str("Path of the settings asset (default: the only one of the tool in the project; required with create)"),
                    ["create"]   = Bool("Create the asset at settings with the tool's defaults (default false)"),
                    ["set"]      = Obj("Values to change, by the setting's name"),
                })),
                "{tools[{tool, type, assets[]}]} | {tool, path, created, values{<setting>: value}}");
        }

        public bool TryHandle(string path, JObject p, out string result)
        {
            switch (path)
            {
                case "world/status":   result = Status(); return true;
                case "world/shaders":  result = Shaders(p); return true;
                case "world/settings": result = WorldToolsSettings.Handle(p); return true;
                default:               result = null; return false;
            }
        }

        private static string Status()
        {
            var shaders = WorldToolsShaders.Report(false, 0);

            var endpoints = new JArray();
            foreach (var module in OTTLabsMCPModules.All.Where(m => m.GetType().Namespace == typeof(WorldToolsModule).Namespace))
                foreach (var pair in module.Annotations.OrderBy(a => a.Key, StringComparer.Ordinal))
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
                ["settings"]  = WorldToolsSettings.List(),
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
