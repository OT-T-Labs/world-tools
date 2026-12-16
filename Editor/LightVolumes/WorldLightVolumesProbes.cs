using System;
using System.Linq;
using Newtonsoft.Json.Linq;
using OTTLabs.Editor.MCP;
using OTTLabs.WorldTools;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace OTTLabs.Editor.World
{
    /// <summary>
    /// Light probes only where the light volumes do not light a renderer alone: a renderer whose every vertex the
    /// volumes light needs no probe sample, and with its probes off it batches with its neighbours. The measure is
    /// <see cref="LightVolumeCoverage"/>, which a world's own builders call for the renderers they make.
    /// </summary>
    internal static class WorldLightVolumesProbes
    {
        private const int Listed = 60;

        private static bool Under(string[] paths, string path)
        {
            foreach (string p in paths)
                if (!string.IsNullOrEmpty(p) && path.Length >= p.Length && path.StartsWith(p, StringComparison.Ordinal) && (path.Length == p.Length || path[p.Length] == '/')) return true;
            return false;
        }

        private static bool Lightmapped(Renderer r) => r.lightmapIndex >= 0 && r.lightmapIndex < 65534;

        private static JArray Vec(Vector3 v) => new JArray(Math.Round(v.x, 4), Math.Round(v.y, 4), Math.Round(v.z, 4));

        // world/light_volumes_coverage
        public static string Coverage(JObject p)
        {
            LightVolumeCoverage.Read();
            var result = new JObject
            {
                ["volumes"] = LightVolumeCoverage.Count,
                ["lightProbesBlending"] = LightVolumeCoverage.ProbesBlend,
                ["sharpBounds"] = LightVolumeCoverage.SharpBounds,
            };
            if (p["x"] != null || p["y"] != null || p["z"] != null)
            {
                if (p["x"] == null || p["y"] == null || p["z"] == null) return MCPEnvelope.Error("A point needs x, y and z", McpReason.InvalidParams, false);
                var at = new Vector3(p["x"].Value<float>(), p["y"].Value<float>(), p["z"].Value<float>());
                result["point"] = new JObject { ["at"] = Vec(at), ["probeShare"] = LightVolumeCoverage.Share(at) };
            }
            string path = p["path"]?.ToString();
            if (!string.IsNullOrEmpty(path))
            {
                Renderer r = null;
                foreach (var root in SceneManager.GetActiveScene().GetRootGameObjects())
                {
                    r = root.GetComponentsInChildren<Renderer>(true).FirstOrDefault(x => WorldSolids.PathOf(x.transform) == path);
                    if (r != null) break;
                }
                if (r == null) return MCPEnvelope.Error("No renderer at " + path, McpReason.NotFound, false);
                var s = LightVolumeCoverage.AtVertices(r);
                result["renderer"] = new JObject
                {
                    ["path"] = path, ["lightmapped"] = Lightmapped(r), ["points"] = s.n, ["meshRead"] = s.read,
                    ["meanProbeShare"] = s.mean, ["maxProbeShare"] = s.max,
                    ["needs"] = LightVolumeCoverage.Usage(r).ToString(), ["has"] = r.lightProbeUsage.ToString(),
                };
            }
            return MCPJson.Ok(result);
        }

        // world/light_volumes_probes
        public static string Probes(WorldLightVolumesSettings settings, bool write)
        {
            LightVolumeCoverage.Read();
            string[] owned = settings.probePaths ?? new string[0];
            int alone = 0, withProbes = 0, changed = 0, dropped = 0;
            var need = new JArray();
            var changes = new JArray();
            Scene scene = SceneManager.GetActiveScene();
            foreach (var root in scene.GetRootGameObjects())
                foreach (var r in root.GetComponentsInChildren<MeshRenderer>(true))
                {
                    if (Lightmapped(r)) continue;
                    var filter = r.GetComponent<MeshFilter>();
                    if (filter == null || filter.sharedMesh == null) continue;
                    string path = WorldSolids.PathOf(r.transform);
                    // a group that is not in a build holds what only the lightmapper sees
                    bool hidden = false;
                    for (var t = r.transform.parent; t != null && !hidden; t = t.parent) hidden = t.CompareTag("EditorOnly");
                    if (hidden) continue;
                    if (Under(owned, path)) { if (!r.gameObject.activeInHierarchy) continue; }
                    else if (!r.enabled || !r.gameObject.activeInHierarchy || r.CompareTag("EditorOnly") || r.lightProbeUsage != LightProbeUsage.BlendProbes) continue;

                    LightProbeUsage want = LightVolumeCoverage.Usage(r);
                    if (want == LightProbeUsage.Off) alone++;
                    else { withProbes++; if (need.Count < Listed) need.Add(path); }
                    bool differs = r.lightProbeUsage != want;
                    if (differs)
                    {
                        changed++;
                        if (changes.Count < Listed) changes.Add(new JObject { ["path"] = path, ["has"] = r.lightProbeUsage.ToString(), ["needs"] = want.ToString() });
                        if (write) { r.lightProbeUsage = want; EditorUtility.SetDirty(r); }
                    }
                    if (!PrefabUtility.IsPartOfPrefabInstance(r)) continue;
                    var source = PrefabUtility.GetCorrespondingObjectFromSource(r) as Renderer;
                    if (!write)
                    {
                        // an override that says what the prefab says is dropped
                        if (source != null && source.lightProbeUsage == want && Overrides(r, source)) dropped++;
                        continue;
                    }
                    // a value set from code is no override until it is recorded; then it goes where it equals the prefab's
                    PrefabUtility.RecordPrefabInstancePropertyModifications(r);
                    if (source == null || source.lightProbeUsage != want || !Overrides(r, source)) continue;
                    PrefabUtility.RevertPropertyOverride(new SerializedObject(r).FindProperty("m_LightProbeUsage"), InteractionMode.AutomatedAction);
                    dropped++;
                }
            bool sceneChanged = write && changed + dropped > 0;
            if (sceneChanged) EditorSceneManager.MarkSceneDirty(scene);
            return MCPJson.Ok(new JObject
            {
                ["written"] = write,
                ["identical"] = changed + dropped == 0,
                ["volumes"] = LightVolumeCoverage.Count,
                ["lightProbesBlending"] = LightVolumeCoverage.ProbesBlend,
                ["sharpBounds"] = LightVolumeCoverage.SharpBounds,
                ["litByTheVolumesAlone"] = alone,
                ["withProbes"] = withProbes,
                ["changed"] = changed,
                ["overridesDropped"] = dropped,
                ["sceneChanged"] = sceneChanged,
                ["changes"] = changes,
                ["withProbesList"] = need,
            });
        }

        private static bool Overrides(Renderer r, Renderer source)
        {
            var mods = PrefabUtility.GetPropertyModifications(r);
            return mods != null && mods.Any(m => m.target == source && m.propertyPath == "m_LightProbeUsage");
        }
    }
}
