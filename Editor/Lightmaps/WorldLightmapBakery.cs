using System;
using System.Linq;
using System.Reflection;
using OTTLabs.Editor.MCP;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace OTTLabs.Editor.World
{
    /// <summary>
    /// Bakery, reached by name: its lightmap group assets, the selector that puts a renderer into a group, its project
    /// settings and its xatlas packer. The package compiles without Bakery; Fault says what is missing.
    /// </summary>
    internal static class WorldLightmapBakery
    {
        // BakeryLightmapGroup.ftLMGroupMode
        public const int OwnUvs = 0, Packed = 1;
        // BakeryLightmapGroup.AtlasPacker
        public const int DefaultPacker = 0, XatlasPacker = 1, AutoPacker = 1000;
        // BakeryLightmapGroup.RenderMode and RenderDirMode: the scene's
        public const int Auto = 1000;

        public delegate IntPtr CreateAtlas();
        public delegate int AddUVMesh(IntPtr atlas, int vertexCount, IntPtr uv, int indexCount, int[] indices32, bool allowRotate);
        public delegate void Pack(IntPtr atlas, int attempts, float texelsPerUnit, int resolution, int maxChartSize, int padding, bool bruteForce, bool blockAlign);
        public delegate void Normalize(IntPtr atlas, int[] atlasSizes, bool preferDensity);
        public delegate int AtlasCount(IntPtr atlas);
        public delegate int MeshCount(IntPtr atlas, int meshIndex);
        public delegate void GetData(IntPtr atlas, int meshIndex, IntPtr outUV, IntPtr outRef, IntPtr outIndices);
        public delegate int Clear(IntPtr atlas);

        /// <summary>Bakery's xatlas library, bound once.</summary>
        public sealed class Xatlas
        {
            public CreateAtlas Create;
            public AddUVMesh AddUVMesh;
            public Pack Pack;
            public Normalize Normalize;
            public AtlasCount AtlasCount;
            public MeshCount VertexCount, IndexCount;
            public GetData GetData;
            public Clear Clear;
            public bool BruteForce = true;
        }

        private static bool _read;
        private static Type _selector, _group, _settings;
        private static FieldInfo _selectorGroup, _selectorActive;
        private static FieldInfo _groupMode, _groupPacker, _groupSize;
        private static Xatlas _xatlas;
        private static string _xatlasFault;

        private static void Read()
        {
            if (_read) return;
            _read = true;
            _selector = OTTLabsMCPEditorUtil.FindTypeInAll("BakeryLightmapGroupSelector");
            _group = OTTLabsMCPEditorUtil.FindTypeInAll("BakeryLightmapGroup");
            _settings = OTTLabsMCPEditorUtil.FindTypeInAll("BakeryProjectSettings");
            _selectorGroup = _selector?.GetField("lmgroupAsset");
            _selectorActive = _selector?.GetField("active");
            _groupMode = _group?.GetField("mode");
            _groupPacker = _group?.GetField("atlasPacker");
            _groupSize = _group?.GetField("resolution");
        }

        public static Type Selector { get { Read(); return _selector; } }
        public static Type Group { get { Read(); return _group; } }

        /// <summary>Null when Bakery's lightmap groups can be read, else what is missing.</summary>
        public static string Fault
        {
            get
            {
                Read();
                if (_selector == null || _group == null) return "Bakery is not in this project (no BakeryLightmapGroup or BakeryLightmapGroupSelector)";
                if (_selectorGroup == null || _selectorActive == null || _groupMode == null || _groupPacker == null || _groupSize == null)
                    return "This version of Bakery names its lightmap group's fields otherwise (lmgroupAsset, active, mode, atlasPacker, resolution)";
                return null;
            }
        }

        public static Component SelectorOf(Renderer r) => Selector == null ? null : r.GetComponent(Selector);

        /// <summary>The group a renderer's selector names, when the selector is on.</summary>
        public static Object GroupOf(Component selector, out bool active)
        {
            active = selector != null && (bool)_selectorActive.GetValue(selector);
            return selector == null ? null : _selectorGroup.GetValue(selector) as Object;
        }

        public static int Mode(Object group) => Convert.ToInt32(_groupMode.GetValue(group));
        public static int Packer(Object group) => Convert.ToInt32(_groupPacker.GetValue(group));
        public static int Size(Object group) => (int)_groupSize.GetValue(group);

        private static Object ProjectSettings()
        {
            Read();
            if (_settings == null) return null;
            return AssetDatabase.FindAssets("t:BakeryProjectSettings")
                .Select(g => AssetDatabase.LoadAssetAtPath(AssetDatabase.GUIDToAssetPath(g), _settings))
                .FirstOrDefault(q => q != null);
        }

        private static T Setting<T>(string field, T otherwise)
        {
            Object settings = ProjectSettings();
            FieldInfo f = settings == null ? null : _settings.GetField(field);
            return f != null && f.GetValue(settings) is T value ? value : otherwise;
        }

        /// <summary>Texels Bakery's own packer leaves round each rectangle.</summary>
        public static int DefaultPadding => Setting("texelPaddingForDefaultAtlasPacker", 3);
        public static int XatlasPadding => Setting("texelPaddingForXatlasAtlasPacker", 1);
        public static bool XatlasBlockAlign => Setting("alignToTextureBlocksWithXatlas", true);
        public static bool XatlasPreferDensity => Setting("alternativeScaleInLightmap", false);

        /// <summary>Bakery's xatlas library with the switch Bakery packs with, or null and the reason.</summary>
        public static Xatlas Packing(out string fault)
        {
            if (_xatlas == null && _xatlasFault == null) Bind();
            fault = _xatlasFault;
            return _xatlas;
        }

        private static void Bind()
        {
            Type lib = OTTLabsMCPEditorUtil.FindTypeInAll("xatlas");
            if (lib == null) { _xatlasFault = "Bakery's xatlas packer is not in this project"; return; }
            try
            {
                var x = new Xatlas
                {
                    Create = Bound<CreateAtlas>(lib, "xatlasCreateAtlas"),
                    AddUVMesh = Bound<AddUVMesh>(lib, "xatlasAddUVMesh"),
                    Pack = Bound<Pack>(lib, "xatlasPack"),
                    Normalize = Bound<Normalize>(lib, "xatlasNormalize"),
                    AtlasCount = Bound<AtlasCount>(lib, "xatlasGetAtlasCount"),
                    VertexCount = Bound<MeshCount>(lib, "xatlasGetVertexCount"),
                    IndexCount = Bound<MeshCount>(lib, "xatlasGetIndexCount"),
                    GetData = Bound<GetData>(lib, "xatlasGetData"),
                    Clear = Bound<Clear>(lib, "xatlasClear"),
                };
                FieldInfo brute = OTTLabsMCPEditorUtil.FindTypeInAll("ftBuildGraphics")?.GetField("bruteForce", BindingFlags.Public | BindingFlags.Static);
                if (brute != null) x.BruteForce = (bool)brute.GetValue(null);
                _xatlas = x;
            }
            catch (Exception ex)
            {
                _xatlasFault = "This version of Bakery calls its xatlas packer otherwise: " + ex.Message;
            }
        }

        private static T Bound<T>(Type lib, string method) where T : Delegate
        {
            MethodInfo m = lib.GetMethod(method, BindingFlags.Public | BindingFlags.Static);
            if (m == null) throw new MissingMethodException("xatlas." + method);
            return (T)Delegate.CreateDelegate(typeof(T), m);
        }
    }
}
