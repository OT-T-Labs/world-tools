using System;
using UnityEngine;

namespace OTTLabs.Editor.World
{
    /// <summary>
    /// What the static combine needs to know of one world: which placed props merge and in what cells, which shaders
    /// may share a merged renderer, what marks an object as moving, and where the merged meshes and the record of
    /// what is applied are kept. One asset a world, anywhere under Assets.
    /// </summary>
    [CreateAssetMenu(menuName = "OTT Labs/World Tools/Static Combine Settings", fileName = "World Static Combine", order = 2013)]
    public sealed class WorldCombineSettings : ScriptableObject
    {
        /// <summary>Renderers that merge with one another, and the grid they merge in.</summary>
        [Serializable]
        public class Group
        {
            [Tooltip("The group's name: the merged objects carry it")]
            public string name;
            [Tooltip("The hierarchy path of the object the group's renderers lie under")]
            public string under;
            [Tooltip("When not empty: only renderers whose path holds one of these")]
            public string[] include;
            [Tooltip("Not a renderer whose path holds one of these")]
            public string[] exclude;
            [Tooltip("The side of a cell of the grid, metres")]
            public float cell = 8f;
            [Tooltip("The height of a cell, metres")]
            public float layer = 3f;
            [Tooltip("A cell with fewer placements than this is left as it is")]
            public int minMembers = 2;
            [Tooltip("Sizes in metres that sort placements into cells of their own, small ones apart from large ones, so that a cell changes its level " +
                     "of detail where each of its placements would. Empty: one class.")]
            public float[] sizes;
        }

        [Tooltip("The groups. A renderer belongs to the first group whose path and names it matches.")]
        public Group[] groups = new Group[0];

        [Tooltip("Only renderers whose materials are all on one of these shaders merge: shaders that light a pixel the same way wherever the renderer's centre is")]
        public string[] shaders =
        {
            "OTT Labs/Standard LV", "OTT Labs/Standard LV Atlas", "OTT Labs/Standard LV Atlas Cutout", "OTT Labs/Standard LV Cutout", "OTT Labs/Standard LV Grime",
        };

        [Tooltip("A renderer with a component of one of these types on it or above it keeps its own object: it may move or be switched while the world runs")]
        public string[] movers = { "UdonBehaviour", "Animator", "Animation", "Rigidbody", "VRCPickup", "VRCStation", "VRCObjectSync", "Cloth", "ParticleSystem" };

        [Tooltip("The name of the root object that holds the merged objects")]
        public string outRoot = "Combined";

        [Tooltip("The folder for the merged meshes, under Assets. A mesh is named by a hash of what it holds; an apply removes the ones no cell uses.")]
        public string meshFolder = "";

        [Tooltip("A JSON file that records what an apply did, relative to the project folder: by it a revert puts every source back as it was. It exists while the props are merged.")]
        public string recordPath = "";
    }
}
