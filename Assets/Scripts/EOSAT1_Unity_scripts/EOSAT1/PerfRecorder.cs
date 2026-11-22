using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.XR;

namespace EOSAT1
{
    /// <summary>
    /// Measures the frame rate over a timed run (target spec DC26: at least 72 fps over a 10-minute replay)
    /// and writes a short report to vr_logs/perf_*.txt and to the log.
    ///
    /// Start it with: key F9 (10 minutes) or F10 (1 minute) on the desktop, the Editor menu EOSAT1 > Tests,
    /// the VR menu, or the command line switch "-perf 600" (seconds).
    ///
    /// Desktop-only extras for measuring a build from the command line:
    ///   -perfscale 2   draw at twice the window resolution in each direction while measuring (a 1920 x 1080
    ///                  window then costs as many pixels as 3840 x 2160, more than a Quest 2's two eyes over Link)
    ///   -perfquit      close the app when the run ends
    ///
    /// In a headset the frame rate is set by the headset (72 Hz by default on a Quest 2), so the numbers that
    /// matter there are "frames over budget" and "dropped frames". On the desktop the run switches VSync off
    /// while it measures, so the figure is how fast the PC can draw the scene, not the monitor's refresh rate.
    /// </summary>
    public class PerfRecorder : MonoBehaviour
    {
        public float targetFps = 72f;

        public bool Running { get; private set; }
        public float Elapsed { get; private set; }
        public float Duration { get; private set; }
        public string LastReport { get; private set; }
        public string LastReportPath { get; private set; }

        float[] samples;
        int count;
        long overflow;
        float worst;
        int savedVSync, savedTargetFrameRate;
        bool changedVSync;
        int droppedAtStart;
        bool haveDropped;
        string startedAs;
        float savedRenderScale = -1f;
        float usedRenderScale = 1f;
        bool shotTaken;
        string shotPath;

        void Start()
        {
            string arg = AppInfo.CommandLineValue("-perf");
            float seconds;
            if (arg != null && float.TryParse(arg, NumberStyles.Float, CultureInfo.InvariantCulture, out seconds) && seconds > 0f)
                StartRun(seconds);
        }

        /// <summary>The recorder in the scene (the quality manager pauses its auto-drop while a run is going).</summary>
        public static PerfRecorder Active { get; private set; }
        void OnEnable() { Active = this; }
        void OnDisable() { if (Active == this) Active = null; }

        float unfocusedSeconds;
        string powerAtStart = "";

        /// <summary>"on AC power (charging)", "on battery (54 %)" ... from Unity's SystemInfo.</summary>
        public static string PowerText()
        {
            BatteryStatus b = SystemInfo.batteryStatus;
            float level = SystemInfo.batteryLevel;
            string pct = level >= 0f ? " (" + (level * 100f).ToString("0", CultureInfo.InvariantCulture) + " %)" : "";
            switch (b)
            {
                case BatteryStatus.Discharging: return "ON BATTERY" + pct;
                case BatteryStatus.Charging: return "on AC power, charging" + pct;
                case BatteryStatus.Full: return "on AC power, battery full";
                case BatteryStatus.NotCharging: return "on AC power, not charging" + pct;
                default: return "power source unknown (desktop PC?)";
            }
        }

