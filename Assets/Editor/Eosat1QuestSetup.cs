using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.XR.Management;
using UnityEditor.XR.Management.Metadata;
using UnityEditor.XR.OpenXR.Features;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.XR.Management;
using UnityEngine.XR.OpenXR;
using UnityEngine.XR.OpenXR.Features;

namespace EOSAT1.EditorTools
{
    /// <summary>
    /// (1 Dec 2026) The Quest standalone app: the same project built for Android, running on the headset itself with
    /// no PC. Menu:
    ///   EOSAT1 > Project > Configure Quest Standalone (Android)   all the settings below, safe to run again
    ///   EOSAT1 > Project > Build Quest App (.apk)                 builds Builds/Quest/EOSAT1-VR.apk
    ///
    /// Settings (Android only; the Windows / Quest Link settings are not touched):
    ///   - XR Plug-in Management, Android: OpenXR loader; "Initialize XR on Startup" off (XrSession starts XR, as on Windows)
    ///   - OpenXR, Android: Meta Quest Support, the Quest controller profiles, the EOSAT1 session-state log,
    ///     multi-pass rendering (as on Windows: the panels and labels were missing from one eye with single-pass)
    ///   - Player, Android: IL2CPP, ARM64 only, minimum Android 10 (API 29), internet access required (live cloud feed),
    ///     package name com.artemis3gp4.eosat1vr
    ///   - Texture compression ASTC
    /// Afterwards: Edit > Project Settings > XR Plug-in Management > Project Validation, Android tab, "Fix All" for
    /// anything this OpenXR version still asks for.
    /// </summary>
    public static class Eosat1QuestSetup
    {
        const string OpenXrLoaderType = "UnityEngine.XR.OpenXR.OpenXRLoader";
        const string GeneralSettingsPath = "Assets/XR/XRGeneralSettingsPerBuildTarget.asset";
        const string PackageName = "com.artemis3gp4.eosat1vr";
        const string ApkPath = "Builds/Quest/EOSAT1-VR.apk";

        // OpenXR features to turn on for Android, by class name (the Meta Quest feature's class has been renamed
        // between OpenXR versions, so it is matched by name rather than by type)
        static readonly string[] AndroidFeatures =
        {
            "MetaQuestFeature", "OculusQuestFeature",                 // "Meta Quest Support": makes it a Quest VR app
            "OculusTouchControllerProfile",                           // Quest 2 controllers
            "MetaQuestTouchPlusControllerProfile",                    // Quest 3 / 3S
            "MetaQuestTouchProControllerProfile",                     // Quest Pro
            "SessionStateFeature",                                    // EOSAT1: focus lost / regained log
        };

        static bool AndroidModuleInstalled()
        {
            if (BuildPipeline.IsBuildTargetSupported(BuildTargetGroup.Android, BuildTarget.Android)) return true;
            Debug.LogError("EOSAT1 Quest setup: Unity's Android module is not installed. Unity Hub > Installs > the gear next to " +
                           Application.unityVersion + " > Add modules > Android Build Support (with OpenJDK and Android SDK & NDK Tools). " +
                           "Then restart Unity and run this again.");
            return false;
        }

        [MenuItem("EOSAT1/Project/Configure Quest Standalone (Android)")]
        public static void Configure()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) { Debug.LogError("EOSAT1 Quest setup: stop Play mode first."); return; }
            if (!AndroidModuleInstalled()) return;

            var done = new List<string>();
            const BuildTargetGroup group = BuildTargetGroup.Android;

            // 1. XR Plug-in Management for Android
            XRGeneralSettingsPerBuildTarget perTarget;
            if (!EditorBuildSettings.TryGetConfigObject(XRGeneralSettings.settingsKey, out perTarget) || perTarget == null)
            {
                perTarget = AssetDatabase.LoadAssetAtPath<XRGeneralSettingsPerBuildTarget>(GeneralSettingsPath);
                if (perTarget == null)
                {
                    Debug.LogError("EOSAT1 Quest setup: run EOSAT1 > Project > Configure XR first (it creates the XR settings).");
                    return;
                }
                EditorBuildSettings.AddConfigObject(XRGeneralSettings.settingsKey, perTarget, true);
            }
            if (!perTarget.HasSettingsForBuildTarget(group)) perTarget.CreateDefaultSettingsForBuildTarget(group);
            if (!perTarget.HasManagerSettingsForBuildTarget(group)) perTarget.CreateDefaultManagerSettingsForBuildTarget(group);
            XRGeneralSettings general = perTarget.SettingsForBuildTarget(group);
            XRManagerSettings manager = perTarget.ManagerSettingsForBuildTarget(group);
            if (!XRPackageMetadataStore.IsLoaderAssigned(OpenXrLoaderType, group))
            {
                if (XRPackageMetadataStore.AssignLoader(manager, OpenXrLoaderType, group)) done.Add("OpenXR loader assigned to Android");
                else Debug.LogError("EOSAT1 Quest setup: could not assign the OpenXR loader for Android.");
            }
            if (general.InitManagerOnStart)
            {
                general.InitManagerOnStart = false;
                done.Add("Android: 'Initialize XR on Startup' off (XrSession starts XR, as on Windows)");
            }
            EditorUtility.SetDirty(general);
            EditorUtility.SetDirty(manager);
            EditorUtility.SetDirty(perTarget);

