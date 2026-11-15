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
            ParseKind kind = FrameParser.Parse(line, out f, out err);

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
