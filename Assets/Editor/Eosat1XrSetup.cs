using System.Collections.Generic;
using UnityEditor;
using UnityEditor.XR.Management;
using UnityEditor.XR.Management.Metadata;
using UnityEditor.XR.OpenXR.Features;
using UnityEngine;
using UnityEngine.XR.Management;
using UnityEngine.XR.OpenXR;
using UnityEngine.XR.OpenXR.Features.Interactions;

namespace EOSAT1.EditorTools
{
    /// <summary>
    /// XR project settings for running in a Meta Quest 2 from a Windows PC through Quest Link / Air Link
    /// (menu: EOSAT1 > Project > Configure XR). Safe to run again.
    ///
    ///   - XR Plug-in Management: OpenXR loader for the Windows (Standalone) target
    ///   - OpenXR: Oculus Touch controller profile, single-pass instanced rendering
    ///   - "Initialize XR on Startup" OFF: XrSession starts XR itself, so the app also runs as the desktop
    ///     view when no headset is connected (DC19) without errors.
    /// </summary>
    public static class Eosat1XrSetup
    {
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
                OculusTouchControllerProfile touch = openxr.GetFeature<OculusTouchControllerProfile>();
                if (touch == null) Debug.LogError("EOSAT1 XR setup: Oculus Touch Controller Profile not found.");
                else if (!touch.enabled)
                {
                    touch.enabled = true;
                    EditorUtility.SetDirty(touch);
                    done.Add("OpenXR: Oculus Touch Controller Profile enabled");
                }
                if (openxr.renderMode != OpenXRSettings.RenderMode.SinglePassInstanced)
                {
                    openxr.renderMode = OpenXRSettings.RenderMode.SinglePassInstanced;
                    done.Add("OpenXR: render mode Single Pass Instanced");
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
