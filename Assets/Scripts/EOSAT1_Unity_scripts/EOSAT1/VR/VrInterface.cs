using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;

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
    /// the menu low in front like a lectern, status on the left, spin-rate plot on the right, the spacecraft
    /// straight ahead between them. They never follow the head, so there is no swimming text.
    /// On the desktop the same panels are shown in front of the camera; the menu is closed until Tab is pressed.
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
        [Tooltip("Right stick up / down: metres per second towards / away from the spacecraft.")]
        public float zoomSpeed = 1.0f;

        public VrInput Input { get; private set; }
        public VrMenu Menu { get; private set; }
        public StatusPanel Status { get; private set; }
        public RatePlotPanel Plot { get; private set; }
        public GroundTrackPanel GroundTrack { get; private set; }
        public VrComfort Comfort { get; private set; }
        public bool Built { get; private set; }

        // what is shown (the "Show" page). Extras = everything except the spacecraft, Earth and Sun themselves.
        public bool ShowStatus { get; private set; }
        public bool ShowPlot { get; private set; }
        public bool ShowGroundTrack { get; private set; }
        public bool ShowStars { get; private set; }
        public bool ShowOrbit { get; private set; }

        Transform anchor;
        Camera cam;
        int lastSnapCount = -1;
        bool headset;
        Material skybox;
        readonly VrInput.Flicker leftFlick = new VrInput.Flicker(), rightFlick = new VrInput.Flicker();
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
            ReadControllers();
        }

        void Build()
        {
            headset = XrSession.HeadsetLike;
            XrSession xr = XrSession.Instance;
            cam = xr != null && xr.headCamera != null ? xr.headCamera : Camera.main;

            Input = new VrInput();
            Input.SetUpEventSystem(headset ? xr.Rig : null);

            anchor = new GameObject("VR Panels").transform;
            anchor.SetParent(headset ? xr.Rig : cam.transform, false);

            Status = StatusPanel.Create(viz, cam);
            Plot = RatePlotPanel.Create(viz, cam);
            GroundTrack = GroundTrackPanel.Create(cam);
            Menu = VrMenu.Create(this, cam);
            foreach (Canvas c in new[] { Status.Canvas, Plot.Canvas, GroundTrack.Canvas, Menu.Canvas })
                c.transform.SetParent(anchor, false);

            // In a headset the status and the plot start visible and the menu closed (the controls page of the
            // menu explains the buttons). On the desktop everything starts hidden: the desktop overlay is there.
            SetShowStatus(headset);
            SetShowPlot(headset);
            SetShowGroundTrack(false);
            Menu.SetOpen(false);

            // the older prototype panel is replaced by these panels in a headset
            if (headset && oldMenu != null) oldMenu.enabled = false;
            if (headset) Comfort = gameObject.AddComponent<VrComfort>();

            Built = true;
        }

        void OnDestroy()
        {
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
                    anchor.localPosition = xr.Head.localPosition;
                    anchor.localRotation = Quaternion.Euler(0f, xr.Head.localEulerAngles.y, 0f);
                }
                Put(Menu.Canvas, new Vector3(0f, -0.46f, 0.72f), 42f);
                Put(Status.Canvas, new Vector3(-0.80f, -0.05f, 0.80f), 0f);
                Put(Plot.Canvas, new Vector3(0.84f, -0.05f, 0.80f), 0f);
                Put(GroundTrack.Canvas, new Vector3(0.84f, -0.56f, 0.72f), 30f);
            }
            else
            {
                // desktop: in front of the camera, small enough to leave the spacecraft visible in the middle
                Put(Menu.Canvas, new Vector3(0f, -0.02f, 1.15f), 0f);
                Put(Status.Canvas, new Vector3(-0.78f, 0.12f, 1.25f), 0f);
                Put(Plot.Canvas, new Vector3(0.80f, 0.14f, 1.25f), 0f);
                Put(GroundTrack.Canvas, new Vector3(0.80f, -0.36f, 1.25f), 0f);
            }
        }

        /// <summary>Places a panel in the frame, turned to face the user, with its top tilted away by tiltDeg.</summary>
        static void Put(Canvas c, Vector3 localPosition, float tiltDeg)
        {
            Transform t = c.transform;
            t.localPosition = localPosition;
            Vector3 flat = new Vector3(localPosition.x, 0f, localPosition.z);
            Quaternion face = flat.sqrMagnitude > 1e-6f ? Quaternion.LookRotation(flat.normalized, Vector3.up) : Quaternion.identity;
            t.localRotation = face * Quaternion.Euler(tiltDeg, 0f, 0f);
        }

        // ------------------------------------------------------------------ show / hide

        public void SetShowStatus(bool on) { ShowStatus = on; Status.Canvas.gameObject.SetActive(on); }
        public void SetShowPlot(bool on) { ShowPlot = on; Plot.Canvas.gameObject.SetActive(on); }
        public void SetShowGroundTrack(bool on) { ShowGroundTrack = on; GroundTrack.Canvas.gameObject.SetActive(on); }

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
            SetShowPlot(on);
            if (!on) SetShowGroundTrack(false);
        }

        // ------------------------------------------------------------------ controller buttons

        void ReadControllers()
        {
            if (Input.MenuButton.WasPressedThisFrame()) Menu.SetOpen(!Menu.IsOpen);

            if (Menu.IsOpen)
            {
                // in the menu the sticks and A belong to the menu; B goes back / closes
                if (Input.B.WasPressedThisFrame()) Menu.Back();
                return;
            }

            if (Input.A.WasPressedThisFrame() && playback != null) playback.TogglePause();
            if (Input.B.WasPressedThisFrame() && playback != null) playback.GoLive();
            if (Input.X.WasPressedThisFrame()) SetReferences(!AnyReferenceShown);
            if (Input.LeftGrip.WasPressedThisFrame() && playback != null) playback.Step(-1);
            if (Input.RightGrip.WasPressedThisFrame() && playback != null) playback.Step(1);
            if (cameraRig == null) return;
            if (Input.RightStickClick.WasPressedThisFrame()) cameraRig.Recentre();

            Vector2 right = Input.RightStick.ReadValue<Vector2>();
            int view = rightFlick.FlickX(right);
            if (view != 0)
            {
                int n = CameraRig.ViewNames.Length;
                cameraRig.SetView((cameraRig.CurrentIndex + view + n) % n);
            }
            if (Mathf.Abs(right.y) > 0.5f && Mathf.Abs(right.y) > Mathf.Abs(right.x))
                cameraRig.ChangeDistance(-right.y * zoomSpeed * Time.unscaledDeltaTime);   // up = closer

            Vector2 left = Input.LeftStick.ReadValue<Vector2>();
            int ox = leftFlick.FlickX(left), oy = leftFlick.FlickY(left);
            if (ox != 0 || oy != 0) cameraRig.OrbitBy(ox * orbitStepDeg, oy * orbitStepUpDeg);
        }
    }

    /// <summary>
    /// The reserved place for the client's ground track (G6). The client will provide a link to his own
    /// ground-track view; until the link and its kind are known, nothing is drawn here on purpose:
    /// no map, no track, no web view. The panel only says whether a link has been set (eosat1_settings.json,
    /// "groundTrackUrl", or -groundtrack on the command line), and can be switched on and off like the others.
    /// </summary>
    public class GroundTrackPanel : MonoBehaviour
    {
        public const float Width = 720f, Height = 300f;

        Canvas canvas;
        TextMeshProUGUI title, text;

        public Canvas Canvas { get { return canvas; } }

        public static GroundTrackPanel Create(Camera eventCamera)
        {
            Canvas c = VrUi.Panel("VR Ground Track (reserved)", Width, Height, eventCamera);
            var p = c.gameObject.AddComponent<GroundTrackPanel>();
            p.canvas = c;
            p.title = VrUi.Text(c.transform, 24, 14, Width - 48, 56, "", VrUi.TitleText, TextAlignmentOptions.Left, VrUi.TextColor, true);
            p.text = VrUi.Text(c.transform, 24, 84, Width - 48, Height - 100, "", VrUi.BodyText, TextAlignmentOptions.TopLeft, VrUi.DimTextColor);
            p.Refresh();
            Loc.Changed += p.Refresh;
            return p;
        }

        void OnEnable() { if (text != null) Refresh(); }
        void OnDestroy() { Loc.Changed -= Refresh; }

        void Refresh()
        {
            string url = AppSettings.Current.groundTrackUrl;
            title.text = Loc.T("show_track");
            text.text = string.IsNullOrEmpty(url) ? Loc.T("track_waiting") : Loc.T("track_ready") + "\n" + url;
        }
    }
}
