using System;
using UnityEngine;

namespace OTTLabs.Editor.World
{
    /// <summary>
    /// What the vertex AO needs to know of one world: where its meshes and records are kept, how the shade is traced
    /// and refined, which renderers take it and which surfaces cast it. One asset a world, anywhere under Assets.
    /// </summary>
    [CreateAssetMenu(menuName = "OTT Labs/World Tools/Vertex AO Settings", fileName = "World Vertex AO", order = 2001)]
    public sealed class WorldVertexAOSettings : ScriptableObject
    {
        /// <summary>The most vertices the refinement may add to the meshes whose hierarchy path contains a text.</summary>
        [Serializable]
        public struct Budget
        {
            [Tooltip("A piece of the renderer's hierarchy path, upper and lower case alike")]
            public string pathContains;
            [Tooltip("Vertices the refinement may add to such a mesh")]
            public int addedVertices;
        }

        [Header("Where it is kept")]
        [Tooltip("Asset folder the AO meshes are written to. Everything in it belongs to the tool.")]
        public string meshFolder = "";

        [Tooltip("File that records what was applied, relative to the project folder (a .json outside Assets is fine)")]
        public string recordsPath = "";

        [Tooltip("While this file exists the tool refuses to bake or revert: the record of another tool whose outputs draw in place of the sources (a mesh combiner). Empty: never refuses.")]
        public string blockedByFile = "";

        [Header("The shade")]
        [Tooltip("How far a surface casts shade, metres. Room-scale shade is the light volumes' part: keep it to contact.")]
        public float radius = 0.25f;
        [Tooltip("How dark full occlusion is: AO = 1 - strength x occlusion")]
        [Range(0f, 1f)] public float strength = 0.85f;
        [Tooltip("The darkest value written")]
        [Range(0f, 1f)] public float floor = 0.25f;
        [Tooltip("How far off the surface a ray starts, metres")]
        public float bias = 0.002f;
        [Tooltip("Rays a point, 8 to 1024")]
        public int rays = 192;

        [Header("Refinement")]
        [Tooltip("Times the edges are tested and split (0: the mesh's own vertices only)")]
        public int passes = 5;
        [Tooltip("An edge is split when the shade at its middle is this far off the blend of its ends")]
        public float tau = 0.03f;
        [Tooltip("Times the shade is blended with its neighbours across smooth edges")]
        public int smooth = 2;
        [Tooltip("Edges shorter than this are never split, metres")]
        public float minEdge = 0.015f;
        [Tooltip("A mesh stops growing at this many times its vertices")]
        public float growth = 4f;
        [Tooltip("Vertex budgets, the first entry whose text a renderer's path contains counts. Thin steel and far levels of detail grow many times without one.")]
        public Budget[] budgets = new Budget[0];

        [Header("What takes the shade")]
        [Tooltip("Shaders that multiply their occlusion by the vertex colour's alpha. A renderer takes AO when every material is on one of these or on a colour-blind one.")]
        public string[] shaders =
        {
            "OTT Labs/Standard LV", "OTT Labs/Standard LV Transparent", "OTT Labs/Wet Metal", "OTT Labs/Standard LV Atlas",
            "OTT Labs/Standard LV Cutout", "OTT Labs/Standard LV Cloth", "OTT Labs/Standard LV Atlas Cutout",
        };

        [Tooltip("Shaders that never read the vertex colour's alpha and may share a renderer with those that do")]
        public string[] colourBlindShaders = { "OTT Labs/Wet Facade" };

        [Tooltip("A mesh that more renderers than this show takes no AO (a copy a placement would cost more than it shows). 0: no limit.")]
        public int maxShared = 0;

        [Tooltip("Every placement gets a whole copy of its mesh, refined for itself, instead of one shared mesh and a colour stream a placement (for a mesh combiner that leaves renderers with extra vertex streams alone)")]
        public bool copyEachPlacement = false;

        [Tooltip("Models that take AO however often they stand: a renderer counts when one of its three nearest ancestors has such a name")]
        public string[] alwaysModels = new string[0];

        [Tooltip("Where the models above take AO, in world metres (x and y: the least x and z). A width of 0: everywhere.")]
        public Rect alwaysArea = new Rect(0f, 0f, 0f, 0f);

        [Tooltip("Boxes of the world a renderer's centre must lie in to take AO. None: everywhere.")]
        public Bounds[] areas = new Bounds[0];

        [Tooltip("Renderers whose hierarchy path starts with one of these take none")]
        public string[] skipPaths = new string[0];

        [Tooltip("Renderers whose name ends with one of these take none (a mirror's glass: the occlusion would shade its reflection)")]
        public string[] skipNameEndings = new string[0];

        [Tooltip("Hierarchy paths of what moves, appears or goes while the world runs: it and everything under it takes no AO and casts none. The tool reads no script to find this out: what gets AO is decided here, before an upload.")]
        public string[] movedPaths = new string[0];

        [Tooltip("Hierarchy paths of renderers that a behaviour names or that carry a property block, and that stand still all the same: they take AO and cast it")]
        public string[] stillPaths = new string[0];

        [Tooltip("UdonSharp behaviours, by class name, whose fields the report leaves out: what they name never moves")]
        public string[] ignoreBehaviours = new string[0];

        [Header("What casts it")]
        [Tooltip("Shaders whose surfaces cast no shade: what moves, is seen through or is not really there")]
        public string[] notOccludingShaders = { "FX/MirrorReflection" };

        [Tooltip("Materials with a render queue below this cast shade")]
        public int occluderQueueBelow = 2450;

        [Tooltip("Render queues at or above the limit whose materials cast shade all the same")]
        public int[] alsoOccludingQueues = new int[0];
    }
}
