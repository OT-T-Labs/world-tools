using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using OTTLabs.Editor.MCP;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace OTTLabs.Editor.World
{
    /// <summary>
    /// Rays against the occluders, back faces hit: whether an eye stands inside solid architecture, and which occluders
    /// stand between an eye and what it should see. The occluders are mesh colliders in a preview physics scene; the
    /// edited scene is not changed.
    /// </summary>
    internal static class WorldOcclusionProbe
    {
        private sealed class Occluder
        {
            public string path;
            public Vector3[] vertices;
            public int[] triangles;
            public Matrix4x4 toWorld;
        }

        private static Scene Colliders(Dictionary<int, Occluder> owner)
        {
            Scene scene = EditorSceneManager.NewPreviewScene();
            foreach (Renderer r in WorldOcclusion.Renderers())
            {
                if (!r.enabled || !r.gameObject.activeInHierarchy) continue;
                if ((GameObjectUtility.GetStaticEditorFlags(r.gameObject) & StaticEditorFlags.OccluderStatic) == 0) continue;
                MeshFilter filter = r.GetComponent<MeshFilter>();
                Mesh mesh = filter != null ? filter.sharedMesh : null;
                if (mesh == null) continue;
                var go = new GameObject(r.name) { hideFlags = HideFlags.HideAndDontSave };
                SceneManager.MoveGameObjectToScene(go, scene);
                go.transform.SetPositionAndRotation(r.transform.position, r.transform.rotation);
                go.transform.localScale = r.transform.lossyScale;
                var mc = go.AddComponent<MeshCollider>();
                mc.sharedMesh = mesh;
                owner[mc.GetInstanceID()] = new Occluder
                {
                    path = WorldSolids.PathOf(r.transform), vertices = mesh.vertices, triangles = mesh.triangles, toWorld = r.transform.localToWorldMatrix,
                };
            }
            Physics.SyncTransforms();
            return scene;
        }

        private static bool BackFace(Occluder o, RaycastHit hit, Vector3 dir)
        {
            int t = hit.triangleIndex * 3;
            Vector3 a = o.toWorld.MultiplyPoint3x4(o.vertices[o.triangles[t]]);
            Vector3 n = Vector3.Cross(o.toWorld.MultiplyPoint3x4(o.vertices[o.triangles[t + 1]]) - a, o.toWorld.MultiplyPoint3x4(o.vertices[o.triangles[t + 2]]) - a);
            return Vector3.Dot(n, dir) > 0f;
        }

        private const float SameDistance = 0.001f;

        // What a ray meets first, and whether that is a back face. Where two occluders meet in one edge or one plane a
        // ray meets a face of each at the same distance, and which of them the physics engine names first is its own
        // order: a back face is first only when no front face lies as near.
        private static bool First(PhysicsScene ps, Dictionary<int, Occluder> owner, RaycastHit[] buffer, Vector3 from, Vector3 dir, float reach,
            out RaycastHit first, out Occluder occluder, out bool back)
        {
            first = default;
            occluder = null;
            back = false;
            int n = ps.Raycast(from, dir, buffer, reach, ~0, QueryTriggerInteraction.Ignore);
            if (n == 0) return false;
            float nearest = float.MaxValue;
            for (int i = 0; i < n; i++) nearest = Mathf.Min(nearest, buffer[i].distance);
            bool found = false;
            for (int i = 0; i < n; i++)
            {
                if (buffer[i].distance > nearest + SameDistance) continue;
                Occluder o = owner[buffer[i].collider.GetInstanceID()];
                bool isBack = BackFace(o, buffer[i], dir);
                // a front face wins; among equals the nearer one, then the one whose path comes first
                bool better;
                if (!found) better = true;
                else if (isBack != back) better = !isBack;
                else if (buffer[i].distance != first.distance) better = buffer[i].distance < first.distance;
                else better = string.CompareOrdinal(o.path, occluder.path) < 0;
                if (!better) continue;
                first = buffer[i];
                occluder = o;
                back = isBack;
                found = true;
            }
            return true;
        }

        // A mesh's edges with one face only, its vertices welded at a tenth of a millimetre.
        private static int OpenEdges(Occluder o)
        {
            var weld = o.vertices.Select(v => (Mathf.RoundToInt(v.x * 1e4f), Mathf.RoundToInt(v.y * 1e4f), Mathf.RoundToInt(v.z * 1e4f))).ToArray();
            var edges = new Dictionary<((int, int, int), (int, int, int)), int>();
            for (int i = 0; i < o.triangles.Length; i += 3)
                for (int k = 0; k < 3; k++)
                {
                    var a = weld[o.triangles[i + k]];
                    var b = weld[o.triangles[i + (k + 1) % 3]];
                    var key = a.CompareTo(b) < 0 ? (a, b) : (b, a);
                    edges[key] = edges.TryGetValue(key, out int c) ? c + 1 : 1;
                }
            return edges.Count(e => e.Value == 1);
        }

        private static bool Eyes(JToken token, out List<Vector3> eyes)
        {
            eyes = new List<Vector3>();
            if (!(token is JArray a)) return false;
            try
            {
                if (a.Count > 0 && a[0] is JArray)
                {
                    foreach (JToken t in a)
                    {
                        if (!OTTLabsMCPSceneUtil.TryVec3(t, out Vector3 v)) return false;
                        eyes.Add(v);
                    }
                    return true;
                }
                if (a.Count % 3 != 0) return false;
                for (int i = 0; i < a.Count; i += 3) eyes.Add(new Vector3(a[i].Value<float>(), a[i + 1].Value<float>(), a[i + 2].Value<float>()));
                return true;
            }
            catch { return false; }
        }

        // world/occlusion_inside
        public static string Inside(JObject p, float limit)
        {
            if (!Eyes(p["eyes"], out List<Vector3> eyes))
                return MCPEnvelope.Error("eyes: positions as [[x, y, z], ...] or as one flat list of numbers", McpReason.InvalidParams, false);
            var dirs = new List<Vector3>();
            for (int x = -1; x <= 1; x++)
                for (int y = -1; y <= 1; y++)
                    for (int z = -1; z <= 1; z++)
                        if (x != 0 || y != 0 || z != 0) dirs.Add(new Vector3(x, y, z).normalized);

            var owner = new Dictionary<int, Occluder>();
            var shares = new JArray();
            int inside = 0, nothing = 0;
            bool hitBack = Physics.queriesHitBackfaces;
            Scene scene = Colliders(owner);
            try
            {
                Physics.queriesHitBackfaces = true;
                PhysicsScene ps = scene.GetPhysicsScene();
                var buffer = new RaycastHit[owner.Count + 1];
                foreach (Vector3 eye in eyes)
                {
                    int hits = 0, back = 0;
                    foreach (Vector3 d in dirs)
                    {
                        if (!First(ps, owner, buffer, eye, d, 200f, out _, out _, out bool isBack)) continue;
                        hits++;
                        if (isBack) back++;
                    }
                    float share = hits == 0 ? -1f : (float)back / hits;
                    if (hits == 0) nothing++;
                    if (share > limit) inside++;
                    shares.Add(Math.Round(share, 4));
                }
            }
            finally
            {
                Physics.queriesHitBackfaces = hitBack;
                EditorSceneManager.ClosePreviewScene(scene);
            }
            return MCPJson.Ok(new JObject
            {
                ["eyes"] = eyes.Count, ["limit"] = limit, ["inside"] = inside, ["sawNothing"] = nothing, ["occluders"] = owner.Count, ["shares"] = shares,
            });
        }

        // world/occlusion_blockers
        public static string Blockers(JObject p)
        {
            if (!OTTLabsMCPSceneUtil.TryVec3(p["eye"], out Vector3 eye)) return MCPEnvelope.Error("eye: [x, y, z]", McpReason.InvalidParams, false);
            if (!OTTLabsMCPSceneUtil.TryBox(p["box"], out Bounds box, out string boxError)) return MCPEnvelope.Error("box: " + boxError, McpReason.InvalidParams, false);
            int perRenderer = Mathf.Clamp(p["rays"]?.Value<int>() ?? 64, 1, 4096);
            int examples = Mathf.Clamp(p["examples"]?.Value<int>() ?? 10, 0, 100);

            var owner = new Dictionary<int, Occluder>();
            var stats = new Dictionary<string, int[]>();      // [0] a back face first, [1] a front face first
            var behind = new Dictionary<string, List<JObject>>();
            int rays = 0, clear = 0;
            bool hitBack = Physics.queriesHitBackfaces;
            Scene scene = Colliders(owner);
            try
            {
                Physics.queriesHitBackfaces = true;
                PhysicsScene ps = scene.GetPhysicsScene();
                var buffer = new RaycastHit[owner.Count + 1];
                foreach (Renderer r in WorldOcclusion.Renderers())
                {
                    if (!r.enabled || !r.gameObject.activeInHierarchy || !box.Intersects(r.bounds)) continue;
                    if ((GameObjectUtility.GetStaticEditorFlags(r.gameObject) & StaticEditorFlags.OccluderStatic) != 0) continue;
                    MeshFilter filter = r.GetComponent<MeshFilter>();
                    Mesh mesh = filter != null ? filter.sharedMesh : null;
                    if (mesh == null) continue;
                    Vector3[] vs = mesh.vertices;
                    int step = Math.Max(1, vs.Length / perRenderer);
                    string seen = WorldSolids.PathOf(r.transform);
                    for (int i = 0; i < vs.Length; i += step)
                    {
                        Vector3 v = r.transform.TransformPoint(vs[i]);
                        if (!box.Contains(v)) continue;
                        Vector3 d = v - eye;
                        float len = d.magnitude;
                        if (len < 0.1f) continue;
                        d /= len;
                        rays++;
                        if (!First(ps, owner, buffer, eye, d, len - 0.03f, out RaycastHit hit, out Occluder o, out bool back)) { clear++; continue; }
                        if (!stats.TryGetValue(o.path, out int[] s)) stats[o.path] = s = new int[2];
                        s[back ? 0 : 1]++;
                        if (!behind.TryGetValue(o.path, out List<JObject> l)) behind[o.path] = l = new List<JObject>();
                        string face = back ? "back" : "front";
                        if (l.Count < examples && !l.Any(x => (string)x["face"] == face && (string)x["path"] == seen))
                            l.Add(new JObject { ["face"] = face, ["path"] = seen, ["hit"] = new JArray(Math.Round(hit.point.x, 2), Math.Round(hit.point.y, 2), Math.Round(hit.point.z, 2)), ["triangle"] = hit.triangleIndex });
                    }
                }
            }
            finally
            {
                Physics.queriesHitBackfaces = hitBack;
                EditorSceneManager.ClosePreviewScene(scene);
            }
            var list = new JArray();
            foreach (var kv in stats.OrderByDescending(x => x.Value[0]).ThenByDescending(x => x.Value[1]))
                list.Add(new JObject
                {
                    ["occluder"] = kv.Key, ["backFaceFirst"] = kv.Value[0], ["frontFaceFirst"] = kv.Value[1], ["openEdges"] = OpenEdges(owner.Values.First(o => o.path == kv.Key)),
                    ["behind"] = new JArray(behind[kv.Key]),
                });
            return MCPJson.Ok(new JObject
            {
                ["eye"] = OTTLabsMCPSceneUtil.Vec(eye), ["rays"] = rays, ["clear"] = clear, ["occluders"] = owner.Count, ["blockers"] = list,
            });
        }
    }
}
