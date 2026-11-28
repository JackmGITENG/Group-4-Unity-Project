using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace EOSAT1
{
    /// <summary>
    /// The interactive tutorial (27 Nov 2026), started with TUTORIAL on the start page and replayable from there.
    ///
    /// Two kinds of steps:
    ///   ACTION ("watch, then you try"): the caption names the control, the tutorial does it once or twice itself
    ///          (Demo; a press by the user during the demo ends it and counts), then asks the user (YourTurn), says
    ///          "Well done!" for a moment and moves on by itself, but only when it sees the real result of the user's
    ///          input: the menu really opened, the view really changed, the replay really stepped back ... Never on
    ///          a timer.
    ///   INFO   one menu button is highlighted with a short caption; Next moves on.
    /// Back / Skip / Exit tutorial are always on the caption panel.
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
        public enum Phase { Off, Demo, YourTurn, Done, Info }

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
            public Func<string> watch, tryText, info;
            public VrMenu.Tab? tab;
            public Func<VrButton> target;
            public Func<VrButton> tryTarget;     // what to highlight on "your turn" when it differs (null = target)
            public Func<IEnumerator> demo;
            public Action enter;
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
        Coroutine demoRun, doneRun;
        Snapshot saved;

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
        /// <summary>True when the Next (or Finish) button is on the caption panel: INFO steps only.</summary>
        public bool NextButtonShown { get { return nextButton != null && nextButton.gameObject.activeSelf; } }
        /// <summary>The button highlighted now (null when none). For tests.</summary>
        public VrButton Highlighted { get; private set; }
        /// <summary>Demo speed: 1 = normal; the tests run the demos faster.</summary>
        public float DemoSpeed = 1f;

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

        public void Back()
        {
            if (!Running) return;
            EnterStep(Mathf.Max(0, stepIndex - 1));
        }

        void StopRuns()
        {
            if (demoRun != null) StopCoroutine(demoRun);
            if (doneRun != null) StopCoroutine(doneRun);
            demoRun = doneRun = null;
        }

        int enteredFrame = -10;

        void EnterStep(int i)
        {
            StopRuns();
            stepIndex = i;
            goalIndex = 0;
            enteredFrame = Time.frameCount;     // the click on Next / Skip / Previous must not also end this step's demo
            interrupted = simulatedInput = false;
            Step s = steps[i];
            if (s.tab.HasValue && ui.Menu != null) ui.Menu.OpenTab(s.tab.Value);
            if (s.enter != null) s.enter();
            SetHighlight(s.target != null ? s.target() : null);
            if (s.kind == Kind.Info) phase = Phase.Info;
            else
            {
                phase = Phase.Demo;
                demoRun = StartCoroutine(RunDemo(s));
            }
            Relabel();
            nextButton.gameObject.SetActive(s.kind == Kind.Info);
            EventSystem es = EventSystem.current;
            if (es != null && s.kind == Kind.Info && (ui.Menu == null || !ui.Menu.IsOpen)) es.SetSelectedGameObject(nextButton.gameObject);
        }

        IEnumerator RunDemo(Step s)
        {
            if (s.demo != null) yield return s.demo();
            demoRun = null;
            StartYourTurn();
        }

        /// <summary>Tests: end the demo of the current step now and hand over to the user.</summary>
        public void FinishDemo()
        {
            if (phase != Phase.Demo) return;
            StopRuns();
            StartYourTurn();
        }

        void StartYourTurn()
        {
            Step s = steps[stepIndex];
            phase = Phase.YourTurn;
            goalIndex = 0;
            Func<VrButton> t = s.tryTarget ?? s.target;
            if (t != null) SetHighlight(t());
            // after an interruption the baseline was taken just before the user's own press (see Update)
            if (!interrupted && s.goals.Count > 0 && s.goals[0].begin != null) s.goals[0].begin();
            interrupted = false;
            RefreshText();
        }

        IEnumerator Wait(float seconds) { yield return new WaitForSecondsRealtime(seconds / Mathf.Max(0.05f, DemoSpeed)); }

        void Update()
        {
            if (!Running) return;
            if (ui.Home != null && ui.Home.IsOpen) { Finish(false); return; }   // left some other way

            // The user may act while the demo is still running (27 Nov 2026). Their press ends the demo at once and
            // counts: the first goal's starting point is taken every demo frame BEFORE any press, so the press that
            // ended the demo is compared with the state just before it.
            if (phase == Phase.Demo)
            {
                Step d = steps[stepIndex];
                bool acted = simulatedInput || (Time.frameCount - enteredFrame > 1 && UserPressedSomething());
                simulatedInput = false;
                if (acted && d.goals.Count > 0)
                {
                    StopRuns();
                    interrupted = true;
                    if (ui.viz != null) ui.viz.LogNote("tutorial: the user acted during the demo of step " + (stepIndex + 1) + " (" + d.id + ")");
                    StartYourTurn();
                }
                else if (d.goals.Count > 0 && d.goals[0].begin != null) d.goals[0].begin();
            }

            if (phase == Phase.YourTurn)
            {
                Step s = steps[stepIndex];
                if (goalIndex < s.goals.Count && s.goals[goalIndex].check())
                {
                    goalIndex++;
                    if (goalIndex < s.goals.Count) { if (s.goals[goalIndex].begin != null) s.goals[goalIndex].begin(); }
                    else { phase = Phase.Done; doneRun = StartCoroutine(AfterDone()); }
                    RefreshText();
                }
            }
            if (Time.frameCount % 10 == 0) RefreshText();    // the "menu is closed" hint, live labels
            PulseHighlight();
            FollowFrame();
        }

        bool interrupted, simulatedInput;

        /// <summary>Tests: behave as if the user pressed a button or key this frame (the next Update sees it).</summary>
        public void SimulateUserInput() { simulatedInput = true; }

        /// <summary>A real press this frame: a controller button, a mouse click or a key (pointing or moving the stick is not).</summary>
        bool UserPressedSomething()
        {
            VrInput i = ui.Input;
            if (i != null && (i.MenuButton.WasPressedThisFrame() || i.A.WasPressedThisFrame() || i.B.WasPressedThisFrame() || i.X.WasPressedThisFrame()
                || i.LeftGrip.WasPressedThisFrame() || i.RightGrip.WasPressedThisFrame() || i.RightStickClick.WasPressedThisFrame()
                || i.LeftTrigger.WasPressedThisFrame() || i.RightTrigger.WasPressedThisFrame())) return true;
            Mouse m = Mouse.current;
            if (m != null && (m.leftButton.wasPressedThisFrame || m.rightButton.wasPressedThisFrame)) return true;
            Keyboard k = Keyboard.current;
            return k != null && k.anyKey.wasPressedThisFrame;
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
            if (s.kind == Kind.Info) sb.Append(s.info());
            else if (phase == Phase.Demo) sb.Append("<b>").Append(Loc.T("tut_watch")).Append("</b>  ").Append(s.watch());
            else
            {
                sb.Append("<b>").Append(Loc.T(phase == Phase.Done ? "tut_done" : "tut_your_turn")).Append("</b>  ");
                if (phase != Phase.Done) sb.Append(s.tryText());
                if (s.goals.Count > 1)
                {
                    sb.Append("\n");
                    for (int g = 0; g < s.goals.Count; g++)
                    {
                        if (g > 0) sb.Append("   ·   ");
                        string label = Loc.T(s.goals[g].labelKey, LangName(!saved.french), LangName(saved.french));
                        if (g < goalIndex) sb.Append("<color=#9EE0A8>").Append(label).Append(" ").Append(Loc.T("tut_done_item")).Append("</color>");
                        else if (g == goalIndex) sb.Append("<b>").Append(label).Append("</b>");
                        else sb.Append("<color=#8A93A0>").Append(label).Append("</color>");
                    }
                }
            }
            string hint = MenuHint(s);
            if (hint.Length > 0) sb.Append("\n<color=#FFD199>").Append(hint).Append("</color>");
            body.text = sb.ToString();
        }

        string MenuHint(Step s)
        {
            if (!s.tab.HasValue || phase == Phase.Demo || ui.Menu == null) return "";
            if (!ui.Menu.IsOpen) return Loc.T("tut_hint_menu", MenuKey());
            if (ui.Menu.CurrentTab != s.tab.Value) return Loc.T("tut_hint_tab", Loc.T(TabKey(s.tab.Value)));
            return "";
        }

        static string TabKey(VrMenu.Tab t) { return t == VrMenu.Tab.Views ? "tab_views" : t == VrMenu.Tab.Time ? "tab_time" : t == VrMenu.Tab.Show ? "tab_show" : "tab_info"; }

        static string LangName(bool french) { return french ? "Français" : "English"; }

        // names of the controls, from the bindings
        string MenuKey() { return ControlNames.For(ui.Input.MenuButton); }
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

            // 1. menu
            Step s = Add("menu", Kind.Action, "tut_menu_title");
            s.watch = () => Loc.T("tut_menu_watch", MenuKey());
            s.tryText = () => Loc.T("tut_menu_try", MenuKey());
            s.demo = () => DemoMenu();
            GoalState(s, "tut_g_open", () => ui.Menu.IsOpen);
            GoalState(s, "tut_g_close", () => !ui.Menu.IsOpen);
            GoalState(s, "tut_g_open_again", () => ui.Menu.IsOpen);

            // 2. views
            s = Add("views", Kind.Action, "tut_views_title");
            string pc = ControlNames.Headset ? "" : "_pc";
            s.watch = () => Loc.T("tut_views_watch" + pc, ControlNames.For(ui.Input.LeftGrip), ControlNames.For(ui.Input.RightGrip));
            s.tryText = () => Loc.T("tut_views_try" + pc, ControlNames.For(ui.Input.LeftGrip), ControlNames.For(ui.Input.RightGrip));
            s.demo = () => DemoViews();
            for (int k = 0; k < 2; k++)
            {
                int v0 = 0;
                s.goals.Add(new Goal { labelKey = k == 0 ? "tut_g_view1" : "tut_g_view2", begin = () => v0 = rig != null ? rig.CurrentIndex : 0, check = () => rig != null && rig.CurrentIndex != v0 });
            }

            // 3. time controls (Time page)
            s = Add("time_back", Kind.Action, "tut_back_title");
            s.tab = VrMenu.Tab.Time;
            s.target = () => Btn("step_back");
            s.enter = () => { if (pb != null) pb.Pause(); };
            s.watch = () => Loc.T("tut_back_watch", Label("step_back"));
            s.tryText = () => Press(Label("step_back")) + ".";
            s.demo = () => DemoPresses("step_back", "step_back");
            int i0 = 0;
            s.goals.Add(new Goal { labelKey = "tut_g_back", begin = () => i0 = pb != null ? pb.Index : 0, check = () => pb != null && pb.Index < i0 });

            s = Add("time_faster", Kind.Action, "tut_faster_title");
            s.tab = VrMenu.Tab.Time;
            s.target = () => Btn("faster");
            s.enter = () => { if (pb != null) pb.Resume(); };
            s.watch = () => Loc.T("tut_faster_watch", Label("faster"));
            s.tryText = () => Press(Label("faster")) + ".";
            s.demo = () => DemoPresses("faster", "slower");
            double sp0 = 1;
            s.goals.Add(new Goal { labelKey = "tut_g_faster", begin = () => sp0 = pb != null ? pb.Speed : 1, check = () => pb != null && pb.Speed > sp0 + 1e-6 });

            s = Add("time_slower", Kind.Action, "tut_slower_title");
            s.tab = VrMenu.Tab.Time;
            s.target = () => Btn("slower");
            s.watch = () => Loc.T("tut_slower_watch", Label("slower"));
            s.tryText = () => Press(Label("slower")) + ".";
            s.demo = () => DemoPresses("slower", "faster");
            double sp1 = 1;
            s.goals.Add(new Goal { labelKey = "tut_g_slower", begin = () => sp1 = pb != null ? pb.Speed : 1, check = () => pb != null && pb.Speed < sp1 - 1e-6 });

            s = Add("time_pause", Kind.Action, "tut_pause_title");
            s.tab = VrMenu.Tab.Time;
            s.target = () => Btn("pause");
            s.enter = () => { if (pb != null) pb.Resume(); };
            s.watch = () => Loc.T("tut_pause_watch", Loc.T("pause"), ControlNames.For(ui.Input.A));
            s.tryText = () => Loc.T("tut_pause_try", Press(Loc.T("pause")), ControlNames.For(ui.Input.A));
            s.demo = () => DemoPresses("pause", "pause");
            s.goals.Add(new Goal { labelKey = "tut_g_paused", check = () => pb != null && pb.IsPaused });

            s = Add("time_live", Kind.Action, "tut_live_title");
            s.tab = VrMenu.Tab.Time;
            s.target = () => Btn("go_live");
            s.tryTarget = () => Btn("pause");       // "Go to live" is greyed out on the sample file: the user presses Play
            s.enter = () => { if (pb != null) pb.Pause(); };
            s.watch = () => Loc.T("tut_live_watch", Loc.T("go_live"), ControlNames.For(ui.Input.B));
            s.tryText = () => Loc.T("tut_live_try", Press(Loc.T("play")));
            s.demo = () => DemoWait(3f);
            s.goals.Add(new Goal { labelKey = "tut_g_playing", check = () => pb != null && !pb.IsPaused });

            // 4. a few display items (Show page)
            AddToggleStep("show_plot", "tut_plot_title", () => ui.ShowPlot, v => ui.SetShowPlot(v));
            AddToggleStep("show_stars", "tut_stars_title", () => ui.ShowStars, v => ui.SetShowStars(v));

            // 5. language (Info page)
            s = Add("language", Kind.Action, "tut_lang_title");
            s.tab = VrMenu.Tab.Info;
            s.target = () => Btn(Loc.French ? "lang_en" : "lang_fr");
            s.watch = () => Loc.T("tut_lang_watch");
            s.tryText = () => Loc.T("tut_lang_try", LangName(!saved.french), LangName(saved.french));
            s.demo = () => DemoLanguage();
            // the goal labels name the two languages: "Français" then "English" (or the other way round)
            s.goals.Add(new Goal { labelKey = "tut_g_lang1", check = () => Loc.French != saved.french });
            s.goals.Add(new Goal { labelKey = "tut_g_lang2", check = () => Loc.French == saved.french });

            // 6-9. info steps on the Info page
            AddInfo("controls", "tut_controls_title", "help", () => Loc.T("tut_controls_info", Label("help")));
            AddInfo("data_link", "tut_link_title", "data_link", () => Loc.T("tut_link_info", Label("data_link")));
            AddInfo("ground_track", "tut_track_title", "track_open", () => Loc.T("tut_track_info", Label("track_open")));
            AddInfo("quality", "tut_quality_title", "quality", () => Loc.T("tut_quality_info", Label("quality")));
            AddInfo("flight_director", "tut_fd_title", "fd", () => Loc.T("tut_fd_info", Label("fd")));
            AddInfo("power", "tut_power_title", "power", () => Loc.T("tut_power_info", Label("power")));

            // 10. done
            s = Add("complete", Kind.Info, "tut_complete_title");
            s.enter = () => { if (ui.Menu != null && ui.Menu.IsOpen) ui.Menu.SetOpen(false); };
            s.info = () => Loc.T("tut_complete_info");
        }

        Step Add(string id, Kind kind, string titleKey)
        {
            var s = new Step { id = id, kind = kind, titleKey = titleKey };
            steps.Add(s);
            return s;
        }

        static void GoalState(Step s, string labelKey, Func<bool> check) { s.goals.Add(new Goal { labelKey = labelKey, check = check }); }

        void AddToggleStep(string key, string titleKey, Func<bool> get, Action<bool> set)
        {
            Step s = Add(key, Kind.Action, titleKey);
            s.tab = VrMenu.Tab.Show;
            s.target = () => Btn(key);
            s.enter = () => { if (!get()) set(true); };
            s.watch = () => Loc.T("tut_toggle_watch", Loc.T(key));
            s.tryText = () => Loc.T("tut_toggle_try", Loc.T(key), Press(Loc.T(key)));
            s.demo = () => DemoPresses(key, key);
            GoalState(s, "tut_g_off", () => !get());
            GoalState(s, "tut_g_on", () => get());
        }

        void AddInfo(string id, string titleKey, string buttonKey, Func<string> text)
        {
            Step s = Add(id, Kind.Info, titleKey);
            s.tab = VrMenu.Tab.Info;
            s.target = () => Btn(buttonKey);
            s.info = text;
        }

        // ------------------------------------------------------------------ the demos (the tutorial does it itself)

        IEnumerator DemoMenu()
        {
            if (!ui.Menu.IsOpen) { ui.ToggleMenu(); yield return Wait(1.0f); }
            yield return Wait(1.2f);
            ui.ToggleMenu();                       // close
            yield return Wait(1.4f);
            ui.ToggleMenu();                       // open again
            yield return Wait(1.4f);
            ui.ToggleMenu();                       // closed: now the user opens it
            yield return Wait(0.6f);
        }

        IEnumerator DemoViews()
        {
            CameraRig rig = ui.cameraRig;
            if (rig == null) yield break;
            int n = CameraRig.ViewNames.Length, start = rig.CurrentIndex;
            yield return Wait(1.0f);
            rig.SetView((start + 1) % n);
            yield return Wait(1.8f);
            rig.SetView((start + 2) % n);
            yield return Wait(1.8f);
            rig.SetView(start);
            yield return Wait(1.0f);
        }

        IEnumerator DemoPresses(string first, string second)
        {
            yield return Wait(1.2f);
            PressNamed(first);
            yield return Wait(1.6f);
            PressNamed(second);
            yield return Wait(1.0f);
        }

        IEnumerator DemoWait(float seconds) { yield return Wait(seconds); }

        IEnumerator DemoLanguage()
        {
            bool fr = saved.french;
            yield return Wait(1.2f);
            PressNamed(fr ? "lang_en" : "lang_fr");
            yield return Wait(2.2f);
            PressNamed(fr ? "lang_fr" : "lang_en");
            yield return Wait(1.0f);
        }

        /// <summary>The demo presses the real button (same code as a laser or mouse press), with the highlight on it.</summary>
        void PressNamed(string key)
        {
            VrButton b = Btn(key);
            if (b == null) return;
            SetHighlight(b);
            if (b.button.IsInteractable()) b.button.onClick.Invoke();
        }

        // ------------------------------------------------------------------ highlight ring

        // The ring used to be a child of the button, 16 px outside it. The Show page's buttons are only 8 px apart (the
        // columns 14 px), so it lay on the neighbouring buttons; the buttons built after the target were drawn over parts
        // of it (uGUI draws in hierarchy order), and so was the menu's cyan focus frame (re-parented last every frame).
        // What stayed visible looked shifted down and left of the button (27 Nov 2026). Now the ring is the LAST child
        // of the button's canvas, so nothing is drawn over it, it is placed from the button's own corners every frame
        // (LateUpdate), and it sits only 4 px outside the button, inside the narrowest gap.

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
            if (Running) PlaceHighlight();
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
