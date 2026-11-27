using System;
using System.Collections;
using System.IO;
using System.Text;
using UnityEngine;

namespace EOSAT1
{
    /// <summary>
    /// LP Test 21 (27 Nov 2026): the interactive tutorial.
    ///   - TUTORIAL on the start page starts it on the sample file, with saving to eosat1_settings.json suspended
    ///   - every ACTION step waits for the real result of the user's input: nothing happens after waiting alone
    ///   - each step moves on when the same calls the controller / keyboard / menu buttons make are done
    ///   - INFO steps highlight a real menu button; Back and Skip move between steps
    ///   - Finish and Exit tutorial both put back the language, display items, view, time and data source and end
    ///     on the start page; the settings file is byte-for-byte unchanged
    ///   - the first caption names the real menu button (ControlNames), in English and French
    /// </summary>
    public partial class LpTestRunner
    {
        IEnumerator RunTutorialTest(StringBuilder all)
        {
            VrInterface ui = FindAnyObjectByType<VrInterface>();
            if (ui == null || ui.Tutorial == null || ui.Home == null || ui.playback == null || ui.cameraRig == null)
            {
                all.AppendLine("LP5  TEST 21 - tutorial: SKIPPED (no VR interface in this run)");
                yield break;
            }
            var sb = new StringBuilder();
            sb.AppendLine("LP5  TEST 21 - interactive tutorial: real input only, Back / Skip / Exit, state put back, nothing saved");
            Tutorial tut = ui.Tutorial;
            PlaybackController pb = ui.playback;
            CameraRig rig = ui.cameraRig;
            bool ok = true;

            string file = AppSettings.FilePath;
            byte[] fileBefore = File.Exists(file) ? File.ReadAllBytes(file) : null;
            if (!ui.Home.IsOpen) ui.ShowHome();
            yield return null;
            Tutorial.Snapshot before = Tutorial.Snapshot.Take(ui);
            string sourceBefore = ui.viz.Source != null ? ui.viz.Source.Description : "";

            // start it the way a user does: the TUTORIAL button on the start page
            ui.Home.TutorialButton.button.onClick.Invoke();
            yield return null;
            bool started = tut.Running && tut.StepId == "menu" && !ui.Home.IsOpen && ui.viz.Source is CsvFrameSource
                && AppSettings.SaveSuspended > 0 && VrInterface.CoversDesktopOverlay;
            sb.AppendLine(F("  start: running, step 1 of {0} \"{1}\", on the sample file, saving suspended, desktop overlay hidden: {2}",
                tut.StepCount, tut.StepId, started ? "ok" : "FAIL"));
            ok &= started;
            if (!started) { if (tut.Running) tut.Exit(); all.AppendLine(sb.ToString() + "  criterion  ->  FAIL"); yield break; }

            // captions: the menu button by its real binding name
            string menuName = ControlNames.For(ui.Input.MenuButton);
            bool named = tut.BodyText.Contains(menuName);
            sb.AppendLine(F("  caption names the real menu button (\"{0}\"): \"{1}\"  {2}", menuName, Plain(tut.BodyText), named ? "ok" : "FAIL"));
            ok &= named;

            tut.DemoSpeed = 6f;           // the demos run faster in the test; a person sees them at normal speed

            // 1. menu: no timer, then the real input
            yield return UntilYourTurn(tut);
            yield return new WaitForSecondsRealtime(3f);
            bool waited = tut.StepId == "menu" && tut.GoalIndex == 0 && tut.CurrentPhase == Tutorial.Phase.YourTurn;
            sb.AppendLine(F("  no input for 3 s: still on step 1, nothing ticked: {0}", waited ? "ok" : "FAIL (moved on by itself)"));
            ok &= waited;
            for (int i = 0; i < 3; i++) { ui.ToggleMenu(); yield return null; yield return null; }
            yield return WaitStep(sb, tut, "views", "menu opened, closed, opened (Y / Tab)"); ok &= stepOk;
            yield return null;

            // 2. views: two changes
            yield return UntilYourTurn(tut);
            int n = CameraRig.ViewNames.Length;
            rig.SetView((rig.CurrentIndex + 1) % n); yield return null; yield return null;
            rig.SetView((rig.CurrentIndex + 1) % n);
            yield return WaitStep(sb, tut, "time_back", "view changed twice (grips / view buttons)"); ok &= stepOk;

            // 3. time controls
            yield return UntilYourTurn(tut);
            pb.Step(-1);
            yield return WaitStep(sb, tut, "time_faster", "one step back"); ok &= stepOk;
            yield return UntilYourTurn(tut);
            pb.ChangeSpeed(1);
            yield return WaitStep(sb, tut, "time_slower", "faster"); ok &= stepOk;
            yield return UntilYourTurn(tut);
            pb.ChangeSpeed(-1);
            yield return WaitStep(sb, tut, "time_pause", "slower"); ok &= stepOk;
            yield return UntilYourTurn(tut);
            pb.Pause();
            yield return WaitStep(sb, tut, "time_live", "paused"); ok &= stepOk;
            yield return UntilYourTurn(tut);
            pb.Resume();
            yield return WaitStep(sb, tut, "show_plot", "playing again"); ok &= stepOk;

            // 4. display items
            yield return UntilYourTurn(tut);
            ui.SetShowPlot(false); yield return null; yield return null; ui.SetShowPlot(true);
            yield return WaitStep(sb, tut, "show_stars", "spin rate plot off and on"); ok &= stepOk;
            yield return UntilYourTurn(tut);
            ui.SetShowStars(false); yield return null; yield return null; ui.SetShowStars(true);
            yield return WaitStep(sb, tut, "language", "stars off and on"); ok &= stepOk;

            // 5. language, and nothing written while it changes
            yield return UntilYourTurn(tut);
            int skippedBefore = AppSettings.SavesSkipped;
            bool fr = Loc.French;
            Loc.SetFrench(!fr); yield return null; yield return null;
            string frTitle = tut.TitleText;
            Loc.SetFrench(fr);
            bool notSaved = AppSettings.SavesSkipped > skippedBefore;
            yield return WaitStep(sb, tut, "controls", F("language switched and back (title in the other language: \"{0}\"; {1} save(s) held back)", frTitle, AppSettings.SavesSkipped - skippedBefore)); ok &= stepOk;
            ok &= notSaved;

            // 6-9. info steps: each highlights a real button, Next moves on
            string[] infos = { "controls", "data_link", "ground_track", "quality", "flight_director", "power" };
            bool infoOk = true;
            var seen = new StringBuilder();
            foreach (string id in infos)
            {
                bool here = tut.StepId == id && tut.StepKind == Tutorial.Kind.Info && tut.Highlighted != null && tut.Highlighted.gameObject.activeInHierarchy;
                seen.Append(id).Append(here ? " [" + Plain(tut.Highlighted.Label) + "]" : " MISSING").Append("  ");
                infoOk &= here;
                tut.Next();
                yield return null;
            }
            sb.AppendLine(F("  info steps, each with its button highlighted: {0} {1}", seen.ToString().Trim(), infoOk ? "ok" : "FAIL"));
            ok &= infoOk;

            // Back / Skip on the last step
            bool atEnd = tut.StepId == "complete";
            tut.Back(); yield return null;
            bool backOk = tut.StepId == "power";
            tut.Skip(); yield return null;
            bool skipOk = tut.StepId == "complete" && Plain(tut.BodyText).Contains(Plain(Loc.T("tut_complete_info")));
            sb.AppendLine(F("  last step \"Tutorial complete\": {0}; Back -> {1}; Skip -> complete again: {2}", atEnd ? "ok" : "FAIL", backOk ? "ok" : "FAIL", skipOk ? "ok" : "FAIL"));
            ok &= atEnd && backOk && skipOk;

            // Finish: everything back, start page, nothing written
            tut.Next();
            yield return new WaitForSecondsRealtime(0.5f);
            string restored = CompareState(ui, before, sourceBefore);
            byte[] fileAfter = File.Exists(file) ? File.ReadAllBytes(file) : null;
            bool sameFile = SameBytes(fileBefore, fileAfter);
            bool finished = !tut.Running && ui.Home.IsOpen && AppSettings.SaveSuspended == 0 && restored.Length == 0 && sameFile;
            sb.AppendLine(F("  Finish: start page shown, state put back{0}, settings file unchanged: {1}  {2}",
                restored.Length == 0 ? "" : " (differs: " + restored + ")", sameFile ? "yes" : "NO", finished ? "ok" : "FAIL"));
            ok &= finished;

            // Exit tutorial half-way, after the user changed things
            ui.Home.TutorialButton.button.onClick.Invoke();
            yield return null;
            yield return UntilYourTurn(tut);
            Loc.SetFrench(!Loc.French);
            ui.SetShowStars(!ui.ShowStars);
            rig.SetView((rig.CurrentIndex + 2) % n);
            pb.ChangeSpeed(1);
            yield return null;
            tut.Exit();
            yield return new WaitForSecondsRealtime(0.5f);
            restored = CompareState(ui, before, sourceBefore);
            fileAfter = File.Exists(file) ? File.ReadAllBytes(file) : null;
            sameFile = SameBytes(fileBefore, fileAfter);
            bool exited = !tut.Running && ui.Home.IsOpen && AppSettings.SaveSuspended == 0 && restored.Length == 0 && sameFile;
            sb.AppendLine(F("  Exit tutorial at step 1 after changing language, stars, view and speed: all put back{0}, file unchanged: {1}  {2}",
                restored.Length == 0 ? "" : " (differs: " + restored + ")", sameFile ? "yes" : "NO", exited ? "ok" : "FAIL"));
            ok &= exited;

            sb.AppendLine("  criterion: every line above ok  ->  " + Verdict(ok));
            sb.AppendLine("  By hand (headset and desktop): the captions read well in EN and FR and the highlight sits on the right button.");
            all.AppendLine(sb.ToString());
        }

