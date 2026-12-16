using UnityEngine;

namespace OTTLabs.Editor.World
{
    /// <summary>
    /// What the foliage steps need to know of one world: the model its plant generator writes, the material of the
    /// leaves, where the meshes and the scene's objects go, what must hold a plant, and how far the wind moves a
    /// leaf. One asset a world, anywhere under Assets.
    /// </summary>
    [CreateAssetMenu(menuName = "OTT Labs/World Tools/Foliage Settings", fileName = "World Foliage", order = 2017)]
    public sealed class WorldFoliageSettings : ScriptableObject
    {
        [Tooltip("The model whose meshes are the areas, one mesh an area. Each mesh carries four uv layers: uv0 the leaf sheet, uv1 the sway in metres and the phase, " +
                 "uv2 the root's x and z, uv3 the root's y and the kind.")]
        public GameObject model;

        [Tooltip("The material of every area. Its shader reads uv1 as four numbers: sway, phase, probe anchor, solid part.")]
        public Material material;

        [Tooltip("Hierarchy path of the scene object the areas lie under; it is made when missing")]
        public string root = "Foliage";

        [Tooltip("The folder under Assets the meshes are written to, one asset an area. A mesh there that no area names is deleted.")]
        public string meshFolder = "";

        [Header("What holds a plant")]
        [Tooltip("Kinds (uv3.y) that grow on a wall: a root without a collider within wallReach is left out with its triangles")]
        public int[] wallKinds = { 5 };

        [Tooltip("How near a wall must be to a root that grows on one, metres")]
        public float wallReach = 0.12f;

        [Tooltip("Kinds that stand on the ground: a root without a collider under it is left out with its triangles")]
        public int[] groundKinds = { 2 };

        [Tooltip("The ray that looks for ground starts this far over the root, metres")]
        public float groundAbove = 0.5f;

        [Tooltip("and ends this far under it")]
        public float groundBelow = 0.25f;

        [Tooltip("The layers whose colliders hold a plant")]
        public LayerMask solidLayers = ~0;

        [Tooltip("uv3.y is the kind plus this for a solid part (bark, a stem): the fourth number of uv1 is then 1")]
        public int solidFrom = 16;

        [Header("The wind")]
        [Tooltip("A mesh's box is wider than its vertices by this on every side, metres: the wind moves the leaves in the vertex shader")]
        public float swayPad = 0.4f;

        [Tooltip("The float property of the material that scales the wind")]
        public string windProperty = "_WindStrength";

        [Tooltip("The most the shader moves a vertex, in units of its sway weight times the wind's strength")]
        public float swayPeak = 1.47f;

        [Tooltip("The largest gain the weather puts on the wind")]
        public float strongestGain = 1.6f;

        [Header("The leaf sheet")]
        [Tooltip("Tiles across the sheet, for the count of triangles a tile")]
        public int sheetColumns = 4;

        [Tooltip("Tiles down the sheet")]
        public int sheetRows = 2;
    }
}
