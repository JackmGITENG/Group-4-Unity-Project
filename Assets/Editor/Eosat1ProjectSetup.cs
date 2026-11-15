using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace EOSAT1.EditorTools
{
    /// <summary>
    /// One-click project housekeeping (menu: EOSAT1 > Project). Every step is safe to run again:
    /// it only changes what is not already in place.
    ///
    ///   - one main scene (Assets/Scenes/EOSAT1_Main.unity), the only scene in the build list
    ///   - the other team scenes are moved to Assets/Scenes/Archive (never deleted)
    ///   - version control mode "Visible Meta Files" (the team uses git)
    ///   - the main scene has the components the scripts expect
    /// </summary>
    public static class Eosat1ProjectSetup
    {
        public const string MainScenePath = "Assets/Scenes/EOSAT1_Main.unity";
        const string OldMainScenePath = "Assets/Scenes/V1_Rose_Tests.unity";
        const string ArchiveFolder = "Assets/Scenes/Archive";

        static readonly string[] ScenesToArchive =
        {
            "Assets/Scenes/DataPipelineTest.unity",
            "Assets/Scenes/SampleScene.unity",
            "Assets/V1.unity"
        };

        [MenuItem("EOSAT1/Project/Apply project layout (scenes, build list, git mode)")]
        public static void ApplyProjectLayout()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogError("EOSAT1 setup: stop Play mode first.");
                return;
            }

            var done = new List<string>();

            // 1. main scene name
            if (File.Exists(OldMainScenePath) && !File.Exists(MainScenePath))
            {
                string err = AssetDatabase.MoveAsset(OldMainScenePath, MainScenePath);
                if (!string.IsNullOrEmpty(err)) { Debug.LogError("EOSAT1 setup: could not rename the main scene: " + err); return; }
                done.Add("renamed " + OldMainScenePath + " -> " + MainScenePath);
            }
            if (!File.Exists(MainScenePath)) { Debug.LogError("EOSAT1 setup: " + MainScenePath + " not found."); return; }

            // 2. archive the other scenes (moved, not deleted)
            if (!AssetDatabase.IsValidFolder(ArchiveFolder))
            {
                AssetDatabase.CreateFolder("Assets/Scenes", "Archive");
                done.Add("created " + ArchiveFolder);
            }
            foreach (string path in ScenesToArchive)
            {
                if (!File.Exists(path)) continue;
                string target = ArchiveFolder + "/" + Path.GetFileName(path);
                string err = AssetDatabase.MoveAsset(path, target);
                if (string.IsNullOrEmpty(err)) done.Add("archived " + path + " -> " + target);
                else Debug.LogError("EOSAT1 setup: could not move " + path + ": " + err);
            }

            // 3. build list: the main scene only
            EditorBuildSettingsScene[] scenes = EditorBuildSettings.scenes;
            if (scenes.Length != 1 || scenes[0].path != MainScenePath || !scenes[0].enabled)
            {
                EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(MainScenePath, true) };
                done.Add("build list = " + MainScenePath);
            }

            // 4. git needs visible .meta files and text assets
            if (VersionControlSettings.mode != "Visible Meta Files")
            {
                done.Add("version control mode '" + VersionControlSettings.mode + "' -> 'Visible Meta Files'");
                VersionControlSettings.mode = "Visible Meta Files";
            }
            if (EditorSettings.serializationMode != SerializationMode.ForceText)
            {
                EditorSettings.serializationMode = SerializationMode.ForceText;
                done.Add("asset serialization -> Force Text");
            }

            // 5. components the main scene needs
            Scene scene = SceneManager.GetActiveScene();
            if (scene.path != MainScenePath)
                scene = EditorSceneManager.OpenScene(MainScenePath, OpenSceneMode.Single);
            WireMainScene(scene, done);

            AssetDatabase.SaveAssets();
            Debug.Log(done.Count == 0
                ? "EOSAT1 setup: nothing to do, the project layout is already in place."
                : "EOSAT1 setup done:\n  " + string.Join("\n  ", done));
        }

        /// <summary>Adds the components the scripts expect to find in the main scene, and saves it if anything changed.</summary>
        static void WireMainScene(Scene scene, List<string> done)
        {
            VizController viz = Object.FindAnyObjectByType<VizController>();
            if (viz == null) { Debug.LogError("EOSAT1 setup: no VizController in " + scene.path); return; }

            bool changed = false;

            PlaybackController playback = Object.FindAnyObjectByType<PlaybackController>();
            if (playback == null)
            {
                playback = Undo.AddComponent<PlaybackController>(viz.gameObject);
                done.Add("added PlaybackController to '" + viz.gameObject.name + "'");
                changed = true;
            }
            if (playback.viz != viz)
            {
                playback.viz = viz;
                EditorUtility.SetDirty(playback);
                changed = true;
            }

            if (changed || scene.isDirty)
            {
                EditorSceneManager.MarkSceneDirty(scene);
                EditorSceneManager.SaveScene(scene);
                done.Add("saved " + scene.path);
            }
        }
    }
}
