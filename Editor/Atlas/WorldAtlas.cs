using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json.Linq;
using OTTLabs.Editor.MCP;
using UnityEditor;
using UnityEngine;
using UnityEngine.Profiling;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;
using static OTTLabs.Editor.World.WorldAtlasManifest;

namespace OTTLabs.Editor.World
{
    /// <summary>
    /// The atlas of a world: many materials as rows of one. Every piece is a whole tiling texture, a slice of the
    /// array of its size class and channel; what differs between materials is a row of 16 float texels in a table;
    /// a mesh names its rows in the vertex colour's red. The build makes the arrays, the table, the atlas materials
    /// (wet and dry, opaque and cut-out) and one material a row for the surfaces a single-material shader draws.
    /// </summary>
    internal static partial class WorldAtlas
    {
        private const string AtlasShader = "OTT Labs/Standard LV Atlas";
        private const string CutoutShader = "OTT Labs/Standard LV Atlas Cutout";
        private const int TableWidth = 16;

        private static readonly string[] ArraySlots =
        {
            "_AlbA", "_AlbB", "_AlbC", "_MetA", "_MetB", "_MetC", "_NrmA", "_NrmB", "_NrmC", "_EmiA", "_EmiB", "_EmiC", "_OccA", "_OccB", "_OccC",
        };

        // ------------------------------------------------------------------ what is written where

        public static string ArrayPath(WorldAtlasSettings s, string channel, string cls) => s.textureFolder + "/" + s.atlasName + " " + channel + " " + cls + ".asset";
        public static string TablePath(WorldAtlasSettings s) => s.textureFolder + "/" + s.atlasName + " Table.asset";
        public static string SignaturePath(WorldAtlasSettings s) => s.textureFolder + "/" + s.atlasName + " Arrays.txt";

        /// <summary>The atlas material of a kind: 0 opaque, 1 cut-out, 2 cut-out seen from both sides; wet or its dry twin.</summary>
        public static string MaterialPath(WorldAtlasSettings s, int kind, bool dry) =>
            s.materialFolder + "/" + s.atlasName + (kind == 2 ? " Cutout 2S" : kind == 1 ? " Cutout" : "") + (dry ? " Dry" : " Wet") + ".mat";

        public static string RowMaterialPath(WorldAtlasSettings s, string id) => s.materialFolder + "/" + s.rowMaterialPrefix + id + ".mat";

        private static string Check(WorldAtlasSettings s)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return "Stop play mode first";
            if (string.IsNullOrEmpty(s.atlasName)) return "The atlas settings have no atlasName";
            if (string.IsNullOrEmpty(s.textureFolder) || !s.textureFolder.StartsWith("Assets/", StringComparison.Ordinal)) return "The atlas settings name no textureFolder under Assets";
            if (string.IsNullOrEmpty(s.materialFolder) || !s.materialFolder.StartsWith("Assets/", StringComparison.Ordinal)) return "The atlas settings name no materialFolder under Assets";
            return null;
        }

        // ------------------------------------------------------------------ the arrays

        // the size of a channel's slices in a class
        private static int SizeOf(WorldAtlasSettings s, ClassDef c, string channel)
        {
            if (channel == "Metallic" && s.metallicAtHalf) return c.size / 2;
            if (channel == "Normal" && s.normalAtHalfFrom > 0 && c.size >= s.normalAtHalfFrom) return c.size / 2;
            return c.size;
        }

        // What an array is built from: its class, its channel, its size and the bytes of every piece picture, in order.
        // An array is built anew only when this changes.
        private static string Signature(WorldAtlasSettings s, ClassDef c, string channel)
        {
            using (var md5 = MD5.Create())
            {
                var sb = new StringBuilder(c.name).Append(c.size).Append(channel);
                if (SizeOf(s, c, channel) != c.size) sb.Append('@').Append(SizeOf(s, c, channel));
                foreach (string id in Of(c, channel))
                    sb.Append(id).Append(BitConverter.ToString(md5.ComputeHash(File.ReadAllBytes(PieceFile(s, id, channel)))));
                return BitConverter.ToString(md5.ComputeHash(Encoding.UTF8.GetBytes(sb.ToString()))).Replace("-", "");
            }
        }

        // a picture at half its size: each pixel the mean of the four it covers, in the stored values (a normal's
        // length is rebuilt from x and y where it is read)
        private static void Halve(Texture2D t)
        {
            int w = t.width, hw = w / 2, hh = t.height / 2;
            Color32[] src = t.GetPixels32(0);
            var dst = new Color32[hw * hh];
            for (int y = 0; y < hh; y++)
                for (int x = 0; x < hw; x++)
                {
                    int i = 2 * y * w + 2 * x;
                    Color32 a = src[i], b = src[i + 1], c = src[i + w], d = src[i + w + 1];
                    dst[y * hw + x] = new Color32((byte)((a.r + b.r + c.r + d.r + 2) / 4), (byte)((a.g + b.g + c.g + d.g + 2) / 4),
                                                  (byte)((a.b + b.b + c.b + d.b + 2) / 4), (byte)((a.a + b.a + c.a + d.a + 2) / 4));
                }
            t.Reinitialize(hw, hh);
            t.SetPixels32(dst, 0);
            t.Apply(true);
        }

