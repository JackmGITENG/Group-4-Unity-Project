using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace EOSAT1.EditorTools
{
    /// <summary>Developer conveniences (menu EOSAT1 > Dev and EOSAT1 > Build).</summary>
    public static class Eosat1DevMenu
    {
        const string SimulateMenu = "EOSAT1/Dev/Simulate headset on desktop (mouse) in Play mode %#&s";

        /// <summary>
        /// When ticked, Play mode builds the VR rig without a headset: hold the right mouse button to turn the
        /// head, and the right "hand" points where the mouse is. For checking VR behaviour at a desk.
        /// </summary>
        [MenuItem(SimulateMenu)]
        static void ToggleSimulate()
        {
            bool on = !EditorPrefs.GetBool(XrSession.SimulatePrefKey, false);
            EditorPrefs.SetBool(XrSession.SimulatePrefKey, on);
            Debug.Log("EOSAT1: simulated headset in Play mode is now " + (on ? "ON" : "OFF"));
        }

        [MenuItem(SimulateMenu, true)]
        static bool ToggleSimulateValidate()
        {
            Menu.SetChecked(SimulateMenu, EditorPrefs.GetBool(XrSession.SimulatePrefKey, false));
            return !EditorApplication.isPlaying;
        }

        /// <summary>
        /// One click to test the ICD issue-2 extras: the next Play reads vr_stub.py on this PC over TCP (state 8100, power
        /// 8102, requests 8104), with power and the request page ("Flight director present") on. Start the stub first:
        /// double-click tools\vr_kit\start_stub.bat. Saved in eosat1_settings.json.
        /// </summary>
        [MenuItem("EOSAT1/Dev/Data: live vr_stub on this PC over TCP (power + requests ON)")]
        static void UseLocalStub()
        {
            AppSettings s = AppSettings.Current;
            s.source = "tcp";
            s.host = "127.0.0.1";
            s.port = 8100;
            s.powerPort = 8102;
            s.requestPort = 8104;
            s.requestHost = "";
            s.powerOn = true;
            s.requestsAtStart = true;
            s.bodyFrame = "nadir";
            Report(s, "vr_stub.py over TCP on 127.0.0.1 (state 8100, power 8102, requests 8104). Start tools/vr_kit/start_stub.bat first.");
        }

        /// <summary>
        /// The same stub over WebSocket (ws://127.0.0.1:8101/vr, :8103/vr, :8105/vr/requests): the Design Day code path
        /// without the internet. Start tools\vr_kit\start_stub.bat first.
        /// </summary>
        [MenuItem("EOSAT1/Dev/Data: live vr_stub on this PC over WebSocket (power + requests ON)")]
        static void UseLocalStubWs()
        {
            AppSettings s = AppSettings.Current;
            s.source = "ws";
            s.url = "ws://127.0.0.1:8101/vr";
            s.powerUrl = "ws://127.0.0.1:8103/vr";
            s.requestUrl = "ws://127.0.0.1:8105/vr/requests";
            s.powerOn = true;
            s.requestsAtStart = true;
            s.bodyFrame = "nadir";
            Report(s, "vr_stub.py over WebSocket (ws://127.0.0.1:8101/vr, :8103/vr, :8105/vr/requests). Start tools/vr_kit/start_stub.bat first.");
        }

        /// <summary>
        /// Design Day (client, 18 Nov 2026): the cloud addresses wss://ops.c2o.live/vr, /vr/power, /vr/requests. Power and
        /// the request page start OFF (both optional; switch them on in the VR menu when the client is there).
        /// </summary>
        [MenuItem("EOSAT1/Dev/Data: cloud wss (ops.c2o.live) - Design Day")]
        static void UseCloud()
        {
            AppSettings s = AppSettings.Current;
            s.source = "ws";
            s.url = AppSettings.CloudStateUrl;
            s.powerUrl = AppSettings.CloudPowerUrl;
            s.requestUrl = AppSettings.CloudRequestUrl;
            s.powerOn = false;
            s.requestsAtStart = false;
            s.bodyFrame = "nadir";
            Report(s, "the cloud: " + AppSettings.CloudStateUrl + " (power and requests off until switched on in the menu).");
        }

        /// <summary>Back to the CSV file assigned to the Controller in the scene, with the issue-2 links off.</summary>
        [MenuItem("EOSAT1/Dev/Data: sample file in the scene (power + requests OFF)")]
        static void UseSampleFile()
        {
            AppSettings s = AppSettings.Current;
            s.source = "csv";
            s.powerOn = false;
            s.requestsAtStart = false;
            Report(s, "the Controller's Csv File; power and request links off.");
        }

        static void Report(AppSettings s, string what)
        {
            Debug.Log(s.Save()
                ? "EOSAT1: next Play reads " + what + " Saved in " + AppSettings.FilePath
                : "EOSAT1: could not save " + AppSettings.FilePath);
        }

        /// <summary>Closes and reopens this project (needed once after a package with a native plug-in is added).</summary>
        [MenuItem("EOSAT1/Dev/Restart the Editor")]
        static void RestartEditor()
        {
            if (EditorApplication.isPlaying) { Debug.LogWarning("EOSAT1: stop Play mode first."); return; }
            if (!UnityEditor.SceneManagement.EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            EditorApplication.OpenProject(Directory.GetCurrentDirectory());
        }

        [System.Runtime.InteropServices.DllImport("kernel32", SetLastError = true, CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        static extern System.IntPtr LoadLibraryW(string path);

        /// <summary>Diagnostic: can Windows load the OpenXR plug-in libraries? Prints the Windows error code if not.</summary>
        [MenuItem("EOSAT1/Dev/Check OpenXR native libraries")]
        static void CheckOpenXrLibraries()
        {
            var info = UnityEditor.PackageManager.PackageInfo.FindForAssetPath("Packages/com.unity.xr.openxr");
            if (info == null) { Debug.LogError("EOSAT1: OpenXR package not found."); return; }
            string[] files =
            {
                Path.Combine(info.resolvedPath, "Runtime", "windows", "x64", "UnityOpenXR.dll"),
                Path.Combine(info.resolvedPath, "RuntimeLoaders", "windows", "x64", "openxr_loader.dll")
            };
            var sb = new System.Text.StringBuilder("EOSAT1 OpenXR library check\n");
            foreach (string f in files)
            {
                System.IntPtr h = LoadLibraryW(f);
                int err = System.Runtime.InteropServices.Marshal.GetLastWin32Error();
                sb.AppendLine("  " + f + "  exists=" + File.Exists(f) + "  " + (h != System.IntPtr.Zero ? "LOADED" : "FAILED, Windows error " + err + ": " + new System.ComponentModel.Win32Exception(err).Message));
            }
            string runtime = (string)Microsoft.Win32.Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Khronos\OpenXR\1", "ActiveRuntime", null);
            sb.AppendLine("  active OpenXR runtime (registry): " + (runtime ?? "none installed"));
            Debug.Log(sb.ToString());
        }

        // ------------------------------------------------------------------ build

        public const string WindowsBuildFolder = "Builds/EOSAT1_Windows";
        public const string WindowsExe = WindowsBuildFolder + "/EOSAT1.exe";

        /// <summary>
        /// Windows build for a PC with Quest Link / Air Link (the PC does not need Unity). The Builds folder is
        /// ignored by git. The test kit (vr_stub.py) is copied next to the .exe so the folder is self-contained.
        /// </summary>
        [MenuItem("EOSAT1/Build/Windows build for Quest Link (Builds\\EOSAT1_Windows) %#&b")]
        public static void BuildWindows()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) { Debug.LogError("EOSAT1 build: stop Play mode first."); return; }

            var options = new BuildPlayerOptions
            {
                scenes = new[] { Eosat1ProjectSetup.MainScenePath },
                locationPathName = WindowsExe,
                target = BuildTarget.StandaloneWindows64,
                targetGroup = BuildTargetGroup.Standalone,
                options = BuildOptions.None
            };
            BuildReport report = BuildPipeline.BuildPlayer(options);
            BuildSummary s = report.summary;
            if (s.result != BuildResult.Succeeded)
            {
                Debug.LogError("EOSAT1 build FAILED: " + s.result + ", " + s.totalErrors + " error(s). See the Console above.");
                return;
            }

            // the test data source travels with the build
            string kit = "tools/vr_kit";
            if (Directory.Exists(kit))
            {
                string dest = Path.Combine(WindowsBuildFolder, "vr_kit");
                Directory.CreateDirectory(dest);
                foreach (string f in Directory.GetFiles(kit, "*.py"))
                    File.Copy(f, Path.Combine(dest, Path.GetFileName(f)), true);
            }

            // Design Day settings next to the .exe (client, 18 Nov 2026): the cloud WebSocket link, the client's axis names,
            // the ground track page; power and requests off until switched on in the menu. An existing file is kept,
            // so a setting changed on the demo PC survives a rebuild.
            string settings = Path.Combine(WindowsBuildFolder, "eosat1_settings.json");
            if (!File.Exists(settings))
            {
                var d = new AppSettings { source = "ws", language = AppSettings.Current.language };
                File.WriteAllText(settings, JsonUtility.ToJson(d, true));
                Debug.Log("EOSAT1 build: wrote the Design Day settings (cloud wss) to " + Path.GetFullPath(settings));
            }

            Debug.Log("EOSAT1 build OK: " + Path.GetFullPath(WindowsExe)
                + "\n  size " + (s.totalSize / (1024.0 * 1024.0)).ToString("0") + " MB, " + s.totalWarnings + " warning(s), took "
                + s.totalTime.TotalSeconds.ToString("0") + " s");
        }

        [MenuItem("EOSAT1/Build/Run the build: 1-minute performance run (desktop, 4K-equivalent) %#&o")]
        static void RunBuildPerf1() { RunBuild("-desktop -perf 60 -perfscale 2 -perfquit"); }

        [MenuItem("EOSAT1/Build/Run the build: 10-minute performance run (desktop, 4K-equivalent) %#&p")]
        static void RunBuildPerf10() { RunBuild("-desktop -perf 600 -perfscale 2 -perfquit"); }

        [MenuItem("EOSAT1/Build/Run the build (headset if available)")]
        static void RunBuildPlain() { RunBuild(""); }

        /// <summary>Starts the Windows build in a 1920 x 1080 window, with its log in Builds/EOSAT1_Windows/vr_logs.</summary>
        static void RunBuild(string extraArgs)
        {
            string exe = Path.GetFullPath(WindowsExe);
            if (!File.Exists(exe)) { Debug.LogError("EOSAT1: build first (EOSAT1 > Build > Windows build). Not found: " + exe); return; }
            string logs = Path.Combine(Path.GetDirectoryName(exe), "vr_logs");
            Directory.CreateDirectory(logs);
            string args = "-screen-fullscreen 0 -screen-width 1920 -screen-height 1080 -logFile \"" + Path.Combine(logs, "player.log") + "\" " + extraArgs;
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe, args) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe) });
            Debug.Log("EOSAT1: started " + exe + " " + args);
        }
    }
}
