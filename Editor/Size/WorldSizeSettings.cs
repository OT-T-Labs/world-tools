using System;
using UnityEngine;

namespace OTTLabs.Editor.World
{
    /// <summary>
    /// What the size tools need to know of one world: the groups its assets are weighed in. One asset a world, anywhere
    /// under Assets.
    /// </summary>
    [CreateAssetMenu(menuName = "OTT Labs/World Tools/Size Settings", fileName = "World Size", order = 2011)]
    public sealed class WorldSizeSettings : ScriptableObject
    {
        /// <summary>A group of a build's assets, by type and by a part of the path.</summary>
        [Serializable]
        public struct Group
        {
            [Tooltip("The group's name, as the answer lists it")]
            public string name;
            [Tooltip("The asset type as a build report names it: Texture2D, Texture2DArray, Texture3D, Cubemap, Mesh, AudioClip ...")]
            public string type;
            [Tooltip("A part of the asset's path; empty: every asset of the type that no earlier group took")]
            public string pathContains;
        }

        [Tooltip("The groups a build's assets are weighed in. An asset goes to the first group whose type it has and whose path part its path holds; " +
                 "what no group takes is left out. Shaders, materials and scenes cannot be weighed alone: their size comes from the scene that uses them.")]
        public Group[] groups = new Group[0];
    }
}
