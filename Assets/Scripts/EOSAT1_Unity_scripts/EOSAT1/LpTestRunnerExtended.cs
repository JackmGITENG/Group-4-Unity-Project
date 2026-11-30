using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace EOSAT1
{
    /// <summary>
    /// Tests for the work added after Deliverable E. The original tests (1-10) are untouched and keep their
    /// numbers and meaning; these are new numbers:
    ///
    ///   Test 11  reference vectors and spacecraft axes follow the data        (G5; extends Test 2)
    ///   Test 12  status values equal the data, CSV path and live wire format  (G7)
    ///   Test 13  spin-rate plot equals attitude.rate_body_deg_s               (G10)
    ///   Test 14  VR viewpoints: spacecraft straight ahead, user never turned  (G4; needs a headset or the simulated one)
    ///   Test 15  every interface text exists in English and French           (N1)
    ///   Test 16  time controls on a recorded file; a user pause is not a data warning   (G8)
    ///   Test 17  live link: a feed served inside the Editor on 127.0.0.1, with bad lines, a silent
    ///            period and a dropped connection; recording and replay of the session    (G8, G9)
    ///   Test 18  ICD issue 2: fixed-flap hinge angle = 90 x fraction (section 6b); the channel-2 power block is
    ///            read and changes nothing else (section 5a); DO NOT USE fields are tolerated   (DC14, DC15, DC33)
    ///   Test 19  client's frames (18 Nov 2026): a +Z zenith stream converts to exactly the smo-vr/1 attitude and
    ///            rates; a stream of another schema is refused, never drawn turned 180 deg; wing labels follow the
    ///            axis names shown                                                        (DC2, DC3, DC33)
    ///   Test 17 runs twice: over TCP, then over WebSocket (the Design Day link, wss://ops.c2o.live/vr), each against
    ///            a feed served inside the Editor.
    ///
    /// Like the original tests they drive the same code the display uses, and expected values come from
    /// plain maths on the raw CSV cells. Tests 16 and 17 take real time (about a minute together).
    /// </summary>
    public partial class LpTestRunner
    {
        bool extendedRunning;
        public bool ExtendedRunning { get { return extendedRunning; } }

        public void RunExtended()
        {
            if (!extendedRunning) StartCoroutine(ExtendedRoutine());
        }

        IEnumerator ExtendedRoutine()
        {
            extendedRunning = true;
            var all = new StringBuilder();
            try
            {
                Action[] quick = { RunVectorsAndAxes, RunStatusFields, RunRatePlot, RunVrViews, RunTextTable, RunIssue2, RunClientFrames, RunPlausibility };
                foreach (Action t in quick)
                {
                    Run(t);
                    all.AppendLine(report);
                    all.AppendLine("------------------------------------------------------------");
                }
                report = "new-feature tests: time controls running (Test 16)...";
                yield return RunTimeControls(all);
                all.AppendLine("------------------------------------------------------------");
                report = "new-feature tests: live link over TCP running (Test 17, about 40 s)...";
                yield return RunLiveLink(all, false);
                all.AppendLine("------------------------------------------------------------");
                report = "new-feature tests: live link over WebSocket running (Test 17 WS, about 40 s)...";
                yield return RunLiveLink(all, true);
                all.AppendLine("------------------------------------------------------------");
            }
            finally
            {
                extendedRunning = false;
                report = all.ToString();
                Debug.Log("EOSAT1 LP REPORT\n" + report);
                WriteReportFile(report);
            }
        }

        static double D(Dictionary<string, string> row, string key)
        {
            return double.Parse(row[key], CultureInfo.InvariantCulture);
        }

        static string Verdict(bool ok) { return ok ? "PASS" : "FAIL"; }

        // ------------------------------------------------------------------ test 11

        void RunVectorsAndAxes()
        {
            string why = NeedViz();
            if (why == null && csv5s == null) why = "Assign 'Csv5s' (sample_vr_frames.csv).";
            ReferenceVectors rv = FindAnyObjectByType<ReferenceVectors>();
            BodyAxes ba = FindAnyObjectByType<BodyAxes>();
            if (why == null && rv == null) why = "No ReferenceVectors object in the scene (EOSAT1 > Project > Apply project layout).";
            if (why == null && ba == null) why = "No BodyAxes object in the scene.";
            if (why != null) { report = "LP1  TEST 11 - " + why; return; }

            // checked in the client's axis names (18 Nov 2026), whatever is shown at the moment
            AxisConvention.Kind shownBefore = AxisConvention.Display;
            AxisConvention.Use(AxisConvention.Kind.Client);
            ba.Sync();
            List<StateFrame> frames = LoadFrames(csv5s);
            List<Dictionary<string, string>> raw = ReadRaw(csv5s);
            int n = Math.Min(frames.Count, raw.Count);
            AxisConvention.Arrow[] arrows = AxisConvention.BodyArrows;
            double worstEarth = 0, worstSun = 0, worstAxis = 0;
            double zVsZenith = -1, xVsVelocity = -1;
            // this test checks the Earth-centre arrow against -position from the CSV: the ground-station aim is
            // switched off for it (LP Test 2 in LpTestRunnerFixes checks the station aim)
            bool stationBefore = rv.earthToStation;
            rv.earthToStation = false;

            for (int i = 0; i < n; i++)
            {
                StateFrame f = frames[i];
                Dictionary<string, string> r = raw[i];
                viz.ApplyFrame(f, FrameBuffer.ToPose(f));
                ba.Sync();

                // expected directions by hand from the raw cells: ECI (x, y, z) -> Unity (x, z, y)
                double px = D(r, "orbit_pos_eci_km_x"), py = D(r, "orbit_pos_eci_km_y"), pz = D(r, "orbit_pos_eci_km_z");
                var toEarth = new Vector3((float)-px, (float)-pz, (float)-py);
                var toSun = new Vector3((float)D(r, "sun_dir_eci_x"), (float)D(r, "sun_dir_eci_z"), (float)D(r, "sun_dir_eci_y"));
                worstEarth = Math.Max(worstEarth, AngleDeg(rv.EarthArrowDirection, toEarth));
                worstSun = Math.Max(worstSun, AngleDeg(rv.SunArrowDirection, toSun));

                var q = new Quaternion((float)D(r, "attitude_q_body_to_eci_x"), (float)D(r, "attitude_q_body_to_eci_y"),
                    (float)D(r, "attitude_q_body_to_eci_z"), (float)D(r, "attitude_q_body_to_eci_w"));
                for (int k = 0; k < 3; k++)
                {
                    Vector3 icd = arrows[k].IcdBodyDir;
                    worstAxis = Math.Max(worstAxis, AngleDeg(ba.ArrowWorldDirection(k), RefDirUnity(q, icd.x, icd.y, icd.z)));
                }

                // what the letters mean, checked once in the nadir hold (met 1500 s): in the client's frame
                // Z points to the zenith (away from the Earth) and X along the direction of travel
                if (zVsZenith < 0 && f.MetS >= 1500)
                {
                    var vel = new Vector3((float)D(r, "orbit_vel_eci_km_s_x"), (float)D(r, "orbit_vel_eci_km_s_z"), (float)D(r, "orbit_vel_eci_km_s_y"));
                    zVsZenith = AngleDeg(ba.ArrowWorldDirection(2), -toEarth);
                    xVsVelocity = AngleDeg(ba.ArrowWorldDirection(0), vel);
                }
            }
            AxisConvention.Use(shownBefore);
            ba.Sync();
            rv.earthToStation = stationBefore;

            bool zenithOk = zVsZenith >= 0 && zVsZenith <= DirectionToleranceDeg;
            bool ok = worstEarth <= DirectionToleranceDeg && worstSun <= DirectionToleranceDeg && worstAxis <= DirectionToleranceDeg && zenithOk;
            var sb = new StringBuilder();
            sb.AppendLine("LP1  TEST 11 - reference vectors and spacecraft axes (G5; DC6, DC7), every frame");
            sb.AppendLine(F("  frames checked: {0}", n));
            sb.AppendLine(F("  drawn spacecraft->Earth arrow vs -position from the CSV: worst {0:0.0000} deg", worstEarth));
            sb.AppendLine(F("  drawn spacecraft->Sun arrow vs sun_dir_eci from the CSV:  worst {0:0.0000} deg", worstSun));
            sb.AppendLine(F("  drawn spacecraft axes (X, Y, Z arrows) vs the quaternion from the CSV: worst {0:0.0000} deg", worstAxis));
            if (zVsZenith >= 0)
                sb.AppendLine(F("  in the nadir hold (met 1500 s): shown Z is {0:0.00} deg from straight up (zenith, away from Earth); shown X is {1:0.00} deg from the direction of travel (information)", zVsZenith, xVsVelocity));
            sb.AppendLine(F("  criterion: all within {0} deg on every frame, and shown Z within {0} deg of the zenith in the nadir hold  ->  {1}", DirectionToleranceDeg, Verdict(ok)));
            sb.AppendLine("  axis names checked: client, 18 Nov 2026 (+Z zenith, Y solar-panel axis, X line of flight)");
            for (int k = 0; k < 3; k++)
                sb.AppendLine(F("    shown {0} = ICD body ({1:0}, {2:0}, {3:0})  \"{4}\"", arrows[k].Label, arrows[k].IcdBodyDir.x, arrows[k].IcdBodyDir.y, arrows[k].IcdBodyDir.z, arrows[k].Meaning));
            report = sb.ToString();
        }

        // ------------------------------------------------------------------ test 12

        // the example frame printed in the ICD (section 5), as it travels on the wire
        const string IcdExampleLine =
            "{\"type\":\"state\",\"schema\":\"smo-vr/1\",\"seq\":1812,\"sim_time\":\"2026-08-20T12:30:12.000Z\",\"met_s\":1812.0,\"tick\":1812,\"speed\":1.0," +
            "\"orbit\":{\"pos_eci_km\":[-4702.3,2515.9,4406.8],\"vel_eci_km_s\":[-3.09,4.07,-5.62],\"lat_deg\":39.8,\"lon_deg\":-77.1,\"alt_km\":505.2}," +
            "\"attitude\":{\"q_body_to_eci\":[0.123,-0.702,0.281,0.643],\"rate_body_deg_s\":[0.0,-0.0635,0.0],\"aocs_mode\":\"NOMINAL\",\"pointing\":\"NADIR\"}," +
            "\"sun\":{\"dir_eci\":[-0.843,0.493,0.214],\"dir_body\":[0.41,0.47,-0.78],\"in_eclipse\":false,\"sun_fraction\":1.0}," +
            "\"earth\":{\"dir_body\":[0.0,0.0,1.0],\"gmst_deg\":156.4,\"radius_km\":6371.0}," +
            "\"deploy\":{\"wing_py\":{\"state\":\"DEPLOYED\",\"fraction\":1.0},\"wing_my\":{\"state\":\"DEPLOYING\",\"fraction\":0.43},\"sada_angle_deg\":-48.2," +
            "\"antenna\":{\"state\":\"DEPLOYED\",\"deployed\":true,\"sensor\":\"DEPLOYED\"}}," +
            "\"mission\":{\"sc_mode\":\"SAFE\",\"phase\":\"LEOP\",\"in_contact\":true,\"ground_station\":\"Iqaluit\"}}";

        void RunStatusFields()
        {
            string why = NeedViz();
            if (why == null && csv5s == null) why = "Assign 'Csv5s' (sample_vr_frames.csv).";
            if (why != null) { report = "LP3  TEST 12 - " + why; return; }

            List<StateFrame> frames = LoadFrames(csv5s);
            List<Dictionary<string, string>> raw = ReadRaw(csv5s);
            int n = Math.Min(frames.Count, raw.Count);
            int rows = 0, bad = 0;
            string firstBad = "";
            for (int i = 0; i < n; i++)
            {
                StateFrame f = frames[i];
                Dictionary<string, string> r = raw[i];
                bool ok = f.HasGeo && Math.Abs(f.LatDeg - D(r, "orbit_lat_deg")) < 1e-9 && Math.Abs(f.LonDeg - D(r, "orbit_lon_deg")) < 1e-9
                    && Math.Abs(f.AltKm - D(r, "orbit_alt_km")) < 1e-9
                    && f.HasRate && Math.Abs(f.RateBodyDegS.x - D(r, "attitude_rate_body_deg_s_x")) < 1e-5
                    && Math.Abs(f.RateBodyDegS.y - D(r, "attitude_rate_body_deg_s_y")) < 1e-5
                    && Math.Abs(f.RateBodyDegS.z - D(r, "attitude_rate_body_deg_s_z")) < 1e-5
                    && f.AocsMode == r["attitude_aocs_mode"] && f.Pointing == r["attitude_pointing"]
                    && f.ScMode == r["mission_sc_mode"] && f.Phase == r["mission_phase"]
                    && f.GroundStation == r["mission_ground_station"] && f.HasContact && f.InContact == (r["mission_in_contact"] == "1")
                    && f.AntennaSensor == r["deploy_antenna_sensor"]
                    && f.HasAntennaDeployed && f.AntennaDeployed == (r["deploy_antenna_deployed"] == "1")
                    && Math.Abs(f.WingPy.Fraction - D(r, "deploy_wing_py_fraction")) < 1e-5
                    && Math.Abs(f.WingMy.Fraction - D(r, "deploy_wing_my_fraction")) < 1e-5
                    && f.InEclipse == (r["sun_in_eclipse"] == "1");
                rows++;
                if (!ok) { bad++; if (firstBad.Length == 0) firstBad = "row " + (i + 1) + " (met " + r["met_s"] + ")"; }
            }

            // the same parser on the wire format (the ICD's own example frame)
            StateFrame e;
            string err;
            bool wire = FrameParser.Parse(IcdExampleLine, out e, out err) == ParseKind.State
                && e.HasGeo && Math.Abs(e.LatDeg - 39.8) < 1e-9 && Math.Abs(e.LonDeg + 77.1) < 1e-9 && Math.Abs(e.AltKm - 505.2) < 1e-9
                && e.HasRate && Math.Abs(e.RateBodyDegS.y + 0.0635f) < 1e-6f && e.RateBodyDegS.x == 0f && e.RateBodyDegS.z == 0f
                && e.AocsMode == "NOMINAL" && e.Pointing == "NADIR" && e.ScMode == "SAFE" && e.Phase == "LEOP"
                && e.HasContact && e.InContact && e.GroundStation == "Iqaluit" && e.AntennaSensor == "DEPLOYED"
                && e.HasAntennaDeployed && e.AntennaDeployed && Math.Abs(e.WingMy.Fraction - 0.43f) < 1e-6f;

            // what the VR status panel writes for three moments
            var sb = new StringBuilder();
            sb.AppendLine("LP3  TEST 12 - status values equal the data (G7; DC5, DC8, DC14)");
            sb.AppendLine(F("  CSV path: {0} rows, 17 status values each (lat, lon, alt, rate x3, modes, contact, antenna, wings, eclipse): {1} rows differ  {2}",
                rows, bad, bad == 0 ? "ok" : "FIRST: " + firstBad));
            sb.AppendLine("  live wire format (the example frame of ICD section 5 through the same parser): " + (wire ? "ok" : "DIFFERS " + err));

            bool panelOk = true;
            VrInterface ui = FindAnyObjectByType<VrInterface>();
            if (ui == null || !ui.Built)
            {
                sb.AppendLine("  VR status panel: not built in this run (no VrInterface) - text check skipped");
            }
            else
            {
                double[] moments = { 500, 1315, 1415, 2500, 4500 };
                foreach (double met in moments)
                {
                    StateFrame f = ByMet(frames, met);
                    viz.ApplyFrame(f, FrameBuffer.ToPose(f));
                    string wantA = Loc.T("st_deployed_pct", f.WingPy.Fraction * 100f), wantB = Loc.T("st_deployed_pct", f.WingMy.Fraction * 100f);
                    string wantLat = f.LatDeg.ToString("0.0", CultureInfo.InvariantCulture), wantAlt = f.AltKm.ToString("0", CultureInfo.InvariantCulture);
                    string wantAnt = f.Antenna.State == DeployState.Deployed ? Loc.T("st_ant_out") : Loc.T("st_ant_in");
                    bool ok = ui.Status.ValueText(2) == wantA && ui.Status.ValueText(3) == wantB
                        && ui.Status.ValueText(0).Contains(wantLat) && ui.Status.ValueText(0).Contains(wantAlt + " km")
                        && ui.Status.ValueText(1).StartsWith(f.InEclipse ? Loc.T("st_eclipse") : (f.SunFraction < 0.999f ? Loc.T("st_penumbra") : Loc.T("st_in_sun")))
                        && ui.Status.ValueText(4) == wantAnt
                        && ui.Status.ValueText(5).StartsWith(f.AocsMode) && ui.Status.ValueText(6).StartsWith(f.ScMode);
                    panelOk &= ok;
                    sb.AppendLine(F("  panel at met {0:0} s: \"{1}\" | {2} | +Y {3} | -Y {4} | {5} | {6} | {7}   {8}", f.MetS,
                        ui.Status.ValueText(0).Replace("\n", ", "), ui.Status.ValueText(1), ui.Status.ValueText(2), ui.Status.ValueText(3),
                        ui.Status.ValueText(4), ui.Status.ValueText(5), ui.Status.ValueText(6), ok ? "ok" : "DIFFERS"));
                }
                // JAMMED: frame at 650 s edited, as in Test 5
                StateFrame j = ByMet(frames, 650);
                DeployInfo saved = j.Antenna;
                j.Antenna = new DeployInfo { State = DeployState.Jammed, Fraction = 0f };
                j.Seq += 100000;   // a different frame as far as the panel is concerned
                viz.ApplyFrame(j, FrameBuffer.ToPose(j));
                bool jamOk = ui.Status.ValueText(4) == Loc.T("st_ant_jam");
                j.Antenna = saved;
                j.Seq -= 100000;
                panelOk &= jamOk;
                sb.AppendLine("  panel with a JAMMED antenna: \"" + Loc.T("st_ant_jam") + "\" shown  " + (jamOk ? "ok" : "DIFFERS"));

                // layout (Design Day, 22 Nov 2026): the longest texts in both languages must not run into the next row.
                // Eclipse seen from its start ("EN ÉCLIPSE depuis m:ss"), a long phase name, power on the wing labels.
                bool frenchBefore = Loc.French;
                foreach (bool fr in new[] { false, true })
                {
                    Loc.SetFrench(fr);
                    foreach (StateFrame g in frames)
                        if (g.MetS >= 1900 && g.MetS <= 2600) viz.ApplyFrame(g, FrameBuffer.ToPose(g));
                    string layoutWhy;
                    bool clean = ui.Status.LayoutIsClean(out layoutWhy);
                    panelOk &= clean;
                    sb.AppendLine(F("  layout in {0}: sunlight \"{1}\", rows stacked without overlap, panel {2:0} px tall  {3}",
                        fr ? "French" : "English", ui.Status.ValueText(1), ui.Status.CurrentHeight, clean ? "ok" : "OVERLAP: " + layoutWhy));
                }
                Loc.SetFrench(frenchBefore);
            }
            sb.AppendLine("  criterion: 0 rows differ, wire example ok, panel texts ok  ->  " + Verdict(bad == 0 && wire && panelOk));
            report = sb.ToString();
        }

        // ------------------------------------------------------------------ test 13

        void RunRatePlot()
        {
            string why = NeedViz();
            if (why == null && csv5s == null) why = "Assign 'Csv5s' (sample_vr_frames.csv).";
            VrInterface ui = FindAnyObjectByType<VrInterface>();
            if (why == null && (ui == null || !ui.Built)) why = "the VR interface is not built in this run.";
            if (why != null) { report = "LP3  TEST 13 - " + why; return; }

            AxisConvention.Kind shownBefore = AxisConvention.Display;
            AxisConvention.Use(AxisConvention.Kind.Client);      // the client's names: the nadir spin must read "about Y"
            List<StateFrame> frames = LoadFrames(csv5s);
            List<Dictionary<string, string>> raw = ReadRaw(csv5s);
            int n = Math.Min(frames.Count, raw.Count);
            int checkedRows = 0, bad = 0;
            double worst = 0;
            Vector3 holdShown = Vector3.zero, holdIcd = Vector3.zero;
            // auto-scale (Design Day): the Y axis as drawn at two moments, nadir hold and detumble
            float[] scale = new float[8];
            bool haveHoldScale = false, haveSpinScale = false;
            for (int i = 0; i < n; i++)
            {
                StateFrame f = frames[i];
                viz.ApplyFrame(f, FrameBuffer.ToPose(f));       // the plot takes its sample from the frame put on screen
                var want = new Vector3((float)D(raw[i], "attitude_rate_body_deg_s_x"), (float)D(raw[i], "attitude_rate_body_deg_s_y"), (float)D(raw[i], "attitude_rate_body_deg_s_z"));
                double d = (ui.Plot.LatestIcdRate - want).magnitude;
                Vector3 shownWant = AxisConvention.RateAboutShownAxes(want);
                d = Math.Max(d, (ui.Plot.LatestShownRate - shownWant).magnitude);
                worst = Math.Max(worst, d);
                checkedRows++;
                if (d > 1e-5) bad++;
                if (Math.Abs(f.MetS - 1700) < 2.6)
                {
                    holdShown = ui.Plot.LatestShownRate; holdIcd = ui.Plot.LatestIcdRate;
                    ui.Plot.RedrawNow();
                    scale[0] = ui.Plot.ScaleMin; scale[1] = ui.Plot.ScaleMax; scale[2] = ui.Plot.DataMin; scale[3] = ui.Plot.DataMax;
                    haveHoldScale = true;
                }
                if (Math.Abs(f.MetS - 200) < 2.6)
                {
                    ui.Plot.RedrawNow();
                    scale[4] = ui.Plot.ScaleMin; scale[5] = ui.Plot.ScaleMax; scale[6] = ui.Plot.DataMin; scale[7] = ui.Plot.DataMax;
                    haveSpinScale = true;
                }
            }
            AxisConvention.Arrow[] a = AxisConvention.BodyArrows;
            bool hold = Math.Abs(holdIcd.y + 0.0635f) < 1e-4f && Math.Abs(holdIcd.x) < 1e-4f && Math.Abs(holdIcd.z) < 1e-4f;
            bool aboutY = a[1].Label == "Y" && Math.Abs(holdShown.y - 0.0635f) < 1e-4f && Math.Abs(holdShown.x) < 1e-4f && Math.Abs(holdShown.z) < 1e-4f;
            AxisConvention.Use(shownBefore);
            var sb = new StringBuilder();
            sb.AppendLine("LP3  TEST 13 - spin-rate plot equals attitude.rate_body_deg_s (G10)");
            sb.AppendLine(F("  rows plotted and compared with the CSV: {0}; differing: {1}; largest difference {2:0.0000000} deg/s", checkedRows, bad, worst));
            sb.AppendLine(F("  nadir hold (met 1700 s), ICD body axes: X {0:+0.0000;-0.0000} Y {1:+0.0000;-0.0000} Z {2:+0.0000;-0.0000} deg/s (expected 0, -0.0635, 0)  {3}",
                holdIcd.x, holdIcd.y, holdIcd.z, hold ? "ok" : "DIFFERS"));
            sb.AppendLine(F("  the same moment as labelled on the plot ({0}): about {1} {2:+0.0000;-0.0000}, about {3} {4:+0.0000;-0.0000}, about {5} {6:+0.0000;-0.0000}",
                AxisConvention.Name, a[0].Label, holdShown.x, a[1].Label, holdShown.y, a[2].Label, holdShown.z));
            sb.AppendLine("  client's names: the nadir spin is +0.0635 deg/s about Y (the solar-panel axis), 0 about X and Z  " + (aboutY ? "ok" : "DIFFERS"));
            // auto-scale: every plotted value inside the axis, span at least the minimum, and not much wider than the data
            Func<int, string, bool> scaleOk = (k, what) =>
            {
                float lo = scale[k], hi = scale[k + 1], dlo = scale[k + 2], dhi = scale[k + 3];
                float span = hi - lo, need = Mathf.Max(dhi - dlo, RatePlotPanel.MinSpanDegS);
                bool inside = dlo >= lo - 1e-6f && dhi <= hi + 1e-6f;
                bool tight = span >= RatePlotPanel.MinSpanDegS - 1e-6f && span <= need * 1.25f + 1e-6f;
                sb.AppendLine(F("  auto-scale, {0}: data {1:+0.0000;-0.0000} to {2:+0.0000;-0.0000} deg/s, axis {3:+0.0000;-0.0000} to {4:+0.0000;-0.0000} (span {5:0.0000}, minimum {6:0.00})  {7}",
                    what, dlo, dhi, lo, hi, span, RatePlotPanel.MinSpanDegS, inside && tight ? "ok" : (inside ? "TOO WIDE/NARROW" : "DATA OUTSIDE")));
                return inside && tight;
            };
            bool scaled = haveHoldScale && haveSpinScale && scaleOk(0, "nadir hold met 1700 s") & scaleOk(4, "detumble met 200 s");
            float sMin, sMax;
            RatePlotPanel.AutoScale(0.0635f, 0.0635f, out sMin, out sMax);
            bool minSpan = Math.Abs((sMax - sMin) - RatePlotPanel.MinSpanDegS) < 1e-6f && sMin < 0.0635f && sMax > 0.0635f;
            sb.AppendLine(F("  constant rate 0.0635 deg/s alone: axis {0:0.0000} to {1:0.0000} (the minimum span, centred on the value)  {2}", sMin, sMax, minSpan ? "ok" : "DIFFERS"));
            sb.AppendLine("  readout under the plot: " + ui.Plot.ReadoutText);
            sb.AppendLine("  criterion: every row equal, nadir hold 0.0635 deg/s about body Y (ICD and client), Y axis auto-scaled around the data  ->  "
                + Verdict(bad == 0 && hold && aboutY && scaled && minSpan));
            report = sb.ToString();
        }

        // ------------------------------------------------------------------ test 14

        void RunVrViews()
        {
            string why = NeedViz();
            if (why == null && cameraRig == null) why = "Assign 'Camera Rig'.";
            if (why == null && csv5s == null) why = "Assign 'Csv5s' (sample_vr_frames.csv).";
            if (why != null) { report = "LP4  TEST 14 - " + why; return; }
            XrSession xr = XrSession.Instance;
            if (!XrSession.HeadsetLike || xr.Rig == null)
            {
                report = "LP4  TEST 14 - VR viewpoints: SKIPPED in the desktop view.\n" +
                         "  Run it in the headset, or with EOSAT1 > Dev > Simulate headset ticked before pressing Play.";
                return;
            }

            if (frames5Cache == null) frames5Cache = LoadFrames(csv5s);
            double[] checkpoints = { 0, 200, 400, 700, 900, 1500, 2500 };
            int savedView = cameraRig.CurrentIndex;
            var sb = new StringBuilder();
            sb.AppendLine("LP4  TEST 14 - VR viewpoints (G4; DC1, DC16, DC17), mode " + xr.CurrentMode);
            sb.AppendLine("  each view is entered at each checkpoint; then the next frame (5 s later) is applied without re-entering it");
            int good = 0, total = 0;
            bool neverTurned = true, bodyFollows = true, towardsSpaceFollows = true;
            for (int v = 0; v < CameraRig.ViewNames.Length; v++)
            {
                double worstAim = 0, worstDist = 0, worstTurn = 0;
                cameraRig.SetView(v);
                bool bodyV = cameraRig.IsBodyFixed, followV = cameraRig.FollowsOrbit;   // depends on the ride switch (30 Nov 2026)
                foreach (double met in checkpoints)
                {
                    StateFrame f = ByMet(frames5Cache, met);
                    cameraRig.SetView(v);
                    cameraRig.ForceHeadsetSnap();
                    viz.ApplyFrame(f, FrameBuffer.ToPose(f));

                    // where "level ahead" is for the user: the rig turned by the head's yaw only
                    Quaternion level = xr.Rig.rotation * Quaternion.Euler(0f, xr.Head.localEulerAngles.y, 0f);
                    Vector3 toCraft = viz.spacecraft.position - xr.Head.position;
                    double aim = AngleDeg(level * Vector3.forward, toCraft);
                    double dist = Math.Abs(toCraft.magnitude - cameraRig.distance);
                    worstAim = Math.Max(worstAim, aim);
                    worstDist = Math.Max(worstDist, dist);
                    total++;
                    if (aim <= 1.0 && dist <= 0.01) good++;

                    // the next frame: world-fixed views must leave the rig exactly where it is
                    Quaternion before = xr.Rig.rotation;
                    Vector3 bodyDirBefore = Quaternion.Inverse(viz.spacecraft.rotation) * (xr.Head.position - viz.spacecraft.position);
                    StateFrame next = ByMet(frames5Cache, met + 5);
                    viz.ApplyFrame(next, FrameBuffer.ToPose(next));
                    double turn = Quaternion.Angle(before, xr.Rig.rotation);
                    if (bodyV)
                    {
                        Vector3 bodyDirAfter = Quaternion.Inverse(viz.spacecraft.rotation) * (xr.Head.position - viz.spacecraft.position);
                        if (AngleDeg(bodyDirBefore, bodyDirAfter) > 0.05) bodyFollows = false;
                    }
                    else if (followV)
                    {
                        // the steady Facing Earth / Facing space / Default views follow the orbit (27 Nov 2026): a slow glide, the spacecraft still straight ahead
                        Quaternion lvl = xr.Rig.rotation * Quaternion.Euler(0f, xr.Head.localEulerAngles.y, 0f);
                        double aimAfter = AngleDeg(lvl * Vector3.forward, viz.spacecraft.position - xr.Head.position);
                        worstTurn = Math.Max(worstTurn, turn);
                        if (turn > 0.6 || aimAfter > 1.0) towardsSpaceFollows = false;      // the orbit turns 0.32 deg in 5 s
                    }
                    else
                    {
                        worstTurn = Math.Max(worstTurn, turn);
                        if (turn > 0.001) neverTurned = false;
                    }
                }
                sb.AppendLine(F("  view {0}: spacecraft within {1:0.000} deg of straight ahead, distance off by {2:0.0000} m{3}", CameraRig.ViewNames[v], worstAim, worstDist,
                    bodyV ? "; viewer stays fixed to the spacecraft: " + (bodyFollows ? "yes" : "NO")
                    : followV ? F("; follows the orbit: glided {0:0.000} deg in 5 s, spacecraft still ahead: {1}", worstTurn, towardsSpaceFollows ? "yes" : "NO")
                                                 : F("; user turned between frames: {0:0.0000} deg", worstTurn)));
            }

            // adjustable distance (DC16, DC17)
            float savedDistance = cameraRig.distance;
            cameraRig.SetView(0);
            cameraRig.ChangeDistance(-100f);
            float min = cameraRig.distance;
            cameraRig.ChangeDistance(100f);
            float max = cameraRig.distance;
            cameraRig.distance = savedDistance;
            bool distOk = Mathf.Approximately(min, CameraRig.MinDistance) && Mathf.Approximately(max, CameraRig.MaxDistance);
            sb.AppendLine(F("  distance limits: {0:0.0} m to {1:0.0} m  {2}", min, max, distOk ? "ok" : "WRONG"));

            cameraRig.SetView(savedView);
            cameraRig.ForceHeadsetSnap();
            bool pass = good == total && neverTurned && bodyFollows && towardsSpaceFollows && distOk;
            sb.AppendLine(F("  criterion: spacecraft straight ahead (1 deg, 1 cm) in {0} of {1} placements, user never turned in the world-fixed views, "
                + "fixed view follows the spacecraft, Towards space glides with the orbit (under 0.6 deg in 5 s)  ->  {2}", good, total, Verdict(pass)));
            sb.AppendLine("  Not covered here: comfort itself, and real head tracking. Those need a person in the headset.");
            report = sb.ToString();
        }

        // ------------------------------------------------------------------ test 15 and the VR part of test 7

        void RunTextTable()
        {
            int keys = 0, missing = 0;
            var sb = new StringBuilder();
            sb.AppendLine("LP5  TEST 15 - interface texts in English and French (N1)");
            foreach (string key in Loc.Keys)
            {
                keys++;
                if (string.IsNullOrWhiteSpace(Loc.English(key)) || string.IsNullOrWhiteSpace(Loc.FrenchText(key)))
                {
                    missing++;
                    sb.AppendLine("    missing: " + key);
                }
            }
            sb.AppendLine(F("  texts: {0}; without both languages: {1}  ->  {2}", keys, missing, Verdict(missing == 0)));
            sb.AppendLine("  The French wording is a draft and still needs a person to review it.");
            report = sb.ToString();
        }

        // ------------------------------------------------------------------ test 18

        // the power block printed in ICD issue 2, section 5a (with all six faces filled in)
        const string IcdPowerBlock =
            ",\"power\":{\"bus_voltage_v\":30.4,\"generated_w\":61.8,\"consumed_w\":38.2,\"net_w\":23.6," +
            "\"wings\":{\"wing_py\":{\"current_a\":0.86,\"power_w\":26.1,\"deployed\":true},\"wing_my\":{\"current_a\":0.86,\"power_w\":26.1,\"deployed\":true},\"sada_angle_deg\":-48.2}," +
            "\"body_faces\":{\"px\":{\"current_a\":0.0,\"power_w\":0.0},\"mx\":{\"current_a\":0.0,\"power_w\":0.0},\"py\":{\"current_a\":0.0,\"power_w\":0.0}," +
            "\"my\":{\"current_a\":0.0,\"power_w\":0.0},\"pz\":{\"current_a\":0.0,\"power_w\":0.0},\"mz\":{\"current_a\":0.31,\"power_w\":9.6}}," +
            "\"strings\":{\"a\":{\"voltage_v\":28.2,\"current_a\":1.05,\"enabled\":true},\"b\":{\"voltage_v\":28.2,\"current_a\":1.0,\"enabled\":true}}," +
            "\"battery\":{\"soc_pct\":74.6,\"voltage_v\":31.1,\"current_a\":0.76,\"charging\":true,\"temp_c\":15.2},\"load_shed_stage\":0}," +
            "\"x_future_field\":{\"note\":\"ignore fields you do not know\"}}";

        void RunIssue2()
        {
            var sb = new StringBuilder();
            sb.AppendLine("LP3  TEST 18 - ICD issue 2: fixed flaps, power block, DO NOT USE fields (DC14, DC15, DC33)");
            bool all = true;

            // 1. fixed flaps: hinge angle = 90 x deploy fraction (section 6b)
            SpacecraftModel sm = viz != null ? viz.spacecraftModel : FindAnyObjectByType<SpacecraftModel>();
            if (sm == null) { sb.AppendLine("  flap angle: no SpacecraftModel in the scene  ->  FAIL"); all = false; }
            else
            {
                bool angleOk = Mathf.Abs(sm.WingDeployedAngle - 90f) < 0.01f;
                all &= angleOk;
                sb.AppendLine(F("  deployed hinge angle in the scene: {0:0.#} deg (must be 90)  ->  {1}", sm.WingDeployedAngle, Verdict(angleOk)));
                foreach (float k in new[] { 0f, 0.43f, 1f })
                    sb.AppendLine(F("    fraction {0:0.00} -> hinge {1:0.0} deg (ICD: {2:0.0})", k, k * sm.WingDeployedAngle, 90f * k));
                sb.AppendLine("  Still to check by eye: at 90 deg each wing is level with the top (zenith) deck, cells facing zenith,");
                sb.AppendLine("  on the side away from the camera; compare with 'python3 vr_test.py watch' (flaps +Y / -Y deg).");
            }

            // 2. the ICD example frame with and without the channel-2 power block
            StateFrame plain, powered;
            string e1, e2;
            ParseKind k1 = FrameParser.Parse(IcdExampleLine, out plain, out e1);
            string poweredLine = IcdExampleLine.Substring(0, IcdExampleLine.Length - 1) + IcdPowerBlock;
            ParseKind k2 = FrameParser.Parse(poweredLine, out powered, out e2);
            bool parsedOk = k1 == ParseKind.State && k2 == ParseKind.State;
            all &= parsedOk;
            sb.AppendLine(F("  ICD example frame parses with deploy.sada_angle_deg in it: {0}; with power block + unknown field: {1}  ->  {2}",
                k1, k2, Verdict(parsedOk)));
            if (parsedOk)
            {
                bool noPowerOnCh1 = plain.Power == null;
                PowerData p = powered.Power;
                bool valuesOk = p != null && Mathf.Abs(p.GeneratedW - 61.8f) < 1e-3f && Mathf.Abs(p.ConsumedW - 38.2f) < 1e-3f
                    && p.HasWings && Mathf.Abs(p.WingPyW - 26.1f) < 1e-3f && Mathf.Abs(p.WingMyW - 26.1f) < 1e-3f
                    && p.HasBattery && Mathf.Abs(p.BatterySocPct - 74.6f) < 1e-3f && p.BatteryCharging && p.LoadShedStage == 0;
                bool sameScene = plain.Seq == powered.Seq && plain.QBodyToEci == powered.QBodyToEci && plain.PosEciKm == powered.PosEciKm
                    && plain.WingPy.Fraction == powered.WingPy.Fraction && plain.WingMy.Fraction == powered.WingMy.Fraction
                    && plain.Antenna.State == powered.Antenna.State && plain.InEclipse == powered.InEclipse;
                all &= noPowerOnCh1 && valuesOk && sameScene;
                sb.AppendLine(F("  channel-1 frame has no power data: {0}", Verdict(noPowerOnCh1)));
                sb.AppendLine(F("  power read: generated {0:0.0} W, used {1:0.0} W, wing +Y {2:0.0} W, wing -Y {3:0.0} W, battery {4:0.0} %  ->  {5}",
                    p != null ? p.GeneratedW : 0f, p != null ? p.ConsumedW : 0f, p != null ? p.WingPyW : 0f, p != null ? p.WingMyW : 0f,
                    p != null ? p.BatterySocPct : 0f, Verdict(valuesOk)));
                sb.AppendLine(F("  everything else in the frame is the same with or without the power block: {0}", Verdict(sameScene)));
            }
            sb.AppendLine(F("  overall  ->  {0}", Verdict(all)));
            report = sb.ToString();
        }

        void AppendVrContrast(StringBuilder sb)
        {
            sb.AppendLine("  VR panels (opaque, so the scene behind does not matter):");
            float worst = float.MaxValue;
            foreach (var pair in VrUi.ColorPairs)
            {
                float ratio = VrUi.ContrastRatio(pair.text, pair.background);
                worst = Mathf.Min(worst, ratio);
                sb.AppendLine(F("    {0}: {1:0.0}:1", pair.name, ratio));
            }
            sb.AppendLine(F("  VR panels, lowest ratio {0:0.0}:1 (acceptable >= 4.5:1, ideal >= 7:1)  ->  {1}", worst, worst >= 4.5f ? "PASS" : "FAIL"));
        }

        // ------------------------------------------------------------------ test 16

        IEnumerator RunTimeControls(StringBuilder outText)
        {
            var sb = new StringBuilder();
            sb.AppendLine("LP2  TEST 16 - time controls on a recorded file (G8; DC11)");
            PlaybackController pb = FindAnyObjectByType<PlaybackController>();
            if (viz == null || pb == null)
            {
                sb.AppendLine("  SKIPPED: needs the VizController and the PlaybackController.");
                outText.Append(sb);
                yield break;
            }
            // Design Day: the build normally runs on the cloud WebSocket. Switch to the sample file for this test and
            // put the configured source back afterwards (see the end of the routine), so Test 16 runs in any build.
            VizController.SourceKind kindBefore = viz.sourceKind;
            bool switched = !(viz.Source is CsvFrameSource);
            if (switched)
            {
                viz.sourceKind = VizController.SourceKind.CsvFile;
                IFrameSource csvSrc = viz.MakeConfiguredSource();
                if (csvSrc == null)
                {
                    viz.sourceKind = kindBefore;
                    sb.AppendLine("  SKIPPED: the sample file is not assigned in the scene, so the data source could not be switched to it.");
                    outText.Append(sb);
                    yield break;
                }
                viz.UseSource(csvSrc);
                sb.AppendLine("  data source was " + kindBefore + ": switched to the sample file for this test, restored afterwards");
                yield return new WaitForSecondsRealtime(1.5f);
            }
            viz.Unfreeze();
            int ok = 0, total = 0;
            Action<string, bool> check = (name, good) => { total++; if (good) ok++; sb.AppendLine("  " + name + "  " + (good ? "ok" : "FAIL")); };

            pb.Resume();
            yield return new WaitForSecondsRealtime(0.6f);
            int transitions = viz.HealthTransitions.Count;

            pb.Pause();
            yield return new WaitForSecondsRealtime(0.3f);
            int at = pb.Index;
            yield return new WaitForSecondsRealtime(3.5f);          // longer than the 2 s "stale" limit
            check(F("pause: held on point {0} for 3.5 s, no data warning (health {1})", at, viz.Health.Level),
                pb.IsPaused && pb.Index == at && viz.Health.Level == HealthLevel.Ok && viz.HealthTransitions.Count == transitions);

            pb.Step(1);
            yield return new WaitForSecondsRealtime(0.3f);
            check(F("step forward while paused: point {0} -> {1}", at, pb.Index), pb.Index == at + 1);
            pb.Step(-3);
            yield return new WaitForSecondsRealtime(0.3f);
            check(F("step back 3 while paused: -> {0}", pb.Index), pb.Index == Math.Max(0, at - 2));

            pb.Seek01(0.5f);
            yield return new WaitForSecondsRealtime(0.3f);
            check(F("scrub to the middle: point {0} of {1}", pb.Index, pb.Count), Math.Abs(pb.Index - (pb.Count - 1) / 2) <= 1 && pb.IsPaused);
            StateFrame mid = viz.CurrentFrame;
            yield return new WaitForSecondsRealtime(1.2f);
            check("display shows the scrubbed moment", viz.CurrentFrame != null && mid != null && viz.CurrentFrame.Seq == mid.Seq);

            int skip = pb.PointsForSeconds(60.0);
            pb.Step(skip);
            yield return new WaitForSecondsRealtime(0.3f);
            check(F("skip 1 minute = {0} points: met {1:0} -> {2:0} s", skip, mid != null ? mid.MetS : 0, viz.CurrentFrame.MetS),
                mid != null && Math.Abs(viz.CurrentFrame.MetS - mid.MetS - 60.0) < 0.5);

            double s0 = pb.Speed;
            pb.ChangeSpeed(1);
            double s1 = pb.Speed;
            pb.ChangeSpeed(-1);
            pb.ChangeSpeed(-1);
            double s2 = pb.Speed;
            pb.ChangeSpeed(1);
            check(F("speed: x{0} -> x{1} -> x{2}", s0, s1, s2), s1 > s0 && s2 < s0 && pb.Speed == s0);

            pb.Resume();
            yield return new WaitForSecondsRealtime(1.0f);
            check(F("resume: playing on from point {0}", pb.Index), !pb.IsPaused && pb.Index > (pb.Count - 1) / 2);

            pb.Restart();
            yield return new WaitForSecondsRealtime(0.6f);
            check(F("restart: at point {0}, playing", pb.Index), !pb.IsPaused && pb.Index < 12);

            check("no data warning at any time during the test", viz.HealthTransitions.Count == transitions);
            sb.AppendLine(F("  criterion: every control does what it says, and a user pause never raises the data warning  ->  {0} of {1}  {2}", ok, total, Verdict(ok == total)));
            sb.AppendLine("  (Test 8 still checks the other half: when the feed really stops, the warning must appear.)");
            if (switched)
            {
                viz.sourceKind = kindBefore;
                IFrameSource back = viz.MakeConfiguredSource();
                if (back != null) viz.UseSource(back);
                sb.AppendLine("  data source restored: " + (viz.Source != null ? viz.Source.Description : kindBefore.ToString()));
            }
            outText.Append(sb);
        }

        // ------------------------------------------------------------------ test 17

        IEnumerator RunLiveLink(StringBuilder outText, bool webSocket)
        {
            var sb = new StringBuilder();
            sb.AppendLine("LP2  TEST 17" + (webSocket ? " (WebSocket)" : " (TCP)") + " - live link, recording and replay (G8, G9; DC8, DC10, DC11, DC12, DC31, DC34)");
            PlaybackController pb = FindAnyObjectByType<PlaybackController>();
            SessionRecorder rec = FindAnyObjectByType<SessionRecorder>();
            if (viz == null || pb == null || rec == null || csv1s == null)
            {
                sb.AppendLine("  SKIPPED: needs VizController, PlaybackController, SessionRecorder and 'Csv1s'.");
                outText.Append(sb);
                yield break;
            }

            int port = webSocket ? 8138 : 8137;
            var rowsSource = new CsvFrameSource(csv1s.text, 1.0, false);
            var feed = new LoopbackFeed(port, rowsSource.JsonRows, 10.0) { WebSocket = webSocket };
            string startError = feed.Start();
            if (startError != null)
            {
                sb.AppendLine("  SKIPPED: could not open 127.0.0.1:" + port + " (" + startError + ")");
                outText.Append(sb);
                yield break;
            }
            string address = webSocket ? "ws://127.0.0.1:" + port + "/vr" : "127.0.0.1:" + port;
            sb.AppendLine("  a feed inside the Editor serves the 1 s sample rows on " + address + " at 10 frames/s, in the wire format"
                + (webSocket ? " (one JSON object per WebSocket text message)" : ""));

            int ok = 0, total = 0;
            Action<string, bool> check = (name, good) => { total++; if (good) ok++; sb.AppendLine("  " + name + "  " + (good ? "ok" : "FAIL")); };
            bool recordWas = rec.recordLiveSessions;
            rec.recordLiveSessions = true;
            viz.Unfreeze();
            viz.UseSource(webSocket ? (IFrameSource)new WsFrameSource("ws://127.0.0.1:" + port + "/vr") : new TcpFrameSource("127.0.0.1", port));
            try
            {
                // ---- connect
                float t0 = Time.unscaledTime;
                while (viz.Source.FramesReceived < 20 && Time.unscaledTime - t0 < 12f) yield return null;
                check(F("connected and receiving: {0} frames after {1:0.0} s", viz.Source.FramesReceived, Time.unscaledTime - t0), viz.Source.FramesReceived >= 20);
                yield return new WaitForSecondsRealtime(1.5f);
                check(F("status line sent back to the server (ICD section 7): {0} received", feed.StatusLines), feed.StatusLines >= 1);
                check("health Ok while the feed runs", viz.Health.Level == HealthLevel.Ok);
                DateTime firstSim = pb.LiveTimeline.Count > 0 ? pb.LiveTimeline[0].SimTimeUtc : DateTime.MinValue;

                // ---- review of a live feed
                pb.Pause();
                yield return new WaitForSecondsRealtime(0.2f);
                long seqHeld = viz.CurrentFrame.Seq;
                long framesBefore = viz.Source.FramesReceived;
                yield return new WaitForSecondsRealtime(3.0f);
                check(F("pause on live: display held on seq {0} for 3 s while {1} more frames arrived; no warning", seqHeld, viz.Source.FramesReceived - framesBefore),
                    pb.IsPaused && pb.CanGoLive && viz.CurrentFrame.Seq == seqHeld && viz.Source.FramesReceived > framesBefore + 10 && viz.Health.Level == HealthLevel.Ok);
                int idx = pb.Index;
                pb.Step(-5);
                yield return null;
                check(F("step back 5 in review: point {0} -> {1}", idx, pb.Index), pb.Index == idx - 5 && viz.CurrentFrame == pb.LiveTimeline[pb.Index]);
                pb.Seek01(0f);
                yield return null;
                check("scrub to the start of the session", pb.Index == 0 && viz.CurrentFrame == pb.LiveTimeline[0]);
                pb.Resume();
                yield return new WaitForSecondsRealtime(1.0f);
                check(F("play in review: moved on to point {0}", pb.Index), pb.Index > 3 && pb.CanGoLive);
                pb.GoLive();
                yield return new WaitForSecondsRealtime(0.3f);
                check("back to live: newest frame on screen", pb.AtLive && viz.CurrentFrame == viz.Buffer.Latest);

                // ---- bad input (what vr_stub.py --chaos does)
                long badBefore = viz.Source.BadLines;
                feed.Inject("{\"type\":\"state\",\"seq\":");                                 // truncated line
                feed.Inject("this is not json at all");
                feed.Inject("{\"type\":\"state\",\"seq\":1,\"sim_time\":\"not a date\"}");   // right shape, wrong content
                feed.Inject("{\"type\":\"something_new\",\"value\":42}");                    // unknown message type: must be ignored
                feed.Inject("{\"type\":\"state\",\"x\":\"" + new string('A', 6000) + "\"}"); // very long line
                yield return new WaitForSecondsRealtime(1.0f);
                long framesAfterBad = viz.Source.FramesReceived;
                yield return new WaitForSecondsRealtime(0.5f);
                check(F("5 bad lines sent: {0} counted as bad, unknown type ignored, frames keep arriving", viz.Source.BadLines - badBefore),
                    viz.Source.BadLines - badBefore == 4 && viz.Source.FramesReceived > framesAfterBad);

                // ---- data loss and recovery (DC11, DC31)
                feed.Silent = true;
                float lost = Time.unscaledTime;
                while (viz.Health.Level != HealthLevel.Stale && Time.unscaledTime - lost < 8f) yield return null;
                float warnDelay = Time.unscaledTime - lost;
                check(F("feed goes silent: warning after {0:0.00} s (limit 5 s)", warnDelay), viz.Health.Level == HealthLevel.Stale && warnDelay <= WarningLimitSeconds);
                yield return new WaitForSecondsRealtime(1.0f);
                feed.Silent = false;
                float back = Time.unscaledTime;
                while ((viz.Health.StatusWord & HealthMonitor.DataFresh) == 0 && Time.unscaledTime - back < 8f) yield return null;
                float recover = Time.unscaledTime - back;
                check(F("feed returns: data fresh again after {0:0.00} s (limit 5 s)", recover), (viz.Health.StatusWord & HealthMonitor.DataFresh) != 0 && recover <= WarningLimitSeconds);

                // ---- dropped connection and automatic reconnect (ICD rule 4)
                long beforeDrop = viz.Source.FramesReceived;
                feed.DropClient();
                float drop = Time.unscaledTime;
                yield return new WaitForSecondsRealtime(0.5f);
                while (viz.Source.FramesReceived <= beforeDrop + 5 && Time.unscaledTime - drop < 10f) yield return null;
                float reconnect = Time.unscaledTime - drop;
                check(F("connection dropped by the server: receiving again after {0:0.0} s (limit 5 s)", reconnect), viz.Source.FramesReceived > beforeDrop + 5 && reconnect <= WarningLimitSeconds);

                // ---- the recording holds exactly the frames received, and replays
                feed.Silent = true;
                yield return new WaitForSecondsRealtime(0.6f);
                long received = viz.Source.FramesReceived;
                long written = rec.FramesWritten;
                string file = rec.CurrentFile;
                check(F("recording: {0} frames received, {1} written to {2}", received, written, Path.GetFileName(file)), received == written && written > 100);
                bool opened = pb.OpenRecording(file);          // this also closes the recording file
                yield return new WaitForSecondsRealtime(1.5f);
                var replay = viz.Source as CsvFrameSource;
                check(F("replay of the recording: {0} frames in the file, first one at the same simulator time", replay != null ? replay.RowCount : 0),
                    opened && replay != null && replay.RowCount == written && firstSim != DateTime.MinValue);
                pb.Seek01(0f);
                yield return new WaitForSecondsRealtime(0.4f);
                check("replay starts on the first recorded moment", viz.CurrentFrame != null && viz.CurrentFrame.SimTimeUtc == firstSim);
                pb.Seek01(1f);
                yield return new WaitForSecondsRealtime(2.6f);
                check("end of the recording is not treated as lost data", viz.Health.Level == HealthLevel.Ok);
            }
            finally
            {
                feed.Stop();
                rec.recordLiveSessions = recordWas;
                pb.BackToConfiguredSource();
            }
            sb.AppendLine(F("  criterion: all steps ok, no exception  ->  {0} of {1}  {2}", ok, total, Verdict(ok == total)));
            sb.AppendLine("  This is the automatic version. The 10-minute run against the real test kit is still:  python vr_stub.py --chaos");
            outText.Append(sb);
        }
    }

    /// <summary>
    /// A very small stand-in for the simulator, used by Test 17 only: a server on 127.0.0.1 that sends a hello and then
    /// state lines at a fixed rate, counts the status lines sent back, and can misbehave on request (extra lines,
    /// silence, dropping the client). With WebSocket = true it speaks a minimal RFC 6455 WebSocket (text messages,
    /// one JSON object each, as vr_stub.py and wss://ops.c2o.live/vr do) instead of newline-delimited TCP.
    /// </summary>
    public class LoopbackFeed
    {
        const string WsGuid = "258EAFA5-E914-47DA-95CA-C5AB0DC85B11";
        readonly int port;
        readonly IList<string> rows;
        readonly int intervalMs;
        readonly ConcurrentQueue<string> injected = new ConcurrentQueue<string>();
        TcpListener listener;
        Thread thread;
        volatile bool running, dropRequested;
        int statusLines;

        public volatile bool Silent;
        public bool WebSocket;
        public int StatusLines { get { return statusLines; } }

        public LoopbackFeed(int port, IList<string> rows, double framesPerSecond)
        {
            this.port = port;
            this.rows = rows;
            intervalMs = Math.Max(5, (int)(1000.0 / framesPerSecond));
        }

        /// <summary>Returns null when listening, otherwise the reason it could not start.</summary>
        public string Start()
        {
            try
            {
                listener = new TcpListener(IPAddress.Loopback, port);
                listener.Start();
            }
            catch (Exception e) { return e.Message; }
            running = true;
            thread = new Thread(Run) { IsBackground = true, Name = "EOSAT1-LoopbackFeed" };
            thread.Start();
            return null;
        }

        public void Inject(string line) { injected.Enqueue(line); }
        public void DropClient() { dropRequested = true; }

        public void Stop()
        {
            running = false;
            try { listener.Stop(); } catch (Exception) { }
            if (thread != null) thread.Join(500);
        }

        void Run()
        {
            int next = 0;
            var incoming = new List<byte>();
            var buffer = new byte[4096];
            while (running)
            {
                TcpClient client = null;
                try
                {
                    if (!listener.Pending()) { Thread.Sleep(20); continue; }
                    client = listener.AcceptTcpClient();
                    client.NoDelay = true;
                    NetworkStream s = client.GetStream();
                    incoming.Clear();
                    if (WebSocket && !Handshake(s)) continue;
                    Send(s, "{\"type\":\"hello\",\"schema\":\"smo-vr/1\",\"source\":\"eosat1-loopback-test\",\"max_rate_hz\":10}");
                    dropRequested = false;
                    while (running && !dropRequested)
                    {
                        while (s.DataAvailable)
                        {
                            int n = s.Read(buffer, 0, buffer.Length);
                            if (n <= 0) break;
                            for (int i = 0; i < n; i++) incoming.Add(buffer[i]);
                        }
                        foreach (string msg in WebSocket ? ReadWsMessages(incoming, s) : ReadLines(incoming))
                            if (msg.Contains("\"status\"")) Interlocked.Increment(ref statusLines);

                        string extra;
                        while (injected.TryDequeue(out extra)) Send(s, extra);
                        if (!Silent)
                        {
                            Send(s, rows[next % rows.Count]);
                            next++;
                        }
                        Thread.Sleep(intervalMs);
                    }
                }
                catch (Exception)
                {
                    // the client went away, or the listener was stopped: wait for the next client
                }
                finally
                {
                    if (client != null) client.Close();
                }
            }
        }

        static List<string> ReadLines(List<byte> incoming)
        {
            var lines = new List<string>();
            int nl;
            while ((nl = incoming.IndexOf((byte)'\n')) >= 0)
            {
                lines.Add(Encoding.UTF8.GetString(incoming.GetRange(0, nl).ToArray()));
                incoming.RemoveRange(0, nl + 1);
            }
            return lines;
        }

        /// <summary>Client-to-server frames are masked (RFC 6455 section 5.3). Text messages are returned; ping is answered.</summary>
        static List<string> ReadWsMessages(List<byte> b, NetworkStream s)
        {
            var msgs = new List<string>();
            while (b.Count >= 2)
            {
                int opcode = b[0] & 0x0F;
                bool masked = (b[1] & 0x80) != 0;
                long len = b[1] & 0x7F;
                int pos = 2;
                if (len == 126) { if (b.Count < 4) break; len = (b[2] << 8) | b[3]; pos = 4; }
                else if (len == 127) { if (b.Count < 10) break; len = 0; for (int i = 0; i < 8; i++) len = (len << 8) | b[2 + i]; pos = 10; }
                int maskAt = pos;
                if (masked) pos += 4;
                if (b.Count < pos + len) break;
                var payload = new byte[len];
                for (int i = 0; i < len; i++) payload[i] = (byte)(b[pos + i] ^ (masked ? b[maskAt + (i % 4)] : 0));
                b.RemoveRange(0, pos + (int)len);
                if (opcode == 0x1) msgs.Add(Encoding.UTF8.GetString(payload));
                else if (opcode == 0x9) WriteFrame(s, 0xA, payload);           // ping -> pong
                else if (opcode == 0x8) throw new IOException("client closed");
            }
            return msgs;
        }

        static bool Handshake(NetworkStream s)
        {
            var head = new StringBuilder();
            var one = new byte[1];
            s.ReadTimeout = 3000;
            while (!head.ToString().EndsWith("\r\n\r\n"))
            {
                if (s.Read(one, 0, 1) <= 0 || head.Length > 8192) return false;
                head.Append((char)one[0]);
            }
            s.ReadTimeout = Timeout.Infinite;
            string key = null;
            foreach (string line in head.ToString().Split(new[] { "\r\n" }, StringSplitOptions.None))
                if (line.StartsWith("Sec-WebSocket-Key:", StringComparison.OrdinalIgnoreCase)) key = line.Substring(18).Trim();
            if (key == null) return false;
            string accept;
            using (var sha = System.Security.Cryptography.SHA1.Create())
                accept = Convert.ToBase64String(sha.ComputeHash(Encoding.ASCII.GetBytes(key + WsGuid)));
            byte[] reply = Encoding.ASCII.GetBytes("HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Accept: "
                + accept + "\r\n\r\n");
            s.Write(reply, 0, reply.Length);
            return true;
        }

        static void WriteFrame(NetworkStream s, int opcode, byte[] payload)
        {
            var f = new List<byte> { (byte)(0x80 | opcode) };          // FIN + opcode; server frames are not masked
            if (payload.Length < 126) f.Add((byte)payload.Length);
            else if (payload.Length <= 0xFFFF) { f.Add(126); f.Add((byte)(payload.Length >> 8)); f.Add((byte)payload.Length); }
            else { f.Add(127); for (int i = 7; i >= 0; i--) f.Add((byte)((long)payload.Length >> (8 * i))); }
            f.AddRange(payload);
            byte[] bytes = f.ToArray();
            s.Write(bytes, 0, bytes.Length);
        }

        void Send(NetworkStream s, string line)
        {
            if (WebSocket) WriteFrame(s, 0x1, Encoding.UTF8.GetBytes(line));
            else
            {
                byte[] bytes = Encoding.UTF8.GetBytes(line + "\n");
                s.Write(bytes, 0, bytes.Length);
            }
        }
    }
}
