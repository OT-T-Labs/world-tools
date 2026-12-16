using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using VRC.Core;
using VRC.SDK3.Editor;
using VRC.SDKBase.Editor;
using VRC.SDKBase.Editor.Api;
using Object = UnityEngine.Object;

namespace OTTLabs.Editor.World.Sdk
{
    /// <summary>
    /// A world's upload to VRChat: the build that was tested, through the SDK's own builder, with the world's AI usage
    /// disclosure (a scripted upload sets it itself). An upload is started from the menu and from nowhere else: no
    /// endpoint starts one. Plan is read-only (nothing is uploaded, VRChat is not asked): what an upload would send
    /// now, or why it would be refused.
    /// </summary>
    public static class WorldSdkUpload
    {
        const string Title = "Upload World";
        const string MenuPath = "OTT Labs/World Tools/Build/Upload World...";
        // the settings of the check that runs: the asset's path stands in the messages for where a value is set
        static string WorldFile = "", BuildsFile = "", UploadsFile = "", ScenePath = "";
        // the SDK's record of its last build in this editor session (VRCSdkControlPanelWorldBuilder.PathToLastBuild):
        // the file UploadLastBuild sends
        const string SdkLastBuild = "VRC.SDK3.Editor_patToLastBuild";
        const int MaxCapacity = 80, MaxDetails = 512;
        static readonly string[] AiTags = { "ai_assets", "ai_code", "ai_other", "ai_none" };
        static readonly string[] AiNames = { "AI Assets", "AI Code", "Other AI", "No AI" };
        static bool busy;

        /// <summary>The project's only build settings asset; why there is none to go by otherwise.</summary>
        static WorldBuildSettings Find(out string why)
        {
            string[] guids = AssetDatabase.FindAssets("t:WorldBuildSettings");
            why = guids.Length == 0 ? "the project has no build and upload settings asset (Create > OTT Labs > World Tools > Build And Upload Settings)"
                : guids.Length > 1 ? "the project has " + guids.Length + " build and upload settings assets: an upload goes by one" : null;
            return guids.Length == 1 ? AssetDatabase.LoadAssetAtPath<WorldBuildSettings>(AssetDatabase.GUIDToAssetPath(guids[0])) : null;
        }

        [Serializable]
        class WorldInfo
        {
            public string name, description, thumbnail, aiDetails;
            public int capacity, recommendedCapacity;
            public string[] tags, ai;
        }

        [Serializable]
        class BuildRecord
        {
            public string stamp, commit, sha256;
            public double mb;
            public string[] errors, upload_blockers, shader_errors_after_build;
        }

        [Serializable]
        class BuildList
        {
            public BuildRecord[] items;
        }

        [Serializable]
        class UploadRecord
        {
            public string time, world, stamp, commit, sha256, result, message;
            public bool created;
            public string[] ai;
        }

        class State
        {
            public readonly List<string> refusals = new List<string>();
            public readonly List<string> blockers = new List<string>();
            public WorldInfo info;
            public BuildRecord build;
            public string bundle, sceneId;
        }

        static string Abs(string rel) => Path.GetFullPath(Path.Combine(Application.dataPath, "..", rel));

        static string Names(IEnumerable<string> tags) =>
            string.Join(", ", tags.Select(t => Array.IndexOf(AiTags, t) is int i && i >= 0 ? AiNames[i] : t));

        static string Sha256(string path)
        {
            using (var sha = SHA256.Create())
            using (var f = File.OpenRead(path))
                return BitConverter.ToString(sha.ComputeHash(f)).Replace("-", "").ToLowerInvariant();
        }

        static BuildRecord[] Builds()
        {
            if (BuildsFile.Length == 0) return new BuildRecord[0];
            var path = Abs(BuildsFile);
            if (!File.Exists(path)) return new BuildRecord[0];
            var list = JsonUtility.FromJson<BuildList>("{\"items\":" + File.ReadAllText(path) + "}");
            return list?.items ?? new BuildRecord[0];
        }

