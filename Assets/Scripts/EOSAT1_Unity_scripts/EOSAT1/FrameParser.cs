using System;
using System.Globalization;
using System.IO;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace EOSAT1
{
    public enum DeployState { Unknown, Stowed, Deploying, Deployed, Jammed }

    public struct DeployInfo
    {
        public DeployState State;
        public float Fraction;   // 0..1 (wings); antenna has no fraction (0 or 1)
        public bool HasRawFraction;
        public float RawFraction; // the value in the data before clamping (Plausibility warns when it is outside 0..1)
    }

    /// <summary>
    /// The optional "power" block that ICD issue 2 adds on channel 2 (section 5a). Display only: nothing in the 3-D
    /// scene depends on it. power.wings.sada_angle_deg is DO NOT USE for the VR project and is not read.
    /// </summary>
    public class PowerData
    {
        public float BusVoltageV, GeneratedW, ConsumedW, NetW;   // V, W (net positive = charging)
        public bool HasWings;
        public float WingPyW, WingMyW, WingPyA, WingMyA;          // smo-vr/1 axes: wing_py = the wing drawn on +Y
        public bool HasBattery;
        public float BatterySocPct, BatteryVoltageV, BatteryCurrentA, BatteryTempC;
        public bool BatteryCharging;
        public int LoadShedStage = -1;                            // 0-3, -1 = not in the data
    }

    /// <summary>
    /// One validated "state" frame. Vectors/quaternion are RAW simulator (ECI) values.
    /// Run them through AxisConverter before using them in the scene.
    /// </summary>
    public class StateFrame
    {
        public long Seq;
        public DateTime SimTimeUtc;
        public double MetS;
        public double Speed = 1.0;

        public Vector3 PosEciKm;          // Earth centre at origin
        public bool HasVel;               // orbit.vel_eci_km_s was present (optional; used by the plausibility checks)
        public Vector3 VelEciKmS;
        public Quaternion QBodyToEci;     // [x,y,z,w], normalised
        public Vector3 SunDirEci;         // unit vector
        public bool InEclipse;
        public float SunFraction = 1f;
        public float GmstDeg;             // Earth rotation angle

        public DeployInfo WingPy;
        public DeployInfo WingMy;
        public DeployInfo Antenna;
        // deploy.sada_angle_deg is DO NOT USE (ICD issue 2, section 6b): it stays in the data but is not read.
        public PowerData Power;           // channel 2 only (ICD section 5a); null when the frame has no power block

        public string AocsMode = "";

        // ---- status values for display only (ICD section 5). They are optional in a frame: Has... says
        //      whether the frame carried them, and nothing in the 3-D scene depends on them.
        public bool HasGeo;               // orbit.lat_deg / lon_deg / alt_km were present
        public double LatDeg, LonDeg, AltKm;
        public bool HasRate;              // attitude.rate_body_deg_s was present
        public Vector3 RateBodyDegS;      // body angular rate about body X, Y, Z (ICD body axes, NOT Unity axes), deg/s
        public string Pointing = "";      // attitude.pointing
        public string ScMode = "";        // mission.sc_mode
        public string Phase = "";         // mission.phase
        public bool HasContact;           // mission.in_contact was present
        public bool InContact;
        public string GroundStation = ""; // mission.ground_station
        public string AntennaSensor = ""; // deploy.antenna.sensor: what the microswitch reports (may differ from the truth)
        public bool HasAntennaDeployed;   // deploy.antenna.deployed was present
        public bool AntennaDeployed;      // truth: is the antenna out
        public string RawJson = "";       // for the raw-data panel (DC13)
        public double ReceivedAtRealtime; // set by the receiver (Time.realtimeSinceStartupAsDouble)

        /// <summary>A shallow copy (tests: edit one field of a good frame).</summary>
        public StateFrame Clone() { return (StateFrame)MemberwiseClone(); }
    }

    public enum ParseKind { State, Hello, Ignored, Bad }

    /// <summary>
    /// Turns one line of text (one JSON object) into a StateFrame.
    /// Never throws. Unknown fields and unknown message types are ignored (ICD rule 1);
    /// lines that do not parse are reported as Bad so the caller can skip them (ICD rule 2).
    /// </summary>
    public static class FrameParser
    {
        public const string SchemaPrefix = "smo-vr/1";
        /// <summary>Start of the error text for a hello whose schema this client does not read (FrameSourceBase keys on it).</summary>
        public const string SchemaErrorPrefix = "incompatible schema";

        /// <summary>A line from a smo-vr/1 (+Z nadir) source: the sample files, recordings and the default live link.</summary>
        public static ParseKind Parse(string line, out StateFrame frame, out string error)
        {
            return Parse(line, BodyFrame.Kind.Nadir, false, out frame, out error);
        }

        /// <summary>
        /// A line from a source whose body frame is 'input'. With Zenith, any "smo-vr/..." hello is accepted and every
        /// state frame is converted to smo-vr/1 body axes here (BodyFrame), so nothing after the parser sees zenith values.
        /// </summary>
        public static ParseKind Parse(string line, BodyFrame.Kind input, bool swapSideNames, out StateFrame frame, out string error)
        {
            frame = null;
            error = null;

            if (string.IsNullOrWhiteSpace(line))
                return ParseKind.Ignored;

            JObject root;
            try
            {
                // DateParseHandling.None keeps sim_time as the original text. Without it Newtonsoft
                // turns ISO date strings into DateTime values and loses the 'Z' and the milliseconds.
                using (var sr = new StringReader(line))
                using (var jr = new JsonTextReader(sr))
                {
                    jr.DateParseHandling = DateParseHandling.None;
                    root = JObject.Load(jr);
                }
            }
            catch (Exception e)
            {
                error = "not valid JSON: " + e.Message;
                return ParseKind.Bad;
            }

            string type = root["type"] != null ? root["type"].ToString() : null;

            if (type == "hello")
            {
                string schema = root["schema"] != null ? root["schema"].ToString() : null;
                bool accepted = schema == null || schema == SchemaPrefix
                    || (input == BodyFrame.Kind.Zenith && schema.StartsWith("smo-vr/", StringComparison.Ordinal));
                if (!accepted)
                {
                    error = SchemaErrorPrefix + " '" + schema + "' (this client reads " + SchemaPrefix
                        + " with +Z nadir; for a +Z zenith stream set the body frame to zenith)";
                    return ParseKind.Bad;
                }
                return ParseKind.Hello;
            }

            if (type != "state")
                return ParseKind.Ignored;

            try
            {
                frame = BuildState(root);
                frame.RawJson = line;
                if (input == BodyFrame.Kind.Zenith)
                {
                    BodyFrame.ConvertZenithFrame(frame, swapSideNames);
                    // keep the raw text in step, so the raw-data panel and session recordings (which are replayed as
                    // smo-vr/1) hold exactly what is drawn
                    frame.RawJson = RewriteAsIcd(root, frame, swapSideNames);
                }
                return ParseKind.State;
            }
            catch (Exception e)
            {
                frame = null;
                error = e.Message;
                return ParseKind.Bad;
            }
        }

        // ------------------------------------------------------------------

        static StateFrame BuildState(JObject r)
        {
            var f = new StateFrame();

            f.Seq = (long)Num(Need(r, "seq"), "seq");

            string t = Need(r, "sim_time").ToString();
            DateTime dt;
            if (!DateTime.TryParse(t, CultureInfo.InvariantCulture,
                    DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out dt))
                throw new FormatException("sim_time not a date: " + t);
            f.SimTimeUtc = dt;

            JToken met = Opt(r, "met_s");
            if (met != null) f.MetS = Num(met, "met_s");
            JToken spd = Opt(r, "speed");
            if (spd != null) f.Speed = Num(spd, "speed");

            f.PosEciKm = Vec3(r, "orbit.pos_eci_km");
            if (f.PosEciKm.sqrMagnitude < 1f)
                throw new FormatException("orbit.pos_eci_km is (almost) zero");
            if (Opt(r, "orbit.vel_eci_km_s") != null)
            {
                try { f.VelEciKmS = Vec3(r, "orbit.vel_eci_km_s"); f.HasVel = true; }
                catch (FormatException) { f.HasVel = false; }           // optional field: a bad one is ignored, not fatal
            }

            var qa = Need(r, "attitude.q_body_to_eci") as JArray;
            if (qa == null || qa.Count != 4)
                throw new FormatException("attitude.q_body_to_eci must have 4 numbers");
            float qx = Num(qa[0], "q.x"), qy = Num(qa[1], "q.y"), qz = Num(qa[2], "q.z");
            float qw = Num(qa[3], "q.w");
            float n = Mathf.Sqrt(qx * qx + qy * qy + qz * qz + qw * qw);
            if (n < 0.9f || n > 1.1f)
                throw new FormatException("quaternion not unit length (|q| = " + n + ")");
            f.QBodyToEci = new Quaternion(qx / n, qy / n, qz / n, qw / n);

            Vector3 sun = Vec3(r, "sun.dir_eci");
            if (sun.sqrMagnitude < 0.0001f)
                throw new FormatException("sun.dir_eci is (almost) zero");
            f.SunDirEci = sun.normalized;

            JToken ecl = Need(r, "sun.in_eclipse");
            if (ecl.Type != JTokenType.Boolean)
                throw new FormatException("sun.in_eclipse must be true/false");
            f.InEclipse = (bool)ecl;

            JToken sf = Opt(r, "sun.sun_fraction");
            f.SunFraction = sf != null ? Mathf.Clamp01(Num(sf, "sun.sun_fraction")) : (f.InEclipse ? 0f : 1f);

            JToken gm = Opt(r, "earth.gmst_deg");
            if (gm != null) f.GmstDeg = Num(gm, "earth.gmst_deg");

            f.WingPy = Deploy(Opt(r, "deploy.wing_py"), true);
            f.WingMy = Deploy(Opt(r, "deploy.wing_my"), true);
            f.Antenna = Deploy(Opt(r, "deploy.antenna"), false);

            JToken aocs = Opt(r, "attitude.aocs_mode");
            if (aocs != null) f.AocsMode = aocs.ToString();

            ReadStatus(r, f);
            ReadPower(r, f);

            return f;
        }

        /// <summary>A zenith frame's JSON with its body-frame fields replaced by the smo-vr/1 values already in 'f'.</summary>
        static string RewriteAsIcd(JObject root, StateFrame f, bool swapSideNames)
        {
            try
            {
                var att = root["attitude"] as JObject;
                if (att != null)
                {
                    Quaternion q = f.QBodyToEci;
                    att["q_body_to_eci"] = new JArray(q.x, q.y, q.z, q.w);
                    if (f.HasRate) att["rate_body_deg_s"] = new JArray(f.RateBodyDegS.x, f.RateBodyDegS.y, f.RateBodyDegS.z);
                }
                if (swapSideNames)
                {
                    SwapProps(root["deploy"] as JObject, "wing_py", "wing_my");
                    var pw = root["power"] as JObject;
                    if (pw != null) SwapProps(pw["wings"] as JObject, "wing_py", "wing_my");
                }
                root["vr_converted_from"] = "zenith body frame";
                return root.ToString(Formatting.None);
            }
            catch { return f.RawJson; }
        }

        static void SwapProps(JObject o, string a, string b)
        {
            if (o == null) return;
            JToken ta = o[a], tb = o[b];
            o.Remove(a); o.Remove(b);
            if (tb != null) o[a] = tb;
            if (ta != null) o[b] = ta;
        }

        /// <summary>
        /// Display-only status fields. All optional: a missing or badly typed one is simply left out
        /// (Has... stays false / the text stays empty) and never makes the frame Bad.
        /// </summary>
        static void ReadStatus(JObject r, StateFrame f)
        {
            double lat, lon, alt;
            if (TryNum(Opt(r, "orbit.lat_deg"), out lat) && TryNum(Opt(r, "orbit.lon_deg"), out lon) && TryNum(Opt(r, "orbit.alt_km"), out alt))
            {
                f.HasGeo = true;
                f.LatDeg = lat;
                f.LonDeg = lon;
                f.AltKm = alt;
            }

            var rate = Opt(r, "attitude.rate_body_deg_s") as JArray;
            double rx, ry, rz;
            if (rate != null && rate.Count == 3 && TryNum(rate[0], out rx) && TryNum(rate[1], out ry) && TryNum(rate[2], out rz))
            {
                f.HasRate = true;
                f.RateBodyDegS = new Vector3((float)rx, (float)ry, (float)rz);
            }

            f.Pointing = Text(Opt(r, "attitude.pointing"));
            f.ScMode = Text(Opt(r, "mission.sc_mode"));
            f.Phase = Text(Opt(r, "mission.phase"));
            f.GroundStation = Text(Opt(r, "mission.ground_station"));
            f.AntennaSensor = Text(Opt(r, "deploy.antenna.sensor"));

            JToken contact = Opt(r, "mission.in_contact");
            if (contact != null && contact.Type == JTokenType.Boolean) { f.HasContact = true; f.InContact = (bool)contact; }
            JToken out_ = Opt(r, "deploy.antenna.deployed");
            if (out_ != null && out_.Type == JTokenType.Boolean) { f.HasAntennaDeployed = true; f.AntennaDeployed = (bool)out_; }
        }

        /// <summary>
        /// The channel-2 power block (ICD section 5a). Optional and display only: a missing or badly typed block
        /// leaves Power null and never makes the frame Bad.
        /// </summary>
        static void ReadPower(JObject r, StateFrame f)
        {
            if (!(Opt(r, "power") is JObject)) return;
            double gen;
            if (!TryNum(Opt(r, "power.generated_w"), out gen)) return;
            var p = new PowerData { GeneratedW = (float)gen };
            double v;
            if (TryNum(Opt(r, "power.bus_voltage_v"), out v)) p.BusVoltageV = (float)v;
            if (TryNum(Opt(r, "power.consumed_w"), out v)) p.ConsumedW = (float)v;
            if (TryNum(Opt(r, "power.net_w"), out v)) p.NetW = (float)v; else p.NetW = p.GeneratedW - p.ConsumedW;

            double py, my;
            if (TryNum(Opt(r, "power.wings.wing_py.power_w"), out py) && TryNum(Opt(r, "power.wings.wing_my.power_w"), out my))
            {
                p.HasWings = true;
                p.WingPyW = (float)py;
                p.WingMyW = (float)my;
                if (TryNum(Opt(r, "power.wings.wing_py.current_a"), out v)) p.WingPyA = (float)v;
                if (TryNum(Opt(r, "power.wings.wing_my.current_a"), out v)) p.WingMyA = (float)v;
            }

            double soc;
            if (TryNum(Opt(r, "power.battery.soc_pct"), out soc))
            {
                p.HasBattery = true;
                p.BatterySocPct = (float)soc;
                if (TryNum(Opt(r, "power.battery.voltage_v"), out v)) p.BatteryVoltageV = (float)v;
                if (TryNum(Opt(r, "power.battery.current_a"), out v)) p.BatteryCurrentA = (float)v;
                if (TryNum(Opt(r, "power.battery.temp_c"), out v)) p.BatteryTempC = (float)v;
                JToken ch = Opt(r, "power.battery.charging");
                p.BatteryCharging = ch != null && ch.Type == JTokenType.Boolean ? (bool)ch : p.BatteryCurrentA > 0f;
            }

            if (TryNum(Opt(r, "power.load_shed_stage"), out v) && v >= 0 && v <= 3) p.LoadShedStage = (int)v;
            f.Power = p;
        }

        static bool TryNum(JToken t, out double value)
        {
            value = 0.0;
            if (t == null || (t.Type != JTokenType.Float && t.Type != JTokenType.Integer)) return false;
            value = (double)t;
            return !double.IsNaN(value) && !double.IsInfinity(value);
        }

        static string Text(JToken t)
        {
            return t != null && t.Type == JTokenType.String ? t.ToString() : "";
        }

        static DeployInfo Deploy(JToken o, bool hasFraction)
        {
            var d = new DeployInfo { State = DeployState.Unknown, Fraction = 0f };
            if (o == null) return d;

            JToken s = (o as JObject) != null ? ((JObject)o)["state"] : null;
            if (s != null) d.State = MapState(s.ToString());

            JToken fr = (o as JObject) != null ? ((JObject)o)["fraction"] : null;
            if (hasFraction && fr != null && (fr.Type == JTokenType.Float || fr.Type == JTokenType.Integer))
            {
                d.RawFraction = (float)fr;
                d.HasRawFraction = true;
                d.Fraction = Mathf.Clamp01(d.RawFraction);
            }
            else
                d.Fraction = d.State == DeployState.Deployed ? 1f : 0f;

            return d;
        }

        static DeployState MapState(string s)
        {
            switch (s.ToUpperInvariant())
            {
                case "STOWED": return DeployState.Stowed;
                case "DEPLOYING": return DeployState.Deploying;
                case "DEPLOYED": return DeployState.Deployed;
                case "JAMMED": return DeployState.Jammed;
                default: return DeployState.Unknown;
            }
        }

        // ---- small helpers: dotted path lookup + number checks --------------

        static JToken Opt(JToken root, string path)
        {
            JToken t = root;
            foreach (string key in path.Split('.'))
            {
                var o = t as JObject;
                if (o == null) return null;
                t = o[key];
                if (t == null || t.Type == JTokenType.Null) return null;
            }
            return t;
        }

        static JToken Need(JToken root, string path)
        {
            JToken t = Opt(root, path);
            if (t == null) throw new FormatException("missing field: " + path);
            return t;
        }

        static float Num(JToken t, string name)
        {
            if (t.Type != JTokenType.Float && t.Type != JTokenType.Integer)
                throw new FormatException(name + " is not a number");
            float v = (float)t;
            if (float.IsNaN(v) || float.IsInfinity(v))
                throw new FormatException(name + " is NaN/Infinity");
            return v;
        }

        static Vector3 Vec3(JToken root, string path)
        {
            var a = Need(root, path) as JArray;
            if (a == null || a.Count != 3)
                throw new FormatException(path + " must have 3 numbers");
            return new Vector3(Num(a[0], path), Num(a[1], path), Num(a[2], path));
        }
    }
}
