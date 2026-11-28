using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

namespace EOSAT1
{
    /// <summary>What the display is currently showing (read by the LP tests).</summary>
    public struct ShownStatus
    {
        public string WingPy, WingMy, Antenna, Model;
        public bool Eclipse;
        public float SunIntensity;
    }

    /// <summary>One change of the data-health level (Ok, Stale, Disconnected ...), with its time.</summary>
    public struct HealthEvent
    {
        public double Time;                   // Time.unscaledTime when it happened
        public HealthLevel From, To;
        public double SecondsSinceLastFrame;  // how old the newest frame was at that moment
    }

    /// <summary>
    /// Test scene for the data pipeline (no VR yet). Satellite-centred scene as suggested by the ICD:
    /// the spacecraft sits at the origin, the Earth centre is at -position (scaled), the Sun is a
    /// directional light.
    ///
    /// Scale: the spacecraft is true size (1 unit = 1 m). The Earth and the orbit use kmToUnits (default 1 unit = 1 km),
    /// so the Earth is 1/1000 size but, seen from next to the spacecraft, has exactly its real apparent size.
    ///
    /// On screen: a small "Info" button (top left) opens or closes the readout. A translucent red tint and a
    /// text banner appear whenever the data is late, lost or unreadable, and a banner shows while the antenna
    /// is JAMMED. Those warnings are always visible, even when the Info panel is closed.
    /// </summary>
    public class VizController : MonoBehaviour
    {
        public enum SourceKind { CsvFile, TcpSocket, WebSocket }

        // Text colours and panel opacity. Used by the overlay and by the contrast check (DC25).
        public const float PanelAlpha = 0.75f;
        public static readonly Color OkTextColor = Color.white;
        public static readonly Color WarnTextColor = new Color(1f, 0.82f, 0.6f);

        [Header("Data source")]
        public SourceKind sourceKind = SourceKind.CsvFile;
        public TextAsset csvFile;
        [Tooltip("Rows per second of the replay. 1 (Design Day, 27 Nov 2026) = one row a second: the 5 s sample rows then run 5x faster than real time.")]
        public float csvFramesPerSecond = 1f;
        public string host = "127.0.0.1";
        public int port = 8100;
        [Tooltip("WebSocket channel 1. Design Day (client, 18 Nov 2026): wss://ops.c2o.live/vr")]
        public string wsUrl = AppSettings.CloudStateUrl;

        [Header("Scene objects")]
        public Transform spacecraft;      // empty parent; this script rotates it
        public Transform spacecraftBody;  // placeholder cube (only used when no real model is assigned)
        public Transform earth;           // a Unity Sphere
        public Light sunLight;            // the Directional Light
        public Camera viewCamera;

        [Header("Spacecraft model (the real CAD variants)")]
        public SpacecraftModel spacecraftModel;   // the 'ModelRoot' object

        [Header("Cameras")]
        [Tooltip("Four-view camera rig. Leave empty to use the single automatic camera below.")]
        public CameraRig cameraRig;
        public bool autoCamera = true;
        public float cameraSideDistance = 2.2f;
        public float cameraUpDistance = 0.5f;

        [Header("Scale: spacecraft 1 unit = 1 m; Earth and orbit 'Km To Units' units per km")]
        [Tooltip("1 = Earth and orbit at 1/1000 size. Radius and distance shrink together, so from next to the spacecraft " +
                 "the Earth looks exactly real (camera error under 0.5 %). Keep it at 1 or more.")]
        public float kmToUnits = 1f;
        [Tooltip("1 = true size (the CAD model is in metres). Raise it only for an exaggerated, zoomed-out view.")]
        public float modelScale = 1f;
        [Tooltip("Only used when the Earth has no EarthMesh component. With EarthMesh the WGS84 equatorial radius (6378.137 km) is used.")]
        public float earthRadiusKm = 6371f;

        [Header("Sun disc and see-through Earth in eclipse")]
        [Tooltip("Optional: a Sphere with an Unlit material. It is placed in the Sun's direction, behind the Earth.")]
        public Transform sunDisc;
        [Tooltip("1 = the Sun's real apparent size (0.53 deg across). Raise it to make the Sun easier to spot.")]
        public float sunDiscSizeMultiplier = 1f;
        [Tooltip("Earth opacity in full eclipse (1 = solid, 0 = invisible). Needs EarthMat set to Surface Type: Transparent.")]
        [Range(0f, 1f)] public float earthAlphaInEclipse = 0.45f;
        [Tooltip("Earth opacity in full sunlight (1 = solid). Below 1 the Earth is always a little see-through.")]
        [Range(0f, 1f)] public float earthAlphaInSunlight = 0.85f;
        public string teamName = "Artemis3-GP4";

        IFrameSource source;
        // ICD issue-2 extras, both optional (client, 18 Nov 2026) and OFF unless switched on (see AppSettings, VR menu)
        IFrameSource powerSource;            // channel 2 (TCP or WebSocket): only its power block is used; frames and status stay on channel 1
        PowerData latestPower;
        double latestPowerAt = double.NegativeInfinity;
        /// <summary>Channel-3 deployment requests (null when off). The flight director decides; nothing is commanded here.</summary>
        public RequestClient Requests { get; private set; }
        /// <summary>The channel-2 link, or null when the power channel is off.</summary>
        public IFrameSource PowerSource { get { return powerSource; } }
        readonly FrameBuffer buffer = new FrameBuffer();
        readonly HealthMonitor health = new HealthMonitor();
        readonly List<string> healthEvents = new List<string>();
        readonly List<HealthEvent> healthTransitions = new List<HealthEvent>();

