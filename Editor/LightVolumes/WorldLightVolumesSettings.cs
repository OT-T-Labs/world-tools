using System;
using UnityEngine;

namespace OTTLabs.Editor.World
{
    /// <summary>
    /// What the light volume tools need to know of one world: its volumes, how the voxels inside solids and plants are
    /// refilled, which parts of the world are rooms, whose light probe setting the tool owns, and which shaders need
    /// no volume.
    /// One asset a world, anywhere under Assets.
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

        /// <summary>A light volume: its name, its box, its density and its weight among the others.</summary>
        [Serializable]
        public struct VolumeBox
        {
            public string name;
            public Vector3 min;
            public Vector3 max;
            [Tooltip("Voxels a metre")]
            public float voxelsPerUnit;
            [Tooltip("Where volumes overlap, the heavier one is read: a finer volume outweighs the coarse one it stands in")]
            public float weight;
        }

        [Header("Set-up")]
        [Tooltip("The name of the object that holds the set-up and its volumes")]
        public string setupName = "Light Volumes";

        [Tooltip("The volumes of the world")]
        public VolumeBox[] volumes = new VolumeBox[0];

        [Tooltip("A JSON file {volumes: [{name, min: {x, y, z}, max: {x, y, z}, voxelsPerUnit, weight}]} with more volumes, relative to the project folder. Empty: none.")]
        public string volumesPath = "";

        [Tooltip("How softly a volume's edge fades into what lies beyond, 0 to 1")]
        public float smoothBlending = 0.5f;

        [Tooltip("Outside every volume, and in a lone volume's soft edge, the light probes are mixed in")]
        public bool lightProbesBlending = true;

        [Tooltip("A lone volume ends at its box: nothing of it is read beyond")]
        public bool sharpBounds = false;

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

        /// <summary>A shader whose colour is its own, and why.</summary>
        [Serializable]
        public struct OwnLight
        {
            public string shader;
            public string why;
        }

        [Header("Light probes")]
        [Tooltip("Hierarchy paths under which a renderer's light probe setting is this tool's alone: off where the volumes light all of it, on elsewhere, whatever it was. Outside them the tool only switches off renderers that read probes: what a builder switched off stays off.")]
        public string[] probePaths = new string[0];

        [Header("Shaders")]
        [Tooltip("Shaders that take no ambient light from the scene: their colour is their own (a glow, a set colour, a reflection). The shader check passes them.")]
        public OwnLight[] ownLight = new OwnLight[0];

        [Tooltip("Shaders that read no light volume and are meant to show the flat ambient colour on renderers whose probes are off")]
        public string[] flatAmbient = new string[0];
    }
}
