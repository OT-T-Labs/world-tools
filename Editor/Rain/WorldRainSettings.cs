using System;
using UnityEngine;

namespace OTTLabs.Editor.World
{
    /// <summary>
    /// What the rain tools need to know of one world: the rain material and its renderers, the drops of the tile mesh,
    /// and the two areas whose stop maps are baked. One asset a world, anywhere under Assets.
    /// </summary>
    [CreateAssetMenu(menuName = "OTT Labs/World Tools/Rain Settings", fileName = "World Rain", order = 2000)]
    public sealed class WorldRainSettings : ScriptableObject
    {
        /// <summary>One set of drops of the tile mesh. The shader reads at most three sets.</summary>
        [Serializable]
        public struct DropSet
        {
            [Tooltip("Drops in the set")]
            public int count;
            [Tooltip("Side of the tile the set repeats in, metres")]
            public float tile;
            [Tooltip("Height of the window the drops fall through, metres")]
            public float height;
            [Tooltip("Distance from the camera at which the set starts to fade in, metres (0: no fade in)")]
            public float fadeInFrom;
            [Tooltip("Distance from the camera at which the set is fully in, metres")]
            public float fadeInTo;
        }

        [Header("Rain")]
        [Tooltip("The rain's material, on OTT Labs/Rain Streaks. The bakes write the stop maps and the drop sets into it.")]
        public Material material;

        [Tooltip("Hierarchy paths of the renderers that draw the rain. They take the tile mesh.")]
        public string[] renderers = new string[0];

        [Header("Tile mesh")]
        [Tooltip("Where the tile mesh is written (an .asset path)")]
        public string tileMeshPath = "";

        [Tooltip("The drop sets, nearest first. A dense set close to the camera, a wide one, and a sparse ring that fades in beyond them.")]
        public DropSet[] sets =
        {
            new DropSet { count = 5000, tile = 24f, height = 16f },
            new DropSet { count = 40000, tile = 60f, height = 32f },
            new DropSet { count = 16000, tile = 104f, height = 32f, fadeInFrom = 24f, fadeInTo = 30f },
        };

        [Tooltip("Seed of the drops' places. The same seed and sets give the same mesh.")]
        public int seed = 20261002;

        [Header("Stop maps")]
        [Tooltip("Where the near stop map is written (an .asset path)")]
        public string nearMapPath = "";

        [Tooltip("The near area in world metres: x and y are the least x and z, width and height the spans along x and z. Leave a margin for the slant of the strongest wind.")]
        public Rect nearArea = new Rect(-50f, -50f, 100f, 100f);

        [Tooltip("Size of a texel of the near map, metres")]
        public float nearTexel = 0.25f;

        [Tooltip("Where the far stop map is written (an .asset path)")]
        public string farMapPath = "";

        [Tooltip("The far area in world metres, as the near one. Outside both areas nothing stops the rain.")]
        public Rect farArea = new Rect(-600f, -600f, 1200f, 1200f);

        [Tooltip("Size of a texel of the far map, metres")]
        public float farTexel = 2f;

        [Tooltip("World height the bake looks down from, metres. What lies above it stops no rain.")]
        public float top = 30f;

        [Tooltip("World height the bake looks down to, metres")]
        public float bottom = -30f;

        [Header("What stops no rain")]
        [Tooltip("Shaders whose surfaces let the rain through: what moves, glows, is fog, or is foliage (leaves would punch dry dots).")]
        public string[] skipShaders =
        {
            "OTT Labs/Rain Streaks", "OTT Labs/Rooftop Fog", "OTT Labs/City Traffic", "OTT Labs/City Traffic Glow",
            "OTT Labs/City Hologram", "OTT Labs/Neon Sign", "OTT Labs/Foliage", "OTT Labs/Stencil Mark",
            "OTT Labs/Shower Water", "OTT Labs/Bath Steam", "FX/MirrorReflection", "VRChat/Mobile/MirrorReflection",
        };

        [Tooltip("Names of root objects that are left out as a whole")]
        public string[] skipRoots = new string[0];
    }
}
