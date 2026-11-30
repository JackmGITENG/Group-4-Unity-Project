using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;

namespace EOSAT1
{
    /// <summary>
    /// Time controls for the display: pause, speed, step, skip, restart, scrub, and "back to live".
    /// This is the ONE place that owns them; every interface (the desktop buttons below, the keyboard,
    /// the VR menu and the controller buttons) calls these methods.
    ///
    /// Two kinds of data source, one set of controls:
    ///
    ///   Recorded file (the sample CSV, or a recorded session): the whole file is known, so the controls
    ///     move the file's own play position.
    ///
    ///   Live feed (TCP): every frame received is kept in memory (and written to disk by SessionRecorder).
    ///     Pause, step, skip and scrub put the display into REVIEW of that memory; the live data keeps
    ///     arriving behind it. "Live" returns to the newest data.
    ///
    /// Pausing here is a user pause: it never raises the data warning. In review the feed is still being
    /// watched, so a real loss of data still raises it. (The LP test harness has its own, separate
    /// "cut the feed" switch for Test 8.)
    /// </summary>
    public class PlaybackController : MonoBehaviour
    {
        public VizController viz;
        [Tooltip("Desktop buttons and keys (P, R, arrows, L). Developer / fallback layer: it is not visible in a headset.")]
        public bool showDesktopControls = true;
        [Tooltip("Live feed: how many frames to keep in memory for review (21600 = 6 hours at 1 frame per second).")]
        public int liveMemoryFrames = 21600;

        static readonly double[] Speeds = { 0.25, 0.5, 1.0, 2.0, 3.0, 4.0, 5.0, 6.0, 7.0, 8.0, 9.0, 10.0 };   // 1x steps up to 10x, 30 Nov 2026

        CsvFrameSource Csv { get { return viz != null ? viz.Source as CsvFrameSource : null; } }

        // ---- live review state
        readonly List<StateFrame> timeline = new List<StateFrame>();
        readonly FrameBuffer reviewBuffer = new FrameBuffer();
        bool reviewing;
        bool reviewPaused;
        int reviewIndex;          // frame of the timeline on screen
        double reviewClock;       // position on the recording's own arrival clock (seconds)
        int reviewSpeedIndex = 2;
        bool subscribed;

        // ------------------------------------------------------------------ what the interfaces read

        /// <summary>False until there is a data source.</summary>
        public bool Available { get { return viz != null && viz.Source != null; } }
        /// <summary>True for a recorded file, false for a live feed.</summary>
        public bool IsFileReplay { get { return Csv != null; } }
        /// <summary>Live feed and showing the newest data.</summary>
        public bool AtLive { get { return Available && !IsFileReplay && !reviewing; } }
        /// <summary>Live feed, but looking at an earlier moment: "Live" will jump back to now.</summary>
        public bool CanGoLive { get { return Available && !IsFileReplay && reviewing; } }

        public bool IsPaused
        {
            get { CsvFrameSource c = Csv; return c != null ? c.UserPaused : reviewing && reviewPaused; }
        }

        public double Speed
        {
            get { CsvFrameSource c = Csv; return c != null ? c.PlaybackSpeed : (reviewing ? Speeds[reviewSpeedIndex] : 1.0); }
        }

        /// <summary>Number of points on the timeline (rows of the file, or frames received so far).</summary>
        public int Count
        {
            get { CsvFrameSource c = Csv; return c != null ? c.RowCount : timeline.Count; }
        }

        /// <summary>Point on screen now (0 .. Count-1).</summary>
        public int Index
        {
            get
            {
                CsvFrameSource c = Csv;
                if (c != null) return Mathf.Max(0, c.CurrentRow);
                return reviewing ? reviewIndex : Mathf.Max(0, timeline.Count - 1);
            }
        }

        /// <summary>Position on the timeline, 0 (start) to 1 (end / now).</summary>
        public float Position01
        {
            get { int n = Count; return n > 1 ? Mathf.Clamp01(Index / (float)(n - 1)) : (IsFileReplay ? 0f : 1f); }
        }

