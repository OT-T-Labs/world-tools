using System;
using UnityEngine;

namespace OTTLabs.Editor.World
{
    /// <summary>
    /// What the atlas tools need to know of one world: the manifest that lists its pieces and rows, where the arrays,
    /// the table, the materials and the meshes are written, and the values of the atlas materials. One asset a world,
    /// anywhere under Assets.
    /// </summary>
    [CreateAssetMenu(menuName = "OTT Labs/World Tools/Atlas Settings", fileName = "World Atlas", order = 2002)]
    public sealed class WorldAtlasSettings : ScriptableObject
    {
        /// <summary>A material whose wet layer a row takes by name.</summary>
        [Serializable]
        public struct WetLayer
        {
            [Tooltip("The name a row of the manifest gives in \"wet\"")]
            public string name;
            [Tooltip("A material on OTT Labs/Wet Metal: its wet layer and wear become the row's")]
            public Material material;
        }

        /// <summary>A float of the atlas materials.</summary>
        [Serializable]
        public struct Value
        {
            [Tooltip("The property's name")]
            public string name;
            public float value;
        }

        /// <summary>The material a row of one kind starts from.</summary>
        [Serializable]
        public struct Kind
        {
            [Tooltip("The name a row of the manifest gives in \"shader\"")]
            public string name;
            [Tooltip("A row of this kind with a piece gets a material of its own: a copy of this one with the row's slices, tint, tiling and values")]
            public Material template;
            [Tooltip("Properties the build leaves as a row's material has them: what another tool writes there")]
            public string[] keeps;
        }

        [Header("What it is made from")]
        [Tooltip("The manifest: a JSON file with the classes, the pieces and the rows, relative to the project folder")]
        public string manifestPath = "";

        [Tooltip("Folder of the piece pictures: <id>_Albedo.png, <id>_MS.png, <id>_Normal.png, <id>_Emission.png")]
        public string piecesFolder = "";

        [Header("What is written")]
        [Tooltip("The first words of every asset the build writes: \"<name> Albedo A\", \"<name> Table\", \"<name> Wet\"")]
        public string atlasName = "World Atlas";

        [Tooltip("Asset folder of the arrays, the table and the list of what each array was built from")]
        public string textureFolder = "";

        [Tooltip("Asset folder of the atlas materials and the rows' own materials")]
        public string materialFolder = "";

        [Tooltip("Asset folder of the meshes world/atlas_apply writes")]
        public string meshFolder = "";

        [Tooltip("A row's own material is named this plus the row's id")]
        public string rowMaterialPrefix = "S ";

        [Header("Slices")]
        [Tooltip("The metal-gloss slices at half the size of their class")]
        public bool metallicAtHalf;

        [Tooltip("The normal slices at half size in the classes of this size and above (0: never)")]
        public int normalAtHalfFrom;

        [Header("The atlas materials")]
        [Tooltip("The wet layers the rows name")]
        public WetLayer[] wetLayers = new WetLayer[0];

        [Tooltip("A material the atlas materials take the shared properties from at every build (the wet layer's noise, its runs and rings, the dry boxes)")]
        public Material sharedFrom;

        [Tooltip("The properties taken from that material")]
        public string[] sharedProperties =
        {
            "_WetNoise", "_RivDrop", "_RivSpeed", "_RivStick", "_RivDry", "_RivPorous", "_RingCell", "_RingRate", "_RingLife", "_RingSize",
            "_Dry0Min", "_Dry0Max", "_Dry1Min", "_Dry1Max", "_Dry2Min", "_Dry2Max", "_Dry3Min", "_Dry3Max", "_Dry4Min", "_Dry4Max",
            "_Dry5Min", "_Dry5Max", "_Dry6Min", "_Dry6Max", "_Dry7Min", "_Dry7Max", "_Dry8Min", "_Dry8Max", "_Dry9Min", "_Dry9Max",
            "_Dry10Min", "_Dry10Max", "_DryVaultA", "_DryVaultB",
        };

        [Tooltip("Floats the build sets on the atlas materials. A toggle switches its keyword with it. What is not named here keeps the value the material has.")]
        public Value[] values = new Value[0];

        [Tooltip("GPU instancing on the atlas materials")]
        public bool instancing = true;

        [Header("The rows' own materials")]
        [Tooltip("The kinds of rows that get a material of their own, for surfaces drawn by a shader that reads one material's textures")]
        public Kind[] kinds = new Kind[0];

        [Tooltip("A JSON file {file, x0, z0, width, depth, rows[]}: a mask that lies top down over an area of the world, for the rows it names. Empty: none.")]
        public string areaMaskPath = "";

        [Header("Apply")]
        [Tooltip("Hierarchy paths of objects whose renderers take the rows' own materials: a slot whose material is named in a row's \"greybox\" gets that row's material")]
        public string[] surfaceRoots = new string[0];

        [Tooltip("Hierarchy paths of objects whose meshes go on the atlas: each slot becomes the row that names the slot's material in \"props\"")]
        public string[] meshRoots = new string[0];

        [Tooltip("The slot name whose row a slot without a row of its own takes under the mesh roots")]
        public string fallbackSlot = "";
    }
}
