using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.EventSystems;

namespace EOSAT1
{
    /// <summary>
    /// LP tests added for Design Day (27 Nov 2026):
    ///   Test 22  "Return to home" asks first: Stay is the default, a double press cannot leave, B = Stay, Leave leaves
    ///   Test 24  the orbit path is the same for csv, tcp and ws: no line joined across a gap, a restart or a review,
    ///            the history is rebuilt when the source changes, and the live feeds get a predicted path
    /// (Test 21, the tutorial, and Test 23, sound, are in LpTestRunnerTutorial.cs and LpTestRunnerAudio.cs.)
    /// </summary>
    public partial class LpTestRunner
    {
        /// <summary>Runs the Design Day tests one after the other and appends their reports.</summary>
        IEnumerator RunDesignDayTests(StringBuilder all)
        {
            Run(RunOrbitParity);
            all.AppendLine(report);
            all.AppendLine("------------------------------------------------------------");
            yield return RunReturnHome(all);
            all.AppendLine("------------------------------------------------------------");
            yield return RunTutorialTest(all);
            all.AppendLine("------------------------------------------------------------");
            yield return RunMissionStartTest(all);
            all.AppendLine("------------------------------------------------------------");
            yield return RunContactAndLiveWingsTest(all);
            all.AppendLine("------------------------------------------------------------");
            yield return RunTutorialHighlightTest(all);
            all.AppendLine("------------------------------------------------------------");
            yield return RunTutorialEagerUserTest(all);
            all.AppendLine("------------------------------------------------------------");
            yield return RunTutorialClearanceTest(all);
            all.AppendLine("------------------------------------------------------------");
            yield return RunVectorsTest(all);
            all.AppendLine("------------------------------------------------------------");
            yield return RunSunPositionTest(all);
            all.AppendLine("------------------------------------------------------------");
            yield return RunAudioTest(all);
            all.AppendLine("------------------------------------------------------------");
        }

        bool designDayRunning;
        public bool DesignDayRunning { get { return designDayRunning; } }

        /// <summary>The IMGUI button: Tests 21-31 on their own.</summary>
        public void RunDesignDayOnly()
        {
            if (!designDayRunning) StartCoroutine(DesignDayOnlyRoutine());
        }

        IEnumerator DesignDayOnlyRoutine()
        {
            designDayRunning = true;
            var all = new StringBuilder();
            try { yield return RunDesignDayTests(all); }
            finally
            {
                designDayRunning = false;
                report = all.ToString();
                Debug.Log("EOSAT1 LP REPORT\n" + report);
                WriteReportFile(report);
            }
        }

        // ------------------------------------------------------------------ test 24: orbit path parity