        static IEnumerator UntilYourTurn(Tutorial tut)
        {
            float until = Time.realtimeSinceStartup + 15f;
            while (tut.Running && tut.CurrentPhase == Tutorial.Phase.Demo && Time.realtimeSinceStartup < until) yield return null;
            yield return null;
        }

        bool stepOk;

        /// <summary>Waits (up to 4 s) for the tutorial to reach step 'next' and writes one line; the result is in stepOk.</summary>
        IEnumerator WaitStep(StringBuilder sb, Tutorial tut, string next, string what)
        {
            string from = tut.StepId;
            float until = Time.realtimeSinceStartup + 4f;
            while (tut.Running && tut.StepId != next && Time.realtimeSinceStartup < until) yield return null;
            stepOk = tut.StepId == next;
            sb.AppendLine(F("  step \"{0}\": {1} -> moved on to \"{2}\"  {3}", from, what, tut.StepId, stepOk ? "ok" : "FAIL (expected " + next + ")"));
        }

        static string Plain(string s)
        {
            return System.Text.RegularExpressions.Regex.Replace(s ?? "", "<[^>]+>", "").Replace("\n", " / ");
        }

        static bool SameBytes(byte[] a, byte[] b)
        {
            if (a == null || b == null) return a == b;
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
            return true;
        }

