using System;
using System.IO;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace EOSAT1
{
    /// <summary>
    /// One connection that carries one JSON object per line (TCP, ICD section 2) or per message (WebSocket), in both
    /// directions. The socket work runs on a background thread (ICD rule 5) and the link reconnects every 2 s when it
    /// drops (rule 4). Received lines are handed to OnLine on that background thread.
    ///
    /// Used by WsFrameSource (channels 1 and 2 over WebSocket) and by RequestClient (channel 3, TCP or WebSocket).
    /// TcpFrameSource keeps its own, older loop, which the LP tests already cover.
    /// </summary>
    public interface ILineLink : IDisposable
    {
        string Description { get; }
        bool Connected { get; }
        string LastError { get; }
        /// <summary>Called on the link's thread for every line / text message received.</summary>
        Action<string> OnLine { get; set; }
        /// <summary>Called on the link's thread each time a connection opens.</summary>
        Action OnOpen { get; set; }
        /// <summary>Called on the link's thread each time a connection closes or fails.</summary>
        Action OnClose { get; set; }
        /// <summary>Called on the link's thread with the reason, each time a connection attempt or a connection fails.</summary>
        Action<string> OnError { get; set; }
        void Start();
        void Stop();
        /// <summary>Queue one line (no newline needed). Never blocks; returns false (and why) if it cannot be sent now.</summary>
        bool Send(string line, out string error);
    }

    /// <summary>Base for the two links: the thread, the reconnect loop and the error text.</summary>
    public abstract class LineLinkBase : ILineLink
    {
        public const int ReconnectDelayMs = 2000;

        protected volatile bool running;
        protected volatile bool connected;
        volatile string lastError = "";
        Thread thread;

        public abstract string Description { get; }
        public bool Connected { get { return connected; } }
        public string LastError { get { return lastError; } }
        public Action<string> OnLine { get; set; }
        public Action OnOpen { get; set; }
        public Action OnClose { get; set; }
        public Action<string> OnError { get; set; }

        protected void SetError(string e) { lastError = e ?? ""; }

        public void Start()
        {
            if (running) return;
            running = true;
            thread = new Thread(Run) { IsBackground = true, Name = "EOSAT1-" + GetType().Name };
            thread.Start();
        }

        public void Stop()
        {
            running = false;
            Abort();
            if (thread != null) { thread.Join(500); thread = null; }
            connected = false;
        }

        public void Dispose() { Stop(); }

        public abstract bool Send(string line, out string error);

        /// <summary>One connection: connect, read until it ends. Throws on failure.</summary>
        protected abstract void RunOneConnection();
        /// <summary>Close the current connection from another thread (Stop).</summary>
        protected abstract void Abort();

        void Run()
        {
            while (running)
            {
                try
                {
                    RunOneConnection();
                    if (running) SetError("server closed the connection");
                }
                catch (Exception e)
                {
                    if (running) SetError(Root(e).Message);
                }
                finally
                {
                    bool was = connected;
                    connected = false;
                    if (was && OnClose != null) { try { OnClose(); } catch { } }
                }
                if (running && OnError != null && LastError.Length > 0) { try { OnError(LastError); } catch { } }
                for (int i = 0; i < ReconnectDelayMs / 100 && running; i++) Thread.Sleep(100);
            }
        }

        protected void Opened()
        {
            SetError("");
            connected = true;
            if (OnOpen != null) { try { OnOpen(); } catch { } }
        }

        protected void Deliver(string line)
        {
            if (OnLine == null || line == null) return;
            try { OnLine(line); } catch { }   // a bad line never stops the link (ICD rule 2)
        }

        public static Exception Root(Exception e)
        {
            while ((e is AggregateException || e is System.Reflection.TargetInvocationException || e is WebSocketException)
                   && e.InnerException != null) e = e.InnerException;
            return e;
        }
    }

    /// <summary>TCP, newline-delimited JSON (the cyber-range fallback, and vr_stub.py on 8104).</summary>
    public class TcpLineLink : LineLinkBase
    {
        const int ConnectTimeoutMs = 2000;
        readonly string host;
        readonly int port;
        readonly int silenceTimeoutMs;
        readonly object gate = new object();
        TcpClient client;
        NetworkStream stream;

        /// <param name="silenceTimeoutMs">Reconnect after this long without data (0 = never: a quiet channel such as requests).</param>
        public TcpLineLink(string host, int port, int silenceTimeoutMs)
        {
            this.host = host;
            this.port = port;
            this.silenceTimeoutMs = silenceTimeoutMs;
        }

        public string Host { get { return host; } }
        public int Port { get { return port; } }
        public override string Description { get { return "TCP " + host + ":" + port; } }

        protected override void RunOneConnection()
        {
            var c = new TcpClient();
            try
            {
                c.NoDelay = true;
                Task connect = c.ConnectAsync(host, port);
                if (!connect.Wait(ConnectTimeoutMs)) throw new IOException("connect timed out");
                NetworkStream s = c.GetStream();
                s.WriteTimeout = 1000;
                if (silenceTimeoutMs > 0) s.ReadTimeout = silenceTimeoutMs;
                lock (gate) { client = c; stream = s; }
                Opened();
                using (var reader = new StreamReader(s, Encoding.UTF8))
                {
                    string line;
                    while (running && (line = reader.ReadLine()) != null) Deliver(line);
                }
            }
            finally
            {
                lock (gate) { client = null; stream = null; }
                try { c.Close(); } catch { }
            }
        }

        protected override void Abort()
        {
            lock (gate) { try { if (client != null) client.Close(); } catch { } }
        }

        public override bool Send(string line, out string error)
        {
            error = null;
            lock (gate)
            {
                if (stream == null) { error = "not connected"; return false; }
                try
                {
                    byte[] bytes = Encoding.UTF8.GetBytes(line + "\n");
                    stream.Write(bytes, 0, bytes.Length);
                    return true;
                }
                catch (Exception e) { error = e.Message; SetError("send failed: " + e.Message); return false; }
            }
        }
    }

    /// <summary>
    /// WebSocket (ws:// or wss://), one JSON object per text message. Built on .NET's System.Net.WebSockets.ClientWebSocket,
    /// which ships with Unity's .NET Standard 2.1 profile: no package. This is the Design Day link
    /// (wss://ops.c2o.live/vr, /vr/power, /vr/requests, client 18 Nov 2026) and also reads vr_stub.py's ports 8101/8103/8105.
    /// </summary>
    public class WsLineLink : LineLinkBase
    {
        const int ConnectTimeoutMs = 8000;           // TLS takes longer than a plain TCP connect
        const int MaxMessageBytes = 1 << 20;         // a state frame is ~2 KB; anything this big is not ours
        readonly Uri uri;
        readonly int silenceTimeoutMs;
        readonly object gate = new object();
        ClientWebSocket socket;
        CancellationTokenSource cancel;
        Task lastSend;

        /// <param name="silenceTimeoutMs">Reconnect after this long without a message (0 = never: the request channel).</param>
        public WsLineLink(string url, int silenceTimeoutMs)
        {
            uri = new Uri(url.Trim());
            this.silenceTimeoutMs = silenceTimeoutMs;
        }

        public string Url { get { return uri.ToString(); } }
        public override string Description { get { return "WebSocket " + uri; } }

        protected override void RunOneConnection()
        {
            var ws = new ClientWebSocket();
            var cts = new CancellationTokenSource();
            try
            {
                ws.Options.KeepAliveInterval = TimeSpan.FromSeconds(15);
                lock (gate) { socket = ws; cancel = cts; lastSend = null; }

                Task connect = ws.ConnectAsync(uri, cts.Token);
                if (!connect.Wait(ConnectTimeoutMs)) throw new IOException("connect timed out (" + uri.Host + ")");
                if (connect.IsFaulted) throw Root(connect.Exception);
                Opened();

                var buffer = new byte[16384];
                var message = new MemoryStream();
                while (running && ws.State == WebSocketState.Open)
                {
                    Task<WebSocketReceiveResult> receive = ws.ReceiveAsync(new ArraySegment<byte>(buffer), cts.Token);
                    if (silenceTimeoutMs > 0)
                    {
                        if (!receive.Wait(silenceTimeoutMs))
                            throw new IOException("no data for " + (silenceTimeoutMs / 1000) + " s");
                    }
                    else
                    {
                        while (!receive.Wait(500)) if (!running) return;
                    }
                    WebSocketReceiveResult r = receive.Result;
                    if (r.MessageType == WebSocketMessageType.Close) return;

                    message.Write(buffer, 0, r.Count);
                    if (message.Length > MaxMessageBytes) { message.SetLength(0); Deliver("{oversized message}"); continue; }
                    if (!r.EndOfMessage) continue;

                    if (r.MessageType == WebSocketMessageType.Text)
                    {
                        string text = Encoding.UTF8.GetString(message.GetBuffer(), 0, (int)message.Length);
                        // normally one object per message; split anyway in case a server batches lines
                        foreach (string line in text.Split('\n'))
                            if (line.Trim().Length > 0) Deliver(line.TrimEnd('\r'));
                    }
                    message.SetLength(0);
                }
            }
            finally
            {
                lock (gate) { socket = null; cancel = null; lastSend = null; }
                try { cts.Cancel(); } catch { }
                try { ws.Abort(); } catch { }
                try { ws.Dispose(); } catch { }
            }
        }

        protected override void Abort()
        {
            lock (gate)
            {
                try { if (cancel != null) cancel.Cancel(); } catch { }
                try { if (socket != null) socket.Abort(); } catch { }
            }
        }

        public override bool Send(string line, out string error)
        {
            error = null;
            lock (gate)
            {
                if (socket == null || socket.State != WebSocketState.Open) { error = "not connected"; return false; }
                // ClientWebSocket allows one send at a time: if the previous one has not finished, drop this one rather
                // than block the render thread (status lines are sent once a second; a request can be pressed again)
                if (lastSend != null && !lastSend.IsCompleted) { error = "busy"; return false; }
                try
                {
                    byte[] bytes = Encoding.UTF8.GetBytes(line);
                    lastSend = socket.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, cancel.Token);
                    lastSend.ContinueWith(t => { if (t.IsFaulted) SetError("send failed: " + Root(t.Exception).Message); });
                    return true;
                }
                catch (Exception e) { error = Root(e).Message; SetError("send failed: " + error); return false; }
            }
        }
    }
}
