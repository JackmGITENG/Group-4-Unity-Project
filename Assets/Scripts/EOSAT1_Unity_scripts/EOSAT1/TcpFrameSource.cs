using System;
using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace EOSAT1
{
    /// <summary>
    /// Reads newline-delimited JSON from the simulator (or vr_stub.py) on TCP port 8100.
    /// All socket work happens on a background thread (ICD rule 5).
    /// Reconnects every 2 s when the connection drops or goes silent for 5 s (ICD rule 4).
    /// </summary>
    public class TcpFrameSource : FrameSourceBase
    {
        const int ConnectTimeoutMs = 2000;
        const int ReadTimeoutMs = 5000;     // the server sends a keepalive at least once a second
        const int ReconnectDelayMs = 2000;

        readonly string host;
        readonly int port;
        readonly object writeLock = new object();

        Thread thread;
        TcpClient client;
        NetworkStream stream;

        public TcpFrameSource(string host, int port)
        {
            this.host = host;
            this.port = port;
        }

        public override string Description { get { return "TCP " + host + ":" + port; } }

        public override void Start()
        {
            if (running) return;
            running = true;
            thread = new Thread(Run);
            thread.IsBackground = true;
            thread.Name = "EOSAT1-TcpReader";
            thread.Start();
        }

        public override void Stop()
        {
            running = false;
            lock (writeLock)
            {
                try { if (client != null) client.Close(); } catch { }
            }
            if (thread != null)
            {
                thread.Join(500);
                thread = null;
            }
            connected = false;
        }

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
                    if (!connect.Wait(ConnectTimeoutMs))
                        throw new IOException("connect timed out");

                    NetworkStream s = c.GetStream();
                    s.ReadTimeout = ReadTimeoutMs;
                    s.WriteTimeout = 1000;

                    lock (writeLock) { client = c; stream = s; }
                    ResetLinkState();
                    connected = true;
                    SetError("");

                    using (var reader = new StreamReader(s, Encoding.UTF8))
                    {
                        string line;
                        while (running && (line = reader.ReadLine()) != null)
                            HandleLine(line);
                    }
                    SetError("server closed the connection");
                }
                catch (Exception e)
                {
                    Exception root = e is AggregateException && e.InnerException != null ? e.InnerException : e;
                    SetError(root.Message);
                }
                finally
                {
                    connected = false;
                    lock (writeLock) { client = null; stream = null; }
                    try { if (c != null) c.Close(); } catch { }
                }

                // wait before reconnecting, in small steps so Stop() returns quickly
                for (int i = 0; i < ReconnectDelayMs / 100 && running; i++)
                    Thread.Sleep(100);
            }
        }

        public override void SendStatusLine(string json)
        {
            try
            {
                lock (writeLock)
                {
                    if (stream == null) return;
                    byte[] bytes = Encoding.UTF8.GetBytes(json + "\n");
                    stream.Write(bytes, 0, bytes.Length);
                }
            }
            catch (Exception e)
            {
                SetError("status send failed: " + e.Message);
            }
        }
    }
}