        /// <summary>Frames of a live session kept in memory (empty for a file replay). Read-only use.</summary>
        public IList<StateFrame> LiveTimeline { get { return timeline; } }

        // ------------------------------------------------------------------ wiring

        void OnEnable() { Subscribe(); }
        void Start() { Subscribe(); }

        void Subscribe()
        {
            if (subscribed || viz == null) return;
            viz.FrameReceived += OnFrame;
            viz.SourceChanged += OnSourceChanged;
            subscribed = true;
        }

        void OnDisable()
        {
            if (!subscribed || viz == null) return;
            viz.FrameReceived -= OnFrame;
            viz.SourceChanged -= OnSourceChanged;
            subscribed = false;
        }

        void OnSourceChanged()
        {
            timeline.Clear();
            reviewing = false;
            reviewPaused = false;
            reviewSpeedIndex = 2;
        }

        void OnFrame(StateFrame f)
        {
            if (IsFileReplay) return;   // a file already is its own timeline
            // keepalive repeats carry no new moment
            if (timeline.Count > 0 && timeline[timeline.Count - 1].SimTimeUtc == f.SimTimeUtc) return;
            timeline.Add(f);
            if (timeline.Count > Mathf.Max(100, liveMemoryFrames))
            {
                int drop = timeline.Count / 10;      // drop the oldest tenth in one go
                timeline.RemoveRange(0, drop);
                if (reviewing) reviewIndex = Mathf.Max(0, reviewIndex - drop);
            }
        }

        // ------------------------------------------------------------------ the controls

        public void Pause() { SetPaused(true); }
        public void Resume() { SetPaused(false); }
        public void TogglePause() { SetPaused(!IsPaused); }

        void SetPaused(bool paused)
        {
            if (!Available || IsPaused == paused) return;
            CsvFrameSource c = Csv;
            if (c != null)
            {
                c.UserPaused = paused;
            }
            else
            {
                if (paused) EnterReview(Mathf.Max(0, timeline.Count - 1));
                reviewPaused = paused;
            }
            viz.LogNote(paused ? "user pause" : "user resume");
        }

        /// <summary>+1 = one step faster, -1 = one step slower (0.25x to 10x).</summary>
        public void ChangeSpeed(int direction)
        {
            CsvFrameSource c = Csv;
            if (c != null) { c.ChangePlaybackSpeed(direction); return; }
            if (!Available) return;
            if (!reviewing)
            {
                if (direction >= 0) return;            // live data cannot be played faster than it arrives
                EnterReview(Mathf.Max(0, timeline.Count - 1));
            }
            reviewSpeedIndex = Mathf.Clamp(reviewSpeedIndex + direction, 0, Speeds.Length - 1);
        }

        /// <summary>Move by a number of recorded points (negative = back). Works while paused.</summary>
        public void Step(int points)
        {
            if (!Available || points == 0) return;
            viz.Unfreeze();
            CsvFrameSource c = Csv;
            if (c != null) { c.SkipPlayback(points); return; }
            ShowReviewFrame(Index + points);
        }

        /// <summary>
        /// How many recorded points make up this many seconds of simulator time, from the spacing of the
        /// data around the point on screen (at least one point, sign kept). Used for "skip 1 minute".
        /// </summary>
        public int PointsForSeconds(double seconds)
        {
            double spacing = 1.0;
            CsvFrameSource c = Csv;
            if (c != null) spacing = c.SecondsPerRow;
            else if (timeline.Count >= 2)
            {
                int i = Mathf.Clamp(Index, 1, timeline.Count - 1);
                double d = (timeline[i].SimTimeUtc - timeline[i - 1].SimTimeUtc).TotalSeconds;
                if (d > 0.01) spacing = d;
            }
            int n = (int)Math.Round(Math.Abs(seconds) / Math.Max(0.01, spacing));
            return Math.Max(1, n) * (seconds < 0 ? -1 : 1);
        }