            // 2. OpenXR features for Android
            FeatureHelpers.RefreshFeatures(group);
            OpenXRSettings openxr = OpenXRSettings.GetSettingsForBuildTargetGroup(group);
            if (openxr == null) Debug.LogError("EOSAT1 Quest setup: no OpenXR settings for Android.");
            else
            {
                bool questFound = false;
                foreach (OpenXRFeature f in openxr.GetFeatures())
                {
                    if (f == null) continue;
                    string n = f.GetType().Name;
                    if (System.Array.IndexOf(AndroidFeatures, n) < 0) continue;
                    if (n == "MetaQuestFeature" || n == "OculusQuestFeature") questFound = true;
                    if (f.enabled) continue;
                    f.enabled = true;
                    EditorUtility.SetDirty(f);
                    done.Add("OpenXR Android: " + n + " enabled");
                }
                if (!questFound) Debug.LogError("EOSAT1 Quest setup: the Meta Quest Support feature was not found in this OpenXR version. " +
                                                "Turn it on by hand: Project Settings > XR Plug-in Management > OpenXR, Android tab.");
                if (openxr.renderMode != OpenXRSettings.RenderMode.MultiPass)
                {
                    openxr.renderMode = OpenXRSettings.RenderMode.MultiPass;
                    done.Add("OpenXR Android: render mode Multi-pass (panels and labels in both eyes)");
                }
                EditorUtility.SetDirty(openxr);
            }

            // 3. Player settings, Android only
            NamedBuildTarget android = NamedBuildTarget.Android;
            if (PlayerSettings.GetScriptingBackend(android) != ScriptingImplementation.IL2CPP)
            {
                PlayerSettings.SetScriptingBackend(android, ScriptingImplementation.IL2CPP);
                done.Add("Android: scripting backend IL2CPP");
            }
            if (PlayerSettings.Android.targetArchitectures != AndroidArchitecture.ARM64)
            {
                PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
                done.Add("Android: ARM64 only");
            }
            if ((int)PlayerSettings.Android.minSdkVersion < (int)AndroidSdkVersions.AndroidApiLevel29)
            {
                PlayerSettings.Android.minSdkVersion = AndroidSdkVersions.AndroidApiLevel29;
                done.Add("Android: minimum API level 29 (Android 10)");
            }
            if (!PlayerSettings.Android.forceInternetPermission)
            {
                PlayerSettings.Android.forceInternetPermission = true;
                done.Add("Android: internet access required (live cloud feed)");
            }
            if (PlayerSettings.GetApplicationIdentifier(android) != PackageName)
            {
                PlayerSettings.SetApplicationIdentifier(android, PackageName);
                done.Add("Android: package name " + PackageName);
            }
            if (PlayerSettings.colorSpace != ColorSpace.Linear)
            {
                PlayerSettings.colorSpace = ColorSpace.Linear;
                done.Add("colour space Linear");
            }
            GraphicsDeviceType[] apis = PlayerSettings.GetGraphicsAPIs(BuildTarget.Android);
            if (PlayerSettings.GetUseDefaultGraphicsAPIs(BuildTarget.Android) || apis.Length == 0 || apis[0] != GraphicsDeviceType.Vulkan)
            {
                PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.Android, false);
                PlayerSettings.SetGraphicsAPIs(BuildTarget.Android, new[] { GraphicsDeviceType.Vulkan, GraphicsDeviceType.OpenGLES3 });
                done.Add("Android: graphics Vulkan (OpenGL ES 3 as the fallback)");
            }

            // 4. Textures
            if (EditorUserBuildSettings.androidBuildSubtarget != MobileTextureSubtarget.ASTC)
            {
                EditorUserBuildSettings.androidBuildSubtarget = MobileTextureSubtarget.ASTC;
                done.Add("Android: texture compression ASTC");
            }

            AssetDatabase.SaveAssets();
            Debug.Log((done.Count == 0 ? "EOSAT1 Quest setup: nothing to do, already configured." : "EOSAT1 Quest setup done:\n  " + string.Join("\n  ", done))
                      + "\nNext: Project Settings > XR Plug-in Management > Project Validation (Android tab) > Fix All, then EOSAT1 > Project > Build Quest App (.apk).");
        }

        [MenuItem("EOSAT1/Project/Build Quest App (.apk)")]
        public static void BuildApk()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) { Debug.LogError("EOSAT1 Quest build: stop Play mode first."); return; }
            if (!AndroidModuleInstalled()) return;
            Configure();

            var scenes = new List<string>();
            foreach (EditorBuildSettingsScene s in EditorBuildSettings.scenes) if (s.enabled) scenes.Add(s.path);
            if (scenes.Count == 0)
            {
                Debug.LogError("EOSAT1 Quest build: no scenes in the build list (File > Build Profiles > Scene List). Add Assets/Scenes/EOSAT1_Main.unity.");
                return;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(ApkPath));
            var options = new BuildPlayerOptions
            {
                scenes = scenes.ToArray(),
                locationPathName = ApkPath,
                target = BuildTarget.Android,
                targetGroup = BuildTargetGroup.Android,
                options = BuildOptions.None,
            };
            EditorUserBuildSettings.buildAppBundle = false;          // an .apk to install, not a store bundle
            BuildReport report = BuildPipeline.BuildPlayer(options);
            if (report.summary.result == BuildResult.Succeeded)
            {
                Debug.Log("EOSAT1 Quest build: done, " + (report.summary.totalSize / (1024f * 1024f)).ToString("0.0") + " MB -> " + Path.GetFullPath(ApkPath) +
                          "\nInstall it on the Quest (developer mode on, USB cable): Meta Quest Developer Hub or SideQuest, or 'adb install -r' with the path above.");
                EditorUtility.RevealInFinder(ApkPath);
            }
            else Debug.LogError("EOSAT1 Quest build: " + report.summary.result + " with " + report.summary.totalErrors + " error(s); see the Console above.");
        }
    }
}
