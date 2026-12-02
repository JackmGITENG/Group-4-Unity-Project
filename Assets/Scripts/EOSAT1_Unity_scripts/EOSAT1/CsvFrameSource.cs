using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using Newtonsoft.Json.Linq;

namespace EOSAT1
{
    /// <summary>
    /// Replays sample_vr_frames.csv. Each row is rebuilt into the same JSON the socket would
    /// carry and pushed through FrameParser, so CSV and live data take the SAME code path
    /// (target spec DC8: identical display from identical data).
    /// Column names follow the ICD flattening: nested names joined with "_",
    /// vectors as _x/_y/_z, quaternion as _x/_y/_z/_w, booleans as 0/1.
    ///
    /// Two different ways to stop the rows, on purpose:
    ///   UserPaused        the user pressed Pause. The source reports Held, so no data warning is raised.
    ///   SimulateDataLoss  the LP test harness (Test 8) cuts the feed to check that the warning DOES appear.
    /// </summary>
    public class CsvFrameSource : FrameSourceBase
    {
        static readonly double[] PlaybackSpeeds = { 0.25, 0.5, 1.0, 2.0, 3.0, 4.0, 5.0, 6.0, 7.0, 8.0, 9.0, 10.0 };   // 1x steps up to 10x, 30 Nov 2026
        const int DefaultSpeedIndex = 2;

        struct Command
        {
            public bool Absolute;   // true: go to row Value; false: step by Value rows
            public int Value;
        }

        readonly List<string> jsonRows = new List<string>();
        readonly double framesPerSecond;
        readonly bool loop;
        readonly ConcurrentQueue<Command> commands = new ConcurrentQueue<Command>();
        Thread thread;
        volatile bool userPaused;
        volatile bool resumePending;   // resumed, but the next row has not been delivered yet
        volatile bool simulateDataLoss;
        volatile int speedIndex = DefaultSpeedIndex;
        volatile int currentRow = -1;
        volatile bool atEnd;

        /// <param name="framesPerSecond">1 = the rate of the real feed. Higher = faster replay.</param>
        public CsvFrameSource(string csvText, double framesPerSecond, bool loop)
        {
            this.framesPerSecond = framesPerSecond > 0 ? framesPerSecond : 1.0;
            this.loop = loop;

            string[] lines = csvText.Split('\n');
            Dictionary<string, int> idx = null;
            foreach (string raw in lines)
            {
                string line = raw.Trim();
                if (line.Length == 0) continue;
                string[] cells = line.Split(',');
                if (idx == null)
                {
                    idx = new Dictionary<string, int>();
                    for (int i = 0; i < cells.Length; i++) idx[cells[i].Trim()] = i;
                    continue;
                }
                jsonRows.Add(RowToJson(idx, cells));
            }
        }

        /// <summary>
        /// Replays lines that are already JSON, exactly as they came over the socket: a session recorded by
        /// SessionRecorder (or by vr_client_example.py --record). Lines that are not "state" frames are skipped
        /// by the parser as usual.
        /// </summary>
        public static CsvFrameSource FromJsonLines(IEnumerable<string> lines, double framesPerSecond, bool loop, string label)
        {
            var src = new CsvFrameSource("", framesPerSecond, loop);
            foreach (string raw in lines)
            {
                string line = raw.Trim();
                if (line.Length > 0 && line.Contains("\"state\"")) src.jsonRows.Add(line);
            }
            src.label = label;
            return src;
        }

        string label;

        /// <summary>The user paused the replay. Rows stop, the display holds, and no data warning is raised.</summary>
        public bool UserPaused
        {
            get { return userPaused; }
            set
            {
                if (userPaused && !value) resumePending = true;   // still "held" until the next row arrives
                userPaused = value;
            }
        }

        /// <summary>Test 8 only: stop delivering rows as if the feed was lost, so the data warning must appear.</summary>
        public bool SimulateDataLoss { get { return simulateDataLoss; } set { simulateDataLoss = value; } }

        /// <summary>Held = no new rows on purpose: the user paused, or a recording that does not loop has reached
        /// its end. Neither is a data loss.</summary>
        public override bool Held { get { return (userPaused || resumePending || atEnd) && !simulateDataLoss; } }

        /// <summary>True once a non-looping replay has delivered its last row.</summary>
        public bool AtEnd { get { return atEnd; } }

        public int RowCount { get { return jsonRows.Count; } }

        /// <summary>Index of the row delivered last (-1 before the first one).</summary>
        public int CurrentRow { get { return currentRow; } }

        /// <summary>Simulator seconds between two rows of the file (from met_s of the first two rows; 1 if unknown).</summary>
        public double SecondsPerRow
        {
            get
            {
                if (secondsPerRow > 0) return secondsPerRow;
                secondsPerRow = 1.0;
                if (jsonRows.Count >= 2)
                {
                    StateFrame a, b;
                    string err;
                    if (FrameParser.Parse(jsonRows[0], out a, out err) == ParseKind.State && FrameParser.Parse(jsonRows[1], out b, out err) == ParseKind.State)
                    {
                        double d = (b.SimTimeUtc - a.SimTimeUtc).TotalSeconds;
                        if (d > 0.01) secondsPerRow = d;
                    }
                }
                return secondsPerRow;
            }
        }
        double secondsPerRow;