        /// <summary>Jump along the timeline: 0 = the start, 1 = the end (the newest data for a live feed).</summary>
        public void Seek01(float position)
        {
            if (!Available) return;
            viz.Unfreeze();
            int n = Count;
            if (n < 1) return;
            int target = Mathf.RoundToInt(Mathf.Clamp01(position) * (n - 1));
            CsvFrameSource c = Csv;
            if (c != null) { c.SeekRow(target); return; }
            ShowReviewFrame(target);
        }

        /// <summary>Back to the first recorded point, playing.</summary>
        public void Restart()
        {
            if (!Available) return;
            viz.Unfreeze();
            CsvFrameSource c = Csv;
            if (c != null) { c.RestartPlayback(); return; }
            ShowReviewFrame(0);
            reviewPaused = false;
        }

        /// <summary>Live feed: leave review and show the newest data again.</summary>
        public void GoLive()
        {
            if (!CanGoLive) return;
            reviewing = false;
            reviewPaused = false;
            reviewSpeedIndex = 2;
            viz.Unfreeze();
            viz.SetReviewBuffer(null);
            viz.LogNote("back to live");
        }

        // ------------------------------------------------------------------ live review

        void EnterReview(int index)
        {
            if (timeline.Count == 0) return;
            if (!reviewing)
            {
                reviewing = true;
                reviewSpeedIndex = 2;
                viz.SetReviewBuffer(reviewBuffer);
            }
            SnapTo(index);
        }

        void ShowReviewFrame(int index)
        {
            if (timeline.Count == 0) return;
            bool wasReviewing = reviewing;
            EnterReview(index);
            if (!wasReviewing) reviewPaused = true;   // a step or a scrub from live holds on that moment
        }

        void SnapTo(int index)
        {
            reviewIndex = Mathf.Clamp(index, 0, timeline.Count - 1);
            StateFrame f = timeline[reviewIndex];
            reviewClock = f.ReceivedAtRealtime;
            reviewBuffer.Reset();                      // the first frame after a reset is shown at once, no blend
            reviewBuffer.Push(f, Clock.Now());
        }

        void Update()
        {
            if (!reviewing || reviewPaused || IsFileReplay) return;
            if (timeline.Count == 0) { reviewing = false; viz.SetReviewBuffer(null); return; }

            // play the memory forward on its own arrival clock, at the chosen speed
            reviewClock += Time.unscaledDeltaTime * Speeds[reviewSpeedIndex];
            double now = Clock.Now();
            while (reviewIndex + 1 < timeline.Count && timeline[reviewIndex + 1].ReceivedAtRealtime <= reviewClock)
            {
                reviewIndex++;
                reviewBuffer.Push(timeline[reviewIndex], now);
            }

            // caught up with the newest frame while playing at normal speed or faster: this IS live again
            if (reviewIndex >= timeline.Count - 1 && Speeds[reviewSpeedIndex] >= 1.0)
                GoLive();
        }

        // ------------------------------------------------------------------ recordings

        /// <summary>Replay a recorded session file (see SessionRecorder). Returns false if it cannot be read.</summary>
        public bool OpenRecording(string path)
        {
            try
            {
                // the session being recorded right now can be replayed too: finish its file first
                SessionRecorder rec = FindAnyObjectByType<SessionRecorder>();
                if (rec != null && string.Equals(rec.CurrentFile, path, StringComparison.OrdinalIgnoreCase)) rec.FinishFile();

                CsvFrameSource src = CsvFrameSource.FromJsonLines(File.ReadAllLines(path), 1.0, false,
                    "Recorded session " + Path.GetFileNameWithoutExtension(path));
                if (src.RowCount == 0) { viz.LogNote("recording has no frames: " + path); return false; }
                viz.UseSource(src);
                return true;
            }
            catch (Exception e)
            {
                viz.LogNote("could not open recording: " + e.Message);
                return false;
            }
        }

