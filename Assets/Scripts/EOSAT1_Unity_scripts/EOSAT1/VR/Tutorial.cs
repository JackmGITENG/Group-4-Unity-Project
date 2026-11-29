using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace EOSAT1
{
    /// <summary>
    /// The interactive tutorial, started with TUTORIAL on the start page and replayable from there.
    ///
    /// Fully hands-on (29 Nov 2026): the tutorial never does anything for the user. Each step says what to press,
    /// highlights the real button, and moves on only when it sees the real result of the user's own input: the menu
    /// really opened, the Controls panel really closed, the replay really stepped back ... (never on a timer, never on
    /// "Next"). It says "Well done!" for a moment, then goes to the next step.
    ///
    /// Anything that switches is taught both ways, as two separate steps ("Open the Controls panel", then "Now close
    /// the Controls panel"). The panel steps follow the panels' own state (VrMenu.ControlsShown / TrackShown / the
    /// page shown), so they work however the user opens or closes them: the laser, the stick and A, the mouse, the
    /// keyboard, B / Backspace, or by closing the whole menu.
    ///
    /// The only step with a button to move on is the last one: Finish (back to the start page).
    /// Previous / Skip / Exit tutorial are always on the caption panel.
    ///
    /// Button names come from the real bindings (ControlNames), so the captions are right for every controller and
    /// for the desktop. All texts are in Loc (English and French).
    ///
    /// The tutorial runs on the sample file (CSV replay), so the time controls do the same every time and nothing
    /// depends on the cloud. Everything it changes (language, display items, view, time, data source, quality,
    /// channels) is put back when it ends, is skipped or is left, and nothing is written to eosat1_settings.json while
    /// it runs (AppSettings.SaveSuspended). It ends on the start page.
    /// </summary>
    public class Tutorial : MonoBehaviour
    {
        public enum Kind { Action, Info }
        public enum Phase { Off, YourTurn, Done, Info }

        public const float Width = 1200f, Height = 400f;
        /// <summary>Where the replay starts for the tutorial (sample file, simulator seconds since the start: nadir pointing, wings out).</summary>
        public const double StartMetSeconds = 1500.0;

        /// <summary>True while a tutorial is running (the bad-data sound stays quiet meanwhile).</summary>
        public static bool Active { get; private set; }

        class Goal
        {
            public string labelKey;
            public Action begin;
            public Func<bool> check;
        }

        class Step
        {
            public string id;
            public Kind kind;
            public string titleKey;
            public Func<string> text;
            public VrMenu.Tab? tab;
            public Func<VrButton> target;
            /// <summary>The goal is a state ("the panel is closed"), not a change: Previous skips this step when it already holds.</summary>
            public bool absolute;
            public readonly List<Goal> goals = new List<Goal>();
        }

        VrInterface ui;
        Canvas canvas;
        TextMeshProUGUI header, title, body;
        VrButton backButton, skipButton, exitButton, nextButton;
        RectTransform frame, highlight;
        Image[] highlightImages = new Image[0];
        readonly List<Step> steps = new List<Step>();
        int stepIndex = -1, goalIndex;
        Phase phase = Phase.Off;
        Coroutine doneRun;
        Snapshot saved;
        bool menuWasOpen;

        public Canvas Canvas { get { return canvas; } }
        public bool Running { get { return phase != Phase.Off; } }
        public int StepIndex { get { return stepIndex; } }
        public int StepCount { get { return steps.Count; } }
        public string StepId { get { return stepIndex >= 0 && stepIndex < steps.Count ? steps[stepIndex].id : ""; } }
        public Kind StepKind { get { return steps[Mathf.Clamp(stepIndex, 0, steps.Count - 1)].kind; } }
        public Phase CurrentPhase { get { return phase; } }
        public int GoalIndex { get { return goalIndex; } }
        public string BodyText { get { return body != null ? body.text : ""; } }
        public string TitleText { get { return title != null ? title.text : ""; } }
        /// <summary>True when the Finish button is on the caption panel: the last step only.</summary>
        public bool NextButtonShown { get { return nextButton != null && nextButton.gameObject.activeSelf; } }
        /// <summary>The button highlighted now (null when none). For tests.</summary>
        public VrButton Highlighted { get; private set; }

        public static Tutorial Create(VrInterface ui, Camera eventCamera)
        {
            Canvas c = VrUi.Panel("VR Tutorial", Width, Height, eventCamera);
            c.sortingOrder = 5;
            var t = c.gameObject.AddComponent<Tutorial>();
            t.ui = ui;
            t.canvas = c;
            t.Build();
            c.gameObject.SetActive(false);
            return t;
        }

        // ------------------------------------------------------------------ the panel

        void Build()
        {
            Transform t = canvas.transform;
            const float m = 36f;
            header = VrUi.Text(t, m, 22, Width - 2 * m, 36, "", VrUi.SmallText, TextAlignmentOptions.Left, VrUi.DimTextColor);
            title = VrUi.Text(t, m, 58, Width - 2 * m, 58, "", VrUi.TitleText, TextAlignmentOptions.Left, VrUi.AccentColor, true);
            body = VrUi.Text(t, m, 122, Width - 2 * m, Height - 122 - 130, "", VrUi.BodyText, TextAlignmentOptions.TopLeft, VrUi.TextColor);
            body.enableAutoSizing = true;
            body.fontSizeMin = 24f;
            body.fontSizeMax = VrUi.BodyText;
            body.lineSpacing = 8f;
            float by = Height - 24 - 96;
            backButton = Btn(m, by, 200, () => Back());
            skipButton = Btn(m + 214, by, 200, () => Skip());
            exitButton = Btn(m + 428, by, 300, () => Exit());
            nextButton = Btn(Width - m - 240, by, 240, () => Next());
            frame = VrUi.FocusFrame(t);
            Loc.Changed += Relabel;
        }

        VrButton Btn(float x, float y, float w, UnityEngine.Events.UnityAction onClick)
        {
            VrButton b = VrUi.Button(canvas.transform, x, y, w, 96, "", onClick, VrUi.BodyText);
            b.gameObject.AddComponent<VrHoverSelect>();
            return b;
        }

        void OnDestroy()
        {
            Loc.Changed -= Relabel;
            if (Running) { Active = false; AppSettings.SaveSuspended = Mathf.Max(0, AppSettings.SaveSuspended - 1); }
        }

        void Relabel()
        {
            backButton.Label = Loc.T("tut_back");
            skipButton.Label = Loc.T("tut_skip");
            exitButton.Label = Loc.T("tut_exit");
            nextButton.Label = Loc.T(stepIndex == steps.Count - 1 ? "tut_finish" : "tut_next");
            RefreshText();
        }

        // ------------------------------------------------------------------ start and end

        /// <summary>Start from the first step (the start page's TUTORIAL button).</summary>
        public void Begin()
        {
            if (Running) return;
            saved = Snapshot.Take(ui);
            AppSettings.SaveSuspended++;
            Active = true;
            phase = Phase.Info;            // Running from here on
            ui.ExtraCover = true;
            ui.EnterTutorialView();
            // clear of the caption and the menu (VrInterface's tutorial framing); both are put back at the end
            if (ui.cameraRig != null) ui.cameraRig.distance = VrInterface.TutorialDistance;
            ui.ShowLabels = false;          // the 3-D "Sun" / "Earth" / axis labels would show over the caption
            UseSampleFile();
            BuildSteps();
            canvas.gameObject.SetActive(true);
            menuWasOpen = ui.Menu != null && ui.Menu.IsOpen;
            if (ui.viz != null) ui.viz.LogNote("tutorial started");
            EnterStep(0);
        }

        /// <summary>Exit tutorial: put everything back and go to the start page.</summary>
        public void Exit() { Finish(false); }

        void Finish(bool completed)
        {
            if (!Running) return;
            StopRuns();
            SetHighlight(null);
            canvas.gameObject.SetActive(false);
            if (ui.viz != null) ui.viz.LogNote(completed ? "tutorial completed" : "tutorial left at step " + (stepIndex + 1) + " (" + StepId + ")");
            phase = Phase.Off;
            stepIndex = -1;
            if (saved != null) saved.Restore(ui);       // still with saving suspended: nothing is written
            ui.ExtraCover = false;
            ui.ShowHome();
            if (saved != null) ui.PausedBeforeHome = saved.pausedBeforeHome;
            saved = null;
            AppSettings.SaveSuspended = Mathf.Max(0, AppSettings.SaveSuspended - 1);
            Active = false;
        }

        void UseSampleFile()
        {
            VizController viz = ui.viz;
            if (viz == null) return;
            var csv = viz.Source as CsvFrameSource;
            if (csv == null && viz.csvFile != null)
            {
                csv = new CsvFrameSource(viz.csvFile.text, viz.csvFramesPerSecond, true);
                viz.UseSource(csv);
            }
            if (csv == null) return;
            int row = Mathf.Clamp((int)(StartMetSeconds / Math.Max(1e-3, csv.SecondsPerRow)), 0, Math.Max(0, csv.RowCount - 1));
            if (row > csv.RowCount * 3 / 4) row = csv.RowCount / 4;
            csv.SeekRow(row);
            Snapshot.SetSpeed(csv, 1.0);
            csv.UserPaused = false;
            if (ui.playback != null) ui.playback.Resume();
        }

        // ------------------------------------------------------------------ moving between steps

        public void Next()
        {
            if (!Running) return;
            if (stepIndex >= steps.Count - 1) { Finish(true); return; }
            EnterStep(stepIndex + 1);
        }

        public void Skip() { Next(); }

        /// <summary>Previous: the step before, skipping "close it" steps that are already done (the panel is closed).</summary>
        public void Back()
        {
            if (!Running) return;
            int i = stepIndex - 1;
            while (i > 0 && steps[i].absolute && steps[i].goals.Count > 0 && steps[i].goals[0].check()) i--;
            EnterStep(Mathf.Max(0, i));
        }

        void StopRuns()
        {
            if (doneRun != null) StopCoroutine(doneRun);
            doneRun = null;
        }

        void EnterStep(int i)
        {
            StopRuns();
            stepIndex = i;
            goalIndex = 0;
            Step s = steps[i];
            // only the page is chosen for the user, and only while the menu is open: opening it is the user's to do
            if (s.tab.HasValue && ui.Menu != null && ui.Menu.IsOpen && ui.Menu.CurrentTab != s.tab.Value) ui.Menu.OpenTab(s.tab.Value);
            SetHighlight(s.target != null ? s.target() : null);
            phase = s.kind == Kind.Info ? Phase.Info : Phase.YourTurn;
            if (s.goals.Count > 0 && s.goals[0].begin != null) s.goals[0].begin();
            Relabel();
            nextButton.gameObject.SetActive(s.kind == Kind.Info);
            EventSystem es = EventSystem.current;
            if (es != null && s.kind == Kind.Info && (ui.Menu == null || !ui.Menu.IsOpen)) es.SetSelectedGameObject(nextButton.gameObject);
        }

        void Update()
        {
            if (!Running) return;
            if (ui.Home != null && ui.Home.IsOpen) { Finish(false); return; }   // left some other way

            Step s = steps[stepIndex];

            // the user opened the menu during a step that uses one of its pages: show that page
            bool open = ui.Menu != null && ui.Menu.IsOpen;
            if (open && !menuWasOpen && s.tab.HasValue && ui.Menu.CurrentTab != s.tab.Value) ui.Menu.OpenTab(s.tab.Value);
            menuWasOpen = open;

            if (phase == Phase.YourTurn && goalIndex < s.goals.Count && s.goals[goalIndex].check())
            {
                goalIndex++;
                if (goalIndex < s.goals.Count) { if (s.goals[goalIndex].begin != null) s.goals[goalIndex].begin(); }
                else { phase = Phase.Done; doneRun = StartCoroutine(AfterDone()); }
                RefreshText();
            }
            if (Time.frameCount % 10 == 0) RefreshText();    // the "menu is closed" hint, live labels
            PulseHighlight();
            FollowFrame();
        }

        IEnumerator AfterDone()
        {
            yield return new WaitForSecondsRealtime(1.2f);   // "Well done!" for a moment, then the next step
            doneRun = null;
            Next();
        }

        // ------------------------------------------------------------------ texts

        void RefreshText()
        {
            if (stepIndex < 0 || stepIndex >= steps.Count) return;
            Step s = steps[stepIndex];
            header.text = Loc.T("tut_header", stepIndex + 1, steps.Count);
            title.text = Loc.T(s.titleKey);
            var sb = new StringBuilder();
            if (s.kind == Kind.Info) sb.Append(s.text());
            else
            {
                if (phase == Phase.Done) sb.Append("<b>").Append(Loc.T("tut_done")).Append("</b>");
                else sb.Append(s.text());
                if (s.goals.Count > 1)
                {
                    sb.Append("\n");
                    for (int g = 0; g < s.goals.Count; g++)
                    {
                        if (g > 0) sb.Append("   ·   ");
                        string label = Loc.T(s.goals[g].labelKey);
                        if (g < goalIndex) sb.Append("<color=#9EE0A8>").Append(label).Append(" ").Append(Loc.T("tut_done_item")).Append("</color>");
                        else if (g == goalIndex) sb.Append("<b>").Append(label).Append("</b>");
                        else sb.Append("<color=#8A93A0>").Append(label).Append("</color>");
                    }
                }
            }
            string hint = phase == Phase.Done ? "" : MenuHint(s);
            if (hint.Length > 0) sb.Append("\n<color=#FFD199>").Append(hint).Append("</color>");
            body.text = sb.ToString();
        }

        string MenuHint(Step s)
        {
            if (!s.tab.HasValue || ui.Menu == null) return "";
            if (!ui.Menu.IsOpen) return Loc.T("tut_hint_menu", MenuKey());
            if (ui.Menu.CurrentTab != s.tab.Value) return Loc.T("tut_hint_tab", Loc.T(TabKey(s.tab.Value)));
            return "";
        }

        static string TabKey(VrMenu.Tab t) { return t == VrMenu.Tab.Views ? "tab_views" : t == VrMenu.Tab.Time ? "tab_time" : t == VrMenu.Tab.Show ? "tab_show" : "tab_info"; }

        static string LangName(bool french) { return french ? "Français" : "English"; }

        // names of the controls, from the bindings
        string MenuKey() { return ControlNames.For(ui.Input.MenuButton); }
        string BackKey() { return ControlNames.For(ui.Input.B); }
        string Press(string label)
        {
            return ControlNames.Headset ? Loc.T("tut_press_hs", label, ControlNames.PressName(ui.Input)) : Loc.T("tut_press_pc", label);
        }
        string Label(string key) { VrButton b = Btn(key); return b != null ? b.Label : Loc.T(key); }
        VrButton Btn(string key) { return ui.Menu != null ? ui.Menu.Named(key) : null; }

        // ------------------------------------------------------------------ the steps

        void BuildSteps()
        {
            steps.Clear();
            PlaybackController pb = ui.playback;
            CameraRig rig = ui.cameraRig;
            VrMenu menu = ui.Menu;
            VizController viz = ui.viz;

            // the menu: open it, then close it
            Step s = Add("menu_open", Kind.Action, "tut_menu_open_title");
            s.text = () => Loc.T("tut_menu_open_try", MenuKey());
            AddGoal(s, "tut_g_open", () => menu.IsOpen);

            s = Add("menu_close", Kind.Action, "tut_menu_close_title");
            s.text = () => Loc.T("tut_menu_close_try", MenuKey());
            s.absolute = true;
            AddGoal(s, "tut_g_close", () => !menu.IsOpen);

            // views (grips / , and . keys, or the Views page)
            s = Add("views", Kind.Action, "tut_views_title");
            string pc = ControlNames.Headset ? "" : "_pc";
            s.text = () => Loc.T("tut_views_try" + pc, ControlNames.For(ui.Input.LeftGrip), ControlNames.For(ui.Input.RightGrip));
            for (int k = 0; k < 2; k++)
            {
                int v0 = 0;
                s.goals.Add(new Goal { labelKey = k == 0 ? "tut_g_view1" : "tut_g_view2", begin = () => v0 = rig != null ? rig.CurrentIndex : 0, check = () => rig != null && rig.CurrentIndex != v0 });
            }

            // time controls (Time page): pause, step back while paused, play, faster, slower
            s = Add("time_pause", Kind.Action, "tut_pause_title");
            s.tab = VrMenu.Tab.Time;
            s.target = () => Btn("pause");
            s.absolute = true;
            s.text = () => Loc.T("tut_pause_try", Press(Loc.T("pause")), ControlNames.For(ui.Input.A));
            AddGoal(s, "tut_g_paused", () => pb != null && pb.IsPaused);

            s = Add("time_back", Kind.Action, "tut_back_title");
            s.tab = VrMenu.Tab.Time;
            s.target = () => Btn("step_back");
            s.text = () => Loc.T("tut_back_try", Press(Label("step_back")));
            int i0 = 0;
            s.goals.Add(new Goal { labelKey = "tut_g_back", begin = () => i0 = pb != null ? pb.Index : 0, check = () => pb != null && pb.Index < i0 });

            s = Add("time_play", Kind.Action, "tut_play_title");
            s.tab = VrMenu.Tab.Time;
            s.target = () => Btn("pause");
            s.absolute = true;
            s.text = () => Loc.T("tut_play_try", Press(Loc.T("play")), ControlNames.For(ui.Input.A), Loc.T("go_live"));
            AddGoal(s, "tut_g_playing", () => pb != null && !pb.IsPaused);

            s = Add("time_faster", Kind.Action, "tut_faster_title");
            s.tab = VrMenu.Tab.Time;
            s.target = () => Btn("faster");
            s.text = () => Loc.T("tut_faster_try", Press(Label("faster")));
            double sp0 = 1;
            s.goals.Add(new Goal { labelKey = "tut_g_faster", begin = () => sp0 = pb != null ? pb.Speed : 1, check = () => pb != null && pb.Speed > sp0 + 1e-6 });

            s = Add("time_slower", Kind.Action, "tut_slower_title");
            s.tab = VrMenu.Tab.Time;
            s.target = () => Btn("slower");
            s.text = () => Loc.T("tut_slower_try", Press(Label("slower")));
            double sp1 = 1;
            s.goals.Add(new Goal { labelKey = "tut_g_slower", begin = () => sp1 = pb != null ? pb.Speed : 1, check = () => pb != null && pb.Speed < sp1 - 1e-6 });

            // display items (Show page): each switched one way, then back
            AddFlipPair("show_plot", "tut_plot_title", VrMenu.Tab.Show, "show_plot", () => ui.ShowPlot, () => Loc.T("show_plot"), null);
            AddFlipPair("show_stars", "tut_stars_title", VrMenu.Tab.Show, "show_stars", () => ui.ShowStars, () => Loc.T("show_stars"), null);

            // language (Info page): to the other language, then back
            bool lang0 = false;
            s = Add("language", Kind.Action, "tut_lang_title");
            s.tab = VrMenu.Tab.Info;
            s.target = () => Btn(lang0 ? "lang_en" : "lang_fr");
            s.text = () => Loc.T("tut_lang_to", LangName(!lang0), Press(LangName(!lang0)));
            s.goals.Add(new Goal { labelKey = "tut_g_lang", begin = () => lang0 = Loc.French, check = () => Loc.French != lang0 });

            bool lang1 = false;
            s = Add("language_back", Kind.Action, "tut_lang_title");
            s.tab = VrMenu.Tab.Info;
            s.target = () => Btn(lang1 ? "lang_en" : "lang_fr");
            s.text = () => Loc.T("tut_lang_back", LangName(!lang1), Press(LangName(!lang1)));
            s.goals.Add(new Goal { labelKey = "tut_g_lang", begin = () => lang1 = Loc.French, check = () => Loc.French != lang1 });

            // the panels of the Info page: open each one, then close it
            AddPanelPair("controls", "tut_controls_title", "tut_controls_close_title", "help", "help_back",
                () => menu.ControlsShown, "tut_controls_open", "tut_controls_close");
            AddPanelPair("data_link", "tut_link_title", "tut_link_close_title", "data_link", "link_back",
                () => menu.DataLinkShown, "tut_link_open", "tut_link_close");
            AddPanelPair("ground_track", "tut_track_title", "tut_track_close_title", "track_open", "track_back",
                () => menu.TrackShown, "tut_track_open", "tut_track_close");

            // graphics quality: change it, then put it back
            if (QualityManager.Instance != null)
            {
                QualityManager qm = QualityManager.Instance;
                QualityManager.Preset q0 = qm.Current;
                s = Add("quality", Kind.Action, "tut_quality_title");
                s.tab = VrMenu.Tab.Info;
                s.target = () => Btn("quality");
                s.text = () => Loc.T("tut_quality_change", Label("quality"), Press(Label("quality")));
                s.goals.Add(new Goal { labelKey = "tut_g_quality", begin = () => q0 = qm.Current, check = () => qm.Current != q0 });

                s = Add("quality_back", Kind.Action, "tut_quality_back_title");
                s.tab = VrMenu.Tab.Info;
                s.target = () => Btn("quality");
                s.absolute = true;
                s.text = () => Loc.T("tut_quality_back", Loc.T("quality_" + QualityManager.Name(saved.quality)), Press(Label("quality")));
                AddGoal(s, "tut_g_quality", () => qm.Current == saved.quality);
            }

            // the optional channels: each switched one way, then back
            if (viz != null)
            {
                AddFlipPair("flight_director", "tut_fd_title", VrMenu.Tab.Info, "fd", () => viz.RequestsOn, () => Loc.T("fd_present"), "tut_fd_desc");
                AddFlipPair("power", "tut_power_title", VrMenu.Tab.Info, "power", () => viz.PowerOn, () => Loc.T("power_channel"), "tut_power_desc");
            }

            // done: Finish goes back to the start page
            s = Add("complete", Kind.Info, "tut_complete_title");
            s.text = () => Loc.T("tut_complete_info");
        }

        Step Add(string id, Kind kind, string titleKey)
        {
            var s = new Step { id = id, kind = kind, titleKey = titleKey };
            steps.Add(s);
            return s;
        }

        static void AddGoal(Step s, string labelKey, Func<bool> check) { s.goals.Add(new Goal { labelKey = labelKey, check = check }); }

        /// <summary>
        /// A switch taught both ways, as two steps: first to the other state ("switch X on" when it is off), then back
        /// ("now switch X back off"). Each step waits for the state to change from what it was when the step began.
        /// </summary>
        void AddFlipPair(string id, string titleKey, VrMenu.Tab tab, string buttonKey, Func<bool> get, Func<string> name, string descKey)
        {
            for (int k = 0; k < 2; k++)
            {
                bool second = k == 1;
                bool start = false;
                Step s = Add(id + (second ? "_back" : ""), Kind.Action, titleKey);
                s.tab = tab;
                s.target = () => Btn(buttonKey);
                s.text = () =>
                {
                    string key = second ? (start ? "tut_flip_back_off" : "tut_flip_back_on") : (start ? "tut_flip_off" : "tut_flip_on");
                    string t = Loc.T(key, name(), Press(name()));
                    return descKey != null && !second ? Loc.T(descKey) + " " + t : t;
                };
                s.goals.Add(new Goal { labelKey = "tut_g_switch", begin = () => start = get(), check = () => get() != start });
            }
        }

        /// <summary>A panel (or page) of the Info page taught both ways: open it with its button, then close it again.</summary>
        void AddPanelPair(string id, string titleKey, string closeTitleKey, string openKey, string backKey, Func<bool> shown, string openTextKey, string closeTextKey)
        {
            Step s = Add(id, Kind.Action, titleKey);
            s.tab = VrMenu.Tab.Info;
            s.target = () => Btn(openKey);
            s.text = () => Loc.T(openTextKey, Label(openKey), Press(Label(openKey)));
            AddGoal(s, "tut_g_open", shown);

            // no tab here: choosing the Info page would close the panel for the user
            s = Add(id + "_close", Kind.Action, closeTitleKey);
            s.target = () => Btn(backKey);
            s.absolute = true;
            s.text = () => Loc.T(closeTextKey, Press(Label(backKey)), BackKey());
            AddGoal(s, "tut_g_close", () => !shown());
        }

        // ------------------------------------------------------------------ highlight ring

        // The ring is the LAST child of the button's canvas, so nothing is drawn over it, it is placed from the button's
        // own corners every frame (LateUpdate), and it sits only 4 px outside the button, inside the narrowest gap
        // between the Show page's buttons (27 Nov 2026).

        /// <summary>How far outside the highlighted control the ring is drawn (panel pixels).</summary>
        public const float HighlightOutset = 4f;
        RectTransform highlightTarget;
        readonly Vector3[] corners = new Vector3[4];

        void SetHighlight(VrButton b)
        {
            Highlighted = b;
            highlightTarget = b != null ? (RectTransform)b.transform : null;
            if (b == null) { if (highlight != null) highlight.gameObject.SetActive(false); return; }
            Canvas c = b.GetComponentInParent<Canvas>(true);
            Transform root = c != null ? c.rootCanvas.transform : b.transform.parent;
            if (highlight == null)
            {
                highlight = VrUi.HighlightFrame(root, HighlightOutset);
                highlight.name = "Tutorial highlight";
                highlightImages = highlight.GetComponentsInChildren<Image>(true);
                foreach (Image img in highlightImages) { img.raycastTarget = false; img.color = new Color(1f, 0.82f, 0.35f, 1f); }
            }
            if (highlight.parent != root) highlight.SetParent(root, false);
            PlaceHighlight();
        }

        void LateUpdate()
        {
            if (!Running) return;
            // the language step's target changes with the language; the others are fixed
            Step s = stepIndex >= 0 && stepIndex < steps.Count ? steps[stepIndex] : null;
            if (s != null && s.target != null && phase == Phase.YourTurn)
            {
                VrButton b = s.target();
                if (b != Highlighted) SetHighlight(b);
            }
            PlaceHighlight();
        }

        /// <summary>Puts the ring round the target as drawn now, on top of everything else on that canvas.</summary>
        void PlaceHighlight()
        {
            if (highlight == null) return;
            bool show = highlightTarget != null && highlightTarget.gameObject.activeInHierarchy;
            if (highlight.gameObject.activeSelf != show) highlight.gameObject.SetActive(show);
            if (!show) return;
            Rect r = TargetRectOnCanvas();
            highlight.anchorMin = highlight.anchorMax = highlight.pivot = new Vector2(0.5f, 0.5f);
            highlight.localRotation = Quaternion.identity;
            highlight.localScale = Vector3.one;
            highlight.localPosition = new Vector3(r.center.x, r.center.y, 0f);
            highlight.sizeDelta = r.size + Vector2.one * (2f * HighlightOutset);
            Transform parent = highlight.parent;
            if (highlight.GetSiblingIndex() != parent.childCount - 1) highlight.SetAsLastSibling();
        }

        /// <summary>The highlighted control's rectangle in its canvas's own units (panel pixels), from its world corners.</summary>
        Rect TargetRectOnCanvas()
        {
            Transform canvasT = highlight.parent;
            highlightTarget.GetWorldCorners(corners);
            Vector3 a = canvasT.InverseTransformPoint(corners[0]), b = canvasT.InverseTransformPoint(corners[2]);
            return Rect.MinMaxRect(Mathf.Min(a.x, b.x), Mathf.Min(a.y, b.y), Mathf.Max(a.x, b.x), Mathf.Max(a.y, b.y));
        }

        /// <summary>
        /// Tests (LP Test 27): the target's rectangle and the ring's rectangle as drawn, both in the canvas's units, and
        /// whether the ring is the last thing drawn on that canvas. False when no ring is shown.
        /// </summary>
        public bool HighlightGeometry(out Rect target, out Rect ring, out bool drawnLast)
        {
            target = ring = new Rect();
            drawnLast = false;
            if (highlight == null || highlightTarget == null || !highlight.gameObject.activeInHierarchy) return false;
            target = TargetRectOnCanvas();
            highlight.GetWorldCorners(corners);
            Transform canvasT = highlight.parent;
            Vector3 a = canvasT.InverseTransformPoint(corners[0]), b = canvasT.InverseTransformPoint(corners[2]);
            ring = Rect.MinMaxRect(Mathf.Min(a.x, b.x), Mathf.Min(a.y, b.y), Mathf.Max(a.x, b.x), Mathf.Max(a.y, b.y));
            drawnLast = highlight.GetSiblingIndex() == canvasT.childCount - 1;
            return true;
        }

        /// <summary>The ring itself (tests, screenshots).</summary>
        public RectTransform HighlightRing { get { return highlight; } }

        void PulseHighlight()
        {
            if (highlight == null || !highlight.gameObject.activeSelf) return;
            float a = 0.55f + 0.45f * Mathf.Sin(Time.unscaledTime * 4f);
            foreach (Image img in highlightImages) { Color c = img.color; c.a = a; img.color = c; }
        }

        void FollowFrame()
        {
            EventSystem es = EventSystem.current;
            GameObject sel = es != null ? es.currentSelectedGameObject : null;
            bool mine = sel != null && sel.activeInHierarchy && sel.transform.IsChildOf(canvas.transform);
            frame.gameObject.SetActive(mine);
            if (!mine) return;
            var rt = (RectTransform)sel.transform;
            if (frame.parent != rt) frame.SetParent(rt, false);
            frame.anchorMin = Vector2.zero;
            frame.anchorMax = Vector2.one;
            frame.offsetMin = new Vector2(-7f, -7f);
            frame.offsetMax = new Vector2(7f, 7f);
            frame.SetAsLastSibling();
        }

        // ------------------------------------------------------------------ what the tutorial puts back

        /// <summary>The user's state before the tutorial, put back when it ends.</summary>
        public class Snapshot
        {
            public bool french;
            public bool status, plot, track, stars, orbit, bodyAxes, earthAxes, earthVec, sunVec, labels, smooth;
            public CameraRig.ViewState view;
            public bool hasView;
            public bool hasQuality;
            public QualityManager.Preset quality;
            public bool autoQuality;
            public bool powerOn, requestsOn, trackPicture;
            public bool wasFile;
            public VizController.SourceKind kind;
            public IFrameSource source;
            public int row;
            public double speed;
            public bool filePaused;
            public bool pausedBeforeHome;
            public string settingsJson;

            public static Snapshot Take(VrInterface ui)
            {
                var s = new Snapshot();
                s.french = Loc.French;
                s.status = ui.ShowStatus; s.plot = ui.ShowPlot; s.track = ui.ShowGroundTrack; s.stars = ui.ShowStars; s.orbit = ui.ShowOrbit;
                s.bodyAxes = ui.ShowBodyAxes; s.earthAxes = ui.ShowEarthAxes; s.earthVec = ui.ShowEarthVector; s.sunVec = ui.ShowSunVector;
                s.labels = ui.ShowLabels; s.smooth = ui.SmoothOrbit;
                if (ui.cameraRig != null) { s.view = ui.cameraRig.Capture(); s.hasView = true; }
                QualityManager qm = QualityManager.Instance;
                if (qm != null) { s.hasQuality = true; s.quality = qm.Current; s.autoQuality = qm.Auto; }
                if (ui.viz != null)
                {
                    s.powerOn = ui.viz.PowerOn;
                    s.requestsOn = ui.viz.RequestsOn;
                    s.kind = ui.viz.sourceKind;
                    s.source = ui.viz.Source;
                    var csv = ui.viz.Source as CsvFrameSource;
                    s.wasFile = csv != null;
                    if (csv != null) { s.row = csv.CurrentRow; s.speed = csv.PlaybackSpeed; s.filePaused = csv.UserPaused; }
                }
                s.trackPicture = AppSettings.Current.groundTrackSnapshot;
                s.pausedBeforeHome = ui.PausedBeforeHome;
                s.settingsJson = JsonUtility.ToJson(AppSettings.Current);
                return s;
            }

            public void Restore(VrInterface ui)
            {
                if (Loc.French != french) Loc.SetFrench(french);
                ui.SetShowStatus(status); ui.SetShowPlot(plot); ui.SetShowGroundTrack(track); ui.SetShowStars(stars); ui.SetShowOrbit(orbit);
                ui.ShowBodyAxes = bodyAxes; ui.ShowEarthAxes = earthAxes; ui.ShowEarthVector = earthVec; ui.ShowSunVector = sunVec;
                ui.ShowLabels = labels; ui.SmoothOrbit = smooth;
                if (hasView && ui.cameraRig != null) ui.cameraRig.Restore(view);
                QualityManager qm = QualityManager.Instance;
                if (hasQuality && qm != null)
                {
                    if (qm.Current != quality) qm.Apply(quality, "tutorial ended");
                    if (qm.Auto != autoQuality) qm.SetAuto(autoQuality);
                }
                VizController viz = ui.viz;
                if (viz != null)
                {
                    if (viz.PowerOn != powerOn) viz.PowerOn = powerOn;
                    if (viz.RequestsOn != requestsOn) viz.RequestsOn = requestsOn;
                    viz.sourceKind = kind;
                    if (wasFile)
                    {
                        var csv = viz.Source as CsvFrameSource;
                        if (csv == null || csv != source)
                        {
                            IFrameSource back = viz.MakeConfiguredSource();
                            if (back != null) viz.UseSource(back);
                            csv = viz.Source as CsvFrameSource;
                        }
                        if (csv != null) { csv.SeekRow(row); SetSpeed(csv, speed); csv.UserPaused = filePaused; }
                    }
                    else if (viz.Source != source)
                    {
                        IFrameSource back = viz.MakeConfiguredSource();     // the live feed again (TCP or the cloud)
                        if (back != null) viz.UseSource(back);
                    }
                }
                AppSettings.Current.groundTrackSnapshot = trackPicture;
                // anything else the user changed in the menu meanwhile (data link fields ...): the values from before
                JsonUtility.FromJsonOverwrite(settingsJson, AppSettings.Current);
                if (ui.GroundTrack != null) ui.GroundTrack.Refresh();
            }

            /// <summary>Set a replay's speed to the nearest of its steps.</summary>
            public static void SetSpeed(CsvFrameSource csv, double speed)
            {
                for (int guard = 0; guard < 10 && csv.PlaybackSpeed > speed + 1e-6; guard++) csv.ChangePlaybackSpeed(-1);
                for (int guard = 0; guard < 10 && csv.PlaybackSpeed < speed - 1e-6; guard++) csv.ChangePlaybackSpeed(1);
            }
        }
    }
}