        float nextStatusTime;
        float fps = 60f;
        float baseSunIntensity = 1f;
        float nadirErrorDeg;
        double flippedSince = -1;            // live check: imager pointing away from the Earth while the data says NADIR
        bool flipNoted;
        bool requestsOn;
        bool havePose;
        bool showInfo;
        public bool hideInterfaceFor2D = false;
        EarthMesh earthMesh;
        Renderer earthRenderer;
        MaterialPropertyBlock earthBlock;
        Color earthBaseColor = Color.white;
        Renderer[] sunRenderers;
        Color[] sunBaseColors;
        MaterialPropertyBlock sunBlock;
        float sunDiscDistance = 20000f;
        /// <summary>How far from the spacecraft the Sun disc is drawn this frame (scene units); the Sun vector reaches it.</summary>
        public float SunDiscDistance { get { return sunDiscDistance; } }
        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");   // URP
        static readonly int ColorId = Shader.PropertyToID("_Color");           // built-in
        const double SunAngularDiameterDeg = 0.533;

        /// <summary>
        /// "Flight director present": channel 3 (requests) is connected and the request page is usable only while this is on.
        /// The client answers requests only during his visit and the joint test (18 Nov 2026), so it starts off
        /// (AppSettings.requestsAtStart turns it on at start, for testing against vr_stub.py).
        /// </summary>
        public bool RequestsOn { get { return requestsOn; } set { if (requestsOn == value) return; requestsOn = value; LogNote("flight director present: " + (value ? "ON" : "OFF")); StartExtras(); } }
        /// <summary>Channel 2 (power) wanted; saved in the settings.</summary>
        public bool PowerOn { get { return AppSettings.Current.powerOn; } set { if (AppSettings.Current.powerOn == value) return; AppSettings.Current.powerOn = value; AppSettings.Current.Save(); StartExtras(); } }
        /// <summary>True when the camera face has pointed away from the Earth for 10 s while the data says NADIR: the stream
        /// is probably in the +Z zenith frame while the app reads it as +Z nadir (or the other way round).</summary>
        public bool FrameLooksFlipped { get; private set; }

        /// <summary>Radius the Earth object is scaled to: WGS84 equatorial with EarthMesh, otherwise earthRadiusKm.</summary>
        public float EarthScaleRadiusKm { get { return earthMesh != null ? EarthMesh.EquatorialRadiusKm : earthRadiusKm; } }
        HealthLevel lastLevel = HealthLevel.WaitingForData;
        Texture2D panelTexture;
        Texture2D warnTexture;
        string eventLogPath;
        StateFrame frozen;

        public ShownStatus Shown { get; private set; }
        public HealthMonitor Health { get { return health; } }
        public FrameBuffer Buffer { get { return buffer; } }
        public IFrameSource Source { get { return source; } }
        public IList<string> HealthEvents { get { return healthEvents; } }
        public IList<HealthEvent> HealthTransitions { get { return healthTransitions; } }
        public string EventLogPath { get { return eventLogPath; } }
        public bool IsFrozen { get { return frozen != null; } }
        /// <summary>The frame on screen right now (the frozen one, the reviewed one, or the newest live one). Null before the first frame.</summary>
        public StateFrame CurrentFrame { get { return frozen != null ? frozen : ShownBuffer.Latest; } }

        /// <summary>Raised on the main thread for every frame taken from the data source, in order.</summary>
        public event System.Action<StateFrame> FrameReceived;
        /// <summary>Raised at the end of ApplyFrame: this frame and pose are now on screen. Things drawn from the
        /// data (reference vectors, status text) update here, so they are exactly in step with the spacecraft.</summary>
        public event System.Action<StateFrame, ScenePose> PoseApplied;
        /// <summary>Raised after the data source has been replaced (UseSource).</summary>
        public event System.Action SourceChanged;

        FrameBuffer reviewBuffer;
        FrameBuffer ShownBuffer { get { return reviewBuffer != null ? reviewBuffer : buffer; } }

        /// <summary>
        /// Show frames from another buffer instead of the live one (PlaybackController uses this to review
        /// earlier moments of a live session). The live data keeps arriving and keeps being checked meanwhile.
        /// Pass null to show live data again.
        /// </summary>
        public void SetReviewBuffer(FrameBuffer b) { reviewBuffer = b; }
        public bool IsReviewing { get { return reviewBuffer != null; } }

        /// <summary>Stop the current data source and start this one (change of host / port, or opening a recording).</summary>
        public void UseSource(IFrameSource newSource)
        {
            if (newSource == null) return;
            if (source != null) source.Dispose();
            source = newSource;
            buffer.Reset();
            health.Reset();
            lastLevel = HealthLevel.WaitingForData;
            reviewBuffer = null;
            frozen = null;
            havePose = false;
            source.Start();
            StartExtras();
            LogNote("data source: " + source.Description);
            if (SourceChanged != null) SourceChanged();
        }

        /// <summary>A new source of the configured kind (CSV file from the scene, or TCP with the given host and port).</summary>
        public IFrameSource MakeConfiguredSource()
        {
            if (sourceKind == SourceKind.CsvFile)
                return csvFile != null ? new CsvFrameSource(csvFile.text, csvFramesPerSecond, true) : null;
            AppSettings st = AppSettings.Current;
            FrameSourceBase live;
            if (sourceKind == SourceKind.WebSocket)
            {
                if (!AppSettings.IsWsUrl(wsUrl)) return null;
                live = new WsFrameSource(wsUrl);
            }
            else live = new TcpFrameSource(host, port);
            live.InputFrame = st.LiveBodyFrame;            // files and recordings are always smo-vr/1 (+Z nadir)
            live.SwapSideNames = st.zenithSwapsSideNames;
            return live;
        }

