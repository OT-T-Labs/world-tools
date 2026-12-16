using UnityEngine;

namespace OTTLabs.Editor.World
{
    /// <summary>
    /// What the diet steps need to know of one world: where its generated meshes lie and how far a uv may reach
    /// before half precision is too coarse for it. One asset a world, anywhere under Assets.
    /// </summary>
    [CreateAssetMenu(menuName = "OTT Labs/World Tools/Diet Settings", fileName = "World Diet", order = 2014)]
    public sealed class WorldDietSettings : ScriptableObject
    {
        [Tooltip("Folders under Assets whose mesh assets (.asset files) are marked not readable where nothing needs them readable. A model file's meshes are its importer's matter.")]
        public string[] meshFolders = new string[0];

        [Tooltip("A mesh whose uv0, uv2 or uv3 reach beyond this stays readable: a build stores a mesh that is not readable with half-float uvs, and far from 0 a half float no longer holds a texel")]
        public float halfUvLimit = 8f;
    }
}
