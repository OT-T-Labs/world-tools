using UnityEngine;

namespace OTTLabs.Editor.World
{
    /// <summary>
    /// One baked wet mask of a world: which surfaces it belongs to, how it is laid out, and the numbers of its four
    /// channels (R moss, G rain exposure, B puddle depth, A nearness of a corner). One asset a mask, anywhere under
    /// Assets; a world with several masks names the asset in "settings".
    /// </summary>
    [CreateAssetMenu(menuName = "OTT Labs/World Tools/Wet Mask Settings", fileName = "World Wet Mask", order = 2006)]
    public sealed class WorldWetMaskSettings : ScriptableObject
    {
        /// <summary>How a point of a surface finds its texel.</summary>
        public enum Mapping
        {
            /// <summary>The mesh's first uv set.</summary>
            Uv0,
            /// <summary>The mesh's second uv set (the lightmap's).</summary>
            Uv1,
            /// <summary>World x and z over the settings' area, seen from above.</summary>
            WorldXZ,
        }

        [Header("The mask")]
        [Tooltip("Where the mask is written (a .png path). Under Assets it is imported as a data map; elsewhere it is only a file, for a check.")]
        public string path = "";

        [Tooltip("Side of the mask in texels")]
        public int size = 2048;

        [Tooltip("How a point of a surface finds its texel")]
        public Mapping mapping = Mapping.Uv0;

        [Tooltip("For the mapping from above: the area in world metres. x and y are the least x and z, width and height the spans along x and z.")]
        public Rect area = new Rect(-50f, -50f, 100f, 100f);

        [Tooltip("Hierarchy paths of the surfaces that read the mask: a mesh renderer at a path, or every one under it")]
        public string[] targets = new string[0];

        [Tooltip("Only the parts of the surfaces drawn by one of these materials read the mask. Empty: every part.")]
        public Material[] onlyMaterials = new Material[0];

        [Tooltip("Texels the mask grows past the edges of its surfaces, for bilinear reads and mips")]
        public int dilate = 12;

        [Header("Rain exposure (G)")]
        [Tooltip("The rain settings: the winds of their material, their list of what stops rain and their top height. Empty: the only rain settings asset in the project.")]
        public WorldRainSettings rain;

        [Tooltip("Size of a cell of the rain's height buffers, metres. A buffer covers the mask's surfaces once for each of eight rain directions.")]
        public float cell = 0.04f;

        [Tooltip("How far the six directions round the calm wind lie from it, metres of drift a metre of fall")]
        public float cone = 0.12f;

        [Header("Corners (A)")]
        [Tooltip("A floor texel within this distance of a wall is in a corner, metres")]
        public float floorCorner = 0.3f;

        [Tooltip("A wall texel within this height over a floor is at the wall's foot, metres")]
        public float wallFoot = 0.35f;

        [Tooltip("Wall feet count below this world height only")]
        public float wallFootBelow = 100000f;

        [Tooltip("Hierarchy paths of what makes corners. Empty: every solid near the mask's surfaces.")]
        public string[] cornerPaths = new string[0];

        [Header("Moss (R)")]
        [Tooltip("A JSON file {sources: [{x, y, z, radius, down, weight}]} of where moss starts: a plant's root, a leaf on a wall, a planter's foot. down stretches a source downward (water runs down a wall). Relative to the project folder; empty: none.")]
        public string mossSourcesPath = "";

        [Tooltip("Moss out of corners")]
        public float cornerMoss = 1.1f;

        [Tooltip("Moss in patches on exposed floors above ledgeAbove")]
        public float ledgeMoss = 0.55f;

        [Tooltip("Exposed floors above this world height count as ledges")]
        public float ledgeAbove = 0.5f;

        [Tooltip("Moss in stray patches on exposed walls")]
        public float wallMoss = 0.3f;

        [Header("Puddles (B)")]
        [Tooltip("Distance between pools, metres")]
        public float poolPeriod = 7.5f;

        [Tooltip("Size of the ragged outline of a pool, metres")]
        public float raggedPeriod = 2.2f;

        [Tooltip("The depth every exposed floor starts from: about a fifth of an open floor floods at water level 0.5 with 0.36")]
        public float puddleBase = 0.36f;

        [Tooltip("A PNG in the mask's layout that says where water stood (dried stains); relative to the project folder; empty: none")]
        public string stainsPath = "";

        [Tooltip("The channel of the stains picture that holds them: 0 red, 1 green, 2 blue, 3 alpha")]
        public int stainsChannel = 3;

        [Tooltip("The value of that channel from which a stain counts")]
        public float stainsFrom = 0.62f;

        [Tooltip("The span of values over which a stain grows to its full weight")]
        public float stainsRange = 0.25f;

        [Tooltip("A JSON file {lowSpots: [{x, z, radius}]} of hollows in the ground where water stands; relative to the project folder; empty: none")]
        public string lowSpotsPath = "";

        [Tooltip("How much depth a low spot adds at its middle")]
        public float lowSpotDepth = 0.45f;
    }
}
