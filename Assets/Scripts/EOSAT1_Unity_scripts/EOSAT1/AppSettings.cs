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
    ///   -source csv|tcp    -host 192.168.1.20    -port 8100    -groundtrack https://...
    ///   -team Artemis3-GP4    -axes client|icd    -powerport 8102    -requestport 8104    -requesthost 192.168.1.20
    ///
    /// The ICD issue-2 extras are OFF unless a port is given (0 = off), because the client has not yet said whether
    /// channels 2 and 3 are wanted on Design Day: -powerport 8102 reads the power channel (ICD section 5a) and
    /// -requestport 8104 turns on the deployment-request page (ICD section 7a).
    /// </summary>
    [Serializable]
    public class AppSettings
    {
        [Tooltip("\"tcp\" = live simulator / vr_stub.py, \"csv\" = the sample file built into the app, empty = as set in the scene")]
        public string source = "";
        public string host = "";
        public int port = 0;
        [Tooltip("Address of the client's own ground-track view (G6). Empty until the client provides it.")]
        public string groundTrackUrl = "";
        [Tooltip("\"en\" or \"fr\"")]
        public string language = "en";
        [Tooltip("Team name sent in the status line and in requests (max 32 characters). Empty = the name set in the scene. Still to be confirmed with the client.")]
        public string team = "";
        [Tooltip("Which axis names to show: \"client\" (Y up, 10 Nov 2026) or \"icd\" (+Y wing, +Z nadir). Empty = as set in AxisConvention. Open question for the client.")]
        public string axes = "";
        [Tooltip("ICD channel 2 (power) TCP port, normally 8102. 0 = off.")]
        public int powerPort = 0;
        [Tooltip("ICD channel 3 (deployment requests) TCP port, normally 8104. 0 = off (no request page).")]
        public int requestPort = 0;
        [Tooltip("Host of the request channel (it runs on the MCS host). Empty = the same address as the data link.")]
        public string requestHost = "";

        public bool HasSource { get { return source == "tcp" || source == "csv"; } }
        public bool UseTcp { get { return source == "tcp"; } }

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

            string v = AppInfo.CommandLineValue("-source");
            if (v != null) s.source = v.ToLowerInvariant();
            v = AppInfo.CommandLineValue("-host");
            if (v != null) s.host = v;
            v = AppInfo.CommandLineValue("-port");
            int p;
            if (v != null && int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out p)) s.port = p;
            v = AppInfo.CommandLineValue("-groundtrack");
            if (v != null) s.groundTrackUrl = v;
            v = AppInfo.CommandLineValue("-team");
            if (v != null) s.team = v;
            v = AppInfo.CommandLineValue("-axes");
            if (v != null) s.axes = v.ToLowerInvariant();
            v = AppInfo.CommandLineValue("-powerport");
            if (v != null && int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out p)) s.powerPort = p;
            v = AppInfo.CommandLineValue("-requestport");
            if (v != null && int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out p)) s.requestPort = p;
            v = AppInfo.CommandLineValue("-requesthost");
            if (v != null) s.requestHost = v;
            if (s.axes != "client" && s.axes != "icd") s.axes = "";
            if (s.powerPort < 0 || s.powerPort > 65535) s.powerPort = 0;
            if (s.requestPort < 0 || s.requestPort > 65535) s.requestPort = 0;
            if (s.language != "fr") s.language = "en";
            return s;
        }

        /// <summary>Write the current values to the file. Returns false (and says why in the log) if it could not.</summary>
        public bool Save()
        {
            try
            {
                File.WriteAllText(FilePath, JsonUtility.ToJson(this, true));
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
