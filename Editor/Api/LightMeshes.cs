using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace OTTLabs.WorldTools
{
    /// <summary>
    /// Bakery light meshes for a world's builders: ONE renderer that holds only the emitting faces, a Bakery/Light
    /// material, a BakeryLightMesh, no lightmap group (Bakery never lightmaps a light mesh, it gets an area-light id
    /// instead) and an MLP Light, so that Magic Light Probes traces from the mesh itself.
    /// Why not an emissive face on a lit material: emission enters the bake only through the bounce (noisy for thin
    /// strips), needs lightmap space and is multiplied by the scene's emissive boost; a light mesh is none of that.
    /// Bakery and Magic Light Probes are reached by name: this compiles without them, and each call says when one
    /// is missing.
    /// </summary>
    public static class LightMeshes
    {
        public const string LightShader = "Bakery/Light";
        /// <summary>The most samples a light mesh keeps after a call, far and near.</summary>
        public static int MaxSamples = 256;
        /// <summary>BakeryLightMesh.samples ("Samples Far") of a new light mesh: points spread over the whole mesh.</summary>
        public static int SamplesFar = 128;
        /// <summary>BakeryLightMesh.samples2 ("Samples Near") of a new light mesh: hemisphere rays close to the mesh.</summary>
        public static int SamplesNear = 64;
        // Contribute GI keeps the mesh in Bakery's export for its self shadow; it still gets no lightmap space
        private const StaticEditorFlags Flags = StaticEditorFlags.ContributeGI | StaticEditorFlags.OccludeeStatic | StaticEditorFlags.BatchingStatic | StaticEditorFlags.ReflectionProbeStatic;
        private const BindingFlags Fields = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        private static readonly Dictionary<string, Type> _types = new Dictionary<string, Type>();

        // ------------------------------------------------------------------ the two tools' types, by name

        private static Type Find(string fullName)
        {
            if (_types.TryGetValue(fullName, out Type known)) return known;
            Type found = null;
            foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                found = assembly.GetType(fullName, false);
                if (found != null) break;
            }
            _types[fullName] = found;
            return found;
        }

        private static Type LightMeshType => Find("BakeryLightMesh");
        private static Type SelectorType => Find("BakeryLightmapGroupSelector");
        private static Type PointLightType => Find("BakeryPointLight");
        private static Type MlpLightType => Find("MagicLightProbes.MLPLight");
        private static Type MlpVolumeType => Find("MagicLightProbes.MagicLightProbes");
        private static Type MlpTracePointType => Find("MagicLightProbes.MLPTracePoint");

        private static FieldInfo Field(object o, string name)
        {
            FieldInfo f = o.GetType().GetField(name, Fields);
            if (f == null) throw new MissingFieldException(o.GetType().Name, name);
            return f;
        }

        private static T Get<T>(object o, string name) => (T)Field(o, name).GetValue(o);

        private static void Set(object o, string name, object value)
        {
            FieldInfo f = Field(o, name);
            if (value is string word && f.FieldType.IsEnum) value = Enum.Parse(f.FieldType, word);
            f.SetValue(o, value);
        }

        // ------------------------------------------------------------------ setup

        /// <summary>
        /// A Bakery/Light material: colour x intensity is what the emitter shows. A material that already carries
        /// the shader keeps the values tuned on it (force: a new asset). What a lit shader left is always cleared:
        /// Bakery exports emission for every material whose keywords hold _EMISSION, so a stale keyword would make
        /// the light mesh shine a second time through the bounce.
        /// </summary>
        public static string LightMaterial(Material mat, Color color, float intensity, bool force)
        {
            Shader sh = Shader.Find(LightShader);
            if (sh == null) return "missing shader " + LightShader;
            bool fresh = force || mat.shader != sh;
            if (fresh)
            {
                mat.shader = sh;
                mat.SetColor("_Color", color); mat.SetFloat("intensity", intensity); mat.SetTexture("_MainTex", null);
            }
            mat.shaderKeywords = new string[0];
            mat.SetColor("_EmissionColor", Color.black);
            mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.EmissiveIsBlack;
            mat.renderQueue = -1;
            EditorUtility.SetDirty(mat);
            return string.Format(IC, "{0} {1} #{2} x{3}", mat.name, fresh ? "set to Bakery/Light" : "kept", Hex(mat.GetColor("_Color")), mat.GetFloat("intensity"));
        }

        private static void Cap(Component lm)
        {
            Set(lm, "samples", Mathf.Min(Get<int>(lm, "samples"), MaxSamples));
            Set(lm, "samples2", Mathf.Min(Get<int>(lm, "samples2"), MaxSamples));
            Set(lm, "samples2_previous", Get<int>(lm, "samples2"));
        }

        /// <summary>
        /// One renderer becomes a light mesh: no lightmap group, the Bakery/Light material, a BakeryLightMesh, an MLP
        /// Light with trace points. lightColor and lightIntensity are written when the BakeryLightMesh is made and
        /// kept afterwards (they are tuned in the inspector); the sample caps hold after every call.
        /// materialIntensity is the look of the mesh when its material is set to Bakery/Light here.
        /// </summary>
        public static string Configure(GameObject go, Color lightColor, float lightIntensity, float materialIntensity)
        {
            var mr = go.GetComponent<MeshRenderer>(); var mf = go.GetComponent<MeshFilter>();
            if (mr == null || mf == null || mf.sharedMesh == null) return go.name + ": no mesh, light mesh not configured\n";
            if (LightMeshType == null) return go.name + ": Bakery is not in the project (no BakeryLightMesh), light mesh not configured\n";
            var sb = new StringBuilder();
            Component sel = SelectorType != null ? go.GetComponent(SelectorType) : null;
            if (sel != null) Object.DestroyImmediate(sel);
            GameObjectUtility.SetStaticEditorFlags(go, Flags);
            mr.receiveGI = ReceiveGI.Lightmaps; mr.shadowCastingMode = ShadowCastingMode.On;
            mr.lightProbeUsage = LightVolumeCoverage.Usage(mr); mr.reflectionProbeUsage = ReflectionProbeUsage.BlendProbes;
            mr.probeAnchor = null;
            foreach (Material m in mr.sharedMaterials.Where(m => m != null).Distinct())
                sb.Append(" | material " + LightMaterial(m, lightColor, materialIntensity, false));
            Component lm = go.GetComponent(LightMeshType);
            bool fresh = lm == null;
            if (fresh)
            {
                lm = go.AddComponent(LightMeshType);
                Set(lm, "color", lightColor); Set(lm, "intensity", lightIntensity); Set(lm, "texture", null); Set(lm, "cutoff", 100f);
                Set(lm, "selfShadow", true); Set(lm, "bakeToIndirect", true); Set(lm, "shadowmask", false); Set(lm, "bitmask", 1); Set(lm, "indirectIntensity", 1f);
                Set(lm, "samples", SamplesFar); Set(lm, "samples2", SamplesNear);
                Set(lm, "UID", Guid.NewGuid().GetHashCode());
            }
            Cap(lm);
            EditorUtility.SetDirty(lm);
            sb.Insert(0, string.Format(IC, "light mesh {0}: {1} #{2} x{3} far {4} near {5}", go.name, fresh ? "created" : "kept",
                Hex(Get<Color>(lm, "color")), Get<float>(lm, "intensity"), Get<int>(lm, "samples"), Get<int>(lm, "samples2")));
            sb.Append(" | " + InitMLP(go));
            EditorUtility.SetDirty(go);
            return sb.AppendLine().ToString();
        }

        /// <summary>
        /// A pane that shines by its own picture and is the light it gives a bake: a light mesh with the picture as
        /// its texture, on the renderer as it is. Its material is not touched and the object is not made static, so
        /// it is no geometry of the bake and its glow counts once. texture: the picture; none gives a plain light of
        /// the colour.
        /// </summary>
        public static string ConfigurePane(GameObject go, Color color, float intensity, float cutoff, Texture2D texture)
        {
            var mr = go.GetComponent<MeshRenderer>(); var mf = go.GetComponent<MeshFilter>();
            if (mr == null || mf == null || mf.sharedMesh == null) return go.name + ": no mesh";
            if (LightMeshType == null) return go.name + ": Bakery is not in the project (no BakeryLightMesh)";
            Component lm = go.GetComponent(LightMeshType);
            if (lm == null)
            {
                lm = go.AddComponent(LightMeshType);
                Set(lm, "UID", Guid.NewGuid().GetHashCode());
                Set(lm, "samples", SamplesFar); Set(lm, "samples2", SamplesNear);
            }
            Set(lm, "color", color); Set(lm, "intensity", intensity); Set(lm, "cutoff", cutoff); Set(lm, "texture", texture);
            Set(lm, "selfShadow", false); Set(lm, "bakeToIndirect", true); Set(lm, "shadowmask", false); Set(lm, "bitmask", 1); Set(lm, "indirectIntensity", 1f);
            Cap(lm);
            mr.shadowCastingMode = ShadowCastingMode.Off;
            EditorUtility.SetDirty(lm);
            return go.name + (texture != null ? " by " + texture.name : " plain") + " | " + InitMLP(go);
        }

        /// <summary>The emission map of a renderer's first material, the picture a pane on a lit shader shines by.</summary>
        public static Texture2D EmissionMapOf(Renderer renderer)
        {
            Material mat = renderer != null ? renderer.sharedMaterial : null;
            return mat != null && mat.HasProperty("_EmissionMap") ? mat.GetTexture("_EmissionMap") as Texture2D : null;
        }

        /// <summary>
        /// The MLP Light of a mesh light, as Magic Light Probes' own inspector builds it: parent volume = the one
        /// that contains the object's position, layer = that volume's first collision layer, Mesh, accurate trace,
        /// Auto, and as trace points the mesh's unique vertices thinned to more than 1 - accuracy / 10 metres apart,
        /// children named "(name) - Trace Point N". Without them the light is traced as one point at the world's
        /// origin. lastTracePointSize = tracePointSize keeps the inspector from making them anew.
        /// </summary>
        public static string InitMLP(GameObject go)
        {
            var mf = go.GetComponent<MeshFilter>();
            if (mf == null || mf.sharedMesh == null) return "MLP: no mesh";
            if (MlpLightType == null || MlpVolumeType == null || MlpTracePointType == null) return "MLP: Magic Light Probes is not in the project";
            Component vol = FindVolume(go.transform.position);
            if (vol == null) return "MLP: no Magic Light Probes volume contains " + V(go.transform.position);
            Component m = go.GetComponent(MlpLightType);
            if (m == null) m = go.AddComponent(MlpLightType);
            var tracePoints = Get<IList>(m, "tracePoints");
            var tracePointsData = Get<IList>(m, "tracePointsData");
            foreach (object tp in tracePoints) if (tp as GameObject != null) Object.DestroyImmediate((GameObject)tp);
            for (int i = go.transform.childCount - 1; i >= 0; i--)
            {
                Transform c = go.transform.GetChild(i);
                if (c.name.StartsWith(go.name + " - Trace Point")) Object.DestroyImmediate(c.gameObject);
            }
            tracePoints.Clear(); tracePointsData.Clear();
            int layer = Get<int>(vol, "firstCollisionLayer");
            Set(m, "parentGameObject", go); Set(m, "parentVolume", vol); go.layer = layer;
            Set(m, "targetLight", null);
            Set(m, "lightType", "Mesh"); Set(m, "lastLightType", "Mesh");
            Set(m, "lightMode", LightmapBakeType.Baked);
            Set(m, "tracePointSettingType", "Auto");
            int accuracy = Mathf.Clamp(Get<int>(m, "accuracy"), 1, 10);
            Set(m, "accuracy", accuracy); Set(m, "lastAccuracy", accuracy);
            Set(m, "tracePointSize", 0.1f); Set(m, "lastTracePointSize", 0.1f);
            Set(m, "accurateTrace", true); Set(m, "customTracePoints", false); Set(m, "resetEditor", true);
            if (Get<float>(m, "angle") < 1f) Set(m, "angle", 1f);
            if (Get<float>(m, "range") < 0f) Set(m, "range", 0f);
            Set(m, "position", go.transform.position); Set(m, "forward", go.transform.forward);
            float minDist = 1f - accuracy / 10f;
            var kept = new List<Vector3>();
            foreach (Vector3 v in mf.sharedMesh.vertices.Distinct())
                if (kept.All(k => Vector3.Distance(v, k) > minDist)) kept.Add(v);
            foreach (Vector3 p in kept)
            {
                var tp = new GameObject(go.name + " - Trace Point " + (tracePoints.Count + 1));
                tp.transform.SetParent(go.transform, false);
                tp.transform.position = go.transform.TransformPoint(p);
                tp.transform.localRotation = Quaternion.identity;
                tp.layer = layer;
                tracePoints.Add(tp);
                object data = Activator.CreateInstance(MlpTracePointType);
                Set(data, "position", tp.transform.position); Set(data, "forward", tp.transform.forward); Set(data, "name", tp.name); Set(data, "pointGameObject", tp);
                tracePointsData.Add(data);
            }
            EditorUtility.SetDirty(m);
            return string.Format(IC, "MLP {0} trace points in {1}", tracePoints.Count, vol.name);
        }

        private static Component FindVolume(Vector3 pos)
        {
            var all = Resources.FindObjectsOfTypeAll(MlpVolumeType).Cast<Component>()
                .Where(v => v.gameObject.scene.IsValid() && v.hideFlags == HideFlags.None).ToList();
            return FindVolume(all, pos);
        }

        private static Component FindVolume(IEnumerable<Component> list, Vector3 pos)
        {
            foreach (Component v in list)
            {
                var probesVolume = Get<GameObject>(v, "probesVolume");
                if (!v.gameObject.activeInHierarchy || probesVolume == null) continue;
                var r = probesVolume.GetComponent<MeshRenderer>();
                if (r == null || !r.bounds.Contains(pos)) continue;
                var inner = Get<IList>(v, "innerVolumesObjects");
                Component found = inner.Count > 0 ? FindVolume(inner.Cast<Component>(), pos) : null;
                return found != null ? found : v;
            }
            return null;
        }

        // ------------------------------------------------------------------ reports

        private static string PathOf(Transform t) { string s = t.name; while (t.parent != null) { t = t.parent; s = t.name + "/" + s; } return s; }
        private static string Hex(Color c) => ColorUtility.ToHtmlStringRGB(c);
        private static string V(Vector3 v) => string.Format(IC, "({0:F2},{1:F2},{2:F2})", v.x, v.y, v.z);

        private static string RendererInfo(GameObject go)
        {
            var mr = go.GetComponent<MeshRenderer>();
            if (mr == null) return "no MeshRenderer";
            var mf = go.GetComponent<MeshFilter>();
            Component sel = SelectorType != null ? go.GetComponent(SelectorType) : null;
            var group = sel != null ? Get<Object>(sel, "lmgroupAsset") : null;
            string mats = string.Join(",", mr.sharedMaterials.Select(m => m == null ? "null" : m.name + "<" + m.shader.name + ">"));
            return string.Format(IC, "mats [{0}] flags {1} gi {2} shadows {3} lmIndex {4} scale {5} probes {6} group {7} layer {8} tris {9} bounds {10}..{11}",
                mats, GameObjectUtility.GetStaticEditorFlags(go), mr.receiveGI, mr.shadowCastingMode, mr.lightmapIndex, mr.scaleInLightmap,
                mr.lightProbeUsage, group != null ? group.name : "-", LayerMask.LayerToName(go.layer),
                mf != null && mf.sharedMesh != null ? mf.sharedMesh.triangles.Length / 3 : 0, V(mr.bounds.min), V(mr.bounds.max));
        }

        private static string MlpInfo(GameObject go)
        {
            Component m = MlpLightType != null ? go.GetComponent(MlpLightType) : null;
            if (m == null) return "no MLPLight";
            var points = Get<IList>(m, "tracePoints");
            var parent = Get<Component>(m, "parentVolume");
            return string.Format(IC, "MLP {0} {1} accurate {2} setting {3} accuracy {4} size {5} points {6}/{7} volume {8} range {9} mode {10}",
                Get<object>(m, "lightType"), Get<object>(m, "calculationMode"), Get<bool>(m, "accurateTrace"), Get<object>(m, "tracePointSettingType"), Get<int>(m, "accuracy"),
                Get<float>(m, "tracePointSize"), points.Cast<object>().Count(p => p as GameObject != null), Get<IList>(m, "tracePointsData").Count,
                parent != null ? parent.name : "none", Get<float>(m, "range"), Get<object>(m, "lightMode"));
        }

        /// <summary>Every light mesh and every MLP Light of the scene, with the volumes; filter: a part of the path.</summary>
        public static string Report(string filter)
        {
            var sb = new StringBuilder();
            if (LightMeshType == null) return "Bakery is not in the project (no BakeryLightMesh)";
            foreach (Component lm in Object.FindObjectsOfType(LightMeshType, true).Cast<Component>().OrderBy(l => PathOf(l.transform)))
            {
                string p = PathOf(lm.transform);
                if (!string.IsNullOrEmpty(filter) && p.IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0) continue;
                sb.AppendLine(string.Format(IC, "{0} | active {1} | light #{2} x{3} far {4} near {5} cutoff {6} selfShadow {7} toIndirect {8} bitmask {9} indirect {10} UID {11}",
                    p, lm.gameObject.activeInHierarchy && ((Behaviour)lm).enabled, Hex(Get<Color>(lm, "color")), Get<float>(lm, "intensity"), Get<int>(lm, "samples"), Get<int>(lm, "samples2"),
                    Get<float>(lm, "cutoff"), Get<bool>(lm, "selfShadow"), Get<bool>(lm, "bakeToIndirect"), Get<int>(lm, "bitmask"), Get<float>(lm, "indirectIntensity"), Get<int>(lm, "UID")));
                sb.AppendLine("    " + RendererInfo(lm.gameObject));
                Material mat = lm.GetComponent<MeshRenderer>() != null ? lm.GetComponent<MeshRenderer>().sharedMaterial : null;
                if (mat != null && mat.HasProperty("intensity"))
                    sb.AppendLine(string.Format(IC, "    material #{0} x{1}", Hex(mat.GetColor("_Color")), mat.GetFloat("intensity")));
                sb.AppendLine("    " + MlpInfo(lm.gameObject));
            }
            if (MlpLightType != null)
                foreach (Component m in Object.FindObjectsOfType(MlpLightType, true).Cast<Component>().Where(m => m.GetComponent(LightMeshType) == null))
                {
                    string p = PathOf(m.transform);
                    if (!string.IsNullOrEmpty(filter) && p.IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0) continue;
                    sb.AppendLine(p + " | " + MlpInfo(m.gameObject));
                }
            if (MlpVolumeType != null)
                foreach (Component v in Object.FindObjectsOfType(MlpVolumeType, true).Cast<Component>())
                {
                    var probesVolume = Get<GameObject>(v, "probesVolume");
                    MeshRenderer r = probesVolume != null ? probesVolume.GetComponent<MeshRenderer>() : null;
                    sb.AppendLine(string.Format(IC, "volume {0}: firstCollisionLayer {1} bounds {2} inner {3}", PathOf(v.transform), Get<int>(v, "firstCollisionLayer"),
                        r != null ? V(r.bounds.min) + ".." + V(r.bounds.max) : "?", Get<IList>(v, "innerVolumesObjects").Count));
                }
            return sb.ToString();
        }

        /// <summary>
        /// The baked light-probe light at a point, interpolated as for a probe-lit renderer, and the nearest probes:
        /// L0 and the irradiance an upward, a downward and four level normals see, linear.
        /// </summary>
        public static string ProbeAt(float x, float y, float z, int nearest)
        {
            var p = new Vector3(x, y, z);
            var sb = new StringBuilder();
            LightProbes.GetInterpolatedProbe(p, null, out SphericalHarmonicsL2 sh);
            sb.AppendLine("interpolated at " + V(p) + ": " + ShInfo(sh));
            LightProbes lp = LightmapSettings.lightProbes;
            if (lp == null) return sb.AppendLine("no light probes").ToString();
            Vector3[] pos = lp.positions; SphericalHarmonicsL2[] baked = lp.bakedProbes;
            foreach (int i in Enumerable.Range(0, pos.Length).OrderBy(i => (pos[i] - p).sqrMagnitude).Take(nearest))
                sb.AppendLine(string.Format(IC, "  probe {0} at {1} d {2:F2}: {3}", i, V(pos[i]), (pos[i] - p).magnitude, ShInfo(baked[i])));
            return sb.ToString();
        }

        private static string ShInfo(SphericalHarmonicsL2 sh)
        {
            var dirs = new[] { Vector3.up, Vector3.down, Vector3.forward, Vector3.back, Vector3.right, Vector3.left };
            var cols = new Color[dirs.Length];
            sh.Evaluate(dirs, cols);
            return string.Format(IC, "L0 ({0:F3},{1:F3},{2:F3}) up {3:F3} down {4:F3} +z {5:F3} -z {6:F3} +x {7:F3} -x {8:F3}",
                sh[0, 0], sh[1, 0], sh[2, 0], cols[0].grayscale, cols[1].grayscale, cols[2].grayscale, cols[3].grayscale, cols[4].grayscale, cols[5].grayscale);
        }

        /// <summary>Bakery point lights, light meshes and emissive renderers in a box of world space: what lights a room.</summary>
        public static string LightsInBox(float x0, float y0, float z0, float x1, float y1, float z1)
        {
            var box = new Bounds(); box.SetMinMax(new Vector3(x0, y0, z0), new Vector3(x1, y1, z1));
            var sb = new StringBuilder();
            if (PointLightType != null)
                foreach (Component pl in Object.FindObjectsOfType(PointLightType, true).Cast<Component>())
                {
                    if (!box.Contains(pl.transform.position)) continue;
                    var ul = pl.GetComponent<Light>();
                    sb.AppendLine(string.Format(IC, "point {0} at {1} #{2} x{3} cutoff {4} samples {5} active {6} unityLight {7}", PathOf(pl.transform), V(pl.transform.position),
                        Hex(Get<Color>(pl, "color")), Get<float>(pl, "intensity"), Get<float>(pl, "cutoff"), Get<int>(pl, "samples"),
                        pl.gameObject.activeInHierarchy && ((Behaviour)pl).enabled, ul == null ? "-" : ul.enabled.ToString()));
                }
            foreach (MeshRenderer r in Object.FindObjectsOfType<MeshRenderer>(true))
            {
                if (!box.Intersects(r.bounds)) continue;
                bool lightMesh = LightMeshType != null && r.GetComponent(LightMeshType) != null;
                var emi = r.sharedMaterials.Where(m => m != null && (m.shader.name == LightShader ||
                    (m.HasProperty("_EmissionColor") && m.IsKeywordEnabled("_EMISSION") && m.GetColor("_EmissionColor").maxColorComponent > 0.01f))).ToList();
                if (!lightMesh && emi.Count == 0) continue;
                sb.AppendLine(string.Format(IC, "{0} {1} | emissive [{2}]", lightMesh ? "lightmesh" : "emissive", PathOf(r.transform),
                    string.Join(",", emi.Select(m => m.name + (m.shader.name == LightShader ? "<Bakery/Light>" : " e" + Hex(m.GetColor("_EmissionColor")) + " x" + m.GetColor("_EmissionColor").maxColorComponent.ToString("F2", IC))))));
            }
            return sb.ToString();
        }
    }
}