        // Every slice is a whole tiling texture with its own mips: no sheet, nothing bleeds. Albedo and emission are
        // colour (DXT1, sRGB), metal-gloss and normal data (DXT5, linear).
        private static Texture2DArray BuildArray(WorldAtlasSettings s, ClassDef c, string channel)
        {
            bool colour = channel == "Albedo" || channel == "Emission", normal = channel == "Normal";
            string[] list = Of(c, channel);
            TextureFormat format = colour ? TextureFormat.DXT1 : TextureFormat.DXT5;
            int size = SizeOf(s, c, channel);
            var array = new Texture2DArray(size, size, list.Length, format, true, !colour)
            {
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Trilinear,
                anisoLevel = 8,
            };
            for (int slice = 0; slice < list.Length; slice++)
            {
                string file = PieceFile(s, list[slice], channel);
                var t = new Texture2D(2, 2, TextureFormat.RGBA32, true, !colour);
                try
                {
                    t.LoadImage(File.ReadAllBytes(file));
                    if (t.width != c.size || t.height != c.size) throw new InvalidOperationException(file + " is not " + c.size + " px");
                    while (t.width > size) Halve(t);
                    if (normal)
                    {
                        // the layout a normal map has in DXT5: x in alpha, y in green
                        Color32[] px = t.GetPixels32(0);
                        for (int i = 0; i < px.Length; i++) px[i] = new Color32(255, px[i].g, 255, px[i].r);
                        t.SetPixels32(px, 0);
                        t.Apply(true);
                    }
                    EditorUtility.CompressTexture(t, format, TextureCompressionQuality.Normal);
                    for (int mip = 0; mip < t.mipmapCount; mip++) array.SetPixelData(t.GetPixelData<byte>(mip), mip, slice);
                }
                finally
                {
                    Object.DestroyImmediate(t);
                }
            }
            array.Apply(false, true);
            return array;
        }

        private static Dictionary<string, string> ReadSignatures(WorldAtlasSettings s)
        {
            var signatures = new Dictionary<string, string>();
            string file = SignaturePath(s);
            if (!File.Exists(file)) return signatures;
            foreach (string line in File.ReadAllLines(file))
            {
                string[] kv = line.Split(' ');
                if (kv.Length == 2) signatures[kv[0]] = kv[1];
            }
            return signatures;
        }

