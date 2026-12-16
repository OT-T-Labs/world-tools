using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json.Linq;
using OTTLabs.Editor.MCP;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace OTTLabs.Editor.World
{
    /// <summary>
    /// What nobody sees. From every spot players can stand at, six square views (a cube round the eye) are rendered in
    /// which every judged thing draws its own number, every other opaque thing draws black and hides what is behind
    /// it, and what is see-through, cut out or moved by its shader hides nothing: in doubt a thing counts as seen. A
    /// thing is a set of renderers, or the faces of one mesh over a footprint. The scene is left as it was.
    /// </summary>
    internal static class WorldSeen
    {
        internal const string IdShader = "Hidden/OTT Labs/Seen ID";
        private const int MostThings = 65535;
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        private static readonly int SeenId = Shader.PropertyToID("_SeenId");
        private static readonly int SeenFromColor = Shader.PropertyToID("_SeenFromColor");

        private sealed class Thing
        {
            public string name;
            public int seenFrom, maxPx, drawn;
            public long totalPx;
            public Vector3 bestSpot;
            public int bestView = -1;
        }

        private sealed class Scope
        {
            public readonly List<Thing> things = new List<Thing>();
            public readonly List<Object> made = new List<Object>();
            public readonly List<Renderer> off = new List<Renderer>();
            public readonly HashSet<Renderer> taken = new HashSet<Renderer>();
            public Material material, partsMaterial;
            public int hidNothing;

            public int Add(string name)
            {
                things.Add(new Thing { name = name });
                return things.Count;
            }

            public void Hide(Renderer r)
            {
                if (!r.enabled) return;
                r.enabled = false;
                off.Add(r);
            }
        }

        // the six views of a spot, in the order they are rendered
        private static readonly string[] ViewNames = { "north", "south", "east", "west", "up", "down" };

        private static Color32 Number(int id) => new Color32((byte)(id & 255), (byte)(id >> 8), 0, 255);

        private static bool Drawn(Renderer r) => r != null && r.enabled && r.gameObject.activeInHierarchy;

        // A copy of a renderer that draws a number: the same mesh at the same place, or the mesh in world space where
        // the renderer's place is no plain position, rotation and scale.
        private static void Copy(Scope scope, MeshRenderer r, int id)
        {
            if (!Drawn(r) || !scope.taken.Add(r)) return;
            MeshFilter filter = r.GetComponent<MeshFilter>();
            Mesh mesh = filter != null ? filter.sharedMesh : null;
            scope.Hide(r);
            if (mesh == null) return;
            var go = new GameObject("Seen ID") { hideFlags = HideFlags.HideAndDontSave };
            scope.made.Add(go);
            Matrix4x4 place = r.transform.localToWorldMatrix;
            Matrix4x4 plain = Matrix4x4.TRS(r.transform.position, r.transform.rotation, r.transform.lossyScale);
            bool same = true;
            for (int i = 0; i < 16 && same; i++) same = Mathf.Abs(place[i] - plain[i]) <= 1e-4f * (1f + Mathf.Abs(place[i]));
            if (same)
            {
                go.transform.SetPositionAndRotation(r.transform.position, r.transform.rotation);
                go.transform.localScale = r.transform.lossyScale;
            }
            else
            {
                Vector3[] v = mesh.vertices;
                for (int i = 0; i < v.Length; i++) v[i] = place.MultiplyPoint3x4(v[i]);
                var world = new Mesh { indexFormat = IndexFormat.UInt32, hideFlags = HideFlags.HideAndDontSave, vertices = v };
                world.subMeshCount = mesh.subMeshCount;
                for (int sm = 0; sm < mesh.subMeshCount; sm++) world.SetTriangles(mesh.GetTriangles(sm), sm);
                world.RecalculateBounds();
                scope.made.Add(world);
                mesh = world;
            }
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var copy = go.AddComponent<MeshRenderer>();
            copy.sharedMaterials = Enumerable.Repeat(scope.material, Mathf.Max(1, mesh.subMeshCount)).ToArray();
            var block = new MaterialPropertyBlock();
            Color32 n = Number(id);
            block.SetVector(SeenId, new Vector4(n.r / 255f, n.g / 255f, 0f, 1f));
            copy.SetPropertyBlock(block);
            copy.shadowCastingMode = ShadowCastingMode.Off;
            scope.things[id - 1].drawn++;
        }

        // The renderers a path stands for: under a LOD group only the nearest level's; the other levels are hidden.
        private static void Take(Scope scope, GameObject root, int id)
        {
            var far = new HashSet<Renderer>();
            foreach (LODGroup group in root.GetComponentsInChildren<LODGroup>(false))
            {
                LOD[] lods = group.GetLODs();
                var near = new HashSet<Renderer>(lods.Length > 0 ? lods[0].renderers.Where(r => r != null) : Enumerable.Empty<Renderer>());
                for (int i = 1; i < lods.Length; i++)
                    foreach (Renderer r in lods[i].renderers)
                        if (r != null && !near.Contains(r)) far.Add(r);
            }
            foreach (Renderer r in root.GetComponentsInChildren<Renderer>(false))
            {
                if (far.Contains(r)) { if (scope.taken.Add(r)) scope.Hide(r); continue; }
                if (r is MeshRenderer mr) Copy(scope, mr, id);
            }
        }

        // Every LOD group under a root is a thing, and every renderer that belongs to none.
        private static string Under(Scope scope, string path)
        {
            GameObject root = MCPValueConverter.FindSceneObject(path);
            if (root == null) return "No object at " + path;
            var grouped = new HashSet<Renderer>();
            foreach (LODGroup group in root.GetComponentsInChildren<LODGroup>(false))
            {
                if (!group.enabled) continue;
                foreach (LOD lod in group.GetLODs())
                    foreach (Renderer r in lod.renderers)
                        if (r != null) grouped.Add(r);
                if (scope.things.Count >= MostThings) return "More than " + MostThings + " things";
                Take(scope, group.gameObject, scope.Add(WorldSolids.PathOf(group.transform)));
            }
            foreach (MeshRenderer r in root.GetComponentsInChildren<MeshRenderer>(false))
            {
                if (grouped.Contains(r) || scope.taken.Contains(r) || !Drawn(r)) continue;
                if (scope.things.Count >= MostThings) return "More than " + MostThings + " things";
                Copy(scope, r, scope.Add(WorldSolids.PathOf(r.transform)));
            }
            return null;
        }

        // A thing's footprint on the ground: a rectangle about its centre, turned about the up axis.
        private struct Footprint
        {
            public Vector2 centre, half;
            public float cos, sin;

            public float Area => 4f * half.x * half.y;

            // The squared distance of a point (x, z) from the footprint; 0 inside.
            public float Outside(Vector2 p)
            {
                float dx = p.x - centre.x, dz = p.y - centre.y;
                float lx = dx * cos - dz * sin, lz = dx * sin + dz * cos;
                float ox = Mathf.Max(Mathf.Abs(lx) - half.x, 0f), oz = Mathf.Max(Mathf.Abs(lz) - half.y, 0f);
                return ox * ox + oz * oz;
            }

            public static bool Read(JToken t, out Footprint f)
            {
                f = default;
                try
                {
                    float yaw = (t["yaw"]?.Value<float>() ?? 0f) * Mathf.Deg2Rad;
                    f.cos = Mathf.Cos(yaw);
                    f.sin = Mathf.Sin(yaw);
                    if (t["rect"] is JArray q && q.Count >= 4)
                    {
                        float x0 = q[0].Value<float>(), z0 = q[1].Value<float>(), x1 = q[2].Value<float>(), z1 = q[3].Value<float>();
                        f.centre = new Vector2((x0 + x1) * 0.5f, (z0 + z1) * 0.5f);
                        f.half = new Vector2(Mathf.Abs(x1 - x0) * 0.5f, Mathf.Abs(z1 - z0) * 0.5f);
                        return true;
                    }
                    if (t["centre"] is JArray c && c.Count >= 2 && t["half"] is JArray h && h.Count >= 2)
                    {
                        f.centre = new Vector2(c[0].Value<float>(), c[1].Value<float>());
                        f.half = new Vector2(Mathf.Abs(h[0].Value<float>()), Mathf.Abs(h[1].Value<float>()));
                        return true;
                    }
                }
                catch { }
                return false;
            }
        }

        // The faces of one mesh as things: a face belongs to the thing whose footprint holds its centre (the smallest
        // one, where several do; the nearest one, where none does). Every face gets corners of its own, so no number
        // blends into a neighbour's across a shared corner.
        private static string Parts(Scope scope, JObject part)
        {
            string path = part["renderer"]?.ToString();
            GameObject go = string.IsNullOrEmpty(path) ? null : MCPValueConverter.FindSceneObject(path);
            MeshRenderer r = go != null ? go.GetComponent<MeshRenderer>() : null;
            MeshFilter filter = go != null ? go.GetComponent<MeshFilter>() : null;
            Mesh mesh = filter != null ? filter.sharedMesh : null;
            if (r == null || mesh == null) return "parts: no mesh renderer at " + path;
            const string form = "{name, rect: [x0, z0, x1, z1]} or {name, centre: [x, z], half: [x, z], yaw}";
            if (!(part["things"] is JArray list) || list.Count == 0) return "parts: things is required, each " + form;
            var rects = new List<Footprint>();
            var ids = new List<int>();
            foreach (JToken t in list)
            {
                if (string.IsNullOrEmpty(t["name"]?.ToString()) || !Footprint.Read(t, out Footprint footprint)) return "parts: a thing is " + form;
                rects.Add(footprint);
                if (scope.things.Count >= MostThings) return "More than " + MostThings + " things";
                ids.Add(scope.Add(t["name"].ToString()));
            }
            var submeshes = new List<int>();
            if (part["submeshes"] is JArray chosen) submeshes.AddRange(chosen.Select(x => x.Value<int>()));
            else if (part["submesh"] != null) submeshes.Add(part["submesh"].Value<int>());
            else submeshes.AddRange(Enumerable.Range(0, mesh.subMeshCount));
            if (submeshes.Any(sm => sm < 0 || sm >= mesh.subMeshCount)) return "parts: " + path + " has " + mesh.subMeshCount + " submeshes";

            float behind = Mathf.Max(0f, part["behind"]?.Value<float>() ?? 0.05f);
            Matrix4x4 place = r.transform.localToWorldMatrix;
            Vector3[] source = mesh.vertices;
            var world = new Vector3[source.Length];
            for (int i = 0; i < source.Length; i++) world[i] = place.MultiplyPoint3x4(source[i]);
            var vertices = new List<Vector3>();
            var colours = new List<Color32>();
            foreach (int sm in submeshes)
            {
                int[] tris = mesh.GetTriangles(sm);
                for (int i = 0; i + 2 < tris.Length; i += 3)
                {
                    Vector3 a = world[tris[i]], b = world[tris[i + 1]], c = world[tris[i + 2]];
                    var centre = new Vector2((a.x + b.x + c.x) / 3f, (a.z + b.z + c.z) / 3f);
                    // a wall stands on its footprint's edge, and on a neighbour's where two touch: the point just
                    // behind the face lies in the building the wall belongs to
                    Vector3 facing = Vector3.Cross(b - a, c - a);
                    var flat = new Vector2(facing.x, facing.z);
                    if (behind > 0f && flat.sqrMagnitude > 1e-12f) centre -= flat.normalized * behind;
                    int best = -1;
                    float bestArea = float.MaxValue, bestOutside = float.MaxValue;
                    for (int k = 0; k < rects.Count; k++)
                    {
                        float outside = rects[k].Outside(centre);
                        float area = rects[k].Area;
                        if (outside < bestOutside || (outside == bestOutside && area < bestArea))
                        {
                            best = k;
                            bestOutside = outside;
                            bestArea = area;
                        }
                    }
                    Color32 n = Number(ids[best]);
                    vertices.Add(a); vertices.Add(b); vertices.Add(c);
                    colours.Add(n); colours.Add(n); colours.Add(n);
                    scope.things[ids[best] - 1].drawn++;
                }
            }
            var idMesh = new Mesh { indexFormat = IndexFormat.UInt32, hideFlags = HideFlags.HideAndDontSave };
            idMesh.SetVertices(vertices);
            idMesh.SetColors(colours);
            idMesh.SetTriangles(Enumerable.Range(0, vertices.Count).ToArray(), 0);
            idMesh.RecalculateBounds();
            scope.made.Add(idMesh);
            var view = new GameObject("Seen ID parts") { hideFlags = HideFlags.HideAndDontSave };
            scope.made.Add(view);
            view.AddComponent<MeshFilter>().sharedMesh = idMesh;
            var copy = view.AddComponent<MeshRenderer>();
            copy.sharedMaterial = scope.partsMaterial;
            copy.shadowCastingMode = ShadowCastingMode.Off;
            // the mesh itself is not drawn: its judged faces are the copy, and what is left of it hides nothing
            if (scope.taken.Add(r)) scope.Hide(r);
            return null;
        }

        private static bool Spots(JObject p, out List<Vector3> spots, out string error)
        {
            spots = new List<Vector3>();
            error = null;
            JToken token = p["spots"];
            if (token == null && !string.IsNullOrEmpty(p["spotsPath"]?.ToString()))
            {
                string file = WorldOcclusion.ProjectFile(p["spotsPath"].ToString());
                if (!File.Exists(file)) { error = "No file " + p["spotsPath"]; return false; }
                try
                {
                    token = MCPJsonText.ParseToken(File.ReadAllText(file));
                    if (token is JObject o) token = o["spots"];
                }
                catch (Exception ex) { error = p["spotsPath"] + " is no JSON: " + ex.Message; return false; }
            }
            if (!(token is JArray a) || a.Count == 0) { error = "spots: positions as [[x, y, z], ...] or one flat list of numbers, here or in the file spotsPath names"; return false; }
            try
            {
                if (a[0] is JArray)
                    foreach (JToken t in a)
                    {
                        if (!OTTLabsMCPSceneUtil.TryVec3(t, out Vector3 v)) { error = "spots: a position is [x, y, z]"; return false; }
                        spots.Add(v);
                    }
                else
                {
                    if (a.Count % 3 != 0) { error = "spots: a flat list holds three numbers a position"; return false; }
                    for (int i = 0; i < a.Count; i += 3) spots.Add(new Vector3(a[i].Value<float>(), a[i + 1].Value<float>(), a[i + 2].Value<float>()));
                }
            }
            catch (Exception ex) { error = "spots: " + ex.Message; return false; }
            return true;
        }

        private static Color32 Tint(int id)
        {
            unchecked
            {
                uint h = (uint)id * 2654435761u;
                return new Color32((byte)(80 + (h & 127)), (byte)(80 + ((h >> 8) & 127)), (byte)(80 + ((h >> 16) & 127)), 255);
            }
        }

        // world/seen_scan
        public static string Scan(JObject p)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return MCPEnvelope.Error("Not in play mode", McpReason.InvalidParams, false);
            Shader shader = Shader.Find(IdShader);
            if (shader == null) return MCPEnvelope.Error("The shader " + IdShader + " is not there", McpReason.NotFound, false);
            if (!Spots(p, out List<Vector3> spots, out string spotsError)) return MCPEnvelope.Error(spotsError, McpReason.InvalidParams, false);
            int size = Mathf.Clamp(p["size"]?.Value<int>() ?? 256, 16, 2048);
            int fewBelow = Mathf.Max(1, p["fewBelow"]?.Value<int>() ?? 4);
            int list = Mathf.Clamp(p["list"]?.Value<int>() ?? 50, 0, MostThings);
            float far = Mathf.Max(10f, p["far"]?.Value<float>() ?? 6000f);
            string picture = p["picture"]?.ToString();
            string report = p["report"]?.ToString();

            var scope = new Scope
            {
                material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave },
                partsMaterial = new Material(shader) { hideFlags = HideFlags.HideAndDontSave },
            };
            scope.partsMaterial.SetFloat(SeenFromColor, 1f);
            scope.made.Add(scope.material);
            scope.made.Add(scope.partsMaterial);
            RenderTexture rt = null;
            Texture2D tex = null, strip = null;
            GameObject camGo = null;
            RenderTexture before = RenderTexture.active;
            DateTime start = DateTime.UtcNow;
            int scanned = 0;
            try
            {
                // what is judged
                foreach (JObject thing in (p["things"] as JArray ?? new JArray()).OfType<JObject>())
                {
                    string name = thing["name"]?.ToString();
                    if (string.IsNullOrEmpty(name) || !(thing["paths"] is JArray paths) || paths.Count == 0)
                        return MCPEnvelope.Error("things: a thing is {name, paths: [...]}", McpReason.InvalidParams, false);
                    if (scope.things.Count >= MostThings) return MCPEnvelope.Error("More than " + MostThings + " things", McpReason.InvalidParams, false);
                    int id = scope.Add(name);
                    foreach (JToken path in paths)
                    {
                        GameObject go = MCPValueConverter.FindSceneObject(path.ToString());
                        if (go == null) return MCPEnvelope.Error("No object at " + path, McpReason.NotFound, false);
                        Take(scope, go, id);
                    }
                }
                foreach (JToken root in p["under"] as JArray ?? new JArray())
                {
                    string fault = Under(scope, root.ToString());
                    if (fault != null) return MCPEnvelope.Error(fault, McpReason.InvalidParams, false);
                }
                foreach (JObject part in (p["parts"] as JArray ?? new JArray()).OfType<JObject>())
                {
                    string fault = Parts(scope, part);
                    if (fault != null) return MCPEnvelope.Error(fault, McpReason.InvalidParams, false);
                }
                if (scope.things.Count == 0)
                    return MCPEnvelope.Error("Nothing to judge: give things[{name, paths}], under[paths] or parts[{renderer, things[{name, rect}]}]", McpReason.InvalidParams, false);

                // what hides nothing
                var nothing = new List<GameObject>();
                foreach (JToken path in p["hidesNothing"] as JArray ?? new JArray())
                {
                    GameObject go = MCPValueConverter.FindSceneObject(path.ToString());
                    if (go == null) return MCPEnvelope.Error("No object at " + path, McpReason.NotFound, false);
                    nothing.Add(go);
                }
                string[] moving = (p["movingShaders"] as JArray ?? new JArray()).Select(t => t.ToString()).Where(t => t.Length > 0).ToArray();
                var copies = new HashSet<GameObject>(scope.made.OfType<GameObject>());
                foreach (Renderer r in Object.FindObjectsByType<Renderer>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
                {
                    if (!r.enabled || copies.Contains(r.gameObject) || scope.taken.Contains(r)) continue;
                    bool under = nothing.Any(g => r.transform.IsChildOf(g.transform));
                    bool moved = moving.Length > 0 && r.sharedMaterials.Any(m => m != null && m.shader != null && moving.Any(w => m.shader.name.Contains(w)));
                    if (!under && !moved) continue;
                    scope.Hide(r);
                    scope.hidNothing++;
                }

                camGo = new GameObject("Seen ID camera") { hideFlags = HideFlags.HideAndDontSave };
                var cam = camGo.AddComponent<Camera>();
                cam.enabled = false;
                cam.fieldOfView = 90f;
                cam.aspect = 1f;
                cam.nearClipPlane = 0.05f;
                cam.farClipPlane = far;
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = new Color(0f, 0f, 0f, 0f);
                cam.allowMSAA = false;
                cam.allowHDR = false;
                cam.useOcclusionCulling = false;
                rt = new RenderTexture(size, size, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear) { antiAliasing = 1 };
                cam.targetTexture = rt;
                tex = new Texture2D(size, size, TextureFormat.RGBA32, false, true);
                if (!string.IsNullOrEmpty(picture)) strip = new Texture2D(size * 6, size, TextureFormat.RGBA32, false, true);
                var faces = new[]
                {
                    Quaternion.LookRotation(Vector3.forward), Quaternion.LookRotation(Vector3.back), Quaternion.LookRotation(Vector3.right),
                    Quaternion.LookRotation(Vector3.left), Quaternion.LookRotation(Vector3.up, Vector3.back), Quaternion.LookRotation(Vector3.down, Vector3.forward),
                };
                var count = new Dictionary<int, int>();
                var here = new HashSet<int>();
                int spotAt = 0;
                foreach (Vector3 spot in spots)
                {
                    WorldProgress.Report("spot " + ++spotAt + " of " + spots.Count + ", six views each", (float)spotAt / spots.Count);
                    here.Clear();
                    for (int face = 0; face < faces.Length; face++)
                    {
                        camGo.transform.SetPositionAndRotation(spot, faces[face]);
                        cam.RenderWithShader(shader, "RenderType");
                        RenderTexture.active = rt;
                        tex.ReadPixels(new Rect(0, 0, size, size), 0, 0, false);
                        Color32[] px = tex.GetPixels32();
                        count.Clear();
                        foreach (Color32 c in px)
                        {
                            int id = c.r | (c.g << 8);
                            if (id == 0) continue;
                            count[id] = count.TryGetValue(id, out int k) ? k + 1 : 1;
                        }
                        if (strip != null && scanned == 0)
                        {
                            var tinted = new Color32[px.Length];
                            for (int i = 0; i < px.Length; i++)
                                tinted[i] = px[i].a == 0 ? new Color32(60, 60, 60, 255) : (px[i].r | px[i].g) == 0 ? new Color32(0, 0, 0, 255) : Tint(px[i].r | (px[i].g << 8));
                            strip.SetPixels32(face * size, 0, size, size, tinted);
                        }
                        foreach (var kv in count)
                        {
                            if (kv.Key > scope.things.Count) continue;
                            Thing t = scope.things[kv.Key - 1];
                            here.Add(kv.Key);
                            if (kv.Value > t.maxPx)
                            {
                                t.maxPx = kv.Value;
                                t.bestSpot = spot;
                                t.bestView = face;
                            }
                            t.totalPx += kv.Value;
                        }
                    }
                    foreach (int id in here) scope.things[id - 1].seenFrom++;
                    scanned++;
                }
                if (strip != null)
                {
                    string file = WorldOcclusion.ProjectFile(picture);
                    Directory.CreateDirectory(Path.GetDirectoryName(file));
                    File.WriteAllBytes(file, strip.EncodeToPNG());
                }
            }
            finally
            {
                RenderTexture.active = before;
                foreach (Renderer r in scope.off) if (r != null) r.enabled = true;
                if (camGo != null) Object.DestroyImmediate(camGo);
                foreach (Object o in scope.made.OfType<GameObject>().ToList()) Object.DestroyImmediate(o);
                foreach (Object o in scope.made) if (o != null) Object.DestroyImmediate(o);
                if (tex != null) Object.DestroyImmediate(tex);
                if (strip != null) Object.DestroyImmediate(strip);
                if (rt != null) { rt.Release(); Object.DestroyImmediate(rt); }
            }

            double seconds = (DateTime.UtcNow - start).TotalSeconds;
            List<Thing> never = scope.things.Where(t => t.seenFrom == 0).ToList();
            List<Thing> few = scope.things.Where(t => t.seenFrom > 0 && t.maxPx < fewBelow).ToList();
            if (!string.IsNullOrEmpty(report))
            {
                var sb = new StringBuilder();
                sb.Append("{\n \"tool\": \"world/seen_scan\", \"spots\": ").Append(scanned).Append(", \"size\": ").Append(size)
                  .Append(", \"seconds\": ").Append(((int)seconds).ToString(IC)).Append(",\n \"things\": [\n");
                for (int i = 0; i < scope.things.Count; i++)
                {
                    Thing t = scope.things[i];
                    sb.Append("  {\"name\": ").Append(JToken.FromObject(t.name).ToString(Newtonsoft.Json.Formatting.None))
                      .AppendFormat(IC, ", \"drawn\": {0}, \"seen_from\": {1}, \"max_px\": {2}, \"total_px\": {3}", t.drawn, t.seenFrom, t.maxPx, t.totalPx);
                    if (t.bestView >= 0)
                        sb.AppendFormat(IC, ", \"best_spot\": [{0:0.###}, {1:0.###}, {2:0.###}], \"best_view\": \"{3}\"", t.bestSpot.x, t.bestSpot.y, t.bestSpot.z, ViewNames[t.bestView]);
                    sb.Append(i + 1 < scope.things.Count ? "},\n" : "}\n");
                }
                sb.Append(" ]\n}\n");
                string file = WorldOcclusion.ProjectFile(report);
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                File.WriteAllText(file, sb.ToString(), new UTF8Encoding(false));
            }
            JObject Row(Thing t)
            {
                var row = new JObject { ["name"] = t.name, ["drawn"] = t.drawn, ["seenFrom"] = t.seenFrom, ["maxPx"] = t.maxPx, ["totalPx"] = t.totalPx };
                if (t.bestView >= 0)
                {
                    row["bestSpot"] = OTTLabsMCPSceneUtil.Vec(t.bestSpot);
                    row["bestView"] = ViewNames[t.bestView];
                }
                return row;
            }
            return MCPJson.Ok(new JObject
            {
                ["spots"] = scanned, ["size"] = size, ["seconds"] = Math.Round(seconds, 1), ["things"] = scope.things.Count,
                ["seen"] = scope.things.Count - never.Count, ["neverSeen"] = never.Count, ["few"] = few.Count, ["fewBelow"] = fewBelow,
                ["notDrawn"] = scope.things.Count(t => t.drawn == 0), ["hidNothing"] = scope.hidNothing,
                ["report"] = string.IsNullOrEmpty(report) ? null : report, ["picture"] = string.IsNullOrEmpty(picture) ? null : picture,
                ["never"] = new JArray(never.Take(list).Select(t => t.name)),
                ["fewList"] = new JArray(few.Take(list).Select(Row)),
                ["list"] = new JArray(scope.things.OrderBy(t => t.totalPx).Take(list).Select(Row)),
            });
        }
    }
}
