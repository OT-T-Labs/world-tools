using System;
using UnityEngine;

namespace OTTLabs.Editor.World
{
    /// <summary>
    /// What the release gate needs to know of one world: its scene, the audits whose findings count, the findings that
    /// are known not to be faults here, and the world's own checks. One asset a world, anywhere under Assets.
    /// </summary>
    [CreateAssetMenu(menuName = "OTT Labs/World Tools/Release Gate Settings", fileName = "World Release Gate", order = 2012)]
    public sealed class WorldGateSettings : ScriptableObject
    {
        /// <summary>Findings of the audits that are no faults in this world, with the reason.</summary>
        [Serializable]
        public struct Waiver
        {
            [Tooltip("The findings' rules, as the audits name them (occlusion/animated-occludee ...)")]
            public string[] rules;
            [Tooltip("When not empty: only a finding whose path holds this")]
            public string pathContains;
            [Tooltip("When not empty: only a finding whose path begins with this")]
            public string pathStartsWith;
            [Tooltip("When not empty: only a finding whose message holds this")]
            public string messageContains;
            [Tooltip("When not empty: only a finding whose message this regular expression finds a match in")]
            public string messageMatches;
            [Tooltip("When not empty: only a finding whose list of readers holds none but these")]
            public string[] readersWithin;
            [Tooltip("Why it is no fault here: the gate says so in its notes")]
            public string why;
        }

        [Header("The world")]
        [Tooltip("The world's scene asset: an error while another scene is the open one. Empty: any scene.")]
        public string scenePath = "";

        [Header("Audits")]
        [Tooltip("The audits of the OTT Labs MCP server whose every finding goes into the gate, by their own severity: an error stops a build, a warning is listed")]
        public string[] audits = new string[0];

        [Tooltip("Findings that are known not to be faults in this world")]
        public Waiver[] waivers = new Waiver[0];

        [Header("The world's own checks")]
        [Tooltip("Checks asked before the audits, each a JSON object: {name, invoke: \"Type.Method\", args} or {name, call: \"endpoint\", body, field}, " +
                 "then cases: [{when: {equals, notEquals, contains, notContains, startsWith, notStartsWith}, level: error | warning | blocker | note, message}]. " +
                 "The first case whose conditions all hold adds its message; {value} is the answer, {a.b} a field of an endpoint's answer.")]
        [TextArea(2, 8)]
        public string[] checksBefore = new string[0];

        [Tooltip("Checks asked after the audits, in the same form")]
        [TextArea(2, 8)]
        public string[] checksAfter = new string[0];
    }
}