        /// <summary>Every row rebuilt as the JSON line the socket would carry (used by the LP tests).</summary>
        public IList<string> JsonRows { get { return jsonRows; } }

        public double PlaybackSpeed { get { return PlaybackSpeeds[speedIndex]; } }

        /// <summary>Rows per second at speed 1 (the rate the file is fed at).</summary>
        public double BaseFramesPerSecond { get { return framesPerSecond; } }

        public override string Description
        {
            get { return (label ?? "CSV replay") + " (" + jsonRows.Count + " rows, " + framesPerSecond + " frames/s)"; }
        }

        public override void Start()
        {
            if (running) return;
            running = true;
            connected = true;
            thread = new Thread(Run);
            thread.IsBackground = true;
            thread.Name = "EOSAT1-CsvPlayer";
            thread.Start();
        }

        public override void Stop()
        {
            running = false;
            if (thread != null)
            {
                thread.Join(500);
                thread = null;
            }
            connected = false;
        }

        /// <summary>+1 = one step faster, -1 = one step slower (0.25x to 10x).</summary>
        public void ChangePlaybackSpeed(int direction)
        {
            speedIndex = Math.Max(0, Math.Min(PlaybackSpeeds.Length - 1, speedIndex + direction));
        }

        /// <summary>Back to the first row, playing.</summary>
        public void RestartPlayback()
        {
            SeekRow(0);
            UserPaused = false;
        }

        /// <summary>Move by a number of rows (works while paused: that one row is shown).</summary>
        public void SkipPlayback(int rows)
        {
            if (rows == 0) return;
            Command c;
            c.Absolute = false;
            c.Value = rows;
            commands.Enqueue(c);
        }

        /// <summary>Jump to a row (works while paused: that row is shown).</summary>
        public void SeekRow(int row)
        {
            Command c;
            c.Absolute = true;
            c.Value = row;
            commands.Enqueue(c);
        }

        void Run()
        {
            int nextRow = 0;

            while (running)
            {
                int count = jsonRows.Count;
                if (count == 0)
                {
                    Thread.Sleep(20);
                    continue;
                }

                int rowToShow;
                Command command;
                if (commands.TryDequeue(out command))
                {
                    int target = command.Absolute ? command.Value : currentRow + command.Value;
                    target = Math.Max(0, Math.Min(count - 1, target));
                    if (!command.Absolute && target == currentRow) continue;   // already at the first or last row
                    rowToShow = target;
                }
                else
                {
                    atEnd = nextRow >= count;
                    if (userPaused || simulateDataLoss || atEnd)
                    {
                        Thread.Sleep(20);
                        continue;
                    }
                    rowToShow = nextRow;
                }

                HandleLine(jsonRows[rowToShow]);
                resumePending = false;
                currentRow = rowToShow;
                nextRow = rowToShow + 1;
                if (loop && nextRow == count) nextRow = 0;

                double delay = 1000.0 / (framesPerSecond * PlaybackSpeed);
                int delayMs = (int)Math.Max(1.0, Math.Min(int.MaxValue, delay));
                while (delayMs > 0 && running && commands.IsEmpty)
                {
                    int sleepMs = Math.Min(20, delayMs);
                    Thread.Sleep(sleepMs);
                    delayMs -= sleepMs;
                }
            }
        }

        // ---------------------------------------------------------------

