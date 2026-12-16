using UnityEngine;

namespace OTTLabs.Editor.World
{
    /// <summary>
    /// What the mesh surgery steps need to know of one world: where the meshes they make are written. One asset a
    /// world, anywhere under Assets.
    /// </summary>
    [CreateAssetMenu(menuName = "OTT Labs/World Tools/Mesh Surgery Settings", fileName = "World Mesh Surgery", order = 2018)]
    public sealed class WorldSurgerySettings : ScriptableObject
    {
        [Tooltip("The folder under Assets the cut and split meshes are written to: '<object> Cut.asset' for a cut, '<object>.asset' and '<new name>.asset' for a split")]
        public string meshFolder = "";

        [Tooltip("A split takes a triangle whose corners all lie in the box grown by this on every side, metres")]
        public float splitMargin = 0.002f;
    }
}
