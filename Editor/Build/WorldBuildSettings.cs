using UnityEngine;

namespace OTTLabs.Editor.World
{
    /// <summary>
    /// What a test build and an upload need to know of one world: its scene, what VRChat is told about it, and where
    /// the builds and the uploads are recorded. One asset a world, anywhere under Assets.
    /// </summary>
    [CreateAssetMenu(menuName = "OTT Labs/World Tools/Build And Upload Settings", fileName = "World Build", order = 2015)]
    public sealed class WorldBuildSettings : ScriptableObject
    {
        [Tooltip("The world's scene: a test build and an upload refuse any other open scene")]
        public string scenePath = "";

        [Header("The world on VRChat")]
        [Tooltip("The name of a new world. A world that exists keeps the name it has on VRChat.")]
        public string worldName = "";

        [TextArea]
        [Tooltip("The description of a new world")]
        public string description = "";

        [Tooltip("The picture of a new world, relative to the project folder; the SDK crops it to 800 x 600")]
        public string thumbnail = "";

        [Tooltip("How many players a new world takes, 1 to 80")]
        public int capacity = 32;

        [Tooltip("The recommended number of players of a new world, 1 to the capacity")]
        public int recommendedCapacity = 16;

        [Tooltip("Tags of a new world, without the AI usage tags")]
        public string[] tags = new string[0];

        [Tooltip("VRChat's AI usage disclosure, sent with every upload: ai_assets, ai_code, ai_other, or ai_none alone")]
        public string[] aiUsage = new string[0];

        [TextArea]
        [Tooltip("The details text of the AI usage disclosure, 512 characters at most; none with ai_none")]
        public string aiDetails = "";

        [Header("Records")]
        [Tooltip("A JSON list of the builds a release gate ran on, relative to the project folder; an entry has stamp, commit, sha256, mb, errors, " +
                 "upload_blockers and shader_errors_after_build. An upload sends only a build that stands there with no errors.")]
        public string buildsFile = "";

        [Tooltip("A file that takes one line of JSON for every upload that was started, relative to the project folder")]
        public string uploadsFile = "";
    }
}
