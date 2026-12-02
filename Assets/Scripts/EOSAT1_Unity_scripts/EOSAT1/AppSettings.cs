using System;
using System.Globalization;
using System.IO;
using UnityEngine;

namespace EOSAT1
{
    /// <summary>
    /// Settings that can be changed WITHOUT rebuilding the app. They live in a small text file,
    /// eosat1_settings.json, next to the .exe (or next to the project in the Editor), are changed from the
    /// VR menu, and can be edited in Notepad. An empty value means "use the value set in the Unity scene".
    ///
    /// Command line switches win over the file for that run:
    ///   -source csv|tcp|ws    -host 192.168.1.20    -port 8100    -url wss://ops.c2o.live/vr
    ///   -powerurl wss://ops.c2o.live/vr/power    -requesturl wss://ops.c2o.live/vr/requests
    ///   -powerport 8102    -requestport 8104    -requesthost 192.168.1.20    (TCP fallback; giving one also turns it on)
    ///   -groundtrack https://wall.c2o.live    -team Artemis3-GP4    -axes client|icd
    ///   -quality high|medium|low    -noautoquality
    ///
    /// Design Day (client, 18 Nov 2026): the cloud WebSocket addresses, source "ws". TCP stays as the fallback (the
    /// client's laptop on the cyber-range network). Channels 2 (power) and 3 (requests) are optional: power is on only
    /// when powerOn is true, and requests only while the "Flight director present" switch is on in the VR menu
    /// (requestsAtStart turns it on at start, for testing against vr_stub.py).
    /// </summary>
    [Serializable]
    public class AppSettings
    {
        public const string CloudStateUrl = "wss://ops.c2o.live/vr";
        public const string CloudPowerUrl = "wss://ops.c2o.live/vr/power";
        public const string CloudRequestUrl = "wss://ops.c2o.live/vr/requests";
        public const string ClientGroundTrackUrl = "https://wall.c2o.live";
        public const string DefaultTeam = "Artemis3-GP4";

        [Tooltip("\"ws\" = WebSocket (cloud, Design Day), \"tcp\" = TCP (simulator laptop / vr_stub.py), \"csv\" = the sample file built into the app, empty = as set in the scene")]
        public string source = "";
        [Tooltip("TCP channel 1: address of the simulator or vr_stub.py")]
        public string host = "";
        [Tooltip("TCP channel 1 port, normally 8100")]
        public int port = 0;
        [Tooltip("WebSocket channel 1 (state). Cloud: wss://ops.c2o.live/vr; vr_stub.py: ws://<address>:8101/vr")]
        public string url = CloudStateUrl;
        [Tooltip("WebSocket channel 2 (power). Cloud: wss://ops.c2o.live/vr/power; vr_stub.py: ws://<address>:8103/vr")]
        public string powerUrl = CloudPowerUrl;
        [Tooltip("WebSocket channel 3 (requests). Cloud: wss://ops.c2o.live/vr/requests; vr_stub.py: ws://<address>:8105/vr/requests")]
        public string requestUrl = CloudRequestUrl;
        [Tooltip("Show channel 2 (power). Optional (client, 18 Nov 2026).")]
        public bool powerOn = false;
        [Tooltip("Start with the request page on (\"Flight director present\"). Normally false: switch it on in the menu when the flight director is there.")]
        public bool requestsAtStart = false;
        [Tooltip("TCP channel 2 (power) port, normally 8102")]
        public int powerPort = 8102;
        [Tooltip("TCP channel 3 (requests) port, normally 8104")]
        public int requestPort = 8104;
        [Tooltip("Host of the TCP request channel (it runs on the MCS host). Empty = the same address as the data link.")]
        public string requestHost = "";
        [Tooltip("The client's ground track web page (live sim only).")]
        public string groundTrackUrl = ClientGroundTrackUrl;
        [Tooltip("Show a picture of the ground track page on the headset panel, refreshed every groundTrackSnapshotSeconds (needs Microsoft Edge). Off = open it in the PC browser only.")]
        public bool groundTrackSnapshot = true;     // on by default since 24 Nov 2026: the browser is no use inside the headset
        public int groundTrackSnapshotSeconds = 15;
        [Tooltip("Ground-track picture zoom (1 to 2): the page's text and map are drawn this many times bigger in the picture. 1 = the whole page as before; too high may cut off the right side of the page.")]
        public float groundTrackZoom = 1.3f;
        [Tooltip("\"en\" or \"fr\"")]
        public string language = "en";
        [Tooltip("Team name sent in the status line and in requests (max 32 characters). Empty = the name set in the scene.")]
        public string team = DefaultTeam;
        [Tooltip("Which axis names to show: \"client\" (+Z zenith, Y panel axis, X flight; client 18 Nov 2026) or \"icd\" (smo-vr/1: +Y wing, +Z nadir).")]
        public string axes = "client";
        [Tooltip("Graphics preset: \"high\", \"medium\" or \"low\" (weaker laptops). Also on the VR menu, Info page.")]
        public string quality = "high";
        [Tooltip("Step the preset down by itself (High -> Medium -> Low) when frames stay over the 72 fps budget for 15 s.")]
        public bool autoQuality = true;
        [Tooltip("Sound (27 Nov 2026): all sounds on or off (Info > Sound).")]
        public bool soundOn = true;
        [Tooltip("The quiet background ambience on or off.")]
        public bool ambienceOn = true;
        [Tooltip("Overall sound volume, 0 to 1.")]
        public float soundVolume = 0.6f;

