using System;
using System.Collections.Generic;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace EOSAT1
{
    /// <summary>
    /// Test 19: the client's frames (Prof. Newland, 18 Nov 2026).
    ///
    ///   1. A +Z zenith stream (the simulator's own body frame, v_vr = diag(1, -1, -1) v_sim, ICD section 6) is built from
    ///      every row of the sample file by plain maths, read with the body frame set to zenith, and must give exactly
    ///      the smo-vr/1 attitude and rates of the original row. In the nadir hold the zenith stream's own -Z axis must
    ///      point at the Earth, which checks the conversion formula itself.
    ///   2. A stream whose hello announces another schema is refused while the body frame is nadir: no frame is drawn
    ///      (so never turned 180 deg), the lines count as bad and the health message says why.
    ///   3. The wing labels follow the axis names shown: wing_py is "-Y (ICD +Y)" in the client's frame, "+Y" in ICD names;
    ///      the request names sent stay deploy_wing_py / deploy_wing_my.
    /// </summary>
    public partial class LpTestRunner
    {
        /// <summary>A frame source fed by hand, to drive FrameSourceBase.HandleLine exactly as the live links do.</summary>
        class HandFedSource : FrameSourceBase
        {
            public override string Description { get { return "test feed"; } }
            public override void Start() { connected = true; running = true; }
            public override void Stop() { running = false; }
            public void Feed(string line) { HandleLine(line); }
        }

        void RunClientFrames()
        {
            var sb = new StringBuilder();
            sb.AppendLine("LP1  TEST 19 - client's frames (18 Nov 2026): zenith stream, schema guard, wing labels (DC2, DC3, DC33)");
            if (csv5s == null) { report = "LP1  TEST 19 - Assign 'Csv5s' (sample_vr_frames.csv)."; return; }
            bool all = true;

            // ---- 1. zenith stream built from the sample rows
            var rows = new CsvFrameSource(csv5s.text, 1.0, false).JsonRows;
            int n = 0, bad = 0;
            double worstQ = 0, worstRate = 0, worstCam = -1;
            foreach (string line in rows)
            {
                StateFrame want, got;
                string err;
                if (FrameParser.Parse(line, out want, out err) != ParseKind.State) continue;
                string zline = ToZenithLine(line);
                if (FrameParser.Parse(zline, BodyFrame.Kind.Zenith, false, out got, out err) != ParseKind.State) { bad++; continue; }
                n++;
                worstQ = Math.Max(worstQ, QuatAngleDeg(want.QBodyToEci, got.QBodyToEci));
                if (want.HasRate) worstRate = Math.Max(worstRate, (want.RateBodyDegS - got.RateBodyDegS).magnitude);
                if (want.Pointing == "NADIR" && want.MetS >= 1500 && worstCam < 0)
                {
                    // the zenith stream's camera is its -Z axis: rotated by ITS quaternion it must point at the Earth
                    JObject z = JObject.Parse(zline);
                    var qa = (JArray)z["attitude"]["q_body_to_eci"];
                    var qz = new Quaternion((float)qa[0], (float)qa[1], (float)qa[2], (float)qa[3]);
                    Vector3 down = RefDirUnity(qz, 0, 0, -1);
                    var toEarth = new Vector3(-want.PosEciKm.x, -want.PosEciKm.z, -want.PosEciKm.y);
                    worstCam = AngleDeg(down, toEarth);
                }
            }
            bool convOk = n > 1000 && bad == 0 && worstQ < 0.001 && worstRate < 1e-5 && worstCam >= 0 && worstCam <= DirectionToleranceDeg;
            all &= convOk;
            sb.AppendLine(F("  zenith stream from {0} sample rows: {1} unreadable; attitude worst {2:0.000000} deg, rates worst {3:0.0000000} deg/s from the smo-vr/1 values", n, bad, worstQ, worstRate));
            sb.AppendLine(F("  nadir hold: the zenith stream's -Z (camera) is {0:0.0000} deg from the Earth's centre", worstCam));
            sb.AppendLine("  conversion  ->  " + Verdict(convOk));

            // side names swapped (if the client's zenith stream uses the spacecraft's own wing names)
            {
                StateFrame f;
                string err;
                string line = null;
                foreach (string l in rows) if (l.Contains("\"wing_py\"")) { line = l; break; }
                JObject o = JObject.Parse(line);
                o["deploy"]["wing_py"]["fraction"] = 0.25; o["deploy"]["wing_my"]["fraction"] = 0.75;
                FrameParser.Parse(ToZenithLine(o.ToString(Formatting.None)), BodyFrame.Kind.Zenith, true, out f, out err);
                bool swapOk = f != null && Mathf.Abs(f.WingPy.Fraction - 0.75f) < 1e-6f && Mathf.Abs(f.WingMy.Fraction - 0.25f) < 1e-6f
                    && f.RawJson.Contains("vr_converted_from");
                all &= swapOk;
                sb.AppendLine("  zenith stream with the spacecraft's own wing names (zenithSwapsSideNames): wings swapped back  " + (swapOk ? "ok" : "FAIL"));
            }

            // ---- 2. schema guard
            {
                var src = new HandFedSource();
                src.Start();
                string state = null;
                foreach (string l in rows) { StateFrame t; string e; if (FrameParser.Parse(l, out t, out e) == ParseKind.State) { state = l; break; } }
                src.Feed("{\"type\":\"hello\",\"schema\":\"smo-vr/2\",\"source\":\"test\"}");
                for (int i = 0; i < 3; i++) src.Feed(state);
                var hm = new HealthMonitor();
                hm.Update(src);
                bool refused = src.FramesReceived == 0 && src.BadLines == 4 && src.SchemaBlocked && hm.Level == HealthLevel.BadData;
                src.Feed("{\"type\":\"hello\",\"schema\":\"smo-vr/1\"}");
                src.Feed(state);
                bool readsAgain = src.FramesReceived == 1 && !src.SchemaBlocked;

                var zsrc = new HandFedSource { InputFrame = BodyFrame.Kind.Zenith };
                zsrc.Start();
                zsrc.Feed("{\"type\":\"hello\",\"schema\":\"smo-vr/2\"}");
                zsrc.Feed(ToZenithLine(state));
                bool zenithReads = zsrc.FramesReceived == 1 && !zsrc.SchemaBlocked;

                bool guardOk = refused && readsAgain && zenithReads;
                all &= guardOk;
                sb.AppendLine(F("  body frame nadir, hello smo-vr/2 then 3 frames: {0} drawn, {1} bad lines, health \"{2}\"  {3}",
                    src.FramesReceived - (readsAgain ? 1 : 0), 4, hm.Message, refused ? "ok" : "FAIL"));
                sb.AppendLine("  a later smo-vr/1 hello: frames read again  " + (readsAgain ? "ok" : "FAIL"));
                sb.AppendLine("  body frame zenith: a smo-vr/2 hello is accepted and its frames read  " + (zenithReads ? "ok" : "FAIL"));
            }

            // ---- 3. wing labels
            {
                AxisConvention.Kind before = AxisConvention.Display;
                AxisConvention.Use(AxisConvention.Kind.Client);
                string pyClient = AxisConvention.WingLabel(true), myClient = AxisConvention.WingLabel(false);
                AxisConvention.Use(AxisConvention.Kind.Icd);
                string pyIcd = AxisConvention.WingLabel(true), myIcd = AxisConvention.WingLabel(false);
                AxisConvention.Use(before);
                bool namesOk = Array.IndexOf(RequestClient.Names, "deploy_wing_py") >= 0 && Array.IndexOf(RequestClient.Names, "deploy_wing_my") >= 0;
                bool labelsOk = pyClient == "-Y (ICD +Y)" && myClient == "+Y (ICD -Y)" && pyIcd == "+Y" && myIcd == "-Y" && namesOk;
                all &= labelsOk;
                sb.AppendLine(F("  wing labels: client wing_py \"{0}\", wing_my \"{1}\"; ICD names \"{2}\", \"{3}\"; request names unchanged  {4}",
                    pyClient, myClient, pyIcd, myIcd, labelsOk ? "ok" : "FAIL"));
            }

            sb.AppendLine("  criterion: all of the above  ->  " + Verdict(all));
            report = sb.ToString();
        }

        /// <summary>
        /// The same state line in the simulator's +Z zenith body frame, by plain maths (independent of BodyFrame):
        /// v_sim = diag(1, -1, -1) v_vr, so q_sim = q_vr (x) (1,0,0,0) and the rates become (x, -y, -z). Schema smo-vr/2.
        /// </summary>
        static string ToZenithLine(string line)
        {
            JObject o = JObject.Parse(line);
            var att = (JObject)o["attitude"];
            var q = (JArray)att["q_body_to_eci"];
            double x = (double)q[0], y = (double)q[1], z = (double)q[2], w = (double)q[3];
            // (w + xi + yj + zk)(i) = -x + w i + z j - y k
            att["q_body_to_eci"] = new JArray(w, z, -y, -x);
            var r = att["rate_body_deg_s"] as JArray;
            if (r != null) att["rate_body_deg_s"] = new JArray((double)r[0], -(double)r[1], -(double)r[2]);
            o["schema"] = "smo-vr/2";
            return o.ToString(Formatting.None);
        }
    }
}
