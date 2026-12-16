using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Newtonsoft.Json.Linq;
using OTTLabs.Editor.MCP;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace OTTLabs.Editor.World
{
    /// <summary>
    /// A scene's baked reflection probes from a list a world gives (a box a place: baked, HDR, box projection; a room
    /// outweighs the street it opens to), and which probe each renderer mirrors. Unity gives a renderer the probe
    /// its bounds meet best, one a renderer, and a room outweighs a street: a mesh that runs through several places
    /// would mirror one room everywhere. So a world says it: a renderer and its probe, or renderers that take the
    /// room whose box holds them whole and none otherwise.
    /// </summary>
    internal static class WorldReflectionProbes
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        private struct Kind
        {
            public int importance;
            public float blendDistance, farClip;
        }

        private static Kind KindOf(JToken t, int importance, float blend, float far) => new Kind
        {
            importance = t?["importance"]?.Value<int>() ?? importance,
            blendDistance = t?["blendDistance"]?.Value<float>() ?? blend,
            farClip = t?["farClip"]?.Value<float>() ?? far,
        };

        private static Transform Holder(string path, bool make)
        {
            string[] parts = path.Split('/');
            GameObject root = SceneManager.GetActiveScene().GetRootGameObjects().FirstOrDefault(g => g.name == parts[0]);
            if (root == null)
            {
                if (!make) return null;
                root = new GameObject(parts[0]);
            }
            Transform t = root.transform;
            for (int i = 1; i < parts.Length; i++)
            {
                Transform child = t.Find(parts[i]);
                if (child == null)
                {
                    if (!make) return null;
                    child = new GameObject(parts[i]).transform;
                    child.SetParent(t, false);
                }
                t = child;
            }
            return t;
        }

        // world/reflection_probes_setup
        public static string Setup(JObject p)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return MCPEnvelope.Error("Not in play mode", McpReason.InvalidParams, false);
            string holderPath = p["holder"]?.ToString();
            if (string.IsNullOrEmpty(holderPath)) return MCPEnvelope.Error("holder is required: the hierarchy path of the object the probes lie under", McpReason.InvalidParams, false);
            if (!(p["probes"] is JArray list)) return MCPEnvelope.Error("probes is required: [{name, position, min, max, resolution, outdoors}]", McpReason.InvalidParams, false);
            bool write = p["write"]?.Value<bool>() ?? true;
            Kind indoor = KindOf(p["indoor"], 2, 0.5f, 80f), outdoor = KindOf(p["outdoor"], 1, 1.5f, 400f);
            float nearClip = p["nearClip"]?.Value<float>() ?? 0.1f;

            var names = new HashSet<string>();
            foreach (JToken t in list)
            {
                string name = t["name"]?.ToString();
                if (string.IsNullOrEmpty(name) || !names.Add(name)) return MCPEnvelope.Error("probes: every probe has a name of its own", McpReason.InvalidParams, false);
                if (!OTTLabsMCPSceneUtil.TryVec3(t["position"], out _) || !OTTLabsMCPSceneUtil.TryVec3(t["min"], out _) || !OTTLabsMCPSceneUtil.TryVec3(t["max"], out _))
                    return MCPEnvelope.Error("probes: " + name + " needs position, min and max as [x, y, z]", McpReason.InvalidParams, false);
            }

            Transform holder = Holder(holderPath, write);
            var changes = new JArray();
            if (holder == null) changes.Add(new JObject { ["probe"] = holderPath, ["differs"] = new JArray("no such object") });
            else
                for (int i = holder.childCount - 1; i >= 0; i--)
                {
                    Transform child = holder.GetChild(i);
                    if (names.Contains(child.name)) continue;
                    changes.Add(new JObject { ["probe"] = child.name, ["differs"] = new JArray("no probe of the list: removed") });
                    if (write) Object.DestroyImmediate(child.gameObject);
                }
            int outdoors = 0;
            foreach (JToken t in list)
            {
                string name = t["name"].ToString();
                OTTLabsMCPSceneUtil.TryVec3(t["position"], out Vector3 position);
                OTTLabsMCPSceneUtil.TryVec3(t["min"], out Vector3 min);
                OTTLabsMCPSceneUtil.TryVec3(t["max"], out Vector3 max);
                bool isOutdoors = t["outdoors"]?.Value<bool>() ?? false;
                if (isOutdoors) outdoors++;
                Kind kind = isOutdoors ? outdoor : indoor;
                int resolution = t["resolution"]?.Value<int>() ?? 128;
                Vector3 size = max - min, centre = (min + max) * 0.5f - position;

                Transform at = holder != null ? holder.Find(name) : null;
                ReflectionProbe rp = at != null ? at.GetComponent<ReflectionProbe>() : null;
                var differs = new JArray();
                if (at == null) differs.Add("no object");
                else if (rp == null) differs.Add("no ReflectionProbe");
                else
                {
                    if (at.position != position) differs.Add("it stands at " + at.position.ToString("F3", IC));
                    if (rp.mode != ReflectionProbeMode.Baked) differs.Add("mode " + rp.mode);
                    if (!rp.boxProjection) differs.Add("no box projection");
                    if (rp.size != size) differs.Add("size " + rp.size.ToString("F3", IC));
                    if (rp.center != centre) differs.Add("centre " + rp.center.ToString("F3", IC));
                    if (rp.resolution != resolution) differs.Add("resolution " + rp.resolution);
                    if (!rp.hdr) differs.Add("no HDR");
                    if (rp.importance != kind.importance) differs.Add("importance " + rp.importance);
                    if (!Mathf.Approximately(rp.blendDistance, kind.blendDistance)) differs.Add("blend distance " + rp.blendDistance.ToString(IC));
                    if (rp.clearFlags != ReflectionProbeClearFlags.Skybox) differs.Add("clears to " + rp.clearFlags);
                    if (!Mathf.Approximately(rp.nearClipPlane, nearClip)) differs.Add("near clip " + rp.nearClipPlane.ToString(IC));
                    if (!Mathf.Approximately(rp.farClipPlane, kind.farClip)) differs.Add("far clip " + rp.farClipPlane.ToString(IC));
                    if (!Mathf.Approximately(rp.intensity, 1f)) differs.Add("intensity " + rp.intensity.ToString(IC));
                }
                if (differs.Count == 0) continue;
                changes.Add(new JObject { ["probe"] = name, ["differs"] = differs });
                if (!write) continue;
                if (at == null)
                {
                    at = new GameObject(name).transform;
                    at.SetParent(holder, false);
                }
                at.position = position;
                if (rp == null) rp = at.gameObject.AddComponent<ReflectionProbe>();
                rp.mode = ReflectionProbeMode.Baked;
                rp.boxProjection = true;
                rp.size = size;
                rp.center = centre;
                rp.resolution = resolution;
                rp.hdr = true;
                rp.importance = kind.importance;
                rp.blendDistance = kind.blendDistance;
                rp.clearFlags = ReflectionProbeClearFlags.Skybox;
                rp.nearClipPlane = nearClip;
                rp.farClipPlane = kind.farClip;
                rp.intensity = 1f;
                EditorUtility.SetDirty(rp);
            }
            if (write && changes.Count > 0) EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
            return MCPJson.Ok(new JObject
            {
                ["written"] = write && changes.Count > 0,
                ["identical"] = changes.Count == 0,
                ["probes"] = list.Count,
                ["outdoors"] = outdoors,
                ["changes"] = changes,
            });
        }

        private static bool Mirror(MeshRenderer r, Transform probe, ReflectionProbeUsage otherwise, bool write)
        {
            ReflectionProbeUsage usage = probe != null ? ReflectionProbeUsage.Simple : otherwise;
            if (r.reflectionProbeUsage == usage && r.probeAnchor == probe) return false;
            if (!write) return true;
            r.reflectionProbeUsage = usage;
            r.probeAnchor = probe;
            EditorUtility.SetDirty(r);
            return true;
        }

        // world/reflection_anchors
        public static string Anchors(JObject p)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return MCPEnvelope.Error("Not in play mode", McpReason.InvalidParams, false);
            string holderPath = p["holder"]?.ToString();
            if (string.IsNullOrEmpty(holderPath)) return MCPEnvelope.Error("holder is required: the hierarchy path of the object the probes lie under", McpReason.InvalidParams, false);
            Transform holder = Holder(holderPath, false);
            if (holder == null) return MCPEnvelope.Error("No object " + holderPath + " (world/reflection_probes_setup makes it)", McpReason.NotFound, false);
            bool write = p["write"]?.Value<bool>() ?? true;
            int list = Mathf.Clamp(p["list"]?.Value<int>() ?? 30, 0, 5000);
            var probes = new Dictionary<string, Transform>();
            foreach (Transform t in holder) probes[t.name] = t;

            var changed = new JArray();
            var lost = new JArray();
            int changes = 0, named = 0, withProbe = 0, without = 0;
            void Note(MeshRenderer r, Transform probe)
            {
                changes++;
                if (changed.Count < list) changed.Add(new JObject { ["renderer"] = WorldSolids.PathOf(r.transform), ["probe"] = probe != null ? probe.name : null });
            }

            foreach (JToken t in p["set"] as JArray ?? new JArray())
            {
                string path = t["renderer"]?.ToString(), probeName = t["probe"]?.Type == JTokenType.Null ? null : t["probe"]?.ToString();
                GameObject go = MCPValueConverter.FindSceneObject(path);
                MeshRenderer r = go != null ? go.GetComponent<MeshRenderer>() : null;
                if (r == null) { lost.Add("no mesh renderer at " + path); continue; }
                Transform probe = null;
                if (!string.IsNullOrEmpty(probeName) && !probes.TryGetValue(probeName, out probe)) { lost.Add("no probe " + probeName + " for " + path); continue; }
                ReflectionProbeUsage otherwise = string.Equals(t["otherwise"]?.ToString(), "BlendProbes", StringComparison.OrdinalIgnoreCase) ? ReflectionProbeUsage.BlendProbes : ReflectionProbeUsage.Off;
                named++;
                if (Mirror(r, probe, otherwise, write)) Note(r, probe);
            }

            JToken byBox = p["byBox"];
            if (byBox != null)
            {
                float margin = byBox["margin"]?.Value<float>() ?? 0.5f;
                var rooms = new List<(Transform probe, Bounds box)>();
                foreach (JToken name in byBox["rooms"] as JArray ?? new JArray())
                {
                    if (!probes.TryGetValue(name.ToString(), out Transform probe)) { lost.Add("no probe " + name + " among the rooms"); continue; }
                    var rp = probe.GetComponent<ReflectionProbe>();
                    if (rp == null) { lost.Add(name + " has no ReflectionProbe"); continue; }
                    rooms.Add((probe, new Bounds(probe.position + rp.center, rp.size + Vector3.one * (2f * margin))));
                }
                foreach (JToken under in byBox["under"] as JArray ?? new JArray())
                {
                    GameObject go = MCPValueConverter.FindSceneObject(under.ToString());
                    if (go == null) continue;
                    foreach (MeshRenderer r in go.GetComponentsInChildren<MeshRenderer>(true))
                    {
                        Transform probe = null;
                        foreach (var room in rooms)
                            if (room.box.Contains(r.bounds.min) && room.box.Contains(r.bounds.max)) { probe = room.probe; break; }
                        if (probe != null) withProbe++; else without++;
                        if (Mirror(r, probe, ReflectionProbeUsage.Off, write)) Note(r, probe);
                    }
                }
            }
            if (write && changes > 0) EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
            return MCPJson.Ok(new JObject
            {
                ["written"] = write && changes > 0,
                ["identical"] = changes == 0,
                ["changes"] = changes,
                ["named"] = named,
                ["inARoom"] = withProbe,
                ["inNoRoom"] = without,
                ["notFound"] = lost,
                ["changed"] = changed,
            });
        }
    }
}
