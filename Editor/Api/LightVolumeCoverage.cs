using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace OTTLabs.WorldTools
{
    /// <summary>
    /// Where the VRC Light Volumes light a point alone, replayed on the CPU from that package's shader code
    /// (LightVolumes.cginc, LV_LightVolumeSH): a renderer's own light probe sample is read only outside every volume, or
    /// in a volume's soft edge that no second volume covers (LightProbesBlending on; with SharpBounds a lone volume's
    /// edge is the volume's own). Typed, for a world's builders that ask for every renderer they make:
    /// <c>renderer.lightProbeUsage = LightVolumeCoverage.Usage(renderer)</c>. The endpoints
    /// world/light_volumes_coverage and world/light_volumes_probes answer the same over a scene.
    /// VRC Light Volumes is read by name through its serialized values, so this compiles without it; a scene without a
    /// LightVolumeSetup has no volumes, and every renderer then needs its probes.
    /// </summary>
    public static class LightVolumeCoverage
    {
        private sealed class Volume { public Matrix4x4 inv; public Vector3 invEdge; }

        private static List<Volume> _volumes;
        private static double _readAt;

        /// <summary>LightProbesBlending of the set-up: outside every volume, and in a lone volume's soft edge, the light probes are mixed in.</summary>
        public static bool ProbesBlend { get; private set; } = true;

        /// <summary>SharpBounds of the set-up: a lone volume's edge is the volume's own.</summary>
        public static bool SharpBounds { get; private set; }

        /// <summary>The volumes that light the scene, additive ones aside.</summary>
        public static int Count { get { if (_volumes == null) Read(); return _volumes.Count; } }

        /// <summary>
        /// Reads the active scene's light volumes in the order the set-up draws them (by weight; additive ones aside,
        /// they add light on top) and its two switches. Call it at the start of a pass: a volume may have moved.
        /// </summary>
        public static void Read()
        {
            _readAt = EditorApplication.timeSinceStartup;
            _volumes = new List<Volume>();
            ProbesBlend = true;
            SharpBounds = false;
            MonoBehaviour setup = null;
            foreach (var root in SceneManager.GetActiveScene().GetRootGameObjects())
            {
                setup = root.GetComponentsInChildren<MonoBehaviour>(true).FirstOrDefault(m => m != null && m.GetType().Name == "LightVolumeSetup");
                if (setup != null) break;
            }
            if (setup == null) return;
            var so = new SerializedObject(setup);
            ProbesBlend = so.FindProperty("LightProbesBlending")?.boolValue ?? true;
            SharpBounds = so.FindProperty("SharpBounds")?.boolValue ?? false;
            var list = so.FindProperty("LightVolumes");
            var weights = so.FindProperty("LightVolumesWeights");
            var found = new List<(float w, int i, Volume v)>();
            for (int i = 0; list != null && i < list.arraySize; i++)
            {
                var lv = list.GetArrayElementAtIndex(i).objectReferenceValue as MonoBehaviour;
                if (lv == null || !lv.isActiveAndEnabled) continue;
                var lso = new SerializedObject(lv);
                if (lso.FindProperty("Additive")?.boolValue ?? false) continue;
                float smooth = lso.FindProperty("SmoothBlending")?.floatValue ?? 0.25f;
                var tr = lv.transform;
                var scl = tr.lossyScale;
                found.Add((weights != null && i < weights.arraySize ? weights.GetArrayElementAtIndex(i).floatValue : 0f, i, new Volume
                {
                    inv = Matrix4x4.TRS(tr.position, tr.rotation, scl).inverse,
                    invEdge = scl / Mathf.Max(smooth, 0.00001f)
                }));
            }
            _volumes = found.OrderByDescending(f => f.w).ThenBy(f => f.i).Select(f => f.v).ToList();
        }

        /// <summary>The part of the light probe sample in the light at a point: 0 where the volumes light it alone.</summary>
        public static float Share(Vector3 p)
        {
            if (_volumes == null) Read();
            if (_volumes.Count == 0) return 1f;
            Volume a = null, b = null;
            Vector3 la = Vector3.zero;
            foreach (var v in _volumes)
            {
                Vector3 l = v.inv.MultiplyPoint3x4(p);
                if (Mathf.Abs(l.x) > 0.5f || Mathf.Abs(l.y) > 0.5f || Mathf.Abs(l.z) > 0.5f) continue;
                if (a == null) { a = v; la = l; }
                else { b = v; break; }
            }
            if (a == null) return ProbesBlend ? 1f : 0f;
            Vector3 toMin = Vector3.Scale(la + new Vector3(0.5f, 0.5f, 0.5f), a.invEdge);
            Vector3 toMax = Vector3.Scale(new Vector3(0.5f, 0.5f, 0.5f) - la, a.invEdge);
            float mask = Mathf.Clamp01(Mathf.Min(toMin.x, toMax.x)) * Mathf.Clamp01(Mathf.Min(toMin.y, toMax.y)) * Mathf.Clamp01(Mathf.Min(toMin.z, toMax.z));
            if (mask >= 0.9999f || (SharpBounds && b == null)) return 0f;
            return b == null && ProbesBlend ? 1f - mask : 0f;
        }

        /// <summary>The most a box leans on the probe sample: its centre and its corners.</summary>
        public static float Share(Bounds box)
        {
            float s = Share(box.center);
            for (int i = 0; i < 8; i++)
            {
                var c = new Vector3((i & 1) == 0 ? box.min.x : box.max.x, (i & 2) == 0 ? box.min.y : box.max.y, (i & 4) == 0 ? box.min.z : box.max.z);
                s = Mathf.Max(s, Share(c));
            }
            return s;
        }

        /// <summary>The share at a renderer's vertices, up to 400 of them; at its bounds' centre where it has no mesh to read.</summary>
        public static (float mean, float max, int n, bool read) AtVertices(Renderer r)
        {
            var filter = r.GetComponent<MeshFilter>();
            var mesh = filter != null ? filter.sharedMesh : null;
            Vector3[] vs = null;
            if (mesh != null)
                try { vs = mesh.vertices; } catch { vs = null; }
            var pts = new List<Vector3>();
            if (vs != null && vs.Length > 0)
            {
                int step = Math.Max(1, vs.Length / 400);
                for (int i = 0; i < vs.Length; i += step) pts.Add(r.transform.TransformPoint(vs[i]));
            }
            else pts.Add(r.bounds.center);
            float sum = 0f, max = 0f;
            foreach (var p in pts) { float s = Share(p); sum += s; max = Mathf.Max(max, s); }
            return (sum / pts.Count, max, pts.Count, vs != null && vs.Length > 0);
        }

        /// <summary>
        /// The light probe setting a renderer without a lightmap needs: Off where the volumes light every vertex alone,
        /// BlendProbes elsewhere. The volumes are read again when the last read is older than five seconds, so separate
        /// runs of a builder never use stale ones.
        /// </summary>
        public static LightProbeUsage Usage(Renderer r)
        {
            if (_volumes == null || EditorApplication.timeSinceStartup - _readAt > 5.0) Read();
            return AtVertices(r).max <= 0.001f ? LightProbeUsage.Off : LightProbeUsage.BlendProbes;
        }
    }
}
