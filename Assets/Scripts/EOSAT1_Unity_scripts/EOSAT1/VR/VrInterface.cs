using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace EOSAT1
{
    /// <summary>
    /// The VR interface: it builds the panels, places them around the user, and maps the controller buttons.
    /// It does not own any feature. Every button calls the same methods as the desktop keys do
    /// (CameraRig, PlaybackController, BodyAxes ...), so there is one behaviour and two ways to reach it.
    ///
    /// The client found pointing at small targets hard and asked for buttons, so:
    ///   - the things used all the time are on the controller buttons themselves (see VrInput and the help page);
    ///   - the menu has few, large controls, and a thumbstick moves a highlight between them (A selects), so
    ///     nothing has to be pointed at. Pointing with the right controller and pulling the trigger works too.
    ///   - "Show" lets the user switch off everything they do not need.
    ///
    /// Layout (headset): the panels sit on a frame fixed to the user's floor, lined up with the view:
    /// the menu low in front like a lectern, status on the left, the spacecraft straight ahead, and on the right
    /// one "mission data" column (Design Day, 22 Nov 2026): the 2D orbit view on top (based on Anna-Maria Jebran's
    /// 2D view), the spin-rate plot in the middle, the ground track (browser button + optional snapshot) below.
    /// They never follow the head, so there is no swimming text.
    /// On the desktop the same panels are shown in front of the camera; the menu is closed until Tab is pressed and
    /// the mission data column opens with the "Mission data (2D view)" button.
    /// </summary>
    public class VrInterface : MonoBehaviour
    {
        [Header("Wiring (found automatically when empty)")]
        public VizController viz;
        public CameraRig cameraRig;
        public PlaybackController playback;
        public BodyAxes bodyAxes;
        public EarthAxes earthAxes;
        public ReferenceVectors referenceVectors;
        public OrbitPath orbitPath;
        public PerfRecorder perf;
        public SessionRecorder recorder;

        [Header("Controller steps")]
        [Tooltip("One push of the left stick moves the viewer this far round the spacecraft (degrees).")]
        public float orbitStepDeg = 30f;
        public float orbitStepUpDeg = 20f;
        [Tooltip("Left stick up / down: metres per second towards / away from the spacecraft at full push (a small push goes slower).")]
        public float zoomSpeed = 1.0f;
        [Tooltip("Holding the left stick keeps stepping round the spacecraft: first repeat after this many seconds...")]
        public float orbitRepeatDelay = 0.45f;
        [Tooltip("...then one step every this many seconds while the stick is held.")]
        public float orbitRepeatRate = 0.35f;
        float nextOrbitRepeat;

        [Header("Menu buttons")]
        [Tooltip("Extra pointable \"Menu\" buttons (under the status panel and on the left wrist), for controllers without a menu button or for hand tracking. Off: the menu opens and closes with Y / the menu button / pressing the left stick only.")]
        public bool pointableMenuButtons = false;

        readonly VrLaser laser = new VrLaser();
        readonly List<Canvas> laserTargets = new List<Canvas>();
        /// <summary>The control the laser is on now (for tests).</summary>
        public Selectable LaserHovered { get { return laser.Hovered; } }

        [Header("Free move")]
        [Tooltip("Off: the left stick moves round the spacecraft in steps, each through a short blink (most comfortable). On: it glides smoothly while held, like dragging with the mouse. Also switchable in the VR menu (Views page).")]
        public bool smoothOrbit = false;
        [Tooltip("Smooth free move: turning speed round the spacecraft at full stick (degrees per second).")]
        public float smoothYawDegPerSec = 45f;
        public float smoothPitchDegPerSec = 30f;

        /// <summary>Smooth or stepped free move (the menu's toggle).</summary>
        public bool SmoothOrbit
        {
            get { return smoothOrbit; }
            set
            {
                if (smoothOrbit == value) return;
                smoothOrbit = value;
                if (viz != null) viz.LogNote("free move: " + (value ? "smooth" : "in steps"));
            }
        }

        [Header("Panel comfort")]
        [Tooltip("Pushes every headset panel this many times farther away and scales it up to match, so the layout looks the same but is easier to focus on. 1 = the old layout.")]
        [Range(1f, 2.5f)]
        public float panelDistance = 1.6f;

        public VrInput Input { get; private set; }
        public VrMenu Menu { get; private set; }
        public StatusPanel Status { get; private set; }
        public RatePlotPanel Plot { get; private set; }
        public GroundTrackPanel GroundTrack { get; private set; }
        public OrbitMapPanel OrbitMap { get; private set; }
        public VrComfort Comfort { get; private set; }
        /// <summary>World-space "Menu" buttons for the laser pointer: under the status panel, and on the left wrist.</summary>
        public VrButton PanelMenuButton { get; private set; }
        public VrButton WristMenuButton { get; private set; }
        Canvas menuButtonCanvas, wristCanvas;
        public bool Built { get; private set; }

        // what is shown (the "Show" page). Extras = everything except the spacecraft, Earth and Sun themselves.
        public bool ShowStatus { get; private set; }
        public bool ShowPlot { get; private set; }
        public bool ShowGroundTrack { get; private set; }
        public bool ShowOrbitMap { get; private set; }
        /// <summary>True when the whole right-hand column (2D orbit, spin rate, ground track) is shown.</summary>
        public bool ShowMissionData { get { return ShowPlot && ShowGroundTrack; } }
        public bool ShowStars { get; private set; }
        public bool ShowOrbit { get; private set; }

        Transform anchor;
        Camera cam;
        int lastSnapCount = -1;
        bool headset;
        Material skybox;
        readonly VrInput.Flicker leftFlick = new VrInput.Flicker();
        SpacecraftMenu oldMenu;

        void Start()
        {
            if (viz == null) viz = FindAnyObjectByType<VizController>();
            if (cameraRig == null) cameraRig = FindAnyObjectByType<CameraRig>();
            if (playback == null) playback = FindAnyObjectByType<PlaybackController>();
            if (bodyAxes == null) bodyAxes = FindAnyObjectByType<BodyAxes>();
            if (earthAxes == null) earthAxes = FindAnyObjectByType<EarthAxes>();
            if (referenceVectors == null) referenceVectors = FindAnyObjectByType<ReferenceVectors>();
            if (orbitPath == null) orbitPath = FindAnyObjectByType<OrbitPath>();
            if (perf == null) perf = FindAnyObjectByType<PerfRecorder>();
            if (recorder == null) recorder = FindAnyObjectByType<SessionRecorder>();
            oldMenu = FindAnyObjectByType<SpacecraftMenu>();
            skybox = RenderSettings.skybox;
            ShowStars = true;
            ShowOrbit = true;
            Loc.LoadFromSettings();
        }

        void Update()
        {
            XrSession xr = XrSession.Instance;
            if (!Built)
            {
                // wait until it is known whether this is a headset or the desktop
                if (viz == null || (xr != null && xr.CurrentMode == XrSession.Mode.Deciding)) return;
                Build();
            }
            if (Input == null || Menu == null)
            {
                // scripts were recompiled while playing: the panels' code-built state is gone. Stop quietly;
                // pressing Play again rebuilds everything.
                enabled = false;
                return;
            }
            Place();
            if (headset) UpdateLaser(XrSession.Instance);
            ReadControllers();
            LogControllersWhenTheyChange();
        }

        string loggedControllers = "";
        float nextControllerCheck;

        /// <summary>Writes the controllers the runtime gives us to the session log (which interaction profile was used).</summary>
        void LogControllersWhenTheyChange()
        {
            if (!headset || Time.unscaledTime < nextControllerCheck) return;
            nextControllerCheck = Time.unscaledTime + 2f;
            string now = VrInput.ControllerSummary();
            if (now == loggedControllers) return;
            loggedControllers = now;
            if (viz != null) viz.LogNote("XR controllers: " + (now.Length > 0 ? now : "none"));
        }

        void Build()
        {
            headset = XrSession.HeadsetLike;
            XrSession xr = XrSession.Instance;
            cam = xr != null && xr.headCamera != null ? xr.headCamera : Camera.main;

            Input = new VrInput();
            Input.SetUpEventSystem(headset ? xr.Rig : null);
            if (QualityManager.Instance == null) gameObject.AddComponent<QualityManager>();   // preset from the settings file

            anchor = new GameObject("VR Panels").transform;
            anchor.SetParent(headset ? xr.Rig : cam.transform, false);

            Status = StatusPanel.Create(viz, cam);
            Plot = RatePlotPanel.Create(viz, cam);
            GroundTrack = GroundTrackPanel.Create(cam);
            // the 2D orbit view panel was removed from the headset layout (24 Nov 2026): OrbitMap stays null
            Menu = VrMenu.Create(this, cam);
            foreach (Canvas c in new[] { Status.Canvas, Plot.Canvas, GroundTrack.Canvas, Menu.Canvas })
                c.transform.SetParent(anchor, false);

            // A "Menu" button the laser pointer can click (works with any controller, even one without a menu
            // button, and with hand tracking). Headset only: the desktop has Tab and its own button.
            if (headset && pointableMenuButtons)
            {
                menuButtonCanvas = VrUi.Panel("VR Menu Button", 420f, 112f, cam);
                menuButtonCanvas.transform.SetParent(anchor, false);
                PanelMenuButton = VrUi.Button(menuButtonCanvas.transform, 8f, 8f, 404f, 96f, "", ToggleMenu, VrUi.BodyText);
                if (xr.LeftHand != null)
                {
                    // on the left wrist: just above the controller, tilted towards the eyes
                    wristCanvas = VrUi.Panel("VR Wrist Menu Button", 300f, 104f, cam);
                    Transform w = wristCanvas.transform;
                    w.SetParent(xr.LeftHand, false);
                    w.localPosition = new Vector3(0f, 0.055f, -0.06f);
                    w.localRotation = Quaternion.Euler(50f, 0f, 0f);
                    w.localScale = Vector3.one * VrUi.MetersPerPixel * 0.45f;
                    WristMenuButton = VrUi.Button(w, 6f, 6f, 288f, 92f, "", ToggleMenu, VrUi.TitleText);
                }
                RelabelMenuButtons();
                Loc.Changed += RelabelMenuButtons;
            }

            // In a headset the status and the plot start visible and the menu closed (the controls page of the
            // menu explains the buttons). On the desktop everything starts hidden: the desktop overlay is there.
            SetShowStatus(headset);
            SetShowMissionData(headset);
            Menu.SetOpen(false);

            // the older prototype panel is replaced by these panels in a headset
            if (headset && oldMenu != null) oldMenu.enabled = false;
            if (headset) Comfort = gameObject.AddComponent<VrComfort>();

            Built = true;
        }

        /// <summary>Open or close the VR menu (controller menu button, Tab, or one of the "Menu" buttons).</summary>
        public void ToggleMenu()
        {
            if (Menu == null) return;
            Menu.SetOpen(!Menu.IsOpen);
            RelabelMenuButtons();
        }

        void RelabelMenuButtons()
        {
            bool open = Menu != null && Menu.IsOpen;
            if (PanelMenuButton != null) { PanelMenuButton.Label = Loc.T(open ? "menu_btn_close" : "menu_btn"); PanelMenuButton.SetActive(open); }
            if (WristMenuButton != null) { WristMenuButton.Label = Loc.T(open ? "close" : "menu_short"); WristMenuButton.SetActive(open); }
        }

        void OnGUI()
        {
            // desktop only: a visible way to the same menu as the Tab key
            if (!Built || headset || viz == null || viz.hideInterfaceFor2D || XrSession.DesktopOverlayHidden || Menu == null) return;
            int fs = VizController.OverlayFontSize;
            if (AppInfo.LogFolderIsFallback)
            {
                // the build folder cannot be written: tell the operator where the reports went
                var warn = new GUIStyle(GUI.skin.box) { fontSize = Mathf.Max(11, fs - 3), wordWrap = true, alignment = TextAnchor.MiddleLeft };
                warn.normal.textColor = new Color(1f, 0.82f, 0.6f, 1f);
                float ww = Mathf.Min(560f, Screen.width * 0.45f);
                GUI.Box(new Rect(Screen.width - ww - 10f, Screen.height - 64f, ww, 54f), Loc.T("logs_fallback", AppInfo.LogFolder), warn);
            }
            var style = new GUIStyle(GUI.skin.button) { fontSize = fs };
            float w = Mathf.Max(150f, fs * 10f), h = fs * 2f;
            if (GUI.Button(new Rect(10f, Screen.height - 10f - h - (h + 4f) * 0f - DesktopMenuButtonLift, w, h),
                    Loc.T(Menu.IsOpen ? "menu_btn_close" : "menu_btn_desktop"), style))
                ToggleMenu();
        }

        /// <summary>Height kept free at the bottom-left for the view buttons drawn by CameraRig.</summary>
        static float DesktopMenuButtonLift { get { return CameraRig.ViewNames.Length * 34f + 8f; } }

        void OnDestroy()
        {
            Loc.Changed -= RelabelMenuButtons;
            if (Input != null) Input.Dispose();
            if (skybox != null) RenderSettings.skybox = skybox;
        }

        // ------------------------------------------------------------------ layout

        void Place()
        {
            if (headset)
            {
                // keep the frame lined up with the view: move it only when the rig itself has just been re-placed
                XrSession xr = XrSession.Instance;
                if (cameraRig != null && cameraRig.HeadsetSnapCount != lastSnapCount && xr.Head != null)
                {
                    lastSnapCount = cameraRig.HeadsetSnapCount;
                    // the panels face the user's home direction (like the spacecraft), not where the head is turned
                    anchor.localPosition = cameraRig.SnapHeadPosition;
                    anchor.localRotation = Quaternion.Euler(0f, cameraRig.HomeYaw, 0f);
                }
                float d = panelDistance;
                Put(Menu.Canvas, new Vector3(0f, -0.46f, 0.72f), 42f, 1f, d);
                // like a triple-monitor desk: the status panel and the mission data column sit at the same distance
                // on an arc round the seat, each turned to face the user (angle and distance: VrLook, live)
                Put(Status.Canvas, Side(-1f, -0.05f), 0f, 1f, d);
                // mission data column on the right: spin rate (top, a little above the eyes), ground track below
                // sizes and heights from the look settings (live), kept clear of the menu below
                VrLook look = VrLook.Current;
                Put(Plot.Canvas, Side(1f, look.plotHeight), -8f, look.plotScale, d);
                Put(GroundTrack.Canvas, Side(1f, look.groundTrackHeight), 10f, look.groundTrackScale, d);
                if (menuButtonCanvas != null) Put(menuButtonCanvas, Side(-1f, -0.50f), 20f, 1f, d);
            }
            else
            {
                // desktop: in front of the camera, small enough to leave the spacecraft visible in the middle
                Put(Menu.Canvas, new Vector3(0f, -0.02f, 1.15f), 0f);
                Put(Status.Canvas, new Vector3(-0.78f, 0.12f, 1.25f), 0f);
                Put(Plot.Canvas, new Vector3(0.80f, 0.27f, 1.25f), 0f, DesktopColumnScale);
                Put(GroundTrack.Canvas, new Vector3(0.80f, -0.11f, 1.25f), 0f, DesktopColumnScale);
            }
        }

        /// <summary>A point on the side arc: left (-1) or right (+1), at height y, from the look settings.</summary>
        static Vector3 Side(float side, float y)
        {
            VrLook look = VrLook.Current;
            float a = look.sideAngleDeg * Mathf.Deg2Rad;
            return new Vector3(side * Mathf.Sin(a) * look.sideDistance, y, Mathf.Cos(a) * look.sideDistance);
        }

        /// <summary>Size of the mission data column's panels relative to the other panels (headset / desktop).</summary>
        const float ColumnScale = 0.85f, DesktopColumnScale = 0.70f;

        /// <summary>Places a panel in the frame, turned to face the user, with its top tilted away by tiltDeg.
        /// dist pushes it out from the eyes and scales it by the same amount, so it looks the same size.</summary>
        static void Put(Canvas c, Vector3 localPosition, float tiltDeg, float scale = 1f, float dist = 1f)
        {
            Transform t = c.transform;
            t.localScale = Vector3.one * VrUi.MetersPerPixel * scale * dist;
            t.localPosition = localPosition * dist;
            Vector3 flat = new Vector3(localPosition.x, 0f, localPosition.z);
            Quaternion face = flat.sqrMagnitude > 1e-6f ? Quaternion.LookRotation(flat.normalized, Vector3.up) : Quaternion.identity;
            t.localRotation = face * Quaternion.Euler(tiltDeg, 0f, 0f);
        }

        // ------------------------------------------------------------------ show / hide

        public void SetShowStatus(bool on) { ShowStatus = on; Status.Canvas.gameObject.SetActive(on); }
        public void SetShowPlot(bool on) { ShowPlot = on; Plot.Canvas.gameObject.SetActive(on); }
        public void SetShowGroundTrack(bool on) { ShowGroundTrack = on; GroundTrack.Canvas.gameObject.SetActive(on); }
        public void SetShowOrbitMap(bool on) { ShowOrbitMap = on && OrbitMap != null; if (OrbitMap != null) OrbitMap.Canvas.gameObject.SetActive(on); }

        /// <summary>The whole right-hand column at once: spin-rate plot and ground track.</summary>
        public void SetShowMissionData(bool on)
        {
            SetShowPlot(on);
            SetShowGroundTrack(on);
        }

        public void SetShowStars(bool on)
        {
            ShowStars = on;
            RenderSettings.skybox = on ? skybox : null;
            if (cam != null)
            {
                cam.clearFlags = on ? CameraClearFlags.Skybox : CameraClearFlags.SolidColor;
                cam.backgroundColor = Color.black;
            }
        }

        public void SetShowOrbit(bool on)
        {
            ShowOrbit = on;
            if (orbitPath == null) return;
            orbitPath.enabled = on;
            foreach (Transform child in orbitPath.transform) child.gameObject.SetActive(on);
        }

        public bool ShowBodyAxes { get { return bodyAxes != null && bodyAxes.visible; } set { if (bodyAxes != null) bodyAxes.visible = value; } }
        public bool ShowEarthAxes { get { return earthAxes != null && earthAxes.visible; } set { if (earthAxes != null) earthAxes.visible = value; } }
        public bool ShowEarthVector { get { return referenceVectors != null && referenceVectors.showEarthVector; } set { if (referenceVectors != null) referenceVectors.showEarthVector = value; } }
        public bool ShowSunVector { get { return referenceVectors != null && referenceVectors.showSunVector; } set { if (referenceVectors != null) referenceVectors.showSunVector = value; } }

        public bool ShowLabels
        {
            get { return bodyAxes != null ? bodyAxes.showLabels : referenceVectors != null && referenceVectors.showLabels; }
            set
            {
                if (bodyAxes != null) bodyAxes.showLabels = value;
                if (earthAxes != null) earthAxes.showLabels = value;
                if (referenceVectors != null) referenceVectors.showLabels = value;
            }
        }

        /// <summary>True when any arrow or axis is showing.</summary>
        public bool AnyReferenceShown { get { return ShowBodyAxes || ShowEarthAxes || ShowEarthVector || ShowSunVector; } }

        /// <summary>The four reference drawings together (the X button): all off, or all on.</summary>
        public void SetReferences(bool on)
        {
            ShowBodyAxes = on;
            ShowEarthAxes = on;
            ShowEarthVector = on;
            ShowSunVector = on;
        }

        /// <summary>"Simplify": everything that is not the spacecraft, the Earth and the Sun, off (or all back on).</summary>
        public void SetAllExtras(bool on)
        {
            SetReferences(on);
            ShowLabels = on;
            SetShowOrbit(on);
            SetShowStatus(on);
            SetShowMissionData(on);
        }

        // ------------------------------------------------------------------ controller buttons

        // Left hand = fly the viewer (stick round / closer / further, trigger held = over / under).
        // Right hand = the menu (stick moves the highlight, A / trigger press, B back) and the playback buttons.
        // Grips = previous / next view. The sticks and grips do the same thing with the menu open or closed.
        void ReadControllers()
        {
            if (Input.MenuButton.WasPressedThisFrame())
            {
                ToggleMenu();
                if (viz != null) viz.LogNote("menu " + (Menu.IsOpen ? "opened" : "closed") + " with the controller / keyboard menu binding");
            }
            else if (PanelMenuButton != null && PanelMenuButton.Label != Loc.T(Menu.IsOpen ? "menu_btn_close" : "menu_btn"))
            {
                RelabelMenuButtons();     // the menu was closed from inside (Close / B)
            }

            if (cameraRig != null)
            {
                if (Input.LeftGrip.WasPressedThisFrame()) StepView(-1);
                if (Input.RightGrip.WasPressedThisFrame()) StepView(1);
                if (Input.RightStickClick.WasPressedThisFrame()) cameraRig.ResetView();
                ReadLeftStick();
            }

            if (Menu.IsOpen)
            {
                // in the menu, A and B belong to the menu (A presses the highlight, B goes back / closes)
                if (Input.B.WasPressedThisFrame()) Menu.Back();
                return;
            }

            if (Input.A.WasPressedThisFrame() && playback != null) playback.TogglePause();
            if (Input.B.WasPressedThisFrame() && playback != null) playback.GoLive();
            if (Input.X.WasPressedThisFrame()) SetReferences(!AnyReferenceShown);
        }

        void UpdateLaser(XrSession xr)
        {
            if (xr == null) return;
            laserTargets.Clear();
            laserTargets.Add(Menu.Canvas);
            laserTargets.Add(Status.Canvas);
            laserTargets.Add(Plot.Canvas);
            laserTargets.Add(GroundTrack.Canvas);
            if (menuButtonCanvas != null) laserTargets.Add(menuButtonCanvas);
            if (wristCanvas != null) laserTargets.Add(wristCanvas);
            laser.Update(xr.RightHand, xr.RightRay, xr.rayLength, Input.RightTrigger.WasPressedThisFrame(),
                Input.RightTrigger.IsPressed(), laserTargets, Menu.Canvas);
        }

        void StepView(int by)
        {
            int n = CameraRig.ViewNames.Length;
            cameraRig.SetView((cameraRig.CurrentIndex + by + n) % n);
        }

        /// <summary>
        /// Left stick: left / right goes round the spacecraft; up / down is closer / further. With the left
        /// trigger held, up / down goes over / under the spacecraft instead. Round / over / under is in steps
        /// (each through a blink) or smooth, per the menu's toggle; closer / further is always smooth.
        /// </summary>
        void ReadLeftStick()
        {
            Vector2 left = Input.LeftStick.ReadValue<Vector2>();
            bool overUnder = Input.LeftTrigger.IsPressed();
            float dt = Time.unscaledDeltaTime;
            const float deadZone = 0.2f;

            // closer / further: speed follows how far the stick is pushed (up = closer)
            if (!overUnder && Mathf.Abs(left.y) > deadZone && Mathf.Abs(left.y) > Mathf.Abs(left.x) * 0.5f)
            {
                float push = Mathf.Sign(left.y) * (Mathf.Abs(left.y) - deadZone) / (1f - deadZone);
                cameraRig.ChangeDistance(-push * zoomSpeed * dt);
            }

            Vector2 orbit = new Vector2(left.x, overUnder ? left.y : 0f);
            if (smoothOrbit)
            {
                float sx = Mathf.Abs(orbit.x) > deadZone ? orbit.x : 0f;
                float sy = Mathf.Abs(orbit.y) > deadZone ? orbit.y : 0f;
                if (sx != 0f || sy != 0f) cameraRig.OrbitSmooth(sx * smoothYawDegPerSec * dt, sy * smoothPitchDegPerSec * dt);
                return;
            }

            int ox = leftFlick.FlickX(orbit), oy = leftFlick.FlickY(orbit);
            if (ox != 0 || oy != 0)
            {
                cameraRig.OrbitBy(ox * orbitStepDeg, oy * orbitStepUpDeg);
                nextOrbitRepeat = Time.unscaledTime + orbitRepeatDelay;
            }
            else if (orbit.magnitude > 0.7f && Time.unscaledTime >= nextOrbitRepeat)
            {
                // still held after a push: keep going the same way
                bool sideways = Mathf.Abs(orbit.x) >= Mathf.Abs(orbit.y);
                cameraRig.OrbitBy(sideways ? Mathf.Sign(orbit.x) * orbitStepDeg : 0f, sideways ? 0f : Mathf.Sign(orbit.y) * orbitStepUpDeg);
                nextOrbitRepeat = Time.unscaledTime + orbitRepeatRate;
            }
        }
    }
}
