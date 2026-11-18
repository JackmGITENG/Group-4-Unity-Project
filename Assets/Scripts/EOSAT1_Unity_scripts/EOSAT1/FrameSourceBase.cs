using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Threading;

namespace EOSAT1
{
    /// <summary>Thread-safe wall clock in seconds (usable from background threads).</summary>
    public static class Clock
    {
        public static double Now()
        {
            return Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
        }
    }

    /// <summary>
    /// Everything after this interface must NOT care where frames come from
    /// (CSV file, TCP socket, later WebSocket). That is the client's requirement.
    /// </summary>
    public interface IFrameSource : IDisposable
    {
        string Description { get; }
        void Start();
        void Stop();

        /// <summary>Call from the main thread. Returns false when nothing is waiting.</summary>
        bool TryDequeue(out StateFrame frame);

        bool Connected { get; }
        long FramesReceived { get; }
        long BadLines { get; }
        bool LastLineParsedOk { get; }
        double SecondsSinceLastFrame { get; }   // +Infinity if no frame yet

        /// <summary>True while the source is holding on purpose (the user paused a recorded replay).
        /// No new frames arrive, but that is not a data loss, so no warning is raised.</summary>
        bool Held { get; }
        string LastError { get; }

        /// <summary>Optional status line back to the server (ICD section 7). May do nothing.</summary>
        void SendStatusLine(string json);
    }

    public abstract class FrameSourceBase : IFrameSource
    {
        const int MaxQueued = 256;

        readonly ConcurrentQueue<StateFrame> queue = new ConcurrentQueue<StateFrame>();
        long framesReceived;
        long badLines;
        long lastFrameStamp;                       // Stopwatch ticks, 0 = never
        volatile bool lastLineOk;
        volatile string lastError = "";

        protected volatile bool connected;
        protected volatile bool running;
        volatile bool schemaBlocked;               // the last hello was a schema this client does not read

        /// <summary>Body frame of this source's stream (live links take it from the settings; files are always Nadir).</summary>
        public BodyFrame.Kind InputFrame = BodyFrame.Kind.Nadir;
        /// <summary>Zenith streams only: the stream names the wings by the spacecraft's own sides (see BodyFrame).</summary>
        public bool SwapSideNames;

        /// <summary>True while state frames are refused because the stream announced another schema (see FrameParser).</summary>
        public bool SchemaBlocked { get { return schemaBlocked; } }

        /// <summary>Call when a new connection opens: its own hello decides again whether its frames are read.</summary>
        protected void ResetLinkState() { schemaBlocked = false; }

        public abstract string Description { get; }
        public abstract void Start();
        public abstract void Stop();
        public virtual void SendStatusLine(string json) { }

        public bool Connected { get { return connected; } }
        public virtual bool Held { get { return false; } }
        public long FramesReceived { get { return Interlocked.Read(ref framesReceived); } }
        public long BadLines { get { return Interlocked.Read(ref badLines); } }
        public bool LastLineParsedOk { get { return lastLineOk; } }
        public string LastError { get { return lastError; } }

        public double SecondsSinceLastFrame
        {
            get
            {
                long s = Interlocked.Read(ref lastFrameStamp);
                if (s == 0) return double.PositiveInfinity;
                return (Stopwatch.GetTimestamp() - s) / (double)Stopwatch.Frequency;
            }
        }

        public bool TryDequeue(out StateFrame frame)
        {
            return queue.TryDequeue(out frame);
        }

        protected void SetError(string message)
        {
            lastError = message ?? "";
        }

        /// <summary>Called on the reader thread for every line received.</summary>
        protected void HandleLine(string line)
        {
            StateFrame f;
            string err;
            ParseKind kind = FrameParser.Parse(line, InputFrame, SwapSideNames, out f, out err);

            // A hello with a schema we do not read (for example a +Z zenith stream while the body frame is set to nadir):
            // its frames would be drawn with the wrong axes (the spacecraft turned 180 deg), so they are refused until a
            // connection sends a hello we do read. Each refused frame counts as a bad line, so the data warning shows.
            if (kind == ParseKind.Bad && err != null && err.StartsWith(FrameParser.SchemaErrorPrefix, StringComparison.Ordinal))
                schemaBlocked = true;
            else if (kind == ParseKind.Hello)
                schemaBlocked = false;
            else if (kind == ParseKind.State && schemaBlocked)
            {
                kind = ParseKind.Bad;
                err = FrameParser.SchemaErrorPrefix + ": frames not drawn (set the body frame to match the stream)";
            }

            switch (kind)
            {
                case ParseKind.State:
                    f.ReceivedAtRealtime = Clock.Now();
                    queue.Enqueue(f);
                    // If the main thread falls behind, drop the OLDEST frames (keep the newest).
                    StateFrame dropped;
                    while (queue.Count > MaxQueued && queue.TryDequeue(out dropped)) { }
                    Interlocked.Increment(ref framesReceived);
                    Interlocked.Exchange(ref lastFrameStamp, Stopwatch.GetTimestamp());
                    lastLineOk = true;
                    break;

                case ParseKind.Bad:
                    Interlocked.Increment(ref badLines);
                    lastLineOk = false;
                    SetError(err);
                    break;

                default:      // Hello / Ignored: nothing to do
                    break;
            }
        }

        public void Dispose()
        {
            Stop();
        }
    }
}
