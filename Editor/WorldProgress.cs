using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace OTTLabs.Editor.World
{
    /// <summary>
    /// A progress bar for what blocks the editor. An endpoint that can take longer than a moment opens a scope, which
    /// shows the bar at once and takes it away when the call ends, however it ends; the loops inside report what
    /// they are at and how far. A scope inside a scope (a tool that calls another) shows in the same bar. Where a
    /// step only reads, the bar has a Cancel button, and the step asks Cancelled between its pieces.
    /// </summary>
    internal static class WorldProgress
    {
        // the endpoints that open a scope by themselves: the bar's title, and whether the step can be cancelled
        private static readonly Dictionary<string, (string title, bool cancelable)> Long = new Dictionary<string, (string, bool)>
        {
            ["world/atlas_report"] = ("Atlas report", false),
            ["world/atlas_build"] = ("Building the atlas", false),
            ["world/atlas_mesh"] = ("Putting a mesh on the atlas", false),
            ["world/atlas_apply"] = ("Putting the atlas on the scene", false),
            ["world/combine_plan"] = ("Static combine: what would merge", false),
            ["world/combine_apply"] = ("Static combine: merging the props", false),
            ["world/combine_revert"] = ("Static combine: putting the props back", false),
            ["world/combine_inspect"] = ("Static combine: a look into it", false),
            ["world/diet_meshes"] = ("Diet: the generated meshes", false),
            ["world/diet_mips"] = ("Diet: the scene's textures", false),
            ["world/shader_variants"] = ("Compiling a shader's variants", false),
            ["world/exposure_scan"] = ("Rain exposure: what the rain reaches", false),
            ["world/exposure_apply"] = ("Rain exposure: dry materials", false),
            ["world/release_gate"] = ("Release gate", true),
            ["world/lightmap_overlaps"] = ("Lightmaps: texels two places share", false),
            ["world/lightmap_texels"] = ("Lightmaps: the texels", false),
            ["world/lightmap_replay"] = ("Lightmaps: both atlas packers", false),
            ["world/lightmap_groups"] = ("Lightmaps: sizing the groups", false),
            ["world/light_meshes"] = ("Light meshes: the scene's list", false),
            ["world/light_volumes_report"] = ("Light volumes: the voxels", false),
            ["world/light_volumes_refill"] = ("Light volumes: refilling voxels", false),
            ["world/light_volumes_atlas"] = ("Light volumes: packing the atlas", false),
            ["world/light_volumes_coverage"] = ("Light volumes: where they light alone", false),
            ["world/light_volumes_probes"] = ("Light volumes: probes where needed", false),
            ["world/light_volumes_shaders"] = ("Light volumes: the shaders", false),
            ["world/light_volumes_setup"] = ("Light volumes: the set-up", false),
            ["world/occlusion_prepare"] = ("Occlusion: flags, stand-ins, area", false),
            ["world/occlusion_bake"] = ("Occlusion bake", false),
            ["world/occlusion_scan"] = ("False-cull scan", true),
            ["world/occlusion_inside"] = ("Occlusion: eyes inside solid architecture", false),
            ["world/occlusion_blockers"] = ("Occlusion: what stands between", false),
            ["world/probes_setup"] = ("Probes: the groups' set-up", false),
            ["world/probes_prepare"] = ("Probes: solid proxies", false),
            ["world/probes_restore"] = ("Probes: removing the proxies", false),
            ["world/probes_clean"] = ("Probes: removing probes inside geometry", false),
            ["world/rain_stop_maps"] = ("Rain: baking the stop maps", false),
            ["world/rain_tile_mesh"] = ("Rain: building the tile mesh", false),
            ["world/seen_scan"] = ("Never seen: scanning the spots", false),
            ["world/build_report"] = ("Size: the last build's report", false),
            ["world/size_groups"] = ("Size: what each group costs", false),
            ["world/size_compare"] = ("Size: two builds compared", false),
            ["world/renderer_inventory"] = ("Size: every renderer", false),
            ["world/vertex_ao_report"] = ("Vertex AO: the report", false),
            ["world/vertex_ao_apply"] = ("Vertex AO: baking", false),
            ["world/vertex_ao_revert"] = ("Vertex AO: reverting", false),
            ["world/vertex_ao_swap"] = ("Vertex AO: swapping", false),
            ["world/vertex_ao_stats"] = ("Vertex AO: a renderer or a place", false),
            ["world/wet_mask_bake"] = ("Wet mask: baking from the scene", false),
            ["world/upload_plan"] = ("Upload plan", false),
            ["world/sky_apply"] = ("Sky: on the scene", false),
            ["world/sky_bake"] = ("Sky: baking its reflection", false),
            ["world/sky_state"] = ("Sky: what its reflection holds", false),
            ["world/reflection_probes_setup"] = ("Reflection probes: the set-up", false),
            ["world/reflection_anchors"] = ("Reflection probes: which one a renderer mirrors", false),
            ["world/foliage_build"] = ("Foliage: the leaf meshes", false),
            ["world/foliage_sway"] = ("Foliage: the boxes against the wind", false),
            ["world/foliage_report"] = ("Foliage: what the meshes carry", false),
            ["world/mesh_cut"] = ("Mesh surgery: cutting boxes out of a mesh", false),
            ["world/mesh_split"] = ("Mesh surgery: splitting an object", false),
            ["world/mesh_split_proof"] = ("Mesh surgery: the proof of a split", false),
            ["world/hygiene_editoronly"] = ("Scene hygiene: what is bake time only", false),
            ["world/hygiene_referrers"] = ("Scene hygiene: who references an object", false),
            ["world/hygiene_inactive"] = ("Scene hygiene: inactive and unreferenced", false),
            ["world/hygiene_channels"] = ("Scene hygiene: the channels the shaders read", false),
        };

        private const string OpenKey = "OttLabs.WorldTools.ProgressOpen";
        private const double Every = 0.1;

        private sealed class Scope : IDisposable
        {
            public void Dispose() => End();
        }

        private static readonly Scope _scope = new Scope();
        private static readonly List<string> _titles = new List<string>();
        private static bool _cancelable, _cancelled;
        private static float _share;
        private static string _what = "";
        private static double _shown;

        /// <summary>The scope of an endpoint that is known to take long; nothing for any other.</summary>
        public static IDisposable ForEndpoint(string path) => Long.TryGetValue(path, out var entry) ? Begin(entry.title, entry.cancelable) : null;

        /// <summary>Opens a scope: the bar shows at once. Dispose it when the step ends.</summary>
        public static IDisposable Begin(string title, bool cancelable = false)
        {
            if (_titles.Count == 0)
            {
                _cancelable = cancelable;
                _cancelled = false;
                _share = 0f;
                SessionState.SetBool(OpenKey, true);
            }
            _titles.Add(title);
            _what = "";
            Show(true);
            return _scope;
        }

        /// <summary>
        /// What the step is at, and how far (0 to 1; below 0 keeps what the bar shows). Outside a scope it does
        /// nothing, so any loop may call it. The bar is drawn ten times a second at most; now draws it regardless.
        /// </summary>
        public static void Report(string what, float share = -1f, bool now = false)
        {
            if (_titles.Count == 0) return;
            _what = what ?? "";
            if (share >= 0f) _share = Mathf.Clamp01(share);
            Show(now);
        }

        /// <summary>True once Cancel was pressed in a scope that can be cancelled. The step then stops and says so.</summary>
        public static bool Cancelled => _titles.Count > 0 && _cancelled;

        public const string CancelledText = "Cancelled at the progress bar";

        private static void Show(bool now)
        {
            if (Application.isBatchMode) return;
            double t = EditorApplication.timeSinceStartup;
            if (!now && t - _shown < Every) return;
            _shown = t;
            string title = "World Tools: " + _titles[0];
            string info = _titles.Count > 1 ? _titles[_titles.Count - 1] + (_what.Length > 0 ? ": " + _what : "") : _what;
            if (_cancelable) _cancelled |= EditorUtility.DisplayCancelableProgressBar(title, info, _share);
            else EditorUtility.DisplayProgressBar(title, info, _share);
        }

        private static void End()
        {
            if (_titles.Count == 0) return;
            _titles.RemoveAt(_titles.Count - 1);
            _what = "";
            if (_titles.Count > 0) return;
            SessionState.SetBool(OpenKey, false);
            if (!Application.isBatchMode) EditorUtility.ClearProgressBar();
        }

        // a domain reload in the middle of a step forgets the scope: its bar would stay for good
        [InitializeOnLoadMethod]
        private static void AfterReload()
        {
            if (!SessionState.GetBool(OpenKey, false)) return;
            SessionState.SetBool(OpenKey, false);
            EditorUtility.ClearProgressBar();
        }
    }
}