        public void StartRun(float seconds)
        {
            if (Running) return;
            unfocusedSeconds = 0f;
            powerAtStart = PowerText();
            Duration = Mathf.Max(1f, seconds);
            int capacity = Mathf.CeilToInt(Duration * 400f);   // room for 400 fps; beyond that only the totals are kept
            if (samples == null || samples.Length < capacity) samples = new float[capacity];
            count = 0;
            overflow = 0;
            worst = 0f;
            Elapsed = 0f;

            XrSession xr = XrSession.Instance;
            bool headset = xr != null && xr.CurrentMode == XrSession.Mode.Headset;
            startedAs = xr != null ? xr.CurrentMode.ToString() : "Desktop";
            changedVSync = !headset;
            if (changedVSync)
            {
                savedVSync = QualitySettings.vSyncCount;
                savedTargetFrameRate = Application.targetFrameRate;
                QualitySettings.vSyncCount = 0;
                Application.targetFrameRate = -1;
            }

            usedRenderScale = 1f;
            savedRenderScale = -1f;
            float scale;
            string scaleArg = AppInfo.CommandLineValue("-perfscale");
            var urp = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            if (!headset && urp != null && scaleArg != null
                && float.TryParse(scaleArg, NumberStyles.Float, CultureInfo.InvariantCulture, out scale))
            {
                savedRenderScale = urp.renderScale;
                urp.renderScale = Mathf.Clamp(scale, 0.5f, 2f);
                usedRenderScale = urp.renderScale;
            }
            shotTaken = false;
            shotPath = null;

            int dropped;
            haveDropped = TryGetDropped(out dropped);
            droppedAtStart = dropped;

            Running = true;
            Debug.Log("EOSAT1 performance run started: " + Duration.ToString("0", CultureInfo.InvariantCulture) + " s, mode " + startedAs);
        }

        static bool TryGetDropped(out int dropped)
        {
            dropped = 0;
            var displays = new List<XRDisplaySubsystem>();
            SubsystemManager.GetSubsystems(displays);
            foreach (XRDisplaySubsystem d in displays)
                if (d.running && d.TryGetDroppedFrameCount(out dropped)) return true;
            return false;
        }

        static bool TryGetRefreshRate(out float hz)
        {
            hz = 0f;
            var displays = new List<XRDisplaySubsystem>();
            SubsystemManager.GetSubsystems(displays);
            foreach (XRDisplaySubsystem d in displays)
                if (d.running && d.TryGetDisplayRefreshRate(out hz)) return true;
            return false;
        }

        void Update()
        {
            if (!Running) return;
            float dt = Time.unscaledDeltaTime;
            Elapsed += dt;
            if (!Application.isFocused) unfocusedSeconds += dt;
            if (count < samples.Length) samples[count++] = dt; else overflow++;
            if (dt > worst) worst = dt;
            if (!shotTaken && Elapsed > Mathf.Min(8f, Duration * 0.5f))
            {
                // one picture of what was being drawn, kept with the report
                shotTaken = true;
                try
                {
                    shotPath = Path.Combine(AppInfo.LogFolder, "perf_" + DateTime.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture) + ".png");
                    ScreenCapture.CaptureScreenshot(shotPath);
                }
                catch (Exception) { shotPath = null; }
            }
            if (Elapsed >= Duration) Finish();
        }

