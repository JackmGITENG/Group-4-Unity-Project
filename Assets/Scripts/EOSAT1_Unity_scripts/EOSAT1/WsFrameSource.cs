namespace EOSAT1
{
    /// <summary>
    /// Reads the smo-vr/1 stream over WebSocket: one JSON object per text message, the same messages as on TCP
    /// (ICD section 2). This is the Design Day link (client, 18 Nov 2026): wss://ops.c2o.live/vr for channel 1, or
    /// /vr/power for channel 2. vr_stub.py serves the same on ws://&lt;address&gt;:8101/vr and :8103/vr.
    ///
    /// Like TcpFrameSource: socket work on a background thread (ICD rule 5), reconnect every 2 s when the link drops or
    /// goes silent for 5 s (rule 4; the server sends at least one message a second), optional status line back (section 7).
    /// </summary>
    public class WsFrameSource : FrameSourceBase
    {
        const int SilenceTimeoutMs = 5000;
        readonly WsLineLink link;

        public WsFrameSource(string url)
        {
            link = new WsLineLink(url, SilenceTimeoutMs);
            link.OnOpen = () => { ResetLinkState(); connected = true; SetError(""); };
            link.OnClose = () => { connected = false; SetError(link.LastError); };
            link.OnLine = HandleLine;
            link.OnError = e => { if (!connected) SetError(e); };     // a failed connect never opened, so OnClose does not run
        }

        public string Url { get { return link.Url; } }
        public override string Description { get { return link.Description; } }

        public override void Start()
        {
            if (running) return;
            running = true;
            link.Start();
        }

        public override void Stop()
        {
            running = false;
            link.Stop();
            connected = false;
            if (link.LastError.Length > 0) SetError(link.LastError);
        }

        public override void SendStatusLine(string json)
        {
            string err;
            link.Send(json, out err);    // a dropped status line is harmless: the next one follows in 1 s
        }
    }
}
