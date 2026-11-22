using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

namespace EOSAT1
{
    /// <summary>
    /// Records a LIVE session (TCP source) to a file so that it can be replayed afterwards (the client wants to
    /// review a pass once it is over). Every state frame is written exactly as it arrived, one JSON object per
    /// line: the ICD's own flat-file format (section 9). The same file can therefore be replayed in this app
    /// (VR menu > Time > Recordings) and by the test kit:  python vr_stub.py --replay session_....ndjson
    ///
    /// Files go to vr_logs/ next to the .exe (or the project). Replays of files are not recorded again.
    /// </summary>
    public class SessionRecorder : MonoBehaviour
    {
        public VizController viz;
        [Tooltip("Untick to stop recording live sessions.")]
        public bool recordLiveSessions = true;

        public string CurrentFile { get; private set; }
        public long FramesWritten { get; private set; }

        StreamWriter writer;
        float nextFlush;

        void OnEnable()
        {
            if (viz == null) viz = FindAnyObjectByType<VizController>();
            if (viz == null) return;
            viz.FrameReceived += OnFrame;
            viz.NoteLogged += OnNote;
            viz.SourceChanged += Close;
        }

        void OnDisable()
        {
            if (viz != null)
            {
                viz.FrameReceived -= OnFrame;
                viz.SourceChanged -= Close;
                viz.NoteLogged -= OnNote;
            }
            Close();
        }

        /// <summary>
        /// Notes (menu opened, XR session changes, health events) go into the open recording as
        /// {"type":"vr_event",...} lines. Readers skip unknown types (ICD), so replay is unaffected.
        /// </summary>
        void OnNote(string note)
        {
            if (writer == null) return;
            try
            {
                string esc = note.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", " ");
                writer.Write("{\"type\":\"vr_event\",\"utc\":\"" + DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture)
                    + "\",\"note\":\"" + esc + "\"}\n");
            }
            catch (Exception) { }
        }

        void OnFrame(StateFrame f)
        {
            if (!recordLiveSessions || !(viz.Source is TcpFrameSource || viz.Source is WsFrameSource) || string.IsNullOrEmpty(f.RawJson)) return;
            try
            {
                if (writer == null) Open();
                writer.Write(f.RawJson);
                writer.Write('\n');
                FramesWritten++;
                if (Time.unscaledTime >= nextFlush)
                {
                    writer.Flush();              // at most 2 s of data is lost if the PC is switched off
                    nextFlush = Time.unscaledTime + 2f;
                }
            }
            catch (Exception e)
            {
                Debug.Log("EOSAT1 recorder: stopped (" + e.Message + ")");
                recordLiveSessions = false;
                Close();
            }
        }

        void Open()
        {
            CurrentFile = Path.Combine(AppInfo.LogFolder, "session_" + DateTime.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture) + ".ndjson");
            writer = new StreamWriter(CurrentFile, false, new UTF8Encoding(false));
            // first line, as in the ICD's sample file: a hello that says what this file is
            writer.Write("{\"type\":\"hello\",\"schema\":\"" + FrameParser.SchemaPrefix + "\",\"source\":\"eosat1-vr-recording\",\"recorded_from\":\""
                + viz.Source.Description + "\"}\n");
            FramesWritten = 0;
            Debug.Log("EOSAT1 recorder: recording this live session to " + CurrentFile);
        }

        /// <summary>Finish the file being written now (so that it can be opened for replay). A new file is
        /// started if live frames keep arriving.</summary>
        public void FinishFile() { Close(); }

        void Close()
        {
            if (writer == null) return;
            try { writer.Flush(); writer.Dispose(); } catch (Exception) { }
            writer = null;
            Debug.Log("EOSAT1 recorder: saved " + FramesWritten + " frames to " + CurrentFile);
        }

        /// <summary>
        /// Recorded sessions, newest first (full paths). Files named demo_*.ndjson (the Design Day offline backup
        /// shipped with the build) always come first, so a long day of new recordings never pushes them off the page.
        /// </summary>
        public static List<string> ListRecordings()
        {
            var list = new List<string>();
            try
            {
                list.AddRange(Directory.GetFiles(AppInfo.LogFolder, "*.ndjson"));
                list.Sort(StringComparer.OrdinalIgnoreCase);
                list.Reverse();
                list.Sort((x, y) =>
                {
                    bool dx = Path.GetFileName(x).StartsWith("demo_", StringComparison.OrdinalIgnoreCase);
                    bool dy = Path.GetFileName(y).StartsWith("demo_", StringComparison.OrdinalIgnoreCase);
                    if (dx != dy) return dx ? -1 : 1;
                    return -string.Compare(x, y, StringComparison.OrdinalIgnoreCase);
                });
            }
            catch (Exception) { }
            return list;
        }
    }
}
