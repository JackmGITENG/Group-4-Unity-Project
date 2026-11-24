using System.Collections.Generic;
using UnityEditor;
using UnityEditor.XR.Management;
using UnityEditor.XR.Management.Metadata;
using UnityEditor.XR.OpenXR.Features;
using UnityEngine;
using UnityEngine.XR.Management;
using UnityEngine.XR.OpenXR;
using UnityEngine.XR.OpenXR.Features;
using UnityEngine.XR.OpenXR.Features.Interactions;

namespace EOSAT1.EditorTools
{
    /// <summary>
    /// XR project settings for running in a Meta Quest 2 from a Windows PC through Quest Link / Air Link
    /// (menu: EOSAT1 > Project > Configure XR). Safe to run again.
    ///
    ///   - XR Plug-in Management: OpenXR loader for the Windows (Standalone) target
    ///   - OpenXR: controller profiles for every PC headset (Quest, Index, Vive, WMR, Khronos Simple, hand tracking),
    ///     multi-pass rendering (24 Nov 2026: with single-pass instanced the see-through objects, i.e. the panels,
    ///     text labels and comfort fade, were drawn in the left eye only on Quest 2 through Link)
    ///   - "Initialize XR on Startup" OFF: XrSession starts XR itself, so the app also runs as the desktop
    ///     view when no headset is connected (DC19) without errors.
    /// </summary>
    public static class Eosat1XrSetup
    {
        /// <summary>
        /// Fallback if a headset test shows the Meta runtime misbehaving with the extra profiles enabled (Unity forum
        /// reports of "failed to suggest bindings" with Vive / Index on the Oculus runtime; normally only logged): keep
        /// Oculus Touch, Quest Touch Plus / Pro and the session-state log, switch the other controller profiles off.
        /// Rebuild afterwards. EOSAT1 > Project > Configure XR turns them all on again.
        /// </summary>
        [MenuItem("EOSAT1/Project/Fallback: Quest-only controller profiles")]
        public static void QuestOnlyProfiles()
        {
            OpenXRSettings openxr = OpenXRSettings.GetSettingsForBuildTargetGroup(BuildTargetGroup.Standalone);
            if (openxr == null) { Debug.LogError("EOSAT1 XR setup: no OpenXR settings for the Windows target."); return; }
            OpenXRFeature[] off =
            {
                openxr.GetFeature<ValveIndexControllerProfile>(), openxr.GetFeature<HTCViveControllerProfile>(),
                openxr.GetFeature<MicrosoftMotionControllerProfile>(), openxr.GetFeature<HPReverbG2ControllerProfile>(),
                openxr.GetFeature<KHRSimpleControllerProfile>(), openxr.GetFeature<HandInteractionProfile>(),
            };
            foreach (OpenXRFeature f in off) if (f != null && f.enabled) { f.enabled = false; EditorUtility.SetDirty(f); }
            AssetDatabase.SaveAssets();
            Debug.Log("EOSAT1 XR setup: Quest-only controller profiles (Oculus Touch, Touch Plus, Touch Pro). Rebuild the app.");
        }

        const string OpenXrLoaderType = "UnityEngine.XR.OpenXR.OpenXRLoader";
        const string GeneralSettingsPath = "Assets/XR/XRGeneralSettingsPerBuildTarget.asset";

        [MenuItem("EOSAT1/Project/Configure XR (OpenXR on Windows for Quest Link)")]
        public static void ConfigureXr()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) { Debug.LogError("EOSAT1 XR setup: stop Play mode first."); return; }

            var done = new List<string>();
            const BuildTargetGroup group = BuildTargetGroup.Standalone;

            // 1. XR Plug-in Management settings object (one per project)
            XRGeneralSettingsPerBuildTarget perTarget;
            if (!EditorBuildSettings.TryGetConfigObject(XRGeneralSettings.settingsKey, out perTarget) || perTarget == null)
            {
                perTarget = AssetDatabase.LoadAssetAtPath<XRGeneralSettingsPerBuildTarget>(GeneralSettingsPath);
                if (perTarget == null)
                {
                    if (!AssetDatabase.IsValidFolder("Assets/XR")) AssetDatabase.CreateFolder("Assets", "XR");
                    perTarget = ScriptableObject.CreateInstance<XRGeneralSettingsPerBuildTarget>();
                    AssetDatabase.CreateAsset(perTarget, GeneralSettingsPath);
                    done.Add("created " + GeneralSettingsPath);
                }
                EditorBuildSettings.AddConfigObject(XRGeneralSettings.settingsKey, perTarget, true);
            }

