using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace EOSAT1
{
    /// <summary>
    /// Runs the low-fidelity focused tests of the Deliverable D test plan (Excel) inside Unity and writes a
    /// plain-text report to paste into the "Results" column.
    ///
    ///   Test 1  attitude fidelity, nadir and roll      (LP1)   Test 2  Sun and Earth directions   (LP1)
    ///   Test 3  bad input and generic parsing          (LP2)   Test 4  interpolation smoothness   (LP2)
    ///   Test 5  deployment, eclipse, JAMMED states     (LP3)   Test 6  four views                 (LP4)
    ///   Test 7  helper: text contrast + moment buttons (LP5)   Test 8  lost data (pause / resume)  (LP1)
    ///   Test 9  model proportions                      (LP1)
    ///
    /// Every test drives the SAME code the live display uses (VizController.ApplyFrame, FrameParser,
    /// FrameBuffer). Expected values come from plain maths on the raw CSV values, not from AxisConverter.
    /// </summary>
    public partial class LpTestRunner : MonoBehaviour
    {
        [Header("Wiring")]
        public VizController viz;
        public CameraRig cameraRig;
        [Tooltip("sample_vr_frames.csv (one row every 5 s)")]
        public TextAsset csv5s;
        [Tooltip("sample_vr_frames_1s.csv (one row every 1 s, like the real feed)")]
        public TextAsset csv1s;

        // pass criteria from the test plan
        const double AttitudeToleranceDeg = 2.0;
        const double AttitudePassFraction = 0.98;
        const double DirectionToleranceDeg = 2.0;
        const double DirectionIdealDeg = 0.5;
        const double StepMaxDeg = 1.0;
        const double StepMaxKm = 0.5;
        const double ProportionTolerance = 0.05;
        const double FaultHandledFraction = 0.95;
        const double WarningLimitSeconds = 5.0;

        string report = "Press a button to run a test. Results appear here.";
        Vector2 scroll;
        bool collapsed;
        List<StateFrame> frames5Cache;
        readonly List<double> pauseTimes = new List<double>();
        readonly List<double> resumeTimes = new List<double>();

        // ------------------------------------------------------------------ helpers

        static string F(string format, params object[] args)
        {
            return string.Format(CultureInfo.InvariantCulture, format, args);
        }

        List<StateFrame> LoadFrames(TextAsset ta, out int totalRows)
        {
            var src = new CsvFrameSource(ta.text, 1.0, false);   // not started: only used to build the JSON rows
            var list = new List<StateFrame>();
            totalRows = src.JsonRows.Count;
            foreach (string json in src.JsonRows)
            {
                StateFrame f;
                string err;
                if (FrameParser.Parse(json, out f, out err) == ParseKind.State) list.Add(f);
            }
            return list;
        }

        List<StateFrame> LoadFrames(TextAsset ta)
        {
            int total;
            return LoadFrames(ta, out total);
        }

        static List<Dictionary<string, string>> ReadRaw(TextAsset ta)
        {
            var rows = new List<Dictionary<string, string>>();
            string[] header = null;
            foreach (string raw in ta.text.Split('\n'))
            {
                string line = raw.Trim();
                if (line.Length == 0) continue;
                string[] cells = line.Split(',');
                if (header == null) { header = cells; continue; }
                var d = new Dictionary<string, string>();
                for (int i = 0; i < header.Length && i < cells.Length; i++) d[header[i].Trim()] = cells[i].Trim();
                rows.Add(d);
            }
            return rows;
        }

        static StateFrame ByMet(List<StateFrame> frames, double met)
        {
            StateFrame best = null;
            double bestD = double.MaxValue;
            foreach (StateFrame f in frames)
            {
                double d = Math.Abs(f.MetS - met);
                if (d < bestD) { bestD = d; best = f; }
            }
            return best;
        }

        static Dictionary<string, string> RawByMet(List<Dictionary<string, string>> rows, double met)
        {
            Dictionary<string, string> best = null;
            double bestD = double.MaxValue;
            foreach (var r in rows)
            {
                double d = Math.Abs(double.Parse(r["met_s"], CultureInfo.InvariantCulture) - met);
                if (d < bestD) { bestD = d; best = r; }
            }
            return best;
        }

        /// <summary>Angle between two directions in degrees, in double precision (accurate for tiny angles;
        /// Unity's Vector3.Angle has a noise floor of about 0.02 degrees).</summary>
        static double AngleDeg(Vector3 a, Vector3 b)
        {
            double ax = a.x, ay = a.y, az = a.z, bx = b.x, by = b.y, bz = b.z;
            double cx = ay * bz - az * by, cy = az * bx - ax * bz, cz = ax * by - ay * bx;
            double cross = Math.Sqrt(cx * cx + cy * cy + cz * cz);
            double dot = ax * bx + ay * by + az * bz;
            return Math.Atan2(cross, dot) * 180.0 / Math.PI;
        }

        /// <summary>Rotation between two quaternions in degrees, accurate for tiny angles
        /// (Unity's Quaternion.Angle reports 0 below about 0.16 degrees).</summary>
        static double QuatAngleDeg(Quaternion a, Quaternion b)
        {
            double aw = a.w, ax = -a.x, ay = -a.y, az = -a.z;      // conjugate of a
            double bx = b.x, by = b.y, bz = b.z, bw = b.w;
            double w = aw * bw - ax * bx - ay * by - az * bz;
            double x = aw * bx + ax * bw + ay * bz - az * by;
            double y = aw * by - ax * bz + ay * bw + az * bx;
            double z = aw * bz + ax * by - ay * bx + az * bw;
            double v = Math.Sqrt(x * x + y * y + z * z);
            return 2.0 * Math.Atan2(v, Math.Abs(w)) * 180.0 / Math.PI;
        }

        /// <summary>Plain-maths rotation of a body vector by q (x,y,z,w) in the simulator's ECI frame,
        /// then the axis swap (x, z, y) done by hand. Independent of AxisConverter.</summary>
        static Vector3 RefDirUnity(Quaternion q, double vx, double vy, double vz)
        {
            double qx = q.x, qy = q.y, qz = q.z, w = q.w;
            double tx = 2 * (qy * vz - qz * vy), ty = 2 * (qz * vx - qx * vz), tz = 2 * (qx * vy - qy * vx);
            double rx = vx + w * tx + (qy * tz - qz * ty);
            double ry = vy + w * ty + (qz * tx - qx * tz);
            double rz = vz + w * tz + (qx * ty - qy * tx);
            return new Vector3((float)rx, (float)rz, (float)ry);
        }

        static Bounds BoundsOf(Transform root)
        {
            Renderer[] rs = root.GetComponentsInChildren<Renderer>();
            if (rs.Length == 0) return new Bounds(root.position, Vector3.one * 0.1f);
            Bounds b = rs[0].bounds;
            for (int i = 1; i < rs.Length; i++) b.Encapsulate(rs[i].bounds);
            return b;
        }

        string NeedViz()
        {
            if (viz == null) return "Assign 'Viz' (the Controller object) in the LpTestRunner.";
            if (viz.spacecraft == null || viz.earth == null) return "VizController is missing its Spacecraft or Earth slot.";
            return null;
        }

        void Run(Action test)
        {
            bool vizWasEnabled = viz != null && viz.enabled;
            if (viz != null) viz.enabled = false;           // freeze the live display while a test drives the scene
            try { test(); }
            catch (Exception e) { report = "TEST RUNNER ERROR:\n" + e; }
            finally { if (viz != null) viz.enabled = vizWasEnabled; }
        }

        // ------------------------------------------------------------------ tests 1 and 2

        void RunAttitudeAndDirections()
        {
            string why = NeedViz();
            if (why == null && csv5s == null) why = "Assign 'Csv5s' (sample_vr_frames.csv).";
            if (why == null && viz.sunLight == null) why = "VizController needs its Sun Light slot.";
            if (why != null) { report = why; return; }

            List<StateFrame> frames = LoadFrames(csv5s);
            Transform sc = viz.spacecraft;
            int n = 0, within2 = 0, within1 = 0, nadirN = 0, rollN = 0;
            double worstAtt = 0, worstSun = 0, worstEarth = 0, worstNadir = 0;
            double rollMin = 1e9, rollMax = -1e9;
            double[] spotT = { 0, 2500, 4000 };
            var spot = new StringBuilder();
            double spotWorstSun = 0, spotWorstEarth = 0;
            var log = new StringBuilder("seq,met_s,attitude_error_deg,camera_face_vs_earth_deg,sun_error_deg,earth_error_deg\n");

            foreach (StateFrame f in frames)
            {
                ScenePose p = FrameBuffer.ToPose(f);
                viz.ApplyFrame(f, p);

                // Test 1: rotation of the three body axes against plain maths
                double a = Math.Max(
                    AngleDeg(sc.rotation * Vector3.right, RefDirUnity(f.QBodyToEci, 1, 0, 0)),
                    Math.Max(
                        AngleDeg(sc.rotation * Vector3.forward, RefDirUnity(f.QBodyToEci, 0, 1, 0)),
                        AngleDeg(sc.rotation * Vector3.up, RefDirUnity(f.QBodyToEci, 0, 0, 1))));
                n++;
                if (a <= AttitudeToleranceDeg) within2++;
                if (a <= 1.0) within1++;
                worstAtt = Math.Max(worstAtt, a);

                // Sun and Earth directions
                Vector3 sunExp = new Vector3(f.SunDirEci.x, f.SunDirEci.z, f.SunDirEci.y).normalized;
                double sunErr = AngleDeg(-viz.sunLight.transform.forward, sunExp);
                Vector3 earthActual = (viz.earth.position - sc.position).normalized;
                Vector3 earthExp = new Vector3(-f.PosEciKm.x, -f.PosEciKm.z, -f.PosEciKm.y).normalized;
                double earthErr = AngleDeg(earthActual, earthExp);
                worstSun = Math.Max(worstSun, sunErr);
                worstEarth = Math.Max(worstEarth, earthErr);

                // camera face (body +Z) against the Earth direction
                double camFace = AngleDeg(sc.rotation * Vector3.up, earthActual);
                if (f.MetS >= 1200 && !(f.MetS >= 4300 && f.MetS <= 4800))
                {
                    worstNadir = Math.Max(worstNadir, camFace);
                    nadirN++;
                }
                if (f.MetS >= 4400 && f.MetS <= 4700)
                {
                    rollMin = Math.Min(rollMin, camFace);
                    rollMax = Math.Max(rollMax, camFace);
                    rollN++;
                }

                for (int k = 0; k < spotT.Length; k++)
                {
                    if (Math.Abs(f.MetS - spotT[k]) < 0.5)
                    {
                        spot.AppendLine(F("  t = {0:0} s (frame {1}): Sun {2:0.0000} deg, Earth {3:0.0000} deg", f.MetS, f.Seq, sunErr, earthErr));
                        spotWorstSun = Math.Max(spotWorstSun, sunErr);
                        spotWorstEarth = Math.Max(spotWorstEarth, earthErr);
                    }
                }
                log.AppendLine(F("{0},{1:0.###},{2:0.00000},{3:0.00000},{4:0.00000},{5:0.00000}", f.Seq, f.MetS, a, camFace, sunErr, earthErr));
            }

            string logPath = Path.Combine(Application.persistentDataPath, "lp_test1_2_log.csv");
            try { File.WriteAllText(logPath, log.ToString()); } catch { logPath = "(could not write the log file)"; }

            double frac = n > 0 ? (double)within2 / n : 0;
            bool nadirOk = nadirN == 0 || worstNadir <= AttitudeToleranceDeg;
            bool rollOk = rollN == 0 || (rollMin >= 23.0 && rollMax <= 27.0);
            bool t1 = frac >= AttitudePassFraction && nadirOk && rollOk;
            bool t2 = spotWorstSun <= DirectionToleranceDeg && spotWorstEarth <= DirectionToleranceDeg;

            var sb = new StringBuilder();
            sb.AppendLine("LP1  TEST 1 - attitude fidelity (DC2, DC3, DC7)");
            sb.AppendLine(F("  frames checked: {0}; within {1} deg: {2} ({3:0.00} %); within 1 deg: {4}; worst error {5:0.0000} deg", n, AttitudeToleranceDeg, within2, frac * 100, within1, worstAtt));
            sb.AppendLine(F("  camera face vs Earth while nadir-pointing ({0} frames, 1200 s on, outside the slew): worst {1:0.0000} deg (limit {2} deg)", nadirN, worstNadir, AttitudeToleranceDeg));
            sb.AppendLine(F("  roll during the imaging hold, 4400-4700 s ({0} frames): {1:0.00} to {2:0.00} deg (expected 25 +/- 2 deg)", rollN, rollN > 0 ? rollMin : 0, rollN > 0 ? rollMax : 0));
            sb.AppendLine(F("  criterion: at least {0:0} % within {1} deg, nadir within 2 deg, roll 25 +/- 2 deg  ->  {2}", AttitudePassFraction * 100, AttitudeToleranceDeg, t1 ? "PASS" : "FAIL"));
            sb.AppendLine("  per-frame log saved to: " + logPath);
            sb.AppendLine();
            sb.AppendLine("LP1  TEST 2 - Sun and Earth directions (DC6, DC7), three frames");
            sb.Append(spot.ToString());
            sb.AppendLine(F("  worst of the three: Sun {0:0.0000} deg, Earth {1:0.0000} deg (limit {2} deg, ideal {3} deg)", spotWorstSun, spotWorstEarth, DirectionToleranceDeg, DirectionIdealDeg));
            sb.AppendLine(F("  all {0} frames: worst Sun {1:0.0000} deg, worst Earth {2:0.0000} deg", n, worstSun, worstEarth));
            sb.AppendLine("  result: " + (t2 ? "PASS" : "FAIL") + ((spotWorstSun <= DirectionIdealDeg && spotWorstEarth <= DirectionIdealDeg) ? " (ideal value reached)" : ""));
            sb.AppendLine();
            sb.AppendLine("Note: these tests check the rotation applied to the Spacecraft object. Whether the CAD mesh sits correctly inside it");
            sb.AppendLine("(ModelRoot rotation) is checked by Test 9 and by eye: once nadir-pointing, the lens must face the Earth.");
            report = sb.ToString();
        }

        // ------------------------------------------------------------------ test 9

        void RunProportions()
        {
            string why = NeedViz();
            if (why == null && (viz.spacecraftModel == null || viz.spacecraftModel.baseModel == null))
                why = "Assign the Base variant in SpacecraftModel (and the Spacecraft Model slot in the Controller).";
            if (why != null) { report = why; return; }

            SpacecraftModel sm = viz.spacecraftModel;
            GameObject[] all = { sm.baseModel, sm.antennaOnly, sm.wingsOnly, sm.fullyDeployed };
            bool[] was = new bool[all.Length];
            for (int i = 0; i < all.Length; i++)
            {
                was[i] = all[i] != null && all[i].activeSelf;
                if (all[i] != null) all[i].SetActive(all[i] == sm.baseModel);
            }
            Quaternion savedRot = viz.spacecraft.rotation;
            viz.spacecraft.rotation = Quaternion.identity;

            float scale = Mathf.Max(viz.modelScale, 0.0001f);
            Bounds whole = BoundsOf(sm.baseModel.transform);
            Vector3 wholeSize = whole.size / scale;                    // metres

            // the bus is taken as the biggest single part of the Base variant
            Renderer[] parts = sm.baseModel.transform.GetComponentsInChildren<Renderer>();
            Renderer biggest = null;
            float biggestVolume = -1f;
            var partLines = new List<KeyValuePair<float, string>>();
            string closestName = null;
            Vector3 closestSize = Vector3.zero;
            double closestErr = double.MaxValue;
            foreach (Renderer pr in parts)
            {
                Vector3 ps = pr.bounds.size / scale;
                double[] d = { ps.x, ps.y, ps.z }; Array.Sort(d);
                double[] icd = { 0.100, 0.226, 0.366 };
                double e = 0;
                for (int k = 0; k < 3; k++) e = Math.Max(e, Math.Abs(d[k] - icd[k]) / icd[k]);
                if (e < closestErr) { closestErr = e; closestName = pr.name; closestSize = ps; }
                float vol = ps.x * ps.y * ps.z;
                partLines.Add(new KeyValuePair<float, string>(vol, F("    {0}: {1:0.000} x {2:0.000} x {3:0.000} m", pr.name, ps.x, ps.y, ps.z)));
                if (vol > biggestVolume) { biggestVolume = vol; biggest = pr; }
            }
            Vector3 size = biggest != null ? biggest.bounds.size / scale : wholeSize;

            viz.spacecraft.rotation = savedRot;
            for (int i = 0; i < all.Length; i++) if (all[i] != null) all[i].SetActive(was[i]);

            // ICD bus: 0.100 (X) x 0.226 (Y) x 0.366 (Z) m. Unity axes: X->x, Y->z, Z->y.
            double[] spec = { 0.100, 0.366, 0.226 };               // expected Unity x, y, z
            double[] got = { size.x, size.y, size.z };
            string[] axis = { "body X (Unity x, flight)", "body Z (Unity y, camera axis)", "body Y (Unity z, wing axis)" };
            var sb = new StringBuilder();
            sb.AppendLine("LP1  TEST 9 - model proportions (DC32)");
            sb.AppendLine(F("  Base variant: {0} part(s); the biggest part {1} is taken as the bus", parts.Length, biggest != null ? biggest.name : "(none)"));
            if (parts.Length > 1)
            {
                partLines.Sort((p, q) => q.Key.CompareTo(p.Key));
                sb.AppendLine("  parts, biggest first:");
                for (int i = 0; i < partLines.Count && i < 8; i++) sb.AppendLine(partLines[i].Value);
            }
            sb.AppendLine(F("  whole Base variant bounding box: {0:0.000} x {1:0.000} x {2:0.000} m", wholeSize.x, wholeSize.y, wholeSize.z));

            bool mapped = true;
            for (int i = 0; i < 3; i++)
            {
                double err = Math.Abs(got[i] - spec[i]) / spec[i];
                bool ok = err <= ProportionTolerance;
                mapped &= ok;
                sb.AppendLine(F("  {0}: bus {1:0.0000} m, ICD {2:0.000} m, error {3:0.0} %  {4}", axis[i], got[i], spec[i], err * 100, ok ? "ok" : "differs"));
            }
            double[] gs = { got[0], got[1], got[2] }; Array.Sort(gs);
            double[] ss = { spec[0], spec[1], spec[2] }; Array.Sort(ss);
            bool sorted = true;
            sb.AppendLine(F("  sorted small to large: bus {0:0.000} / {1:0.000} / {2:0.000} m, ICD {3:0.000} / {4:0.000} / {5:0.000} m", gs[0], gs[1], gs[2], ss[0], ss[1], ss[2]));
            for (int i = 0; i < 3; i++)
            {
                double err = (gs[i] - ss[i]) / ss[i];
                bool ok = Math.Abs(err) <= ProportionTolerance;
                sorted &= ok;
                sb.AppendLine(F("    dimension {0} (sorted): {1:+0.0;-0.0} % from the ICD  {2}", i + 1, err * 100, ok ? "ok" : "OUT"));
            }
            double[] ws = { wholeSize.x, wholeSize.y, wholeSize.z }; Array.Sort(ws);
            bool wholeSame = true;
            for (int i = 0; i < 3; i++) wholeSame &= Math.Abs(ws[i] - gs[i]) / gs[i] <= ProportionTolerance;

            sb.AppendLine("  criterion: every bus dimension within " + (ProportionTolerance * 100) + " % of the ICD bus size (sizes, whichever axis they lie on)");
            if (sorted) sb.AppendLine("  result: PASS (the bus has the ICD proportions)");
            else sb.AppendLine("  result: FAIL - a bus dimension differs from the ICD by more than 5 % (see the sorted lines)");
            if (sorted && !mapped)
                sb.AppendLine("  note: the 0.10 m and 0.23 m sides lie on different axes than the ICD labels (X = 0.100 flight, Y = 0.226 wing axis). If the lens faces the Earth at nadir the camera axis is right; the client confirmed on 18 Nov 2026 that the panels deploy along +/-Y and X is the line of flight.");
            if (!wholeSame)
                sb.AppendLine("  note: the whole Base variant is bigger than the bus, so something besides the body is in it (an antenna rod?). Re-export Base without it if it should be body-only.");
            if (closestName != null)
                sb.AppendLine(F("  information: the part closest to the ICD bus is {0}: {1:0.000} x {2:0.000} x {3:0.000} m, largest difference {4:0.0} % (the verdict above still uses the biggest part)",
                    closestName, closestSize.x, closestSize.y, closestSize.z, closestErr * 100));
            report = sb.ToString();
        }

        // ------------------------------------------------------------------ test 3

        class Fault
        {
            public string Name, Line;
            public ParseKind Expect;
            public bool AllowAnyResult;     // fuzz cases: any answer is fine as long as nothing throws and values are sane
            public Fault(string n, string l, ParseKind e, bool any)
            {
                Name = n; Line = l; Expect = e; AllowAnyResult = any;
            }
        }

        static JObject LoadNoDates(string s)
        {
            using (var sr = new StringReader(s))
            using (var jr = new JsonTextReader(sr))
            {
                jr.DateParseHandling = DateParseHandling.None;
                return JObject.Load(jr);
            }
        }

        static string Without(string good, string path)
        {
            JObject o = LoadNoDates(good);
            string[] k = path.Split('.');
            JObject t = o;
            for (int i = 0; i < k.Length - 1; i++) t = (JObject)t[k[i]];
            t.Remove(k[k.Length - 1]);
            return o.ToString(Formatting.None);
        }

        static string With(string good, string path, JToken value)
        {
            JObject o = LoadNoDates(good);
            string[] k = path.Split('.');
            JObject t = o;
            for (int i = 0; i < k.Length - 1; i++)
            {
                JObject next = t[k[i]] as JObject;
                if (next == null) { next = new JObject(); t[k[i]] = next; }
                t = next;
            }
            t[k[k.Length - 1]] = value;
            return o.ToString(Formatting.None);
        }

        static string IsoTime(DateTime t)
        {
            return t.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture);
        }

        static bool Sane(StateFrame f)
        {
            if (f == null) return false;
            Vector3 p = f.PosEciKm;
            Quaternion q = f.QBodyToEci;
            float s = p.x + p.y + p.z;
            if (float.IsNaN(s) || float.IsInfinity(s)) return false;
            float n = q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w;
            return !float.IsNaN(n) && n > 0.9f && n < 1.1f;
        }

        void RunBadInput()
        {
            if (csv5s == null) { report = "Assign 'Csv5s' (sample_vr_frames.csv)."; return; }

            var src = new CsvFrameSource(csv5s.text, 1.0, false);
            string good = src.JsonRows[Math.Min(250, src.JsonRows.Count - 1)];
            var cases = new List<Fault>();

            cases.Add(new Fault("empty line", "", ParseKind.Ignored, false));
            cases.Add(new Fault("spaces only", "   ", ParseKind.Ignored, false));
            cases.Add(new Fault("plain text", "hello world", ParseKind.Bad, false));
            cases.Add(new Fault("control characters", "\u0001\u0002\u0003", ParseKind.Bad, false));
            cases.Add(new Fault("open braces", "{{{{", ParseKind.Bad, false));
            cases.Add(new Fault("JSON array", "[1,2,3]", ParseKind.Bad, false));
            cases.Add(new Fault("bare null", "null", ParseKind.Bad, false));
            cases.Add(new Fault("bare number", "12345", ParseKind.Bad, false));
            foreach (int cut in new[] { 10, 40, 100, 300, good.Length - 1 })
                cases.Add(new Fault("truncated at " + cut + " characters", good.Substring(0, cut), ParseKind.Bad, false));
            cases.Add(new Fault("unknown message type", "{\"type\":\"banana\",\"seq\":1}", ParseKind.Ignored, false));
            cases.Add(new Fault("hello (valid)", "{\"type\":\"hello\",\"schema\":\"smo-vr/1\"}", ParseKind.Hello, false));
            cases.Add(new Fault("hello with wrong schema", "{\"type\":\"hello\",\"schema\":\"smo-vr/2\"}", ParseKind.Bad, false));
            foreach (string path in new[] { "seq", "sim_time", "orbit.pos_eci_km", "attitude.q_body_to_eci", "sun.dir_eci", "sun.in_eclipse" })
                cases.Add(new Fault("missing field " + path, Without(good, path), ParseKind.Bad, false));
            cases.Add(new Fault("seq is text", With(good, "seq", new JValue("abc")), ParseKind.Bad, false));
            cases.Add(new Fault("position is text", With(good, "orbit.pos_eci_km", new JValue("x")), ParseKind.Bad, false));
            cases.Add(new Fault("quaternion has 3 numbers", With(good, "attitude.q_body_to_eci", new JArray(0.1, 0.2, 0.3)), ParseKind.Bad, false));
            cases.Add(new Fault("quaternion all zero", With(good, "attitude.q_body_to_eci", new JArray(0.0, 0.0, 0.0, 0.0)), ParseKind.Bad, false));
            cases.Add(new Fault("quaternion not unit length", With(good, "attitude.q_body_to_eci", new JArray(5.0, 0.0, 0.0, 0.0)), ParseKind.Bad, false));
            cases.Add(new Fault("position is NaN", With(good, "orbit.pos_eci_km", new JArray(double.NaN, 1.0, 2.0)), ParseKind.Bad, false));
            cases.Add(new Fault("position is zero vector", With(good, "orbit.pos_eci_km", new JArray(0.0, 0.0, 0.0)), ParseKind.Bad, false));
            cases.Add(new Fault("in_eclipse is text", With(good, "sun.in_eclipse", new JValue("false")), ParseKind.Bad, false));
            cases.Add(new Fault("sim_time is not a date", With(good, "sim_time", new JValue("not a date")), ParseKind.Bad, false));
            cases.Add(new Fault("unknown extra fields (top level and nested)",
                With(With(good, "future_field", new JObject(new JProperty("x", 1))), "orbit.future", new JValue(5)), ParseKind.State, false));
            cases.Add(new Fault("unknown deployment state text", With(good, "deploy.antenna.state", new JValue("BANANA")), ParseKind.State, false));
            cases.Add(new Fault("5000 nested brackets", new string('[', 5000), ParseKind.Bad, false));
            cases.Add(new Fault("1 MB of text", new string('a', 1000000), ParseKind.Bad, false));

            // fuzz: 200 random damages to a good line; nothing may throw and any frame that gets through must be sane
            var rng = new System.Random(42);
            for (int i = 0; i < 200; i++)
            {
                var sbm = new StringBuilder(good);
                int op = rng.Next(5);
                int pos = rng.Next(sbm.Length);
                if (op == 0) sbm[pos] = (char)rng.Next(32, 127);
                else if (op == 1) sbm.Remove(pos, 1);
                else if (op == 2) sbm.Insert(pos, (char)rng.Next(32, 127));
                else if (op == 3) sbm.Length = pos;
                else sbm.Insert(pos, good.Substring(rng.Next(good.Length - 20), 20));
                cases.Add(new Fault("fuzz " + (i + 1), sbm.ToString(), ParseKind.Bad, true));
            }

            int exceptions = 0, handled = 0, total = 0;
            var failures = new StringBuilder();
            foreach (Fault c in cases)
            {
                total++;
                try
                {
                    StateFrame f;
                    string err;
                    ParseKind k = FrameParser.Parse(c.Line, out f, out err);
                    bool ok = c.AllowAnyResult ? (k != ParseKind.State || Sane(f)) : k == c.Expect;
                    if (ok) handled++;
                    else failures.AppendLine(F("    NOT HANDLED: {0} (expected {1}, got {2})", c.Name, c.Expect, k));
                }
                catch (Exception e)
                {
                    exceptions++;
                    failures.AppendLine("    EXCEPTION: " + c.Name + ": " + e.GetType().Name);
                }
            }

            // time-handling and "keep the last valid pose" through the FrameBuffer
            string[] bufNames =
            {
                "duplicate frame ignored", "time going backwards snaps", "huge forward jump snaps",
                "speed above 10 snaps", "a bad line leaves the last valid pose unchanged"
            };
            bool[] bufOk = new bool[5];
            try
            {
                StateFrame a;
                string e1;
                FrameParser.Parse(good, out a, out e1);
                var fb = new FrameBuffer();
                a.ReceivedAtRealtime = 0;
                fb.Push(a);
                fb.Push(a);                                                                  // same sim_time again
                bufOk[0] = fb.DuplicateCount == 1;

                StateFrame back, far, fast, junk;
                FrameParser.Parse(With(good, "sim_time", new JValue(IsoTime(a.SimTimeUtc.AddSeconds(-500)))), out back, out e1);
                FrameParser.Parse(With(good, "sim_time", new JValue(IsoTime(a.SimTimeUtc.AddDays(10)))), out far, out e1);
                FrameParser.Parse(With(With(good, "speed", new JValue(100.0)), "sim_time", new JValue(IsoTime(a.SimTimeUtc.AddSeconds(5)))), out fast, out e1);
                back.ReceivedAtRealtime = 2; far.ReceivedAtRealtime = 3; fast.ReceivedAtRealtime = 5;

                long s1 = fb.SnapCount; fb.Push(back); bufOk[1] = fb.SnapCount == s1 + 1;
                long s2 = fb.SnapCount; fb.Push(far); bufOk[2] = fb.SnapCount == s2 + 1;
                a.ReceivedAtRealtime = 4; fb.Push(a);                                        // back to normal time (this one snaps too)
                long s3 = fb.SnapCount; fb.Push(fast); bufOk[3] = fb.SnapCount == s3 + 1;
                ScenePose p;
                if (!fb.Sample(6.0, out p)) bufOk[3] = false;

                var fb2 = new FrameBuffer();
                fb2.Push(a);
                ParseKind kj = FrameParser.Parse("{\"type\":\"state\",\"seq\":99", out junk, out e1);
                if (kj == ParseKind.State) fb2.Push(junk);                                   // never happens: the bad line is skipped
                bufOk[4] = fb2.Latest != null && fb2.Latest.Seq == a.Seq;
            }
            catch (Exception e) { exceptions++; failures.AppendLine("    EXCEPTION in FrameBuffer: " + e.GetType().Name); }
            for (int i = 0; i < bufOk.Length; i++)
            {
                total++;
                if (bufOk[i]) handled++; else failures.AppendLine("    NOT HANDLED: " + bufNames[i]);
            }

            // generic parsing: a second data file, and no sample-specific assumptions
            int genericOk = 0, genericTotal = 0;
            var generic = new StringBuilder();
            int rows5;
            List<StateFrame> f5 = LoadFrames(csv5s, out rows5);
            genericTotal++;
            bool g1 = f5.Count == rows5;
            if (g1) genericOk++;
            generic.AppendLine(F("    5 s sample file: {0} of {1} rows parsed  {2}", f5.Count, rows5, g1 ? "ok" : "PROBLEM"));
            if (csv1s != null)
            {
                int rows1;
                List<StateFrame> f1 = LoadFrames(csv1s, out rows1);
                genericTotal++;
                bool g2 = f1.Count == rows1;
                if (g2) genericOk++;
                generic.AppendLine(F("    1 s second file: {0} of {1} rows parsed  {2}", f1.Count, rows1, g2 ? "ok" : "PROBLEM"));

                var byMet = new Dictionary<long, StateFrame>();
                foreach (StateFrame f in f1) byMet[(long)Math.Round(f.MetS)] = f;
                int compared = 0, mismatched = 0;
                foreach (StateFrame f in f5)
                {
                    StateFrame o;
                    if (!byMet.TryGetValue((long)Math.Round(f.MetS), out o)) continue;
                    compared++;
                    if ((f.PosEciKm - o.PosEciKm).magnitude > 0.001f || QuatAngleDeg(f.QBodyToEci, o.QBodyToEci) > 0.001
                        || f.InEclipse != o.InEclipse || f.Antenna.State != o.Antenna.State) mismatched++;
                }
                genericTotal++;
                bool g3 = compared > 0 && mismatched == 0;
                if (g3) genericOk++;
                generic.AppendLine(F("    same moments in both files: {0} compared, {1} different  {2}", compared, mismatched, g3 ? "ok" : "PROBLEM"));
            }
            else generic.AppendLine("    (assign 'Csv1s' to run the second-file checks)");

            double frac = (double)handled / total;
            bool faultsPass = exceptions == 0 && frac >= FaultHandledFraction;
            bool genericPass = genericOk == genericTotal;
            var sb = new StringBuilder();
            sb.AppendLine("LP2  TEST 3 - bad input and generic parsing (DC10, DC33)");
            sb.AppendLine(F("  fault cases: {0}; handled correctly: {1} ({2:0.0} %); exceptions: {3}", total, handled, frac * 100, exceptions));
            sb.AppendLine(F("  criterion: 0 exceptions and at least {0:0} % handled  ->  {1}", FaultHandledFraction * 100, faultsPass ? "PASS" : "FAIL"));
            sb.AppendLine(F("  generic parsing: {0} of {1} cases  ->  {2}", genericOk, genericTotal, genericPass ? "PASS" : "FAIL"));
            sb.Append(generic.ToString());
            if (failures.Length > 0) { sb.AppendLine("  problems:"); sb.Append(failures.ToString()); }
            sb.AppendLine("  Live version of the same test: run  python vr_stub.py --chaos  and watch the Console for red errors.");
            report = sb.ToString();
        }

        // ------------------------------------------------------------------ test 4

        class SmoothResult
        {
            public int Steps, Over, Snaps;
            public double MaxDeg, MaxKm;
            public bool SnapsOk = true;
        }

        SmoothResult SimulateSmoothness(List<StateFrame> frames, bool injectJump)
        {
            var r = new SmoothResult();
            DateTime t0 = frames[0].SimTimeUtc;
            var frameList = new List<StateFrame>();
            var arrivals = new List<double>();

            int jumpAt = injectJump ? frames.Count / 2 : -1;
            int resumeFrom = injectJump ? Math.Max(0, jumpAt - 60) : -1;
            int firstPart = injectJump ? jumpAt : frames.Count;
            for (int i = 0; i < firstPart; i++)
            {
                frameList.Add(frames[i]);
                arrivals.Add((frames[i].SimTimeUtc - t0).TotalSeconds);
            }
            if (injectJump)
            {
                // the instructor reloads a saved point: sim time jumps back and then carries on from there
                double arrivalAtJump = (frames[jumpAt].SimTimeUtc - t0).TotalSeconds;
                DateTime tr = frames[resumeFrom].SimTimeUtc;
                for (int i = resumeFrom; i < frames.Count; i++)
                {
                    frameList.Add(frames[i]);
                    arrivals.Add(arrivalAtJump + (frames[i].SimTimeUtc - tr).TotalSeconds);
                }
            }

            const double step = 1.0 / 30.0;                     // headset-side sampling interval in the criterion
            double endT = arrivals[arrivals.Count - 1] + 2.0;
            var fb = new FrameBuffer();
            int idx = 0;
            long lastSnap = 0;
            ScenePose prev = default(ScenePose);
            bool havePrev = false;

            for (double now = 0; now <= endT; now += step)
            {
                while (idx < frameList.Count && arrivals[idx] <= now)
                {
                    frameList[idx].ReceivedAtRealtime = arrivals[idx];
                    fb.Push(frameList[idx]);
                    idx++;
                }
                ScenePose p;
                if (!fb.Sample(now, out p)) continue;

                if (fb.SnapCount != lastSnap)
                {
                    lastSnap = fb.SnapCount;
                    havePrev = false;
                    r.Snaps++;
                    if (r.Snaps > 1)       // a deliberate jump must land on the new frame at once
                    {
                        ScenePose target = FrameBuffer.ToPose(fb.Latest);
                        if ((p.PosKm - target.PosKm).magnitude > 0.01 || QuatAngleDeg(p.Rot, target.Rot) > 0.01) r.SnapsOk = false;
                    }
                }
                if (havePrev)
                {
                    double dDeg = QuatAngleDeg(prev.Rot, p.Rot);
                    double dKm = (p.PosKm - prev.PosKm).magnitude;
                    r.Steps++;
                    if (dDeg > r.MaxDeg) r.MaxDeg = dDeg;
                    if (dKm > r.MaxKm) r.MaxKm = dKm;
                    if (dDeg > StepMaxDeg || dKm > StepMaxKm) r.Over++;
                }
                prev = p;
                havePrev = true;
            }
            return r;
        }

        void RunSmoothness()
        {
            if (csv5s == null) { report = "Assign 'Csv5s' (sample_vr_frames.csv)."; return; }

            var sb = new StringBuilder();
            sb.AppendLine("LP2  TEST 4 - interpolation smoothness (DC28), displayed at 30 steps per second");
            bool pass = true;

            // A: the real feed rate (1 frame per second)
            if (csv1s != null)
            {
                List<StateFrame> f1 = LoadFrames(csv1s);
                SmoothResult a = SimulateSmoothness(f1, false);
                bool okA = a.Over == 0 && a.Snaps == 1;
                pass &= okA;
                sb.AppendLine(F("  A) 1 frame per second (the live feed): {0} steps, largest {1:0.0000} deg and {2:0.0000} km (limits {3} deg, {4} km); over the limit: {5}; snaps {6} (expected 1)  ->  {7}",
                    a.Steps, a.MaxDeg, a.MaxKm, StepMaxDeg, StepMaxKm, a.Over, a.Snaps, okA ? "PASS" : "FAIL"));
            }
            else sb.AppendLine("  A) skipped (assign 'Csv1s')");

            // B: the course sample file (5 s apart, the harsher case) with one deliberate backward time jump
            List<StateFrame> f5 = LoadFrames(csv5s);
            SmoothResult b = SimulateSmoothness(f5, true);
            bool okB = b.Over == 0 && b.Snaps == 2 && b.SnapsOk;
            pass &= okB;
            sb.AppendLine(F("  B) sample file, one frame every 5 s, with a backward time jump: {0} steps, largest {1:0.0000} deg and {2:0.0000} km; over the limit: {3}; snaps {4} (expected 2: first frame and the jump); jump landed at once: {5}  ->  {6}",
                b.Steps, b.MaxDeg, b.MaxKm, b.Over, b.Snaps, b.SnapsOk ? "yes" : "NO", okB ? "PASS" : "FAIL"));
            sb.AppendLine("  Steps next to a deliberate snap are not counted. Angles use double-precision maths (Unity's own Quaternion.Angle hides steps under 0.16 deg).");
            sb.AppendLine("  result: " + (pass ? "PASS" : "FAIL"));
            report = sb.ToString();
        }

        // ------------------------------------------------------------------ test 5

        void RunDeploymentAndEclipse()
        {
            string why = NeedViz();
            if (why == null && csv5s == null) why = "Assign 'Csv5s' (sample_vr_frames.csv).";
            if (why == null && viz.spacecraftModel == null) why = "Assign the Spacecraft Model slot in the Controller (ModelRoot).";
            if (why != null) { report = why; return; }

            List<StateFrame> frames = LoadFrames(csv5s);
            List<Dictionary<string, string>> raw = ReadRaw(csv5s);
            SpacecraftModel sm = viz.spacecraftModel;
            double[] times = { 500, 650, 1315, 1415, 1500, 2500, 4100 };
            string[] what =
            {
                "antenna still stowed", "antenna deployed", "+Y wing deploying", "-Y wing deploying, +Y deployed",
                "everything deployed", "in eclipse", "eclipse over"
            };

            var sb = new StringBuilder();
            sb.AppendLine("LP3  TEST 5 - deployment and eclipse states (DC5, DC14)");
            int passed = 0;
            var seen = new HashSet<string>();
            for (int i = 0; i < times.Length; i++)
            {
                StateFrame f = ByMet(frames, times[i]);
                Dictionary<string, string> r = RawByMet(raw, times[i]);
                viz.ApplyFrame(f, FrameBuffer.ToPose(f));
                ShownStatus s = viz.Shown;
                seen.Add(s.Antenna); seen.Add(s.WingPy); seen.Add(s.WingMy);

                string eAnt = r["deploy_antenna_state"], ePy = r["deploy_wing_py_state"], eMy = r["deploy_wing_my_state"];
                bool eEcl = r["sun_in_eclipse"] == "1";
                bool wingsOut = ePy == "DEPLOYED" && eMy == "DEPLOYED";
                bool antOut = eAnt == "DEPLOYED";
                GameObject target = sm.IsArticulated ? sm.articulatedModel
                    : wingsOut ? (antOut ? sm.fullyDeployed : sm.wingsOnly) : (antOut ? sm.antennaOnly : sm.baseModel);
                string eModel = target != null ? target.name : "(slot empty)";

                bool okAnt = string.Equals(s.Antenna, eAnt, StringComparison.OrdinalIgnoreCase);
                bool okPy = string.Equals(s.WingPy, ePy, StringComparison.OrdinalIgnoreCase);
                bool okMy = string.Equals(s.WingMy, eMy, StringComparison.OrdinalIgnoreCase);
                bool okEcl = s.Eclipse == eEcl && (eEcl ? s.SunIntensity < 0.001f : s.SunIntensity > 0.01f);
                bool okModel = target != null && s.Model == eModel;
                bool ok = okAnt && okPy && okMy && okEcl && okModel;
                if (ok) passed++;

                sb.AppendLine(F("  check {0} (met {1:0} s, {2}): {3}", i + 1, times[i], what[i], ok ? "match" : "MISMATCH"));
                sb.AppendLine(F("    antenna {0}/{1}  wing+Y {2}/{3}  wing-Y {4}/{5}  eclipse {6}/{7}  sun {8:0.00}  model {9}/{10}   (shown/expected)",
                    s.Antenna, eAnt, s.WingPy, ePy, s.WingMy, eMy, s.Eclipse, eEcl, s.SunIntensity, s.Model, eModel));
            }

            // JAMMED: the sample file never jams, so edit one frame in memory (antenna JAMMED instead of DEPLOYED)
            StateFrame jf = ByMet(frames, 650);
            DeployInfo savedAntenna = jf.Antenna;
            DeployInfo jam = new DeployInfo();
            jam.State = DeployState.Jammed;
            jam.Fraction = 0f;
            jf.Antenna = jam;
            viz.ApplyFrame(jf, FrameBuffer.ToPose(jf));
            ShownStatus js = viz.Shown;
            jf.Antenna = savedAntenna;
            seen.Add(js.Antenna);
            GameObject stowedLook = sm.IsArticulated ? sm.articulatedModel : sm.baseModel;
            bool jamOk = js.Antenna == "Jammed" && stowedLook != null && js.Model == stowedLook.name
                && (!sm.IsArticulated || sm.AntennaShown < 0.01f);   // articulated: the jammed antenna must not be drawn out
            sb.AppendLine(F("  JAMMED check (frame at 650 s edited so the antenna is JAMMED): shown antenna {0}, model {1}  {2}", js.Antenna, js.Model, jamOk ? "ok" : "MISMATCH"));
            sb.AppendLine("    the jammed antenna is drawn as NOT out; the spacecraft blinks red and a red banner reads ANTENNA JAMMED");

            bool four = seen.Contains("Stowed") && seen.Contains("Deploying") && seen.Contains("Deployed") && seen.Contains("Jammed");
            bool all = passed == times.Length && jamOk && four;
            sb.AppendLine(F("  distinct states shown: {0}  (need Stowed, Deploying, Deployed, Jammed)  {1}", string.Join(", ", new List<string>(seen).ToArray()), four ? "ok" : "MISSING"));
            sb.AppendLine(F("  criterion: 7 of 7 spot checks match, JAMMED shown, 4 distinct states  ->  {0} of 7, jam {1}  {2}", passed, jamOk ? "ok" : "NOT ok", all ? "PASS" : "FAIL"));
            sb.AppendLine("  Still to do by people: load sample_vr_frames_jammed.csv as the Csv File, and ask two people who did not build it to find the JAMMED state.");
            report = sb.ToString();
        }

        // ------------------------------------------------------------------ test 6

        void RunFourViews()
        {
            string why = NeedViz();
            if (why == null && csv5s == null) why = "Assign 'Csv5s' (sample_vr_frames.csv).";
            if (why == null && (cameraRig == null || cameraRig.cam == null)) why = "Assign 'Camera Rig' (and its Cam slot).";
            if (why != null) { report = why; return; }

            List<StateFrame> frames = LoadFrames(csv5s);
            double[] checkpoints = { 0, 200, 400, 700, 900 };
            int savedView = cameraRig.CurrentIndex;
            Camera cam = cameraRig.cam;
            int okCount = 0, total = 0;
            var sb = new StringBuilder();
            sb.AppendLine("LP4  TEST 6 - four views keep the spacecraft in view (DC1, DC16)");
            sb.AppendLine("  a view passes a checkpoint if the spacecraft is inside the picture (10-90 % of width and height),");
            sb.AppendLine("  big enough to see, and not hidden behind the Earth. Checkpoints are while it tumbles.");
            if (XrSession.HeadsetLike)
                sb.AppendLine("  (headset view: the rig is placed at once for each check, without the comfort blink, as in Test 14)");

            for (int v = 0; v < CameraRig.ViewNames.Length; v++)
            {
                int viewOk = 0;
                var detail = new StringBuilder();
                foreach (double t in checkpoints)
                {
                    StateFrame f = ByMet(frames, t);
                    ScenePose p = FrameBuffer.ToPose(f);
                    cameraRig.SetView(v);
                    if (v == 3) cameraRig.ResetFreeOrbit();
                    viz.ApplyFrame(f, p);
                    if (XrSession.HeadsetLike) cameraRig.ForceHeadsetSnap();   // headset: place the rig now, not after the blink (as Test 14)
                    cameraRig.Apply(p);
                    Physics.SyncTransforms();

                    Vector3 c = viz.spacecraft.position;
                    Vector3 vp = cam.WorldToViewportPoint(c);
                    bool inPicture = vp.z > 0f && vp.x > 0.1f && vp.x < 0.9f && vp.y > 0.1f && vp.y < 0.9f;
                    Bounds b = BoundsOf(viz.spacecraft);
                    bool inFrustum = GeometryUtility.TestPlanesAABB(GeometryUtility.CalculateFrustumPlanes(cam), b);
                    float dist = Vector3.Distance(cam.transform.position, c);
                    bool bigEnough = dist > 0.0001f && b.extents.magnitude / dist >= 0.05f;
                    RaycastHit hit;
                    bool blocked = Physics.Linecast(cam.transform.position, c, out hit)
                        && hit.collider != null && viz.earth != null
                        && (hit.collider.transform == viz.earth || hit.collider.transform.IsChildOf(viz.earth));

                    bool ok = inPicture && inFrustum && bigEnough && !blocked;
                    total++;
                    if (ok) { okCount++; viewOk++; }
                    else detail.AppendLine(F("      met {0:0} s FAILED: inPicture={1} inFrustum={2} bigEnough={3} blockedByEarth={4}", t, inPicture, inFrustum, bigEnough, blocked));
                }
                sb.AppendLine(F("  view {0}: {1} of {2} checkpoints  {3}", CameraRig.ViewNames[v], viewOk, checkpoints.Length, viewOk == checkpoints.Length ? "ok" : "PROBLEM"));
                sb.Append(detail.ToString());
            }

            // view 1 must show the Earth behind the spacecraft while nadir-pointing
            StateFrame nf = ByMet(frames, 1500);
            ScenePose np = FrameBuffer.ToPose(nf);
            cameraRig.SetView(0);
            viz.ApplyFrame(nf, np);
            if (XrSession.HeadsetLike) cameraRig.ForceHeadsetSnap();
            cameraRig.Apply(np);
            Physics.SyncTransforms();
            RaycastHit eh;
            bool earthBehind = Physics.Raycast(viz.spacecraft.position, cam.transform.forward, out eh, Mathf.Infinity)   // the Earth is ~500 units away at 1 unit = 1 km
                && eh.collider != null && viz.earth != null
                && (eh.collider.transform == viz.earth || eh.collider.transform.IsChildOf(viz.earth));
            sb.AppendLine(F("  view 1 at 1500 s (nadir-pointing): Earth is behind the spacecraft: {0}", earthBehind ? "yes" : "NO"));

            cameraRig.SetView(savedView);
            bool pass = okCount == total && earthBehind;
            sb.AppendLine(F("  criterion: {3} of {3} views at 5 of 5 checkpoints, Earth behind in view 1  ->  {0} of {1}  {2}", okCount, total, pass ? "PASS" : "FAIL", CameraRig.ViewNames.Length));
            sb.AppendLine("  switching views takes 1 input (keys 1-4 or one click); the limit is 2 inputs.");
            sb.AppendLine("  checkpoints (met): 0, 200, 400, 700, 900 s");
            report = sb.ToString();
        }

        // ------------------------------------------------------------------ test 10

        /// <summary>
        /// Earth map orientation. For every frame a ray goes from the spacecraft to the Earth's centre and hits the real
        /// Earth mesh; the texture coordinate it hits is turned back into latitude/longitude and compared with plain maths
        /// on the raw CSV values (rotate the ECI position by -GMST). This checks the mesh, its texture mapping, the axis
        /// swap, the GMST rotation and the scaling together.
        /// </summary>
        void RunEarthMap()
        {
            string why = NeedViz();
            if (why == null && csv5s == null) why = "Assign 'Csv5s' (sample_vr_frames.csv).";
            EarthMesh em = viz != null && viz.earth != null ? viz.earth.GetComponent<EarthMesh>() : null;
            if (why == null && (em == null || em.GeneratedMesh == null)) why = "Add the EarthMesh component to the Earth object (and run in Play mode).";
            if (why != null) { report = why; return; }

            const double TolDeg = 0.05;                      // about 5 km on the ground
            List<StateFrame> frames = LoadFrames(csv5s);
            Collider[] existing = viz.earth.GetComponents<Collider>();
            bool[] wasOn = new bool[existing.Length];
            for (int i = 0; i < existing.Length; i++) { wasOn[i] = existing[i].enabled; existing[i].enabled = false; }
            MeshCollider mc = viz.earth.gameObject.AddComponent<MeshCollider>();
            mc.sharedMesh = em.GeneratedMesh;

            int n = 0, missed = 0;
            double worstLat = 0, worstLon = 0, worstKm = 0;
            var spot = new StringBuilder();
            double e2 = em.wgs84Shape ? EarthMesh.E2 : 0.0;
            try
            {
                foreach (StateFrame f in frames)
                {
                    viz.ApplyFrame(f, FrameBuffer.ToPose(f));
                    Physics.SyncTransforms();

                    Vector3 from = viz.spacecraft.position;
                    RaycastHit hit;
                    if (!mc.Raycast(new Ray(from, (viz.earth.position - from).normalized), out hit, float.MaxValue)) { missed++; continue; }
                    double sceneLon = hit.textureCoord.x * 360.0 - 180.0;
                    double sceneLat = hit.textureCoord.y * 180.0 - 90.0;

                    // expected, from the raw numbers only: Earth-fixed position, then latitude/longitude on the map
                    double g = f.GmstDeg * Math.PI / 180.0;
                    double x = f.PosEciKm.x * Math.Cos(g) + f.PosEciKm.y * Math.Sin(g);
                    double y = -f.PosEciKm.x * Math.Sin(g) + f.PosEciKm.y * Math.Cos(g);
                    double z = f.PosEciKm.z;
                    double geocentric = Math.Atan2(z, Math.Sqrt(x * x + y * y));
                    double expLat = Math.Atan(Math.Tan(geocentric) / (1.0 - e2)) * 180.0 / Math.PI;
                    double expLon = Math.Atan2(y, x) * 180.0 / Math.PI;

                    double dLat = Math.Abs(sceneLat - expLat);
                    double dLon = Math.Abs(sceneLon - expLon);
                    if (dLon > 180.0) dLon = 360.0 - dLon;                     // the map seam at 180 degrees
                    double km = Math.Sqrt(dLat * dLat + Math.Pow(dLon * Math.Cos(expLat * Math.PI / 180.0), 2)) * 111.32;
                    n++;
                    worstLat = Math.Max(worstLat, dLat);
                    worstLon = Math.Max(worstLon, dLon * Math.Cos(expLat * Math.PI / 180.0));
                    worstKm = Math.Max(worstKm, km);
                    if (Math.Abs(f.MetS - 300) < 0.5 || Math.Abs(f.MetS - 2500) < 0.5 || Math.Abs(f.MetS - 4500) < 0.5)
                        spot.AppendLine(F("    met {0:0} s: below the spacecraft lat {1:0.00}, lon {2:0.00} (expected {3:0.00}, {4:0.00})",
                            f.MetS, sceneLat, sceneLon, expLat, expLon));
                }
            }
            finally
            {
                mc.enabled = false;          // Destroy only happens at the end of the frame; switch it off now
                Destroy(mc);
                for (int i = 0; i < existing.Length; i++) existing[i].enabled = wasOn[i];
                Physics.SyncTransforms();
            }

            bool pass = n > 0 && missed == 0 && worstLat <= TolDeg && worstLon <= TolDeg;
            var sb = new StringBuilder();
            sb.AppendLine("LP1  TEST 10 - Earth map orientation (Greenwich on +X, poles on the axis, GMST rotation)");
            sb.AppendLine(F("  frames checked: {0}; rays that missed the Earth: {1}", n, missed));
            sb.AppendLine(F("  worst error of the point below the spacecraft: latitude {0:0.0000} deg, longitude {1:0.0000} deg (east-west), {2:0.00} km on the ground",
                worstLat, worstLon, worstKm));
            sb.AppendLine(F("  mesh {0}, shape {1}", em.GeneratedMesh.name, em.wgs84Shape ? "WGS84 ellipsoid" : "sphere"));
            sb.Append(spot.ToString());
            sb.AppendLine(F("  criterion: every frame within {0} deg  ->  {1}", TolDeg, pass ? "PASS" : "FAIL"));
            sb.AppendLine("  By eye: press 'Show 300 s', open Info, and check that the Earth behind the spacecraft in view 1 is the place");
            sb.AppendLine("  at the latitude/longitude the Info panel prints (any world map or Google Earth).");
            report = sb.ToString();
        }

        // ------------------------------------------------------------------ test 7 helpers

        static double Linear(float c)
        {
            return c <= 0.04045f ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        }

        static double Luminance(Color c)
        {
            return 0.2126 * Linear(c.r) + 0.7152 * Linear(c.g) + 0.0722 * Linear(c.b);
        }

        void RunContrast()
        {
            // worst case: a pure white scene behind the dark panel
            float bg = 1f * (1f - VizController.PanelAlpha);
            double lBg = Luminance(new Color(bg, bg, bg));
            double white = (Luminance(VizController.OkTextColor) + 0.05) / (lBg + 0.05);
            double warn = (Luminance(VizController.WarnTextColor) + 0.05) / (lBg + 0.05);
            var sb = new StringBuilder();
            sb.AppendLine("LP5  TEST 7 helper - text contrast (DC25), WCAG ratio");
            sb.AppendLine(F("  panel opacity {0:0.00}; worst-case background (white scene) is grey {1:0.00}", VizController.PanelAlpha, bg));
            sb.AppendLine(F("  normal text (white): {0:0.0}:1   warning text: {1:0.0}:1", white, warn));
            sb.AppendLine(F("  acceptable >= 4.5:1, ideal >= 7:1  ->  {0}", (white >= 4.5 && warn >= 4.5) ? "PASS" : "FAIL"));
            AppendVrContrast(sb);
            sb.AppendLine("  The comprehension part of Test 7 (5 people) is done on screen: use the 'Show 300 s / 2500 s / 4500 s' buttons to put the");
            sb.AppendLine("  display on the three moments of the plan, and take a screenshot with Windows (Win + Shift + S) if you need an image.");
            report = sb.ToString();
        }

        void ShowMoment(double met)
        {
            string why = NeedViz();
            if (why == null && csv5s == null) why = "Assign 'Csv5s' (sample_vr_frames.csv).";
            if (why != null) { report = why; return; }
            if (frames5Cache == null) frames5Cache = LoadFrames(csv5s);
            StateFrame f = ByMet(frames5Cache, met);
            viz.FreezeAt(f);
            report = F("Display frozen on the frame at met {0:0} s. Press 'Back to live' to continue.", f.MetS);
        }

        // ------------------------------------------------------------------ test 8
        // Test 8 cuts the feed (as if the data was lost) and checks that the warning appears and clears.
        // This is NOT the user's Pause button: a user pause never raises the warning (see PlaybackController).

        /// <summary>Test 8: cut the feed (CSV source only).</summary>
        public void PauseReplay()
        {
            CsvFrameSource csv = viz != null ? viz.Source as CsvFrameSource : null;
            if (csv == null) { report = "Pause / resume works with Source Kind = CsvFile. (For the live stub, stop and restart it instead.)"; return; }
            csv.SimulateDataLoss = true;
            pauseTimes.Add(Time.unscaledTime);
            viz.LogNote("PAUSE pressed");
            report = "Replay paused. Wait for the warning to appear, then press Resume. Repeat for 3 trials.";
        }

        /// <summary>Test 8: restore the feed.</summary>
        public void ResumeReplay()
        {
            CsvFrameSource csv = viz != null ? viz.Source as CsvFrameSource : null;
            if (csv == null) { report = "Pause / resume works with Source Kind = CsvFile."; return; }
            csv.SimulateDataLoss = false;
            resumeTimes.Add(Time.unscaledTime);
            viz.LogNote("RESUME pressed");
            report = "Replay resumed. Press 'Test 8: show trials' when the warning has cleared.";
        }

        public void ShowTrials()
        {
            if (viz == null) { report = "Assign 'Viz'."; return; }
            var sb = new StringBuilder();
            sb.AppendLine("LP1  TEST 8 - lost data (DC11, DC12, DC31)");
            int trials = Math.Min(pauseTimes.Count, resumeTimes.Count);
            int good = 0;
            for (int i = 0; i < trials; i++)
            {
                double warnDelay = -1, recover = -1, ageAtWarning = -1;
                foreach (HealthEvent ev in viz.HealthTransitions)
                {
                    if (warnDelay < 0 && ev.Time >= pauseTimes[i] && ev.To != HealthLevel.Ok && ev.To != HealthLevel.WaitingForData)
                    {
                        warnDelay = ev.Time - pauseTimes[i];
                        ageAtWarning = ev.SecondsSinceLastFrame;
                    }
                    if (recover < 0 && ev.Time >= resumeTimes[i] && ev.To == HealthLevel.Ok)
                        recover = ev.Time - resumeTimes[i];
                }
                bool ok = warnDelay >= 0 && warnDelay <= WarningLimitSeconds && recover >= 0 && recover <= WarningLimitSeconds;
                if (ok) good++;
                sb.AppendLine(F("  trial {0}: warning {1} s after the pause (newest frame was {2} s old); cleared {3} s after the resume  {4}",
                    i + 1,
                    warnDelay >= 0 ? warnDelay.ToString("0.00", CultureInfo.InvariantCulture) : "never",
                    ageAtWarning >= 0 ? ageAtWarning.ToString("0.00", CultureInfo.InvariantCulture) : "-",
                    recover >= 0 ? recover.ToString("0.00", CultureInfo.InvariantCulture) : "never",
                    ok ? "ok" : "FAIL"));
            }
            if (trials == 0) sb.AppendLine("  (no complete trials yet: press Pause, wait for the warning, press Resume)");
            sb.AppendLine(F("  criterion: warning within {0} s and cleared within {0} s, 3 trials  ->  {1} of {2} trials ok  {3}", WarningLimitSeconds, good, trials, (trials >= 3 && good == trials) ? "PASS" : "(needs 3 good trials)"));
            sb.AppendLine("  Visual check: the red tint is translucent and the spacecraft stays visible while the banner is up.");
            sb.AppendLine("  Live version with the stub: stop it (Ctrl+C) and restart it; the lines below show what the display did.");
            sb.AppendLine("  events:");
            foreach (string e in viz.HealthEvents) sb.AppendLine("    " + e);
            sb.AppendLine("  The same lines are saved to: " + viz.EventLogPath);
            report = sb.ToString();
        }

        // ------------------------------------------------------------------ report handling

        /// <summary>The text of the last test run (what the panel shows).</summary>
        public string Report { get { return report; } }

        public void RunAllOffline()
        {
            var all = new StringBuilder();
            Action[] tests = { RunAttitudeAndDirections, RunProportions, RunBadInput, RunSmoothness, RunDeploymentAndEclipse, RunFourViews, RunEarthMap, RunContrast };
            foreach (Action t in tests)
            {
                try { t(); all.AppendLine(report); }
                catch (Exception e) { all.AppendLine("TEST RUNNER ERROR in " + t.Method.Name + ":\n" + e); }
                all.AppendLine("------------------------------------------------------------");
            }
            report = all.ToString();
        }

        void SaveReport()
        {
            string path = WriteReportFile(report);
            GUIUtility.systemCopyBuffer = report;
            report += "\n\n(saved to " + path + " and copied to the clipboard)";
        }

        /// <summary>
        /// Writes a report to vr_logs (next to the project, or next to the .exe), where the team finds the other logs;
        /// falls back to Unity's per-user data folder. Returns the path.
        /// </summary>
        public static string WriteReportFile(string text)
        {
            string name = "lp_report_" + DateTime.Now.ToString("yyyyMMdd_HHmmss", System.Globalization.CultureInfo.InvariantCulture) + ".txt";
            try
            {
                string path = Path.Combine(AppInfo.LogFolder, name);
                File.WriteAllText(path, text);
                return path;
            }
            catch (Exception)
            {
                string path = Path.Combine(Application.persistentDataPath, name);
                try { File.WriteAllText(path, text); } catch (Exception) { }
                return path;
            }
        }

        // ------------------------------------------------------------------ on-screen controls

        public bool AreTestsVisible { get { return !collapsed; } }

        float viewCheckEndsAt;

        void OnDisable()
        {
            if (viz != null) { viz.DebugPanelWidth = 0f; viz.DebugPanelExpanded = false; }
        }

        void OnGUI()
        {
            if (!AppInfo.DebugFeatures) return;   // developer build only

            // keys: F7 = run all offline tests, F8 = run the new-feature tests; both write the report to the log
            Event key = Event.current;
            if (key.type == EventType.KeyDown && key.keyCode == KeyCode.F7)
            {
                Run(RunAllOffline);
                Debug.Log("EOSAT1 LP REPORT\n" + report);
                WriteReportFile(report);
                key.Use();
            }
            else if (key.type == EventType.KeyDown && key.keyCode == KeyCode.F8)
            {
                RunExtended();
                key.Use();
            }
            if ((viz != null && viz.hideInterfaceFor2D) || XrSession.DesktopOverlayHidden)
                return;

            int fs = Mathf.Clamp(Mathf.RoundToInt(Screen.height / 38f), 10, 16);
            var btn = new GUIStyle(GUI.skin.button);
            btn.fontSize = fs;
            var label = new GUIStyle(GUI.skin.label);
            label.fontSize = fs;
            var area = new GUIStyle(GUI.skin.textArea);
            area.fontSize = fs;

            float w = Mathf.Min(600f, Screen.width * 0.5f);
            float h = collapsed ? fs * 2.6f : Screen.height - 20f;

            // tell the display how much of the right-hand side this panel covers, so its banners,
            // buttons and the playback bar stay clear of it
            if (viz != null)
            {
                viz.DebugPanelWidth = w;
                viz.DebugPanelExpanded = !collapsed;
            }

            GUILayout.BeginArea(new Rect(Screen.width - w - 10f, 10f, w, h));
            if (GUILayout.Button(collapsed ? "LP tests" : "Hide LP tests", btn)) collapsed = !collapsed;
            if (!collapsed)
            {
                if (GUILayout.Button("RUN ALL offline tests (1, 2, 9, 3, 4, 5, 6, 10, 7 helper)", btn)) Run(RunAllOffline);
                if (GUILayout.Button("Tests 1 + 2   LP1: attitude, Sun and Earth directions", btn)) Run(RunAttitudeAndDirections);
                if (GUILayout.Button("Test 9   LP1: model proportions", btn)) Run(RunProportions);
                if (GUILayout.Button("Test 3   LP2: bad input", btn)) Run(RunBadInput);
                if (GUILayout.Button("Test 4   LP2: interpolation smoothness", btn)) Run(RunSmoothness);
                if (GUILayout.Button("Test 5   LP3: deployment and eclipse", btn)) Run(RunDeploymentAndEclipse);
                if (GUILayout.Button("Test 6   LP4: four views", btn)) Run(RunFourViews);
                if (GUILayout.Button("Test 10   LP1: Earth map orientation", btn)) Run(RunEarthMap);
                if (GUILayout.Button("Test 7 helper: text contrast", btn)) Run(RunContrast);
                if (GUILayout.Button(extendedRunning ? "new-feature tests running..." : "RUN new-feature tests 11-20 (about 2 minutes)", btn)) RunExtended();
                if (GUILayout.Button("Test 18   ICD issue 2: fixed flaps, power block", btn)) Run(RunIssue2);
                if (GUILayout.Button("Test 19   client's frames: zenith stream, schema guard, wing labels", btn)) Run(RunClientFrames);
                if (GUILayout.Button("Test 20   unrealistic values flagged (altitude, speed, jumps, power, eclipse...)", btn)) Run(RunPlausibility);
                if (GUILayout.Button("Tests 21-31   Design Day: tutorial, return home, sound, orbit path, start, status, vectors, Sun", btn)) RunDesignDayOnly();
                GUILayout.BeginHorizontal();
                if (GUILayout.Button("Show 300 s", btn)) ShowMoment(300);
                if (GUILayout.Button("Show 2500 s", btn)) ShowMoment(2500);
                if (GUILayout.Button("Show 4500 s", btn)) ShowMoment(4500);
                if (GUILayout.Button("Back to live", btn) && viz != null) viz.Unfreeze();
                GUILayout.EndHorizontal();
                GUILayout.BeginHorizontal();
                if (GUILayout.Button("Test 8: Pause CSV", btn)) PauseReplay();
                if (GUILayout.Button("Test 8: Resume CSV", btn)) ResumeReplay();
                if (GUILayout.Button("Test 8: show trials", btn)) ShowTrials();
                GUILayout.EndHorizontal();
                if (GUILayout.Button("Save report + copy", btn)) SaveReport();
                scroll = GUILayout.BeginScrollView(scroll, GUILayout.Height(Screen.height * 0.4f));
                GUILayout.TextArea(report, area);
                GUILayout.EndScrollView();
            }
            GUILayout.EndArea();

            DrawViewCheck(btn);
        }

        /// <summary>Test 6 helper (view comprehension): a 60 s prompt asking the tester to name the active view.
        /// Drawn next to the display's "Current View" box, only while the LP tests are open.</summary>
        void DrawViewCheck(GUIStyle btn)
        {
            if (collapsed || viz == null || viz.InfoOpen) return;

            var small = new GUIStyle(btn);
            small.fontSize = Mathf.Max(11, VizController.OverlayFontSize - 2);
            var content = new GUIContent("View Check");
            float y = VizController.OverlaySecondRowY;
            float x = 10f + VizController.CurrentViewBoxWidth + 8f;
            if (GUI.Button(new Rect(x, y, small.CalcSize(content).x + 8f, 24f), content, small))
                viewCheckEndsAt = Time.unscaledTime + 60f;

            if (viewCheckEndsAt > 0f)
            {
                int secondsLeft = Mathf.Max(0, Mathf.CeilToInt(viewCheckEndsAt - Time.unscaledTime));
                string message = secondsLeft > 0
                    ? secondsLeft + "s | Name the active view.\nSwitch views, then name the new view."
                    : "Time is up.";
                GUI.Box(new Rect(10f, y + 30f, 280f, 48f), message);
            }
        }
    }
}
