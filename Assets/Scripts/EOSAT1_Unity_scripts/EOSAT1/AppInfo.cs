using System;
using System.IO;
using UnityEngine;

namespace EOSAT1
{
    /// <summary>Facts about this build of the app that several scripts need.</summary>
    public static class AppInfo
    {
        /// <summary>
        /// True in the developer build: the LP test panel, the start-up smoke test and other debug helpers are
        /// available. Add the scripting define EOSAT1_USER_BUILD (Player Settings) to make a "user build" without them.
        /// </summary>
        public static readonly bool DebugFeatures =
#if EOSAT1_USER_BUILD
            false;
#else
            true;
#endif

        static string logFolder;

        /// <summary>
        /// Folder for the files the app writes for people to read (performance reports, recorded sessions):
        /// "vr_logs" next to the project (in the Editor) or next to the .exe (in a build). Falls back to
        /// Unity's per-user data folder if that place cannot be written to.
        /// </summary>
        public static string LogFolder
        {
            get
            {
                if (logFolder != null) return logFolder;
                try
                {
                    string dir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "vr_logs"));
                    Directory.CreateDirectory(dir);
                    string probe = Path.Combine(dir, ".write_test");
                    File.WriteAllText(probe, "");
                    File.Delete(probe);
                    logFolder = dir;
                }
                catch (Exception)
                {
                    logFolder = Application.persistentDataPath;
                }
                return logFolder;
            }
        }

        /// <summary>The value after a command line switch ("-perf 600" gives "600"), or null.</summary>
        public static string CommandLineValue(string name)
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
                if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase)) return args[i + 1];
            return null;
        }

        public static bool HasCommandLineSwitch(string name)
        {
            foreach (string a in Environment.GetCommandLineArgs())
                if (string.Equals(a, name, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }
    }
}