        void RunOrbitParity()
        {
            string why = NeedViz();
            if (why == null && csv1s == null) why = "Assign 'Csv1s' (sample_vr_frames_1s.csv).";
            OrbitPath path = FindAnyObjectByType<OrbitPath>();
            if (why == null && path == null) why = "No OrbitPath object in the scene.";
            if (why != null) { report = "LP4  TEST 24 - " + why; return; }

            var sb = new StringBuilder();
            sb.AppendLine("LP4  TEST 24 - orbit path: same for the sample file, TCP and the cloud WebSocket (DC1, DC16)");
            List<StateFrame> frames = LoadFrames(csv1s);
            if (frames.Count < 1300) { report = "LP4  TEST 24 - SKIPPED: the 1 s sample file has fewer than 1300 rows."; return; }

            // the largest real step between two following rows (anything longer that is joined is a stray line)
            float realStep = 0f;
            for (int i = 1; i < 1300; i++) realStep = Mathf.Max(realStep, (AxisConverter.Vec(frames[i].PosEciKm) - AxisConverter.Vec(frames[i - 1].PosEciKm)).magnitude);
            float limit = realStep * 1.01f + 0.01f;
            bool ok = true;

            // A) the live history rules, with what a real network and simulator do
            var h = new OrbitHistory();
            for (int i = 0; i < 300; i++)
            {
                h.Add(frames[i]);
                if (i % 10 == 5) h.Add(frames[i]);                         // repeated frame (same sim time)
                if (i % 25 == 7 && i > 3) h.Add(frames[i - 3]);            // late frame, out of order
            }
            bool ordered = true;
            for (int i = 1; i < h.Points.Count; i++) if (h.Points[i].t <= h.Points[i - 1].t) ordered = false;
            bool a1 = ordered && h.Points.Count == 300 && h.Ignored > 0 && OrbitHistory.LongestJoinKm(h.Points) <= limit;
            sb.AppendLine(F("  A1 duplicates and late frames: {0} points kept of 300, {1} ignored, in time order: {2}, longest joined step {3:0.0} km (real {4:0.0})  {5}",
                h.Points.Count, h.Ignored, ordered ? "yes" : "NO", OrbitHistory.LongestJoinKm(h.Points), realStep, a1 ? "ok" : "FAIL"));

            for (int i = 600; i < 700; i++) h.Add(frames[i]);              // a 300 s hole in the data (link lost)
            bool a2 = h.RunCount == 2 && OrbitHistory.LongestJoinKm(h.Points) <= limit;
            sb.AppendLine(F("  A2 a 300 s gap: {0} separate pieces, longest joined step {1:0.0} km  {2}", h.RunCount, OrbitHistory.LongestJoinKm(h.Points), a2 ? "ok" : "FAIL (joined across the gap)"));

            StateFrame jump = CopyFrame(frames[700]);
            jump.PosEciKm += new Vector3(2000f, 0f, 0f);
            h.Add(jump);
            bool a3 = h.RunCount == 3 && OrbitHistory.LongestJoinKm(h.Points) <= limit;
            sb.AppendLine(F("  A3 a 2000 km jump in one second: {0} pieces, not joined  {1}", h.RunCount, a3 ? "ok" : "FAIL"));

            h.Add(frames[10]);                                              // the simulator restarted (time went back 690 s)
            bool a4 = h.Points.Count == 1 && h.Resets == 1;
            sb.AppendLine(F("  A4 simulator restart (time back 690 s): history started again, {0} point(s), resets {1}  {2}", h.Points.Count, h.Resets, a4 ? "ok" : "FAIL"));
            ok &= a1 && a2 && a3 && a4;

            // B) the predicted path against the real positions 10 minutes later
            double worst = 0;
            int checks = 0;
            foreach (double met in new[] { 300.0, 1700.0, 3000.0 })
            {
                int k = frames.FindIndex(f => f.MetS >= met && f.HasVel);
                if (k < 0 || k + 600 >= frames.Count) continue;
                StateFrame f0 = frames[k];
                StateFrame f1 = frames.Find(f => f.MetS >= f0.MetS + 600.0 - 0.01);
                if (f1 == null) continue;
                Vector3 p = OrbitPredict.Propagate(AxisConverter.Vec(f0.PosEciKm), AxisConverter.Vec(f0.VelEciKmS), f1.MetS - f0.MetS);
                double err = (p - AxisConverter.Vec(f1.PosEciKm)).magnitude;
                worst = Math.Max(worst, err);
                checks++;
            }
            var pred = new List<OrbitPoint>();
            StateFrame fv = frames.Find(f => f.HasVel);
            bool predicted = fv != null && OrbitPredict.Predict(AxisConverter.Vec(fv.PosEciKm), AxisConverter.Vec(fv.VelEciKmS), 0, AxisConverter.Vec(fv.SunDirEci), pred);
            double span = pred.Count > 0 ? pred[pred.Count - 1].t : 0;
            bool b = checks == 3 && worst < 10.0 && predicted && span > 4500 && span < 7000;
            sb.AppendLine(F("  B  prediction: 10 min ahead from 3 moments, worst error {0:0.00} km (limit 10 km); one orbit ahead = {1} points over {2:0} s  {3}",
                worst, pred.Count, span, b ? "ok" : "FAIL"));
            ok &= b;

            // C) in the scene, for each kind of source: the path is rebuilt when the source changes, the live ones
            //    collect the frames and get a prediction, and nothing long is joined
            IFrameSource before = viz.Source;
            VizController.SourceKind kindBefore = viz.sourceKind;
            var sources = new List<KeyValuePair<string, IFrameSource>>();
            if (viz.csvFile != null) sources.Add(new KeyValuePair<string, IFrameSource>("csv", new CsvFrameSource(viz.csvFile.text, 5.0, true)));
            sources.Add(new KeyValuePair<string, IFrameSource>("tcp", new TcpFrameSource("127.0.0.1", 9)));
            sources.Add(new KeyValuePair<string, IFrameSource>("ws", new WsFrameSource("ws://127.0.0.1:9/vr")));
            foreach (var kv in sources)
            {
                viz.UseSource(kv.Value);
                path.Reload();
                bool live = kv.Key != "csv";
                bool c;
                if (!live)
                {
                    c = path.FromFile && path.PathPoints.Count > 100 && path.Predicted.Count == 0;
                    sb.AppendLine(F("  C  {0}: the whole file is the path ({1} points), no prediction needed  {2}", kv.Key, path.PathPoints.Count, c ? "ok" : "FAIL"));
                }
                else
                {
                    bool emptyAtStart = !path.FromFile && path.PathPoints.Count == 0;
                    for (int i = 0; i < 120; i++) path.OnFrame(frames[i]);
                    path.OnFrame(frames[110]);                              // a late frame, out of order: ignored
                    for (int i = 400; i < 420; i++) path.OnFrame(frames[i]);   // after a 280 s gap
                    c = emptyAtStart && path.PathPoints.Count == 140 && path.History.RunCount == 2 && path.Predicted.Count > 100
                        && OrbitHistory.LongestJoinKm(path.PathPoints) <= limit;
                    sb.AppendLine(F("  C  {0}: started empty {1}; 140 frames -> {2} points in {3} pieces; predicted {4} points; longest join {5:0.0} km  {6}",
                        kv.Key, emptyAtStart ? "yes" : "NO", path.PathPoints.Count, path.History.RunCount, path.Predicted.Count,
                        OrbitHistory.LongestJoinKm(path.PathPoints), c ? "ok" : "FAIL"));
                }
                ok &= c;
            }
            // back to the source the app had
            viz.sourceKind = kindBefore;
            IFrameSource back = viz.MakeConfiguredSource();
            if (back != null) viz.UseSource(back);
            path.Reload();
            sb.AppendLine("  data source restored: " + (viz.Source != null ? viz.Source.Description : "none") + (before == null ? "" : ""));
            sb.AppendLine("  criterion: every line above ok  ->  " + Verdict(ok));
            sb.AppendLine("  By eye: run vr_stub.py over WebSocket, go back in time and return to live, restart the stub: no straight line across the scene.");
            report = sb.ToString();
        }

