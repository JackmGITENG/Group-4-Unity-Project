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

            // 5. TextMesh Pro text needs its "Essential Resources" (default font + shaders) in the project.
            //    Only the essentials are imported, never the Examples & Extras.
            if (!File.Exists("Assets/TextMesh Pro/Resources/TMP Settings.asset"))
            {
                const string essentials = "Packages/com.unity.ugui/Package Resources/TMP Essential Resources.unitypackage";
                if (File.Exists(Path.GetFullPath(essentials)))
                {
                    UnityEditor.AssetPackage.Package.Import(essentials, false);
                    done.Add("imported TextMesh Pro Essential Resources (run this menu once more when the import has finished)");
                }
                else Debug.LogError("EOSAT1 setup: TMP Essential Resources package not found at " + essentials);
            }

            else
            {
                // The font's .meta in Unity's own TMP package is in an old format, which Unity reports as a
                // warning on every import. Re-saving it once in the current format removes the warning.
                const string fontPath = "Assets/TextMesh Pro/Fonts/LiberationSans.ttf";
                string metaPath = fontPath + ".meta";
                if (File.Exists(metaPath) && File.ReadAllText(metaPath).Contains("serializedVersion: 2\n  fontSize"))
                {
                    AssetDatabase.ForceReserializeAssets(new[] { fontPath }, ForceReserializeAssetsOptions.ReserializeMetadata);
                    done.Add("re-saved " + metaPath + " in the current format");
                }
            }

            // 6. components the main scene needs
            Scene scene = SceneManager.GetActiveScene();
            if (scene.path != MainScenePath)
                scene = EditorSceneManager.OpenScene(MainScenePath, OpenSceneMode.Single);
            WireMainScene(scene, done);

            AssetDatabase.SaveAssets();
            Debug.Log(done.Count == 0
                ? "EOSAT1 setup: nothing to do, the project layout is already in place."
                : "EOSAT1 setup done:\n  " + string.Join("\n  ", done));
        }

        const string MaterialFolder = "Assets/Materials";

        /// <summary>A URP Unlit material asset (created once). Scripts use these instead of Shader.Find, which
        /// returns nothing in a build when no asset uses the shader.</summary>
        static Material EnsureUnlitMaterial(string path, Color color, bool transparent, List<string> done)
        {
            Material m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m != null) return m;

            if (!AssetDatabase.IsValidFolder(MaterialFolder)) AssetDatabase.CreateFolder("Assets", "Materials");
            Shader shader = Shader.Find("Universal Render Pipeline/Unlit");
            if (shader == null) { Debug.LogError("EOSAT1 setup: URP Unlit shader not found."); return null; }
            m = new Material(shader);
            m.SetColor("_BaseColor", color);
            if (transparent)
            {
                m.SetFloat("_Surface", 1f);                                             // Transparent
                m.SetFloat("_Blend", 0f);                                               // Alpha
                m.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
                m.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                m.SetFloat("_SrcBlendAlpha", (float)UnityEngine.Rendering.BlendMode.One);
                m.SetFloat("_DstBlendAlpha", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                m.SetFloat("_ZWrite", 0f);
                m.SetOverrideTag("RenderType", "Transparent");
                m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                m.SetShaderPassEnabled("DepthOnly", false);
                m.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent + 500;   // drawn over everything else
            }
            AssetDatabase.CreateAsset(m, path);
            done.Add("created " + path);
            return m;
        }

        // ------------------------------------------------------------------ packages

        /// <summary>The Unity packages the VR build needs (both free, from the Unity registry). No version is
        /// given, so Unity picks the release it recommends for this Editor; the exact versions it chose are
        /// then written to Packages/manifest.json and packages-lock.json (and go in the BOM).</summary>
        static readonly string[] XrPackages = { "com.unity.xr.management", "com.unity.xr.openxr" };

        static UnityEditor.PackageManager.Requests.AddAndRemoveRequest packageRequest;

        [MenuItem("EOSAT1/Project/Install XR packages (XR Plug-in Management + OpenXR)")]
        public static void InstallXrPackages()
        {
            if (packageRequest != null) { Debug.Log("EOSAT1 setup: package install already running."); return; }
            Debug.Log("EOSAT1 setup: asking the Package Manager for " + string.Join(", ", XrPackages) + " ...");
            packageRequest = UnityEditor.PackageManager.Client.AddAndRemove(XrPackages, null);
            EditorApplication.update += WatchPackageRequest;
        }

        static void WatchPackageRequest()
        {
            if (packageRequest == null || !packageRequest.IsCompleted) return;
            EditorApplication.update -= WatchPackageRequest;
            if (packageRequest.Status == UnityEditor.PackageManager.StatusCode.Success)
            {
                var lines = new List<string>();
                foreach (var info in packageRequest.Result)
                    if (info.name.StartsWith("com.unity.xr")) lines.Add(info.name + " " + info.version);
                Debug.Log("EOSAT1 setup: XR packages installed:\n  " + string.Join("\n  ", lines));
            }
            else
            {
                Debug.LogError("EOSAT1 setup: package install failed: " + (packageRequest.Error != null ? packageRequest.Error.message : "unknown error"));
            }
            packageRequest = null;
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

            SessionRecorder recorder = Object.FindAnyObjectByType<SessionRecorder>();
            if (recorder == null)
            {
                recorder = Undo.AddComponent<SessionRecorder>(viz.gameObject);
                done.Add("added SessionRecorder to '" + viz.gameObject.name + "'");
                changed = true;
            }
            if (recorder.viz != viz) { recorder.viz = viz; EditorUtility.SetDirty(recorder); changed = true; }

            if (Object.FindAnyObjectByType<ReferenceVectors>() == null)
            {
                var go = new GameObject("ReferenceVectors");
                Undo.RegisterCreatedObjectUndo(go, "EOSAT1 setup");
                go.AddComponent<ReferenceVectors>().viz = viz;
                done.Add("added 'ReferenceVectors' object (spacecraft->Earth and spacecraft->Sun arrows)");
                changed = true;
            }

            // shared materials (assets, so their shaders are always included in a build)
            Material unlit = EnsureUnlitMaterial(MaterialFolder + "/EOSAT1_Unlit.mat", Color.white, false, done);
            Material fade = EnsureUnlitMaterial(MaterialFolder + "/EOSAT1_Fade.mat", new Color(0f, 0f, 0f, 0f), true, done);

            // headset start-up + rig, and the frame-rate recorder, on one "XR" object
            XrSession xr = Object.FindAnyObjectByType<XrSession>();
            if (xr == null)
            {
                var go = new GameObject("XR");
                Undo.RegisterCreatedObjectUndo(go, "EOSAT1 setup");
                xr = go.AddComponent<XrSession>();
                done.Add("added 'XR' object with XrSession");
                changed = true;
            }
            if (xr.headCamera == null && Camera.main != null) { xr.headCamera = Camera.main; EditorUtility.SetDirty(xr); changed = true; }
            if (xr.lineMaterial != unlit) { xr.lineMaterial = unlit; EditorUtility.SetDirty(xr); changed = true; }
            if (xr.fadeMaterial != fade) { xr.fadeMaterial = fade; EditorUtility.SetDirty(xr); changed = true; }
            if (Object.FindAnyObjectByType<VrInterface>() == null)
            {
                xr.gameObject.AddComponent<VrInterface>();
                done.Add("added VrInterface (VR menu, status panel, spin-rate plot) to 'XR'");
                changed = true;
            }
            if (Object.FindAnyObjectByType<PerfRecorder>() == null)
            {
                xr.gameObject.AddComponent<PerfRecorder>();
                done.Add("added PerfRecorder to 'XR'");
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
