using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR;
using UnityEngine.XR.Management;

namespace EOSAT1
{
    /// <summary>
    /// Starts the headset (OpenXR, through Quest Link / Air Link on a Windows PC) and builds the VR rig:
    ///
    ///     VR Rig            moved by CameraRig to choose the viewpoint; never moved by head tracking
    ///       ├─ Main Camera  follows the headset (position and rotation inside the rig)
    ///       ├─ Left Hand    follows the left controller (aim pose)
    ///       └─ Right Hand   follows the right controller (aim pose), with the pointing ray
    ///
    /// XR is started here, not by "Initialize XR on Startup", so that when no headset is found the app simply
    /// carries on as the desktop view (DC19) with no errors.
    ///
    /// For development without a headset there is a simulated mode (menu EOSAT1 > Dev, or the command line
    /// switch -simvr): the rig is built the same way, the head is turned with the right mouse button and the
    /// right hand points where the mouse is. Everything except the real tracking can be checked that way.
    /// Command line switch -desktop skips the headset on purpose.
    /// </summary>
    [DefaultExecutionOrder(-100)]   // decide the mode before the other scripts start
    public class XrSession : MonoBehaviour
    {
        public enum Mode { Deciding, Desktop, Headset, SimulatedHeadset }

        public static XrSession Instance { get; private set; }

        /// <summary>Editor preference behind the menu EOSAT1 > Dev > Simulate headset.</summary>
        public const string SimulatePrefKey = "EOSAT1.SimulateHeadset";

        /// <summary>Set before Play (Editor menu) or by -simvr: build the rig without a headset.</summary>
        public static bool SimulateRequested;

        /// <summary>
        /// Simulated headset only: the desktop buttons (view buttons, Info, playback bar, LP tests) are drawn on top of
        /// the Game view and would cover the VR panels, so they are hidden there. F1 shows / hides them again.
        /// A real headset never sees them (they are drawn on the PC monitor only).
        /// </summary>
        public static bool DesktopOverlayHidden
        {
            get { return Instance != null && Instance.CurrentMode == Mode.SimulatedHeadset && !showOverlayInSim; }
        }
        static bool showOverlayInSim;

        /// <summary>True when the view is a headset view (real or simulated): the rig exists and the VR interface is used.</summary>
        public static bool HeadsetLike
        {
            get { return Instance != null && (Instance.CurrentMode == Mode.Headset || Instance.CurrentMode == Mode.SimulatedHeadset); }
        }

        [Tooltip("The camera that becomes the headset view. Leave empty to use the Main Camera.")]
        public Camera headCamera;
        [Tooltip("Untick to always run as the desktop view.")]
        public bool tryHeadset = true;
        [Tooltip("Unlit material for the controller rays (created by EOSAT1 > Project > Apply project layout).")]
        public Material lineMaterial;
        [Tooltip("Transparent black unlit material for the comfort fade.")]
        public Material fadeMaterial;
        [Tooltip("Length of the pointing ray drawn from the right controller (m).")]
        public float rayLength = 3f;

        public Mode CurrentMode { get; private set; }
        /// <summary>Why this mode was chosen, in plain words (shown in the Info readout).</summary>
        public string ModeNote { get; private set; }
        public Transform Rig { get; private set; }
        public Transform Head { get; private set; }
        public Transform LeftHand { get; private set; }
        public Transform RightHand { get; private set; }
        public LineRenderer RightRay { get; private set; }

        /// <summary>Raised once, when the mode has been decided (after the rig exists in headset modes).</summary>
        public event Action<Mode> ModeDecided;

        bool subsystemsStarted;
        bool loaderInitialisedHere;
        Renderer fadeRenderer;
        MaterialPropertyBlock fadeBlock;
        float fadeAlpha;
        Coroutine blink;
        float simYaw, simPitch;
        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");

        void Awake()
        {
            Instance = this;
            CurrentMode = Mode.Deciding;
            ModeNote = "starting";
            if (headCamera == null) headCamera = Camera.main;
        }

