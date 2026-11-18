using System.Globalization;

namespace EOSAT1
{
    public enum HealthLevel { Ok, WaitingForData, Stale, BadData, Disconnected }

    /// <summary>
    /// Works out the ICD status word (section 7) and a warning level for the on-screen banner.
    /// Positive logic: a bit set = that thing works; 0 = nothing works, so a crashed
    /// headset can never look healthy. Bits 0-3 all set (15) = healthy.
    /// </summary>
    public class HealthMonitor
    {
        public const int RxOk = 0x0001;
        public const int ParseOk = 0x0002;
        public const int Rendering = 0x0004;
        public const int DataFresh = 0x0008;
        public const int DeployShown = 0x0010;
        public const int FramerateOk = 0x0020;
        public const int HealthyMask = 0x000F;

        public double StaleAfterSeconds = 2.0;   // DATA_FRESH: newest frame younger than this
        public double DeadAfterSeconds = 5.0;    // RX_OK: some frame within this time
        public float TargetFps = 72f;
        public string Team = "Artemis3-GP4";     // max 32 characters

        // set by the scene controller each frame
        public bool IsRendering;
        public bool IsDeploymentShown;
        public float Fps;

        public int StatusWord { get; private set; }
        public HealthLevel Level { get; private set; }
        public string Message { get; private set; }

        long lastBadCount;
        double lastBadChange = -1e9;

        /// <summary>Start again from "waiting for data" (the data source was changed).</summary>
        public void Reset()
        {
            lastBadCount = 0;
            lastBadChange = -1e9;
            StatusWord = 0;
            Level = HealthLevel.WaitingForData;
            Message = "Connected, waiting for the first frame";
        }

        public void Update(IFrameSource src)
        {
            double since = src.SecondsSinceLastFrame;
            // A replay the user paused on purpose is not a data loss: the newest frame is the one being looked at.
            bool held = src.Held;
            bool rx = src.Connected && (held || since < DeadAfterSeconds);
            bool fresh = held || since < StaleAfterSeconds;

            int w = 0;
            if (rx) w |= RxOk;
            if (src.LastLineParsedOk) w |= ParseOk;
            if (IsRendering) w |= Rendering;
            if (fresh) w |= DataFresh;
            if (IsDeploymentShown) w |= DeployShown;
            if (Fps >= TargetFps) w |= FramerateOk;
            StatusWord = w;

            double now = Clock.Now();
            long bad = src.BadLines;
            if (bad != lastBadCount)
            {
                lastBadCount = bad;
                lastBadChange = now;
            }
            bool recentBad = bad > 0 && now - lastBadChange < 5.0;

            if (!src.Connected)
            {
                Level = HealthLevel.Disconnected;
                Message = "No connection to the data source";
            }
            else if (src is FrameSourceBase && ((FrameSourceBase)src).SchemaBlocked)
            {
                // frames from a stream in another body frame / schema are refused rather than drawn turned 180 deg
                Level = HealthLevel.BadData;
                Message = "The stream uses another interface - frames not drawn; set the body frame on the Data link page";
            }
            else if (src.FramesReceived == 0)
            {
                Level = HealthLevel.WaitingForData;
                Message = "Connected, waiting for the first frame";
            }
            else if (!fresh)
            {
                Level = HealthLevel.Stale;
                Message = "Data is older than " + StaleAfterSeconds.ToString("0", CultureInfo.InvariantCulture)
                    + " s - display may be out of date";
            }
            else if (recentBad)
            {
                Level = HealthLevel.BadData;
                Message = "Unreadable data lines are being skipped";
            }
            else
            {
                Level = HealthLevel.Ok;
                Message = "all good";
            }
        }

        /// <summary>One line of JSON for the optional status reply (no trailing newline).</summary>
        public string BuildStatusJson(long seqAck)
        {
            string state = Level == HealthLevel.Ok ? "OK" : "WARN";
            return "{\"type\":\"status\",\"team\":\"" + Team + "\""
                + ",\"status_word\":" + StatusWord
                + ",\"state\":\"" + state + "\""
                + ",\"seq_ack\":" + seqAck
                + ",\"fps\":" + Fps.ToString("0.0", CultureInfo.InvariantCulture)
                + ",\"text\":\"" + Message + "\"}";
        }
    }
}
