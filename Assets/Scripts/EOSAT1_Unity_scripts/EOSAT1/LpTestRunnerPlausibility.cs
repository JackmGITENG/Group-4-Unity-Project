using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace EOSAT1
{
    /// <summary>
    /// LP Test 20 (Design Day, optional task I): physically unrealistic values are warned about, and good data is not.
    ///   part A  the whole sample file (1134 frames, in order): no warning at all (no false alarms)
    ///   part B  one good frame from the nadir hold, edited one field at a time: each edit raises its own warning
    ///   part C  the status panel shows the "Unusual data" line for an edited frame and drops it for a good one
    /// </summary>
    public partial class LpTestRunner
    {
        void RunPlausibility()
        {
            string why = NeedViz();
            if (why == null && csv1s == null && csv5s == null) why = "Assign 'Csv1s' or 'Csv5s'.";
            if (why != null) { report = "LP3  TEST 20 - " + why; return; }

            var sb = new StringBuilder();
            sb.AppendLine("LP3  TEST 20 - physically unrealistic values are flagged (optional task I; DC10, DC33)");
            sb.AppendLine(F("  limits: altitude {0}-{1} km, |lat| <= 90, |lon| <= 180, speed {2}-{3} km/s, jump > {4} km against the previous velocity,",
                Plausibility.MinAltKm, Plausibility.MaxAltKm, Plausibility.MinSpeedKmS, Plausibility.MaxSpeedKmS, Plausibility.MaxJumpKm));
            sb.AppendLine(F("          rate <= {0} deg/s, power 0-{1} W, battery 0-100 %, wing fraction 0-1, eclipse flag vs the Earth's shadow ({2} km margin)",
                Plausibility.MaxRateDegS, Plausibility.MaxPowerW, Plausibility.ShadowMarginKm));

            // A: no false alarms on the real sample data, frame after frame (1 s rows when available: the jump check works)
            TextAsset src = csv1s != null ? csv1s : csv5s;
            List<StateFrame> frames = LoadFrames(src);
            int falseAlarms = 0;
            string firstFalse = "";
            var kinds = new Dictionary<string, int>();
            StateFrame prev = null;
            foreach (StateFrame f in frames)
            {
                List<Plausibility.Issue> issues = Plausibility.Check(f, prev);
                if (issues.Count > 0)
                {
                    falseAlarms++;
                    foreach (Plausibility.Issue i in issues) { int n; kinds.TryGetValue(i.Kind, out n); kinds[i.Kind] = n + 1; }
                    if (firstFalse.Length == 0) firstFalse = F("met {0:0} s: {1}", f.MetS, issues[0]);
                }
                prev = f;
            }
            bool partA = falseAlarms == 0;
            sb.AppendLine(F("  A) sample file ({0}, {1} frames in order, {2} with a velocity): frames flagged {3}  {4}",
                src.name, frames.Count, frames.FindAll(x => x.HasVel).Count, falseAlarms, partA ? "ok" : "FALSE ALARM, first " + firstFalse));
            foreach (var kv in kinds) sb.AppendLine("     " + kv.Key + ": " + kv.Value);

            // B: one good frame (nadir hold, sunlit, with velocity), edited one field at a time
            StateFrame good = null, before = null;
            for (int i = 1; i < frames.Count; i++)
                if (frames[i].MetS >= 1700 && !frames[i].InEclipse && frames[i].HasVel) { good = frames[i]; before = frames[i - 1]; break; }
            bool partB = good != null && Plausibility.Check(good, before).Count == 0;
            if (good == null) sb.AppendLine("  B) no sunlit frame with a velocity after met 1700 s in the sample file: SKIPPED");
            else
            {
                sb.AppendLine(F("  B) base frame met {0:0} s (sunlit, nadir hold): {1}", good.MetS, partB ? "no warning  ok" : "WARNED"));
                var cases = new List<(string name, string kind, Func<StateFrame> make)>
                {
                    ("altitude 3200 km", Plausibility.Altitude, () => { var c = good.Clone(); c.AltKm = 3200; return c; }),
                    ("altitude 90 km", Plausibility.Altitude, () => { var c = good.Clone(); c.AltKm = 90; return c; }),
                    ("latitude 95 deg", Plausibility.Latitude, () => { var c = good.Clone(); c.LatDeg = 95; return c; }),
                    ("longitude 200 deg", Plausibility.Longitude, () => { var c = good.Clone(); c.LonDeg = 200; return c; }),
                    ("speed x1.3 (9.9 km/s)", Plausibility.Speed, () => { var c = good.Clone(); c.VelEciKmS = good.VelEciKmS * 1.3f; return c; }),
                    ("position +300 km in one step", Plausibility.Jump, () => { var c = good.Clone(); c.PosEciKm = good.PosEciKm + good.PosEciKm.normalized * 300f; c.AltKm = good.AltKm; return c; }),
                    ("spin rate 45 deg/s", Plausibility.Rate, () => { var c = good.Clone(); c.RateBodyDegS = new Vector3(45f, 0f, 0f); c.HasRate = true; return c; }),
                    ("power 450 W generated", Plausibility.Power, () => { var c = good.Clone(); c.Power = new PowerData { GeneratedW = 450f, ConsumedW = 30f }; return c; }),
                    ("battery 130 %", Plausibility.Battery, () => { var c = good.Clone(); c.Power = new PowerData { GeneratedW = 40f, ConsumedW = 30f, HasBattery = true, BatterySocPct = 130f }; return c; }),
                    ("wing fraction 1.4", Plausibility.Fraction, () => { var c = good.Clone(); c.WingPy = new DeployInfo { State = DeployState.Deployed, Fraction = 1f, RawFraction = 1.4f, HasRawFraction = true }; return c; }),
                    ("eclipse flag in full sunlight", Plausibility.Eclipse, () => { var c = good.Clone(); c.InEclipse = true; return c; }),
                };
                foreach (var tc in cases)
                {
                    StateFrame bad = tc.make();
                    List<Plausibility.Issue> issues = Plausibility.Check(bad, before);
                    bool hit = Plausibility.Has(issues, tc.kind);
                    partB &= hit;
                    sb.AppendLine(F("     {0,-30} -> {1}  {2}", tc.name, issues.Count > 0 ? string.Join("; ", issues.ConvertAll(x => x.Kind)) : "(none)", hit ? "ok" : "MISSED"));
                }
                // the shadow side: a point deep in the shadow without the flag
                var shadow = good.Clone();
                shadow.PosEciKm = -good.SunDirEci * (float)(Plausibility.EarthRadiusKm + 500.0);
                shadow.InEclipse = false;
                shadow.AltKm = 500;
                bool hitShadow = Plausibility.Has(Plausibility.Check(shadow, null), Plausibility.Eclipse);
                partB &= hitShadow;
                sb.AppendLine(F("     {0,-30} -> {1}", "no eclipse flag, deep in shadow", hitShadow ? "eclipse  ok" : "MISSED"));
            }

            // C: the status panel line
            bool partC = true;
            VrInterface ui = FindAnyObjectByType<VrInterface>();
            if (good != null && ui != null && ui.Built)
            {
                StateFrame bad = good.Clone();
                bad.AltKm = 3200;
                bad.Seq += 200000;
                viz.ApplyFrame(bad, FrameBuffer.ToPose(bad));
                bool listed = Plausibility.Has(viz.Unusual, Plausibility.Altitude);
                viz.ApplyFrame(before, FrameBuffer.ToPose(before));
                viz.ApplyFrame(good, FrameBuffer.ToPose(good));
                bool cleared = viz.Unusual.Count == 0;
                partC = listed && cleared;
                sb.AppendLine(F("  C) display: unusual altitude listed for the edited frame {0}; cleared on the next good frames {1}  {2}",
                    listed ? "yes" : "NO", cleared ? "yes" : "NO", partC ? "ok" : "PROBLEM"));
            }
            else sb.AppendLine("  C) display check skipped (the VR interface is not built in this run)");

            sb.AppendLine("  criterion: no false alarm on the sample file, every edited value flagged, the display shows and clears it  ->  " + Verdict(partA && partB && partC));
            report = sb.ToString();
        }
    }
}
