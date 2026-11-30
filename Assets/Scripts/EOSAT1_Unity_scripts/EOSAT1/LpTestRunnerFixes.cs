using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace EOSAT1
{
    /// <summary>
    /// LP tests for the fixes of 27 Nov 2026 (evening):
    ///   Test 25  mission start: every way into the mission plays the data and opens the menu on Views; the built-in
    ///            sample plays one row a second
    ///   Test 26  ground station on the status panel (mission.in_contact / ground_station), and the wings deploy from a
    ///            live (WebSocket) frame exactly as from a CSV row
    ///   Test 27  tutorial highlights: every gold ring wraps its button exactly, is drawn last, lies on no other button;
    ///            a screenshot of each highlight step (vr_logs/tutorial_highlights_*)
    ///   Test 28  every ACTION step: acting during the demo counts, "Well done!", then the next step by itself
    ///   Test 29  the caption, the menu, the ring and the side panels never overlap the spacecraft on screen (every step,
    ///            every view; headset layout in the Editor run, desktop layout in the desktop build run)
    ///   Test 30  the Sun and Earth vectors: straight, aimed at the Earth's centre and the Sun disc, reaching them,
    ///            in every view over time
    ///   Test 31  the Sun's position against NOAA reference values (season, equation of time) on the drawn Earth
    /// </summary>
    public partial class LpTestRunner
    {
        // ------------------------------------------------------------------ test 25: mission start

        IEnumerator RunMissionStartTest(StringBuilder all)
        {
            VrInterface ui = FindAnyObjectByType<VrInterface>();
            if (ui == null || ui.Home == null || ui.Menu == null || ui.playback == null || viz == null)
            {
                all.AppendLine("LP4  TEST 25 - mission start: SKIPPED (no VR interface in this run)");
                yield break;
            }
            var sb = new StringBuilder();
            sb.AppendLine("LP4  TEST 25 - mission start: the data plays and the menu is open (Views page), whichever way in");
            PlaybackController pb = ui.playback;
            bool ok = true;

            // the built-in sample: one row a second
            bool rate = Mathf.Abs(viz.csvFramesPerSecond - 1f) < 1e-4f;
            sb.AppendLine(F("  built-in sample: {0}, {1:0.##} row(s) per second  {2}", viz.csvFile != null ? viz.csvFile.name : "none", viz.csvFramesPerSecond, rate ? "ok" : "FAIL (must be 1)"));
            ok &= rate;

            // a) the app opens on the start page, then START
            if (!ui.Home.IsOpen) ui.ShowHome();
            yield return null;
            ui.StartSimulation();
            yield return Started(sb, ui, "a) start page > START");
            ok &= startOk;

            // b) the user paused, went back to the start page, then START again
            pb.Pause();
            yield return null;
            bool pausedFirst = pb.IsPaused;
            ui.ShowHome();
            yield return null;
            ui.StartSimulation();
            yield return Started(sb, ui, "b) paused (" + (pausedFirst ? "yes" : "NO") + "), Return to home, START");
            ok &= startOk && pausedFirst;

            // c) through the tutorial: TUTORIAL, Exit tutorial, START
            if (ui.Tutorial != null)
            {
                ui.ShowHome();
                yield return null;
                ui.Home.TutorialButton.button.onClick.Invoke();
                yield return null;
                ui.Tutorial.Exit();
                yield return new WaitForSecondsRealtime(0.3f);
                bool home = ui.Home.IsOpen;
                ui.StartSimulation();
                yield return Started(sb, ui, "c) TUTORIAL, Exit tutorial (start page " + (home ? "shown" : "NOT shown") + "), START");
                ok &= startOk && home;
            }

            ui.ShowHome();      // leave it as the app opens
            yield return null;
            sb.AppendLine("  criterion: every line above ok  ->  " + Verdict(ok));
            sb.AppendLine("  By hand (headset): press START with A or the trigger: the menu opens and the data keeps running (the press does not also pause it).");
            all.AppendLine(sb.ToString());
        }

        bool startOk;

        /// <summary>After START: not paused, menu open on Views, and new data arrives within 3 s (startOk).</summary>
        IEnumerator Started(StringBuilder sb, VrInterface ui, string how)
        {
            PlaybackController pb = ui.playback;
            yield return null;
            yield return null;
            int row0 = pb.Index;
            DateTime sim0 = viz.CurrentFrame != null ? viz.CurrentFrame.SimTimeUtc : DateTime.MinValue;
            float until = Time.realtimeSinceStartup + 3f;
            bool moved = false;
            while (Time.realtimeSinceStartup < until && !moved)
            {
                yield return null;
                moved = pb.Index != row0 || (viz.CurrentFrame != null && viz.CurrentFrame.SimTimeUtc != sim0);
            }
            bool playing = !pb.IsPaused;
            bool menu = ui.Menu.IsOpen && ui.Menu.CurrentTab == VrMenu.Tab.Views;
            startOk = playing && menu && moved && !ui.Home.IsOpen;
            sb.AppendLine(F("  {0}: playing {1}, data moving {2}, menu open on Views {3}  {4}", how,
                playing ? "yes" : "NO", moved ? "yes" : "NO", menu ? "yes" : "NO (" + (ui.Menu.IsOpen ? ui.Menu.PageName : "closed") + ")", startOk ? "ok" : "FAIL"));
        }

        // ------------------------------------------------------------------ test 26: ground station, live wings

        /// <summary>A state frame exactly as the cloud sent it on 27 Nov 2026 (wss://ops.c2o.live/vr), wings stowed.</summary>
        const string LiveFrameStowed = "{\"type\":\"state\",\"schema\":\"smo-vr/1\",\"seq\":367080,\"sim_time\":\"2026-08-24T17:57:05.000Z\",\"met_s\":367025.0,\"tick\":367025,\"speed\":1.0,"
            + "\"orbit\":{\"pos_eci_km\":[552.396,-2305.16,-6458.804],\"vel_eci_km_s\":[-4.30357,5.77524,-2.42988],\"lat_deg\":-69.9612,\"lon_deg\":41.1799,\"alt_km\":527.882},"
            + "\"attitude\":{\"q_body_to_eci\":[1.0,0.0,0.0,0.0],\"rate_body_deg_s\":[0.0,0.0,0.0],\"aocs_mode\":\"OFF\",\"pointing\":\"NADIR\"},"
            + "\"sun\":{\"dir_eci\":[-0.879529,0.436594,0.189249],\"dir_body\":[-0.879529,-0.436594,-0.189249],\"in_eclipse\":true,\"sun_fraction\":0.0},"
            + "\"earth\":{\"dir_body\":[-0.08029,-0.33505,-0.938773],\"gmst_deg\":242.2961,\"radius_km\":6371.0},"
            + "\"deploy\":{\"wing_py\":{\"state\":\"STOWED\",\"fraction\":0.0},\"wing_my\":{\"state\":\"STOWED\",\"fraction\":0.0},\"sada_angle_deg\":-0.0,"
            + "\"antenna\":{\"state\":\"STOWED\",\"deployed\":false,\"sensor\":\"STOWED\"}},"
            + "\"mission\":{\"sc_mode\":\"SAFE\",\"phase\":\"BOOTLOADER_OPS\",\"in_contact\":true,\"ground_station\":\"Troll\"}}";

        IEnumerator RunContactAndLiveWingsTest(StringBuilder all)
        {
            var sb = new StringBuilder();
            sb.AppendLine("LP3  TEST 26 - ground station on the status panel; wings from a live frame = wings from a CSV row");
            bool ok = true;
            string err;
            Color c;

            // 1. the live frame as sent: in contact with Troll, wings stowed
            StateFrame live;
            bool parsed = FrameParser.Parse(LiveFrameStowed, out live, out err) == ParseKind.State;
            bool l1 = parsed && live.HasContact && live.InContact && live.GroundStation == "Troll"
                && live.WingPy.State == DeployState.Stowed && live.WingMy.State == DeployState.Stowed;
            string line = parsed ? StatusPanel.ContactLine(live, HealthLevel.Ok, out c) : "";
            l1 &= line == Loc.T("st_gs_in", "Troll");
            sb.AppendLine(F("  1 live frame (cloud, 27 Nov): in_contact {0}, station \"{1}\", wings {2}/{3} -> \"{4}\"  {5}", parsed && live.InContact,
                parsed ? live.GroundStation : "", parsed ? live.WingPy.State.ToString() : "?", parsed ? live.WingMy.State.ToString() : "?", line, l1 ? "ok" : "FAIL"));
            ok &= l1;

            // 2. the other cases: no contact, field missing, data late / link lost (never an old "in contact" left on screen)
            StateFrame noContact, missing;
            FrameParser.Parse(LiveFrameStowed.Replace("\"in_contact\":true", "\"in_contact\":false"), out noContact, out err);
            FrameParser.Parse(LiveFrameStowed.Replace(",\"in_contact\":true,\"ground_station\":\"Troll\"", ""), out missing, out err);
            string sOut = noContact != null ? StatusPanel.ContactLine(noContact, HealthLevel.Ok, out c) : "";
            string sMissing = missing != null ? StatusPanel.ContactLine(missing, HealthLevel.Ok, out c) : "";
            string sStale = StatusPanel.ContactLine(live, HealthLevel.Stale, out c);
            string sLost = StatusPanel.ContactLine(live, HealthLevel.Disconnected, out c);
            bool l2 = sOut == Loc.T("st_gs_out") && sMissing == Loc.T("st_not_sent") && sStale == Loc.T("st_gs_unknown") && sLost == Loc.T("st_gs_unknown");
            sb.AppendLine(F("  2 no contact -> \"{0}\"; field missing -> \"{1}\"; data late -> \"{2}\"; link lost -> \"{3}\"  {4}", sOut, sMissing, sStale, sLost, l2 ? "ok" : "FAIL"));
            ok &= l2;

            // 3. both languages
            bool l3 = true;
            foreach (string k in new[] { "st_gs", "st_gs_in", "st_gs_in_any", "st_gs_out", "st_gs_unknown" })
                if (string.IsNullOrWhiteSpace(Loc.English(k)) || string.IsNullOrWhiteSpace(Loc.FrenchText(k)) || Loc.English(k) == Loc.FrenchText(k)) l3 = false;
            sb.AppendLine(F("  3 texts: \"{0}: {1}\" / \"{2} : {3}\"  {4}", Loc.English("st_gs"), string.Format(Loc.English("st_gs_in"), "Troll"),
                Loc.FrenchText("st_gs"), string.Format(Loc.FrenchText("st_gs_in"), "Troll"), l3 ? "ok" : "FAIL"));
            ok &= l3;

            // 4. on the panel itself: the row shows the frame on screen
            VrInterface ui = FindAnyObjectByType<VrInterface>();
            if (ui != null && ui.Status != null && viz != null && viz.CurrentFrame != null)
            {
                yield return new WaitForSecondsRealtime(1.2f);
                string want = StatusPanel.ContactLine(viz.CurrentFrame, viz.Health.Level, out c);
                string shown = ui.Status.ValueText(8);
                string detail;
                bool clean = ui.Status.LayoutIsClean(out detail);
                bool l4 = shown == want && clean;
                sb.AppendLine(F("  4 status panel row \"{0}\": \"{1}\" (frame on screen: \"{2}\"), layout clean {3}  {4}", Loc.T("st_gs"), shown, want,
                    clean ? "yes" : "NO (" + detail + ")", l4 ? "ok" : "FAIL"));
                ok &= l4;
            }
            else sb.AppendLine("  4 status panel: not built in this run (skipped)");

            // 5. wings: the live frame with DEPLOYED wings (WebSocket) against a CSV row with DEPLOYED wings
            string deployedJson = LiveFrameStowed
                .Replace("\"wing_py\":{\"state\":\"STOWED\",\"fraction\":0.0}", "\"wing_py\":{\"state\":\"DEPLOYED\",\"fraction\":1.0}")
                .Replace("\"wing_my\":{\"state\":\"STOWED\",\"fraction\":0.0}", "\"wing_my\":{\"state\":\"DEPLOYED\",\"fraction\":1.0}");
            StateFrame wsDep;
            FrameParser.Parse(deployedJson, out wsDep, out err);
            StateFrame csvDep = null;
            if (csv5s != null)
            {
                var src = new CsvFrameSource(csv5s.text, 1.0, false);
                foreach (string json in src.JsonRows)
                {
                    StateFrame f;
                    if (FrameParser.Parse(json, out f, out err) == ParseKind.State && f.MetS >= 1500.0) { csvDep = f; break; }
                }
            }
            bool l5 = wsDep != null && csvDep != null
                && wsDep.WingPy.State == DeployState.Deployed && wsDep.WingMy.State == DeployState.Deployed
                && csvDep.WingPy.State == wsDep.WingPy.State && csvDep.WingMy.State == wsDep.WingMy.State
                && Mathf.Abs(csvDep.WingPy.Fraction - wsDep.WingPy.Fraction) < 1e-4f && Mathf.Abs(csvDep.WingMy.Fraction - wsDep.WingMy.Fraction) < 1e-4f;
            sb.AppendLine(F("  5 parsed wings: WebSocket {0} {1:0.00} / {2} {3:0.00}; CSV row (met 1500 s) {4} {5:0.00} / {6} {7:0.00}  {8}",
                wsDep != null ? wsDep.WingPy.State.ToString() : "?", wsDep != null ? wsDep.WingPy.Fraction : 0f,
                wsDep != null ? wsDep.WingMy.State.ToString() : "?", wsDep != null ? wsDep.WingMy.Fraction : 0f,
                csvDep != null ? csvDep.WingPy.State.ToString() : "?", csvDep != null ? csvDep.WingPy.Fraction : 0f,
                csvDep != null ? csvDep.WingMy.State.ToString() : "?", csvDep != null ? csvDep.WingMy.Fraction : 0f,
                l5 ? "ok" : "FAIL"));
            ok &= l5;

            // 6. the model opens the wings for the live frame (and closes them for the stowed one)
            SpacecraftModel model = viz != null ? viz.spacecraftModel : null;
            if (model != null && wsDep != null && live != null)
            {
                bool l6;
                if (model.IsArticulated && model.hingePy != null && model.hingeMy != null)
                {
                    model.Apply(live);
                    Quaternion py0 = model.hingePy.localRotation, my0 = model.hingeMy.localRotation;
                    model.Apply(wsDep);
                    float apy = Quaternion.Angle(py0, model.hingePy.localRotation), amy = Quaternion.Angle(my0, model.hingeMy.localRotation);
                    l6 = Mathf.Abs(apy - model.WingDeployedAngle) < 1f && Mathf.Abs(amy - model.WingDeployedAngle) < 1f;
                    sb.AppendLine(F("  6 model: the live DEPLOYED frame turns the wings {0:0.0} / {1:0.0} deg from the STOWED frame (expected {2:0})  {3}",
                        apy, amy, model.WingDeployedAngle, l6 ? "ok" : "FAIL"));
                }
                else
                {
                    model.Apply(live);
                    string n0 = model.CurrentName;
                    model.Apply(wsDep);
                    string n1 = model.CurrentName;
                    l6 = n0 != n1;
                    sb.AppendLine(F("  6 model variant: stowed \"{0}\", live DEPLOYED \"{1}\"  {2}", n0, n1, l6 ? "ok" : "FAIL"));
                }
                ok &= l6;
                if (viz.CurrentFrame != null) model.Apply(viz.CurrentFrame);     // back to the frame on screen
            }
            else sb.AppendLine("  6 model: no spacecraft model in this run (skipped)");

            sb.AppendLine("  criterion: every line above ok  ->  " + Verdict(ok));
            sb.AppendLine("  Note: on 27 Nov the cloud simulation itself had the wings STOWED (SAFE mode, BOOTLOADER_OPS); they deploy only after the flight director sends the command.");
            all.AppendLine(sb.ToString());
        }

        // ------------------------------------------------------------------ test 27: tutorial highlights

        /// <summary>The menu button each highlight step must ring on "your turn" (step id -> button key).</summary>
        static string ExpectedHighlight(string stepId)
        {
            switch (stepId)
            {
                case "time_back": return "step_back";
                case "time_faster": return "faster";
                case "time_slower": return "slower";
                case "time_pause": return "pause";
                case "time_live": return "pause";          // Play: "Go to live" is greyed out on the sample file
                case "show_plot": return "show_plot";
                case "show_stars": return "show_stars";
                case "language": return Loc.French ? "lang_en" : "lang_fr";
                case "controls": return "help";
                case "data_link": return "data_link";
                case "ground_track": return "track_open";
                case "quality": return "quality";
                case "flight_director": return "fd";
                case "power": return "power";
                default: return null;
            }
        }

        IEnumerator RunTutorialHighlightTest(StringBuilder all)
        {
            VrInterface ui = FindAnyObjectByType<VrInterface>();
            if (ui == null || ui.Tutorial == null || ui.Home == null || ui.Menu == null)
            {
                all.AppendLine("LP5  TEST 27 - tutorial highlights: SKIPPED (no VR interface in this run)");
                yield break;
            }
            var sb = new StringBuilder();
            sb.AppendLine("LP5  TEST 27 - tutorial highlights: each gold ring wraps exactly its button, on top, clear of the neighbours");
            Tutorial tut = ui.Tutorial;
            string dir = System.IO.Path.Combine(AppInfo.LogFolder, "tutorial_highlights_" + DateTime.Now.ToString("yyyyMMdd_HHmmss", System.Globalization.CultureInfo.InvariantCulture));
            System.IO.Directory.CreateDirectory(dir);
            var shots = new StringBuilder();
            bool ok = true;
            int checkedSteps = 0;

            if (!ui.Home.IsOpen) ui.ShowHome();
            yield return null;
            ui.Home.TutorialButton.button.onClick.Invoke();
            yield return null;
            for (int guard = 0; guard < 40 && tut.Running; guard++)
            {
                string id = tut.StepId;
                string want = ExpectedHighlight(id);
                yield return null;
                yield return null;
                if (want != null)
                {
                    VrButton expected = ui.Menu.Named(want);
                    Rect target, ring;
                    bool last;
                    bool shown = tut.HighlightGeometry(out target, out ring, out last);
                    float o = Tutorial.HighlightOutset;
                    float err = shown ? Mathf.Max(Mathf.Max(Mathf.Abs(ring.xMin - (target.xMin - o)), Mathf.Abs(ring.xMax - (target.xMax + o))),
                                                  Mathf.Max(Mathf.Abs(ring.yMin - (target.yMin - o)), Mathf.Abs(ring.yMax - (target.yMax + o)))) : 999f;
                    // the ring must not lie on any other visible button of that canvas
                    string onTop = "";
                    if (shown)
                        foreach (VrButton other in ui.Menu.Canvas.GetComponentsInChildren<VrButton>(false))
                        {
                            if (other == tut.Highlighted || !other.gameObject.activeInHierarchy) continue;
                            Rect r = RectOn(other.transform as RectTransform, tut.HighlightRing.parent);
                            if (r.Overlaps(ring)) onTop += (onTop.Length > 0 ? ", " : "") + "\"" + Plain(other.Label) + "\"";
                        }
                    bool right = tut.Highlighted == expected && expected != null;
                    bool s = shown && right && err <= 0.5f && last && onTop.Length == 0 && ui.Menu.IsOpen;
                    string file = string.Format("{0:00}_{1}.png", tut.StepIndex + 1, id);
                    Shot(ui.Menu.Canvas, System.IO.Path.Combine(dir, file), shots);
                    sb.AppendLine(F("  step {0,2} {1,-16} ring on \"{2}\" (want \"{3}\"), off by {4:0.00} px, drawn last {5}, lies on {6}  {7}",
                        tut.StepIndex + 1, id, tut.Highlighted != null ? Plain(tut.Highlighted.Label) : "none", expected != null ? Plain(expected.Label) : want,
                        err, last ? "yes" : "NO", onTop.Length > 0 ? onTop : "nothing", s ? "ok" : "FAIL"));
                    ok &= s;
                    checkedSteps++;
                }
                if (tut.StepId == "complete") break;
                tut.Skip();
                yield return null;
            }
            bool all14 = checkedSteps == 14;
            sb.AppendLine(F("  highlight steps checked: {0} of 14  {1}", checkedSteps, all14 ? "ok" : "FAIL"));
            ok &= all14;
            if (tut.Running) tut.Exit();
            yield return new WaitForSecondsRealtime(0.3f);
            sb.AppendLine("  screenshots (menu panel, square on): " + dir);
            sb.AppendLine("  criterion: every line above ok  ->  " + Verdict(ok));
            all.AppendLine(sb.ToString());
        }

        /// <summary>A RectTransform's rectangle in another transform's local units (from its world corners).</summary>
        static Rect RectOn(RectTransform r, Transform space)
        {
            var c = new Vector3[4];
            r.GetWorldCorners(c);
            Vector3 a = space.InverseTransformPoint(c[0]), b = space.InverseTransformPoint(c[2]);
            return Rect.MinMaxRect(Mathf.Min(a.x, b.x), Mathf.Min(a.y, b.y), Mathf.Max(a.x, b.x), Mathf.Max(a.y, b.y));
        }

        // ------------------------------------------------------------------ test 28: acting during the demo, moving on

        IEnumerator RunTutorialEagerUserTest(StringBuilder all)
        {
            VrInterface ui = FindAnyObjectByType<VrInterface>();
            if (ui == null || ui.Tutorial == null || ui.Home == null || ui.playback == null || ui.cameraRig == null)
            {
                all.AppendLine("LP5  TEST 28 - tutorial, eager user: SKIPPED (no VR interface in this run)");
                yield break;
            }
            var sb = new StringBuilder();
            sb.AppendLine("LP5  TEST 28 - every ACTION step: acting during the demo counts; \"Well done!\", then the next step by itself (no Next)");
            Tutorial tut = ui.Tutorial;
            PlaybackController pb = ui.playback;
            CameraRig rig = ui.cameraRig;
            bool ok = true;

            if (!ui.Home.IsOpen) ui.ShowHome();
            yield return null;
            ui.Home.TutorialButton.button.onClick.Invoke();
            yield return null;
            bool french = Loc.French;
            int actions = 0;

            for (int guard = 0; guard < 20 && tut.Running && tut.StepKind == Tutorial.Kind.Action; guard++)
            {
                string id = tut.StepId;
                int index = tut.StepIndex;
                yield return new WaitForSecondsRealtime(0.5f);
                bool inDemo = false;
                bool nextHidden = !tut.NextButtonShown;
                switch (id)
                {
                    case "menu":
                        for (int i = 0; i < 4 && tut.StepId == "menu" && tut.CurrentPhase != Tutorial.Phase.Done; i++) { yield return null; yield return null; ui.ToggleMenu(); }
                        break;
                    case "views":
                        rig.SetView((rig.CurrentIndex + 1) % CameraRig.ViewNames.Length); yield return null; yield return null;
                        rig.SetView((rig.CurrentIndex + 1) % CameraRig.ViewNames.Length);
                        break;
                    case "time_back": pb.Step(-1); break;
                    case "time_faster": pb.ChangeSpeed(1); break;
                    case "time_slower": pb.ChangeSpeed(-1); break;
                    case "time_pause": pb.Pause(); break;
                    case "time_live": pb.Resume(); break;
                    case "show_plot": ui.SetShowPlot(false); yield return null; yield return null; ui.SetShowPlot(true); break;
                    case "show_stars": ui.SetShowStars(false); yield return null; yield return null; ui.SetShowStars(true); break;
                    case "language": Loc.SetFrench(!french); yield return null; yield return null; Loc.SetFrench(french); break;
                }
                // "Well done!" shown, then the next step by itself after a short pause
                float t0 = Time.realtimeSinceStartup, doneAt = -1f;
                bool doneText = false;
                while (tut.Running && tut.StepIndex == index && Time.realtimeSinceStartup - t0 < 5f)
                {
                    if (tut.CurrentPhase == Tutorial.Phase.Done && doneAt < 0f) { doneAt = Time.realtimeSinceStartup; doneText = tut.BodyText.Contains(Loc.T("tut_done")); }
                    yield return null;
                }
                float pause = doneAt >= 0f ? Time.realtimeSinceStartup - doneAt : -1f;
                bool moved = tut.StepIndex == index + 1;
                bool s = inDemo && nextHidden && moved && doneText && pause > 0.8f && pause < 2.5f;
                sb.AppendLine(F("  {0,-12} acted during the demo {1}; Next hidden {2}; \"{3}\" shown {4}; moved on after {5:0.0} s  {6}",
                    id, inDemo ? "yes" : "NO", nextHidden ? "yes" : "NO", Loc.T("tut_done"), doneText ? "yes" : "NO", pause, s ? "ok" : "FAIL"));
                ok &= s;
                actions++;
            }
            bool count = actions == 10;
            sb.AppendLine(F("  ACTION steps done this way: {0} of 10; first INFO step \"{1}\" shows Next: {2}  {3}", actions, tut.StepId,
                tut.Running && tut.NextButtonShown ? "yes" : "NO", count && tut.NextButtonShown ? "ok" : "FAIL"));
            ok &= count && tut.NextButtonShown;
            if (tut.Running) tut.Exit();
            yield return new WaitForSecondsRealtime(0.3f);
            sb.AppendLine("  criterion: every line above ok  ->  " + Verdict(ok));
            sb.AppendLine("  By hand: in the headset, press the named button while the tutorial is still showing it: it should say \"Well done!\" and go on.");
            all.AppendLine(sb.ToString());
        }

        // ------------------------------------------------------------------ test 29: tutorial clear of the spacecraft

        IEnumerator RunTutorialClearanceTest(StringBuilder all)
        {
            VrInterface ui = FindAnyObjectByType<VrInterface>();
            XrSession xr = XrSession.Instance;
            Camera cam = XrSession.HeadsetLike && xr != null && xr.headCamera != null ? xr.headCamera : Camera.main;
            if (ui == null || ui.Tutorial == null || ui.Home == null || ui.cameraRig == null || cam == null || viz == null)
            {
                all.AppendLine("LP5  TEST 29 - tutorial clear of the spacecraft: SKIPPED (no VR interface in this run)");
                yield break;
            }
            string mode = XrSession.HeadsetLike ? "headset" : "desktop";
            var sb = new StringBuilder();
            sb.AppendLine("LP5  TEST 29 - tutorial (" + mode + " layout): caption, menu, gold ring and side panels never overlap the spacecraft on screen, every step, every view");
            Tutorial tut = ui.Tutorial;
            CameraRig rig = ui.cameraRig;
            bool ok = true;
            int checks = 0, bad = 0;
            var fails = new StringBuilder();
            float worstGap = float.MaxValue;
            closestPanel = "";

            if (!ui.Home.IsOpen) ui.ShowHome();
            yield return null;
            ui.Home.TutorialButton.button.onClick.Invoke();
            yield return null;
            yield return new WaitForSecondsRealtime(1.0f);          // the start view is placed (headset: after the blink)
            bool framing = ui.TutorialFraming && Mathf.Abs(rig.distance - VrInterface.TutorialDistance) < 1e-3f;
            sb.AppendLine(F("  tutorial framing on, spacecraft {0:0.0} m away: {1}", rig.distance, framing ? "ok" : "FAIL"));
            ok &= framing;

            for (int guard = 0; guard < 40 && tut.Running; guard++)
            {
                string id = tut.StepId;
                yield return null;
                yield return null;
                if (id == "time_back")
                {
                    // every view the tutorial shows (the views step goes through them), with the menu and the ring up
                    int start = rig.CurrentIndex;
                    for (int v = 0; v < CameraRig.ViewNames.Length; v++)
                    {
                        rig.SetView(v);
                        rig.ForceHeadsetSnap();
                        yield return null; yield return null; yield return null;
                        CheckClear(ui, cam, "step " + (tut.StepIndex + 1) + " " + id + ", view " + (v + 1), fails, ref checks, ref bad, ref worstGap);
                    }
                    rig.SetView(start);
                    rig.ForceHeadsetSnap();
                    yield return null; yield return null;
                }
                else CheckClear(ui, cam, "step " + (tut.StepIndex + 1) + " " + id + ", view " + (rig.CurrentIndex + 1), fails, ref checks, ref bad, ref worstGap);
                if (id == "complete") break;
                tut.Skip();
                yield return null;
            }
            if (tut.Running) tut.Exit();
            yield return new WaitForSecondsRealtime(0.3f);
            bool restored = !ui.TutorialFraming && Mathf.Abs(rig.distance - VrInterface.TutorialDistance) > 1e-3f;
            bool margin = worstGap >= 0.01f;      // at least 1 % of the view between the spacecraft and every panel
            sb.AppendLine(F("  {0} placements checked, {1} with an overlap; smallest gap between the spacecraft and a panel {2:0.0} % of the view ({3}), at least 1 %  {4}",
                checks, bad, worstGap * 100f, closestPanel, bad == 0 && checks >= 20 && margin ? "ok" : "FAIL"));
            ok &= margin;
            if (fails.Length > 0) sb.Append(fails.ToString());
            sb.AppendLine(F("  after the tutorial: framing off and the distance put back ({0:0.0} m): {1}", rig.distance, restored ? "ok" : "FAIL"));
            ok &= bad == 0 && checks >= 20 && restored;
            sb.AppendLine("  criterion: every line above ok  ->  " + Verdict(ok));
            sb.AppendLine("  By hand: in the headset, look at the caption in each view of the views step: the spacecraft stays below it, nothing pokes through.");
            all.AppendLine(sb.ToString());
        }

        string closestPanel = "";

        void CheckClear(VrInterface ui, Camera cam, string where, StringBuilder fails, ref int checks, ref int bad, ref float worstGap)
        {
            checks++;
            Rect sc;
            if (!SpacecraftOnScreen(cam, out sc)) { bad++; fails.AppendLine("    " + where + ": spacecraft not in front of the camera"); return; }
            var panels = new List<KeyValuePair<string, Rect>>();
            AddPanel(panels, "caption", ui.Tutorial.Canvas, cam);
            if (ui.Menu.IsOpen) AddPanel(panels, "menu", ui.Menu.Canvas, cam);
            if (ui.Status != null) AddPanel(panels, "status", ui.Status.Canvas, cam);
            if (ui.Plot != null) AddPanel(panels, "spin-rate plot", ui.Plot.Canvas, cam);
            if (ui.GroundTrack != null) AddPanel(panels, "ground track", ui.GroundTrack.Canvas, cam);
            RectTransform ring = ui.Tutorial.HighlightRing;
            if (ring != null && ring.gameObject.activeInHierarchy) panels.Add(new KeyValuePair<string, Rect>("gold ring", ViewportRect(ring, cam)));
            string hit = "";
            foreach (var kv in panels)
            {
                if (kv.Value.width <= 0f) continue;
                if (kv.Value.Overlaps(sc)) hit += (hit.Length > 0 ? ", " : "") + kv.Key;
                else { float g = Gap(kv.Value, sc); if (g < worstGap) { worstGap = g; closestPanel = kv.Key + " at " + where; } }
            }
            if (hit.Length > 0) { bad++; fails.AppendLine("    " + where + ": the spacecraft overlaps the " + hit); }
        }

        static void AddPanel(List<KeyValuePair<string, Rect>> list, string name, Canvas c, Camera cam)
        {
            if (c == null || !c.gameObject.activeInHierarchy) return;
            list.Add(new KeyValuePair<string, Rect>(name, ViewportRect((RectTransform)c.transform, cam)));
        }

        /// <summary>A world-space rectangle as seen by the camera, in viewport units (0..1); empty if behind the camera.</summary>
        static Rect ViewportRect(RectTransform r, Camera cam)
        {
            var c = new Vector3[4];
            r.GetWorldCorners(c);
            float x0 = float.MaxValue, y0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue;
            foreach (Vector3 w in c)
            {
                Vector3 v = cam.WorldToViewportPoint(w);
                if (v.z <= 0f) return new Rect();
                x0 = Mathf.Min(x0, v.x); y0 = Mathf.Min(y0, v.y); x1 = Mathf.Max(x1, v.x); y1 = Mathf.Max(y1, v.y);
            }
            return Rect.MinMaxRect(x0, y0, x1, y1);
        }

        /// <summary>The spacecraft model's on-screen box (all its mesh renderers' bounds, projected; a generous box).</summary>
        bool SpacecraftOnScreen(Camera cam, out Rect rect)
        {
            rect = new Rect();
            Transform root = viz.spacecraftModel != null ? viz.spacecraftModel.transform : viz.spacecraft;
            bool any = false;
            Bounds b = new Bounds();
            foreach (Renderer r in root.GetComponentsInChildren<Renderer>(false))
            {
                if (!r.enabled || !(r is MeshRenderer || r is SkinnedMeshRenderer)) continue;
                if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds);
            }
            if (!any) return false;
            float x0 = float.MaxValue, y0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue;
            for (int i = 0; i < 8; i++)
            {
                Vector3 corner = b.center + Vector3.Scale(b.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                Vector3 v = cam.WorldToViewportPoint(corner);
                if (v.z <= 0f) return false;
                x0 = Mathf.Min(x0, v.x); y0 = Mathf.Min(y0, v.y); x1 = Mathf.Max(x1, v.x); y1 = Mathf.Max(y1, v.y);
            }
            rect = Rect.MinMaxRect(x0, y0, x1, y1);
            return true;
        }

        static float Gap(Rect a, Rect b)
        {
            float dx = Mathf.Max(0f, Mathf.Max(a.xMin - b.xMax, b.xMin - a.xMax));
            float dy = Mathf.Max(0f, Mathf.Max(a.yMin - b.yMax, b.yMin - a.yMax));
            return Mathf.Max(dx, dy);
        }

        // ------------------------------------------------------------------ test 30: Sun and Earth vectors

        IEnumerator RunVectorsTest(StringBuilder all)
        {
            ReferenceVectors rv = FindAnyObjectByType<ReferenceVectors>();
            if (rv == null || viz == null || viz.earth == null || cameraRig == null)
            {
                all.AppendLine("LP1  TEST 30 - Sun and Earth vectors: SKIPPED (no ReferenceVectors in the scene)");
                yield break;
            }
            var sb = new StringBuilder();
            sb.AppendLine("LP1  TEST 30 - Sun and Earth vectors: straight lines from the spacecraft to the Earth's centre and to the Sun, every view, over time");
            bool showE = rv.showEarthVector, showS = rv.showSunVector;
            rv.showEarthVector = rv.showSunVector = true;
            int savedView = cameraRig.CurrentIndex;
            PlaybackController pb = FindAnyObjectByType<PlaybackController>();
            if (pb != null) pb.Resume();
            bool ok = true;
            int frames = 0;
            double worstE = 0, worstS = 0, worstReachE = 0, worstReachS = 0, worstStraight = 0, worstSurface = 0;
            int stationFrames = 0;
            DateTime firstSim = DateTime.MaxValue, lastSim = DateTime.MinValue;
            for (int v = 0; v < CameraRig.ViewNames.Length; v++)
            {
                cameraRig.SetView(v);
                cameraRig.ForceHeadsetSnap();
                float until = Time.realtimeSinceStartup + 6f;
                yield return null;
                while (Time.realtimeSinceStartup < until)
                {
                    yield return null;
                    Vector3 sc = viz.spacecraft.position;
                    // the Earth line aims at the Earth's centre, or at the ground station while in contact (30 Nov 2026)
                    Vector3 toEarth = rv.EarthTargetWorld - sc;
                    if (rv.StationLinked)
                    {
                        stationFrames++;
                        float earthR = viz.earth.lossyScale.x * 0.5f;
                        worstSurface = Math.Max(worstSurface, Math.Abs((rv.EarthTargetWorld - viz.earth.position).magnitude - earthR) / earthR);
                    }
                    Vector3 toSun = viz.sunDisc != null ? viz.sunDisc.position - sc
                        : viz.CurrentFrame != null ? AxisConverter.Vec(viz.CurrentFrame.SunDirEci) : rv.SunArrowDirection;
                    worstE = Math.Max(worstE, AngleExact(rv.EarthArrowDirection, toEarth));
                    worstS = Math.Max(worstS, AngleExact(rv.SunArrowDirection, toSun));
                    worstReachE = Math.Max(worstReachE, (rv.EarthReachEnd - rv.EarthTargetWorld).magnitude / toEarth.magnitude);
                    if (viz.sunDisc != null) worstReachS = Math.Max(worstReachS, (rv.SunReachEnd - viz.sunDisc.position).magnitude / toSun.magnitude);
                    worstStraight = Math.Max(worstStraight, Math.Max(rv.StraightnessDeg(true), rv.StraightnessDeg(false)));
                    if (viz.CurrentFrame != null)
                    {
                        if (viz.CurrentFrame.SimTimeUtc < firstSim) firstSim = viz.CurrentFrame.SimTimeUtc;
                        if (viz.CurrentFrame.SimTimeUtc > lastSim) lastSim = viz.CurrentFrame.SimTimeUtc;
                    }
                    frames++;
                }
            }
            double span = lastSim > firstSim ? (lastSim - firstSim).TotalSeconds : 0;
            bool aim = worstE < 0.1 && worstS < 0.1;
            bool reach = worstReachE < 0.005 && (viz.sunDisc == null || worstReachS < 0.005);
            bool straight = worstStraight < 0.01;
            bool onGround = worstSurface < 0.01;
            bool moving = span >= 20;
            sb.AppendLine(F("  {0} rendered frames over the 5 views, {1:0} s of simulation", frames, span) + (moving ? "  ok" : "  FAIL (the data did not move)"));
            sb.AppendLine(F("  aim: Earth line worst {0:0.0000} deg from the Earth's centre / station, Sun line worst {1:0.0000} deg from the Sun disc (limit 0.1)  {2}", worstE, worstS, aim ? "ok" : "FAIL"));
            sb.AppendLine(F("  reach: Earth line ends {0:0.000} % of the distance from the Earth's centre / station, Sun line {1:0.000} % from the Sun disc (limit 0.5 %)  {2}",
                worstReachE * 100, worstReachS * 100, reach ? "ok" : "FAIL"));
            sb.AppendLine(F("  straight: every point of shaft, head and reach within {0:0.00000} deg of one line (limit 0.01)  {1}", worstStraight, straight ? "ok" : "FAIL"));
            sb.AppendLine(stationFrames > 0
                ? F("  ground station: {0} frames in contact, the station point is within {1:0.000} % of the Earth's surface (limit 1 %)  {2}", stationFrames, worstSurface * 100, onGround ? "ok" : "FAIL")
                : "  ground station: no contact during the test (information)");
            ok &= aim && reach && straight && moving && onGround;
            rv.showEarthVector = showE;
            rv.showSunVector = showS;
            cameraRig.SetView(savedView);
            cameraRig.ForceHeadsetSnap();
            sb.AppendLine("  criterion: every line above ok  ->  " + Verdict(ok));
            all.AppendLine(sb.ToString());
        }

        /// <summary>Angle between two vectors in degrees, in double precision with atan2 (Vector3.Angle's acos cannot
        /// resolve anything under about 0.02 deg).</summary>
        static double AngleExact(Vector3 a, Vector3 b)
        {
            double ax = a.x, ay = a.y, az = a.z, bx = b.x, by = b.y, bz = b.z;
            double cx = ay * bz - az * by, cy = az * bx - ax * bz, cz = ax * by - ay * bx;
            double cross = Math.Sqrt(cx * cx + cy * cy + cz * cz), dot = ax * bx + ay * by + az * bz;
            return Math.Atan2(cross, dot) * 180.0 / Math.PI;
        }

        // ------------------------------------------------------------------ test 31: the Sun's position is physically right

        struct SunRef
        {
            public string utc; public double dec, lon, gmst, eot;
            public SunRef(string utc, double dec, double lon, double gmst, double eot) { this.utc = utc; this.dec = dec; this.lon = lon; this.gmst = gmst; this.eot = eot; }
        }

        /// <summary>
        /// Reference values from NOAA's solar position algorithm (Python, 27 Nov 2026; astropy agrees within 0.01 deg):
        /// solar declination = latitude of the point under the Sun (deg), longitude of that point (deg, east +), GMST (deg),
        /// equation of time (min). Rows 1-4: the sample file's times; row 5: a live cloud frame; then equinoxes, solstices
        /// and Design Day, at 17:00 UTC.
        /// </summary>
        static readonly SunRef[] SunReferences =
        {
            new SunRef("2026-08-20T12:00:00", 12.3412, 0.8523, 148.8382, -3.4017),
            new SunRef("2026-08-20T12:25:00", 12.3354, -5.3987, 155.1053, -3.3976),
            new SunRef("2026-08-20T12:50:00", 12.3297, -11.6497, 161.3724, -3.3934),
            new SunRef("2026-08-20T13:15:00", 12.3239, -17.9008, 167.6396, -3.3892),
            new SunRef("2026-08-24T17:57:05", 10.9089, -88.6914, 242.2961, -2.3128),
            new SunRef("2026-03-20T17:00:00", 0.0390, -73.1495, 73.2395, -7.3713),
            new SunRef("2026-06-21T17:00:00", 23.4377, -74.5296, 164.9047, -1.8696),
            new SunRef("2026-09-23T17:00:00", -0.2731, -76.9256, 257.5556, 7.6860),
            new SunRef("2026-12-21T17:00:00", -23.4377, -75.4549, 345.2782, 1.8197),
            new SunRef("2026-12-02T17:00:00", -22.0243, -77.6278, 326.5509, 10.5105),
        };

        /// <summary>NOAA low-precision solar position: unit vector to the Sun in ECI (true equator, x to the equinox), GMST, EoT.</summary>
        static Vector3d NoaaSun(DateTime utc, out double gmstDeg, out double eotMin)
        {
            double jd = (utc - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalDays + 2440587.5;
            double T = (jd - 2451545.0) / 36525.0;
            double L0 = (280.46646 + T * (36000.76983 + 0.0003032 * T)) % 360.0;
            double M = 357.52911 + T * (35999.05029 - 0.0001537 * T);
            double e = 0.016708634 - T * (0.000042037 + 0.0000001267 * T);
            double Mr = M * Math.PI / 180.0;
            double C = Math.Sin(Mr) * (1.914602 - T * (0.004817 + 0.000014 * T)) + Math.Sin(2 * Mr) * (0.019993 - 0.000101 * T) + Math.Sin(3 * Mr) * 0.000289;
            double omega = 125.04 - 1934.136 * T;
            double lam = L0 + C - 0.00569 - 0.00478 * Math.Sin(omega * Math.PI / 180.0);
            double eps0 = 23 + (26 + (21.448 - T * (46.815 + T * (0.00059 - T * 0.001813))) / 60.0) / 60.0;
            double eps = eps0 + 0.00256 * Math.Cos(omega * Math.PI / 180.0);
            double lr = lam * Math.PI / 180.0, er = eps * Math.PI / 180.0;
            double ra = Math.Atan2(Math.Cos(er) * Math.Sin(lr), Math.Cos(lr));
            double dec = Math.Asin(Math.Sin(er) * Math.Sin(lr));
            double y = Math.Pow(Math.Tan(er / 2), 2), L0r = L0 * Math.PI / 180.0;
            eotMin = 4 * 180.0 / Math.PI * (y * Math.Sin(2 * L0r) - 2 * e * Math.Sin(Mr) + 4 * e * y * Math.Sin(Mr) * Math.Cos(2 * L0r)
                                          - 0.5 * y * y * Math.Sin(4 * L0r) - 1.25 * e * e * Math.Sin(2 * Mr));
            gmstDeg = (280.46061837 + 360.98564736629 * (jd - 2451545.0) + 0.000387933 * T * T - T * T * T / 38710000.0) % 360.0;
            if (gmstDeg < 0) gmstDeg += 360.0;
            return new Vector3d(Math.Cos(dec) * Math.Cos(ra), Math.Cos(dec) * Math.Sin(ra), Math.Sin(dec));
        }

        struct Vector3d
        {
            public double x, y, z;
            public Vector3d(double x, double y, double z) { this.x = x; this.y = y; this.z = z; }
        }

        static void SubSolar(Vector3d eci, double gmstDeg, out double lat, out double lon)
        {
            lat = Math.Asin(Math.Max(-1, Math.Min(1, eci.z))) * 180.0 / Math.PI;
            lon = Wrap(Math.Atan2(eci.y, eci.x) * 180.0 / Math.PI - gmstDeg);
        }

        static double Wrap(double a) { a = (a + 180.0) % 360.0; if (a < 0) a += 360.0; return a - 180.0; }

        /// <summary>Great-circle angle between two (lat, lon) points, degrees.</summary>
        static double Sep(double lat1, double lon1, double lat2, double lon2)
        {
            double d = Math.PI / 180.0;
            double c = Math.Sin(lat1 * d) * Math.Sin(lat2 * d) + Math.Cos(lat1 * d) * Math.Cos(lat2 * d) * Math.Cos((lon1 - lon2) * d);
            return Math.Acos(Math.Max(-1, Math.Min(1, c))) / d;
        }

        /// <summary>Where the drawn Sun (arrow, light) is over the drawn Earth: its direction in the Earth model's own axes
        /// (EarthMesh: +X = 0 E on the equator, +Y = North Pole, +Z = 90 E).</summary>
        void DrawnSubSolar(Vector3 sunWorld, out double lat, out double lon)
        {
            Vector3 l = (Quaternion.Inverse(viz.earth.rotation) * sunWorld).normalized;
            lat = Math.Asin(Mathf.Clamp(l.y, -1f, 1f)) * 180.0 / Math.PI;
            lon = Math.Atan2(l.z, l.x) * 180.0 / Math.PI;
        }

        IEnumerator RunSunPositionTest(StringBuilder all)
        {
            ReferenceVectors rv = FindAnyObjectByType<ReferenceVectors>();
            if (viz == null || viz.earth == null || csv5s == null)
            {
                all.AppendLine("LP1  TEST 31 - Sun position: SKIPPED (needs the scene and Csv5s)");
                yield break;
            }
            var sb = new StringBuilder();
            sb.AppendLine("LP1  TEST 31 - the Sun is where it really is: season (declination), time of day (equation of time), on the drawn Earth");
            sb.AppendLine("  Our Sun direction is the feed's sun.dir_eci (ECI, used as it is); the Earth is turned by the feed's earth.gmst_deg.");
            bool ok = true;
            var inv = System.Globalization.CultureInfo.InvariantCulture;

            // A) the C# reference against the NOAA / astropy values computed separately
            double worstRef = 0;
            foreach (SunRef r in SunReferences)
            {
                DateTime t = DateTime.Parse(r.utc + "Z", inv, System.Globalization.DateTimeStyles.AdjustToUniversal);
                double g, eot, lat, lon;
                Vector3d v = NoaaSun(t, out g, out eot);
                SubSolar(v, g, out lat, out lon);
                worstRef = Math.Max(worstRef, Math.Max(Sep(lat, lon, r.dec, r.lon), Math.Abs(Wrap(g - r.gmst))));
            }
            bool a = worstRef < 0.01;
            sb.AppendLine(F("  A reference: the in-test NOAA code matches the {0} tabulated values within {1:0.0000} deg  {2}", SunReferences.Length, worstRef, a ? "ok" : "FAIL"));
            ok &= a;

            // B) every row of the sample file and a live cloud frame, drawn: the point under the drawn Sun
            var frames = LoadFrames(csv5s);
            StateFrame live;
            string err;
            if (FrameParser.Parse(LiveFrameStowed, out live, out err) == ParseKind.State) frames.Add(live);
            double worstFeed = 0, worstDrawn = 0, worstLight = 0;
            string worstAt = "";
            foreach (StateFrame f in frames)
            {
                double g, eot, rlat, rlon;
                Vector3d v = NoaaSun(f.SimTimeUtc, out g, out eot);
                SubSolar(v, g, out rlat, out rlon);
                // the feed's own numbers
                double flat, flon;
                SubSolar(new Vector3d(f.SunDirEci.x, f.SunDirEci.y, f.SunDirEci.z), f.GmstDeg, out flat, out flon);
                worstFeed = Math.Max(worstFeed, Sep(flat, flon, rlat, rlon));
                // the scene: the Sun arrow and the sunlight, in the drawn Earth's axes
                viz.ApplyFrame(f, FrameBuffer.ToPose(f));
                double dlat, dlon;
                if (rv != null)
                {
                    DrawnSubSolar(rv.SunArrowDirection, out dlat, out dlon);
                    double e = Sep(dlat, dlon, rlat, rlon);
                    if (e > worstDrawn) { worstDrawn = e; worstAt = f.SimTimeUtc.ToString("yyyy-MM-dd HH:mm:ss", inv); }
                }
                if (viz.sunLight != null)
                {
                    DrawnSubSolar(-viz.sunLight.transform.forward, out dlat, out dlon);
                    worstLight = Math.Max(worstLight, Sep(dlat, dlon, rlat, rlon));
                }
            }
            bool b = worstFeed < 0.05 && worstDrawn < 0.05 && worstLight < 0.05;
            sb.AppendLine(F("  B {0} frames (the sample orbit, 20 Aug 2026, and a live frame, 24 Aug 2026): point under the Sun vs NOAA: feed {1:0.0000} deg, "
                + "drawn Sun arrow {2:0.0000} deg (worst at {3}), sunlight {4:0.0000} deg (limit 0.05)  {5}", frames.Count, worstFeed, worstDrawn, worstAt, worstLight, b ? "ok" : "FAIL"));
            ok &= b;

            // C) the same drawing with the Sun and GMST of other seasons (reference input): winter and summer differ as they should
            var lines = new StringBuilder();
            double worstSeason = 0;
            for (int i = 5; i < SunReferences.Length; i++)
            {
                SunRef r = SunReferences[i];
                DateTime t = DateTime.Parse(r.utc + "Z", inv, System.Globalization.DateTimeStyles.AdjustToUniversal);
                double g, eot;
                Vector3d v = NoaaSun(t, out g, out eot);
                string json = LiveFrameStowed
                    .Replace("\"sim_time\":\"2026-08-24T17:57:05.000Z\"", "\"sim_time\":\"" + r.utc + ".000Z\"")
                    .Replace("\"dir_eci\":[-0.879529,0.436594,0.189249]", string.Format(inv, "\"dir_eci\":[{0:0.000000},{1:0.000000},{2:0.000000}]", v.x, v.y, v.z))
                    .Replace("\"gmst_deg\":242.2961", string.Format(inv, "\"gmst_deg\":{0:0.0000}", g));
                StateFrame f;
                if (FrameParser.Parse(json, out f, out err) != ParseKind.State) { worstSeason = 999; continue; }
                viz.ApplyFrame(f, FrameBuffer.ToPose(f));
                double dlat = 0, dlon = 0;
                if (rv != null) DrawnSubSolar(rv.SunArrowDirection, out dlat, out dlon);
                double e = Sep(dlat, dlon, r.dec, r.lon);
                worstSeason = Math.Max(worstSeason, e);
                lines.AppendLine(F("      {0} UTC: Sun over {1:+0.00;-0.00} lat, {2:+0.00;-0.00} lon (reference {3:+0.00;-0.00}, {4:+0.00;-0.00}; equation of time {5:+0.0;-0.0} min)",
                    r.utc.Replace("T", " ").Substring(0, 16), dlat, dlon, r.dec, r.lon, r.eot));
            }
            bool cc = worstSeason < 0.05;
            sb.AppendLine(F("  C other seasons, same pipeline (17:00 UTC): worst {0:0.0000} deg from the reference  {1}", worstSeason, cc ? "ok" : "FAIL"));
            sb.Append(lines.ToString());
            ok &= cc;
            // put the display back on the real data, and forget the made-up frames (no false "time jump" warning)
            if (viz.CurrentFrame != null) viz.ApplyFrame(viz.CurrentFrame, FrameBuffer.ToPose(viz.CurrentFrame));
            viz.ResetPlausibility();
            sb.AppendLine("  Note: the simulator keeps its own calendar (sample: 20 Aug 2026; cloud: late Aug 2026), so the Sun shown is that date's Sun, not today's.");
            sb.AppendLine("  criterion: every line above ok  ->  " + Verdict(ok));
            all.AppendLine(sb.ToString());
            yield return null;
        }
    }
}