        void Start()
        {
            if (sunLight != null) baseSunIntensity = sunLight.intensity;

            panelTexture = new Texture2D(1, 1);
            panelTexture.SetPixel(0, 0, new Color(0f, 0f, 0f, PanelAlpha));
            panelTexture.Apply();
            warnTexture = new Texture2D(1, 1);
            warnTexture.SetPixel(0, 0, new Color(1f, 0.1f, 0.1f, 0.18f));   // translucent red: the spacecraft stays visible
            warnTexture.Apply();

            // one events file per run, next to the other logs (vr_logs), so the team finds it after a demo
            eventLogPath = Path.Combine(AppInfo.LogFolder, "events_" + System.DateTime.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture) + ".txt");
            try { File.WriteAllText(eventLogPath, "EOSAT-1 VR events " + System.DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + "\n"); } catch { }

            if (earth != null)
            {
                earthMesh = earth.GetComponent<EarthMesh>();
                if (earthMesh == null)
                    Debug.LogWarning("VizController: add the EarthMesh component to the Earth so the map lines up with Greenwich and the poles.");
                // A 13,000-unit shadow caster would wreck the spacecraft's shadow resolution. Eclipse is handled by the
                // Sun intensity, so the Earth does not need to cast shadows.
                Renderer er = earth.GetComponent<Renderer>();
                if (er != null) er.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

                // see-through Earth in eclipse: remember the material's own colour, check it can be transparent
                earthRenderer = er;
                earthBlock = new MaterialPropertyBlock();
                Material em = er != null ? er.sharedMaterial : null;
                if (em != null)
                {
                    if (em.HasProperty(BaseColorId)) earthBaseColor = em.GetColor(BaseColorId);
                    else if (em.HasProperty(ColorId)) earthBaseColor = em.GetColor(ColorId);
                    if ((earthAlphaInEclipse < 1f || earthAlphaInSunlight < 1f) && em.HasProperty("_Surface") && em.GetFloat("_Surface") < 0.5f)
                        Debug.LogWarning("VizController: the Earth material is Opaque, so it cannot fade in eclipse. " +
                                         "Select EarthMat and set Surface Type to Transparent.");
                }
            }

            // Sun disc: purely visual, so no collider (it must not get in the way of the LP test raycasts) and no shadow
            if (sunDisc != null)
            {
                foreach (Collider c in sunDisc.GetComponentsInChildren<Collider>()) Destroy(c);
                sunRenderers = sunDisc.GetComponentsInChildren<Renderer>();
                foreach (Renderer r in sunRenderers) r.enabled = false;     // shown from the first frame (it has no place before)
                sunBaseColors = new Color[sunRenderers.Length];
                sunBlock = new MaterialPropertyBlock();
                for (int i = 0; i < sunRenderers.Length; i++)
                {
                    Renderer r = sunRenderers[i];
                    r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    r.receiveShadows = false;
                    Material sm = r.sharedMaterial;
                    sunBaseColors[i] = sm == null ? Color.white
                        : sm.HasProperty(BaseColorId) ? sm.GetColor(BaseColorId)
                        : sm.HasProperty(ColorId) ? sm.GetColor(ColorId) : Color.white;
                }
            }

            // Until the first frame arrives (for example while the cloud link is still connecting), put the Earth where it
            // will roughly be: true size, about 500 km below. Left at its scene position it can cover the VR menu, and then
            // the Data link page (to switch to the sample file) cannot be reached.
            if (earth != null)
            {
                earth.localScale = Vector3.one * (2f * EarthScaleRadiusKm * kmToUnits);
                earth.position = Vector3.down * ((EarthScaleRadiusKm + 500f) * kmToUnits);
            }

            // Placeholder cube (only when there is no real model): ICD bus 0.100 x 0.226 x 0.366 m.
            // ICD body +Z (camera face; -Z in the client's frame) is Unity +Y, ICD body +Y (wing axis) is Unity +Z.
            if (spacecraftModel == null && spacecraftBody != null)
                spacecraftBody.localScale = new Vector3(0.100f, 0.366f, 0.226f) * modelScale;

            // The CAD model is in metres, so it needs the same exaggeration as the placeholder cube.
            if (spacecraftModel != null)
                spacecraftModel.transform.localScale = Vector3.one * modelScale;

            // Clip planes for the split scale: the spacecraft (1 unit = 1 m) can be very close to the camera,
            // while the far side of the Earth is about (orbit radius + Earth radius) * kmToUnits away (~13,000 units).
            Camera clipCam = cameraRig != null && cameraRig.cam != null ? cameraRig.cam : viewCamera;
            if (clipCam == null) clipCam = Camera.main;
            if (clipCam != null)
            {
                clipCam.nearClipPlane = 0.01f;
                clipCam.farClipPlane = Mathf.Max(1000f, 4f * earthRadiusKm * kmToUnits);   // orbits up to ~12,000 km altitude
            }

            // Settings saved from an earlier run (or given on the command line) replace the Inspector values,
            // so the host, port and source can be changed without rebuilding (G9).
            AppSettings st = AppSettings.Current;
            if (st.HasSource) sourceKind = st.UseWs ? SourceKind.WebSocket : st.UseTcp ? SourceKind.TcpSocket : SourceKind.CsvFile;
            if (!string.IsNullOrEmpty(st.host)) host = st.host;
            if (st.port > 0) port = st.port;
            if (AppSettings.IsWsUrl(st.url)) wsUrl = st.url.Trim();
            requestsOn = st.requestsAtStart;

            source = MakeConfiguredSource();
            if (source == null)
            {
                Debug.LogError("VizController: drag sample_vr_frames.csv into the 'Csv File' slot.");
                enabled = false;
                return;
            }

