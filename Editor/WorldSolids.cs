using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace OTTLabs.Editor.World
{
    /// <summary>
    /// What counts as solid geometry for a point of light: a probe or a voxel inside it holds no light anyone reads.
    /// The tools that judge probes and voxels share this one rule.
    /// </summary>
    internal static class WorldSolids
    {
        public static string PathOf(Transform t) => t.parent == null ? t.name : PathOf(t.parent) + "/" + t.name;

        public static bool EditorOnly(Transform t)
        {
            for (; t != null; t = t.parent) if (t.CompareTag("EditorOnly")) return true;
            return false;
        }

        /// <summary>No material of the renderer is transparent, cut out or drawn late, and it has at least one.</summary>
        public static bool Opaque(Renderer r)
        {
            foreach (Material m in r.sharedMaterials)
            {
                if (m == null) continue;
                string type = m.GetTag("RenderType", true, "");
                if (type == "Transparent" || type == "TransparentCutout" || type == "Fade" || m.renderQueue >= 2900) return false;
            }
            return r.sharedMaterials.Any(m => m != null);
        }

        // a mesh that emits into the bake is a lamp's light, not a body
        private static bool IsEmitter(Renderer r) => r.GetComponent("BakeryLightMesh") != null;

        /// <summary>
        /// The active, enabled, opaque mesh renderers that touch a box: not under an EditorOnly tag, no light mesh, not
        /// under one of the roots left out.
        /// </summary>
        public static List<MeshRenderer> In(Bounds box, ICollection<string> skipRoots)
        {
            var list = new List<MeshRenderer>();
            foreach (MeshRenderer r in Object.FindObjectsByType<MeshRenderer>(FindObjectsInactive.Exclude, FindObjectsSortMode.InstanceID))
            {
                if (!r.enabled || !box.Intersects(r.bounds) || EditorOnly(r.transform) || IsEmitter(r) || !Opaque(r)) continue;
                var filter = r.GetComponent<MeshFilter>();
                if (filter == null || filter.sharedMesh == null) continue;
                if (skipRoots != null && skipRoots.Contains(r.transform.root.name)) continue;
                list.Add(r);
            }
            return list;
        }
    }
}