        static string CompareState(VrInterface ui, Tutorial.Snapshot b, string sourceBefore)
        {
            var d = new StringBuilder();
            if (Loc.French != b.french) d.Append("language ");
            if (ui.ShowPlot != b.plot) d.Append("plot ");
            if (ui.ShowStars != b.stars) d.Append("stars ");
            if (ui.ShowStatus != b.status) d.Append("status ");
            if (ui.ShowGroundTrack != b.track) d.Append("ground-track ");
            if (ui.cameraRig != null && ui.cameraRig.CurrentIndex != b.view.view) d.Append("view ");
            if (ui.cameraRig != null && Mathf.Abs(ui.cameraRig.distance - b.view.distance) > 1e-3f) d.Append("distance ");
            if (ui.viz.sourceKind != b.kind) d.Append("source-kind ");
            string now = ui.viz.Source != null ? ui.viz.Source.Description : "";
            if (b.wasFile != (ui.viz.Source is CsvFrameSource)) d.Append("source ");
            if (!b.wasFile && now != sourceBefore) d.Append("source(" + now + ") ");
            var csv = ui.viz.Source as CsvFrameSource;
            if (b.wasFile && csv != null && Math.Abs(csv.PlaybackSpeed - b.speed) > 1e-6) d.Append("speed ");
            if (ui.viz.PowerOn != b.powerOn) d.Append("power ");
            if (ui.viz.RequestsOn != b.requestsOn) d.Append("flight-director ");
            return d.ToString().Trim();
        }
    }
}