            health.Team = CleanTeam(!string.IsNullOrEmpty(st.team) ? st.team : teamName);
            health.IsDeploymentShown = spacecraftModel != null;
            // axis NAMES only (the data is read the same way): the client's frame by default (18 Nov 2026), ICD names on request
            AxisConvention.Use(st.axes == "icd" ? AxisConvention.Kind.Icd : AxisConvention.Kind.Client);
            source.Start();
            StartExtras();
        }

        /// <summary>The team name as sent on the wire: at most 32 characters, no quotes or backslashes.</summary>
        public static string CleanTeam(string t)
        {
            t = (t ?? "").Replace("\"", "").Replace("\\", "").Trim();
            return t.Length > 32 ? t.Substring(0, 32) : t;
        }

        /// <summary>
        /// (Re)start the channel-2 power reader and the channel-3 request link from the settings. Both use the same
        /// transport as channel 1: WebSocket (powerUrl / requestUrl) when the data link is WebSocket, otherwise TCP
        /// (powerPort / requestPort on the same host, or requestHost).
        /// </summary>
        void StartExtras()
        {
            AppSettings st = AppSettings.Current;
            bool ws = source is WsFrameSource;
            bool live = ws || source is TcpFrameSource;

            if (powerSource != null) { powerSource.Dispose(); powerSource = null; }
            latestPower = null;
            if (st.powerOn && live)
            {
                FrameSourceBase p = null;
                if (ws) { if (AppSettings.IsWsUrl(st.powerUrl)) p = new WsFrameSource(st.powerUrl.Trim()); }
                else p = new TcpFrameSource(host, st.powerPort);
                if (p != null)
                {
                    p.InputFrame = st.LiveBodyFrame;
                    p.SwapSideNames = st.zenithSwapsSideNames;
                    powerSource = p;
                    powerSource.Start();
                    LogNote("power channel: " + powerSource.Description);
                }
            }

            string endpoint = null;
            if (requestsOn && live)
            {
                if (ws) endpoint = AppSettings.IsWsUrl(st.requestUrl) ? st.requestUrl.Trim() : null;
                else endpoint = "tcp://" + (!string.IsNullOrEmpty(st.requestHost) ? st.requestHost : host) + ":" + st.requestPort;
            }
            if (endpoint == null)
            {
                if (Requests != null) { Requests.Dispose(); Requests = null; LogNote("request channel: off"); }
                return;
            }
            if (Requests != null && Requests.Endpoint == endpoint) return;
            if (Requests != null) Requests.Dispose();
            if (ws) Requests = new RequestClient(endpoint, health.Team);
            else Requests = new RequestClient(!string.IsNullOrEmpty(st.requestHost) ? st.requestHost : host, st.requestPort, health.Team);
            Requests.Start();
            LogNote("request channel: " + Requests.Description);
        }

        /// <summary>
        /// Power to show with this frame: its own power block (sample_vr_power.csv, or a channel-2 recording), otherwise
        /// the newest block from the channel-2 link if it is under 5 s old. Null = no power data.
        /// </summary>
        public PowerData PowerFor(StateFrame f)
        {
            if (f != null && f.Power != null) return f.Power;
            if (latestPower != null && Clock.Now() - latestPowerAt < 5.0) return latestPower;
            return null;
        }

        void Update()
        {
            if (source == null) return;

            // 1. take everything the reader thread has queued
            StateFrame f;
            while (source.TryDequeue(out f))
            {
                buffer.Push(f);
                if (FrameReceived != null) FrameReceived(f);
            }
            if (powerSource != null)
                while (powerSource.TryDequeue(out f))
                    if (f.Power != null) { latestPower = f.Power; latestPowerAt = Clock.Now(); }

            // 2. put a pose on screen: a frozen frame (tests), a reviewed moment, or the interpolated live pose
            ScenePose pose;
            FrameBuffer shown = ShownBuffer;
            if (frozen != null)
            {
                ApplyFrame(frozen, FrameBuffer.ToPose(frozen));
                havePose = true;
            }
            else if (shown.Sample(Clock.Now(), out pose))
            {
                ApplyFrame(shown.Latest, pose);
                havePose = true;
            }

            // 3. health, warning log, and the optional status reply once per second
            fps = Mathf.Lerp(fps, 1f / Mathf.Max(Time.unscaledDeltaTime, 0.0001f), 0.05f);
            health.IsRendering = havePose;
            health.Fps = fps;
            health.Update(source);
            LogHealthTransition();

            if (Time.unscaledTime >= nextStatusTime)
            {
                nextStatusTime = Time.unscaledTime + 1f;
                long ack = buffer.Latest != null ? buffer.Latest.Seq : 0;
                source.SendStatusLine(health.BuildStatusJson(ack));
            }
        }

        /// <summary>Hold the display on one recorded frame (for looking at a given moment). Call Unfreeze to go live again.</summary>
        public void FreezeAt(StateFrame f) { frozen = f; }
        public void Unfreeze() { frozen = null; }

        /// <summary>Adds a line to the health event log (for example "PAUSE pressed").</summary>
        public void LogNote(string note)
        {
            string line = string.Format(CultureInfo.InvariantCulture, "t={0:0.00} s  NOTE: {1}", Time.unscaledTime, note);
            healthEvents.Add(line);
            Debug.Log("EOSAT1 " + line);
            try { File.AppendAllText(eventLogPath, line + "\n"); } catch { }
            if (NoteLogged != null) NoteLogged(note);
        }

        /// <summary>Raised for every note (the session recorder copies them into the live recording).</summary>
        public event System.Action<string> NoteLogged;

