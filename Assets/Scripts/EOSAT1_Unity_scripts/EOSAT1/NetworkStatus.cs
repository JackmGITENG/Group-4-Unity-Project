using System;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Threading;

namespace EOSAT1
{
    /// <summary>
    /// A one-line network check for the Info page (Design Day task C): which network the PC is on (adapter type and
    /// IPv4 address, e.g. "Wi-Fi 192.168.137.1") and whether the client's cloud (ops.c2o.live, port 443) answers.
    /// Checked on a background thread every 20 s; nothing in the app needs a cable, and Air Link / Steam Link use the
    /// same network as this line shows. No data is sent: it only opens and closes a TCP connection.
    /// </summary>
    public static class NetworkStatus
    {
        public const string CloudHost = "ops.c2o.live";

        static Thread worker;
        static volatile string adapter = "";
        static volatile int cloud = -1;            // -1 not checked yet, 0 not reachable, 1 reachable
        static volatile string cloudError = "";
        static DateTime lastCheck = DateTime.MinValue;

        /// <summary>"Wi-Fi 192.168.1.23", "Ethernet 10.0.0.5", or "" when no network is up.</summary>
        public static string Adapter { get { Kick(); return adapter; } }
        /// <summary>-1 not checked yet, 0 not reachable, 1 reachable.</summary>
        public static int CloudReachable { get { Kick(); return cloud; } }
        public static string CloudError { get { return cloudError; } }

        static void Kick()
        {
            if (worker != null && worker.IsAlive) return;
            if ((DateTime.UtcNow - lastCheck).TotalSeconds < 20 && cloud != -1) return;
            lastCheck = DateTime.UtcNow;
            worker = new Thread(Check) { IsBackground = true, Name = "EOSAT1-NetworkStatus" };
            worker.Start();
        }

        static void Check()
        {
            try
            {
                string best = "";
                foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up) continue;
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback || ni.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;
                    foreach (UnicastIPAddressInformation a in ni.GetIPProperties().UnicastAddresses)
                    {
                        if (a.Address.AddressFamily != AddressFamily.InterNetwork || IPAddress.IsLoopback(a.Address)) continue;
                        string kind = ni.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 ? "Wi-Fi"
                            : ni.NetworkInterfaceType == NetworkInterfaceType.Ethernet ? "Ethernet" : ni.NetworkInterfaceType.ToString();
                        bool hasGateway = ni.GetIPProperties().GatewayAddresses.Count > 0;
                        string s = kind + " " + a.Address;
                        if (best.Length == 0 || hasGateway) best = s;      // prefer the adapter that has a gateway (the one in use)
                        if (hasGateway) break;
                    }
                }
                adapter = best;
            }
            catch (Exception) { adapter = ""; }

            try
            {
                using (var c = new TcpClient())
                {
                    IAsyncResult r = c.BeginConnect(CloudHost, 443, null, null);
                    bool ok = r.AsyncWaitHandle.WaitOne(4000) && c.Connected;
                    if (ok) c.EndConnect(r);
                    cloud = ok ? 1 : 0;
                    cloudError = ok ? "" : "no answer in 4 s";
                }
            }
            catch (Exception e)
            {
                cloud = 0;
                cloudError = e.Message;
            }
        }
    }
}