        void Finish()
        {
            Running = false;
            if (changedVSync)
            {
                QualitySettings.vSyncCount = savedVSync;
                Application.targetFrameRate = savedTargetFrameRate;
            }
            if (savedRenderScale > 0f)
            {
                var urp = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
                if (urp != null) urp.renderScale = savedRenderScale;
            }

            long frames = count + overflow;
            float budget = 1f / targetFps;
            int over = 0, hitches = 0;
            for (int i = 0; i < count; i++)
            {
                if (samples[i] > budget * 1.05f) over++;       // 5 % allowance for timer jitter
                if (samples[i] > 0.050f) hitches++;
            }
            float[] sorted = new float[count];
            Array.Copy(samples, sorted, count);
            Array.Sort(sorted);
            float median = count > 0 ? sorted[count / 2] : 0f;
            float p99 = count > 0 ? sorted[Mathf.Min(count - 1, Mathf.FloorToInt(count * 0.99f))] : 0f;
            float p999 = count > 0 ? sorted[Mathf.Min(count - 1, Mathf.FloorToInt(count * 0.999f))] : 0f;

            CultureInfo inv = CultureInfo.InvariantCulture;
            var sb = new StringBuilder();
            sb.AppendLine("EOSAT-1 performance run (DC26: at least " + targetFps.ToString("0", inv) + " fps)");
            sb.AppendLine("  when: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", inv) + "   mode: " + startedAs
                + "   " + (Application.isEditor ? "Unity Editor" : "standalone build") + "   screen " + Screen.width + " x " + Screen.height
                + (usedRenderScale != 1f ? "   drawn at x" + usedRenderScale.ToString("0.##", inv) + " = " + Mathf.RoundToInt(Screen.width * usedRenderScale) + " x " + Mathf.RoundToInt(Screen.height * usedRenderScale) : ""));
            sb.AppendLine("  graphics: " + SystemInfo.graphicsDeviceName + "   cpu: " + SystemInfo.processorType);
            QualityManager qm = QualityManager.Instance;
            sb.AppendLine("  quality preset: " + (qm != null ? QualityManager.Name(qm.Current) + (qm.Auto ? " (auto-drop paused during the run)" : "") : "as built")
                + "   power: " + powerAtStart + (PowerText() != powerAtStart ? " -> " + PowerText() : ""));
            sb.AppendLine("  app window not focused for " + unfocusedSeconds.ToString("0", inv) + " s of the run"
                + (unfocusedSeconds > 1f ? "  (Windows / the GPU driver may cap a background window, often near 60 fps)" : ""));
            float hz;
            if (TryGetRefreshRate(out hz)) sb.AppendLine("  headset refresh rate: " + hz.ToString("0.#", inv) + " Hz");
            sb.AppendLine("  duration " + Elapsed.ToString("0.0", inv) + " s, " + frames + " frames");
            sb.AppendLine("  average " + (frames / Mathf.Max(Elapsed, 1e-6f)).ToString("0.0", inv) + " fps"
                + "   median frame " + (median * 1000f).ToString("0.00", inv) + " ms (" + (median > 0 ? 1f / median : 0f).ToString("0", inv) + " fps)");
            sb.AppendLine("  slowest 1 % of frames: " + (p99 * 1000f).ToString("0.00", inv) + " ms (" + (p99 > 0 ? 1f / p99 : 0f).ToString("0", inv) + " fps)"
                + "   slowest 0.1 %: " + (p999 * 1000f).ToString("0.00", inv) + " ms"
                + "   worst frame: " + (worst * 1000f).ToString("0.0", inv) + " ms");
            sb.AppendLine("  frames slower than the " + targetFps.ToString("0", inv) + " fps budget (" + (budget * 1000f).ToString("0.0", inv) + " ms): "
                + over + " of " + count + " (" + (count > 0 ? 100.0 * over / count : 0.0).ToString("0.00", inv) + " %)   hitches over 50 ms: " + hitches);
            int dropped;
            if (haveDropped && TryGetDropped(out dropped))
                sb.AppendLine("  frames dropped by the headset compositor during the run: " + (dropped - droppedAtStart));
            bool pass = p99 <= budget * 1.05f;
            sb.AppendLine("  criterion: 99 % of frames within the " + targetFps.ToString("0", inv) + " fps budget  ->  " + (pass ? "PASS" : "FAIL"));
            if (startedAs != "Headset")
                sb.AppendLine("  NOTE: not measured in the headset. VSync was off for this run; a headset draws two eyes at a higher resolution.");
            LastReport = sb.ToString();

            try
            {
                LastReportPath = Path.Combine(AppInfo.LogFolder, "perf_" + DateTime.Now.ToString("yyyyMMdd_HHmmss", inv) + ".txt");
                File.WriteAllText(LastReportPath, LastReport);
            }
            catch (Exception e)
            {
                LastReportPath = "(not saved: " + e.Message + ")";
            }
            Debug.Log("EOSAT1 PERF REPORT\n" + LastReport + "  saved to: " + LastReportPath + (shotPath != null ? "\n  picture: " + shotPath : ""));
            if (!Application.isEditor && AppInfo.HasCommandLineSwitch("-perfquit")) Application.Quit();
        }

        void OnGUI()
        {
            Event e = Event.current;
            if (e.type == EventType.KeyDown && !Running)
            {
                if (e.keyCode == KeyCode.F9) { StartRun(600f); e.Use(); }
                else if (e.keyCode == KeyCode.F10) { StartRun(60f); e.Use(); }
            }
            if (Running)
            {
                GUI.Label(new Rect(Screen.width * 0.5f - 150f, Screen.height - 24f, 300f, 22f),
                    "performance run: " + Elapsed.ToString("0") + " / " + Duration.ToString("0") + " s");
            }
        }
    }
}