        /// <summary>
        /// Puts one frame on screen. Public so the LP tests can drive exactly the same code path
        /// the live display uses.
        /// </summary>
        /// <summary>Physically unrealistic values in the frame on screen (empty = none). See Plausibility.</summary>
        public List<Plausibility.Issue> Unusual { get; private set; } = new List<Plausibility.Issue>();
        StateFrame plausibilityPrev;
        long plausibilitySeq = long.MinValue;
        readonly Dictionary<string, float> unusualLoggedAt = new Dictionary<string, float>();

        /// <summary>Tests that push their own frames through ApplyFrame: forget them, so the next real frame is not
        /// compared with a made-up one (a false "time jump" warning and its chime).</summary>
        public void ResetPlausibility()
        {
            plausibilityPrev = null;
            plausibilitySeq = long.MinValue;
            Unusual = new List<Plausibility.Issue>();
        }

        void CheckPlausibility(StateFrame f)
        {
            if (f.Seq == plausibilitySeq && plausibilityPrev != null && f.SimTimeUtc == plausibilityPrev.SimTimeUtc) return;
            Unusual = Plausibility.Check(f, plausibilityPrev);
            plausibilityPrev = f;
            plausibilitySeq = f.Seq;
            foreach (Plausibility.Issue i in Unusual)
            {
                float at;
                if (unusualLoggedAt.TryGetValue(i.Kind, out at) && Time.unscaledTime - at < 60f) continue;   // once a minute per kind
                unusualLoggedAt[i.Kind] = Time.unscaledTime;
                LogNote("unusual data (seq " + f.Seq + "): " + i);
            }
        }

        public void ApplyFrame(StateFrame latest, ScenePose p)
        {
            CheckPlausibility(latest);
            // spacecraft at the origin, rotated as the simulator says
            spacecraft.position = Vector3.zero;
            spacecraft.rotation = p.Rot;

            if (spacecraftModel != null) spacecraftModel.Apply(latest, p);   // p carries the smoothed wing fractions

            // Earth centre at -position (scaled)
            earth.position = -p.PosKm * kmToUnits;
            earth.localScale = Vector3.one * (2f * EarthScaleRadiusKm * kmToUnits);
            // Earth-fixed -> ECI is a rotation of GMST about the pole. EarthMesh builds the mesh in Earth-fixed axes
            // (Greenwich = local +X, North Pole = local +Y), so this puts every city where the simulator says it is.
            float g = latest.GmstDeg * Mathf.Deg2Rad;
            earth.rotation = AxisConverter.Quat(new Quaternion(0f, 0f, Mathf.Sin(g / 2f), Mathf.Cos(g / 2f)));

            // Sun: light travels from the Sun towards the scene; dimmed in eclipse
            if (sunLight != null)
            {
                sunLight.transform.rotation = Quaternion.LookRotation(-p.SunDir);
                sunLight.intensity = baseSunIntensity * (latest.InEclipse ? 0f : latest.SunFraction);
            }

            // Sun disc: true direction and true apparent size, but placed CLOSE: between the spacecraft and the Earth's
            // surface (80 % of the altitude, ~400 units). Very distant objects get cut off by the camera's depth limits
            // when looked at straight on; this distance is safe in every view. Apparent size is distance-independent,
            // and the camera stays within a few metres of the origin, so the direction error is about 0.3 deg at most.
            // Being nearer than the Earth also means the disc stays visible in eclipse (the team's "where is the Sun" aid);
            // it is dimmed there so it reads as being behind the see-through Earth.
            if (sunDisc != null)
            {
                float altitudeUnits = (p.PosKm.magnitude - EarthScaleRadiusKm) * kmToUnits;
                sunDiscDistance = Mathf.Max(20f, 0.8f * altitudeUnits);
                float radius = sunDiscDistance * Mathf.Tan((float)(SunAngularDiameterDeg * 0.5) * Mathf.Deg2Rad) * sunDiscSizeMultiplier;
                sunDisc.position = p.SunDir * sunDiscDistance;
                sunDisc.localScale = Vector3.one * (2f * radius);

                float sunlitNow = latest.InEclipse ? 0f : latest.SunFraction;
                float brightness = Mathf.Lerp(1f - 0.5f * earthAlphaInEclipse, 1f, sunlitNow);
                if (sunRenderers != null)
                {
                    for (int i = 0; i < sunRenderers.Length; i++)
                    {
                        if (sunRenderers[i] == null) continue;
                        if (!sunRenderers[i].enabled) sunRenderers[i].enabled = true;
                        Color c = sunBaseColors[i] * brightness;
                        c.a = sunBaseColors[i].a;
                        sunRenderers[i].GetPropertyBlock(sunBlock);
                        sunBlock.SetColor(BaseColorId, c);
                        sunBlock.SetColor(ColorId, c);
                        sunRenderers[i].SetPropertyBlock(sunBlock);
                    }
                }
            }

            // See-through Earth: follows the same sunlight fraction as the light, so it fades through the penumbra
            // and is only partly see-through while the data says the spacecraft is in the Earth's shadow.
            if (earthRenderer != null)
            {
                float sunlit = latest.InEclipse ? 0f : latest.SunFraction;
                Color c = earthBaseColor;
                c.a = earthBaseColor.a * Mathf.Lerp(earthAlphaInEclipse, earthAlphaInSunlight, sunlit);
                earthRenderer.GetPropertyBlock(earthBlock);
                earthBlock.SetColor(BaseColorId, c);
                earthBlock.SetColor(ColorId, c);
                earthRenderer.SetPropertyBlock(earthBlock);
            }

            // camera
            if (cameraRig != null)
            {
                cameraRig.Apply(p);
            }
            else if (autoCamera && viewCamera != null)
            {
                Vector3 down = (-p.PosKm).normalized;
                Vector3 side = Vector3.Cross(down, Vector3.up);
                if (side.sqrMagnitude < 0.01f) side = Vector3.Cross(down, Vector3.right);
                side.Normalize();
                viewCamera.transform.position = -down * cameraUpDistance + side * cameraSideDistance;
                viewCamera.transform.LookAt(Vector3.zero, -down);
            }

            // Axis check (turn Gizmos on in the Game view), in ICD smo-vr/1 axes: red = body +X (flight), green = body +Y
            // (wing axis), cyan = body +Z (camera face; -Z in the client's frame). When nadir-pointing, cyan must point at the Earth.
            Debug.DrawRay(Vector3.zero, p.Rot * Vector3.right, Color.red);
            Debug.DrawRay(Vector3.zero, p.Rot * Vector3.forward, Color.green);
            Debug.DrawRay(Vector3.zero, p.Rot * Vector3.up, Color.cyan);

            // live check: angle between the camera face and the direction to Earth's centre
            nadirErrorDeg = Vector3.Angle(p.Rot * Vector3.up, -p.PosKm);
            CheckFrameFlip(latest);

            // what is on screen right now (read by the LP tests)
            ShownStatus s;
            s.WingPy = latest.WingPy.State.ToString();
            s.WingMy = latest.WingMy.State.ToString();
            s.Antenna = latest.Antenna.State.ToString();
            s.Eclipse = latest.InEclipse;
            s.SunIntensity = sunLight != null ? sunLight.intensity : -1f;
            s.Model = spacecraftModel != null ? spacecraftModel.CurrentName : "";
            Shown = s;

            if (PoseApplied != null) PoseApplied(latest, p);
        }

