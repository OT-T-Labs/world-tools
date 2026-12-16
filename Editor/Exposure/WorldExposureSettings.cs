using System;
using UnityEngine;

namespace OTTLabs.Editor.World
{
    /// <summary>
    /// What the rain exposure tool needs to know of one world: which materials have a dry twin, and how a thing is
    /// judged. One asset a world, anywhere under Assets.
    /// </summary>
    [CreateAssetMenu(menuName = "OTT Labs/World Tools/Rain Exposure Settings", fileName = "World Rain Exposure", order = 2005)]
    public sealed class WorldExposureSettings : ScriptableObject
    {
        /// <summary>A material with a wet layer and the same material without it.</summary>
        [Serializable]
        public struct Pair
        {
            [Tooltip("The material with the wet layer")]
            public Material wet;
            [Tooltip("Its twin without the wet layer: what no rain reaches is drawn by it")]
            public Material dry;
        }

        [Header("What is judged")]
        [Tooltip("The materials with a wet layer, each with its dry twin. Every thing drawn by one of them is judged.")]
        public Pair[] pairs = new Pair[0];

        [Header("What stops rain")]
        [Tooltip("The rain settings: their list of what stops rain, and their top height, are used. Empty: the only rain settings asset in the project.")]
        public WorldRainSettings rain;

        [Header("The measure")]
        [Tooltip("Of the rain that could strike a thing, the share that must arrive to call it wet")]
        public float dryBelow = 0.02f;

        [Tooltip("Sample points a square metre of a thing's surface")]
        public float density = 150f;

        [Tooltip("The fewest sample points a thing gets")]
        public int minSamples = 48;

        [Tooltip("The most sample points a thing gets")]
        public int maxSamples = 600;

        [Tooltip("A rain way starts this far off the face, metres")]
        public float offFace = 0.02f;

        [Tooltip("A roof is looked for over the air this far in front of a face, metres")]
        public float roofProbe = 0.25f;

        [Tooltip("The slanted ways of the rain round the straight one")]
        public int slantedWays = 16;

        [Tooltip("Their angle off the straight way, degrees")]
        public float slant = 25f;

        [Tooltip("How much the straight way counts against one slanted way")]
        public float straightWeight = 4f;

        [Header("Report")]
        [Tooltip("A JSON file every scan and apply writes, with each thing's numbers, relative to the project folder. Empty: none.")]
        public string reportPath = "";
    }
}