        IEnumerator Start()
        {
            bool simulate = SimulateRequested || HasArg("-simvr");
#if UNITY_EDITOR
            simulate |= UnityEditor.EditorPrefs.GetBool(SimulatePrefKey, false);
#endif
            if (!tryHeadset || HasArg("-desktop"))
            {
                Decide(simulate ? Mode.SimulatedHeadset : Mode.Desktop, "headset not requested");
                yield break;
            }

            XRGeneralSettings settings = XRGeneralSettings.Instance;
            XRManagerSettings manager = settings != null ? settings.Manager : null;
            if (manager == null)
            {
                Decide(simulate ? Mode.SimulatedHeadset : Mode.Desktop, "XR is not set up in this build");
                yield break;
            }

            if (simulate)
            {
                Decide(Mode.SimulatedHeadset, "simulated headset (mouse)");
                yield break;
            }

            // Start the XR loader step by step, so that a failure inside the plug-in (no OpenXR runtime
            // installed, a missing library...) ends up as the desktop view and not as a stopped start-up.
            string failure = null;
            if (manager.activeLoader == null)
            {
                IEnumerator init = manager.InitializeLoader();
                while (true)
                {
                    bool more;
                    try { more = init.MoveNext(); }
                    catch (Exception e) { failure = e.GetType().Name + ": " + e.Message; break; }
                    if (!more) break;
                    yield return init.Current;
                }
                loaderInitialisedHere = manager.activeLoader != null;
            }
            if (manager.activeLoader == null)
            {
                Decide(Mode.Desktop, failure != null
                    ? "XR could not start (" + failure + ")"
                    : "no headset found (is the PC link running - Quest Link / Air Link, Steam Link or SteamVR - and the headset connected?)");
                yield break;
            }

            try
            {
                manager.StartSubsystems();
                subsystemsStarted = true;
            }
            catch (Exception e)
            {
                Decide(Mode.Desktop, "XR could not start (" + e.GetType().Name + ": " + e.Message + ")");
                yield break;
            }

            // floor-level tracking origin when the runtime offers it (the rig maths works with either)
            var inputs = new List<XRInputSubsystem>();
            SubsystemManager.GetSubsystems(inputs);
            foreach (XRInputSubsystem s in inputs) s.TrySetTrackingOriginMode(TrackingOriginModeFlags.Floor);

            // which runtime and which headset: written to the log and shown on the Info page (test sheet evidence)
            string runtime = "";
            try { runtime = UnityEngine.XR.OpenXR.OpenXRRuntime.name + " " + UnityEngine.XR.OpenXR.OpenXRRuntime.version; } catch (Exception) { }
            string hmd = "";
            var hmds = new List<UnityEngine.XR.InputDevice>();
            InputDevices.GetDevicesWithCharacteristics(InputDeviceCharacteristics.HeadMounted, hmds);
            if (hmds.Count > 0) hmd = hmds[0].name;
            Decide(Mode.Headset, "headset running (OpenXR" + (runtime.Length > 0 ? ", runtime " + runtime : "") + (hmd.Length > 0 ? ", " + hmd : "") + ")");
        }

