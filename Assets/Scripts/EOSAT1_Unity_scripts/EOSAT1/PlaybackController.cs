using UnityEngine;

namespace EOSAT1
{
    /// <summary>
    /// Time controls for the display: pause, speed, step, restart. This is the ONE place that owns them;
    /// every interface (the desktop buttons below, the keyboard, later the VR panel) calls these methods.
    ///
    /// Pausing here is a user pause: the display holds on the current moment and no data warning is raised.
    /// (The LP test harness has its own, separate "cut the feed" switch for Test 8.)
    /// </summary>
    public class PlaybackController : MonoBehaviour
    {
        public VizController viz;
        [Tooltip("Desktop buttons and keys (P, R, arrows). Developer / fallback layer: it is not visible in a headset.")]
        public bool showDesktopControls = true;

        CsvFrameSource Csv { get { return viz != null ? viz.Source as CsvFrameSource : null; } }

        /// <summary>False when the current source cannot be paused or stepped.</summary>
        public bool Available { get { return Csv != null; } }
        public bool IsPaused { get { CsvFrameSource c = Csv; return c != null && c.UserPaused; } }
        public double Speed { get { CsvFrameSource c = Csv; return c != null ? c.PlaybackSpeed : 1.0; } }

        public void Pause() { SetPaused(true); }
        public void Resume() { SetPaused(false); }
        public void TogglePause() { SetPaused(!IsPaused); }

        void SetPaused(bool paused)
        {
            CsvFrameSource c = Csv;
            if (c == null || c.UserPaused == paused) return;
            c.UserPaused = paused;
            viz.LogNote(paused ? "user pause" : "user resume");
        }

        /// <summary>Back to the first recorded point, playing.</summary>
        public void Restart()
        {
            CsvFrameSource c = Csv;
            if (c == null) return;
            viz.Unfreeze();
            c.RestartPlayback();
        }

        /// <summary>Move by a number of recorded points (negative = back). Works while paused.</summary>
        public void Step(int points)
        {
            CsvFrameSource c = Csv;
            if (c == null) return;
            viz.Unfreeze();
            c.SkipPlayback(points);
        }

        /// <summary>+1 = one step faster, -1 = one step slower.</summary>
        public void ChangeSpeed(int direction)
        {
            CsvFrameSource c = Csv;
            if (c != null) c.ChangePlaybackSpeed(direction);
        }

        // ------------------------------------------------------------------ desktop buttons and keys

        void OnGUI()
        {
            if (!showDesktopControls || viz == null || !Available) return;

            Event e = Event.current;
            if (e.type == EventType.KeyDown && e.modifiers == EventModifiers.None && GUIUtility.keyboardControl == 0)
            {
                bool used = true;
                switch (e.keyCode)
                {
                    case KeyCode.P: TogglePause(); break;
                    case KeyCode.R: Restart(); break;
                    case KeyCode.LeftArrow: Step(-1); break;
                    case KeyCode.RightArrow: Step(1); break;
                    case KeyCode.UpArrow: ChangeSpeed(1); break;
                    case KeyCode.DownArrow: ChangeSpeed(-1); break;
                    default: used = false; break;
                }
                if (used) e.Use();
            }

            if (viz.hideInterfaceFor2D) return;

            // One row of buttons along the bottom, between the view buttons (bottom left) and an open
            // debug panel (right). It wraps upwards onto more rows when the window is narrow.
            var btn = new GUIStyle(GUI.skin.button);
            btn.fontSize = Mathf.Clamp(Mathf.RoundToInt(Screen.height / 38f), 10, 16);

            string[] labels =
            {
                "Previous (←)",
                "Next (→)",
                "Slower (↓)",
                "Faster (↑) " + Speed.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) + "×",
                "Replay (R)",
                IsPaused ? "Resume (P)" : "Pause (P)"
            };

            const float left = 250f, gap = 6f, height = 26f;
            float right = Screen.width - 10f - (viz.DebugPanelExpanded ? viz.DebugPanelWidth + 10f : 0f);
            float x = left;
            float y = Screen.height - 10f - height;
            int clicked = -1;
            for (int i = 0; i < labels.Length; i++)
            {
                float w = btn.CalcSize(new GUIContent(labels[i])).x + 14f;
                if (i == 3) w += 10f;   // room for the speed value to change width
                if (i == 5) w = btn.CalcSize(new GUIContent("Resume (P)")).x + 14f;   // same width paused or not
                if (x + w > right && x > left)
                {
                    x = left;
                    y -= height + gap;
                }
                Color saved = GUI.backgroundColor;
                if (i == 5 && IsPaused) GUI.backgroundColor = Color.cyan;
                if (GUI.Button(new Rect(x, y, w, height), labels[i], btn)) clicked = i;
                GUI.backgroundColor = saved;
                x += w + gap;
            }

            switch (clicked)
            {
                case 0: Step(-1); break;
                case 1: Step(1); break;
                case 2: ChangeSpeed(-1); break;
                case 3: ChangeSpeed(1); break;
                case 4: Restart(); break;
                case 5: TogglePause(); break;
            }
        }
    }
}