        /// <summary>
        /// A stream read with the wrong body frame looks fine except that, when the data says NADIR, the camera face
        /// points at the sky (about 180 deg from the Earth). Flag it after 10 s so it can be fixed on the Data link page
        /// (body frame nadir / zenith). Only live data is checked; the sample files are known to be +Z nadir.
        /// Only checked in AOCS NOMINAL (Design Day): during DETUMBLE the camera face can point anywhere.
        /// </summary>
        void CheckFrameFlip(StateFrame f)
        {
            bool liveData = source is TcpFrameSource || source is WsFrameSource;
            // only once the attitude control is NOMINAL: in DETUMBLE / SAFE the data may still say NADIR (the target)
            // while the spacecraft tumbles, which is not a frame problem (seen 18-20 Nov 2026)
            bool flippedNow = liveData && frozen == null && f.Pointing == "NADIR" && f.AocsMode == "NOMINAL" && nadirErrorDeg > 150f;
            double now = Clock.Now();
            if (!flippedNow) { flippedSince = -1; FrameLooksFlipped = false; return; }
            if (flippedSince < 0) flippedSince = now;
            FrameLooksFlipped = now - flippedSince > 10.0;
            if (FrameLooksFlipped && !flipNoted)
            {
                flipNoted = true;
                LogNote("the camera face points away from the Earth while the data says NADIR: the stream may use the other body frame (Data link page: body frame)");
            }
        }

        void LogHealthTransition()
        {
            if (health.Level == lastLevel) return;

            double since = source.SecondsSinceLastFrame;
            HealthEvent ev;
            ev.Time = Time.unscaledTime;
            ev.From = lastLevel;
            ev.To = health.Level;
            ev.SecondsSinceLastFrame = since;
            healthTransitions.Add(ev);

            string line = string.Format(CultureInfo.InvariantCulture,
                "t={0:0.00} s  {1} -> {2}  (last frame {3} s ago, frames {4}, bad lines {5})",
                Time.unscaledTime, lastLevel, health.Level,
                double.IsInfinity(since) ? "never" : since.ToString("0.00", CultureInfo.InvariantCulture),
                source.FramesReceived, source.BadLines);
            lastLevel = health.Level;

            healthEvents.Add(line);
            Debug.Log("EOSAT1 health: " + line);
            try { File.AppendAllText(eventLogPath, line + "\n"); } catch { }
        }

        // ------------------------------------------------------------------ desktop overlay (IMGUI debug layer)

        static readonly string[] ViewLabels =
        {
            "Earth behind",
            "Opposite (zenith)",
            "Spacecraft-fixed",
            "Free orbit (drag)",
            "Towards the Sun"
        };

        /// <summary>Width of an optional debug panel docked on the right (the LP test runner sets this while it
        /// draws). The overlay keeps its own buttons and banners clear of it. 0 = no panel.</summary>
        [System.NonSerialized] public float DebugPanelWidth;
        /// <summary>True while that panel is open over the full height of the screen.</summary>
        [System.NonSerialized] public bool DebugPanelExpanded;

        /// <summary>True while the Info readout is open.</summary>
        public bool InfoOpen { get { return showInfo; } }

        /// <summary>Font size of the overlay for the current window height.</summary>
        public static int OverlayFontSize { get { return Mathf.Clamp(Mathf.RoundToInt(Screen.height / 30f), 11, 18); } }
        /// <summary>Y of the row under the Info button (the "Current View" row).</summary>
        public static float OverlaySecondRowY { get { return 10f + OverlayFontSize * 2f + 6f; } }
        public const float CurrentViewBoxWidth = 240f;

        bool showMission;
        bool missionInFrench;
        bool showTechnicalSheet;
        Vector2 missionScroll;