        static State Check(WorldBuildSettings b)
        {
            var s = new State();
            WorldFile = AssetDatabase.GetAssetPath(b);
            BuildsFile = b.buildsFile ?? "";
            UploadsFile = b.uploadsFile ?? "";
            ScenePath = b.scenePath ?? "";
            s.info = new WorldInfo
            {
                name = b.worldName, description = b.description, thumbnail = b.thumbnail, aiDetails = b.aiDetails,
                capacity = b.capacity, recommendedCapacity = b.recommendedCapacity, tags = b.tags, ai = b.aiUsage,
            };
            if (BuildsFile.Length == 0) s.refusals.Add(WorldFile + " names no record of the builds (buildsFile)");
            if (UploadsFile.Length == 0) s.refusals.Add(WorldFile + " names no file for the uploads' record (uploadsFile)");
            var ai = s.info.ai ?? new string[0];
            var details = s.info.aiDetails ?? "";
            if (ai.Length == 0)
                s.refusals.Add(WorldFile + " names no AI usage: VRChat wants " + string.Join(", ", AiTags.Take(3)) + " or ai_none");
            foreach (var t in ai.Where(t => !AiTags.Contains(t)))
                s.refusals.Add($"{WorldFile}: \"{t}\" is no AI usage tag");
            if (ai.Contains("ai_none") && ai.Length > 1)
                s.refusals.Add(WorldFile + ": ai_none goes with no other AI usage tag");
            if (ai.Contains("ai_none") && details.Length > 0)
                s.refusals.Add(WorldFile + ": ai_none takes no aiDetails");
            if (details.Length > MaxDetails)
                s.refusals.Add($"{WorldFile}: aiDetails has {details.Length} characters, VRChat takes {MaxDetails}");

            if (EditorApplication.isPlayingOrWillChangePlaymode) s.refusals.Add("the editor is in play mode");
            var scene = SceneManager.GetActiveScene();
            if (scene.path != ScenePath) s.refusals.Add("the open scene is " + scene.path + ", not the world's");
            var pms = Object.FindObjectsByType<PipelineManager>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            if (pms.Length != 1) s.refusals.Add($"the scene has {pms.Length} PipelineManagers, the SDK wants one");
            else s.sceneId = pms[0].blueprintId ?? "";

            s.bundle = SessionState.GetString(SdkLastBuild, "");
            if (string.IsNullOrEmpty(s.bundle) || !File.Exists(s.bundle))
                s.refusals.Add("the SDK has no build of this editor session to send: build and test first");
            else
            {
                var sha = Sha256(s.bundle);
                s.build = Builds().LastOrDefault(b => string.Equals(b.sha256, sha, StringComparison.OrdinalIgnoreCase));
                if (s.build == null)
                    s.refusals.Add("the SDK's last build (" + Path.GetFileName(s.bundle) + ") is not in the record of the builds: no gate ran on it");
                else
                {
                    foreach (var e in s.build.errors ?? new string[0])
                        s.refusals.Add($"the gate of build {s.build.stamp} had an error: {e}");
                    foreach (var e in s.build.shader_errors_after_build ?? new string[0])
                        s.refusals.Add($"a shader failed in build {s.build.stamp}: {e}");
                    s.blockers.AddRange(s.build.upload_blockers ?? new string[0]);
                }
            }
            if (string.IsNullOrWhiteSpace(s.sceneId)) NewWorldChecks(s);
            return s;
        }

        static void NewWorldChecks(State s)
        {
            var i = s.info;
            if (string.IsNullOrWhiteSpace(i.name)) s.refusals.Add(WorldFile + " gives no name (a new world needs one)");
            if (string.IsNullOrWhiteSpace(i.thumbnail) || !File.Exists(Abs(i.thumbnail)))
                s.refusals.Add(WorldFile + " names no thumbnail that exists (a new world needs a picture; the SDK crops it to 800 x 600)");
            if (i.capacity < 1 || i.capacity > MaxCapacity)
                s.refusals.Add($"{WorldFile}: capacity {i.capacity} is not 1 to {MaxCapacity}");
            if (i.recommendedCapacity < 1 || i.recommendedCapacity > i.capacity)
                s.refusals.Add($"{WorldFile}: recommendedCapacity {i.recommendedCapacity} is not 1 to the capacity");
        }

