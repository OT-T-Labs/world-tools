using System;
using UnityEngine;

namespace OTTLabs.Editor.World
{
    /// <summary>
    /// What the lightmap tools need to know of one world: where its Bakery lightmap groups are kept, and how dense each
    /// group's lightmap should be. One asset a world, anywhere under Assets.
    /// </summary>
    [CreateAssetMenu(menuName = "OTT Labs/World Tools/Lightmap Settings", fileName = "World Lightmaps", order = 2008)]
    public sealed class WorldLightmapSettings : ScriptableObject
    {
        /// <summary>The texel density a lightmap group aims at.</summary>
        [Serializable]
        public struct Aim
        {
            [Tooltip("The group's name, without the prefix of its asset")]
            public string group;
            [Tooltip("Texels a metre the group's lightmap should have")]
            public float texelsAMetre;
        }

        [Header("Lightmap groups")]
        [Tooltip("The folder the Bakery lightmap group assets are kept in")]
        public string groupFolder = "";

        [Tooltip("What a group asset's name begins with; the rest is the group's name")]
        public string groupPrefix = "LMGroup ";

        [Tooltip("The density each group aims at. A group without an aim is not sized and not judged for density.")]
        public Aim[] aims = new Aim[0];

        [Header("Sizing")]
        [Tooltip("The share of a packed lightmap that holds surface: a group's size is the smallest whose texels, at this share, reach the aim")]
        public float packedShare = 0.6f;

        [Tooltip("The smallest lightmap a group gets")]
        public int smallest = 256;

        [Tooltip("The largest lightmap a group gets")]
        public int largest = 4096;

        [Tooltip("The xatlas packer is taken when it gives this many times the density of Bakery's own packer, in the coarser direction")]
        public float xatlasGain = 1.05f;

        [Header("Judging")]
        [Tooltip("A texel may be this many times as long one way as the other")]
        public float squareWithin = 1.5f;

        [Tooltip("A member's texels must reach this share of its group's aim")]
        public float densityShare = 0.5f;

        /// <summary>A group's name from its asset's.</summary>
        public string NameOf(string assetName) =>
            !string.IsNullOrEmpty(groupPrefix) && assetName.StartsWith(groupPrefix, StringComparison.Ordinal) ? assetName.Substring(groupPrefix.Length) : assetName;

        /// <summary>The texels a metre a group aims at, 0 when the settings name none.</summary>
        public float AimOf(string group)
        {
            foreach (Aim aim in aims ?? new Aim[0]) if (aim.group == group) return aim.texelsAMetre;
            return 0f;
        }
    }
}
