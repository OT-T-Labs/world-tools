using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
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
    /// The rain of OTT Labs/Rain Streaks with _FOLLOW_ON: a tile of drops that wraps around whichever camera renders it,
    /// and stop maps that say where a drop dies.
    ///
    /// A drop falls along a slanted line: the wind's xz over its fall speed, times its height. The key of a drop is the
    /// xz where that line crosses y 0, so every drop of one line has one key. A stop map holds, per texel of key space,
    /// the height of the first surface the line meets from above, one channel a wind of the material: R the calm wind
    /// (_WindX, _WindZ, _Speed), G the storm (_StormWindX, _StormSpeed), B the gale (_GaleWindX, _GaleSpeed); far below
    /// the world where nothing stops it. It is rendered from the scene: an orthographic view sheared along the line
    /// draws every blocking renderer with Hidden/OTT Labs/Rain Stop Height (world y into a float target, the depth
    /// test keeps the first surface), then every texel takes the highest of its neighbours, so no drop slips past an
    /// edge. Two maps: a near area in fine texels and a far one in coarse texels; outside both nothing stops the rain.
    /// The maps are baked again whenever geometry in their areas changes.
    /// </summary>
    internal static class WorldRain
    {
        private const float NoHit = -10000f;
        private const string StopShader = "Hidden/OTT Labs/Rain Stop Height";
        private const string FollowKeyword = "_FOLLOW_ON";
        private const int MaxSide = 8192;
        private static readonly string[] WindNames = { "calm", "storm", "gale" };

        // ------------------------------------------------------------------ what stops rain

        private static bool EditorOnly(Transform t)
        {
            for (; t != null; t = t.parent) if (t.CompareTag("EditorOnly")) return true;
            return false;
        }

        /// <summary>The renderers, by submesh, that stop rain: active, drawn in a build, and on no shader of the skip list.</summary>
        public static List<(Renderer renderer, int submesh)> Blockers(WorldRainSettings settings, out int skipped)
        {
            var skipShaders = new HashSet<string>(settings.skipShaders ?? new string[0]);
            var skipRoots = new HashSet<string>(settings.skipRoots ?? new string[0]);
            var list = new List<(Renderer, int)>();
            skipped = 0;
            for (int s = 0; s < SceneManager.sceneCount; s++)
            {
                var scene = SceneManager.GetSceneAt(s);
                if (!scene.isLoaded) continue;
                foreach (GameObject root in scene.GetRootGameObjects())
                {
                    if (skipRoots.Contains(root.name)) continue;
                    foreach (MeshRenderer r in root.GetComponentsInChildren<MeshRenderer>(false))
                    {
                        if (!r.enabled || !r.gameObject.activeInHierarchy || EditorOnly(r.transform)) continue;
                        var filter = r.GetComponent<MeshFilter>();
                        if (filter == null || filter.sharedMesh == null) continue;
                        Material[] materials = r.sharedMaterials;
                        int submeshes = filter.sharedMesh.subMeshCount;
                        for (int i = 0; i < submeshes; i++)
                        {
                            Material m = i < materials.Length ? materials[i] : null;
                            if (m == null || m.shader == null || skipShaders.Contains(m.shader.name)) { skipped++; continue; }
                            list.Add((r, i));
                        }
                    }
                }
            }
            return list;
        }

        /// <summary>The blockers by this project's own rain settings, for a tool that asks what stops rain; null, with the reason in the log, when there are none.</summary>
        public static List<(Renderer renderer, int submesh)> ProjectBlockers(StringBuilder log)
        {
            var settings = WorldToolsSettings.Find<WorldRainSettings>(null, out string error);
            if (settings == null) { log?.Append(error); return null; }
            var list = Blockers(settings, out int skipped);
            log?.AppendFormat("{0} blocking submeshes on {1} renderers ({2} skipped)", list.Count, list.Select(d => d.renderer).Distinct().Count(), skipped);
            return list;
        }

        // ------------------------------------------------------------------ stop maps

        // the material's three winds: x, z, fall speed
        private static Vector3[] Winds(Material material)
        {
            float z = material.GetFloat("_WindZ");
            return new[]
            {
                new Vector3(material.GetFloat("_WindX"), z, material.GetFloat("_Speed")),
                new Vector3(material.GetFloat("_StormWindX"), z, material.GetFloat("_StormSpeed")),
                new Vector3(material.GetFloat("_GaleWindX"), z, material.GetFloat("_GaleSpeed")),
            };
        }

        private static string CheckMaterial(WorldRainSettings settings)
        {
            if (settings.material == null) return "The rain settings name no material";
            foreach (string name in new[] { "_WindX", "_WindZ", "_Speed", "_StormWindX", "_StormSpeed", "_GaleWindX", "_GaleSpeed", "_StopHouse", "_StopCity" })
                if (!settings.material.HasProperty(name))
                    return "The material " + settings.material.name + " has no " + name + ": it is not on OTT Labs/Rain Streaks";
            return null;
        }

        // one wind: per texel of key space the first surface along the slanted line, world y (NoHit where none)
        private static float[] RenderStops(List<(Renderer renderer, int submesh)> draws, Material heightMaterial, Rect area,
                                           int w, int h, Vector3 wind, float top, float bottom)
        {
            float kx = wind.x / wind.z, kz = wind.y / wind.z;
            var descriptor = new RenderTextureDescriptor(w, h, RenderTextureFormat.RFloat, 24) { sRGB = false, msaaSamples = 1 };
            var target = RenderTexture.GetTemporary(descriptor);
            var commands = new CommandBuffer { name = "Rain stop map" };
            Texture2D read = null;
            RenderTexture previous = RenderTexture.active;
            try
            {
                commands.SetRenderTarget(target);
                commands.ClearRenderTarget(true, true, new Color(NoHit, 0f, 0f, 0f));
                // view space: (key x - centre, key z - centre, y - top), looking down -z: from the top along the line
                var view = Matrix4x4.identity;
                view.SetRow(0, new Vector4(1f, kx, 0f, -area.center.x));
                view.SetRow(1, new Vector4(0f, kz, 1f, -area.center.y));
                view.SetRow(2, new Vector4(0f, 1f, 0f, -top));
                view.SetRow(3, new Vector4(0f, 0f, 0f, 1f));
                var projection = Matrix4x4.Ortho(-area.width * 0.5f, area.width * 0.5f, -area.height * 0.5f, area.height * 0.5f, 0f, top - bottom);
                commands.SetViewProjectionMatrices(view, projection);
                foreach (var draw in draws) commands.DrawRenderer(draw.renderer, heightMaterial, draw.submesh, 0);
                Graphics.ExecuteCommandBuffer(commands);
                RenderTexture.active = target;
                read = new Texture2D(w, h, TextureFormat.RFloat, false, true);
                read.ReadPixels(new Rect(0, 0, w, h), 0, 0);
                read.Apply();
                return read.GetPixelData<float>(0).ToArray();
            }
            finally
            {
                RenderTexture.active = previous;
                commands.Release();
                RenderTexture.ReleaseTemporary(target);
                if (read != null) Object.DestroyImmediate(read);
            }
        }

        // every stop grown by one texel (the highest of 3 x 3): a drop near an edge dies at the higher neighbour
        private static float[] Dilate(float[] a, int w, int h)
        {
            var o = new float[a.Length];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    float m = NoHit;
                    for (int dy = -1; dy <= 1; dy++)
                    {
                        int yy = y + dy;
                        if (yy < 0 || yy >= h) continue;
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            int xx = x + dx;
                            if (xx < 0 || xx >= w) continue;
                            m = Mathf.Max(m, a[yy * w + xx]);
                        }
                    }
                    o[y * w + x] = m;
                }
            return o;
        }

        private static bool Hit(float stop) => stop > NoHit * 0.5f;

        private static JObject BakeArea(List<(Renderer renderer, int submesh)> draws, Material heightMaterial, WorldRainSettings settings,
                                        Rect area, float texel, Vector3[] winds, string path, bool write, out Texture2D texture)
        {
            int w = Mathf.CeilToInt(area.width / texel), h = Mathf.CeilToInt(area.height / texel);
            var channels = new float[3][];
            for (int i = 0; i < 3; i++)
                channels[i] = Dilate(RenderStops(draws, heightMaterial, area, w, h, winds[i], settings.top, settings.bottom), w, h);
            var pixels = new ushort[w * h * 4];
            for (int p = 0; p < w * h; p++)
            {
                for (int i = 0; i < 3; i++) pixels[p * 4 + i] = Mathf.FloatToHalf(channels[i][p]);
                pixels[p * 4 + 3] = Mathf.FloatToHalf(1f);
            }

            texture = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            var report = new JObject
            {
                ["path"]   = path,
                ["width"]  = w,
                ["height"] = h,
                ["texel"]  = OTTLabsMCPSceneUtil.R(texel),
                ["area"]   = new JObject { ["x"] = area.xMin, ["z"] = area.yMin, ["width"] = area.width, ["depth"] = area.height },
                ["megabytes"] = Math.Round(w * h * 8 / 1048576.0, 2),
                ["calmHitShare"] = Math.Round(channels[0].Count(Hit) / (double)(w * h), 4),
            };

            // against the map that is there: how many texels a bake changes, and by how much
            if (texture != null && texture.width == w && texture.height == h && texture.format == TextureFormat.RGBAHalf && texture.isReadable)
            {
                var old = texture.GetPixelData<ushort>(0);
                int changed = 0, flipped = 0;
                float largest = 0f;
                for (int p = 0; p < w * h; p++)
                {
                    bool differs = false;
                    for (int i = 0; i < 3; i++)
                    {
                        ushort a = old[p * 4 + i], b = pixels[p * 4 + i];
                        if (a == b) continue;
                        differs = true;
                        float fa = Mathf.HalfToFloat(a), fb = Mathf.HalfToFloat(b);
                        if (Hit(fa) != Hit(fb)) flipped++;
                        else largest = Mathf.Max(largest, Mathf.Abs(fa - fb));
                    }
                    if (differs) changed++;
                }
                report["existing"] = new JObject
                {
                    ["changedTexels"] = changed,
                    ["hitOrMissChanged"] = flipped,
                    ["largestChange"] = OTTLabsMCPSceneUtil.R(largest),
                };
            }
            else
            {
                report["existing"] = texture == null ? "none" : "of another size or format";
            }

            if (!write) return report;

            Directory.CreateDirectory(Path.GetDirectoryName(path));
            bool create = texture == null;
            if (create) texture = new Texture2D(w, h, TextureFormat.RGBAHalf, false, true);
            else if (texture.width != w || texture.height != h || texture.format != TextureFormat.RGBAHalf)
                texture.Reinitialize(w, h, TextureFormat.RGBAHalf, false);
            texture.name = Path.GetFileNameWithoutExtension(path);
            texture.filterMode = FilterMode.Point;
            texture.wrapMode = TextureWrapMode.Clamp;
            texture.anisoLevel = 0;
            texture.SetPixelData(pixels, 0);
            texture.Apply(false, false);
            if (create) AssetDatabase.CreateAsset(texture, path);
            else EditorUtility.SetDirty(texture);
            AssetDatabase.SaveAssetIfDirty(texture);
            return report;
        }

        private static Vector4 AreaVector(Rect r) => new Vector4(r.xMin, r.yMin, 1f / r.width, 1f / r.height);

        private static string CheckArea(string name, Rect area, float texel, string path, bool write)
        {
            if (texel <= 0f) return name + " texel must be above 0";
            if (area.width <= 0f || area.height <= 0f) return name + " area has no size";
            if (area.width / texel > MaxSide || area.height / texel > MaxSide)
                return name + " map would be larger than " + MaxSide + " texels a side: a larger texel or a smaller area";
            if (write && (string.IsNullOrEmpty(path) || !path.EndsWith(".asset", StringComparison.Ordinal)))
                return "The rain settings name no .asset path for the " + name + " map";
            return null;
        }

        public static string StopMaps(WorldRainSettings settings, bool write)
        {
            string error = CheckMaterial(settings)
                ?? CheckArea("near", settings.nearArea, settings.nearTexel, settings.nearMapPath, write)
                ?? CheckArea("far", settings.farArea, settings.farTexel, settings.farMapPath, write);
            if (error == null && settings.top <= settings.bottom) error = "top must be above bottom";
            if (error != null) return MCPEnvelope.Error(error, McpReason.InvalidParams, false);
            var shader = Shader.Find(StopShader);
            if (shader == null) return MCPEnvelope.Error("The shader " + StopShader + " is missing", McpReason.NotFound, false);

            var draws = Blockers(settings, out int skipped);
            var winds = Winds(settings.material);
            if (winds.Any(wind => wind.z <= 0f)) return MCPEnvelope.Error("A fall speed of the material is 0 or less", McpReason.InvalidParams, false);

            var heightMaterial = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
            JObject near, far;
            try
            {
                near = BakeArea(draws, heightMaterial, settings, settings.nearArea, settings.nearTexel, winds, settings.nearMapPath, write, out var nearMap);
                far = BakeArea(draws, heightMaterial, settings, settings.farArea, settings.farTexel, winds, settings.farMapPath, write, out var farMap);
                if (write)
                {
                    var material = settings.material;
                    material.SetTexture("_StopHouse", nearMap);
                    material.SetVector("_StopHouseRect", AreaVector(settings.nearArea));
                    material.SetTexture("_StopCity", farMap);
                    material.SetVector("_StopCityRect", AreaVector(settings.farArea));
                    EditorUtility.SetDirty(material);
                    AssetDatabase.SaveAssetIfDirty(material);
                }
            }
            finally
            {
                Object.DestroyImmediate(heightMaterial);
            }

            var windList = new JArray();
            for (int i = 0; i < 3; i++)
                windList.Add(new JObject { ["name"] = WindNames[i], ["x"] = OTTLabsMCPSceneUtil.R(winds[i].x), ["z"] = OTTLabsMCPSceneUtil.R(winds[i].y), ["fallSpeed"] = OTTLabsMCPSceneUtil.R(winds[i].z) });
            return MCPJson.Ok(new JObject
            {
                ["written"]  = write,
                ["blockers"] = new JObject
                {
                    ["submeshes"] = draws.Count,
                    ["renderers"] = draws.Select(d => d.renderer).Distinct().Count(),
                    ["skipped"]   = skipped,
                },
                ["winds"] = windList,
                ["near"]  = near,
                ["far"]   = far,
            });
        }

        // ------------------------------------------------------------------ the stops at a place

        public static string Probe(WorldRainSettings settings, float x, float z)
        {
            string error = CheckMaterial(settings);
            if (error != null) return MCPEnvelope.Error(error, McpReason.InvalidParams, false);
            var winds = Winds(settings.material);
            var maps = new JObject();
            foreach (var (name, path, area) in new[] { ("near", settings.nearMapPath, settings.nearArea), ("far", settings.farMapPath, settings.farArea) })
            {
                var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
                if (texture == null || !texture.isReadable) { maps[name] = "no map at " + path; continue; }
                var data = texture.GetPixelData<ushort>(0);
                var stops = new JObject();
                for (int i = 0; i < 3; i++)
                {
                    // a drop over this xz at height y has the key xz + k * y: going down, the first y that is at or
                    // under the stop of its own key is where the drop dies
                    float kx = winds[i].x / winds[i].z, kz = winds[i].y / winds[i].z;
                    float stop = NoHit;
                    for (float y = 40f; y > -40f; y -= 0.02f)
                    {
                        float u = (x + kx * y - area.xMin) / area.width, v = (z + kz * y - area.yMin) / area.height;
                        if (u <= 0f || u >= 1f || v <= 0f || v >= 1f) continue;
                        int px = Mathf.FloorToInt(u * texture.width), py = Mathf.FloorToInt(v * texture.height);
                        float s = Mathf.HalfToFloat(data[(py * texture.width + px) * 4 + i]);
                        if (y <= s) { stop = s; break; }
                    }
                    stops[WindNames[i]] = Hit(stop) ? (JToken)Math.Round(stop, 3) : JValue.CreateNull();
                }
                maps[name] = stops;
            }
            return MCPJson.Ok(new JObject { ["x"] = x, ["z"] = z, ["stops"] = maps });
        }

        /// <summary>The calm channel of both maps as grey pictures: black at low, white at high, dark red where nothing stops the rain.</summary>
        public static string Preview(WorldRainSettings settings, string folder, float low, float high)
        {
            if (high <= low) return MCPEnvelope.Error("high must be above low", McpReason.InvalidParams, false);
            Directory.CreateDirectory(folder);
            var files = new JArray();
            foreach (string path in new[] { settings.nearMapPath, settings.farMapPath })
            {
                var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
                if (texture == null || !texture.isReadable) continue;
                var data = texture.GetPixelData<ushort>(0);
                var picture = new Texture2D(texture.width, texture.height, TextureFormat.RGB24, false);
                var pixels = new Color32[texture.width * texture.height];
                for (int i = 0; i < pixels.Length; i++)
                {
                    float stop = Mathf.HalfToFloat(data[i * 4]);
                    byte grey = (byte)Mathf.RoundToInt(255f * Mathf.InverseLerp(low, high, stop));
                    pixels[i] = stop < low ? new Color32(120, 0, 0, 255) : new Color32(grey, grey, grey, 255);
                }
                picture.SetPixels32(pixels);
                string file = Path.Combine(folder, Path.GetFileNameWithoutExtension(path) + ".png").Replace('\\', '/');
                File.WriteAllBytes(file, picture.EncodeToPNG());
                Object.DestroyImmediate(picture);
                files.Add(file);
            }
            return MCPJson.Ok(new JObject { ["low"] = low, ["high"] = high, ["files"] = files });
        }

        // ------------------------------------------------------------------ the tile mesh

        // A vertex is its drop's column in tile coordinates (x, 0, z) within half a tile; uv0 the corner of the drop's
        // quad; uv1 the fall phase and the index of the set. The sets' tile, height and fade-in band go to the material
        // as _RainSet0 to 2. The bounds cover any world: the tile follows the camera.
        public static string TileMesh(WorldRainSettings settings, bool write)
        {
            var sets = settings.sets ?? new WorldRainSettings.DropSet[0];
            if (sets.Length == 0 || sets.Length > 3) return MCPEnvelope.Error("The rain settings need one to three drop sets", McpReason.InvalidParams, false);
            if (sets.Any(s => s.count <= 0 || s.tile <= 0f || s.height <= 0f)) return MCPEnvelope.Error("A drop set needs a count, a tile and a height above 0", McpReason.InvalidParams, false);
            if (write && (string.IsNullOrEmpty(settings.tileMeshPath) || !settings.tileMeshPath.EndsWith(".asset", StringComparison.Ordinal)))
                return MCPEnvelope.Error("The rain settings name no .asset path for the tile mesh", McpReason.InvalidParams, false);

            var random = new System.Random(settings.seed);
            int total = sets.Sum(s => s.count);
            var vertices = new Vector3[total * 4];
            var uv0 = new Vector2[total * 4];
            var uv1 = new Vector2[total * 4];
            var triangles = new int[total * 6];
            int drop = 0;
            for (int si = 0; si < sets.Length; si++)
            {
                var set = sets[si];
                for (int i = 0; i < set.count; i++, drop++)
                {
                    var home = new Vector3(((float)random.NextDouble() - 0.5f) * set.tile, 0f, ((float)random.NextDouble() - 0.5f) * set.tile);
                    float phase = (float)random.NextDouble();
                    int v = drop * 4;
                    for (int k = 0; k < 4; k++)
                    {
                        vertices[v + k] = home;
                        uv1[v + k] = new Vector2(phase, si);
                    }
                    uv0[v + 0] = new Vector2(0, 0); uv0[v + 1] = new Vector2(1, 0); uv0[v + 2] = new Vector2(0, 1); uv0[v + 3] = new Vector2(1, 1);
                    int t = drop * 6;
                    triangles[t + 0] = v + 0; triangles[t + 1] = v + 2; triangles[t + 2] = v + 1;
                    triangles[t + 3] = v + 1; triangles[t + 4] = v + 2; triangles[t + 5] = v + 3;
                }
            }

            var mesh = string.IsNullOrEmpty(settings.tileMeshPath) ? null : AssetDatabase.LoadAssetAtPath<Mesh>(settings.tileMeshPath);
            string existing = mesh == null ? "none"
                : mesh.vertexCount == vertices.Length && mesh.vertices.SequenceEqual(vertices) && mesh.uv2.SequenceEqual(uv1) ? "the same"
                : "differs";

            var setList = new JArray();
            foreach (var set in sets)
                setList.Add(new JObject { ["count"] = set.count, ["tile"] = set.tile, ["height"] = set.height, ["fadeInFrom"] = set.fadeInFrom, ["fadeInTo"] = set.fadeInTo });
            var report = new JObject
            {
                ["written"]  = write,
                ["path"]     = settings.tileMeshPath,
                ["drops"]    = total,
                ["vertices"] = total * 4,
                ["sets"]     = setList,
                ["existing"] = existing,
            };
            if (!write) return MCPJson.Ok(report);

            Directory.CreateDirectory(Path.GetDirectoryName(settings.tileMeshPath));
            bool create = mesh == null;
            if (create) mesh = new Mesh();
            mesh.Clear();
            mesh.name = "Rain Follow " + total;
            mesh.indexFormat = IndexFormat.UInt32;
            mesh.vertices = vertices;
            mesh.uv = uv0;
            mesh.uv2 = uv1;
            mesh.triangles = triangles;
            mesh.bounds = new Bounds(new Vector3(0f, 100f, 0f), new Vector3(4000f, 1600f, 4000f));
            if (create) AssetDatabase.CreateAsset(mesh, settings.tileMeshPath);
            else EditorUtility.SetDirty(mesh);
            AssetDatabase.SaveAssetIfDirty(mesh);

            if (settings.material != null)
            {
                for (int si = 0; si < sets.Length; si++)
                    settings.material.SetVector("_RainSet" + si, new Vector4(sets[si].tile, sets[si].height, sets[si].fadeInFrom, sets[si].fadeInTo));
                EditorUtility.SetDirty(settings.material);
                AssetDatabase.SaveAssetIfDirty(settings.material);
            }
            return MCPJson.Ok(report);
        }

        /// <summary>The tile mesh on the rain renderers and the material's follow switch on. Changes nothing that is so already.</summary>
        public static string UseTile(WorldRainSettings settings)
        {
            var mesh = string.IsNullOrEmpty(settings.tileMeshPath) ? null : AssetDatabase.LoadAssetAtPath<Mesh>(settings.tileMeshPath);
            if (settings.material == null || mesh == null)
                return MCPEnvelope.Error("The rain material or the tile mesh is missing (world/rain_tile_mesh writes the mesh)", McpReason.NotFound, false);

            var renderers = new JArray();
            bool sceneChanged = false;
            foreach (string path in settings.renderers ?? new string[0])
            {
                var filter = MCPValueConverter.FindSceneObject(path)?.GetComponent<MeshFilter>();
                if (filter == null) { renderers.Add(new JObject { ["path"] = path, ["error"] = "no object with a MeshFilter" }); continue; }
                bool change = filter.sharedMesh != mesh;
                if (change)
                {
                    Undo.RecordObject(filter, "Rain tile mesh");
                    filter.sharedMesh = mesh;
                    EditorUtility.SetDirty(filter);
                    EditorSceneManager.MarkSceneDirty(filter.gameObject.scene);
                    sceneChanged = true;
                }
                renderers.Add(new JObject { ["path"] = path, ["mesh"] = mesh.name, ["changed"] = change });
            }

            var material = settings.material;
            bool materialChanged = !material.IsKeywordEnabled(FollowKeyword) || (material.HasProperty("_Follow") && material.GetFloat("_Follow") != 1f);
            if (materialChanged)
            {
                Undo.RecordObject(material, "Rain tile mesh");
                if (material.HasProperty("_Follow")) material.SetFloat("_Follow", 1f);
                material.EnableKeyword(FollowKeyword);
                EditorUtility.SetDirty(material);
                AssetDatabase.SaveAssetIfDirty(material);
            }
            return MCPJson.Ok(new JObject
            {
                ["renderers"] = renderers,
                ["sceneChanged"] = sceneChanged,
                ["materialChanged"] = materialChanged,
            });
        }
    }
}