        static string RowToJson(Dictionary<string, int> idx, string[] c)
        {
            var o = new JObject();
            o["type"] = "state";

            Put(o, "seq", Num(idx, c, "seq"));
            Put(o, "sim_time", Str(idx, c, "sim_time"));
            Put(o, "met_s", Num(idx, c, "met_s"));
            Put(o, "speed", Num(idx, c, "speed"));

            Put(o, "tick", Num(idx, c, "tick"));

            Put(o, "orbit.pos_eci_km", Arr(idx, c, "orbit_pos_eci_km_", "xyz"));
            Put(o, "orbit.vel_eci_km_s", Arr(idx, c, "orbit_vel_eci_km_s_", "xyz"));
            Put(o, "orbit.lat_deg", Num(idx, c, "orbit_lat_deg"));
            Put(o, "orbit.lon_deg", Num(idx, c, "orbit_lon_deg"));
            Put(o, "orbit.alt_km", Num(idx, c, "orbit_alt_km"));
            Put(o, "attitude.rate_body_deg_s", Arr(idx, c, "attitude_rate_body_deg_s_", "xyz"));
            Put(o, "attitude.pointing", Str(idx, c, "attitude_pointing"));
            Put(o, "attitude.q_body_to_eci", Arr(idx, c, "attitude_q_body_to_eci_", "xyzw"));
            Put(o, "attitude.aocs_mode", Str(idx, c, "attitude_aocs_mode"));
            Put(o, "sun.dir_eci", Arr(idx, c, "sun_dir_eci_", "xyz"));
            Put(o, "sun.in_eclipse", Bool(idx, c, "sun_in_eclipse"));
            Put(o, "sun.sun_fraction", Num(idx, c, "sun_sun_fraction"));
            Put(o, "earth.gmst_deg", Num(idx, c, "earth_gmst_deg"));

            Put(o, "deploy.wing_py.state", Str(idx, c, "deploy_wing_py_state"));
            Put(o, "deploy.wing_py.fraction", Num(idx, c, "deploy_wing_py_fraction"));
            Put(o, "deploy.wing_my.state", Str(idx, c, "deploy_wing_my_state"));
            Put(o, "deploy.wing_my.fraction", Num(idx, c, "deploy_wing_my_fraction"));
            Put(o, "deploy.antenna.state", Str(idx, c, "deploy_antenna_state"));
            Put(o, "deploy.antenna.deployed", Bool(idx, c, "deploy_antenna_deployed"));
            Put(o, "deploy.antenna.sensor", Str(idx, c, "deploy_antenna_sensor"));

            Put(o, "mission.sc_mode", Str(idx, c, "mission_sc_mode"));
            Put(o, "mission.phase", Str(idx, c, "mission_phase"));
            Put(o, "mission.in_contact", Bool(idx, c, "mission_in_contact"));
            Put(o, "mission.ground_station", Str(idx, c, "mission_ground_station"));

            // channel-2 power columns (sample_vr_power.csv, ICD section 5a). Absent in sample_vr_frames.csv, so nothing
            // is added there. power_wings_sada_angle_deg is DO NOT USE and is not copied.
            Put(o, "power.bus_voltage_v", Num(idx, c, "power_bus_voltage_v"));
            Put(o, "power.generated_w", Num(idx, c, "power_generated_w"));
            Put(o, "power.consumed_w", Num(idx, c, "power_consumed_w"));
            Put(o, "power.net_w", Num(idx, c, "power_net_w"));
            foreach (string w in new[] { "wing_py", "wing_my" })
            {
                Put(o, "power.wings." + w + ".current_a", Num(idx, c, "power_wings_" + w + "_current_a"));
                Put(o, "power.wings." + w + ".power_w", Num(idx, c, "power_wings_" + w + "_power_w"));
                Put(o, "power.wings." + w + ".deployed", Bool(idx, c, "power_wings_" + w + "_deployed"));
            }
            Put(o, "power.battery.soc_pct", Num(idx, c, "power_battery_soc_pct"));
            Put(o, "power.battery.voltage_v", Num(idx, c, "power_battery_voltage_v"));
            Put(o, "power.battery.current_a", Num(idx, c, "power_battery_current_a"));
            Put(o, "power.battery.charging", Bool(idx, c, "power_battery_charging"));
            Put(o, "power.battery.temp_c", Num(idx, c, "power_battery_temp_c"));
            Put(o, "power.load_shed_stage", Num(idx, c, "power_load_shed_stage"));

            return o.ToString(Newtonsoft.Json.Formatting.None);
        }

        static string Cell(Dictionary<string, int> idx, string[] c, string name)
        {
            int i;
            if (!idx.TryGetValue(name, out i) || i >= c.Length) return null;
            string s = c[i].Trim();
            return s.Length == 0 ? null : s;
        }

        static JToken Str(Dictionary<string, int> idx, string[] c, string name)
        {
            string s = Cell(idx, c, name);
            return s == null ? null : new JValue(s);
        }

        static JToken Num(Dictionary<string, int> idx, string[] c, string name)
        {
            string s = Cell(idx, c, name);
            double d;
            if (s != null && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out d))
                return new JValue(d);
            return null;
        }

        static JToken Bool(Dictionary<string, int> idx, string[] c, string name)
        {
            string s = Cell(idx, c, name);
            if (s == null) return null;
            bool v = s == "1" || s.Equals("true", StringComparison.OrdinalIgnoreCase);
            return new JValue(v);
        }

        static JToken Arr(Dictionary<string, int> idx, string[] c, string prefix, string suffixes)
        {
            var a = new JArray();
            foreach (char s in suffixes)
            {
                JToken t = Num(idx, c, prefix + s);
                if (t == null) return null;
                a.Add(t);
            }
            return a;
        }

        static void Put(JObject root, string path, JToken value)
        {
            if (value == null) return;
            string[] keys = path.Split('.');
            JObject cur = root;
            for (int i = 0; i < keys.Length - 1; i++)
            {
                JObject next = cur[keys[i]] as JObject;
                if (next == null)
                {
                    next = new JObject();
                    cur[keys[i]] = next;
                }
                cur = next;
            }
            cur[keys[keys.Length - 1]] = value;
        }
    }
}
