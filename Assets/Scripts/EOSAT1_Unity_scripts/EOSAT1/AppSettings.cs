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
