using System;
using UnityEngine;

namespace OTTLabs.Editor.World
{
    /// <summary>
    /// What the light volume tools need to know of one world: how the voxels inside solids and plants are refilled, and
    /// which parts of the world are rooms. One asset a world, anywhere under Assets.
    /// </summary>
    [CreateAssetMenu(menuName = "OTT Labs/World Tools/Light Volumes Settings", fileName = "World Light Volumes", order = 2003)]
    public sealed class WorldLightVolumesSettings : ScriptableObject
    {
        /// <summary>A box of the world, by its least and its greatest corner.</summary>
        [Serializable]
        public struct Box
        {
            public Vector3 min;
            public Vector3 max;
        }

        [Header("Refill")]
        [Tooltip("Rounds in which the voxels deep inside a solid take the mean of their refilled neighbours (0 to 8)")]
        public int passes = 3;

        [Tooltip("A hollow inside one piece of furniture counts as inside when every surface around it is within this many metres")]
        public float cavity = 2f;

        [Tooltip("The voxels a plant's surfaces read take the light of the free air around the plant where they are darker: a plant casts its shadow on its own voxels")]
        public bool foliage = true;

        [Tooltip("Shaders of the greenery that reads the volumes per pixel")]
        public string[] foliageShaders = { "OTT Labs/Foliage" };

        [Header("Rooms")]
        [Tooltip("The rooms of the world. A voxel that only the outside reads never takes its light from in here.")]
        public Box[] indoors = new Box[0];

        [Tooltip("A JSON file {indoors: [{min: {x, y, z}, max: {x, y, z}}]} with more rooms, relative to the project folder. Empty: none.")]
        public string indoorsPath = "";

        [Header("Solids")]
        [Tooltip("Hierarchy paths of renderers that are closed rooms nobody can enter: the voxels inside their bounds are refilled")]
        public string[] voidShells = new string[0];

        [Tooltip("Names of root objects whose renderers are no solids")]
        public string[] skipRoots = new string[0];
    }
}
