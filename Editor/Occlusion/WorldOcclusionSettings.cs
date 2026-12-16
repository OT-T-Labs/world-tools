using System;
using UnityEngine;

namespace OTTLabs.Editor.World
{
    /// <summary>
    /// What the occlusion tools need to know of one world: which renderers occlude, the volume eyes can be in, Umbra's
    /// values, where a bake is recorded and how a false cull is looked for. One asset a world, anywhere under Assets.
    /// </summary>
    [CreateAssetMenu(menuName = "OTT Labs/World Tools/Occlusion Settings", fileName = "World Occlusion", order = 2010)]
    public sealed class WorldOcclusionSettings : ScriptableObject
    {
        /// <summary>Renderers that occlude, named by their hierarchy path.</summary>
        [Serializable]
        public struct Rule
        {
            [Tooltip("What the renderer's hierarchy path begins with. A rule without it is skipped.")]
            public string prefix;
            [Tooltip("When not empty: only the renderers whose path after the prefix is one of these")]
            public string[] only;
            [Tooltip("Not a renderer whose path ends with one of these")]
            public string[] notEnding;
        }

        [Header("Occluders")]
        [Tooltip("Which renderers occlude. The first rule whose prefix a renderer's path begins with decides; a renderer no rule names does not occlude. " +
                 "Name closed architecture only: an open mesh is solid for the bake from its invisible side too.")]
        public Rule[] occluders = new Rule[0];

        [Tooltip("A renderer with a material of this render queue or above (cut out, see-through), or with an empty material slot, never occludes")]
        public int solidBelowQueue = 2450;

        [Tooltip("A renderer whose bounds are this long or longer, metres, carries no occlusion flag: it is never hidden as a whole")]
        public float hugeFrom = 150f;

        /// <summary>A box of world space in which the occluders' meshes are open for the bake.</summary>
        [Serializable]
        public struct Opening
        {
            [Tooltip("What the opening is, for the answers")]
            public string name;
            [Tooltip("The lowest corner of the box, world space")]
            public Vector3 min;
            [Tooltip("Its highest corner")]
            public Vector3 max;
        }

        [Header("Openings the occluders' meshes do not have")]
        [Tooltip("Where one sees through an occluder whose mesh is whole: a hole made in the stencil, a grating drawn by a cut-out. Each is a box that spans the " +
                 "opening and the occluder's thickness there. An occluder with faces in a box no longer occludes itself: a stand-in does, a copy of its mesh " +
                 "without what lies in the boxes, EditorOnly and never drawn. The bake then knows the opening from both sides.")]
        public Opening[] openings = new Opening[0];

        [Tooltip("The folder for the stand-ins' meshes and their material, under Assets. Needed when there are openings.")]
        public string standInFolder = "";

        [Tooltip("The name of the root object that holds the stand-ins")]
        public string standInRoot = "Occlusion Stand-ins";

        [Header("Never culled")]
        [Tooltip("Renderers that are never culled, named by what their hierarchy path begins with: they carry no occludee flag, and Unity does not cull them by their box " +
                 "while the world runs either (Dynamic Occlusion off). Name what is seen through an opening the occluders' meshes do not have, such as a hole made in the " +
                 "stencil, and a merged mesh that lies along the occluders' walls. Taking a name off the list does not switch that culling back on.")]
        public string[] neverCulled = new string[0];

        [Header("Where eyes can be")]
        [Tooltip("The name of the root object that carries the Occlusion Area")]
        public string areaName = "Occlusion Area";

        [Tooltip("The lowest corner of the volume eyes can be in, world space")]
        public Vector3 areaMin = new Vector3(-10f, 0f, -10f);

        [Tooltip("Its highest corner")]
        public Vector3 areaMax = new Vector3(10f, 3f, 10f);

        [Tooltip("Tag the area's object EditorOnly: the bake reads it, the world does not need it")]
        public bool areaEditorOnly = true;

        [Header("Umbra's values")]
        [Tooltip("The smallest thing that hides what is behind it, metres")]
        public float smallestOccluder = 1f;

        [Tooltip("The smallest gap an eye sees through, metres")]
        public float smallestHole = 0.25f;

        [Tooltip("100 keeps every view cell; lower drops cells that see mostly back faces")]
        public float backfaceThreshold = 100f;

        [Header("The record of a bake")]
        [Tooltip("A JSON file with the last bake's fingerprint and its scan, relative to the project folder. Empty: none, and a bake never counts as current.")]
        public string recordPath = "";

        [Header("The false-cull scan")]
        [Tooltip("Width of a scan view, pixels")]
        public int scanWidth = 192;

        [Tooltip("Height of a scan view, pixels")]
        public int scanHeight = 108;

        [Tooltip("Vertical field of view of the scan and of the confirming views, degrees")]
        public float fov = 100f;

        [Tooltip("Width of a confirming view, pixels")]
        public int confirmWidth = 384;

        [Tooltip("Height of a confirming view, pixels")]
        public int confirmHeight = 216;

        [Tooltip("Near plane of a confirming view, metres")]
        public float confirmNear = 0.05f;

        [Tooltip("A pixel differs when one of its channels differs by more than this, of 255")]
        public int threshold = 8;

        [Tooltip("A view is a hit, and a hit is confirmed, from this many differing pixels on")]
        public int minPixels = 12;

        [Tooltip("The shader time the confirming views are rendered at, seconds")]
        public float holdTime = 50f;

        [Tooltip("Objects hidden in the confirming views, by hierarchy path: what moves between two renders even at one shader time (rain, water, flames)")]
        public string[] hideWhenConfirming = new string[0];

        [Tooltip("An eye counts as inside solid architecture when more than this share of its rays meets an occluder's back face first")]
        public float insideLimit = 0.25f;
    }
}
