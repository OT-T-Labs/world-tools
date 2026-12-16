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

        /// <summary>A value of a probe group, by the name of its serialized property.</summary>
        [Serializable]
        public struct GroupValue
        {
            [Tooltip("The property's name, as the probe tool's group declares it")]
            public string name;
            [Tooltip("Its value: a number, true or false; an enum by its number")]
            public string value;
        }

        [Header("The probes")]
        [Tooltip("A part of the name of the light probe group that holds the calculated probes")]
        public string group = "MLP Combined Volume";

        [Header("Where solids count")]
        [Tooltip("Boxes of the world in which probes are calculated. Solids count in the box round them and round the group's probes.")]
        public Box[] area = new Box[0];

        [Tooltip("A JSON file {probeVolumes: [{min: {x, y, z}, max: {x, y, z}}]} with more boxes, relative to the project folder. Empty: none. With a name and a spacing each, its entries are the places the groups' set-up makes.")]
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

        [Header("The groups' set-up")]
        [Tooltip("The probe tool's folder under Assets: its compute shaders and its work folder")]
        public string toolFolder = "Assets/Magic Light Probes";

        [Tooltip("The root object the probe tool keeps its own objects under: tagged EditorOnly, since its box meshes are no part of a world. Empty: none.")]
        public string toolsRoot = "Magic Tools";

        [Tooltip("Corner probes stand this share of a place's spacing apart")]
        public float cornerSpacingShare = 0.5f;

        [Tooltip("but no nearer than this, metres")]
        public float cornerSpacingLeast = 0.5f;

        [Tooltip("What every group is set to, beside its place's spacing and the solid layers: the tool's Simple workflow, probes in the free volume and near geometry")]
        public GroupValue[] groupValues =
        {
            new GroupValue { name = "workflow", value = "0" }, new GroupValue { name = "fillingMode", value = "2" },
            new GroupValue { name = "useDynamicDensity", value = "false" },
            new GroupValue { name = "maxProbesInVolume", value = "10000" }, new GroupValue { name = "lastMaxProbesInVolume", value = "10000" },
            new GroupValue { name = "defaultMaxProbesCount", value = "10000" },
            new GroupValue { name = "maxHeightAboveGeometry", value = "3.5" }, new GroupValue { name = "maxHeightAboveTerrain", value = "3.5" },
            new GroupValue { name = "considerDistanceToLights", value = "false" },
            new GroupValue { name = "collisionDetectionRadius", value = "0.1" },
            new GroupValue { name = "saveProbesNearbyGeometry", value = "true" },
            new GroupValue { name = "nearbyGeometryDetectionRadius", value = "0.6" }, new GroupValue { name = "distanceFromNearbyGeometry", value = "0.1" },
            new GroupValue { name = "fillFreeVolume", value = "true" }, new GroupValue { name = "freeVolumeFillingRate", value = "0.01" },
            new GroupValue { name = "verticalDublicatingHeight", value = "3.5" }, new GroupValue { name = "verticalDublicatingStep", value = "1" },
            new GroupValue { name = "useMultithreading", value = "true" },
            new GroupValue { name = "preventLeakageThroughWalls", value = "false" },
            new GroupValue { name = "placeProbesOnGeometryEdges", value = "true" },
            new GroupValue { name = "cullByColor", value = "true" },
            new GroupValue { name = "forceSaveProbesOnShadingBorders", value = "true" },
        };

        [Header("Cleaning")]
        [Tooltip("A probe within this many metres of a mesh that emits into the bake is removed: it would light every tetrahedron it is a corner of (0: none)")]
        public float lightRadius = 0.25f;
    }
}