        static bool HasArg(string name)
        {
            foreach (string a in Environment.GetCommandLineArgs())
                if (string.Equals(a, name, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        void Decide(Mode mode, string note)
        {
            CurrentMode = mode;
            ModeNote = note;
            if (mode == Mode.Headset || mode == Mode.SimulatedHeadset) BuildRig(mode == Mode.Headset);
            Debug.Log("EOSAT1 view mode: " + mode + " - " + note);
            if (ModeDecided != null) ModeDecided(mode);
        }

        // ------------------------------------------------------------------ rig

        void BuildRig(bool tracked)
        {
            Rig = new GameObject("VR Rig").transform;

            Head = headCamera.transform;
            Head.SetParent(Rig, false);
            Head.localPosition = new Vector3(0f, 1.6f, 0f);   // replaced by tracking on the first tracked frame
            Head.localRotation = Quaternion.identity;
            if (tracked) AddPoseDriver(Head.gameObject, "<XRHMD>/centerEyePosition", "<XRHMD>/centerEyeRotation");

            LeftHand = MakeHand("Left Hand", "{LeftHand}", tracked, false);
            RightHand = MakeHand("Right Hand", "{RightHand}", tracked, true);
            if (!tracked)
            {
                LeftHand.localPosition = new Vector3(-0.2f, 1.2f, 0.3f);
                RightHand.localPosition = new Vector3(0.2f, 1.2f, 0.3f);
            }

            // comfort fade: a black sheet just in front of the eyes, invisible unless a blink is running
            if (fadeMaterial != null)
            {
                GameObject q = GameObject.CreatePrimitive(PrimitiveType.Quad);
                q.name = "Comfort Fade";
                Destroy(q.GetComponent<Collider>());
                q.transform.SetParent(Head, false);
                q.transform.localPosition = new Vector3(0f, 0f, 0.08f);
                q.transform.localScale = new Vector3(2f, 2f, 1f);
                fadeRenderer = q.GetComponent<Renderer>();
                fadeRenderer.sharedMaterial = fadeMaterial;
                fadeRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                fadeRenderer.receiveShadows = false;
                fadeRenderer.enabled = false;
                fadeBlock = new MaterialPropertyBlock();
            }
        }

        Transform MakeHand(string name, string hand, bool tracked, bool withRay)
        {
            var go = new GameObject(name);
            go.transform.SetParent(Rig, false);
            if (tracked)
                AddPoseDriver(go, "<XRController>" + hand + "/pointerPosition", "<XRController>" + hand + "/pointerRotation");

            // a small marker where the controller is, so the hand is visible in the headset
            GameObject tip = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            tip.name = "Marker";
            Destroy(tip.GetComponent<Collider>());
            tip.transform.SetParent(go.transform, false);
            tip.transform.localScale = Vector3.one * 0.03f;
            Renderer tr = tip.GetComponent<Renderer>();
            if (lineMaterial != null) tr.sharedMaterial = lineMaterial;
            tr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

            if (withRay)
            {
                var lr = go.AddComponent<LineRenderer>();
                lr.useWorldSpace = false;
                lr.positionCount = 2;
                lr.SetPosition(0, Vector3.zero);
                lr.SetPosition(1, Vector3.forward * rayLength);
                lr.startWidth = 0.004f;
                lr.endWidth = 0.001f;
                lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                lr.receiveShadows = false;
                if (lineMaterial != null) lr.sharedMaterial = lineMaterial;
                RightRay = lr;
            }
            return go.transform;
        }

        static void AddPoseDriver(GameObject go, string positionPath, string rotationPath)
        {
            var driver = go.AddComponent<UnityEngine.InputSystem.XR.TrackedPoseDriver>();
            driver.trackingType = UnityEngine.InputSystem.XR.TrackedPoseDriver.TrackingType.RotationAndPosition;
            driver.updateType = UnityEngine.InputSystem.XR.TrackedPoseDriver.UpdateType.UpdateAndBeforeRender;
            driver.positionInput = new InputActionProperty(new InputAction(go.name + " position", InputActionType.Value, positionPath, expectedControlType: "Vector3"));
            driver.rotationInput = new InputActionProperty(new InputAction(go.name + " rotation", InputActionType.Value, rotationPath, expectedControlType: "Quaternion"));
        }

        // ------------------------------------------------------------------ simulated headset (development)

        void Update()
        {
            if (CurrentMode != Mode.SimulatedHeadset || Head == null) return;
            Keyboard kb = Keyboard.current;
            if (kb != null && kb.f1Key.wasPressedThisFrame) showOverlayInSim = !showOverlayInSim;
            if (kb != null)
            {
                // keyboard look (laptops without a mouse): T / G look up / down, Z / C look left / right
                float step = 60f * Time.unscaledDeltaTime;
                if (kb.tKey.isPressed) simPitch = Mathf.Clamp(simPitch - step, -85f, 85f);
                if (kb.gKey.isPressed) simPitch = Mathf.Clamp(simPitch + step, -85f, 85f);
                if (kb.zKey.isPressed) simYaw -= step;
                if (kb.cKey.isPressed) simYaw += step;
            }
            Mouse mouse = Mouse.current;
            if (mouse == null) return;

            if (mouse.rightButton.isPressed)
            {
                Vector2 d = mouse.delta.ReadValue();
                simYaw += d.x * 0.15f;
                simPitch = Mathf.Clamp(simPitch - d.y * 0.15f, -85f, 85f);
            }
            Head.localRotation = Quaternion.Euler(simPitch, simYaw, 0f);

            // right hand: just below and to the right of the head, pointing where the mouse is
            Ray ray = headCamera.ScreenPointToRay(mouse.position.ReadValue());
            RightHand.position = Head.position + Head.rotation * new Vector3(0.15f, -0.25f, 0.2f);
            Vector3 target = ray.origin + ray.direction * 2f;
            RightHand.rotation = Quaternion.LookRotation((target - RightHand.position).normalized, Head.up);
            LeftHand.position = Head.position + Head.rotation * new Vector3(-0.15f, -0.25f, 0.2f);
            LeftHand.rotation = Head.rotation;
        }

        void OnGUI()
        {
            if (CurrentMode != Mode.SimulatedHeadset) return;
            var s = new GUIStyle(GUI.skin.label) { fontSize = 13 };
            s.normal.textColor = new Color(1f, 1f, 1f, 0.8f);
            GUI.Label(new Rect(10f, Screen.height - 26f, 1000f, 22f),
                "Simulated headset - Tab: VR menu   W/A/S/D + Enter: move and press in the menu   Esc: back   right mouse or T/G/Z/C: look   F1: "
                + (showOverlayInSim ? "hide" : "show") + " the desktop buttons", s);
        }

        // ------------------------------------------------------------------ comfort fade

        /// <summary>
        /// Fades the view to black, runs the action (for example a jump to another viewpoint) while it is dark,
        /// and fades back in. A jump seen through a short blink is far more comfortable than a visible sweep.
        /// On the desktop the action runs at once.
        /// </summary>
        public void Blink(Action whileDark)
        {
            if (!HeadsetLike || fadeRenderer == null || !isActiveAndEnabled)
            {
                if (whileDark != null) whileDark();
                return;
            }
            if (blink != null)
            {
                // a blink is already running: do this one's action now, under the same blink
                if (whileDark != null) whileDark();
                return;
            }
            blink = StartCoroutine(BlinkRoutine(whileDark));
        }

        IEnumerator BlinkRoutine(Action whileDark)
        {
            const float outTime = 0.10f, inTime = 0.18f;
            for (float t = 0f; t < outTime; t += Time.unscaledDeltaTime) { SetFade(t / outTime); yield return null; }
            SetFade(1f);
            if (whileDark != null) whileDark();
            yield return null;
            for (float t = 0f; t < inTime; t += Time.unscaledDeltaTime) { SetFade(1f - t / inTime); yield return null; }
            SetFade(0f);
            blink = null;
        }

        void SetFade(float alpha)
        {
            fadeAlpha = Mathf.Clamp01(alpha);
            fadeRenderer.enabled = fadeAlpha > 0.001f;
            fadeRenderer.GetPropertyBlock(fadeBlock);
            fadeBlock.SetColor(BaseColorId, new Color(0f, 0f, 0f, fadeAlpha));
            fadeRenderer.SetPropertyBlock(fadeBlock);
        }

        // ------------------------------------------------------------------ shutdown

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
            XRGeneralSettings settings = XRGeneralSettings.Instance;
            XRManagerSettings manager = settings != null ? settings.Manager : null;
            if (manager == null) return;
            if (subsystemsStarted) manager.StopSubsystems();
            if (loaderInitialisedHere && manager.activeLoader != null) manager.DeinitializeLoader();
        }
    }
}