        /// <summary>What an upload would send now, or why it would be refused. Nothing is uploaded and VRChat is not asked.</summary>
        public static string Plan(WorldBuildSettings settings)
        {
            var s = Check(settings);
            var o = new StringBuilder();
            o.AppendLine(s.refusals.Count == 0 ? "READY: the menu item would upload when a person starts it" : $"REFUSED ({s.refusals.Count})");
            foreach (var r in s.refusals) o.AppendLine("  - " + r);
            if (s.build != null)
                o.AppendLine($"build {s.build.stamp} of commit {s.build.commit}: {s.build.mb} MB, sha256 {s.build.sha256}");
            if (s.blockers.Count > 0)
            {
                o.AppendLine("upload blockers (refused while the world is public, listed for a new or private one):");
                foreach (var b in s.blockers) o.AppendLine("  - " + b);
            }
            if (s.info != null)
            {
                if (string.IsNullOrWhiteSpace(s.sceneId))
                {
                    o.AppendLine($"a new world: \"{s.info.name}\", capacity {s.info.capacity} (recommended {s.info.recommendedCapacity}), thumbnail \"{s.info.thumbnail}\"");
                    o.AppendLine("description: " + (string.IsNullOrWhiteSpace(s.info.description) ? "none" : s.info.description));
                }
                else o.AppendLine($"the world {s.sceneId}: its AI usage on VRChat is read when an upload starts");
                var details = s.info.aiDetails ?? "";
                o.AppendLine("AI usage: " + Names(s.info.ai ?? new string[0]) + (details.Length == 0 ? ", no details text" : ": " + details));
            }
            return o.ToString().TrimEnd();
        }

        [MenuItem(MenuPath, priority = 60)]
        static async void UploadMenu()
        {
            if (busy)
            {
                EditorUtility.DisplayDialog(Title, "An upload is running.", "OK");
                return;
            }
            busy = true;
            try { await Upload(); }
            catch (Exception e)
            {
                Debug.LogException(e);
                EditorUtility.DisplayDialog(Title, "The upload stopped: " + e.Message, "OK");
            }
            finally { busy = false; }
        }

        [MenuItem(MenuPath, true)]
        static bool CanUpload() => !busy && !EditorApplication.isPlayingOrWillChangePlaymode;

        static void Refuse(IEnumerable<string> why) =>
            EditorUtility.DisplayDialog(Title + ": refused", string.Join("\n", why.Select(w => "- " + w)), "OK");

        static void Refuse(string why) => Refuse(new[] { why });

