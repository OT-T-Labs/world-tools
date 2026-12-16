using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json.Linq;
using OTTLabs.Editor.MCP;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace OTTLabs.Editor.World
{
    /// <summary>
    /// What a view costs to draw in the editor, relative: a camera with the main camera's settings renders a pose into
    /// a target, a warm-up first, then batches of renders, each closed by a one-pixel read back that waits for the
    /// graphics card. CPU culling and draw submission are in the number, the editor's own frame is not: compare A
    /// against B in one sitting. Beside it a census of what a view has in its frustum, and a trial of LOD distances.
    /// </summary>
    internal static class WorldFrameCost
    {
        private static Camera MainCamera()
        {
            if (Camera.main != null) return Camera.main;
            return Object.FindObjectsByType<Camera>(FindObjectsInactive.Exclude, FindObjectsSortMode.InstanceID).FirstOrDefault();
        }

        // world/frame_time
        public static string Time(Vector3 at, float yaw, float pitch, float fov, int width, int height, int frames, string[] only, string[] hide)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return MCPEnvelope.Error("The editor is in play mode", McpReason.InvalidParams, false);
            Camera main = MainCamera();
            if (main == null) return MCPEnvelope.Error("No camera in the scene to take the settings from", McpReason.NotFound, false);
            int layer = -1;
            if (only.Length > 0)
            {
                layer = WorldExposure.FreeLayer();
                if (layer < 0) return MCPEnvelope.Error("No free layer to draw a group alone on: layers 23 to 31 are all named or in use", McpReason.InvalidParams, false);
            }
            var go = new GameObject("_frame_time") { hideFlags = HideFlags.HideAndDontSave };
            var moved = new List<(GameObject go, int layer)>();
            var hidden = new List<GameObject>();
            RenderTexture rt = null;
            Texture2D px = null;
            try
            {
                var cam = go.AddComponent<Camera>();
                cam.CopyFrom(main);
                cam.enabled = false;
                cam.transform.SetPositionAndRotation(at, Quaternion.Euler(pitch, yaw, 0f));
                cam.fieldOfView = fov;
                cam.nearClipPlane = 0.05f;
                cam.useOcclusionCulling = true;
                foreach (string path in only)
                {
                    GameObject root = GameObject.Find(path);
                    if (root == null) return MCPEnvelope.Error("No active object at " + path, McpReason.NotFound, false);
                    foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
                    {
                        moved.Add((r.gameObject, r.gameObject.layer));
                        r.gameObject.layer = layer;
                    }
                }
                if (only.Length > 0) cam.cullingMask = 1 << layer;
                foreach (string path in hide)
                {
                    GameObject h = GameObject.Find(path);
                    if (h == null) return MCPEnvelope.Error("No active object at " + path, McpReason.NotFound, false);
                    h.SetActive(false);
                    hidden.Add(h);
                }
                rt = new RenderTexture(width, height, 24, RenderTextureFormat.DefaultHDR) { antiAliasing = 4 };
                rt.Create();
                cam.targetTexture = rt;
                px = new Texture2D(1, 1, TextureFormat.RGBAHalf, false);
                void Sync()
                {
                    RenderTexture was = RenderTexture.active;
                    RenderTexture.active = rt;
                    px.ReadPixels(new Rect(0, 0, 1, 1), 0, 0, false);
                    RenderTexture.active = was;
                }
                for (int i = 0; i < 3; i++) cam.Render();
                Sync();
                int batches = 5, per = Mathf.Max(1, frames / batches);
                var ms = new List<double>();
                var sw = new Stopwatch();
                for (int b = 0; b < batches; b++)
                {
                    sw.Restart();
                    for (int i = 0; i < per; i++) cam.Render();
                    Sync();
                    sw.Stop();
                    ms.Add(sw.Elapsed.TotalMilliseconds / per);
                }
                ms.Sort();
                return MCPJson.Ok(new JObject
                {
                    ["milliseconds"] = Math.Round(ms[ms.Count / 2], 3),
                    ["least"] = Math.Round(ms[0], 3),
                    ["most"] = Math.Round(ms[ms.Count - 1], 3),
                    ["batches"] = batches,
                    ["framesABatch"] = per,
                    ["width"] = width,
                    ["height"] = height,
                    ["onlyRenderers"] = moved.Count,
                    ["hidden"] = hidden.Count,
                    ["settingsOf"] = WorldSolids.PathOf(main.transform),
                });
            }
            finally
            {
                foreach (var (g, was) in moved) if (g != null) g.layer = was;
                foreach (GameObject h in hidden) if (h != null) h.SetActive(true);
                if (rt != null) { rt.Release(); Object.DestroyImmediate(rt); }
                if (px != null) Object.DestroyImmediate(px);
                Object.DestroyImmediate(go);
            }
        }

        // world/frame_census
        public static string Census(Vector3 eye, float yaw, float pitch, float fov, float aspect, float small, string[] deeperUnder)
        {
            var go = new GameObject("_frame_census") { hideFlags = HideFlags.HideAndDontSave };
            try
            {
                var cam = go.AddComponent<Camera>();
                cam.enabled = false;
                cam.transform.SetPositionAndRotation(eye, Quaternion.Euler(pitch, yaw, 0f));
                cam.fieldOfView = fov;
                cam.aspect = aspect;
                cam.nearClipPlane = 0.05f;
                cam.farClipPlane = Camera.main != null ? Camera.main.farClipPlane : 2000f;
                Plane[] planes = GeometryUtility.CalculateFrustumPlanes(cam);
                float tanHalf = Mathf.Tan(fov * 0.5f * Mathf.Deg2Rad), bias = QualitySettings.lodBias;
                // [0] free in the frustum, [1] free and small, [2] of a LOD group and shown, [3] of a LOD group and not shown
                var rows = new SortedDictionary<string, int[]>(StringComparer.Ordinal);
                var inGroup = new HashSet<Renderer>();
                var shownByGroup = new Dictionary<Renderer, bool>();
                foreach (LODGroup lg in Object.FindObjectsByType<LODGroup>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
                {
                    if (!lg.enabled) continue;
                    LOD[] lods = lg.GetLODs();
                    float scale = Mathf.Max(lg.transform.lossyScale.x, Mathf.Max(lg.transform.lossyScale.y, lg.transform.lossyScale.z));
                    float dist = Vector3.Distance(eye, lg.transform.TransformPoint(lg.localReferencePoint));
                    float rel = lg.size * scale / (2f * Mathf.Max(dist, 0.01f) * tanHalf) * bias;
                    int level = -1;
                    for (int i = 0; i < lods.Length; i++) if (rel >= lods[i].screenRelativeTransitionHeight) { level = i; break; }
                    for (int i = 0; i < lods.Length; i++)
                        foreach (Renderer r in lods[i].renderers)
                        {
                            if (r == null) continue;
                            inGroup.Add(r);
                            shownByGroup[r] = i == level;
                        }
                }
                foreach (Renderer r in Object.FindObjectsByType<Renderer>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
                {
                    if (!r.enabled || r.forceRenderingOff || !(r is MeshRenderer || r is SkinnedMeshRenderer)) continue;
                    if ((cam.cullingMask & (1 << r.gameObject.layer)) == 0) continue;
                    if (!GeometryUtility.TestPlanesAABB(planes, r.bounds)) continue;
                    var parts = new List<string>();
                    for (Transform t = r.transform; t != null; t = t.parent) parts.Add(t.name);
                    parts.Reverse();
                    // a group is the first two names of a path; one more under the paths that hold groups of their own
                    int depth = 2;
                    foreach (string under in deeperUnder)
                    {
                        string[] head = under.Split('/');
                        if (parts.Count > head.Length + 1 && head.Select((h, i) => parts[i] == h).All(x => x)) depth = Math.Max(depth, head.Length + 1);
                    }
                    string key = parts.Count > depth ? string.Join("/", parts.Take(depth)) : parts.Count > 2 ? string.Join("/", parts.Take(2)) : parts[0];
                    if (!rows.TryGetValue(key, out int[] row)) rows[key] = row = new int[4];
                    if (inGroup.Contains(r)) { row[shownByGroup[r] ? 2 : 3]++; continue; }
                    row[0]++;
                    Bounds b = r.bounds;
                    float d = Mathf.Max(Vector3.Distance(eye, b.ClosestPoint(eye)), 0.01f);
                    if (Mathf.Max(b.size.x, Mathf.Max(b.size.y, b.size.z)) / (2f * d * tanHalf) < small) row[1]++;
                }
                var list = new JArray();
                int free = 0, freeSmall = 0, shown = 0, notShown = 0;
                foreach (var kv in rows.OrderByDescending(k => k.Value[0] + k.Value[2]).ThenBy(k => k.Key, StringComparer.Ordinal))
                {
                    list.Add(new JObject { ["group"] = kv.Key, ["free"] = kv.Value[0], ["freeAndSmall"] = kv.Value[1], ["lodShown"] = kv.Value[2], ["lodNotShown"] = kv.Value[3] });
                    free += kv.Value[0]; freeSmall += kv.Value[1]; shown += kv.Value[2]; notShown += kv.Value[3];
                }
                return MCPJson.Ok(new JObject
                {
                    ["lodBias"] = bias, ["small"] = small, ["free"] = free, ["freeAndSmall"] = freeSmall, ["lodShown"] = shown, ["lodNotShown"] = notShown, ["groups"] = list,
                });
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        // ------------------------------------------------------------------ a trial of LOD distances, in play mode

        // What a group had before the first trial. Setting a group's levels makes Unity measure the group anew, and its
        // size decides when its levels change: the size and the reference point are kept and put back with every change.
        private sealed class Own
        {
            public LOD[] lods;
            public float size;
            public Vector3 reference;
        }

        private static readonly Dictionary<LODGroup, Own> OwnLods = new Dictionary<LODGroup, Own>();

        private static void Put(LODGroup lg, LOD[] lods, Own own)
        {
            lg.SetLODs(lods);
            lg.size = own.size;
            lg.localReferencePoint = own.reference;
        }

        private static string Hash(out int groups)
        {
            var sb = new StringBuilder();
            groups = 0;
            foreach (LODGroup lg in Object.FindObjectsByType<LODGroup>(FindObjectsInactive.Include, FindObjectsSortMode.InstanceID))
            {
                groups++;
                sb.Append(WorldSolids.PathOf(lg.transform)).Append(':');
                foreach (LOD l in lg.GetLODs()) sb.Append(l.screenRelativeTransitionHeight.ToString("R", System.Globalization.CultureInfo.InvariantCulture)).Append(',');
                sb.Append(';');
            }
            using (var md5 = MD5.Create())
                return string.Concat(md5.ComputeHash(Encoding.UTF8.GetBytes(sb.ToString())).Select(b => b.ToString("x2")));
        }

        // world/frame_lods
        public static string Lods(bool set, bool reset, float small, float medium, float large, float lod1, float lod2, float smallUnder, float mediumUnder, int list, int offset)
        {
            if (!set && !reset)
            {
                string now = Hash(out int count);
                var report = new JObject { ["groups"] = count, ["changed"] = 0, ["hash"] = now };
                if (list > 0)
                {
                    var rows = new JArray();
                    foreach (LODGroup lg in Object.FindObjectsByType<LODGroup>(FindObjectsInactive.Include, FindObjectsSortMode.InstanceID).Skip(offset).Take(list))
                    {
                        float scale = Mathf.Max(lg.transform.lossyScale.x, Mathf.Max(lg.transform.lossyScale.y, lg.transform.lossyScale.z));
                        rows.Add(new JObject
                        {
                            ["path"] = WorldSolids.PathOf(lg.transform), ["metres"] = Math.Round(lg.size * scale, 3),
                            ["heights"] = new JArray(lg.GetLODs().Select(l => Math.Round(l.screenRelativeTransitionHeight, 6))),
                        });
                    }
                    report["list"] = rows;
                }
                return MCPJson.Ok(report);
            }
            if (!EditorApplication.isPlaying) return MCPEnvelope.Error("Play mode only: what a trial changes goes with play mode", McpReason.InvalidParams, false);
            int n = 0;
            foreach (LODGroup lg in Object.FindObjectsByType<LODGroup>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (!OwnLods.TryGetValue(lg, out Own own))
                {
                    if (reset) continue;
                    OwnLods[lg] = own = new Own { lods = lg.GetLODs(), size = lg.size, reference = lg.localReferencePoint };
                }
                if (reset) { Put(lg, own.lods, own); n++; continue; }
                if (own.lods.Length < 2) continue;
                LOD[] lods = own.lods.Select(l => new LOD(l.screenRelativeTransitionHeight, l.renderers)).ToArray();
                float scale = Mathf.Max(lg.transform.lossyScale.x, Mathf.Max(lg.transform.lossyScale.y, lg.transform.lossyScale.z));
                float size = own.size * scale;
                float cull = size < smallUnder ? small : size < mediumUnder ? medium : large;
                if (lod1 > 0f) lods[0].screenRelativeTransitionHeight = lod1;
                if (lod2 > 0f && lods.Length > 2) lods[1].screenRelativeTransitionHeight = lod2;
                if (cull >= 0f) lods[lods.Length - 1].screenRelativeTransitionHeight = cull;
                for (int i = lods.Length - 2; i >= 0; i--)
                    lods[i].screenRelativeTransitionHeight = Mathf.Max(lods[i].screenRelativeTransitionHeight, lods[i + 1].screenRelativeTransitionHeight + 1e-4f);
                Put(lg, lods, own);
                n++;
            }
            if (reset) OwnLods.Clear();
            string hash = Hash(out int groups);
            return MCPJson.Ok(new JObject { ["groups"] = groups, ["changed"] = n, ["hash"] = hash, ["reset"] = reset });
        }
    }
}
