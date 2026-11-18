using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace EOSAT1
{
    /// <summary>
    /// ICD smo-vr/1 issue 2, channel 3 (section 7a): the headset ASKS for a deployment; the flight director sees the
    /// proposal in the MCS and sends it or declines it. Nothing is commanded by this class.
    ///
    ///   headset -> {"type":"request","request":<name>,"team":...,"text":...}
    ///              {"type":"withdraw","id":"R3"}   (our own pending request)      {"type":"list"}   (state of ours)
    ///   server  -> hello (channel "requests", the list of requests), request_ack (PENDING, maybe "duplicate":true), then
    ///              request_update (SENT with tc_seq, DECLINED with a note, EXPIRED after 15 min, WITHDRAWN);
    ///              request_rejected if malformed, unknown, more than one every 2 s, or more than 3 open on this connection.
    ///
    /// The four names are sent EXACTLY as the ICD gives them, in the smo-vr/1 axes: deploy_wing_py is the wing on ICD +Y
    /// (the spacecraft, and the client's frame, call it the -Y wing). Never remap them; only the on-screen label follows
    /// the axis names shown (AxisConvention.WingLabel).
    /// SENT only means the command left the ground; whether the part deployed is shown by deploy.* on channels 1/2.
    ///
    /// Transport: TCP (port 8104, the cyber-range fallback) or WebSocket (wss://ops.c2o.live/vr/requests on Design Day),
    /// through ILineLink: background thread (ICD rule 5), reconnect every 2 s (rule 4); unknown message types and lines
    /// that do not parse are ignored (rules 1 and 2). The 2 s and 3-open limits are also enforced here, so the app never
    /// relies on the server to reject a burst of presses.
    ///
    /// The flight director is only there at set times (client, 18 Nov 2026: during his visit to the booth and at the joint
    /// test), so the page that uses this class is off unless the "Flight director present" switch is on.
    /// </summary>
    public class RequestClient : IDisposable
    {
        public static readonly string[] Names = { "deploy_antenna", "deploy_wing_py", "deploy_wing_my", "deploy_both_wings" };
        public const double MinSecondsBetween = 2.0;
        public const int MaxOpen = 3;
        public const double ExpiresAfterSeconds = 15 * 60;

        public class Entry
        {
            public string Id = "";          // R1, R2 ... (from request_ack)
            public string Request = "";     // one of Names
            public string State = "";       // SENDING (no ack yet), PENDING, SENT, DECLINED, EXPIRED, WITHDRAWN, REJECTED, LOST
            public string Note = "";
            public long TcSeq = -1;
            public bool Duplicate;
            public bool WithdrawAsked;      // we sent a withdraw and wait for the answer
            public double CreatedAt;        // Clock.Now() when it was sent
            public bool IsOpen { get { return State == "SENDING" || State == "PENDING"; } }
            public Entry Copy() { return (Entry)MemberwiseClone(); }
        }

        readonly ILineLink link;
        readonly string team;
        readonly object gate = new object();
        readonly List<Entry> entries = new List<Entry>();
        double lastSendAt = -1e9;
        string lastError = "";
        int helloCount;
        int controlAwaiting;                 // withdraw / list messages sent and not answered yet
        readonly List<string> offered = new List<string>();

        /// <summary>TCP channel 3 (normally port 8104).</summary>
        public RequestClient(string host, int port, string team) : this(new TcpLineLink(host, port, 0), team) { }

        /// <summary>WebSocket channel 3 (wss://ops.c2o.live/vr/requests, or ws://&lt;address&gt;:8105/vr/requests).</summary>
        public RequestClient(string url, string team) : this(new WsLineLink(url, 0), team) { }

        RequestClient(ILineLink link, string team)
        {
            this.link = link;
            this.team = team ?? "";
            link.OnLine = Handle;
            link.OnOpen = OnOpen;
            link.OnClose = OnClose;
        }

        /// <summary>What this client is connected to, to know whether a new one is needed when the settings change.</summary>
        public string Endpoint
        {
            get
            {
                var t = link as TcpLineLink;
                if (t != null) return "tcp://" + t.Host + ":" + t.Port;
                var w = link as WsLineLink;
                return w != null ? w.Url : "";
            }
        }
        public string Description { get { return link.Description; } }
        public bool Connected { get { return link.Connected; } }
        public string LastError
        {
            get
            {
                lock (gate) if (lastError.Length > 0) return lastError;
                return link.LastError;
            }
        }
        /// <summary>Request names the server listed in its hello (empty until the hello arrives).</summary>
        public List<string> Offered { get { lock (gate) return new List<string>(offered); } }
        public int HelloCount { get { lock (gate) return helloCount; } }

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
                    foreach (Entry e in entries) if (e.IsOpen) n++;
                    return n;
                }
            }
        }

        /// <summary>Seconds until another request may be sent (0 = now).</summary>
        public double SecondsUntilAllowed
        {
            get { lock (gate) return Math.Max(0.0, MinSecondsBetween - (Clock.Now() - lastSendAt)); }
        }

        public void Start() { link.Start(); }
        public void Stop() { link.Stop(); }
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
                if (!link.Connected) return "rq_not_connected";
                double now = Clock.Now();
                if (now - lastSendAt < MinSecondsBetween) return "rq_too_fast";
                int open = 0;
                foreach (Entry e in entries) if (e.IsOpen) open++;
                if (open >= MaxOpen) return "rq_too_many";

                var o = new JObject();
                o["type"] = "request";
                o["request"] = name;
                o["team"] = team;
                o["text"] = text ?? "";
                string err;
                if (!link.Send(o.ToString(Formatting.None), out err))
                {
                    lastError = err ?? "";
                    return "rq_send_failed";
                }
                lastError = "";
                lastSendAt = now;
                entries.Add(new Entry { Request = name, State = "SENDING", CreatedAt = now });
                return null;
            }
        }

        /// <summary>Withdraw one of our own PENDING requests (ICD 7a). Returns null when sent, otherwise a Loc key.</summary>
        public string TryWithdraw(string id)
        {
            lock (gate)
            {
                Entry e = FindId(id);
                if (e == null || e.State != "PENDING") return "rq_wd_not_pending";
                if (!link.Connected) return "rq_not_connected";
                var o = new JObject();
                o["type"] = "withdraw";
                o["id"] = id;
                string err;
                if (!link.Send(o.ToString(Formatting.None), out err)) { lastError = err ?? ""; return "rq_send_failed"; }
                e.WithdrawAsked = true;
                controlAwaiting++;
                return null;
            }
        }

        /// <summary>Ask the server for the state of our requests (ICD 7a). The answer updates the list.</summary>
        public bool RequestList()
        {
            string err;
            if (!link.Connected || !link.Send("{\"type\":\"list\"}", out err)) return false;
            lock (gate) controlAwaiting++;
            return true;
        }

        // ------------------------------------------------------------------ link thread

        void OnOpen()
        {
            bool lost;
            lock (gate)
            {
                lastError = "";
                controlAwaiting = 0;
                lost = entries.Exists(x => x.State == "LOST");
            }
            // the server keeps requests per connection, so this normally finds nothing; it is cheap and it is what
            // the ICD offers to resync. Only sent when something was lost.
            if (lost) RequestList();
        }

        void OnClose()
        {
            lock (gate)
            {
                // the server keeps requests per connection: answers to open ones will not reach us any more
                foreach (Entry e in entries)
                    if (e.IsOpen) { e.State = "LOST"; e.Note = "connection lost; ask the flight director"; }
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
                if (type == "hello")
                {
                    helloCount++;
                    offered.Clear();
                    var rq = m["requests"] as JObject;
                    if (rq != null) foreach (var p in rq.Properties()) offered.Add(p.Name);
                    var ra = m["requests"] as JArray;
                    if (ra != null) foreach (JToken t in ra) if (t.Type == JTokenType.String) offered.Add(t.ToString());
                }
                else if (type == "request_ack")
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
                    if (e.WithdrawAsked && controlAwaiting > 0) controlAwaiting--;
                    Apply(e, m);
                }
                else if (type == "request_rejected")
                {
                    string rname = Str(m["request"]);
                    Entry e = rname.Length == 0 && controlAwaiting > 0 ? null : FirstSending(rname);
                    if (e != null) { e.State = "REJECTED"; e.Note = Str(m["reason"]); }
                    else
                    {
                        // a withdraw or list the server refused (vr_stub.py does not support them)
                        Entry w = entries.Find(x => x.WithdrawAsked && x.State == "PENDING");
                        if (w != null) { w.WithdrawAsked = false; w.Note = Str(m["reason"]); }
                        if (controlAwaiting > 0) controlAwaiting--;
                        lastError = Str(m["reason"]);
                    }
                }
                else if (m["requests"] is JArray)
                {
                    // the answer to {"type":"list"}: one object per request of ours (fields as in request_update)
                    if (controlAwaiting > 0) controlAwaiting--;
                    foreach (JToken t in (JArray)m["requests"])
                    {
                        var o = t as JObject;
                        if (o == null) continue;
                        Entry e = FindId(Str(o["id"]));
                        if (e != null) Apply(e, o);
                    }
                }
                // anything else: ignored (ICD rule 1)
            }
        }

        static void Apply(Entry e, JObject m)
        {
            string state = Str(m["state"]);
            if (state.Length > 0) e.State = state;
            if (m["note"] != null) e.Note = Str(m["note"]);
            JToken tc = m["tc_seq"];
            if (tc != null && tc.Type == JTokenType.Integer) e.TcSeq = (long)tc;
            if (!e.IsOpen) e.WithdrawAsked = false;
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
