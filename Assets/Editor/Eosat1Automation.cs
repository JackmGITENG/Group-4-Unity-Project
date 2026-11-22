using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace EOSAT1.EditorTools
{
    /// <summary>
    /// One-command jobs for Design Day (also runnable from the command line with -executeMethod):
    ///
    ///   EOSAT1.EditorTools.Eosat1Automation.BuildDesignDay     user build  -> Builds/EOSAT1_Windows      (EOSAT1_USER_BUILD:
    ///                                                           no LP test panel, no debug tools)
    ///                                                           developer build -> Builds/EOSAT1_Windows_DEV (tests, Dev tools)
    ///                                                           + vr_kit, the pre-flight check, the offline demo recording
    ///   EOSAT1.EditorTools.Eosat1Automation.RunAllLpTests       Play mode with the simulated headset, all LP tests 1-19
    ///                                                           unattended, report in vr_logs, then leaves Play mode
    ///   EOSAT1.EditorTools.Eosat1Automation.TakePanelShots      same, panel screenshots in English and French
    ///   EOSAT1.EditorTools.Eosat1Automation.ConfigureXrBatch    EOSAT1 > Project > Configure XR, then saves
    ///
    /// With -eosatQuit on the command line the Editor closes when the job is done (exit code 0 = OK).
    /// </summary>
    public static class Eosat1Automation
    {
        public const string UserBuildFolder = "Builds/EOSAT1_Windows";
        public const string DevBuildFolder = "Builds/EOSAT1_Windows_DEV";
        const string QuitAfterPlayKey = "EOSAT1.QuitAfterPlay";

        static bool QuitWanted { get { return Array.IndexOf(Environment.GetCommandLineArgs(), "-eosatQuit") >= 0; } }

        // ------------------------------------------------------------------ builds

        [MenuItem("EOSAT1/Build/Design Day: user build + developer build")]
        public static void BuildDesignDay()
        {
            // -eosatOnly user | dev builds just one of the two (e.g. while the other folder's EOSAT1.exe is running a test)
            string only = null;
            string[] args = Environment.GetCommandLineArgs();
            int k = Array.IndexOf(args, "-eosatOnly");
            if (k >= 0 && k + 1 < args.Length) only = args[k + 1].ToLowerInvariant();
            bool ok = (only == "dev" || Build(UserBuildFolder, true)) && (only == "user" || Build(DevBuildFolder, false));
            Debug.Log(ok ? "EOSAT1 Design Day builds OK: " + Path.GetFullPath(UserBuildFolder) + " and " + Path.GetFullPath(DevBuildFolder)
                         : "EOSAT1 Design Day builds FAILED (see above)");
            if (QuitWanted) EditorApplication.Exit(ok ? 0 : 1);
        }

        static bool Build(string folder, bool userBuild)
        {
            var options = new BuildPlayerOptions
            {
                scenes = new[] { Eosat1ProjectSetup.MainScenePath },
                locationPathName = folder + "/EOSAT1.exe",
                target = BuildTarget.StandaloneWindows64,
                targetGroup = BuildTargetGroup.Standalone,
                options = BuildOptions.None,
                extraScriptingDefines = userBuild ? new[] { "EOSAT1_USER_BUILD" } : new string[0]
            };
            BuildReport report = BuildPipeline.BuildPlayer(options);
            BuildSummary s = report.summary;
            if (s.result != BuildResult.Succeeded)
            {
                Debug.LogError("EOSAT1 build FAILED (" + folder + "): " + s.result + ", " + s.totalErrors + " error(s)");
                return false;
            }
            CopyKit(folder);
            Debug.Log("EOSAT1 " + (userBuild ? "user" : "developer") + " build OK: " + Path.GetFullPath(folder) + "  ("
                + (s.totalSize / (1024.0 * 1024.0)).ToString("0") + " MB, " + s.totalWarnings + " warnings, " + s.totalTime.TotalSeconds.ToString("0") + " s)");
            return true;
        }

        /// <summary>Everything the booth needs next to the .exe: test kit, pre-flight check, settings, offline demo recording.</summary>
        static void CopyKit(string folder)
        {
            string kit = Path.Combine(folder, "vr_kit");
            Directory.CreateDirectory(kit);
            if (Directory.Exists("tools/vr_kit"))
                foreach (string f in Directory.GetFiles("tools/vr_kit"))
                {
                    string ext = Path.GetExtension(f).ToLowerInvariant();
                    if (ext == ".py" || ext == ".csv" || ext == ".ndjson" || ext == ".md" || ext == ".bat")
                        File.Copy(f, Path.Combine(kit, Path.GetFileName(f)), true);
                }
            if (Directory.Exists("tools/demo_pc"))
                foreach (string f in Directory.GetFiles("tools/demo_pc"))
                    File.Copy(f, Path.Combine(folder, Path.GetFileName(f)), true);

            // offline backup: one recorded live session that always shows first on the Recordings page (demo_*.ndjson)
            string logs = Path.Combine(folder, "vr_logs");
            Directory.CreateDirectory(logs);
            string demo = "tools/demo_pc/recordings/demo_vr_stub_session.ndjson";
            if (File.Exists(demo)) File.Copy(demo, Path.Combine(logs, Path.GetFileName(demo)), true);

            // Design Day settings (client, 18 Nov 2026) when the folder has none; an existing file is kept
            string settings = Path.Combine(folder, "eosat1_settings.json");
            if (!File.Exists(settings))
            {
                var d = new AppSettings { source = "ws", language = "en", quality = "high", autoQuality = true };
                File.WriteAllText(settings, JsonUtility.ToJson(d, true));
            }
        }

        // ------------------------------------------------------------------ Play-mode jobs

        [MenuItem("EOSAT1/Tests/Run ALL LP tests unattended (simulated headset)")]
        public static void RunAllLpTests() { StartPlayJob("all"); }

        [MenuItem("EOSAT1/Tests/Panel screenshots EN + FR (simulated headset)")]
        public static void TakePanelShots() { StartPlayJob("shots"); }

        static void StartPlayJob(string job)
        {
            if (EditorApplication.isPlaying) { Debug.LogWarning("EOSAT1: stop Play mode first."); return; }
            EditorSceneManager.OpenScene(Eosat1ProjectSetup.MainScenePath);
            EditorPrefs.SetBool(XrSession.SimulatePrefKey, true);
            EditorPrefs.SetString(LpTestRunner.AutoPrefKey, job);
            EditorPrefs.SetBool(QuitAfterPlayKey, QuitWanted);
            EditorApplication.isPlaying = true;
        }

        [InitializeOnLoadMethod]
        static void WatchPlayMode()
        {
            EditorApplication.playModeStateChanged += s =>
            {
                if (s != PlayModeStateChange.EnteredEditMode || !EditorPrefs.GetBool(QuitAfterPlayKey, false)) return;
                EditorPrefs.DeleteKey(QuitAfterPlayKey);
                EditorApplication.delayCall += () => EditorApplication.Exit(0);
            };
        }

        public static void ConfigureXrBatch()
        {
            Eosat1XrSetup.ConfigureXr();
            AssetDatabase.SaveAssets();
            if (QuitWanted) EditorApplication.Exit(0);
        }
    }
}