        /// <summary>Leave a recording and go back to the configured source (the live feed or the sample file).</summary>
        public void BackToConfiguredSource()
        {
            IFrameSource src = viz.MakeConfiguredSource();
            if (src != null) viz.UseSource(src);
        }

        // ------------------------------------------------------------------ desktop buttons and keys

        void OnGUI()
        {
            if (!showDesktopControls || viz == null || !Available) return;
            if (VrInterface.CoversDesktopOverlay) return;     // the start page / tutorial / a question is open: no time bar, no keys

            Event e = Event.current;
            if (e.type == EventType.KeyDown && e.modifiers == EventModifiers.None && GUIUtility.keyboardControl == 0)
            {
                bool used = true;
                switch (e.keyCode)
                {
                    case KeyCode.P: TogglePause(); break;
                    case KeyCode.R: Restart(); break;
                    case KeyCode.L: GoLive(); break;
                    case KeyCode.LeftArrow: Step(-1); break;
                    case KeyCode.RightArrow: Step(1); break;
                    case KeyCode.UpArrow: ChangeSpeed(1); break;
                    case KeyCode.DownArrow: ChangeSpeed(-1); break;
                    default: used = false; break;
                }
                if (used) e.Use();
            }

            if (viz.hideInterfaceFor2D || XrSession.DesktopOverlayHidden) return;

            // One row of buttons along the bottom, between the view buttons (bottom left) and an open
            // debug panel (right). It wraps upwards onto more rows when the window is narrow.
            var btn = new GUIStyle(GUI.skin.button);
            btn.fontSize = Mathf.Clamp(Mathf.RoundToInt(Screen.height / 38f), 10, 16);

            bool live = !IsFileReplay;
            string[] labels =
            {
                "Previous (←)",
                "Next (→)",
                "Slower (↓)",
                "Faster (↑) " + Speed.ToString("0.##", CultureInfo.InvariantCulture) + "×",
                "Replay (R)",
                IsPaused ? "Resume (P)" : "Pause (P)",
                AtLive ? "LIVE" : "Go live (L)"
            };
            int buttons = live ? 7 : 6;

            const float left = 250f, gap = 6f, height = 26f;
            float right = Screen.width - 10f - (viz.DebugPanelExpanded ? viz.DebugPanelWidth + 10f : 0f);
            float x = left;
            float y = Screen.height - 10f - height;
            int clicked = -1;
            for (int i = 0; i < buttons; i++)
            {
                float w = btn.CalcSize(new GUIContent(labels[i])).x + 14f;
                if (i == 3) w += 10f;   // room for the speed value to change width
                if (i == 5) w = btn.CalcSize(new GUIContent("Resume (P)")).x + 14f;   // same width paused or not
                if (i == 6) w = btn.CalcSize(new GUIContent("Go live (L)")).x + 14f;
                if (x + w > right && x > left)
                {
                    x = left;
                    y -= height + gap;
                }
                Color saved = GUI.backgroundColor;
                if (i == 5 && IsPaused) GUI.backgroundColor = Color.cyan;
                if (i == 6) GUI.backgroundColor = AtLive ? Color.green : Color.yellow;
                if (GuiSound.Button(new Rect(x, y, w, height), labels[i], btn)) clicked = i;
                GUI.backgroundColor = saved;
                x += w + gap;
            }

            // scrub bar above the buttons: drag to move along the timeline
            int n = Count;
            if (n > 1)
            {
                float barY = y - 22f;
                float barW = Mathf.Max(120f, right - left);
                float pos = Position01;
                float wanted = GUI.HorizontalSlider(new Rect(left, barY, barW, 16f), pos, 0f, 1f);
                if (Mathf.Abs(wanted - pos) > 0.5f / (n - 1)) Seek01(wanted);
            }

            switch (clicked)
            {
                case 0: Step(-1); break;
                case 1: Step(1); break;
                case 2: ChangeSpeed(-1); break;
                case 3: ChangeSpeed(1); break;
                case 4: Restart(); break;
                case 5: TogglePause(); break;
                case 6: GoLive(); break;
            }
        }
    }
}
