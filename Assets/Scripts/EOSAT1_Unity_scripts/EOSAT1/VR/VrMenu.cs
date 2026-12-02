using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace EOSAT1
{
    /// <summary>
    /// The VR menu: four pages of large buttons.
    ///
    ///   Views   the five viewpoints, the distance, smooth / stepped free move, move round the spacecraft, re-centre
    ///   Time    pause, step, restart, speed, the timeline bar, back to live, recorded sessions
    ///   Show    switch each extra on or off (axes, arrows, orbit line, panels, stars), or all at once
    ///   Info    language, the controls page, the data link (cloud WebSocket, TCP or sample file), the
    ///           frame-rate test, the axis names (client or ICD), the optional channels (flight director present /
    ///           requests page, power), and the client's ground track (opened in the PC browser)
    ///
    /// It only calls methods that already exist elsewhere (through VrInterface); it holds no state of its own
    /// beyond which page is open. Texts come from Loc, so the whole menu switches language at once.
    /// </summary>
    public class VrMenu : MonoBehaviour
    {
        public const float Width = 1000f, Height = 760f;
        const float Margin = 24f, PageY = 128f, PageW = Width - 2f * Margin, PageH = Height - PageY - Margin;

        enum Page { Views, Time, Show, Info, Recordings, Help, DataLink, Requests, Track, Sound }

        VrInterface ui;
        Canvas canvas;
        RectTransform focusFrame;
        readonly Dictionary<Page, RectTransform> pages = new Dictionary<Page, RectTransform>();
        readonly Dictionary<Page, GameObject> firstControl = new Dictionary<Page, GameObject>();
        readonly VrButton[] tabs = new VrButton[4];
        readonly List<Action> refreshers = new List<Action>();     // run every frame while open (cheap: text / colour)
        readonly List<Action> relabelers = new List<Action>();     // run when the language changes
        Page page = Page.Views;
        float nextRefresh;

        public Canvas Canvas { get { return canvas; } }
        public bool IsOpen { get { return canvas != null && canvas.gameObject.activeSelf; } }
        /// <summary>Name of the open page (for tests).</summary>
        public string PageName { get { return page.ToString(); } }

        public static VrMenu Create(VrInterface ui, Camera eventCamera)
        {
            Canvas c = VrUi.Panel("VR Menu", Width, Height, eventCamera);
            var m = c.gameObject.AddComponent<VrMenu>();
            m.ui = ui;
            m.canvas = c;
            m.eventCamera = eventCamera;
            m.Build();
            return m;
        }

        // ------------------------------------------------------------------ controls diagram (24-25 Nov 2026)
        //
        // Info > Controls shows a labelled picture of both controllers on its own large panel, above the menu
        // (VrInterface places it). The pictures are Assets/Resources/EOSAT1 Controls EN.bytes and FR.bytes: PNG
        // files kept as raw bytes so Unity does not compress the text in them. To change a label, redraw the PNG
        // (tools/controls_diagram.py) and replace the .bytes file.

        public const float ControlsWidth = 2200f, ControlsHeight = 1200f;
        Camera eventCamera;
        Canvas controlsCanvas;
        RawImage controlsImage;
        Texture2D controlsTex;
        bool controlsFrench;

        /// <summary>The large controls-diagram panel (shown with the Controls page).</summary>
        public Canvas ControlsCanvas { get { return controlsCanvas; } }

        void BuildControlsPanel()
        {
            controlsCanvas = VrUi.Panel("VR Controls Diagram", ControlsWidth, ControlsHeight, eventCamera);
            var go = new GameObject("Diagram", typeof(RectTransform));
            go.transform.SetParent(controlsCanvas.transform, false);
            const float inset = 14f;      // the panel's rounded corners show round the picture
            VrUi.Place((RectTransform)go.transform, inset, inset, ControlsWidth - 2f * inset, ControlsHeight - 2f * inset);
            controlsImage = go.AddComponent<RawImage>();
            controlsImage.raycastTarget = false;
            LoadControlsPicture();
            controlsCanvas.gameObject.SetActive(false);
        }

        void LoadControlsPicture()
        {
            if (controlsImage == null) return;
            if (controlsTex != null && controlsFrench == Loc.French) return;
            var bytes = Resources.Load<TextAsset>(Loc.French ? "EOSAT1 Controls FR" : "EOSAT1 Controls EN");
            if (bytes == null) { controlsImage.enabled = false; return; }
            if (controlsTex == null)
                controlsTex = new Texture2D(2, 2, TextureFormat.RGBA32, true) { name = "EOSAT1 controls", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear, anisoLevel = 4 };
            controlsImage.enabled = controlsTex.LoadImage(bytes.bytes);
            controlsImage.texture = controlsTex;
            controlsFrench = Loc.French;
        }

        void ShowControlsPanel(bool on)
        {
            if (controlsCanvas == null) return;
            if (on) LoadControlsPicture();
            controlsCanvas.gameObject.SetActive(on);
            UpdatePushBack();
        }

        /// <summary>(30 Nov 2026) While a big panel (controls diagram, large ground track) is open, the spacecraft is
        /// moved back so it is never in front of it; it comes back when the panel closes.</summary>
        void UpdatePushBack()
        {
            if (ui != null && ui.cameraRig != null) ui.cameraRig.SetPushedBack(ControlsShown || TrackShown);
        }

        /// <summary>The start page shows the same controls diagram (its CONTROLS button).</summary>
        public void SetControlsVisible(bool on) { ShowControlsPanel(on); }

        /// <summary>True while the controls diagram is on screen (Info > Controls), however it was opened. The tutorial follows it.</summary>
        public bool ControlsShown { get { return controlsCanvas != null && controlsCanvas.gameObject.activeInHierarchy; } }
        /// <summary>True while the large ground track is on screen (Info > Open ground track).</summary>
        public bool TrackShown { get { return trackCanvas != null && trackCanvas.gameObject.activeInHierarchy; } }
        /// <summary>True while the menu is open on the Data link page.</summary>
        public bool DataLinkShown { get { return IsOpen && page == Page.DataLink; } }

        // ------------------------------------------------------------------ large ground track (Info > Ground track)
        //
        // The same picture of the client's page as the ground-track panel on the right, but big, on its own panel
        // where the controls diagram goes. It keeps the pictures coming even if the small panel is switched off.

        Canvas trackCanvas;
        float nextTrackRefresh;
        RawImage trackImage;
        TextMeshProUGUI trackTitle, trackNote, trackStatus;
        TrackMap trackOwnMap;      // (30 Nov 2026) our own ground track, for the sample file and recordings

        /// <summary>The large ground-track panel (shown with the Ground track page).</summary>
        public Canvas TrackCanvas { get { return trackCanvas; } }

        void BuildTrackPanel()
        {
            const float w = ControlsWidth, h = ControlsHeight;
            trackCanvas = VrUi.Panel("VR Ground Track (large)", w, h, eventCamera);
            Transform t = trackCanvas.transform;
            trackTitle = VrUi.Text(t, 40, 22, 900, 64, "", 60f, TextAlignmentOptions.Left, VrUi.TextColor, true);
            trackStatus = VrUi.Text(t, 960, 34, w - 1000, 50, "", 34f, TextAlignmentOptions.Right, VrUi.DimTextColor);
            const float py = 100f, ph = h - py - 26f, pw = ph * 16f / 9f;
            float px = (w - pw) * 0.5f;
            VrUi.Box(t, px, py, pw, ph, new Color(0.01f, 0.015f, 0.025f, 1f));
            var go = new GameObject("Ground track picture", typeof(RectTransform));
            go.transform.SetParent(t, false);
            VrUi.Place((RectTransform)go.transform, px, py, pw, ph);
            trackImage = go.AddComponent<RawImage>();
            trackImage.raycastTarget = false;
            trackImage.enabled = false;
            trackNote = VrUi.Text(t, px + 80, py + ph * 0.5f - 120, pw - 160, 240, "", 46f, TextAlignmentOptions.Center, VrUi.DimTextColor);
            trackOwnMap = TrackMap.Build(t, px, py, pw, ph, 34f);
            trackOwnMap.SetActive(false);
            trackCanvas.gameObject.SetActive(false);
        }

        void ShowTrackPanel(bool on)
        {
            if (trackCanvas == null) return;
            trackCanvas.gameObject.SetActive(on);
            if (on) RefreshTrackPanel();
            UpdatePushBack();
        }

        void RefreshTrackPanel()
        {
            GroundTrackPanel gt = ui.GroundTrack;
            if (gt == null) return;
            if (!gt.gameObject.activeInHierarchy) gt.Tick();          // keep the pictures coming
            Texture pic = gt.PictureTexture;
            bool own = !gt.ShowsClientPage;                      // our own map (sample / recording, or swapped)
            trackImage.texture = pic;
            trackImage.enabled = pic != null;
            trackNote.gameObject.SetActive(pic == null && !own);
            trackOwnMap.SetActive(own);
            if (own) trackOwnMap.Refresh(ui.viz);
            trackTitle.text = Loc.T("show_track");
            trackStatus.text = pic != null ? gt.StatusLine : "";
            trackNote.text = pic != null || own ? "" : gt.StatusLine;
        }

        // ------------------------------------------------------------------ open / close / pages

        public void SetOpen(bool open)
        {
            canvas.gameObject.SetActive(open);
            if (!open) { ShowControlsPanel(false); ShowTrackPanel(false); }
            EventSystem es = EventSystem.current;
            if (open) Show(TabOf(page));
            else if (es != null) es.SetSelectedGameObject(null);
        }

        /// <summary>B button: from a sub-page back to its page, otherwise close the menu.</summary>
        public void Back()
        {
            if (page == Page.Recordings) Show(Page.Time);
            else if (page == Page.Help || page == Page.DataLink || page == Page.Requests || page == Page.Track || page == Page.Sound) Show(Page.Info);
            else SetOpen(false);
        }

        void Show(Page p)
        {
            page = p;
            ShowControlsPanel(p == Page.Help && IsOpen);
            ShowTrackPanel(p == Page.Track && IsOpen);
            foreach (KeyValuePair<Page, RectTransform> kv in pages) kv.Value.gameObject.SetActive(kv.Key == p);
            for (int i = 0; i < tabs.Length; i++) tabs[i].SetActive((int)TabOf(p) == i);
            if (p == Page.Recordings) FillRecordings();
            RefreshNow();
            GameObject first;
            EventSystem es = EventSystem.current;
            if (es != null && firstControl.TryGetValue(p, out first) && first != null) es.SetSelectedGameObject(first);
        }

        static Page TabOf(Page p)
        {
            if (p == Page.Recordings) return Page.Time;
            if (p == Page.Help || p == Page.DataLink || p == Page.Requests || p == Page.Track || p == Page.Sound) return Page.Info;
            return p;
        }

        /// <summary>Open a page by name (used by tests and by the Editor menu).</summary>
        public void ShowPage(string name)
        {
            Page p;
            if (Enum.TryParse(name, out p)) { if (!IsOpen) canvas.gameObject.SetActive(true); Show(p); }
        }

        // ------------------------------------------------------------------ building

        void Build()
        {
            Transform t = canvas.transform;

            // tabs across the top, close on the right
            string[] tabKeys = { "tab_views", "tab_time", "tab_show", "tab_info" };
            float tabW = 190f;             // four tabs end before the Close button (no overlap)
            for (int i = 0; i < 4; i++)
            {
                Page target = (Page)i;
                string key = tabKeys[i];
                VrButton b = VrUi.Button(t, Margin + i * (tabW + VrUi.Gap), Margin, tabW, 88f, "", () => Show(target), VrUi.TitleText - 6f);
                tabs[i] = b;
                Name(key, b);
                relabelers.Add(() => b.Label = Loc.T(key));
            }
            VrButton close = VrUi.Button(t, Width - Margin - 130f, Margin, 130f, 88f, "", () => SetOpen(false));
            relabelers.Add(() => close.Label = Loc.T("close"));

            BuildViews(NewPage(Page.Views));
            BuildTime(NewPage(Page.Time));
            BuildShow(NewPage(Page.Show));
            BuildInfo(NewPage(Page.Info));
            BuildRecordings(NewPage(Page.Recordings));
            BuildHelp(NewPage(Page.Help));
            BuildDataLink(NewPage(Page.DataLink));
            BuildRequests(NewPage(Page.Requests));

            focusFrame = VrUi.FocusFrame(t);
            BuildControlsPanel();
            BuildTrackPanel();
            BuildTrackPage(NewPage(Page.Track));
            BuildSound(NewPage(Page.Sound));
            Relabel();
            Loc.Changed += Relabel;
        }

        void OnDestroy()
        {
            Loc.Changed -= Relabel;
            if (controlsTex != null) Destroy(controlsTex);
        }

        RectTransform NewPage(Page p)
        {
            RectTransform rt = VrUi.Group(canvas.transform, "Page " + p, Margin, PageY, PageW, PageH);
            pages[p] = rt;
            return rt;
        }

        void Relabel()
        {
            if (controlsCanvas != null && controlsCanvas.gameObject.activeSelf) LoadControlsPicture();
            foreach (Action a in relabelers) a();
            RefreshNow();
        }

        VrButton Btn(RectTransform parent, float x, float y, float w, float h, string key, Action onClick, float textSize = VrUi.BodyText)
        {
            VrButton b = VrUi.Button(parent, x, y, w, h, "", () => { onClick(); RefreshNow(); }, textSize);
            if (key != null) { relabelers.Add(() => b.Label = Loc.T(key)); Name(key, b); }
            return b;
        }

        // ------------------------------------------------------------------ named buttons (tutorial, tests)

        readonly Dictionary<string, VrButton> named = new Dictionary<string, VrButton>();

        void Name(string key, VrButton b) { if (!named.ContainsKey(key)) named[key] = b; }

        /// <summary>
        /// A menu button by its text key ("step_back", "show_plot", "help", "data_link", "track_open", "quality", "fd",
        /// "power", "lang_en", "lang_fr", "home_return", "tab_time" ...): the tutorial points at the real buttons.
        /// </summary>
        public VrButton Named(string key) { VrButton b; return named.TryGetValue(key, out b) ? b : null; }

        public enum Tab { Views = 0, Time = 1, Show = 2, Info = 3 }

        /// <summary>The tab shown now (sub-pages count as their tab).</summary>
        public Tab CurrentTab { get { return (Tab)(int)TabOf(page); } }

        /// <summary>Open the menu on one of its four tabs.</summary>
        public void OpenTab(Tab t)
        {
            if (!IsOpen) SetOpen(true);
            Show((Page)(int)t);
        }

        /// <summary>"Network: Wi-Fi 192.168.1.20   cloud ops.c2o.live: reachable" (task C: Air Link / hotspot checks).</summary>
        static string NetworkLine()
        {
            string a = NetworkStatus.Adapter;
            int c = NetworkStatus.CloudReachable;
            return Loc.T("net_line", a.Length > 0 ? a : Loc.T("net_none"),
                Loc.T(c < 0 ? "net_checking" : c > 0 ? "net_ok" : "net_down"));
        }

        /// <summary>Long, changing texts (lists, link messages, French): shrink to fit the box instead of running off it.</summary>
        static void AutoSize(TextMeshProUGUI t, float min, float max)
        {
            t.enableAutoSizing = true;
            t.fontSizeMin = min;
            t.fontSizeMax = max;
            t.overflowMode = TextOverflowModes.Ellipsis;
            t.lineSpacing = 6f;
        }

        TextMeshProUGUI Txt(RectTransform parent, float x, float y, float w, float h, string key, float size, Color color,
            TextAlignmentOptions align = TextAlignmentOptions.Left, bool bold = false)
        {
            TextMeshProUGUI t = VrUi.Text(parent, x, y, w, h, "", size, align, color, bold);
            if (key != null) relabelers.Add(() => t.text = Loc.T(key));
            return t;
        }

        // ------------------------------------------------------------------ Views

        void BuildViews(RectTransform p)
        {
            float w = (PageW - 2f * VrUi.Gap) / 3f, h = 104f;
            // the buttons in CameraRig.DisplayOrder (30 Nov 2026): Facing Earth, Fixed camera, Free move / Facing Sun, Fixed panels, Reset
            var viewButtons = new VrButton[5];
            for (int i = 0; i < 5; i++)
            {
                int index = CameraRig.DisplayOrder[i];
                viewButtons[i] = Btn(p, (i % 3) * (w + VrUi.Gap), (i / 3) * (h + VrUi.Gap), w, h, "view_" + index,
                    () => { if (ui.cameraRig != null) ui.cameraRig.SetView(index); });
            }
            firstControl[Page.Views] = viewButtons[0].gameObject;
            VrButton reset = Btn(p, 2f * (w + VrUi.Gap), h + VrUi.Gap, w, h, "recentre", () => { if (ui.cameraRig != null) ui.cameraRig.ResetView(); });

            TextMeshProUGUI hint = Txt(p, 0, 2f * (h + VrUi.Gap), PageW, 56f, null, VrUi.SmallText, VrUi.DimTextColor);

            // (30 Nov 2026) the distance line is gone (closer / further is still on the left stick)
            float y = 2f * (h + VrUi.Gap) + 64f;
            // smooth / stepped free move (replaces the "Move round the spacecraft" heading, which repeated the hint)
            VrButton moveMode = Btn(p, 0, y, PageW, 70f, null, () => ui.SmoothOrbit = !ui.SmoothOrbit, VrUi.SmallText);
            y += 78f;
            float w4 = (PageW - 3f * VrUi.Gap) / 4f;
            VrButton left = Btn(p, 0, y, w4, VrUi.ButtonHeight, "move_left", () => Orbit(-1, 0));
            VrButton right = Btn(p, w4 + VrUi.Gap, y, w4, VrUi.ButtonHeight, "move_right", () => Orbit(1, 0));
            VrButton up = Btn(p, 2f * (w4 + VrUi.Gap), y, w4, VrUi.ButtonHeight, "move_up", () => Orbit(0, 1));
            VrButton down = Btn(p, 3f * (w4 + VrUi.Gap), y, w4, VrUi.ButtonHeight, "move_down", () => Orbit(0, -1));

            // Stick navigation, spelled out for the rows under the views: Unity's automatic choice only reached the
            // full-width Free move button from the middle button above it. Down from any button of the second row
            // goes to it, down from it goes to the move buttons, and up from any move button comes back to it.
            VrButton[] row2 = { viewButtons[3], viewButtons[4], reset };
            VrButton[] row4 = { left, right, up, down };
            for (int i = 0; i < row2.Length; i++)
                Nav(row2[i], viewButtons[i], moveMode, i > 0 ? row2[i - 1] : null, i < row2.Length - 1 ? row2[i + 1] : null);
            Nav(moveMode, row2[1], row4[0], null, null);
            for (int i = 0; i < row4.Length; i++)
                Nav(row4[i], moveMode, null, i > 0 ? row4[i - 1] : null, i < row4.Length - 1 ? row4[i + 1] : null);

            refreshers.Add(() =>
            {
                if (page != Page.Views || ui.cameraRig == null) return;
                int current = ui.cameraRig.CurrentIndex;
                for (int i = 0; i < 5; i++) viewButtons[i].SetActive(CameraRig.DisplayOrder[i] == current);
                hint.text = Loc.T("view_" + current + "_hint");
                moveMode.Label = Loc.T("move_mode", Loc.T(ui.SmoothOrbit ? "move_smooth" : "move_steps"));
            });
        }

        /// <summary>Fixed stick neighbours of one button (null = nothing that way).</summary>
        static void Nav(VrButton b, VrButton up, VrButton down, VrButton left, VrButton right)
        {
            Navigation n = new Navigation { mode = Navigation.Mode.Explicit };
            n.selectOnUp = up != null ? up.button : null;
            n.selectOnDown = down != null ? down.button : null;
            n.selectOnLeft = left != null ? left.button : null;
            n.selectOnRight = right != null ? right.button : null;
            b.button.navigation = n;
        }

        void Orbit(int x, int y)
        {
            if (ui.cameraRig != null) ui.cameraRig.OrbitBy(x * ui.orbitStepDeg, y * ui.orbitStepUpDeg);
        }

        // ------------------------------------------------------------------ Time

        Slider timeline;
        bool settingSlider;

        void BuildTime(RectTransform p)
        {
            PlaybackController pb = ui.playback;
            TextMeshProUGUI state = Txt(p, 0, 0, PageW, 46f, null, VrUi.BodyText, VrUi.TextColor, TextAlignmentOptions.Left, true);
            TextMeshProUGUI when = Txt(p, 0, 46f, PageW, 44f, null, VrUi.SmallText, VrUi.DimTextColor);

            float y = 100f;
            float w5 = (PageW - 4f * VrUi.Gap) / 5f;
            Btn(p, 0, y, w5, VrUi.ButtonHeight, "restart", () => { if (pb != null) pb.Restart(); });
            Btn(p, w5 + VrUi.Gap, y, w5, VrUi.ButtonHeight, "step_back", () => { if (pb != null) pb.Step(-1); });
            VrButton pause = Btn(p, 2f * (w5 + VrUi.Gap), y, w5, VrUi.ButtonHeight, null, () => { if (pb != null) pb.TogglePause(); });
            Name("pause", pause);
            firstControl[Page.Time] = pause.gameObject;
            Btn(p, 3f * (w5 + VrUi.Gap), y, w5, VrUi.ButtonHeight, "step_fwd", () => { if (pb != null) pb.Step(1); });
            VrButton live = Btn(p, 4f * (w5 + VrUi.Gap), y, w5, VrUi.ButtonHeight, null, () => { if (pb != null) pb.GoLive(); });
            Name("go_live", live);

            y += VrUi.ButtonHeight + VrUi.Gap;
            Btn(p, 0, y, w5, VrUi.ButtonHeight, "slower", () => { if (pb != null) pb.ChangeSpeed(-1); });
            TextMeshProUGUI speed = Txt(p, w5 + VrUi.Gap, y, w5, VrUi.ButtonHeight, null, VrUi.BodyText, VrUi.TextColor, TextAlignmentOptions.Center);
            Btn(p, 2f * (w5 + VrUi.Gap), y, w5, VrUi.ButtonHeight, "faster", () => { if (pb != null) pb.ChangeSpeed(1); });
            Btn(p, 3f * (w5 + VrUi.Gap), y, w5, VrUi.ButtonHeight, "skip_back", () => Skip(-60.0));
            Btn(p, 4f * (w5 + VrUi.Gap), y, w5, VrUi.ButtonHeight, "skip_fwd", () => Skip(60.0));

            y += VrUi.ButtonHeight + VrUi.Gap + 4f;
            Txt(p, 0, y, PageW, 40f, "timeline", VrUi.SmallText, VrUi.DimTextColor);
            y += 40f;
            timeline = VrUi.Slider(p, 0, y, PageW, 84f, v => { if (!settingSlider && pb != null) pb.Seek01(v); });

            y += 84f + VrUi.Gap;
            float w3 = (PageW - 2f * VrUi.Gap) / 3f;
            Btn(p, 0, y, w3, VrUi.ButtonHeight, "recordings", () => Show(Page.Recordings));
            TextMeshProUGUI rec = Txt(p, w3 + VrUi.Gap, y, PageW - w3 - VrUi.Gap, VrUi.ButtonHeight, null, VrUi.SmallText, VrUi.DimTextColor);

            refreshers.Add(() =>
            {
                if (page != Page.Time || pb == null) return;
                bool file = pb.IsFileReplay;
                string s = file ? Loc.T("file_replay") : pb.AtLive ? Loc.T("live_now") : Loc.T("reviewing");
                if (pb.IsPaused) s += "   -   " + Loc.T("paused");
                state.text = s;
                state.color = pb.AtLive ? VrUi.GoodTextColor : pb.IsPaused ? VrUi.WarnTextColor : VrUi.TextColor;

                StateFrame f = ui.viz.CurrentFrame;
                when.text = f != null
                    ? Loc.T("time_at", f.SimTimeUtc.ToString("HH:mm:ss", CultureInfo.InvariantCulture), VrUi.Clock(TimeSpan.FromSeconds(f.MetS)))
                    : Loc.T("st_no_data");

                pause.Label = pb.IsPaused ? Loc.T("play") : Loc.T("pause");
                pause.SetActive(pb.IsPaused);
                live.Label = pb.AtLive ? Loc.T("live") : Loc.T("go_live");
                live.SetActive(pb.AtLive);
                live.SetDisabled(file);
                speed.text = Loc.T("speed", pb.Speed);

                settingSlider = true;                 // showing the position must not count as the user dragging
                timeline.SetValueWithoutNotify(pb.Position01);
                settingSlider = false;

                rec.text = ui.recorder != null && (ui.viz.Source is TcpFrameSource || ui.viz.Source is WsFrameSource) && ui.recorder.FramesWritten > 0
                    ? Loc.T("recording_to") + "\n" + Path.GetFileName(ui.recorder.CurrentFile)
                    : "";
            });
        }

        /// <summary>Skip by simulator seconds: converted to recorded points using the spacing of the data.</summary>
        void Skip(double seconds)
        {
            PlaybackController pb = ui.playback;
            if (pb == null) return;
            pb.Step(pb.PointsForSeconds(seconds));
        }

        // ------------------------------------------------------------------ Show

        void BuildShow(RectTransform p)
        {
            float w = (PageW - VrUi.Gap) / 2f, h = 70f, gap = 8f;
            var items = new List<(string key, Func<bool> get, Action<bool> set)>
            {
                ("show_body_axes",  () => ui.ShowBodyAxes,    v => ui.ShowBodyAxes = v),
                ("show_earth_axes", () => ui.ShowEarthAxes,   v => ui.ShowEarthAxes = v),
                ("show_earth_vec",  () => ui.ShowEarthVector, v => ui.ShowEarthVector = v),
                ("show_sun_vec",    () => ui.ShowSunVector,   v => ui.ShowSunVector = v),
                ("show_labels",     () => ui.ShowLabels,      v => ui.ShowLabels = v),
                ("show_orbit",      () => ui.ShowOrbit,       v => ui.SetShowOrbit(v)),
                ("show_status",     () => ui.ShowStatus,      v => ui.SetShowStatus(v)),
                ("show_plot",       () => ui.ShowPlot,        v => ui.SetShowPlot(v)),
                ("show_stars",      () => ui.ShowStars,       v => ui.SetShowStars(v)),
                ("show_track",      () => ui.ShowGroundTrack, v => ui.SetShowGroundTrack(v)),
                ("show_mission",    () => ui.ShowMissionData, v => ui.SetShowMissionData(v)),
            };
            var buttons = new VrButton[items.Count];
            for (int i = 0; i < items.Count; i++)
            {
                var item = items[i];
                buttons[i] = Btn(p, (i % 2) * (w + VrUi.Gap), (i / 2) * (h + gap), w, h, null, () => item.set(!item.get()), VrUi.SmallText);
                Name(item.key, buttons[i]);
            }
            firstControl[Page.Show] = buttons[0].gameObject;

            float y = 6f * (h + gap) + 6f;
            Btn(p, 0, y, w, VrUi.ButtonHeight, "hide_all", () => ui.SetAllExtras(false));
            Btn(p, w + VrUi.Gap, y, w, VrUi.ButtonHeight, "show_all", () => ui.SetAllExtras(true));

            refreshers.Add(() =>
            {
                if (page != Page.Show) return;
                for (int i = 0; i < items.Count; i++)
                {
                    bool on = items[i].get();
                    buttons[i].Label = Loc.T(items[i].key) + ":  " + Loc.T(on ? "on" : "off");
                    buttons[i].SetActive(on);
                }
            });
        }

        // ------------------------------------------------------------------ Info

        void BuildTrackPage(RectTransform p)
        {
            Txt(p, 0, 0, PageW, PageH - 2f * (VrUi.ButtonHeight + VrUi.Gap), "track_above", VrUi.BodyText, VrUi.TextColor, TextAlignmentOptions.TopLeft);
            // the picture on / off (27 Nov 2026): a user preference, saved, so nobody has to edit eosat1_settings.json
            VrButton pic = Btn(p, 0, PageH - 2f * VrUi.ButtonHeight - VrUi.Gap, PageW, VrUi.ButtonHeight, null, () =>
            {
                AppSettings st = AppSettings.Current;
                st.groundTrackSnapshot = !st.groundTrackSnapshot;
                st.Save();
                if (ui.GroundTrack != null) ui.GroundTrack.Refresh();
                if (ui.viz != null) ui.viz.LogNote("ground track picture " + (st.groundTrackSnapshot ? "on" : "off") + " (menu)");
                RefreshNow();
            }, VrUi.SmallText);
            VrButton back = Btn(p, 0, PageH - VrUi.ButtonHeight, 240f, VrUi.ButtonHeight, "back", () => Show(Page.Info));
            Name("track_back", back);
            firstControl[Page.Track] = back.gameObject;
            refreshers.Add(() =>
            {
                bool on = AppSettings.Current.groundTrackSnapshot;
                pic.Label = Loc.T("track_pic_btn", Loc.T(on ? "on" : "off"));
                pic.SetActive(on);
            });
        }

        VrButton homeReturn;

        /// <summary>The "Return to home" button (Info page), for the tutorial and the tests.</summary>
        public VrButton HomeReturnButton { get { return homeReturn; } }

        /// <summary>After "Stay": the highlight goes back to the Return to home button (or the page's first control).</summary>
        public void FocusFirst()
        {
            EventSystem es = EventSystem.current;
            if (es == null || !IsOpen) return;
            GameObject first;
            if (page == Page.Info && homeReturn != null) es.SetSelectedGameObject(homeReturn.gameObject);
            else if (firstControl.TryGetValue(page, out first) && first != null) es.SetSelectedGameObject(first);
        }

        // ------------------------------------------------------------------ Sound (Info > Sound, 27 Nov 2026)

        void BuildSound(RectTransform p)
        {
            float y = 0f;
            VrButton all = Btn(p, 0, y, PageW, VrUi.ButtonHeight, null, () => AudioManager.SetSoundOn(!AppSettings.Current.soundOn));
            firstControl[Page.Sound] = all.gameObject;
            y += VrUi.ButtonHeight + VrUi.Gap;
            VrButton amb = Btn(p, 0, y, PageW, VrUi.ButtonHeight, null, () => AudioManager.SetAmbienceOn(!AppSettings.Current.ambienceOn));
            y += VrUi.ButtonHeight + VrUi.Gap;
            float w3 = (PageW - 2f * VrUi.Gap) / 3f;
            VrButton down = Btn(p, 0, y, w3, VrUi.ButtonHeight, "snd_down", () => AudioManager.SetVolume(AppSettings.Current.soundVolume - 0.1f));
            TextMeshProUGUI vol = Txt(p, w3 + VrUi.Gap, y, w3, VrUi.ButtonHeight, null, VrUi.BodyText, VrUi.TextColor, TextAlignmentOptions.Center);
            VrButton up = Btn(p, 2f * (w3 + VrUi.Gap), y, w3, VrUi.ButtonHeight, "snd_up", () => AudioManager.SetVolume(AppSettings.Current.soundVolume + 0.1f));
            y += VrUi.ButtonHeight + VrUi.Gap;
            Txt(p, 0, y, PageW, PageH - y - VrUi.ButtonHeight - VrUi.Gap, "snd_note", VrUi.SmallText, VrUi.DimTextColor, TextAlignmentOptions.TopLeft);
            Btn(p, 0, PageH - VrUi.ButtonHeight, 240f, VrUi.ButtonHeight, "back", () => Show(Page.Info));
            Name("snd_all", all);
            Name("snd_amb", amb);
            refreshers.Add(() =>
            {
                if (page != Page.Sound) return;
                AppSettings st = AppSettings.Current;
                all.Label = Loc.T("snd_on", Loc.T(st.soundOn ? "on" : "off"));
                all.SetActive(st.soundOn);
                amb.Label = Loc.T("snd_amb", Loc.T(st.ambienceOn ? "on" : "off"));
                amb.SetActive(st.ambienceOn && st.soundOn);
                amb.SetDisabled(!st.soundOn);
                vol.text = Loc.T("snd_vol", st.soundVolume * 100f);
                down.SetDisabled(!st.soundOn || st.soundVolume <= 0.001f);
                up.SetDisabled(!st.soundOn || st.soundVolume >= 0.999f);
            });
        }

        void BuildInfo(RectTransform p)
        {
            // 25 Nov 2026: no "Language" label (the two buttons say it), no axis-names button, a way back to the
            // start page, and the ground track opens the large panel instead of the PC browser
            float w3 = (PageW - 2f * VrUi.Gap) / 3f;
            VrButton en = VrUi.Button(p, 0, 0, w3, VrUi.ButtonHeight, "English", () => { Loc.SetFrench(false); RefreshNow(); });
            VrButton fr = VrUi.Button(p, w3 + VrUi.Gap, 0, w3, VrUi.ButtonHeight, "Français", () => { Loc.SetFrench(true); RefreshNow(); });
            Name("lang_en", en);
            Name("lang_fr", fr);
            homeReturn = Btn(p, 2f * (w3 + VrUi.Gap), 0, w3, VrUi.ButtonHeight, "home_return", () => ui.AskReturnHome(), VrUi.SmallText);
            firstControl[Page.Info] = en.gameObject;

            float y = VrUi.ButtonHeight + VrUi.Gap;
            Btn(p, 0, y, w3, VrUi.ButtonHeight, "help", () => Show(Page.Help));
            Btn(p, w3 + VrUi.Gap, y, w3, VrUi.ButtonHeight, "data_link", () => Show(Page.DataLink));
            Btn(p, 2f * (w3 + VrUi.Gap), y, w3, VrUi.ButtonHeight, "track_open", () => Show(Page.Track), VrUi.SmallText);   // "Map Fullscreen"

            // graphics preset for weaker laptops (task D): High -> Medium -> Low -> High, saved
            y += VrUi.ButtonHeight + VrUi.Gap;
            VrButton quality = Btn(p, 0, y, w3, VrUi.ButtonHeight, null, () =>
            {
                if (QualityManager.Instance != null) QualityManager.Instance.Cycle();
            }, VrUi.SmallText);
            VrButton requests = Btn(p, w3 + VrUi.Gap, y, w3, VrUi.ButtonHeight, "requests", () => { if (ui.viz.Requests != null) Show(Page.Requests); });
            // the optional channels (client, 18 Nov 2026)
            // (30 Nov 2026) under Map Fullscreen: swap the ground track between the client's page and our own map
            // (both panels); the FD switch moved down one row
            VrButton swap = Btn(p, 2f * (w3 + VrUi.Gap), y, w3, VrUi.ButtonHeight, null, () => { if (ui.GroundTrack != null) ui.GroundTrack.SwapView(); if (page == Page.Track) RefreshTrackPanel(); }, VrUi.SmallText);
            Name("track_swap", swap);
            Name("quality", quality);
            y += VrUi.ButtonHeight + VrUi.Gap;
            VrButton power = Btn(p, 0, y, w3, VrUi.ButtonHeight, null, () => ui.viz.PowerOn = !ui.viz.PowerOn, VrUi.SmallText);
            Name("power", power);
            Btn(p, w3 + VrUi.Gap, y, w3, VrUi.ButtonHeight, "snd_btn", () => Show(Page.Sound), VrUi.SmallText);
            VrButton fd = Btn(p, 2f * (w3 + VrUi.Gap), y, w3, VrUi.ButtonHeight, null, () => ui.viz.RequestsOn = !ui.viz.RequestsOn, VrUi.SmallText);
            Name("fd", fd);

            y += VrUi.ButtonHeight + VrUi.Gap + 6f;
            TextMeshProUGUI info = Txt(p, 0, y, PageW, PageH - y, null, VrUi.SmallText, VrUi.DimTextColor, TextAlignmentOptions.TopLeft);
            AutoSize(info, 20f, VrUi.SmallText);

            refreshers.Add(() =>
            {
                if (page != Page.Info) return;
                en.SetActive(!Loc.French);
                fr.SetActive(Loc.French);
                QualityManager qm = QualityManager.Instance;
                quality.Label = qm == null ? Loc.T("quality_btn", "-")
                    : Loc.T("quality_btn", Loc.T("quality_" + QualityManager.Name(qm.Current))) + (qm.Auto ? " " + Loc.T("quality_auto") : "");
                quality.SetActive(qm != null && qm.Current != QualityManager.Preset.High);
                requests.SetDisabled(ui.viz.Requests == null);
                fd.Label = Loc.T("fd_present") + ":  " + Loc.T(ui.viz.RequestsOn ? "on" : "off");
                swap.Label = ui.GroundTrack != null ? Loc.T("track_swap", ui.GroundTrack.SwapLabel) : "-";
                swap.SetDisabled(ui.GroundTrack == null || !GroundTrackPanel.PageAvailable);   // no client page on the Quest standalone app
                fd.SetActive(ui.viz.RequestsOn);
                power.Label = Loc.T("power_channel") + ":  " + Loc.T(ui.viz.PowerOn ? "on" : "off");
                power.SetActive(ui.viz.PowerOn);

                var sb = new System.Text.StringBuilder(300);
                IFrameSource src = ui.viz.Source;
                if (src != null)
                    sb.AppendLine(Loc.T("dl_now", src.Description) + "  -  " + Loc.T(src.Connected ? "dl_connected" : "dl_not_connected"));
                if (ui.viz.FrameLooksFlipped) sb.AppendLine(Loc.T("frame_flipped"));
                sb.AppendLine(NetworkLine());
                if (AppInfo.LogFolderIsFallback) sb.AppendLine(Loc.T("logs_fallback", AppInfo.LogFolder));
                if (ui.GroundTrack != null && ui.GroundTrack.LastMessage.Length > 0) sb.AppendLine(ui.GroundTrack.LastMessage);
                XrSession xr = XrSession.Instance;
                if (xr != null) sb.AppendLine(xr.CurrentMode + ": " + xr.ModeNote);
                string controllers = VrInput.ControllerSummary();
                if (XrSession.HeadsetLike) sb.AppendLine(controllers.Length > 0 ? Loc.T("controllers", controllers) : Loc.T("controllers_none"));
                info.text = sb.ToString();
            });
        }

        void BuildHelp(RectTransform p)
        {
            // the controls themselves are the picture on the large panel above the menu (BuildControlsPanel)
            // (the large ground track page, BuildTrackPage, works the same way)
            Txt(p, 0, 0, PageW, PageH - VrUi.ButtonHeight - VrUi.Gap, "help_above", VrUi.BodyText, VrUi.TextColor, TextAlignmentOptions.TopLeft);
            VrButton back = Btn(p, 0, PageH - VrUi.ButtonHeight, 240f, VrUi.ButtonHeight, "back", () => Show(Page.Info));
            Name("help_back", back);
            firstControl[Page.Help] = back.gameObject;
        }

        // ------------------------------------------------------------------ Recordings

        readonly VrButton[] recordingButtons = new VrButton[4];
        readonly string[] recordingPaths = new string[4];
        TextMeshProUGUI recordingsNote;

        void BuildRecordings(RectTransform p)
        {
            recordingsNote = Txt(p, 0, 0, PageW, 60f, null, VrUi.SmallText, VrUi.DimTextColor);
            for (int i = 0; i < recordingButtons.Length; i++)
            {
                int index = i;
                recordingButtons[i] = Btn(p, 0, 60f + i * (VrUi.ButtonHeight + 10f), PageW, VrUi.ButtonHeight, null, () =>
                {
                    if (recordingPaths[index] != null && ui.playback != null && ui.playback.OpenRecording(recordingPaths[index])) Show(Page.Time);
                });
            }
            float y = PageH - VrUi.ButtonHeight;
            VrButton back = Btn(p, 0, y, 240f, VrUi.ButtonHeight, "back", () => Show(Page.Time));
            Btn(p, 240f + VrUi.Gap, y, PageW - 240f - VrUi.Gap, VrUi.ButtonHeight, "back_to_source", () =>
            {
                if (ui.playback != null) ui.playback.BackToConfiguredSource();
                Show(Page.Time);
            });
            firstControl[Page.Recordings] = back.gameObject;
        }

        void FillRecordings()
        {
            List<string> files = SessionRecorder.ListRecordings();
            recordingsNote.text = files.Count == 0 ? Loc.T("no_recordings") : Loc.T("recordings");
            for (int i = 0; i < recordingButtons.Length; i++)
            {
                bool has = i < files.Count;
                recordingPaths[i] = has ? files[i] : null;
                recordingButtons[i].gameObject.SetActive(has);
                if (has) recordingButtons[i].Label = Path.GetFileNameWithoutExtension(files[i]);
            }
        }

        // ------------------------------------------------------------------ Data link (G9; cloud WebSocket for Design Day)

        string editHost = "", editPort = "";
        bool editingPort;
        VizController.SourceKind wantKind;
        string linkMessage = "";

        void BuildDataLink(RectTransform p)
        {
            VizController viz = ui.viz;
            editHost = viz.host;
            editPort = viz.port.ToString(CultureInfo.InvariantCulture);
            wantKind = viz.sourceKind;

            float leftW = 520f;
            float third = (leftW - 2f * VrUi.Gap) / 3f;
            // Cloud = the WebSocket addresses in the settings (wss://ops.c2o.live/vr on Design Day): nothing to type
            VrButton cloud = Btn(p, 0, 0, third, 88f, "dl_cloud", () => wantKind = VizController.SourceKind.WebSocket, VrUi.SmallText);
            VrButton live = Btn(p, third + VrUi.Gap, 0, third, 88f, "dl_live", () => wantKind = VizController.SourceKind.TcpSocket, VrUi.SmallText);
            VrButton sample = Btn(p, 2f * (third + VrUi.Gap), 0, third, 88f, "dl_sample", () => wantKind = VizController.SourceKind.CsvFile, VrUi.SmallText);
            firstControl[Page.DataLink] = cloud.gameObject;

            VrButton host = Btn(p, 0, 98f, leftW, 80f, null, () => editingPort = false);
            VrButton port = Btn(p, 0, 188f, leftW, 80f, null, () => editingPort = true);
            // (no body-frame switch since 29 Nov 2026: the live stream is always smo-vr/1, +Z nadir, ICD issue 2 section 6)
            Btn(p, 0, 278f, leftW, 88f, "dl_connect", Connect);
            TextMeshProUGUI msg = Txt(p, 0, 372f, leftW, PageH - 372f - VrUi.ButtonHeight - 4f, null, 26f, VrUi.DimTextColor, TextAlignmentOptions.TopLeft);
            AutoSize(msg, 20f, 26f);
            VrButton linkBack = Btn(p, 0, PageH - VrUi.ButtonHeight, 240f, VrUi.ButtonHeight, "back", () => Show(Page.Info));
            Name("link_back", linkBack);

            // number pad: big keys, no keyboard needed in the headset (TCP address and port only)
            float kx = leftW + 30f, kw = (PageW - kx - 2f * 10f) / 3f, kh = 100f;
            string[] keys = { "1", "2", "3", "4", "5", "6", "7", "8", "9", ".", "0" };
            var keyButtons = new List<VrButton>();
            for (int i = 0; i < keys.Length; i++)
            {
                string k = keys[i];
                keyButtons.Add(VrUi.Button(p, kx + (i % 3) * (kw + 10f), (i / 3) * (kh + 10f), kw, kh, k, () => { Type(k); RefreshNow(); }, VrUi.TitleText));
            }
            keyButtons.Add(Btn(p, kx + 2f * (kw + 10f), 3f * (kh + 10f), kw, kh, "dl_delete", () => Type(null), VrUi.SmallText));
            keyButtons.Add(Btn(p, kx, 4f * (kh + 10f), PageW - kx, 88f, "dl_clear", () => { if (editingPort) editPort = ""; else editHost = ""; }));

            refreshers.Add(() =>
            {
                if (page != Page.DataLink) return;
                bool tcp = wantKind == VizController.SourceKind.TcpSocket;
                bool ws = wantKind == VizController.SourceKind.WebSocket;
                cloud.SetActive(ws);
                live.SetActive(tcp);
                sample.SetActive(wantKind == VizController.SourceKind.CsvFile);
                AppSettings st = AppSettings.Current;
                if (ws)
                {
                    host.Label = Loc.T("dl_url") + ":  " + st.url;
                    port.Label = Loc.T("dl_url_note");
                }
                else
                {
                    host.Label = Loc.T("dl_host") + ":  " + editHost + (tcp && !editingPort ? " _" : "");
                    port.Label = Loc.T("dl_port") + ":  " + editPort + (tcp && editingPort ? " _" : "");
                }
                host.SetActive(tcp && !editingPort);
                port.SetActive(tcp && editingPort);
                host.SetDisabled(!tcp);
                port.SetDisabled(!tcp);
                foreach (VrButton k in keyButtons) k.SetDisabled(!tcp);
                IFrameSource src = viz.Source;
                string now = src != null ? Loc.T("dl_now", src.Description) + "\n" + Loc.T(src.Connected ? "dl_connected" : "dl_not_connected") : "";
                if (src != null && !src.Connected && !string.IsNullOrEmpty(src.LastError)) now += " (" + src.LastError + ")";
                msg.text = now + (linkMessage.Length > 0 ? "\n" + linkMessage : "") + "\n" + NetworkLine();
            });
        }

        // ------------------------------------------------------------------ Requests (ICD issue 2, channel 3)

        string armedRequest;          // picked, waiting for Confirm (DC40: never sent on a single press)
        float armedAt;
        string requestMessage = "";
        const float ConfirmWindowSeconds = 10f;

        void BuildRequests(RectTransform p)
        {
            Txt(p, 0, 0, PageW, 76f, "rq_title", VrUi.SmallText, VrUi.DimTextColor, TextAlignmentOptions.TopLeft);

            float w4 = (PageW - 3f * VrUi.Gap) / 4f, y = 84f;
            var pick = new VrButton[RequestClient.Names.Length];
            for (int i = 0; i < pick.Length; i++)
            {
                string name = RequestClient.Names[i];   // the ICD names, sent unchanged; the label follows the axis names shown
                pick[i] = Btn(p, i * (w4 + VrUi.Gap), y, w4, VrUi.ButtonHeight, null, () =>
                {
                    armedRequest = name;
                    armedAt = Time.unscaledTime;
                    requestMessage = "";
                });
            }
            firstControl[Page.Requests] = pick[0].gameObject;

            y += VrUi.ButtonHeight + VrUi.Gap;
            float cw = PageW - 240f - VrUi.Gap;
            VrButton confirm = Btn(p, 0, y, cw, VrUi.ButtonHeight, null, ConfirmRequest);
            Btn(p, cw + VrUi.Gap, y, 240f, VrUi.ButtonHeight, "rq_cancel", () => { armedRequest = null; requestMessage = ""; });

            y += VrUi.ButtonHeight + VrUi.Gap;
            float listH = PageH - y - VrUi.ButtonHeight - VrUi.Gap;
            TextMeshProUGUI list = Txt(p, 0, y, PageW, listH, null, 26f, VrUi.TextColor, TextAlignmentOptions.TopLeft);
            AutoSize(list, 20f, 26f);
            Btn(p, 0, PageH - VrUi.ButtonHeight, 240f, VrUi.ButtonHeight, "back", () => { armedRequest = null; Show(Page.Info); });
            // withdraw our newest PENDING request, and ask the server for the state of ours (ICD 7a; the stub rejects both)
            VrButton withdraw = Btn(p, 240f + VrUi.Gap, PageH - VrUi.ButtonHeight, 360f, VrUi.ButtonHeight, "rq_withdraw", WithdrawNewest);
            VrButton refresh = Btn(p, 600f + 2f * VrUi.Gap, PageH - VrUi.ButtonHeight, PageW - 600f - 2f * VrUi.Gap, VrUi.ButtonHeight, "rq_list", () =>
            {
                RequestClient r = ui.viz.Requests;
                requestMessage = r != null && r.RequestList() ? Loc.T("rq_list_sent") : Loc.T("rq_not_connected");
            });

            refreshers.Add(() =>
            {
                if (page != Page.Requests) return;
                RequestClient rc = ui.viz.Requests;
                if (armedRequest != null && Time.unscaledTime - armedAt > ConfirmWindowSeconds) armedRequest = null;
                for (int i = 0; i < pick.Length; i++)
                {
                    pick[i].Label = RequestLabel(RequestClient.Names[i]);
                    pick[i].SetActive(armedRequest == RequestClient.Names[i]);
                    pick[i].SetDisabled(rc == null || !rc.Connected);
                }
                confirm.Label = armedRequest != null ? Loc.T("rq_confirm", RequestLabel(armedRequest)) : Loc.T("rq_pick");
                confirm.SetDisabled(armedRequest == null || rc == null || !rc.Connected);
                withdraw.SetDisabled(rc == null || NewestPending(rc) == null);
                refresh.SetDisabled(rc == null || !rc.Connected);

                var sb = new System.Text.StringBuilder(400);
                if (rc == null) sb.AppendLine(Loc.T("rq_off"));
                else
                {
                    sb.Append(Loc.T("dl_now", rc.Description) + "  -  " + Loc.T(rc.Connected ? "dl_connected" : "dl_not_connected"));
                    if (!rc.Connected && rc.LastError.Length > 0) sb.Append(" (" + rc.LastError + ")");
                    sb.AppendLine();
                    sb.AppendLine(Loc.T("rq_fd_note"));
                    if (armedRequest != null)
                        sb.AppendLine(Loc.T("rq_armed", RequestLabel(armedRequest)));
                    if (requestMessage.Length > 0) sb.AppendLine(requestMessage);
                    List<RequestClient.Entry> entries = rc.Snapshot();
                    if (entries.Count == 0) sb.AppendLine(Loc.T("rq_none"));
                    double now = Clock.Now();
                    for (int i = Math.Max(0, entries.Count - 3); i < entries.Count; i++)
                    {
                        RequestClient.Entry e = entries[i];
                        sb.Append(e.Id.Length > 0 ? e.Id : "--").Append("  ").Append(RequestLabel(e.Request)).Append("  ").Append(e.State);
                        if (e.IsOpen)
                        {
                            double age = now - e.CreatedAt;
                            sb.Append("  ").Append(Loc.T("rq_age", (int)(age / 60), (int)(age % 60),
                                (int)Math.Max(0, (RequestClient.ExpiresAfterSeconds - age) / 60)));
                        }
                        if (e.WithdrawAsked) sb.Append("  (").Append(Loc.T("rq_withdrawing")).Append(")");
                        if (e.TcSeq >= 0) sb.Append("  (tc_seq ").Append(e.TcSeq.ToString(CultureInfo.InvariantCulture)).Append(")");
                        if (e.Duplicate) sb.Append("  (duplicate)");
                        if (e.Note.Length > 0) sb.Append("  - ").Append(e.Note);
                        sb.AppendLine();
                    }
                    sb.Append(Loc.T("rq_sent_note"));
                }
                list.text = sb.ToString();
            });
        }

        /// <summary>The label of a request in the axis names shown: the wings follow AxisConvention (wing_py is -Y in the
        /// client's frame); the name sent on the wire never changes.</summary>
        static string RequestLabel(string name)
        {
            if (name == "deploy_wing_py") return Loc.T("rq_wing", AxisConvention.WingLabel(true));
            if (name == "deploy_wing_my") return Loc.T("rq_wing", AxisConvention.WingLabel(false));
            return Loc.T(name);
        }

        static RequestClient.Entry NewestPending(RequestClient rc)
        {
            List<RequestClient.Entry> all = rc.Snapshot();
            for (int i = all.Count - 1; i >= 0; i--)
                if (all[i].State == "PENDING" && all[i].Id.Length > 0 && !all[i].WithdrawAsked) return all[i];
            return null;
        }

        void WithdrawNewest()
        {
            RequestClient rc = ui.viz.Requests;
            RequestClient.Entry e = rc != null ? NewestPending(rc) : null;
            if (e == null) { requestMessage = Loc.T("rq_wd_not_pending"); return; }
            string why = rc.TryWithdraw(e.Id);
            requestMessage = why == null ? Loc.T("rq_wd_sent", e.Id) : Loc.T(why);
            ui.viz.LogNote("withdraw " + e.Id + ": " + (why == null ? "sent" : "not sent (" + why + ")"));
        }

        void ConfirmRequest()
        {
            RequestClient rc = ui.viz.Requests;
            if (rc == null || armedRequest == null || Time.unscaledTime - armedAt > ConfirmWindowSeconds)
            {
                ui.viz.LogNote("request: Confirm pressed with nothing picked (or more than 10 s after picking)");
                armedRequest = null;
                requestMessage = Loc.T("rq_pick");
                return;
            }
            if (ui.viz.Health.Level != HealthLevel.Ok)            // DC40: nothing is sent while the data warning shows
            {
                ui.viz.LogNote("request " + armedRequest + ": not sent (data warning showing)");
                requestMessage = Loc.T("rq_blocked_warn");
                armedRequest = null;
                return;
            }
            string why = rc.TrySend(armedRequest, "from the EOSAT-1 VR headset");
            requestMessage = why == null ? Loc.T("rq_sent_ok") : Loc.T(why);
            ui.viz.LogNote("request " + armedRequest + ": " + (why == null ? "sent on " + rc.Description : "not sent (" + why + ")"));
            armedRequest = null;
        }

        void Connect()
        {
            VizController viz = ui.viz;
            AppSettings st = AppSettings.Current;
            if (wantKind == VizController.SourceKind.TcpSocket)
            {
                int port;
                System.Net.IPAddress ip;
                bool ok = int.TryParse(editPort, NumberStyles.None, CultureInfo.InvariantCulture, out port) && port > 0 && port < 65536
                    && editHost.Split('.').Length == 4 && System.Net.IPAddress.TryParse(editHost, out ip);
                if (!ok) { linkMessage = Loc.T("dl_bad"); return; }
                viz.sourceKind = VizController.SourceKind.TcpSocket;
                viz.host = editHost;
                viz.port = port;
                st.source = "tcp";
                st.host = editHost;
                st.port = port;
            }
            else if (wantKind == VizController.SourceKind.WebSocket)
            {
                // the addresses come from the settings file (cloud by default): too long to type in the headset
                if (!AppSettings.IsWsUrl(st.url)) { linkMessage = Loc.T("dl_bad"); return; }
                viz.sourceKind = VizController.SourceKind.WebSocket;
                viz.wsUrl = st.url.Trim();
                st.source = "ws";
            }
            else
            {
                viz.sourceKind = VizController.SourceKind.CsvFile;
                st.source = "csv";
            }
            IFrameSource src = viz.MakeConfiguredSource();
            if (src == null) { linkMessage = Loc.T("dl_bad"); return; }
            viz.UseSource(src);
            linkMessage = st.Save() ? Loc.T("dl_saved") : "";
        }

        void Type(string key)
        {
            if (wantKind != VizController.SourceKind.TcpSocket) return;
            linkMessage = "";
            string s = editingPort ? editPort : editHost;
            if (key == null) { if (s.Length > 0) s = s.Substring(0, s.Length - 1); }
            else if (editingPort) { if (key != "." && s.Length < 5) s += key; }
            else if (s.Length < 15) s += key;
            if (editingPort) editPort = s; else editHost = s;
        }

        // ------------------------------------------------------------------ every frame

        void RefreshNow()
        {
            nextRefresh = 0f;
        }

        void LateUpdate()
        {
            if (!IsOpen) return;

            // texts and colours that follow the app's state: 10 times a second is plenty
            if (Time.unscaledTime >= nextRefresh)
            {
                nextRefresh = Time.unscaledTime + 0.1f;
                foreach (Action a in refreshers) a();
            }

            if (page == Page.Track && Time.unscaledTime >= nextTrackRefresh) { nextTrackRefresh = Time.unscaledTime + 0.5f; RefreshTrackPanel(); }

            // the highlight frame follows the control selected with the stick
            EventSystem es = EventSystem.current;
            GameObject sel = es != null ? es.currentSelectedGameObject : null;
            bool mine = sel != null && sel.activeInHierarchy && sel.transform.IsChildOf(canvas.transform);
            focusFrame.gameObject.SetActive(mine);
            if (mine)
            {
                var rt = (RectTransform)sel.transform;
                if (focusFrame.parent != rt) focusFrame.SetParent(rt, false);
                focusFrame.anchorMin = Vector2.zero;
                focusFrame.anchorMax = Vector2.one;
                focusFrame.offsetMin = new Vector2(-7f, -7f);
                focusFrame.offsetMax = new Vector2(7f, 7f);
                focusFrame.SetAsLastSibling();
            }
            else if (focusFrame.parent != canvas.transform)
            {
                focusFrame.SetParent(canvas.transform, false);
            }
        }
    }
}