        static async Task Upload()
        {
            WorldBuildSettings settings = Find(out string none);
            if (settings == null)
            {
                Refuse(none);
                return;
            }
            State s;
            try
            {
                EditorUtility.DisplayProgressBar(Title, "Checking the build the SDK would send", 0.5f);
                s = Check(settings);
            }
            finally { EditorUtility.ClearProgressBar(); }
            if (s.refusals.Count > 0)
            {
                Refuse(s.refusals);
                return;
            }

            EditorWindow.GetWindow<VRCSdkControlPanel>();
            if (!VRCSdkControlPanel.TryGetBuilder<IVRCSdkWorldBuilderApi>(out var builder) || APIUser.CurrentUser == null)
            {
                Refuse("the VRChat SDK panel is not open and logged in: log in there, then start the upload again");
                return;
            }
            if (builder is IVRCSdkControlPanelBuilder panel && !panel.IsValidBuilder(out var why))
            {
                Refuse("the SDK refuses the scene: " + why);
                return;
            }

            var ai = s.info.ai.ToList();
            var details = s.info.aiDetails ?? "";
            var created = string.IsNullOrWhiteSpace(s.sceneId);
            var world = new VRCWorld();
            if (!created)
            {
                try { world = await VRCApi.GetWorld(s.sceneId, true); }
                catch (ApiErrorException e) when (e.StatusCode == HttpStatusCode.NotFound) { created = true; }
                catch (Exception e)
                {
                    Refuse("VRChat did not answer for the world " + s.sceneId + ": " + e.Message);
                    return;
                }
                if (created)
                {
                    NewWorldChecks(s);
                    if (s.refusals.Count > 0)
                    {
                        Refuse(s.refusals);
                        return;
                    }
                }
            }

            var serverAi = new List<string>();
            var aiChange = false;
            if (created)
            {
                world = new VRCWorld
                {
                    Name = s.info.name.Trim(),
                    Description = s.info.description ?? "",
                    Capacity = s.info.capacity,
                    RecommendedCapacity = s.info.recommendedCapacity,
                    Tags = (s.info.tags ?? new string[0]).Where(t => !AiTags.Contains(t)).Concat(ai).ToList(),
                    AiDisclosure = details
                };
            }
            else
            {
                if (world.AuthorId != APIUser.CurrentUser.id)
                {
                    Refuse($"the world {s.sceneId} belongs to another account");
                    return;
                }
                if (world.ReleaseStatus == "public" && s.blockers.Count > 0)
                {
                    Refuse(new[] { "the world is public and build " + s.build.stamp + " has upload blockers:" }.Concat(s.blockers));
                    return;
                }
                serverAi = (world.Tags ?? new List<string>()).Where(AiTags.Contains).ToList();
                aiChange = !serverAi.OrderBy(t => t).SequenceEqual(ai.OrderBy(t => t)) || (world.AiDisclosure ?? "") != details;
            }

            var m = new StringBuilder();
            m.AppendLine(created
                ? $"A new world \"{world.Name}\", capacity {world.Capacity} (recommended {world.RecommendedCapacity}). It stays private until you publish it on the website. The SDK gives it its ID; the scene is saved with it."
                : $"The world \"{world.Name}\" ({world.ID}), {world.ReleaseStatus}.");
            if (created)
                m.AppendLine("Description: " + (string.IsNullOrWhiteSpace(world.Description) ? "none" : world.Description));
            m.AppendLine();
            m.AppendLine($"Build {s.build.stamp} of commit {s.build.commit}: {s.build.mb} MB, SHA-256 {s.build.sha256.Substring(0, 12)}, the gate without errors.");
            if (s.blockers.Count > 0)
            {
                m.AppendLine();
                m.AppendLine("Upload blockers, to fix before the world goes public:");
                foreach (var b in s.blockers) m.AppendLine("- " + b);
            }
            m.AppendLine();
            m.AppendLine("AI usage: " + Names(ai) + (details.Length == 0 ? " (no details text)." : ". Details: " + details));
            if (aiChange)
                m.AppendLine($"On VRChat now: {(serverAi.Count == 0 ? "none" : Names(serverAi))}. This is saved to the world first.");
            if (!EditorUtility.DisplayDialog(Title, m.ToString(), "Upload", "Cancel")) return;

            var rec = new UploadRecord
            {
                time = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"), stamp = s.build.stamp, commit = s.build.commit,
                sha256 = s.build.sha256, created = created, ai = ai.ToArray()
            };
            try
            {
                if (aiChange)
                {
                    world.Tags = (world.Tags ?? new List<string>()).Where(t => !AiTags.Contains(t)).Concat(ai).ToList();
                    world.AiDisclosure = details;
                    world = await VRCApi.UpdateWorldInfo(world.ID, world);
                }
                await builder.UploadLastBuild(world, created ? Abs(s.info.thumbnail) : null);
                rec.result = "uploaded";
            }
            catch (AiUsageException e)
            {
                rec.result = "refused by VRChat for its AI usage";
                rec.message = e.Message;
            }
            catch (BundleExistsException e)
            {
                rec.result = "this exact build is on VRChat already";
                rec.message = e.Message;
            }
            catch (OwnershipException e)
            {
                rec.result = "the world belongs to another account";
                rec.message = e.Message;
            }
            catch (Exception e)
            {
                rec.result = "failed";
                rec.message = e.Message;
            }

            var pm = Object.FindObjectsByType<PipelineManager>(FindObjectsInactive.Include, FindObjectsSortMode.None).FirstOrDefault();
            rec.world = pm != null ? pm.blueprintId : "";
            var active = SceneManager.GetActiveScene();
            if (rec.result == "uploaded" && active.isDirty) EditorSceneManager.SaveScene(active);
            File.AppendAllText(Abs(UploadsFile), JsonUtility.ToJson(rec) + "\n");
            Debug.Log($"[World Tools] upload {rec.result}: {rec.world}, build {rec.stamp} of {rec.commit} {rec.message}");
            EditorUtility.DisplayDialog(Title, rec.result == "uploaded"
                ? "Uploaded to " + rec.world + "." + (created ? "\nThe scene is saved with the world's ID: commit it." : "")
                : rec.result + (string.IsNullOrEmpty(rec.message) ? "" : ":\n" + rec.message), "OK");
        }
    }
}
