using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace EOSAT1
{
    /// <summary>
    /// Unattended runs of the LP tests and of the panel screenshots (Design Day tasks E and J), so a full pass can be
    /// repeated after every change without anyone pressing buttons:
    ///
    ///   build:   EOSAT1.exe -simvr -lpall -lpquit       all LP tests 1-20 (Test 8 trials done automatically), one report
    ///            EOSAT1.exe -simvr -shots -lpquit       PNG of every panel in English and French, plus three full views
    ///   Editor:  EOSAT1 > Tests > Run ALL LP tests unattended (simulated headset), or the batch entry points in
    ///            Eosat1Automation (the Editor sets the EditorPrefs key below before entering Play mode).
    ///
    /// The report is lp_report_ALL_<date>.txt in vr_logs; the pictures go to vr_logs/shots_<date>/.
    /// Developer builds only (like the rest of the LP test runner).
    /// </summary>
    public partial class LpTestRunner
    {
        /// <summary>Editor: "all" or "shots" makes the next Play run that job, then leave Play mode.</summary>
        public const string AutoPrefKey = "EOSAT1.AutoRun";

        bool autoChecked;
        public bool AutoRunning { get; private set; }
        /// <summary>Full path of the last unattended report or screenshot folder.</summary>
        public string LastAutoOutput { get; private set; }

        void Update()
        {
            if (autoChecked) return;
            autoChecked = true;
            if (!AppInfo.DebugFeatures) return;
            string job = null;
            if (AppInfo.HasCommandLineSwitch("-lpall")) job = "all";
            else if (AppInfo.HasCommandLineSwitch("-shots")) job = "shots";
#if UNITY_EDITOR
            string pref = UnityEditor.EditorPrefs.GetString(AutoPrefKey, "");
            if (job == null && pref.Length > 0) job = pref;
            UnityEditor.EditorPrefs.DeleteKey(AutoPrefKey);
#endif
            if (job == "all") StartCoroutine(AutoAll());
            else if (job == "shots") StartCoroutine(AutoShots());
        }

        IEnumerator WaitForInterface()
        {
            float t0 = Time.unscaledTime;
            VrInterface ui = FindAnyObjectByType<VrInterface>();
            while ((ui == null || !ui.Built) && Time.unscaledTime - t0 < 30f)
            {
                yield return null;
                if (ui == null) ui = FindAnyObjectByType<VrInterface>();
            }
            yield return new WaitForSecondsRealtime(3f);      // let the first frames arrive
        }

        void FinishAuto()
        {
            AutoRunning = false;
            if (AppInfo.HasCommandLineSwitch("-lpquit") && !Application.isEditor) Application.Quit();
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#endif
        }

        static string Header(string what)
        {
            XrSession xr = XrSession.Instance;
            CultureInfo inv = CultureInfo.InvariantCulture;
            var sb = new StringBuilder();
            sb.AppendLine("EOSAT-1 VR - " + what);
            sb.AppendLine("  when: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", inv) + "   " + (Application.isEditor ? "Unity Editor (Play mode)" : "standalone build")
                + "   view mode: " + (xr != null ? xr.CurrentMode + " (" + xr.ModeNote + ")" : "?"));
            sb.AppendLine("  data source at start: " + AppSettings.Current.source + "   graphics: " + SystemInfo.graphicsDeviceName
                + "   power: " + PerfRecorder.PowerText());
            sb.AppendLine("  run unattended (LpTestRunnerAuto); Test 8 trials pressed by the script, 7 s cut + 4 s restore each");
            sb.AppendLine("============================================================");
            return sb.ToString();
        }

        // ------------------------------------------------------------------ all LP tests

        IEnumerator AutoAll()
        {
            AutoRunning = true;
            yield return WaitForInterface();
            var all = new StringBuilder();
            all.Append(Header("all LP tests 1-24"));

            // 1, 2, 9, 3, 4, 5, 6, 10, 7 (offline)
            RunAllOffline();
            all.AppendLine(report);

            // 8: lost data, three trials on the sample file
            yield return AutoTest8(all);
            all.AppendLine("------------------------------------------------------------");

            // 11-20 (16 switches to the sample file by itself; 17 runs its own TCP and WebSocket feeds)
            RunExtended();
            yield return null;
            while (ExtendedRunning) yield return null;
            all.AppendLine(report);

            // 21-31, Design Day (27 Nov 2026): tutorial, return-home question, bad-data sound, orbit path parity, mission start,
            // ground station, tutorial highlights / eager user / clearance, vectors, Sun position
            yield return RunDesignDayTests(all);

            string text = all.ToString();
            int pass = Count(text, "PASS"), fail = Count(text, "FAIL"), skipped = Count(text, "SKIPPED");
            text += "\nSUMMARY: " + pass + " PASS, " + fail + " FAIL, " + skipped + " SKIPPED (counted words in the report above)\n";
            string name = "lp_report_ALL_" + DateTime.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture) + ".txt";
            string path = Path.Combine(AppInfo.LogFolder, name);
            try { File.WriteAllText(path, text); } catch (Exception e) { path = "(not saved: " + e.Message + ")"; }
            LastAutoOutput = path;
            report = text;
            Debug.Log("EOSAT1 LP AUTO REPORT saved to " + path + "\n" + text);
            yield return new WaitForSecondsRealtime(1f);
            FinishAuto();
        }

        static int Count(string s, string word)
        {
            int n = 0, i = 0;
            while ((i = s.IndexOf(word, i, StringComparison.Ordinal)) >= 0) { n++; i += word.Length; }
            return n;
        }

        IEnumerator AutoTest8(StringBuilder all)
        {
            VizController.SourceKind kindBefore = viz.sourceKind;
            bool switched = !(viz.Source is CsvFrameSource);
            if (switched)
            {
                viz.sourceKind = VizController.SourceKind.CsvFile;
                IFrameSource s = viz.MakeConfiguredSource();
                if (s == null) { viz.sourceKind = kindBefore; all.AppendLine("LP1  TEST 8 - SKIPPED: the sample file is not assigned in the scene."); yield break; }
                viz.UseSource(s);
                yield return new WaitForSecondsRealtime(2f);
            }
            viz.Unfreeze();
            PlaybackController pb = FindAnyObjectByType<PlaybackController>();
            if (pb != null) pb.Resume();
            // let the feed settle first: the offline tests just above block the main thread for several seconds, and the
            // sample-file reader catches up on the rows it owes for a moment afterwards (a person always waits here too)
            yield return new WaitForSecondsRealtime(3f);
            pauseTimes.Clear();
            resumeTimes.Clear();
            for (int i = 0; i < 3; i++)
            {
                PauseReplay();
                yield return new WaitForSecondsRealtime(7f);
                ResumeReplay();
                yield return new WaitForSecondsRealtime(4f);
            }
            ShowTrials();
            all.AppendLine(report);
            if (switched)
            {
                viz.sourceKind = kindBefore;
                IFrameSource back = viz.MakeConfiguredSource();
                if (back != null) viz.UseSource(back);
                all.AppendLine("  (data source switched to the sample file for Test 8 and restored to " + kindBefore + ")");
            }
        }

        // ------------------------------------------------------------------ screenshots

        IEnumerator AutoShots()
        {
            AutoRunning = true;
            yield return WaitForInterface();
            VrInterface ui = FindAnyObjectByType<VrInterface>();
            string dir = Path.Combine(AppInfo.LogFolder, "shots_" + DateTime.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture));
            Directory.CreateDirectory(dir);
            LastAutoOutput = dir;
            var log = new StringBuilder(Header("panel screenshots"));

            bool frenchBefore = Loc.French;
            if (frames5Cache == null && csv5s != null) frames5Cache = LoadFrames(csv5s);
            ui.SetShowStatus(true);
            ui.SetShowMissionData(true);

            foreach (bool fr in new[] { false, true })
            {
                Loc.SetFrench(fr);
                string lang = fr ? "FR" : "EN";
                // an eclipse seen from its start (longest sunlight text), with the power block of the sample file
                StateFrame last = null;
                if (frames5Cache != null)
                    foreach (StateFrame g in frames5Cache)
                        if (g.MetS >= 1900 && g.MetS <= 2600) { viz.ApplyFrame(g, FrameBuffer.ToPose(g)); last = g; }
                if (last != null) viz.FreezeAt(last);
                yield return new WaitForSecondsRealtime(1.0f);

                Shot(ui.Status.Canvas, Path.Combine(dir, "status_" + lang + ".png"), log);
                Shot(ui.Plot.Canvas, Path.Combine(dir, "spin_rate_" + lang + ".png"), log);
                if (ui.OrbitMap != null) Shot(ui.OrbitMap.Canvas, Path.Combine(dir, "orbit2d_" + lang + ".png"), log);
                Shot(ui.GroundTrack.Canvas, Path.Combine(dir, "ground_track_" + lang + ".png"), log);
                if (ui.PanelMenuButton != null) Shot(ui.PanelMenuButton.GetComponentInParent<Canvas>(), Path.Combine(dir, "menu_button_" + lang + ".png"), log);

                foreach (string page in new[] { "Views", "Time", "Show", "Info", "Help", "DataLink", "Requests" })
                {
                    ui.Menu.ShowPage(page);
                    yield return new WaitForSecondsRealtime(0.4f);
                    Shot(ui.Menu.Canvas, Path.Combine(dir, "menu_" + page + "_" + lang + ".png"), log);
                }
                ui.Menu.SetOpen(false);

                // the whole view, as the simulated headset sees it: ahead, left (status), right (mission data column)
                XrSession xr = XrSession.Instance;
                if (xr != null && xr.CurrentMode == XrSession.Mode.SimulatedHeadset)
                {
                    foreach (var look in new[] { (0f, "ahead"), (-42f, "left"), (42f, "right") })
                    {
                        xr.SetSimulatedLook(look.Item1, 6f);
                        yield return new WaitForSecondsRealtime(0.6f);
                        string p = Path.Combine(dir, "view_" + look.Item2 + "_" + lang + ".png");
                        ScreenCapture.CaptureScreenshot(p);
                        log.AppendLine("  " + Path.GetFileName(p) + "  (game view, " + Screen.width + " x " + Screen.height + ")");
                        yield return new WaitForSecondsRealtime(0.6f);
                    }
                    xr.SetSimulatedLook(0f, 0f);
                }
                viz.Unfreeze();
            }

            Loc.SetFrench(frenchBefore);
            File.WriteAllText(Path.Combine(dir, "shots.txt"), log.ToString());
            Debug.Log("EOSAT1 screenshots saved to " + dir);
            yield return new WaitForSecondsRealtime(1f);
            FinishAuto();
        }

        /// <summary>
        /// Picture of one world-space panel, square on, through a temporary orthographic camera placed just in front of it.
        /// What is behind the panel is cut off by the far plane, so only the panel is in the picture.
        /// </summary>
        static void Shot(Canvas c, string path, StringBuilder log)
        {
            if (c == null || !c.gameObject.activeInHierarchy) { log.AppendLine("  " + Path.GetFileName(path) + "  (panel hidden, skipped)"); return; }
            var rt = (RectTransform)c.transform;
            float w = rt.rect.width * rt.lossyScale.x, h = rt.rect.height * rt.lossyScale.y;
            int pw = 1400, ph = Mathf.Max(64, Mathf.RoundToInt(pw * h / w));
            var go = new GameObject("EOSAT1 panel shot camera");
            var cam = go.AddComponent<Camera>();
            cam.orthographic = true;
            cam.orthographicSize = h * 0.5f * 1.02f;
            cam.aspect = w / h;
            cam.transform.SetPositionAndRotation(rt.position - rt.forward * 0.3f, Quaternion.LookRotation(rt.forward, rt.up));
            cam.nearClipPlane = 0.01f;
            cam.farClipPlane = 0.32f;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = Color.black;
            cam.enabled = false;
            var data = go.AddComponent<UniversalAdditionalCameraData>();
            data.renderPostProcessing = false;
            var tex = new RenderTexture(pw, ph, 24, RenderTextureFormat.ARGB32);
            tex.antiAliasing = 4;
            cam.targetTexture = tex;
            try
            {
                cam.Render();
                RenderTexture prev = RenderTexture.active;
                RenderTexture.active = tex;
                var img = new Texture2D(pw, ph, TextureFormat.RGB24, false);
                img.ReadPixels(new Rect(0, 0, pw, ph), 0, 0);
                img.Apply();
                RenderTexture.active = prev;
                File.WriteAllBytes(path, img.EncodeToPNG());
                UnityEngine.Object.Destroy(img);
                log.AppendLine(string.Format(CultureInfo.InvariantCulture, "  {0}  ({1} x {2} px; panel {3:0.00} x {4:0.00} m)", Path.GetFileName(path), pw, ph, w, h));
            }
            catch (Exception e) { log.AppendLine("  " + Path.GetFileName(path) + "  FAILED: " + e.Message); }
            finally
            {
                cam.targetTexture = null;
                tex.Release();
                UnityEngine.Object.Destroy(tex);
                UnityEngine.Object.Destroy(go);
            }
        }
    }
}