        void DrawMissionMenu(GUIStyle buttonStyle)
        {
            const float buttonWidth = 110f;
            float buttonX = Screen.width - DebugPanelWidth - 10f - 8f - buttonWidth;
            if (GuiSound.Button(new Rect(buttonX, 10f, buttonWidth, 28f), "Mission", buttonStyle))
                showMission = !showMission;

            if (!showMission)
                return;

            float width = Mathf.Min(520f, Screen.width - 20f);
            float height = Mathf.Min(320f, Screen.height - 58f);
            Rect panel = new Rect((Screen.width - width) / 2f, 46f, width, height);

            GUILayout.BeginArea(panel, GUI.skin.box);

            GUILayout.BeginHorizontal();
            GUILayout.Label(missionInFrench ? "Langue" : "Language");
            GUILayout.FlexibleSpace();

            if (GuiSound.LayoutButton("FR", GUILayout.Width(44f)))
                missionInFrench = true;

            if (GuiSound.LayoutButton("EN", GUILayout.Width(44f)))
                missionInFrench = false;

            if (GuiSound.LayoutButton(missionInFrench ? "Fermer" : "Close", GUILayout.Width(68f)))
                showMission = false;

            GUILayout.EndHorizontal();
            GUILayout.Space(8f);

            if (GuiSound.LayoutButton(missionInFrench ? "Présentation" : "Mission briefing"))
                showTechnicalSheet = false;

            if (GuiSound.LayoutButton(missionInFrench ? "Fiche technique" : "Technical sheet"))
                showTechnicalSheet = true;

            GUILayout.Space(10f);

            var textStyle = new GUIStyle(GUI.skin.label);
            textStyle.wordWrap = true;
            textStyle.fontSize = Mathf.Max(12, buttonStyle.fontSize - 1);

            missionScroll = GUILayout.BeginScrollView(missionScroll);
            GUILayout.Label(showTechnicalSheet ? GetTechnicalSheet() : GetMissionBriefing(), textStyle);
            GUILayout.EndScrollView();

            GUILayout.EndArea();
        }

        string GetMissionBriefing()
        {
            if (missionInFrench)
            {
                return "Mission EOSAT-1\n\n"
                    + "Ton objectif est de comprendre comment le satellite s’oriente pendant son orbite. "
                    + "Change de vue pour repérer la Terre et le Soleil autour du satellite, "
                    + "puis observe ce qui change lorsqu’il passe dans l’ombre de la Terre.\n\n"
                    + "Utilise Pause pour examiner un moment précis, puis Replay pour reprendre "
                    + "l’observation depuis le début.";
            }

            return "EOSAT-1 Mission\n\n"
                + "Your objective is to understand how the spacecraft is oriented as it orbits Earth. "
                + "Switch views to locate Earth and the Sun relative to the spacecraft, "
                + "then observe what changes as it enters Earth's shadow.\n\n"
                + "Use Pause to examine a specific moment, then Replay to start your observation again.";
        }

        string GetTechnicalSheet()
        {
            if (missionInFrench)
            {
                return "EOSAT-1 · Fiche technique\n\n"
                    + "Source — Télémétrie enregistrée (CSV)\n"
                    + "Caméra — 5 points de vue\n"
                    + "Vitesse de lecture — 0,25× à 4×\n\n"
                    + "Commandes\n"
                    + "Vues 1 à 5 — Changer de point de vue.\n"
                    + "Pause / Reprendre (P) — Mettre en pause ou reprendre au même moment.\n"
                    + "Replay (R) — Relancer la lecture depuis le début.\n"
                    + "Previous (←) — Aller au point enregistré précédent.\n"
                    + "Next (→) — Aller au point enregistré suivant.\n"
                    + "Slower (↓) — Passer à la vitesse inférieure.\n"
                    + "Faster (↑) — Passer à la vitesse supérieure.";
            }

            return "EOSAT-1 · Technical sheet\n\n"
                + "Source — Recorded telemetry (CSV)\n"
                + "Camera — 5 viewpoints\n"
                + "Playback speed — 0.25× to 4×\n\n"
                + "Controls\n"
                + "Views 1–5 — Switch camera views.\n"
                + "Pause / Resume (P) — Pause or pick up where you left off.\n"
                + "Replay (R) — Restart playback from the beginning.\n"
                + "Previous (←) — Go to the previous recorded point.\n"
                + "Next (→) — Go to the next recorded point.\n"
                + "Slower (↓) — Step down one playback speed.\n"
                + "Faster (↑) — Step up one playback speed.";
        }