        static StateFrame CopyFrame(StateFrame f)
        {
            StateFrame c;
            string err;
            FrameParser.Parse(f.RawJson, out c, out err);
            if (c == null) { c = new StateFrame(); c.SimTimeUtc = f.SimTimeUtc; c.PosEciKm = f.PosEciKm; c.Speed = f.Speed; }
            return c;
        }

        // ------------------------------------------------------------------ test 22: return to home asks first

        IEnumerator RunReturnHome(StringBuilder all)
        {
            VrInterface ui = FindAnyObjectByType<VrInterface>();
            if (ui == null || ui.Confirm == null || ui.Home == null)
            {
                all.AppendLine("LP4  TEST 22 - return to home: SKIPPED (no VR interface in this run)");
                yield break;
            }
            var sb = new StringBuilder();
            sb.AppendLine("LP4  TEST 22 - \"Return to home\" asks before leaving the mission");
            bool ok = true;
            ConfirmDialog d = ui.Confirm;

            // start from inside the mission with the menu open on the Info page, as a user would
            if (ui.Home.IsOpen) ui.StartSimulation();
            if (!ui.Menu.IsOpen) ui.ToggleMenu();
            yield return null;

            // 1: asking opens the question, Stay highlighted, nothing else changes
            ui.AskReturnHome();
            yield return null;
            GameObject sel = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
            bool s1 = d.IsOpen && !ui.Home.IsOpen && sel == d.StayButton.gameObject && VrInterface.CoversDesktopOverlay;
            sb.AppendLine(F("  1 question shown, still in the mission, Stay highlighted (default), desktop overlay hidden: {0}", s1 ? "ok" : "FAIL"));
            ok &= s1;

            // 2: a double press (Leave pressed again at once) is ignored
            d.PressLeave();
            yield return null;
            d.PressLeave();
            bool s2 = d.IsOpen && !ui.Home.IsOpen && d.IgnoredPresses >= 2;
            sb.AppendLine(F("  2 Leave pressed twice within {0:0.0} s of the question: ignored ({1} presses), still in the mission: {2}", ConfirmDialog.ArmSeconds, d.IgnoredPresses, s2 ? "ok" : "FAIL"));
            ok &= s2;

            // 3: Stay after the arming time: back in the mission, menu usable again
            yield return new WaitForSecondsRealtime(ConfirmDialog.ArmSeconds + 0.2f);
            d.PressStay();
            yield return null;
            CanvasGroup g = ui.Menu.Canvas.GetComponent<CanvasGroup>();
            bool s3 = !d.IsOpen && d.LastAnswer == "stay" && !ui.Home.IsOpen && (g == null || g.interactable);
            sb.AppendLine(F("  3 Stay: question closed, still in the mission, the menu can be pressed again: {0}", s3 ? "ok" : "FAIL"));
            ok &= s3;

            // 4: B (cancel) = Stay
            ui.AskReturnHome();
            yield return new WaitForSecondsRealtime(ConfirmDialog.ArmSeconds + 0.2f);
            d.Cancel();
            yield return null;
            bool s4 = !d.IsOpen && d.LastAnswer == "stay" && !ui.Home.IsOpen;
            sb.AppendLine(F("  4 B / Esc / menu button: Stay: {0}", s4 ? "ok" : "FAIL"));
            ok &= s4;

            // 5: Leave after the arming time goes to the start page
            ui.AskReturnHome();
            yield return new WaitForSecondsRealtime(ConfirmDialog.ArmSeconds + 0.2f);
            d.PressLeave();
            yield return null;
            bool s5 = !d.IsOpen && d.LastAnswer == "leave" && ui.Home.IsOpen && ui.Home.Current == StartPage.Sub.Home;
            sb.AppendLine(F("  5 Leave (after {0:0.0} s): the start page is shown: {1}", ConfirmDialog.ArmSeconds, s5 ? "ok" : "FAIL"));
            ok &= s5;

            // 6: the texts exist in both languages
            string[] keys = { "confirm_leave_q", "confirm_leave_note", "confirm_leave", "confirm_stay" };
            bool s6 = true;
            foreach (string k in keys)
            {
                bool has = false;
                foreach (string key in Loc.Keys) if (key == k) has = true;
                if (!has || string.IsNullOrWhiteSpace(Loc.English(k)) || string.IsNullOrWhiteSpace(Loc.FrenchText(k))) s6 = false;
            }
            sb.AppendLine(F("  6 texts: \"{0}\" / \"{1}\", buttons {2} / {3} and {4} / {5}: {6}", Loc.English("confirm_leave_q"), Loc.FrenchText("confirm_leave_q"),
                Loc.English("confirm_leave"), Loc.FrenchText("confirm_leave"), Loc.English("confirm_stay"), Loc.FrenchText("confirm_stay"), s6 ? "ok" : "FAIL"));
            ok &= s6;

            sb.AppendLine("  criterion: all six ok  ->  " + Verdict(ok));
            sb.AppendLine("  By hand (headset): point the laser at Leave and pull the trigger twice quickly: you must stay in the mission.");
            all.AppendLine(sb.ToString());
        }
    }
}
