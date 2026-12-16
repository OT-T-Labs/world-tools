using System;
using UnityEngine;

namespace OTTLabs.Editor.World
{
    /// <summary>
    /// What the scene hygiene steps need to know of one world: which components exist for a bake or for the editor
    /// alone, which inactive leftovers were looked at by hand, which names deserve a look, and which channels a
    /// shader reads from a mesh. One asset a world, anywhere under Assets.
    /// </summary>
    [CreateAssetMenu(menuName = "OTT Labs/World Tools/Scene Hygiene Settings", fileName = "World Scene Hygiene", order = 2019)]
    public sealed class WorldHygieneSettings : ScriptableObject
    {
        /// <summary>The channels a shader reads from a mesh.</summary>
        [Serializable]
        public struct ChannelRule
        {
            [Tooltip("The shader's name; a * at the end stands for any ending")]
            public string shader;

            [Tooltip("What a mesh must carry: color, normal, tangent, uv0 to uv7, and uv1:4 for a uv of at least four numbers")]
            public string[] needs;
        }

        [Header("What ships for nothing")]
        [Tooltip("Component types that work at bake time or in the editor only, by class name. Besides them: a Light that is Baked only, a renderer that is switched off and its mesh filter.")]
        public string[] editorTypes =
        {
            "BakeryPointLight", "BakeryDirectLight", "BakerySkyLight", "BakeryPortal", "BakerySector",
            "MLPLight", "MLPVolume", "MagicLightProbes", "MLPCombinedVolume", "MLPQuickEditing",
            "LightProbeGroup", "OcclusionArea",
        };

        [Tooltip("Every component whose namespace contains one of these counts as editor time too")]
        public string[] editorNamespaces = { "MagicLightProbes" };

        [Tooltip("Component types, by class name, whose references keep nothing in the build: a record that lists objects and reads its list past the ones that are gone. Name one only after a build has shown that.")]
        public string[] ignoredReferrers = new string[0];

        [Tooltip("Hierarchy paths that are never tagged, whatever they hold, with everything under them")]
        public string[] keep = new string[0];

        [Tooltip("Hierarchy paths of inactive leftovers that were looked at by hand: each is tagged when it is inactive and nothing references it")]
        public string[] leftovers = new string[0];

        [Tooltip("An inactive object without components and children whose name holds this, under an object with the component below, is a trace point of a probe calculation; empty: none")]
        public string tracePointMark = " - Trace Point ";

        [Tooltip("The component type, by class name, whose object owns trace points")]
        public string tracePointOwner = "MLPLight";

        [Tooltip("Objects whose names match this (a regular expression, case ignored) are listed with what keeps them in the build")]
        public string flagNames = @"debug|test|showroom|preview|backup|\bold\b|unused|flyby|probe(?!.*anchor)";

        [Header("What a shader reads from a mesh")]
        [Tooltip("A missing uv reads as zeros and a missing colour as white: a mesh carries every channel its shader reads, with zeros where it has nothing to say")]
        public ChannelRule[] channelRules =
        {
            new ChannelRule { shader = "OTT Labs/Foliage", needs = new[] { "uv1:4" } },
            new ChannelRule { shader = "OTT Labs/Standard LV Atlas*", needs = new[] { "color", "uv2", "uv3" } },
            new ChannelRule { shader = "OTT Labs/Wet Metal", needs = new[] { "uv2", "uv3" } },
        };
    }
}