        private static string SignatureText(Dictionary<string, string> signatures) =>
            string.Join("\n", signatures.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => kv.Key + " " + kv.Value)) + "\n";

        // ------------------------------------------------------------------ the table

        private static float Lin(float gamma) => Mathf.GammaToLinearSpace(gamma);

        // One row a material, as the atlas shader reads it: texel 0 the tint, 1 the emission, 2 the tiling and the
        // part's rectangle, 3 metallic and smoothness, 4 the classes of the four channels (-1 none), 5 their slices,
        // 6 the occlusion's class and slice, 8 to 15 the wet layer in the order of the shader's WetMetalParams.
        private static Color[] TableTexels(Spec spec, Dictionary<string, Material> wetLayers, out int rows)
        {
            rows = spec.rows.Max(r => r.row) + 1;
            var px = new Color[TableWidth * rows];
            var classIndex = spec.classes.Select((c, i) => (c.name, i)).ToDictionary(p => p.name, p => (float)p.i);
            var pieces = spec.pieces.ToDictionary(p => p.id);
            px[0] = new Color(1, 1, 1, 1);
            px[2] = new Color(1, 1, 0, 0);
            px[3] = new Color(0, 0.3f, 1, 1);
            px[4] = new Color(-1, -1, -1, -1);
            px[6] = new Color(-1, 0, 0, 0);
            foreach (RowDef r in spec.rows)
            {
                int o = r.row * TableWidth;
                bool emits = r.Emits;
                px[o + 0] = new Color(r.tint[0], r.tint[1], r.tint[2], 1);
                // An HDR colour reaches a shader as it is stored, not converted to linear as a plain colour is.
                // w = 1 marks the row as emissive for the meta pass of a lightmapper.
                px[o + 1] = emits ? new Color(r.emission[0], r.emission[1], r.emission[2], 1) : new Color(0, 0, 0, 0);
                PieceDef p = r.HasPiece ? pieces[r.piece] : null;
                if (p != null)
                {
                    float[] rect = r.rect != null && r.rect.Length == 4 ? r.rect : new[] { 0f, 0f, 1f, 1f };
                    px[o + 2] = new Color(rect[2] / p.tileX, rect[3] / p.tileY, rect[0], rect[1]);
                    // with a metal-gloss slice the metallic comes from the slice unless the row names a metal;
                    // the smoothness scales the slice's
                    bool sliceMetal = p.metalSlice >= 0 && !(r.metallic > 0);
                    float c = classIndex[p.cls];
                    px[o + 3] = new Color(sliceMetal ? 1f : Lin(r.metallic), r.smoothness, 1, 1);
                    px[o + 4] = new Color(c, sliceMetal ? c : -1, p.normalSlice >= 0 ? c : -1, emits && p.emissionSlice >= 0 ? c : -1);
                    px[o + 5] = new Color(p.slice, Mathf.Max(p.metalSlice, 0), Mathf.Max(p.normalSlice, 0), Mathf.Max(p.emissionSlice, 0));
                }
                else
                {
                    px[o + 2] = new Color(1, 1, 0, 0);
                    px[o + 3] = new Color(Lin(r.metallic), r.smoothness, 1, 1);
                    px[o + 4] = new Color(-1, -1, -1, -1);
                    px[o + 5] = new Color(0, 0, 0, 0);
                }
                px[o + 6] = r.occlusion && p != null && p.metalSlice >= 0 ? new Color(classIndex[p.cls], p.metalSlice, 0, 0) : new Color(-1, 0, 0, 0);
                px[o + 7] = new Color(0, 0, 0, 0);
                if (!string.IsNullOrEmpty(r.wet) && wetLayers.TryGetValue(r.wet, out Material w))
                {
                    var own = new Dictionary<string, float>();
                    if (r.floats != null) foreach (NamedFloat q in r.floats) own[q.name] = q.value;
                    float F(string n) => own.TryGetValue(n, out float v) ? v : w.GetFloat(n);
                    px[o + 8] = new Color(F("_Wetness"), F("_WetDarken"), F("_WetGloss"), F("_UndersideWet"));
                    px[o + 9] = new Color(F("_FilmFlow"), F("_BeadDensity"), F("_BeadSize"), F("_BeadStrength"));
                    px[o + 10] = new Color(F("_BeadGloss"), F("_RivDensity"), F("_RivWidth"), F("_RivStrength"));
                    px[o + 11] = new Color(F("_RivGloss"), F("_PuddleAmount"), F("_PuddleDark"), F("_PuddleGloss"));
                    px[o + 12] = new Color(F("_RippleStrength"), F("_MetalWear"), F("_MetalRust"), F("_PaintChips"));
                    px[o + 13] = new Color(F("_MetalGrime"), F("_Galvanized"), F("_ZincSpread"), F("_BareSmoothness"));
                    Vector4 bare = w.GetVector("_BareColor");
                    Vector4 rust = w.GetVector("_MetalRustTint");
                    px[o + 14] = new Color(bare.x, bare.y, bare.z, F("_RustSmoothness"));
                    px[o + 15] = new Color(rust.x, rust.y, rust.z, 0);
                }
            }
            return px;
        }

        private static int TexelsThatDiffer(Color[] a, Color[] b)
        {
            int n = 0;
            for (int i = 0; i < a.Length; i++)
                if (!a[i].r.Equals(b[i].r) || !a[i].g.Equals(b[i].g) || !a[i].b.Equals(b[i].b) || !a[i].a.Equals(b[i].a)) n++;
            return n;
        }

        // The table asset stays readable: a later build writes into it.
        private static Texture2D PutTable(WorldAtlasSettings s, Color[] px, int rows, bool write, JObject report)
        {
            string path = TablePath(s);
            var table = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            string state;
            if (table == null) state = "none";
            else if (!table.isReadable) state = "not readable";
            else if (table.width != TableWidth || table.height != rows || table.format != TextureFormat.RGBAFloat) state = "differs: " + table.width + " x " + table.height + " " + table.format;
            else
            {
                int n = TexelsThatDiffer(px, table.GetPixels());
                state = n == 0 ? "the same" : "differs: " + n + " texels";
            }
            report["path"] = path;
            report["width"] = TableWidth;
            report["height"] = rows;
            report["existing"] = state;
            if (!write || state == "the same") return table;

            if (table != null && !table.isReadable) { AssetDatabase.DeleteAsset(path); table = null; }
            bool fresh = table == null;
            if (fresh) table = new Texture2D(TableWidth, rows, TextureFormat.RGBAFloat, false, true);
            else if (table.width != TableWidth || table.height != rows || table.format != TextureFormat.RGBAFloat) table.Reinitialize(TableWidth, rows, TextureFormat.RGBAFloat, false);
            table.name = Path.GetFileNameWithoutExtension(path);
            table.filterMode = FilterMode.Point;
            table.wrapMode = TextureWrapMode.Clamp;
            table.SetPixels(px);
            table.Apply(false, false);
            if (fresh) AssetDatabase.CreateAsset(table, path); else EditorUtility.SetDirty(table);
            AssetDatabase.SaveAssetIfDirty(table);
            return table;
        }

        // ------------------------------------------------------------------ materials

        // The keyword a float switches when it is a toggle, as the material inspector does it; null for any other.
        private static string ToggleKeyword(Shader shader, string property)
        {
            int index = shader.FindPropertyIndex(property);
            if (index < 0) return null;
            foreach (string attribute in shader.GetPropertyAttributes(index))
            {
                if (attribute == "Toggle") return property.ToUpperInvariant() + "_ON";
                if (attribute.StartsWith("Toggle(", StringComparison.Ordinal) && attribute.EndsWith(")", StringComparison.Ordinal))
                    return attribute.Substring(7, attribute.Length - 8).Trim();
            }
            return null;
        }

        private static void SetFloat(Material m, string name, float value)
        {
            m.SetFloat(name, value);
            string keyword = ToggleKeyword(m.shader, name);
            if (keyword == null) return;
            if (value != 0f) m.EnableKeyword(keyword); else m.DisableKeyword(keyword);
        }

        private sealed class Materials
        {
            public bool write;
            public readonly JArray changed = new JArray();
            public readonly List<Object> written = new List<Object>();
            public readonly List<Material> trials = new List<Material>();
            public int same, differ, created;

            // The material at a path as "shape" leaves it. When nothing would change, the asset is not touched. Without
            // writing, a shaped copy stands in for the asset in what follows.
            public Material Put(string path, Func<Material> create, Action<Material> shape)
            {
                var existing = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (existing == null)
                {
                    Material made = create();
                    made.name = Path.GetFileNameWithoutExtension(path);
                    shape(made);
                    created++;
                    changed.Add(new JObject { ["path"] = path, ["what"] = "new" });
                    if (write) { AssetDatabase.CreateAsset(made, path); written.Add(made); }
                    else trials.Add(made);
                    return made;
                }
                var trial = new Material(existing) { name = existing.name };
                shape(trial);
                string difference = WorldToolsCompare.Materials(trial, existing);
                if (difference == null)
                {
                    Object.DestroyImmediate(trial);
                    same++;
                    return existing;
                }
                differ++;
                changed.Add(new JObject { ["path"] = path, ["what"] = difference });
                if (!write) { trials.Add(trial); return trial; }
                Object.DestroyImmediate(trial);
                shape(existing);
                EditorUtility.SetDirty(existing);
                written.Add(existing);
                return existing;
            }

            public void Finish()
            {
                foreach (Object o in written) AssetDatabase.SaveAssetIfDirty(o);
                foreach (Material m in trials) Object.DestroyImmediate(m);
            }
        }

        private static void Copy(Material from, Material to, string name, JArray skipped)
        {
            int index = to.shader.FindPropertyIndex(name);
            if (index < 0 || !from.HasProperty(name))
            {
                if (skipped != null && !skipped.Any(t => t.ToString() == name)) skipped.Add(name);
                return;
            }
            switch (to.shader.GetPropertyType(index))
            {
                case ShaderPropertyType.Texture: to.SetTexture(name, from.GetTexture(name)); break;
                case ShaderPropertyType.Color:
                case ShaderPropertyType.Vector: to.SetVector(name, from.GetVector(name)); break;
                default: to.SetFloat(name, from.GetFloat(name)); break;
            }
        }

        // The opaque wet atlas material. Only the arrays a placed row needs are bound: a bound array ships.
        private static void ShapeAtlas(Material m, WorldAtlasSettings s, Spec spec, Shader shader, Texture table,
            Dictionary<string, Texture2DArray> arrays, JArray skipped)
        {
            m.shader = shader;
            m.SetTexture("_AtlasTable", table);
            foreach (string slot in ArraySlots) m.SetTexture(slot, null);
            // the sampler of the 1024 albedo array serves every array
            if (arrays.TryGetValue("AlbedoB", out Texture2DArray albedoB)) m.SetTexture("_AlbB", albedoB);
            var pieces = spec.pieces.ToDictionary(p => p.id);
            foreach (RowDef r in spec.rows)
            {
                if (!r.HasPiece || !r.HasSlots) continue;
                PieceDef p = pieces[r.piece];
                string c = p.cls;
                m.SetTexture("_Alb" + c, arrays["Albedo" + c]);
                if (p.normalSlice >= 0) m.SetTexture("_Nrm" + c, arrays["Normal" + c]);
                if (!(r.metallic > 0) && p.metalSlice >= 0) m.SetTexture("_Met" + c, arrays["Metallic" + c]);
                if (r.occlusion && p.metalSlice >= 0) m.SetTexture("_Occ" + c, arrays["Metallic" + c]);
                if (r.emission != null && r.emission.Length == 3 && p.emissionSlice >= 0) m.SetTexture("_Emi" + c, arrays["Emission" + c]);
            }
            SetFloat(m, "_Wet", 1f);
            if (s.sharedFrom != null)
                foreach (string name in s.sharedProperties ?? new string[0]) Copy(s.sharedFrom, m, name, skipped);
            foreach (WorldAtlasSettings.Value v in s.values ?? new WorldAtlasSettings.Value[0])
            {
                if (m.shader.FindPropertyIndex(v.name) < 0) { if (!skipped.Any(t => t.ToString() == v.name)) skipped.Add(v.name); continue; }
                SetFloat(m, v.name, v.value);
            }
            m.enableInstancing = s.instancing;
        }

        // The twin for what no rain reaches: the same rows without the wet layer.
        private static void ShapeDry(Material m, Material wet, bool instancing)
        {
            m.shader = wet.shader;
            m.CopyPropertiesFromMaterial(wet);
            m.shaderKeywords = wet.shaderKeywords;
            SetFloat(m, "_Wet", 0f);
            SetFloat(m, "_WetLite", 0f);
            m.enableInstancing = instancing;
        }

        // A cut-out atlas material: the same table and arrays, the alpha in the piece's metal-gloss blue. Only what
        // both shaders declare is copied, so the cut-out shader's own cull and cut-off stay on the material.
        private static void ShapeCutout(Material m, Material source, Shader shader, float cull, bool instancing)
        {
            m.shader = shader;
            m.CopyMatchingPropertiesFromMaterial(source);
            m.globalIlluminationFlags = source.globalIlluminationFlags;
            m.shaderKeywords = source.shaderKeywords;
            m.SetFloat("_Cutoff", 0.5f);
            m.SetFloat("_Cull", cull);
            m.SetOverrideTag("RenderType", "TransparentCutout");
            m.renderQueue = 2450;
            m.enableInstancing = instancing;
        }

        // A row's own material: its kind's template, with the row's slices, tint, tiling, masks and values. What the
        // kind keeps is read before the template goes over the material and put back after it.
        private static string ShapeRow(Material m, RowDef r, PieceDef p, WorldAtlasSettings.Kind kind, Dictionary<string, Texture2DArray> arrays,
            AreaMask areaMask, Texture2D areaTexture)
        {
            // A material that was just loaded holds only the properties its file names until it is first read, and a
            // copy of its properties is as incomplete: a texture slot the file does not name cannot be set after it.
            // A clone holds them all.
            var template = new Material(kind.template);
            Material kept = null;
            if (kind.keeps != null && kind.keeps.Length > 0) kept = new Material(m);
            m.shader = template.shader;
            m.CopyPropertiesFromMaterial(template);
            Object.DestroyImmediate(template);
            if (kept != null)
            {
                foreach (string name in kind.keeps) Copy(kept, m, name, null);
                Object.DestroyImmediate(kept);
            }
            m.SetColor("_Color", new Color(r.tint[0], r.tint[1], r.tint[2], 1f).gamma);
            arrays.TryGetValue("Albedo" + p.cls, out Texture2DArray albedo);
            arrays.TryGetValue("Metallic" + p.cls, out Texture2DArray metallic);
            arrays.TryGetValue("Normal" + p.cls, out Texture2DArray normal);
            // the plain textures stay unbound: a piece ships once, as a slice; _MainTex keeps the tiling
            m.SetTexture("_MainTex", null);
            m.SetTextureScale("_MainTex", new Vector2(1f / p.tileX, 1f / p.tileY));
            m.SetTexture("_BumpMap", null);
            m.SetTexture("_MetallicGlossMap", null);
            int metalSlice = p.metalSlice >= 0 && metallic != null ? p.metalSlice : -1;
            int normalSlice = p.normalSlice >= 0 && normal != null ? p.normalSlice : -1;
            m.SetTexture("_SliceAlb", albedo);
            m.SetTexture("_SliceMS", metalSlice >= 0 ? metallic : null);
            m.SetTexture("_SliceNrm", normalSlice >= 0 ? normal : null);
            m.SetVector("_AtlasSlice", new Vector4(p.slice, metalSlice, normalSlice, 0f));
            m.SetFloat("_AtlasSliceOn", 1f);
            m.EnableKeyword("_ATLAS_SLICE");
            m.SetFloat("_GlossMapScale", r.smoothness);
            // the area mask lies top down in world x and z: uv0 of such a surface is world metres, the mask's uv is
            // uv0 through the tiling of the detail map
            if (areaTexture != null && m.HasProperty("_WetMask") && areaMask.rows != null && areaMask.rows.Contains(r.id))
            {
                m.SetTexture("_WetMask", areaTexture);
                m.SetTextureScale("_DetailAlbedoMap", new Vector2(1f / areaMask.width, 1f / areaMask.depth));
                m.SetTextureOffset("_DetailAlbedoMap", new Vector2(-areaMask.x0 / areaMask.width, -areaMask.z0 / areaMask.depth));
            }
            if (!string.IsNullOrEmpty(r.mask))
            {
                var own = AssetDatabase.LoadAssetAtPath<Texture2D>(r.mask);
                if (own == null) return "Row " + r.id + " names a mask that is missing: " + r.mask;
                m.SetTexture("_WetMask", own);
            }
            if (m.GetTexture("_SliceAlb") != albedo) return "Row " + r.id + ": its material does not take the albedo array";
            if (r.floats != null)
                foreach (NamedFloat f in r.floats)
                {
                    if (!m.HasProperty(f.name)) return "Row " + r.id + " sets " + f.name + ", which its shader does not have";
                    m.SetFloat(f.name, f.value);
                }
            return null;
        }

        // ------------------------------------------------------------------ the build

        private static string ShaderFault(string name, out Shader shader)
        {
            shader = Shader.Find(name);
            if (shader == null) return "The shader " + name + " is missing";
            return ShaderUtil.ShaderHasError(shader) ? "The shader " + name + " has errors" : null;
        }

        /// <summary>
        /// Makes the arrays, the table and every material from the manifest. Without writing, answers how each would
        /// differ from what is there; an array is judged by what it was built from, not texel by texel.
        /// </summary>
        public static string Build(WorldAtlasSettings s, bool write, bool force)
        {
            string fault = Check(s) ?? ShaderFault(AtlasShader, out _) ?? ShaderFault(CutoutShader, out _);
            if (fault != null) return MCPEnvelope.Error(fault, McpReason.InvalidParams, false);
            Shader atlasShader = Shader.Find(AtlasShader), cutoutShader = Shader.Find(CutoutShader);
            Spec spec = Load(s, out string manifestError);
            if (spec == null) return MCPEnvelope.Error(manifestError, McpReason.NotFound, false);

            var wetLayers = new Dictionary<string, Material>();
            foreach (WorldAtlasSettings.WetLayer layer in s.wetLayers ?? new WorldAtlasSettings.WetLayer[0])
            {
                if (layer.material == null) return MCPEnvelope.Error("The wet layer '" + layer.name + "' of the atlas settings has no material", McpReason.InvalidParams, false);
                if (ShaderUtil.ShaderHasError(layer.material.shader)) return MCPEnvelope.Error("The shader " + layer.material.shader.name + " has errors", McpReason.InvalidParams, false);
                wetLayers[layer.name] = layer.material;
            }
            var kinds = new Dictionary<string, WorldAtlasSettings.Kind>();
            foreach (WorldAtlasSettings.Kind kind in s.kinds ?? new WorldAtlasSettings.Kind[0])
            {
                if (kind.template == null) return MCPEnvelope.Error("The kind '" + kind.name + "' of the atlas settings has no template", McpReason.InvalidParams, false);
                if (ShaderUtil.ShaderHasError(kind.template.shader)) return MCPEnvelope.Error("The shader " + kind.template.shader.name + " has errors", McpReason.InvalidParams, false);
                kinds[kind.name] = kind;
            }
            var pieces = spec.pieces.ToDictionary(p => p.id);
            foreach (RowDef r in spec.rows)
            {
                if (r.HasPiece && !pieces.ContainsKey(r.piece)) return MCPEnvelope.Error("Row " + r.id + " names the piece " + r.piece + ", which the manifest does not list", McpReason.InvalidParams, false);
                if (!string.IsNullOrEmpty(r.wet) && !wetLayers.ContainsKey(r.wet)) return MCPEnvelope.Error("Row " + r.id + " names the wet layer '" + r.wet + "', which the atlas settings do not list", McpReason.InvalidParams, false);
            }
            if (write)
            {
                string folderError = OTTLabsMCPEditorUtil.EnsureFolder(s.textureFolder) ?? OTTLabsMCPEditorUtil.EnsureFolder(s.materialFolder);
                if (folderError != null) return MCPEnvelope.Error(folderError, McpReason.InvalidParams, false);
            }

            // ---- arrays
            var arrays = new Dictionary<string, Texture2DArray>();
            var arrayList = new JArray();
            Dictionary<string, string> signatures = ReadSignatures(s);
            string signaturesBefore = SignatureText(signatures);
            long bytes = 0;
            int stale = 0;
            foreach (ClassDef c in spec.classes)
                foreach (string channel in Channels)
                {
                    string key = channel + c.name;
                    string path = ArrayPath(s, channel, c.name);
                    var array = AssetDatabase.LoadAssetAtPath<Texture2DArray>(path);
                    int slices = Of(c, channel).Length;
                    string state;
                    if (slices == 0)
                    {
                        if (array == null) continue;
                        state = "not needed";
                        stale++;
                        if (write) { AssetDatabase.DeleteAsset(path); signatures.Remove(key); state = "removed"; }
                        arrayList.Add(new JObject { ["name"] = key, ["path"] = path, ["state"] = state });
                        continue;
                    }
                    string signature;
                    try { signature = Signature(s, c, channel); }
                    catch (IOException e) { return MCPEnvelope.Error("A piece of the array " + key + " cannot be read: " + e.Message, McpReason.NotFound, false); }
                    signatures.TryGetValue(key, out string was);
                    state = array == null ? "missing" : was != signature ? "stale" : "current";
                    if (state != "current") stale++;
                    if (write && (state != "current" || force))
                    {
                        // An array is deleted and made anew, never overwritten by a copy: the graphics card would keep
                        // the old buffers under the loaded asset.
                        if (array != null) AssetDatabase.DeleteAsset(path);
                        try { array = BuildArray(s, c, channel); }
                        catch (Exception e) { return MCPEnvelope.Error("The array " + key + ": " + e.Message, McpReason.InvalidParams, false); }
                        array.name = Path.GetFileNameWithoutExtension(path);
                        AssetDatabase.CreateAsset(array, path);
                        signatures[key] = signature;
                        state = state == "current" ? "current, built anew" : "built";
                    }
                    if (array != null)
                    {
                        arrays[key] = array;
                        bytes += Profiler.GetRuntimeMemorySizeLong(array);
                    }
                    arrayList.Add(new JObject
                    {
                        ["name"] = key, ["path"] = path, ["slices"] = slices, ["size"] = SizeOf(s, c, channel), ["state"] = state,
                        ["megabytes"] = array != null ? Math.Round(Profiler.GetRuntimeMemorySizeLong(array) / 1048576.0, 1) : 0,
                    });
                }
            if (write)
            {
                string text = SignatureText(signatures);
                if (text != signaturesBefore || !File.Exists(SignaturePath(s)))
                {
                    File.WriteAllText(SignaturePath(s), text);
                    AssetDatabase.ImportAsset(SignaturePath(s));
                }
            }

            // ---- table
            var tableReport = new JObject();
            Color[] texels = TableTexels(spec, wetLayers, out int rows);
            Texture2D table = PutTable(s, texels, rows, write, tableReport);

            // ---- the atlas materials
            var materials = new Materials { write = write };
            var skipped = new JArray();
            string rowFault = null;
            try
            {
                bool missingArray = spec.classes.Any(c => Channels.Any(channel => Of(c, channel).Length > 0 && !arrays.ContainsKey(channel + c.name)));
                if (missingArray)
                {
                    // without its arrays a material cannot be shaped: the arrays' states say what a build would do
                    materials.changed.Add(new JObject { ["path"] = s.materialFolder, ["what"] = "arrays are missing: the materials are not compared" });
                }
                else
                {
                    Material wet = materials.Put(MaterialPath(s, 0, false), () => new Material(atlasShader),
                        m => ShapeAtlas(m, s, spec, atlasShader, table, arrays, skipped));
                    Material dry = materials.Put(MaterialPath(s, 0, true), () => new Material(wet), m => ShapeDry(m, wet, s.instancing));
                    foreach (int cutout in new[] { 1, 2 })
                    {
                        float cull = cutout == 2 ? 0f : 2f;
                        materials.Put(MaterialPath(s, cutout, false), () => new Material(cutoutShader), m => ShapeCutout(m, wet, cutoutShader, cull, s.instancing));
                        materials.Put(MaterialPath(s, cutout, true), () => new Material(cutoutShader), m => ShapeCutout(m, dry, cutoutShader, cull, s.instancing));
                    }

                    // ---- one material a row, for the kinds that have a template
                    AreaMask areaMask = LoadAreaMask(s);
                    Texture2D areaTexture = areaMask != null ? AssetDatabase.LoadAssetAtPath<Texture2D>(areaMask.file) : null;
                    foreach (RowDef r in spec.rows)
                    {
                        if (!r.HasPiece || string.IsNullOrEmpty(r.shader) || !kinds.TryGetValue(r.shader, out WorldAtlasSettings.Kind rowKind)) continue;
                        // a row that only stands for model slots draws on the atlas materials alone
                        if ((r.greybox == null || r.greybox.Length == 0) && r.HasSlots) continue;
                        PieceDef p = pieces[r.piece];
                        if (!arrays.ContainsKey("Albedo" + p.cls)) { rowFault = "Row " + r.id + ": no albedo array of class " + p.cls; break; }
                        materials.Put(RowMaterialPath(s, r.id), () => new Material(rowKind.template), m =>
                        {
                            string f = ShapeRow(m, r, p, rowKind, arrays, areaMask, areaTexture);
                            if (f != null && rowFault == null) rowFault = f;
                        });
                        if (rowFault != null) break;
                    }
                }
            }
            finally
            {
                materials.Finish();
            }
            if (rowFault != null) return MCPEnvelope.Error(rowFault, McpReason.InvalidParams, false);

            bool identical = stale == 0 && (string)tableReport["existing"] == "the same" && materials.changed.Count == 0;
            return MCPJson.Ok(new JObject
            {
                ["written"] = write,
                ["identical"] = identical,
                ["manifest"] = s.manifestPath,
                ["rows"] = spec.rows.Length,
                ["arrays"] = arrayList,
                ["megabytes"] = Math.Round(bytes / 1048576.0, 1),
                ["table"] = tableReport,
                ["materials"] = new JObject
                {
                    ["same"] = materials.same, ["differ"] = materials.differ, ["created"] = materials.created,
                    ["changed"] = materials.changed,
                },
                ["notSet"] = skipped,
            });
        }

        // ------------------------------------------------------------------ report

        /// <summary>What the manifest holds and what of it is built.</summary>
        public static string Report(WorldAtlasSettings s, bool listRows)
        {
            Spec spec = Load(s, out string manifestError);
            if (spec == null) return MCPEnvelope.Error(manifestError, McpReason.NotFound, false);
            Dictionary<string, string> signatures = ReadSignatures(s);
            var classes = new JArray();
            long bytes = 0;
            foreach (ClassDef c in spec.classes)
            {
                var channels = new JObject();
                foreach (string channel in Channels)
                {
                    int slices = Of(c, channel).Length;
                    if (slices == 0) continue;
                    string path = ArrayPath(s, channel, c.name);
                    var array = AssetDatabase.LoadAssetAtPath<Texture2DArray>(path);
                    string state;
                    try
                    {
                        signatures.TryGetValue(channel + c.name, out string was);
                        state = array == null ? "missing" : was != Signature(s, c, channel) ? "stale" : "current";
                    }
                    catch (IOException e) { state = "a piece cannot be read: " + e.Message; }
                    long size = array != null ? Profiler.GetRuntimeMemorySizeLong(array) : 0;
                    bytes += size;
                    channels[channel.ToLowerInvariant()] = new JObject
                    {
                        ["slices"] = slices, ["size"] = SizeOf(s, c, channel), ["state"] = state, ["megabytes"] = Math.Round(size / 1048576.0, 1),
                    };
                }
                classes.Add(new JObject { ["name"] = c.name, ["size"] = c.size, ["channels"] = channels });
            }

            var used = new HashSet<string>(spec.rows.Where(r => r.HasPiece).Select(r => r.piece));
            var byKind = new JObject();
            foreach (var group in spec.rows.GroupBy(r => r.shader ?? "").OrderBy(g => g.Key, StringComparer.Ordinal)) byKind[group.Key] = group.Count();
            var templates = new HashSet<string>((s.kinds ?? new WorldAtlasSettings.Kind[0]).Select(k => k.name));
            var rowMaterials = spec.rows
                .Where(r => r.HasPiece && templates.Contains(r.shader ?? "") && !((r.greybox == null || r.greybox.Length == 0) && r.HasSlots))
                .Select(r => RowMaterialPath(s, r.id)).ToList();
            var atlasMaterials = new JArray();
            foreach (int kind in new[] { 0, 1, 2 })
                foreach (bool dry in new[] { false, true })
                {
                    string path = MaterialPath(s, kind, dry);
                    atlasMaterials.Add(new JObject { ["path"] = path, ["kind"] = kind, ["dry"] = dry, ["exists"] = AssetDatabase.LoadAssetAtPath<Material>(path) != null });
                }
            var table = AssetDatabase.LoadAssetAtPath<Texture2D>(TablePath(s));
            var report = new JObject
            {
                ["manifest"] = s.manifestPath,
                ["classes"] = classes,
                ["megabytes"] = Math.Round(bytes / 1048576.0, 1),
                ["pieces"] = spec.pieces.Length,
                ["piecesNoRowUses"] = new JArray(spec.pieces.Where(p => !used.Contains(p.id)).Select(p => p.id).OrderBy(x => x, StringComparer.Ordinal)),
                ["rows"] = spec.rows.Length,
                ["highestRow"] = spec.rows.Max(r => r.row),
                ["rowsByKind"] = byKind,
                ["rowsOnAtlasMeshes"] = spec.rows.Count(r => r.HasSlots),
                ["slotNames"] = spec.rows.Sum(r => r.props?.Length ?? 0),
                ["table"] = table == null ? (JToken)"none" : new JObject { ["path"] = TablePath(s), ["width"] = table.width, ["height"] = table.height },
                ["atlasMaterials"] = atlasMaterials,
                ["rowMaterials"] = new JObject
                {
                    ["count"] = rowMaterials.Count,
                    ["missing"] = new JArray(rowMaterials.Where(p => AssetDatabase.LoadAssetAtPath<Material>(p) == null)),
                },
            };
            if (listRows)
            {
                var list = new JArray();
                foreach (RowDef r in spec.rows.OrderBy(r => r.row))
                    list.Add(new JObject
                    {
                        ["row"] = r.row, ["id"] = r.id, ["piece"] = r.piece ?? "", ["kind"] = r.shader ?? "", ["wet"] = r.wet ?? "",
                        ["material"] = r.Kind, ["pull"] = r.pull,
                        ["replaces"] = new JArray(r.greybox ?? new string[0]), ["slots"] = new JArray(r.props ?? new string[0]),
                    });
                report["rowList"] = list;
            }
            return MCPJson.Ok(report);
        }
    }
}
