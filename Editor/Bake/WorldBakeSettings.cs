using System;
using UnityEngine;

namespace OTTLabs.Editor.World
{
    /// <summary>
    /// What a lightmap bake of one world needs: the values Bakery bakes with, and the steps of the world's own that
    /// run before and after the bake. One asset a world, anywhere under Assets.
    /// </summary>
    [CreateAssetMenu(menuName = "OTT Labs/World Tools/Bake Settings", fileName = "World Bake", order = 2009)]
    public sealed class WorldBakeSettings : ScriptableObject
    {
        /// <summary>A field of one of Bakery's storages and the value it takes, as text.</summary>
        [Serializable]
        public struct Value
        {
            [Tooltip("The field's name, as Bakery's storage declares it")]
            public string name;
            [Tooltip("Its value: a number, true or false, text, or the name or number of an enum's value")]
            public string value;
        }

        [Header("Bakery's values for the scene")]
        [Tooltip("Fields of the scene's Bakery storage (renderSettings...) and the value each takes before a bake. A field that is not listed keeps its value.")]
        public Value[] bakery = new Value[0];

        [Header("Bakery's record of the graphics card")]
        [Tooltip("The record below is written when the graphics card's name contains this text. Empty: never. A bake that is started without Bakery's dialogs does not find out by itself which of its tracers the card runs.")]
        public string cardNameContains = "";

        [Tooltip("Fields of Bakery's global storage and their values; {card} stands for the card's name")]
        public Value[] cardRecord = new Value[0];

        [Header("The world's own steps of a bake")]
        [Tooltip("First of all: what must be undone so the bake sees the source objects (a mesh combiner reverted). Each entry is one step of an editor pipeline as JSON, for example {\"name\": \"props back\", \"invoke\": \"MyWorld.Combiner.Revert\", \"expectContains\": \"reverted\"}")]
        public string[] before = new string[0];

        [Tooltip("The world's set-up of its lighting, after the check for shared texels and before the check of the texels: lights, groups, volumes. Not run for a follow-up alone.")]
        public string[] setUp = new string[0];

        [Tooltip("After the bake and the tools' follow-up (light volumes, reload, reflection probes): what the world sets from the bake")]
        public string[] afterBake = new string[0];

        [Tooltip("Last before the scene is saved: what `before` undid is applied again")]
        public string[] last = new string[0];

        [Header("The tools' steps")]
        [Tooltip("Bakery's lights are clamped to this many samples before a bake. 0: left alone.")]
        public int lightSamples = 256;

        [Tooltip("The voxels of the light volumes inside solids are refilled after the bake")]
        public bool refillLightVolumes = true;

        [Tooltip("The reflection probes are baked after the bake")]
        public bool reflectionProbes = true;

        [Tooltip("The vertex AO is baked anew after the bake")]
        public bool vertexAO = true;

        [Tooltip("Seconds a bake may run before the chain gives up on it")]
        public float bakeTimeout = 10800f;

        [Header("The other tools' settings (empty: the only one in the project)")]
        public WorldLightmapSettings lightmaps;
        public WorldLightVolumesSettings lightVolumes;
        public WorldVertexAOSettings vertexAOSettings;
    }
}
