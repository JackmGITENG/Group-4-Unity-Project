using System;
using System.Collections;
using System.Text;
using UnityEngine;

namespace EOSAT1
{
    /// <summary>
    /// LP Test 23 (27 Nov 2026): sound.
    ///   A  the bad-data chime logic (AlertCue): once on a good-to-bad change, not again while it stays bad, at most
    ///      one per 20 s on a flickering feed, a soft note on recovery, quiet during the tutorial and just after the
    ///      data source changes
    ///   B  the audio manager: mixer with Master / Ambience / UI / Alerts, exposed volumes, the five sounds loaded,
    ///      2D sources, presses counted, no error with or without an audio device
    ///   C  the real path: the sample-file feed stops (as in Test 8): one chime, none more while it stays stopped,
    ///      the recovery note when it comes back
    /// </summary>
    public partial class LpTestRunner
    {
        IEnumerator RunAudioTest(StringBuilder all)
        {
            var sb = new StringBuilder();
            sb.AppendLine("LP5  TEST 23 - sound: bad-data chime once and rate-limited, button ticks, mixer (no audio device needed)");
            bool ok = true;

            // ---- A: the chime logic, on a simulated clock
            var c = new AlertCue();
            int fired = 0, recovered = 0;
            Func<float, bool, bool, int> step = (t, isBad, quiet) =>
            {
                AlertCue.Cue q = c.Update(t, isBad, quiet);
                if (q == AlertCue.Cue.Bad) fired++;
                if (q == AlertCue.Cue.Recovered) recovered++;
                return 0;
            };
            for (float t = 0; t < 5f; t += 0.1f) step(t, false, false);
            for (float t = 5f; t < 60f; t += 0.1f) step(t, true, false);          // bad for 55 s
            bool a1 = fired == 1;
            for (float t = 60f; t < 70f; t += 0.1f) step(t, false, false);        // good again
            bool a2 = recovered == 1;
            sb.AppendLine(F("  A1 good -> bad once, then bad for 55 s: {0} chime (must be 1, no repeat)  {1}", fired, a1 ? "ok" : "FAIL"));
            sb.AppendLine(F("  A2 back to good after 55 s: {0} recovery note  {1}", recovered, a2 ? "ok" : "FAIL"));

            int before = fired, recBefore = recovered;
            bool on = false;
            for (float t = 100f; t < 160f; t += 1f) { on = !on; step(t, on, false); }   // flickers every second for a minute
            int flick = fired - before;
            bool a3 = flick >= 1 && flick <= 3 && recovered == recBefore;
            sb.AppendLine(F("  A3 feed flickering bad/good every 1 s for 60 s: {0} chimes (limit 1 per {1:0} s -> at most 3), {2} recovery notes  {3}",
                flick, c.MinIntervalSeconds, recovered - recBefore, a3 ? "ok" : "FAIL"));

            before = fired;
            step(200f, false, false);
            step(201f, true, true);                    // the tutorial is running
            step(203f, false, true);
            step(230f, true, false);                   // after the tutorial
            bool a4 = fired - before == 1;
            step(240f, false, false);
            c.SourceChanged(300f);
            before = fired;
            step(301f, true, false);                   // just after a source change: "waiting for data"
            step(302f, false, false);
            step(330f, true, false);
            bool a5 = fired - before == 1;
            sb.AppendLine(F("  A4 bad while the tutorial runs: no chime, the next real change after it: 1 chime  {0}", a4 ? "ok" : "FAIL"));
            sb.AppendLine(F("  A5 bad within {0:0} s of a data-source change: no chime; a later change: 1 chime  {1}", c.GraceSeconds, a5 ? "ok" : "FAIL"));
            ok &= a1 && a2 && a3 && a4 && a5;

            // ---- B: the audio manager in this run
            AudioManager am = AudioManager.Instance;
            if (am == null)
            {
                sb.AppendLine("  B  no AudioManager in this run  FAIL");
                ok = false;
            }
            else
            {
                bool device = AudioSettings.GetConfiguration().sampleRate > 0;
                int clicks = am.Clicks, dull = am.DisabledClicks;
                bool noError = true;
                try { AudioManager.Click(); AudioManager.ClickDisabled(); }
                catch (Exception e) { noError = false; sb.AppendLine("     exception: " + e.Message); }
                bool counted = am.Clicks == clicks + 1 && am.DisabledClicks == dull + 1;
                int spatial = 0;
                foreach (AudioSource s in am.GetComponentsInChildren<AudioSource>(true)) if (s.spatialBlend > 0f) spatial++;
                bool b = am.Mixer != null && am.GroupCount == 4 && am.HasExposedVolumes && am.ClipsLoaded == 5 && spatial == 0 && noError && counted;
                sb.AppendLine(F("  B  mixer {0} ({1} groups, volumes exposed: {2}); sounds loaded {3}/5; 3D sources {4}; tick + dull tick counted, no error: {5}; audio device: {6}  {7}",
                    am.Mixer != null ? am.Mixer.name : "MISSING", am.GroupCount, am.HasExposedVolumes ? "yes" : "NO", am.ClipsLoaded, spatial,
                    counted && noError ? "yes" : "NO", device ? "yes" : "none (silent, as in batch mode)", b ? "ok" : "FAIL"));
                ok &= b;

                // a menu button press ticks once (the real VrUi button path)
                VrInterface ui = FindAnyObjectByType<VrInterface>();
                VrButton tab = ui != null && ui.Menu != null ? ui.Menu.Named("tab_info") : null;
                if (tab != null)
                {
                    clicks = am.Clicks;
                    bool wasOpen = ui.Menu.IsOpen;
                    tab.button.onClick.Invoke();
                    bool one = am.Clicks == clicks + 1;
                    if (!wasOpen) ui.Menu.SetOpen(false);
                    sb.AppendLine(F("  B2 a menu button press gives exactly one tick: {0}", one ? "ok" : "FAIL (" + (am.Clicks - clicks) + ")"));
                    ok &= one;
                }
            }

            // ---- C: the real path: the sample-file feed stops and comes back
            if (am != null && NeedViz() == null)
            {
                VizController.SourceKind kindBefore = viz.sourceKind;
                bool switched = !(viz.Source is CsvFrameSource);
                if (switched)
                {
                    viz.sourceKind = VizController.SourceKind.CsvFile;
                    IFrameSource s = viz.MakeConfiguredSource();
                    if (s != null) viz.UseSource(s);
                }
                viz.Unfreeze();
                PlaybackController pb = FindAnyObjectByType<PlaybackController>();
                if (pb != null) pb.Resume();
                yield return new WaitForSecondsRealtime(am.Alerts.GraceSeconds + 2f);      // past the source-change grace
                var csv = viz.Source as CsvFrameSource;
                if (csv == null) { sb.AppendLine("  C  SKIPPED: the sample file is not assigned"); }
                else
                {
                    int bad0 = am.BadCues, rec0 = am.RecoveredCues;
                    bool goodFirst = !AudioManager.DataIsBad(viz);
                    csv.SimulateDataLoss = true;
                    float until = Time.realtimeSinceStartup + 6f;
                    while (am.BadCues == bad0 && Time.realtimeSinceStartup < until) yield return null;
                    float after = Time.realtimeSinceStartup - (until - 6f);
                    bool once = am.BadCues == bad0 + 1;
                    yield return new WaitForSecondsRealtime(5f);                              // stays stopped
                    bool noRepeat = am.BadCues == bad0 + 1;
                    csv.SimulateDataLoss = false;
                    until = Time.realtimeSinceStartup + 5f;
                    while (am.RecoveredCues == rec0 && Time.realtimeSinceStartup < until) yield return null;
                    bool back = am.RecoveredCues == rec0 + 1;
                    bool cOk = goodFirst && once && noRepeat && back;
                    sb.AppendLine(F("  C  sample feed stopped: chime after {0:0.0} s ({1}), none more over 5 s while stopped ({2}), recovery note when it came back ({3})  {4}",
                        after, once ? "1" : (am.BadCues - bad0).ToString(), noRepeat ? "ok" : "REPEATED", back ? "yes" : "NO", cOk ? "ok" : "FAIL"));
                    ok &= cOk;
                }
                if (switched)
                {
                    viz.sourceKind = kindBefore;
                    IFrameSource back = viz.MakeConfiguredSource();
                    if (back != null) viz.UseSource(back);
                    sb.AppendLine("  (data source switched to the sample file for this test and restored to " + kindBefore + ")");
                }
            }

            sb.AppendLine("  criterion: every line above ok  ->  " + Verdict(ok));
            sb.AppendLine("  By ear (headset and desktop): the ambience is soft and has no audible seam; ticks and chimes are calm and clear.");
            all.AppendLine(sb.ToString());
        }
    }
}
