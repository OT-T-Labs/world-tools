using System;
using UnityEngine;

namespace OTTLabs.Editor.World
{
    /// <summary>
    /// What the light probe tools need to know of one world: which probe group they clean, where solids count, and
    /// what the probe calculation takes for solid. One asset a world, anywhere under Assets.
    /// </summary>
    [CreateAssetMenu(menuName = "OTT Labs/World Tools/Light Probes Settings", fileName = "World Light Probes", order = 2004)]
    public sealed class WorldProbesSettings : ScriptableObject
    {
        /// <summary>A box of the world, by its least and its greatest corner.</summary>
        [Serializable]
        public struct Box
        {
            public Vector3 min;
            public Vector3 max;
        }

        [Header("The probes")]
        [Tooltip("A part of the name of the light probe group that holds the calculated probes")]
        public string group = "MLP Combined Volume";

        [Header("Where solids count")]
        [Tooltip("Boxes of the world in which probes are calculated. Solids count in the box round them and round the group's probes.")]
        public Box[] area = new Box[0];

        [Tooltip("A JSON file {probeVolumes: [{min: {x, y, z}, max: {x, y, z}}]} with more boxes, relative to the project folder. Empty: none.")]
        public string areaPath = "";

        [Tooltip("Metres that box reaches further on every side")]
        public float margin = 1f;

        [Header("Solids")]
        [Tooltip("The layers the probe calculation reads as solid (its collision detection mask)")]
        public LayerMask solidLayers = 1;

        [Tooltip("Name of the root object the solid proxies are made under. It is never saved with the scene.")]
        public string proxyRoot = "__MLP Solid Proxies";

        [Tooltip("Hierarchy paths of renderers that are closed rooms nobody can enter: the probes inside their bounds are removed")]
        public string[] voidShells = new string[0];

        [Tooltip("Names of root objects whose renderers are no solids")]
        public string[] skipRoots = new string[0];

        [Header("Cleaning")]
        [Tooltip("A probe within this many metres of a mesh that emits into the bake is removed: it would light every tetrahedron it is a corner of (0: none)")]
        public float lightRadius = 0.25f;
    }
}