            if (!perTarget.HasSettingsForBuildTarget(group)) perTarget.CreateDefaultSettingsForBuildTarget(group);
            if (!perTarget.HasManagerSettingsForBuildTarget(group)) perTarget.CreateDefaultManagerSettingsForBuildTarget(group);
            XRGeneralSettings general = perTarget.SettingsForBuildTarget(group);
            XRManagerSettings manager = perTarget.ManagerSettingsForBuildTarget(group);

            // 2. OpenXR loader for Windows
            if (!XRPackageMetadataStore.IsLoaderAssigned(OpenXrLoaderType, group))
            {
                if (XRPackageMetadataStore.AssignLoader(manager, OpenXrLoaderType, group)) done.Add("OpenXR loader assigned to Windows (Standalone)");
                else Debug.LogError("EOSAT1 XR setup: could not assign the OpenXR loader.");
            }

            // 3. XR is started by XrSession at run time, not automatically (desktop fallback without a headset)
            if (general.InitManagerOnStart)
            {
                general.InitManagerOnStart = false;
                done.Add("'Initialize XR on Startup' turned off (XrSession starts XR)");
            }
            EditorUtility.SetDirty(general);
            EditorUtility.SetDirty(manager);
            EditorUtility.SetDirty(perTarget);

            // 4. OpenXR features for Windows: Quest 2 controllers
            FeatureHelpers.RefreshFeatures(group);
            OpenXRSettings openxr = OpenXRSettings.GetSettingsForBuildTargetGroup(group);
            if (openxr == null)
            {
                Debug.LogError("EOSAT1 XR setup: no OpenXR settings for the Windows target.");
            }
            else
            {
                // every PC headset's controllers (Design Day: any OpenXR headset, not only Quest). The input code binds
                // generic usages, so each of these works without code changes; a profile whose extension the runtime
                // lacks is simply not used. No Meta-only extension is required.
                OpenXRFeature[] profiles =
                {
                    openxr.GetFeature<OculusTouchControllerProfile>(),         // Quest 2 / Rift S (Quest Link, Air Link, Steam Link)
                    openxr.GetFeature<MetaQuestTouchPlusControllerProfile>(),  // Quest 3 / 3S
                    openxr.GetFeature<MetaQuestTouchProControllerProfile>(),   // Quest Pro
                    openxr.GetFeature<ValveIndexControllerProfile>(),
                    openxr.GetFeature<HTCViveControllerProfile>(),
                    openxr.GetFeature<MicrosoftMotionControllerProfile>(),     // Windows Mixed Reality
                    openxr.GetFeature<HPReverbG2ControllerProfile>(),
                    openxr.GetFeature<KHRSimpleControllerProfile>(),           // any runtime: the minimum profile
                    openxr.GetFeature<HandInteractionProfile>(),               // hand tracking (pinch = click)
                    openxr.GetFeature<EOSAT1.SessionStateFeature>(),           // logs focus lost / regained, re-applies the view
                };
                foreach (OpenXRFeature f in profiles)
                {
                    if (f == null) { Debug.LogWarning("EOSAT1 XR setup: an interaction profile is missing from this OpenXR version."); continue; }
                    if (f.enabled) continue;
                    f.enabled = true;
                    EditorUtility.SetDirty(f);
                    done.Add("OpenXR: " + f.GetType().Name + " enabled");
                }
                if (openxr.renderMode != OpenXRSettings.RenderMode.MultiPass)
                {
                    openxr.renderMode = OpenXRSettings.RenderMode.MultiPass;
                    done.Add("OpenXR: render mode Multi-pass (panels and labels in both eyes)");
                }
                EditorUtility.SetDirty(openxr);
            }

            AssetDatabase.SaveAssets();
            Debug.Log(done.Count == 0
                ? "EOSAT1 XR setup: nothing to do, XR is already configured."
                : "EOSAT1 XR setup done:\n  " + string.Join("\n  ", done));
        }
    }
}
