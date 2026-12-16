using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using Newtonsoft.Json.Linq;
using OTTLabs.Editor.MCP;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace OTTLabs.Editor.World
{
    /// <summary>
    /// What a world build ships, read from the build itself. The VRChat SDK packs a world as asset bundles, so after a
    /// build the editor's own report of it (Library/LastBuild.buildreport) holds every packed asset with its size.
    /// The sizes there are uncompressed; the download is the bundle file. What a group of assets costs in the download
    /// is measured by building the group alone with the bundle's compression.
    /// </summary>
    internal static class WorldSize
    {
        private const string LastReport = "Library/LastBuild.buildreport";
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        private static string MB(long bytes) => (bytes / 1048576.0).ToString("F1", IC);

        private static string Full(string path) => WorldOcclusion.ProjectFile(path);

        // world/build_report
        public static string BuildReport(JObject p)
        {
            string file = Full(LastReport);
            if (!File.Exists(file)) return MCPEnvelope.Error("No build report (" + LastReport + "): nothing was built in this project yet", McpReason.NotFound, false);
            BuildReport report = UnityEditorInternal.InternalEditorUtility.LoadSerializedFileAndForget(LastReport).OfType<BuildReport>().FirstOrDefault();
            if (report == null) return MCPEnvelope.Error(LastReport + " holds no build report", McpReason.NotFound, false);
            int top = Mathf.Clamp(p["list"]?.Value<int>() ?? 30, 0, 100000);

            var byType = new Dictionary<string, ulong>();
            var byAsset = new Dictionary<string, ulong>();
            var types = new Dictionary<string, HashSet<string>>();
            var shaders = new Dictionary<string, ulong>();
            ulong total = 0;
            foreach (PackedAssets packed in report.packedAssets)
                foreach (PackedAssetInfo c in packed.contents)
                {
                    string type = c.type != null ? c.type.Name : "?";
                    string key = string.IsNullOrEmpty(c.sourceAssetPath) ? "(scene / built-in) " + type : c.sourceAssetPath;
                    byType.TryGetValue(type, out ulong a);
                    byType[type] = a + c.packedSize;
                    byAsset.TryGetValue(key, out ulong b);
                    byAsset[key] = b + c.packedSize;
                    if (!types.TryGetValue(key, out HashSet<string> set)) types[key] = set = new HashSet<string>();
                    set.Add(type);
                    if (c.type == typeof(Shader))
                    {
                        shaders.TryGetValue(key, out ulong s);
                        shaders[key] = s + c.packedSize;
                    }
                    total += c.packedSize;
                }

            var text = new StringBuilder();
            text.AppendFormat(IC, "build {0} ({1}), {2}, {3} s\n", report.summary.result, report.summary.platform,
                report.summary.buildEndedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm", IC), report.summary.totalTime.TotalSeconds.ToString("F0", IC));
            text.AppendFormat("uncompressed: {0} MB\n", MB((long)total));
            foreach (var kv in byType.OrderByDescending(k => k.Value).Take(16))
                text.AppendFormat("  {0,-24} {1,8} MB\n", kv.Key, MB((long)kv.Value));
            text.AppendLine("largest assets (uncompressed):");
            foreach (var kv in byAsset.OrderByDescending(k => k.Value).Take(30))
                text.AppendFormat("  {0,8} MB  {1}\n", MB((long)kv.Value), kv.Key);
            text.AppendFormat("largest shaders ({0} in all):\n", shaders.Count);
            foreach (var kv in shaders.OrderByDescending(k => k.Value).Take(15))
                text.AppendFormat("  {0,8} KB  {1}\n", (kv.Value / 1024.0).ToString("F0", IC), kv.Key);

            string outDir = p["out"]?.ToString();
            if (!string.IsNullOrEmpty(outDir))
            {
                string dir = Full(outDir);
                Directory.CreateDirectory(dir);
                File.WriteAllLines(Path.Combine(dir, "assets.tsv"),
                    byAsset.OrderByDescending(k => k.Value).Select(kv => kv.Value + "\t" + string.Join(",", types[kv.Key]) + "\t" + kv.Key));
                File.WriteAllText(Path.Combine(dir, "report.txt"), text.ToString());
            }
            return MCPJson.Ok(new JObject
            {
                ["result"] = report.summary.result.ToString(),
                ["platform"] = report.summary.platform.ToString(),
                ["ended"] = report.summary.buildEndedAt.ToLocalTime().ToString("yyyy-MM-ddTHH:mm:ss", IC),
                ["seconds"] = Math.Round(report.summary.totalTime.TotalSeconds),
                ["uncompressedBytes"] = total,
                ["uncompressedMB"] = Math.Round(total / 1048576.0, 1),
                ["assets"] = byAsset.Count,
                ["shaders"] = shaders.Count,
                ["out"] = string.IsNullOrEmpty(outDir) ? null : outDir,
                ["byType"] = new JArray(byType.OrderByDescending(k => k.Value).Take(top).Select(kv => new JObject { ["type"] = kv.Key, ["bytes"] = kv.Value })),
                ["largest"] = new JArray(byAsset.OrderByDescending(k => k.Value).Take(top).Select(kv => new JObject { ["bytes"] = kv.Value, ["path"] = kv.Key })),
                ["largestShaders"] = new JArray(shaders.OrderByDescending(k => k.Value).Take(top).Select(kv => new JObject { ["bytes"] = kv.Value, ["path"] = kv.Key })),
                ["text"] = text.ToString(),
            });
        }

        // world/size_limits: the VRChat SDK's content size limits, which are constants of its assemblies.
        public static string Limits()
        {
            var limits = new JArray();
            var text = new StringBuilder();
            foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (!assembly.GetName().Name.StartsWith("VRC", StringComparison.Ordinal)) continue;
                Type[] all;
                try { all = assembly.GetTypes(); }
                catch (ReflectionTypeLoadException e) { all = e.Types.Where(x => x != null).ToArray(); }
                foreach (Type t in all)
                    foreach (FieldInfo f in t.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic))
                    {
                        if (!f.Name.StartsWith("CONTENT_", StringComparison.Ordinal) || !f.Name.Contains("SIZE_LIMIT")) continue;
                        long bytes = Convert.ToInt64(f.IsLiteral ? f.GetRawConstantValue() : f.GetValue(null));
                        limits.Add(new JObject { ["type"] = t.Name, ["name"] = f.Name, ["bytes"] = bytes, ["mb"] = Math.Round(bytes / 1048576.0) });
                        text.AppendFormat("{0}.{1} = {2} ({3} MB)\n", t.Name, f.Name, bytes, (bytes / 1048576.0).ToString("F0", IC));
                    }
            }
            if (limits.Count == 0) return MCPEnvelope.Error("No CONTENT_*_SIZE_LIMIT constant found: is the VRChat SDK in this project?", McpReason.NotFound, false);
            return MCPJson.Ok(new JObject { ["limits"] = limits, ["text"] = text.ToString() });
        }

        private static string BundleName(string group) => group.Replace(' ', '_').Replace("(", "").Replace(")", "");

        // world/size_groups
        public static string Groups(WorldSizeSettings s, JObject p)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return MCPEnvelope.Error("Not in play mode", McpReason.InvalidParams, false);
            string tsv = p["tsv"]?.ToString(), outDir = p["out"]?.ToString();
            if (string.IsNullOrEmpty(tsv) || string.IsNullOrEmpty(outDir)) return MCPEnvelope.Error("tsv (a build's assets.tsv) and out (a folder for the bundles) are required", McpReason.InvalidParams, false);
            if (!File.Exists(Full(tsv))) return MCPEnvelope.Error("No file " + tsv, McpReason.NotFound, false);
            WorldSizeSettings.Group[] groups = (s.groups ?? new WorldSizeSettings.Group[0]).Where(g => !string.IsNullOrEmpty(g.name) && !string.IsNullOrEmpty(g.type)).ToArray();
            if (groups.Length == 0) return MCPEnvelope.Error("The settings name no group", McpReason.InvalidParams, false);
            string dir = Full(outDir);
            Directory.CreateDirectory(dir);

            var paths = new Dictionary<string, List<string>>();
            var raw = new Dictionary<string, long>();
            var taken = new HashSet<string>();
            foreach (string line in File.ReadAllLines(Full(tsv)))
            {
                string[] f = line.Split(new[] { '\t' }, 3);
                if (f.Length < 3) continue;
                string path = f[2];
                if (!(path.StartsWith("Assets/", StringComparison.Ordinal) || path.StartsWith("Packages/", StringComparison.Ordinal))) continue;
                string[] has = f[1].Split(',');
                int g = Array.FindIndex(groups, x => has.Contains(x.type) && path.Contains(x.pathContains ?? ""));
                if (g < 0) continue;
                string name = groups[g].name;
                raw.TryGetValue(name, out long r);
                raw[name] = r + long.Parse(f[0], IC);
                if (!taken.Add(path)) continue;
                if (!paths.TryGetValue(name, out List<string> l)) paths[name] = l = new List<string>();
                l.Add(path);
            }
            if (paths.Count == 0) return MCPEnvelope.Error("No asset of " + tsv + " belongs to a group", McpReason.NotFound, false);

            AssetBundleBuild[] builds = paths.Select(kv => new AssetBundleBuild { assetBundleName = BundleName(kv.Key), assetNames = kv.Value.ToArray() }).ToArray();
            // building bundles replaces the editor's report of the last build: the world's is kept and put back
            string report = Full(LastReport), kept = report + ".kept";
            bool keep = File.Exists(report);
            if (keep) File.Copy(report, kept, true);
            DateTime start = DateTime.Now;
            AssetBundleManifest manifest;
            WorldProgress.Report("building " + builds.Length + " trial bundles, each group alone", 0.1f, true);
            try { manifest = BuildPipeline.BuildAssetBundles(dir, builds, BuildAssetBundleOptions.ForceRebuildAssetBundle, EditorUserBuildSettings.activeBuildTarget); }
            finally
            {
                if (keep)
                {
                    File.Copy(kept, report, true);
                    File.Delete(kept);
                }
            }
            if (manifest == null) return MCPEnvelope.Error("The bundles did not build", McpReason.Internal, false);

            var rows = new JArray();
            var text = new StringBuilder();
            long sumRaw = 0, sumBundle = 0;
            int assets = 0;
            foreach (WorldSizeSettings.Group g in groups)
            {
                if (!paths.ContainsKey(g.name) || rows.Any(x => (string)x["name"] == g.name)) continue;
                string bundle = Path.Combine(dir, BundleName(g.name).ToLowerInvariant());
                long size = File.Exists(bundle) ? new FileInfo(bundle).Length : -1;
                sumRaw += raw[g.name];
                sumBundle += Math.Max(0, size);
                assets += paths[g.name].Count;
                rows.Add(new JObject { ["name"] = g.name, ["assets"] = paths[g.name].Count, ["uncompressedBytes"] = raw[g.name], ["bundleBytes"] = size });
                text.AppendLine(string.Format(IC, "{0}|{1}|{2}|{3}", g.name, paths[g.name].Count, MB(raw[g.name]), MB(size)));
            }
            double seconds = (DateTime.Now - start).TotalSeconds;
            text.AppendLine(string.Format(IC, "all|{0}|{1}|{2}|{3:F0} s", assets, MB(sumRaw), MB(sumBundle), seconds));
            return MCPJson.Ok(new JObject
            {
                ["assets"] = assets, ["uncompressedBytes"] = sumRaw, ["bundleBytes"] = sumBundle, ["seconds"] = Math.Round(seconds), ["out"] = outDir,
                ["groups"] = rows, ["text"] = text.ToString(),
            });
        }

        private static Dictionary<string, long> Assets(string path, out string error)
        {
            error = null;
            string file = Full(path);
            if (Directory.Exists(file)) file = Path.Combine(file, "assets.tsv");
            if (!File.Exists(file)) { error = "No assets.tsv at " + path; return null; }
            var assets = new Dictionary<string, long>();
            foreach (string line in File.ReadAllLines(file))
            {
                string[] f = line.Split(new[] { '\t' }, 3);
                if (f.Length == 3 && long.TryParse(f[0], NumberStyles.Integer, IC, out long bytes)) assets[f[2]] = bytes;
            }
            return assets;
        }

        // world/size_compare
        public static string Compare(JObject p)
        {
            string was = p["old"]?.ToString(), now = p["new"]?.ToString();
            if (string.IsNullOrEmpty(was) || string.IsNullOrEmpty(now)) return MCPEnvelope.Error("old and new are required: two builds' folders or their assets.tsv", McpReason.InvalidParams, false);
            Dictionary<string, long> a = Assets(was, out string error);
            Dictionary<string, long> b = a != null ? Assets(now, out error) : null;
            if (b == null) return MCPEnvelope.Error(error, McpReason.NotFound, false);
            int list = Mathf.Clamp(p["list"]?.Value<int>() ?? 40, 0, 100000);
            var changes = a.Keys.Union(b.Keys)
                .Select(k => (path: k, delta: (b.TryGetValue(k, out long y) ? y : 0) - (a.TryGetValue(k, out long x) ? x : 0)))
                .Where(c => c.delta != 0).OrderByDescending(c => Math.Abs(c.delta)).ThenBy(c => c.path, StringComparer.Ordinal).ToList();
            return MCPJson.Ok(new JObject
            {
                ["oldBytes"] = a.Values.Sum(), ["newBytes"] = b.Values.Sum(), ["deltaBytes"] = b.Values.Sum() - a.Values.Sum(),
                ["oldAssets"] = a.Count, ["newAssets"] = b.Count, ["changed"] = changes.Count,
                ["added"] = b.Keys.Count(k => !a.ContainsKey(k)), ["removed"] = a.Keys.Count(k => !b.ContainsKey(k)),
                ["changes"] = new JArray(changes.Take(list).Select(c => new JObject { ["deltaBytes"] = c.delta, ["path"] = c.path })),
            });
        }

        // world/renderer_inventory
        public static string Inventory(JObject p)
        {
            string outPath = p["out"]?.ToString();
            if (string.IsNullOrEmpty(outPath)) return MCPEnvelope.Error("out is required: the file to write", McpReason.InvalidParams, false);
            Scene scene = SceneManager.GetActiveScene();
            var lodOf = new Dictionary<Renderer, int>();
            foreach (GameObject root in scene.GetRootGameObjects())
                foreach (LODGroup g in root.GetComponentsInChildren<LODGroup>(true))
                {
                    LOD[] lods = g.GetLODs();
                    for (int i = 0; i < lods.Length; i++)
                        foreach (Renderer r in lods[i].renderers)
                            if (r != null) lodOf[r] = i;
                }
            var lines = new List<string> { "path\tshipped\tstatic\tlightmap\tprobes\treflection\tshadows\tlod\tmesh\tvertices\ttriangles\tslots" };
            int shipped = 0, slots = 0;
            long triangles = 0;
            foreach (GameObject root in scene.GetRootGameObjects())
                foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
                {
                    bool ships = !WorldSolids.EditorOnly(r.transform) && r.enabled && r.gameObject.activeInHierarchy;
                    Mesh mesh = r is SkinnedMeshRenderer skinned ? skinned.sharedMesh : r.GetComponent<MeshFilter>() is MeshFilter filter ? filter.sharedMesh : null;
                    long tris = 0;
                    if (mesh != null)
                        for (int sm = 0; sm < mesh.subMeshCount; sm++) tris += mesh.GetIndexCount(sm) / 3;
                    string[] mats = r.sharedMaterials.Select(m => m == null ? "null||" : m.name + "|" + (m.shader != null ? m.shader.name : "?") + "|" + m.renderQueue).ToArray();
                    if (ships)
                    {
                        shipped++;
                        slots += mats.Length;
                        triangles += tris;
                    }
                    lines.Add(string.Join("\t", new[]
                    {
                        WorldSolids.PathOf(r.transform), ships ? "1" : "0", ((int)GameObjectUtility.GetStaticEditorFlags(r.gameObject)).ToString(IC),
                        r.lightmapIndex.ToString(IC), r.lightProbeUsage.ToString(), r.reflectionProbeUsage.ToString(), r.shadowCastingMode.ToString(),
                        (lodOf.TryGetValue(r, out int lod) ? lod : -1).ToString(IC), mesh != null ? mesh.name : "", mesh != null ? mesh.vertexCount.ToString(IC) : "0",
                        tris.ToString(IC), string.Join(";", mats),
                    }));
                }
            string file = Full(outPath);
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            File.WriteAllLines(file, lines);
            return MCPJson.Ok(new JObject { ["renderers"] = lines.Count - 1, ["shipped"] = shipped, ["slots"] = slots, ["shippedTriangles"] = triangles, ["out"] = outPath });
        }
    }
}
