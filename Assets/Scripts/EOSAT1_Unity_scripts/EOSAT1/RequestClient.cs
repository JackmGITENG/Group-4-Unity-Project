using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace EOSAT1
{
    /// <summary>
    /// ICD smo-vr/1 issue 2, channel 3 (section 7a): the headset ASKS for a deployment; the flight director sees the
    /// proposal in the MCS and sends it or declines it. Nothing is commanded by this class.
    ///
    ///   headset -> {"type":"request","request":<name>,"team":...,"text":...}
    ///   server  -> request_ack (PENDING, maybe "duplicate":true), then request_update (SENT with tc_seq,
    ///              DECLINED with a note, or EXPIRED after 15 min); request_rejected if malformed, unknown,
    ///              more than one every 2 s, or more than 3 open on this connection.
    ///
    /// The four names are sent EXACTLY as the ICD gives them, in the VR axes: deploy_wing_py is the wing drawn on +Y
    /// (the spacecraft calls it its -Y wing). Never remap them.
    /// SENT only means the command left the ground; whether the part deployed is shown by deploy.* on channels 1/2.
    ///
    /// Socket work is on a background thread (ICD rule 5); reconnects every 2 s (rule 4); unknown message types and
    /// lines that do not parse are ignored (rules 1 and 2). The 2 s and 3-open limits are also enforced here, so the
    /// app never relies on the server to reject a burst of presses.
    /// </summary>
    public class RequestClient : IDisposable
    {
        public static readonly string[] Names = { "deploy_antenna", "deploy_wing_py", "deploy_wing_my", "deploy_both_wings" };
        public const double MinSecondsBetween = 2.0;
        public const int MaxOpen = 3;
        const int ConnectTimeoutMs = 2000;
        const int ReconnectDelayMs = 2000;

        public class Entry
        {
            public string Id = "";          // R1, R2 ... (from request_ack)
            public string Request = "";     // one of Names
            public string State = "";       // SENDING (no ack yet), PENDING, SENT, DECLINED, EXPIRED, REJECTED, LOST
            public string Note = "";
            public long TcSeq = -1;
            public bool Duplicate;
            public Entry Copy() { return (Entry)MemberwiseClone(); }
        }

        readonly string host;
        readonly int port;
        readonly string team;
        readonly object gate = new object();
        readonly List<Entry> entries = new List<Entry>();
        Thread thread;
        volatile bool running;
        volatile bool connected;
        TcpClient client;
        NetworkStream stream;
        double lastSendAt = -1e9;
        string lastError = "";

        public RequestClient(string host, int port, string team)
        {
            this.host = host;
            this.port = port;
            this.team = team ?? "";
        }

        public string Host { get { return host; } }
        public int Port { get { return port; } }
        public string Description { get { return "TCP " + host + ":" + port; } }
        public bool Connected { get { return connected; } }
        public string LastError { get { lock (gate) return lastError; } }

        /// <summary>A copy of the requests made on this connection, oldest first.</summary>
        public List<Entry> Snapshot()
        {
            lock (gate) return entries.ConvertAll(e => e.Copy());
        }

        public int OpenCount
        {
            get
            {
                lock (gate)
                {
                    int n = 0;
                    foreach (Entry e in entries) if (e.State == "SENDING" || e.State == "PENDING") n++;
                    return n;
                }
            }
        }

        /// <summary>Seconds until another request may be sent (0 = now).</summary>
        public double SecondsUntilAllowed
        {
            get { lock (gate) return Math.Max(0.0, MinSecondsBetween - (Clock.Now() - lastSendAt)); }
        }

        public void Start()
        {
            if (running) return;
            running = true;
            thread = new Thread(Run) { IsBackground = true, Name = "EOSAT1-RequestLink" };
            thread.Start();
        }

        public void Stop()
        {
            running = false;
            lock (gate)
            {
                try { if (client != null) client.Close(); } catch { }
            }
            if (thread != null) { thread.Join(500); thread = null; }
            connected = false;
        }

        public void Dispose() { Stop(); }

        /// <summary>
        /// Send one request. Returns null when it went out, otherwise a Loc key saying why not
        /// (rq_unknown, rq_not_connected, rq_too_fast, rq_too_many, rq_send_failed). Call from the main thread
        /// only after the user has confirmed (DC40).
        /// </summary>
        public string TrySend(string name, string text)
        {
            if (Array.IndexOf(Names, name) < 0) return "rq_unknown";
            lock (gate)
            {
                if (!connected || stream == null) return "rq_not_connected";
                double now = Clock.Now();
                if (now - lastSendAt < MinSecondsBetween) return "rq_too_fast";
                int open = 0;
                foreach (Entry e in entries) if (e.State == "SENDING" || e.State == "PENDING") open++;
                if (open >= MaxOpen) return "rq_too_many";

                var o = new JObject();
                o["type"] = "request";
                o["request"] = name;
                o["team"] = team;
                o["text"] = text ?? "";
                try
                {
                    byte[] bytes = Encoding.UTF8.GetBytes(o.ToString(Formatting.None) + "\n");
                    stream.Write(bytes, 0, bytes.Length);
                }
                catch (Exception e)
                {
                    lastError = e.Message;
                    return "rq_send_failed";
                }
                lastSendAt = now;
                entries.Add(new Entry { Request = name, State = "SENDING" });
                return null;
            }
        }

        // ------------------------------------------------------------------ reader thread

        void Run()
        {
            while (running)
            {
                TcpClient c = null;
                try
                {
                    c = new TcpClient();
                    c.NoDelay = true;
                    var connect = c.ConnectAsync(host, port);
                    if (!connect.Wait(ConnectTimeoutMs)) throw new IOException("connect timed out");
                    NetworkStream s = c.GetStream();
                    s.WriteTimeout = 1000;     // no read timeout: this channel is quiet until something happens
                    lock (gate) { client = c; stream = s; lastError = ""; }
                    connected = true;

                    using (var reader = new StreamReader(s, Encoding.UTF8))
                    {
                        string line;
                        while (running && (line = reader.ReadLine()) != null)
                            Handle(line);
                    }
                    lock (gate) lastError = "server closed the connection";
                }
                catch (Exception e)
                {
                    Exception root = e is AggregateException && e.InnerException != null ? e.InnerException : e;
                    lock (gate) lastError = root.Message;
                }
                finally
                {
                    connected = false;
                    lock (gate)
                    {
                        client = null;
                        stream = null;
                        // the server keeps requests per connection: answers to open ones will not reach us any more
                        foreach (Entry e in entries)
                            if (e.State == "SENDING" || e.State == "PENDING") { e.State = "LOST"; e.Note = "connection lost; ask the flight director"; }
                    }
                    try { if (c != null) c.Close(); } catch { }
                }
                for (int i = 0; i < ReconnectDelayMs / 100 && running; i++) Thread.Sleep(100);
            }
        }

        void Handle(string line)
        {
            JObject m;
            try { m = JObject.Parse(line); }
            catch { return; }                                   // a line that does not parse: skip it (ICD rule 2)
            string type = Str(m["type"]);
            lock (gate)
            {
                if (type == "request_ack")
                {
                    string id = Str(m["id"]);
                    bool dup = m["duplicate"] != null && m["duplicate"].Type == JTokenType.Boolean && (bool)m["duplicate"];
                    Entry sending = FirstSending(Str(m["request"]));
                    Entry existing = FindId(id);
                    if (dup && existing != null)
                    {
                        existing.Duplicate = true;              // the same team already had it open: keep the one entry
                        if (sending != null) entries.Remove(sending);
                    }
                    else if (sending != null)
                    {
                        sending.Id = id;
                        sending.State = Str(m["state"]).Length > 0 ? Str(m["state"]) : "PENDING";
                        sending.Duplicate = dup;
                    }
                }
                else if (type == "request_update")
                {
                    Entry e = FindId(Str(m["id"]));
                    if (e == null) return;
                    e.State = Str(m["state"]);
                    e.Note = Str(m["note"]);
                    JToken tc = m["tc_seq"];
                    e.TcSeq = tc != null && tc.Type == JTokenType.Integer ? (long)tc : -1;
                }
                else if (type == "request_rejected")
                {
                    Entry e = FirstSending(Str(m["request"]));
                    if (e != null) { e.State = "REJECTED"; e.Note = Str(m["reason"]); }
                    else lastError = Str(m["reason"]);
                }
                // hello, list replies and anything else: ignored (ICD rule 1)
            }
        }

        Entry FirstSending(string name)
        {
            foreach (Entry e in entries)
                if (e.State == "SENDING" && (name.Length == 0 || e.Request == name)) return e;
            return null;
        }

        Entry FindId(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            foreach (Entry e in entries) if (e.Id == id) return e;
            return null;
        }

        static string Str(JToken t)
        {
            return t != null && t.Type == JTokenType.String ? t.ToString() : "";
        }
    }
}
