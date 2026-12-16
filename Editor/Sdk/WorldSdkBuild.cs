using System;
using UnityEditor;
using UnityEngine.SceneManagement;
using VRC.SDK3.Editor;
using VRC.SDKBase.Editor;

namespace OTTLabs.Editor.World.Sdk
{
    /// <summary>
    /// A world build for a local test: the VRChat SDK's own build of the open scene. No client is launched and
    /// nothing is uploaded. The editor is blocked while the SDK builds; the state outlives a domain reload.
    /// </summary>
    public static class WorldSdkBuild
    {
        private const string Key = "OttLabs.WorldTools.TestBuild";

        /// <summary>"idle", "building", "done" and the bundle's path, or "failed" and the SDK's message.</summary>
        public static string Status() => SessionState.GetString(Key, "idle");

        /// <summary>Starts the build; the answer begins with "build started" when it did, else it says why not.</summary>
        public static string Start(string scenePath)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return "the editor is in play mode";
            if (Status() == "building") return "a build is running";
            Scene scene = SceneManager.GetActiveScene();
            if (!string.IsNullOrEmpty(scenePath) && scene.path != scenePath) return "the open scene is " + scene.path + ", not the world's";
            if (scene.isDirty) return "the scene has unsaved changes";
            EditorWindow.GetWindow<VRCSdkControlPanel>();
            if (!VRCSdkControlPanel.TryGetBuilder<IVRCSdkWorldBuilderApi>(out var builder))
                return "the SDK panel has no world builder yet (log in to the VRChat SDK panel, then call again)";
            // the panel's Builder tab finds the scene descriptor when it draws; after a domain reload it has not drawn yet
            if (builder is IVRCSdkControlPanelBuilder panel && !panel.IsValidBuilder(out string message))
                return "the SDK builder refuses the scene: " + message;
            SessionState.SetString(Key, "building");
            Run(builder);
            return "build started for " + scene.path;
        }

        private static async void Run(IVRCSdkWorldBuilderApi builder)
        {
            try { SessionState.SetString(Key, "done " + await builder.Build()); }
            catch (Exception e) { SessionState.SetString(Key, "failed " + e.Message); }
        }
    }
}