        public bool HasSource { get { return source == "tcp" || source == "csv" || source == "ws"; } }
        public bool UseTcp { get { return source == "tcp"; } }
        public bool UseWs { get { return source == "ws"; } }
        /// <summary>
        /// Body frame of the LIVE stream: always smo-vr/1, +Z nadir (ICD issue 2, section 6: the simulator's bridge converts
        /// from its internal +Z zenith before sending; a zenith stream would be smo-vr/2, which does not exist). Not a
        /// setting since 29 Nov 2026. The on-screen axis NAMES (client, +Z zenith) are separate: see "axes".
        /// </summary>
        public BodyFrame.Kind LiveBodyFrame { get { return BodyFrame.Kind.Nadir; } }

        static AppSettings current;

        public static string FilePath
        {
            get { return Path.GetFullPath(Path.Combine(AppInfo.LogFolder, "..", "eosat1_settings.json")); }
        }

        public static AppSettings Current
        {
            get
            {
                if (current == null) current = Load();
                return current;
            }
        }

        /// <summary>True for a ws:// or wss:// address that .NET can open.</summary>
        public static bool IsWsUrl(string u)
        {
            Uri parsed;
            return !string.IsNullOrEmpty(u) && Uri.TryCreate(u.Trim(), UriKind.Absolute, out parsed)
                && (parsed.Scheme == "ws" || parsed.Scheme == "wss") && !string.IsNullOrEmpty(parsed.Host);
        }

