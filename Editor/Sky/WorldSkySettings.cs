using System;
using UnityEngine;

namespace OTTLabs.Editor.World
{
    /// <summary>
    /// What the sky steps need to know of one world: its skybox material, the cubemap its reflection is baked into,
    /// what is held still while it bakes, the scene's fog, and who is told the sky's brightness at the horizon. One
    /// asset a world, anywhere under Assets.
    /// </summary>
    [CreateAssetMenu(menuName = "OTT Labs/World Tools/Sky Settings", fileName = "World Sky", order = 2016)]
    public sealed class WorldSkySettings : ScriptableObject
    {
        /// <summary>A shader global held at a value while the sky is baked, and set to 0 after.</summary>
        [Serializable]
        public struct Global
        {
            public string name;
            public float value;
        }

        [Tooltip("The skybox material")]
        public Material sky;

        [Header("The reflection baked from the sky")]
        [Tooltip("The cubemap asset the bake writes, under Assets. The scene takes it as its custom reflection.")]
        public string reflectionPath = "";

        [Tooltip("The cubemap's face size, pixels (a power of two)")]
        public int size = 256;

        [Tooltip("How high over the origin the sky is looked at from, metres")]
        public float eyeHeight = 1.7f;

        [Tooltip("Camera.RenderToCubemap leaves display-encoded numbers in a half-float cubemap here, while a reflection is read as linear light: on, the bake " +
                 "converts them. Measure before turning it off: the top face's mean against the sky's colour straight up.")]
        public bool storedEncoded = true;

        [Tooltip("Shader globals held while the sky bakes, for a sky without what moves (lightning, a fixed cloud time)")]
        public Global[] bakeGlobals = new Global[0];

        [Header("The scene's fog")]
        [Tooltip("Set the scene's fog: exponential squared, by the density below, in the sky's haze colour")]
        public bool fog = true;

        public float fogDensity = 0.003f;

        [Tooltip("The colour property of the sky material that the fog's colour is taken from")]
        public string hazeProperty = "_HazeColor";

        [Tooltip("The fog's colour is the haze colour times this")]
        public float fogOfHaze = 0.83f;

        [Header("The sky's brightness at the horizon")]
        [Tooltip("Materials that are told the mean luminance of the cubemap's four side faces, so that what fades into the sky fades into what is behind it")]
        public Material[] horizonMaterials = new Material[0];

        [Tooltip("The float property that takes it")]
        public string horizonProperty = "_SkyRef";

        [Tooltip("A text file that takes the number too, relative to the project folder; empty: none")]
        public string horizonFile = "";
    }
}
