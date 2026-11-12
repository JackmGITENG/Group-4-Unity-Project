using System.Collections.Concurrent;
using System;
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
    /// </summary>
    public class CsvFrameSource : FrameSourceBase
    {
        readonly List<string> jsonRows = new List<string>();
        readonly double framesPerSecond;
        readonly bool loop;
        Thread thread;
        volatile bool paused;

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

        /// <summary>While true no new frames are delivered (used to test the lost-data warning, Test 8).</summary>
        public bool Paused { get { return paused; } set { paused = value; } }

        public int RowCount { get { return jsonRows.Count; } }

        /// <summary>Every row rebuilt as the JSON line the socket would carry (used by the LP tests).</summary>
        public IList<string> JsonRows { get { return jsonRows; } }

        public override string Description
        {
            get { return "CSV replay (" + jsonRows.Count + " rows, " + framesPerSecond + " frames/s)"; }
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

        static readonly double[] playbackSpeeds = { 0.25, 0.5, 1.0, 2.0, 4.0 };
volatile int speedIndex = 2;
readonly ConcurrentQueue<int> playbackCommands = new ConcurrentQueue<int>();

public double PlaybackSpeed => playbackSpeeds[speedIndex];

public void ChangePlaybackSpeed(int direction)
{
    speedIndex = Math.Max(0, Math.Min(playbackSpeeds.Length - 1,
        speedIndex + direction));
}

public void RestartPlayback()
{
    playbackCommands.Enqueue(0);
    Paused = false;
}

public void SkipPlayback(int direction)
{
    if (direction != 0)
        playbackCommands.Enqueue(Math.Sign(direction));
}

void Run()
{
    int nextRow = 0;
    int lastShownRow = -1;

    while (running)
    {
        if (jsonRows.Count == 0)
        {
            Thread.Sleep(20);
            continue;
        }

        int rowToShow;
        if (playbackCommands.TryDequeue(out int command))
        {
            if (command == 0)
            {
                rowToShow = 0;
            }
            else
            {
                int targetRow = Math.Max(0,
                    Math.Min(jsonRows.Count - 1, lastShownRow + command));

                if (targetRow == lastShownRow)
                    continue;

                rowToShow = targetRow;
            }
        }
        else
        {
            if (paused || nextRow >= jsonRows.Count)
            {
                Thread.Sleep(20);
                continue;
            }

            rowToShow = nextRow;
        }

        HandleLine(jsonRows[rowToShow]);
        lastShownRow = rowToShow;
        nextRow = rowToShow + 1;

        if (loop && nextRow == jsonRows.Count)
            nextRow = 0;

        double delay = 1000.0 / (framesPerSecond * PlaybackSpeed);
        int delayMs = (int)Math.Max(1.0, Math.Min(int.MaxValue, delay));

        while (delayMs > 0 && running && playbackCommands.IsEmpty)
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

            Put(o, "orbit.pos_eci_km", Arr(idx, c, "orbit_pos_eci_km_", "xyz"));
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
            Put(o, "deploy.sada_angle_deg", Num(idx, c, "deploy_sada_angle_deg"));
            Put(o, "deploy.antenna.state", Str(idx, c, "deploy_antenna_state"));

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
