using System;
using System.Globalization;
using System.IO;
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
    /// A world's sky in its scene: the skybox material, the scene's fog in the sky's haze colour, and the reflection
    /// baked from the sky alone, which the scene takes as its custom reflection. What fades into the sky is told the
    /// sky's mean brightness at the horizon.
    /// </summary>
    internal static class WorldSky
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        private static readonly CubemapFace[] Faces =
            { CubemapFace.PositiveX, CubemapFace.NegativeX, CubemapFace.PositiveY, CubemapFace.NegativeY, CubemapFace.PositiveZ, CubemapFace.NegativeZ };

        private static string Check(WorldSkySettings s)
        {
            if (s.sky == null) return "The settings name no sky material (sky)";
            if (string.IsNullOrEmpty(s.reflectionPath) || !s.reflectionPath.Replace('\\', '/').StartsWith("Assets/", StringComparison.Ordinal))
                return "The settings name no cubemap asset under Assets for the reflection (reflectionPath)";
            return null;
        }

        private static Color FogColour(WorldSkySettings s)
        {
            Color haze = s.sky.HasProperty(s.hazeProperty) ? s.sky.GetColor(s.hazeProperty) : Color.gray;
            return new Color(haze.r * s.fogOfHaze, haze.g * s.fogOfHaze, haze.b * s.fogOfHaze, 1f);
        }

        private const string RecordPrefix = "sky ";

        // What a bake reads, as a hash: the sky material with every value, and the settings that shape the cubemap.
        private static string Fingerprint(WorldSkySettings s, int size)
        {
            var sb = new System.Text.StringBuilder(EditorJsonUtility.ToJson(s.sky));
            sb.Append('|').Append(size).Append('|').Append(s.eyeHeight.ToString("R", IC)).Append('|').Append(s.storedEncoded);
            foreach (WorldSkySettings.Global g in s.bakeGlobals ?? new WorldSkySettings.Global[0]) sb.Append('|').Append(g.name).Append('=').Append(g.value.ToString("R", IC));
            using (var md5 = System.Security.Cryptography.MD5.Create())
                return BitConverter.ToString(md5.ComputeHash(System.Text.Encoding.UTF8.GetBytes(sb.ToString()))).Replace("-", "").ToLowerInvariant();
        }

        // A bake leaves the hash of what it read in the cubemap's meta file. With it, the cubemap is stale when the sky
        // material or those settings are no longer what was baked. A cubemap without it goes by the two files' times,
        // which a checkout can turn round.
        private static bool Stale(WorldSkySettings s, out string how)
        {
            how = "missing";
            Cubemap cube = AssetDatabase.LoadAssetAtPath<Cubemap>(s.reflectionPath);
            if (cube == null) return true;
            AssetImporter importer = AssetImporter.GetAtPath(s.reflectionPath);
            string record = importer != null ? importer.userData : null;
            if (!string.IsNullOrEmpty(record) && record.StartsWith(RecordPrefix, StringComparison.Ordinal))
            {
                how = "by the record of what was baked";
                return record.Substring(RecordPrefix.Length) != Fingerprint(s, cube.width);
            }
            how = "by the files' times (no record of what was baked)";
            string material = AssetDatabase.GetAssetPath(s.sky);
            return File.GetLastWriteTimeUtc(WorldOcclusion.ProjectFile(material)) > File.GetLastWriteTimeUtc(WorldOcclusion.ProjectFile(s.reflectionPath));
        }

        private static bool Stale(WorldSkySettings s) => Stale(s, out _);

        private static string StaleHow(WorldSkySettings s)
        {
            Stale(s, out string how);
            return how;
        }

        // world/sky_apply: the skybox, the fog, the main camera's clear flags, the reflection (baked when it is missing
        // or stale)
        public static string Apply(WorldSkySettings s, bool write)
        {
            string error = Check(s);
            if (error != null) return MCPEnvelope.Error(error, McpReason.InvalidParams, false);
            var differs = new JArray();
            Color fog = FogColour(s);
            Camera cam = Camera.main;
            bool stale = Stale(s);
            if (RenderSettings.skybox != s.sky) differs.Add("the skybox is " + (RenderSettings.skybox != null ? RenderSettings.skybox.name : "none"));
            if (s.fog)
            {
                if (!RenderSettings.fog) differs.Add("the fog is off");
                if (RenderSettings.fogMode != FogMode.ExponentialSquared) differs.Add("the fog's mode is " + RenderSettings.fogMode);
                if (!Mathf.Approximately(RenderSettings.fogDensity, s.fogDensity)) differs.Add("the fog's density is " + RenderSettings.fogDensity.ToString(IC));
                if (RenderSettings.fogColor != fog) differs.Add("the fog's colour is not the haze's times " + s.fogOfHaze.ToString(IC));
            }
            if (cam != null && cam.clearFlags != CameraClearFlags.Skybox) differs.Add("the main camera clears to " + cam.clearFlags);
            if (stale) differs.Add("the reflection is missing or stale");
            Cubemap cube = AssetDatabase.LoadAssetAtPath<Cubemap>(s.reflectionPath);
            if (!stale)
            {
                if (RenderSettings.defaultReflectionMode != DefaultReflectionMode.Custom) differs.Add("the scene's reflection is not a custom one");
                if (RenderSettings.customReflectionTexture != cube) differs.Add("the scene's reflection is not the sky's cubemap");
                if (!Mathf.Approximately(RenderSettings.reflectionIntensity, 1f)) differs.Add("the reflection's intensity is " + RenderSettings.reflectionIntensity.ToString(IC));
            }

            JObject baked = null;
            if (write && differs.Count > 0)
            {
                RenderSettings.skybox = s.sky;
                if (s.fog)
                {
                    RenderSettings.fog = true;
                    RenderSettings.fogMode = FogMode.ExponentialSquared;
                    RenderSettings.fogDensity = s.fogDensity;
                    RenderSettings.fogColor = fog;
                }
                if (cam != null && cam.clearFlags != CameraClearFlags.Skybox)
                {
                    cam.clearFlags = CameraClearFlags.Skybox;
                    EditorUtility.SetDirty(cam);
                }
                if (stale)
                {
                    string answer = Bake(s, s.size, null);
                    JObject envelope = MCPJsonText.ParseObject(answer);
                    if (envelope["success"]?.Value<bool>() != true) return answer;
                    baked = envelope["result"] as JObject;
                    cube = AssetDatabase.LoadAssetAtPath<Cubemap>(s.reflectionPath);
                }
                RenderSettings.defaultReflectionMode = DefaultReflectionMode.Custom;
                RenderSettings.customReflectionTexture = cube;
                RenderSettings.reflectionIntensity = 1f;
                EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
            }
            return MCPJson.Ok(new JObject
            {
                ["written"] = write && differs.Count > 0,
                ["identical"] = differs.Count == 0,
                ["differs"] = differs,
                ["sky"] = s.sky.shader.name,
                ["fogDensity"] = s.fog ? s.fogDensity : 0f,
                ["reflection"] = cube != null ? cube.width : 0,
                ["baked"] = baked,
                ["text"] = (baked != null ? baked["text"] + "; " : "") + "sky " + s.sky.shader.name + ", fog " + s.fogDensity.ToString(IC) + ", reflection " + (cube != null ? cube.width.ToString() : "MISSING"),
            });
        }

        // world/sky_bake: the sky alone into a cubemap with mips, as a new asset. A cubemap that is in use as the
        // scene's reflection is not written again in place: every metal would stay black until the scene is loaded
        // anew. to: another asset path than the settings', for a trial; the horizon is then told to nobody.
        public static string Bake(WorldSkySettings s, int size, string to)
        {
            string error = Check(s);
            if (error != null) return MCPEnvelope.Error(error, McpReason.InvalidParams, false);
            if (size < 16 || size > 2048 || (size & (size - 1)) != 0) return MCPEnvelope.Error("size is a power of two from 16 to 2048", McpReason.InvalidParams, false);
            bool trial = !string.IsNullOrEmpty(to);
            string path = trial ? to.Replace('\\', '/') : s.reflectionPath.Replace('\\', '/');
            if (!path.StartsWith("Assets/", StringComparison.Ordinal)) return MCPEnvelope.Error("to is an asset path under Assets", McpReason.InvalidParams, false);
            string folderError = OTTLabsMCPEditorUtil.EnsureFolder(Path.GetDirectoryName(path).Replace('\\', '/'));
            if (folderError != null) return MCPEnvelope.Error(folderError, McpReason.InvalidParams, false);

            Material before = RenderSettings.skybox;
            RenderSettings.skybox = s.sky;
            WorldProgress.Report("rendering the sky's six faces", 0.1f, true);
            foreach (WorldSkySettings.Global g in s.bakeGlobals ?? new WorldSkySettings.Global[0])
                if (!string.IsNullOrEmpty(g.name)) Shader.SetGlobalFloat(g.name, g.value);
            var go = new GameObject("_SkyReflectionCamera") { hideFlags = HideFlags.HideAndDontSave };
            var cube = new Cubemap(size, TextureFormat.RGBAHalf, true);
            float side = 0f;
            Vector3 rawBottom = Vector3.zero;
            try
            {
                var cam = go.AddComponent<Camera>();
                cam.clearFlags = CameraClearFlags.Skybox;
                cam.cullingMask = 0;
                cam.allowHDR = true;
                cam.transform.position = new Vector3(0f, s.eyeHeight, 0f);
                cam.RenderToCubemap(cube);
                WorldProgress.Report("the faces to linear light, the horizon's brightness", 0.6f, true);
                int n = 0;
                foreach (CubemapFace f in Faces)
                {
                    Color[] px = cube.GetPixels(f, 0);
                    if (f == CubemapFace.NegativeY)
                    {
                        Vector3 m = Vector3.zero;
                        foreach (Color c in px) m += new Vector3(c.r, c.g, c.b);
                        rawBottom = m / px.Length;
                    }
                    for (int i = 0; i < px.Length; i++)
                    {
                        if (s.storedEncoded) px[i] = px[i].linear;
                        if (f != CubemapFace.PositiveY && f != CubemapFace.NegativeY) { side += 0.3f * px[i].r + 0.59f * px[i].g + 0.11f * px[i].b; n++; }
                    }
                    cube.SetPixels(px, f, 0);
                }
                cube.Apply(true);
                side /= Mathf.Max(n, 1);
            }
            finally
            {
                Object.DestroyImmediate(go);
                foreach (WorldSkySettings.Global g in s.bakeGlobals ?? new WorldSkySettings.Global[0])
                    if (!string.IsNullOrEmpty(g.name)) Shader.SetGlobalFloat(g.name, 0f);
                RenderSettings.skybox = before;
            }
            WorldProgress.Report("writing the cubemap", 0.9f, true);
            cube.name = Path.GetFileNameWithoutExtension(path);
            AssetDatabase.DeleteAsset(path);
            AssetDatabase.CreateAsset(cube, path);
            AssetImporter importer = AssetImporter.GetAtPath(path);
            if (importer != null)
            {
                importer.userData = RecordPrefix + Fingerprint(s, size);
                importer.SaveAndReimport();
            }
            if (!trial)
            {
                if (!string.IsNullOrEmpty(s.horizonFile)) File.WriteAllText(WorldOcclusion.ProjectFile(s.horizonFile), side.ToString("F4", IC) + "\n");
                foreach (Material m in s.horizonMaterials ?? new Material[0])
                    if (m != null && !string.IsNullOrEmpty(s.horizonProperty) && m.HasProperty(s.horizonProperty))
                    {
                        m.SetFloat(s.horizonProperty, side);
                        EditorUtility.SetDirty(m);
                        AssetDatabase.SaveAssetIfDirty(m);
                    }
            }
            return MCPJson.Ok(new JObject
            {
                ["path"] = path,
                ["size"] = size,
                ["horizon"] = Math.Round(side, 4),
                ["bottomAsRendered"] = OTTLabsMCPSceneUtil.Vec(rawBottom),
                ["toldTheHorizon"] = !trial,
                ["text"] = "sky reflection baked " + size + ", side luminance " + side.ToString("F4", IC) + ", bottom face as rendered " + rawBottom.x.ToString("F3", IC) + " "
                           + rawBottom.y.ToString("F3", IC) + " " + rawBottom.z.ToString("F3", IC),
            });
        }

        // world/sky_state: what the baked cubemap holds, face by face, and what the scene and the horizon's readers have
        public static string State(WorldSkySettings s, string of)
        {
            string error = Check(s);
            if (error != null) return MCPEnvelope.Error(error, McpReason.InvalidParams, false);
            string path = string.IsNullOrEmpty(of) ? s.reflectionPath : of;
            Cubemap cube = AssetDatabase.LoadAssetAtPath<Cubemap>(path);
            var faces = new JObject();
            double sideSum = 0;
            int sideN = 0;
            string hash = null;
            if (cube != null)
            {
                using (var md5 = System.Security.Cryptography.MD5.Create())
                {
                    foreach (CubemapFace f in Faces)
                    {
                        Color[] px = cube.GetPixels(f, 0);
                        Vector3 mean = Vector3.zero;
                        var bytes = new byte[px.Length * 16];
                        var floats = new float[px.Length * 4];
                        for (int i = 0; i < px.Length; i++)
                        {
                            mean += new Vector3(px[i].r, px[i].g, px[i].b);
                            floats[i * 4] = px[i].r; floats[i * 4 + 1] = px[i].g; floats[i * 4 + 2] = px[i].b; floats[i * 4 + 3] = px[i].a;
                            if (f != CubemapFace.PositiveY && f != CubemapFace.NegativeY) { sideSum += 0.3f * px[i].r + 0.59f * px[i].g + 0.11f * px[i].b; sideN++; }
                        }
                        Buffer.BlockCopy(floats, 0, bytes, 0, bytes.Length);
                        md5.TransformBlock(bytes, 0, bytes.Length, null, 0);
                        mean /= px.Length;
                        faces[f.ToString()] = new JArray(Math.Round(mean.x, 4), Math.Round(mean.y, 4), Math.Round(mean.z, 4));
                    }
                    md5.TransformFinalBlock(new byte[0], 0, 0);
                    hash = BitConverter.ToString(md5.Hash).Replace("-", "").ToLowerInvariant();
                }
            }
            var readers = new JArray();
            foreach (Material m in s.horizonMaterials ?? new Material[0])
                if (m != null && m.HasProperty(s.horizonProperty))
                    readers.Add(new JObject { ["material"] = m.name, ["value"] = Math.Round(m.GetFloat(s.horizonProperty), 4) });
            Vector3 top = Vector3.zero;
            if (cube != null) { var t = (JArray)faces[CubemapFace.PositiveY.ToString()]; top = new Vector3(t[0].Value<float>(), t[1].Value<float>(), t[2].Value<float>()); }
            return MCPJson.Ok(new JObject
            {
                ["path"] = path,
                ["size"] = cube != null ? cube.width : 0,
                ["stale"] = string.IsNullOrEmpty(of) && Stale(s),
                ["staleJudged"] = string.IsNullOrEmpty(of) ? StaleHow(s) : null,
                ["faceMeans"] = faces,
                ["horizon"] = sideN > 0 ? Math.Round(sideSum / sideN, 4) : 0,
                ["pixelsHash"] = hash,
                ["horizonReaders"] = readers,
                ["sceneReflection"] = RenderSettings.customReflectionTexture != null ? AssetDatabase.GetAssetPath(RenderSettings.customReflectionTexture) : null,
                ["text"] = cube == null ? "no reflection" : top.x.ToString("F4", IC) + " " + top.y.ToString("F4", IC) + " " + top.z.ToString("F4", IC),
            });
        }
    }
}