        static AppSettings Load()
        {
            var s = new AppSettings();
            try
            {
                if (File.Exists(FilePath)) JsonUtility.FromJsonOverwrite(File.ReadAllText(FilePath), s);
            }
            catch (Exception e)
            {
                Debug.Log("EOSAT1 settings: could not read " + FilePath + " (" + e.Message + "); using the defaults.");
                s = new AppSettings();
            }

            s.fromFile = JsonUtility.FromJson<AppSettings>(JsonUtility.ToJson(s));   // the file's own values, before the command line

            // 30 Nov 2026: every launch starts on the LIVE feed (the client's cloud simulator), whatever was used last
            // time. The Data link page still switches to the sample file or a local TCP stub for the rest of a run,
            // and -source / -url on the command line still override this (LP test batch runs, demos without a network).
            s.source = "ws";
            s.url = CloudStateUrl;

            string v = AppInfo.CommandLineValue("-source");
            if (v != null) s.source = v.ToLowerInvariant();
            v = AppInfo.CommandLineValue("-host");
            if (v != null) s.host = v;
            v = AppInfo.CommandLineValue("-port");
            int p;
            if (v != null && int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out p)) s.port = p;
            v = AppInfo.CommandLineValue("-url");
            if (v != null) s.url = v;
            v = AppInfo.CommandLineValue("-powerurl");
            if (v != null) { s.powerUrl = v; s.powerOn = true; }
            v = AppInfo.CommandLineValue("-requesturl");
            if (v != null) { s.requestUrl = v; s.requestsAtStart = true; }
            v = AppInfo.CommandLineValue("-groundtrack");
            if (v != null) s.groundTrackUrl = v;
            v = AppInfo.CommandLineValue("-team");
            if (v != null) s.team = v;
            v = AppInfo.CommandLineValue("-axes");
            if (v != null) s.axes = v.ToLowerInvariant();
            v = AppInfo.CommandLineValue("-powerport");
            if (v != null && int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out p)) { s.powerPort = p; s.powerOn = p > 0; }
            v = AppInfo.CommandLineValue("-requestport");
            if (v != null && int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out p)) { s.requestPort = p; s.requestsAtStart = p > 0; }
            v = AppInfo.CommandLineValue("-requesthost");
            if (v != null) s.requestHost = v;
            v = AppInfo.CommandLineValue("-quality");
            if (v != null) s.quality = v.ToLowerInvariant();
            if (AppInfo.HasCommandLineSwitch("-noautoquality")) s.autoQuality = false;
            if (s.quality != "medium" && s.quality != "low") s.quality = "high";

            if (s.axes != "client" && s.axes != "icd") s.axes = "client";
            // a settings file from before 18 Nov 2026 used port 0 for "off": keep the standard ports as the endpoints
            if (s.powerPort <= 0 || s.powerPort > 65535) s.powerPort = 8102;
            if (s.requestPort <= 0 || s.requestPort > 65535) s.requestPort = 8104;
            if (string.IsNullOrEmpty(s.url)) s.url = CloudStateUrl;
            if (string.IsNullOrEmpty(s.powerUrl)) s.powerUrl = CloudPowerUrl;
            if (string.IsNullOrEmpty(s.requestUrl)) s.requestUrl = CloudRequestUrl;
            if (s.groundTrackSnapshotSeconds < 5) s.groundTrackSnapshotSeconds = 5;
            if (s.language != "fr") s.language = "en";
            s.NoteCommandLineOverrides();
            return s;
        }

        [NonSerialized] AppSettings fromFile;
        [NonSerialized] System.Collections.Generic.Dictionary<string, object> commandLineValues;

        /// <summary>Fields the command line set for this run only (-source csv, -quality low ...): Save keeps the file's value for them.</summary>
        void NoteCommandLineOverrides()
        {
            commandLineValues = new System.Collections.Generic.Dictionary<string, object>();
            if (fromFile == null) return;
            foreach (System.Reflection.FieldInfo fi in typeof(AppSettings).GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance))
            {
                object now = fi.GetValue(this), before = fi.GetValue(fromFile);
                if (!Equals(now, before)) commandLineValues[fi.Name] = now;
            }
        }

        /// <summary>
        /// While above 0, Save() writes nothing (27 Nov 2026: the tutorial switches the language, the data source
        /// and the display items, and puts them all back when it ends; none of that may reach eosat1_settings.json).
        /// </summary>
        public static int SaveSuspended;
        /// <summary>Saves skipped while suspended (for the tests).</summary>
        public static int SavesSkipped;

        /// <summary>
        /// Write the current values to the file. Returns false (and says why in the log) if it could not.
        /// A value that came from the command line for this run is not written (the file keeps its own), unless it was
        /// changed again in the app afterwards: a test launch with -source csv must not change the Design Day settings.
        /// </summary>
        public bool Save()
        {
            if (SaveSuspended > 0)
            {
                SavesSkipped++;
                return true;      // the tutorial is running: what it changes is put back afterwards, never written
            }
            try
            {
                AppSettings toWrite = this;
                if (commandLineValues != null && commandLineValues.Count > 0 && fromFile != null)
                {
                    toWrite = JsonUtility.FromJson<AppSettings>(JsonUtility.ToJson(this));
                    foreach (System.Reflection.FieldInfo fi in typeof(AppSettings).GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance))
                    {
                        object cli;
                        if (commandLineValues.TryGetValue(fi.Name, out cli) && Equals(fi.GetValue(this), cli))
                            fi.SetValue(toWrite, fi.GetValue(fromFile));
                    }
                }
                File.WriteAllText(FilePath, JsonUtility.ToJson(toWrite, true));
                return true;
            }
            catch (Exception e)
            {
                Debug.Log("EOSAT1 settings: could not write " + FilePath + " (" + e.Message + ").");
                return false;
            }
        }

#if UNITY_EDITOR
        // Play mode can start without reloading scripts: read the file again on every Play.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetForPlayMode() { current = null; }
#endif
    }
}