        void OnGUI()
        {
            if (source == null || hideInterfaceFor2D || XrSession.DesktopOverlayHidden) return;
            if (VrInterface.CoversDesktopOverlay) return;     // the start page / tutorial / a question is open

            Event e = Event.current;
            if (e != null && e.type == EventType.KeyDown && e.keyCode == KeyCode.I)
            {
                showInfo = !showInfo;
                e.Use();
            }

            int fs = OverlayFontSize;   // smaller text in a small Game view
            bool alarm = health.Level == HealthLevel.Stale || health.Level == HealthLevel.BadData || health.Level == HealthLevel.Disconnected;
            bool notOk = health.Level != HealthLevel.Ok;
            bool jammed = Shown.Antenna == "Jammed";

            // 1. soft amber tint: the spacecraft stays visible
            if (alarm)
            {
                Color previousColor = GUI.color;
                GUI.color = new Color(1f, 0.72f, 0.32f, 0.12f);
                GUI.DrawTexture(new Rect(0f, 0f, Screen.width, Screen.height), Texture2D.whiteTexture);
                GUI.color = previousColor;
            }

            // 2. text banners (always visible, even with the Info panel closed). Centred in the part of the
            //    screen that an open debug panel does not cover, so the panel can never hide them.
            var banner = new GUIStyle(GUI.skin.label);
            banner.fontSize = fs;
            banner.fontStyle = FontStyle.Bold;
            banner.alignment = TextAnchor.MiddleCenter;
            banner.wordWrap = true;
            banner.normal.textColor = WarnTextColor;
            float freeWidth = Screen.width - (DebugPanelExpanded ? DebugPanelWidth + 10f : 0f);
            float bw = Mathf.Min(Mathf.Min(Screen.width * 0.6f, 760f), freeWidth - 20f);
            float bh = fs * 2.6f;
            float bx = (freeWidth - bw) * 0.5f;
            float by = OverlaySecondRowY + 24f + 8f;
            if (notOk)
            {
                GUI.DrawTexture(new Rect(bx, by, bw, bh), panelTexture);
                GUI.Label(new Rect(bx, by, bw, bh), "DATA WARNING: " + health.Message, banner);
                by += bh + 4f;
            }
            if (jammed)
            {
                GUI.DrawTexture(new Rect(bx, by, bw, bh), panelTexture);
                GUI.Label(new Rect(bx, by, bw, bh), "ANTENNA JAMMED - not fully deployed", banner);
            }

            // 3. the Info button, and the panel it opens
            var btn = new GUIStyle(GUI.skin.button);
            btn.fontSize = fs;
            string label = (showInfo ? "Hide info" : "Info") + (notOk ? "   ! " + health.Level : "");
            Color savedBg = GUI.backgroundColor;
            GUI.backgroundColor = notOk ? new Color(1f, 0.6f, 0.3f) : Color.white;
            float btnH = fs * 2f;
            if (GuiSound.Button(new Rect(10f, 10f, Mathf.Max(120f, fs * 14f), btnH), label, btn))
                showInfo = !showInfo;
            GUI.backgroundColor = savedBg;

            DrawMissionMenu(btn);

            // 4. name of the active view, under the Info button
            if (!showInfo && cameraRig != null)
            {
                int viewIndex = cameraRig.CurrentIndex;
                if (viewIndex >= 0 && viewIndex < ViewLabels.Length)
                    GUI.Box(new Rect(10f, OverlaySecondRowY, CurrentViewBoxWidth, 24f), "Current View: " + ViewLabels[viewIndex]);
            }

            if (!showInfo) return;

            var sb = new StringBuilder();
            sb.AppendLine("Source: " + source.Description + (source.Connected ? "   [connected]" : "   [NOT connected]")
                + (!source.Connected && !string.IsNullOrEmpty(source.LastError) ? "  (" + source.LastError + ")" : ""));

            StateFrame L = CurrentFrame;
            if (L != null)
            {
                sb.AppendLine("seq " + L.Seq + "   sim " + L.SimTimeUtc.ToString("HH:mm:ss") + "   met " + L.MetS.ToString("0") + " s   AOCS " + L.AocsMode
                    + (frozen != null ? "   [FROZEN]" : ""));
                sb.AppendLine("eclipse " + L.InEclipse + "   wing +Y " + L.WingPy.State + " " + L.WingPy.Fraction.ToString("0.00")
                    + "   wing -Y " + L.WingMy.State + " " + L.WingMy.Fraction.ToString("0.00")
                    + "   antenna " + L.Antenna.State);
                if (spacecraftModel != null) sb.AppendLine("model shown: " + spacecraftModel.CurrentName);
                double belowLat, belowLon;
                EarthMesh.PointBelow(L.PosEciKm, L.GmstDeg, earthMesh == null || earthMesh.wgs84Shape, out belowLat, out belowLon);
                sb.AppendLine("over the Earth at lat " + belowLat.ToString("0.00", CultureInfo.InvariantCulture)
                    + ", lon " + belowLon.ToString("0.00", CultureInfo.InvariantCulture) + "   (+ = north / east; check against a map)");
                if (sunDisc != null)
                {
                    Camera mc = cameraRig != null && cameraRig.cam != null ? cameraRig.cam : Camera.main;
                    sb.AppendLine("Sun disc " + sunDiscDistance.ToString("0") + " units away, size x" + sunDiscSizeMultiplier.ToString("0.#")
                        + "   camera '" + (mc != null ? mc.name : "?") + "' draws to " + (mc != null ? mc.farClipPlane.ToString("0") : "?"));
                }
                sb.AppendLine("camera face vs Earth: " + nadirErrorDeg.ToString("0.0") + " deg   (about 0 once nadir-pointing)");
            }
            sb.AppendLine("frames " + source.FramesReceived + "   bad lines " + source.BadLines
                + "   snaps " + buffer.SnapCount + "   duplicates ignored " + buffer.DuplicateCount);
            sb.AppendLine("health: " + health.Level + " - " + health.Message
                + "   status word " + health.StatusWord + " (0x" + health.StatusWord.ToString("X4") + ")");
            sb.AppendLine("fps " + fps.ToString("0"));
            if (!string.IsNullOrEmpty(source.LastError)) sb.AppendLine("last error: " + source.LastError);
            int from = Mathf.Max(0, healthEvents.Count - 3);
            for (int i = from; i < healthEvents.Count; i++) sb.AppendLine("event: " + healthEvents[i]);

            var style = new GUIStyle(GUI.skin.label);
            style.fontSize = fs;
            style.wordWrap = true;
            style.normal.textColor = health.Level == HealthLevel.Ok ? OkTextColor : WarnTextColor;

            float maxWidth = Screen.width - DebugPanelWidth - (DebugPanelWidth > 0f ? 30f : 20f);   // clear of a debug panel on the right
            float width = Mathf.Min(1100f, maxWidth);
            string text = sb.ToString();
            float height = style.CalcHeight(new GUIContent(text), width) + 6f;
            float top = 10f + btnH + 6f;

            // dark panel behind the text keeps the contrast high whatever is behind it (DC25)
            GUI.DrawTexture(new Rect(5f, top, width + 10f, height + 4f), panelTexture);
            GUI.Label(new Rect(10f, top + 2f, width, height), text, style);
        }

        void OnDestroy()
        {
            if (source != null) source.Dispose();
            if (powerSource != null) powerSource.Dispose();
            if (Requests != null) Requests.Dispose();
        }
    }
}
