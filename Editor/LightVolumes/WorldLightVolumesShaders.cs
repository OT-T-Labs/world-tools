using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using OTTLabs.Editor.MCP;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace OTTLabs.Editor.World
{
    /// <summary>
    /// Every shader on a renderer of the loaded scenes that ships, and where its ambient light comes from. A shader
    /// passes when it includes the VRC Light Volumes (itself or through an include), when its colour is its own (the
    /// settings' ownLight), when every renderer it draws on is lightmapped, or when it is meant to show the flat ambient
    /// colour on renderers whose probes are off (the settings' flatAmbient). Anything else is lit by one light probe a
    /// renderer, or by the flat ambient colour alone: a finding.
    /// </summary>
    internal static class WorldLightVolumesShaders
    {
        private static readonly Regex Include = new Regex("#include(?:_with_pragmas)?\\s+\"([^\"]+)\"");
        private const string VolumesInclude = "LightVolumes.cginc";
        private const string Switch = "_LightVolumes";

        private sealed class Use
        {
            public Shader shader;
            public int lightmapped, withProbes, probesOff;
            public string example;
            public bool exampleHasProbes;
        }

        private static bool Ships(Transform t)
        {
            for (; t != null; t = t.parent) if (t.CompareTag("EditorOnly")) return false;
            return true;
        }

        // A package's files lie where the package manager put them.
        private static string Physical(string path)
        {
            if (!path.StartsWith("Packages/", StringComparison.Ordinal)) return path;
            var info = UnityEditor.PackageManager.PackageInfo.FindForAssetPath(path);
            string head = info != null ? "Packages/" + info.name : null;
            return head != null && path.Length > head.Length && path.StartsWith(head + "/", StringComparison.Ordinal) ? info.resolvedPath + path.Substring(head.Length) : path;
        }

        private static bool ReadsVolumes(string path, HashSet<string> seen)
        {
            if (string.IsNullOrEmpty(path) || !seen.Add(path)) return false;
            string file = Physical(path);
            if (!File.Exists(file)) return false;
            string text = File.ReadAllText(file);
            string dir = Path.GetDirectoryName(path).Replace('\\', '/');
            foreach (Match m in Include.Matches(text))
            {
                string inc = m.Groups[1].Value;
                if (inc.EndsWith(VolumesInclude, StringComparison.Ordinal)) return true;
                if (ReadsVolumes(inc.StartsWith("Assets/", StringComparison.Ordinal) || inc.StartsWith("Packages/", StringComparison.Ordinal) ? inc : dir + "/" + inc, seen)) return true;
            }
            return false;
        }

        // world/light_volumes_shaders
        public static string Run(WorldLightVolumesSettings settings)
        {
            var own = new Dictionary<string, string>();
            foreach (var o in settings.ownLight ?? new WorldLightVolumesSettings.OwnLight[0])
                if (!string.IsNullOrEmpty(o.shader)) own[o.shader] = o.why ?? "";
            var flat = new HashSet<string>(settings.flatAmbient ?? new string[0]);

            var use = new SortedDictionary<string, Use>(StringComparer.Ordinal);
            var switchedOff = new SortedSet<string>(StringComparer.Ordinal);
            for (int s = 0; s < SceneManager.sceneCount; s++)
            {
                Scene scene = SceneManager.GetSceneAt(s);
                if (!scene.isLoaded) continue;
                foreach (var go in scene.GetRootGameObjects())
                    foreach (var r in go.GetComponentsInChildren<Renderer>(true))
                    {
                        if (!Ships(r.transform)) continue;
                        // lightmapped: it has a lightmap, or is set to take one at the next bake
                        bool lm = r.lightmapIndex >= 0 && r.lightmapIndex < 65534;
                        if (!lm && r is MeshRenderer mr)
                            lm = mr.receiveGI == ReceiveGI.Lightmaps && (GameObjectUtility.GetStaticEditorFlags(r.gameObject) & StaticEditorFlags.ContributeGI) != 0;
                        bool probes = !lm && r.lightProbeUsage != LightProbeUsage.Off;
                        foreach (var m in r.sharedMaterials)
                        {
                            if (m == null || m.shader == null) continue;
                            string n = m.shader.name;
                            if (!use.TryGetValue(n, out Use u)) use[n] = u = new Use { shader = m.shader };
                            if (lm) u.lightmapped++; else if (probes) u.withProbes++; else u.probesOff++;
                            if (!lm && (u.example == null || probes && !u.exampleHasProbes)) { u.example = WorldSolids.PathOf(r.transform); u.exampleHasProbes = probes; }
                            if (m.HasProperty(Switch) && m.GetFloat(Switch) < 0.5f) switchedOff.Add(m.name);
                        }
                    }
            }

            var list = new JArray();
            var faults = new JArray();
            foreach (var kv in use)
            {
                Use u = kv.Value;
                string light, why = null;
                if (ReadsVolumes(AssetDatabase.GetAssetPath(u.shader), new HashSet<string>())) light = "volumes";
                else if (own.TryGetValue(kv.Key, out why)) light = "own";
                else if (u.withProbes == 0 && u.probesOff == 0) light = "lightmap";
                else if (u.withProbes == 0 && flat.Contains(kv.Key)) light = "flat ambient";
                else { light = "none"; faults.Add(kv.Key); }
                var row = new JObject
                {
                    ["shader"] = kv.Key, ["lightmapped"] = u.lightmapped, ["withProbes"] = u.withProbes, ["probesOff"] = u.probesOff, ["light"] = light,
                };
                if (light == "own") row["why"] = why;
                if (u.example != null) row["example"] = u.example;
                list.Add(row);
            }
            return MCPJson.Ok(new JObject
            {
                ["clean"] = faults.Count == 0 && switchedOff.Count == 0,
                ["shaders"] = use.Count,
                ["withoutLightVolumes"] = faults,
                ["switchedOffOn"] = new JArray(switchedOff),
                ["list"] = list,
            });
        }
    }
}
