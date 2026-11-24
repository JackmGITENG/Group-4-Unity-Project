using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;

namespace EOSAT1
{
    /// <summary>
    /// All controller input in one place, plus keyboard stand-ins so the same code can be exercised at a desk.
    ///
    /// Every binding uses the GENERIC XR usages ({MenuButton}, {PrimaryButton}, {SecondaryButton}, {TriggerButton},
    /// {GripButton}, {Primary2DAxis}, {Primary2DAxisClick}) and never an Oculus-only control path, so the same
    /// actions work with every OpenXR interaction profile enabled for Windows: Oculus Touch (Quest 2), Meta Quest
    /// Touch Plus / Pro (Quest 3 / Pro), Valve Index, HTC Vive, Windows Mixed Reality / HP Reverb G2 and the
    /// Khronos Simple Controller. Quest 2 buttons are exactly as before.
    ///
    ///   Controller (Quest names; other controllers in brackets)          Keyboard stand-in
    /// Layout (24 Nov 2026): the LEFT hand flies the viewer, the RIGHT hand works the menu, and the menu being
    /// open changes nothing on the sticks or the grips.
    ///   left Menu button (Vive / WMR: Menu; Index: System),             Tab
    ///     or Y (Index: B), or a click of the left stick / trackpad
    ///   left stick: left / right = round the spacecraft,                 H / K (left / right), U / J (up / down)
    ///     up / down = closer / further
    ///   left trigger held: left stick up / down goes over / under        Left Shift
    ///   right stick: moves the menu highlight                            [ / ] (left / right), PageUp / PageDown
    ///   A  (right, lower button)                                         Space
    ///   B  (right, upper button)                                         Backspace
    ///   X  (left, lower button)                                          N
    ///   left grip / right grip: previous / next view                     , / .
    ///   right stick click                                                Home
    ///   in the menu: right stick or laser + A or trigger + B             W A S D + Enter + Esc
    /// The world-space "Menu" buttons (under the status panel and on the left wrist) open the menu with the laser
    /// pointer, for controllers that have none of the buttons above (hand tracking, Khronos Simple Controller).
    ///
    /// It also sets up Unity's UI input (EventSystem + InputSystemUIInputModule) so that world-space panels
    /// work with the mouse, with the right controller's ray + trigger, and with stick + A / B navigation.
    /// </summary>
    public class VrInput
    {
        public readonly InputAction MenuButton, A, B, X, LeftGrip, RightGrip, RightStickClick, LeftStick, RightStick, LeftTrigger, RightTrigger;
        readonly InputActionAsset asset;      // the UI module can only refer to actions that belong to an asset
        readonly InputActionMap controls, ui;
        readonly InputAction point, click, trackedPosition, trackedRotation, move, submit, cancel, scroll;

        public VrInput()
        {
            asset = ScriptableObject.CreateInstance<InputActionAsset>();
            asset.name = "EOSAT1 input (made in code)";
            controls = asset.AddActionMap("EOSAT1 controls");
            MenuButton = Button(controls, "Menu", "<XRController>{LeftHand}/{MenuButton}", "<XRController>{LeftHand}/menuButton",
                "<XRController>{LeftHand}/{SecondaryButton}", "<XRController>{LeftHand}/{Primary2DAxisClick}", "<Keyboard>/tab");
            A = Button(controls, "A", "<XRController>{RightHand}/{PrimaryButton}", "<Keyboard>/space");
            B = Button(controls, "B", "<XRController>{RightHand}/{SecondaryButton}", "<Keyboard>/backspace");
            X = Button(controls, "X", "<XRController>{LeftHand}/{PrimaryButton}", "<Keyboard>/n");
            LeftGrip = Button(controls, "Left grip", "<XRController>{LeftHand}/{GripButton}", "<Keyboard>/comma");
            RightGrip = Button(controls, "Right grip", "<XRController>{RightHand}/{GripButton}", "<Keyboard>/period");
            RightStickClick = Button(controls, "Right stick click", "<XRController>{RightHand}/{Primary2DAxisClick}", "<Keyboard>/home");
            LeftTrigger = Button(controls, "Left trigger", "<XRController>{LeftHand}/{TriggerButton}", "<Keyboard>/leftShift");
            // the laser's "click" (VrLaser); hand tracking: pinch
            RightTrigger = Button(controls, "Right trigger", "<XRController>{RightHand}/{TriggerButton}", "<XRController>{RightHand}/{PointerActivated}");

            LeftStick = controls.AddAction("Left stick", InputActionType.Value, expectedControlLayout: "Vector2");
            LeftStick.AddBinding("<XRController>{LeftHand}/{Primary2DAxis}");
            LeftStick.AddCompositeBinding("2DVector")
                .With("Up", "<Keyboard>/u").With("Down", "<Keyboard>/j").With("Left", "<Keyboard>/h").With("Right", "<Keyboard>/k");

            RightStick = controls.AddAction("Right stick", InputActionType.Value, expectedControlLayout: "Vector2");
            RightStick.AddBinding("<XRController>{RightHand}/{Primary2DAxis}");
            RightStick.AddCompositeBinding("2DVector")
                .With("Up", "<Keyboard>/pageUp").With("Down", "<Keyboard>/pageDown").With("Left", "<Keyboard>/leftBracket").With("Right", "<Keyboard>/rightBracket");

            ui = asset.AddActionMap("EOSAT1 UI");
            point = ui.AddAction("Point", InputActionType.PassThrough, "<Mouse>/position", expectedControlLayout: "Vector2");
            click = ui.AddAction("Click", InputActionType.PassThrough, expectedControlLayout: "Button");
            click.AddBinding("<Mouse>/leftButton");
            // the controller ray and trigger are handled by VrLaser, not by the UI module (it did not react in
            // the headset); leaving them out here also means one trigger pull can never click twice
            scroll = ui.AddAction("Scroll", InputActionType.PassThrough, "<Mouse>/scroll", expectedControlLayout: "Vector2");
            trackedPosition = ui.AddAction("Tracked position", InputActionType.PassThrough, "<XRController>{RightHand}/pointerPosition", expectedControlLayout: "Vector3");
            trackedRotation = ui.AddAction("Tracked rotation", InputActionType.PassThrough, "<XRController>{RightHand}/pointerRotation", expectedControlLayout: "Quaternion");
            move = ui.AddAction("Move", InputActionType.PassThrough, expectedControlLayout: "Vector2");
            // only the right stick moves the menu highlight: the left stick always moves the viewer round the
            // spacecraft (see VrInterface.ReadControllers), also while the menu is open
            move.AddBinding("<XRController>{RightHand}/{Primary2DAxis}");
            move.AddCompositeBinding("2DVector")
                .With("Up", "<Keyboard>/w").With("Down", "<Keyboard>/s").With("Left", "<Keyboard>/a").With("Right", "<Keyboard>/d");
            submit = ui.AddAction("Submit", InputActionType.Button);
            submit.AddBinding("<XRController>{RightHand}/{PrimaryButton}");
            submit.AddBinding("<Keyboard>/enter");
            cancel = ui.AddAction("Cancel", InputActionType.Button);
            cancel.AddBinding("<XRController>{RightHand}/{SecondaryButton}");
            cancel.AddBinding("<Keyboard>/escape");

            controls.Enable();
            ui.Enable();
        }

        /// <summary>
        /// The XR controllers the Input System sees right now, e.g. "Oculus Touch Controller (L, R)": shown on the Info
        /// page and written to the session log, so a test sheet can record which interaction profile the runtime chose.
        /// </summary>
        public static string ControllerSummary()
        {
            var names = new System.Collections.Generic.List<string>();
            foreach (InputDevice d in InputSystem.devices)
            {
                if (!(d is UnityEngine.InputSystem.XR.XRController)) continue;
                string side = UnityEngine.InputSystem.Utilities.ReadOnlyArrayExtensions.Contains(d.usages, UnityEngine.InputSystem.CommonUsages.LeftHand) ? "L"
                    : UnityEngine.InputSystem.Utilities.ReadOnlyArrayExtensions.Contains(d.usages, UnityEngine.InputSystem.CommonUsages.RightHand) ? "R" : "?";
                string n = string.IsNullOrEmpty(d.displayName) ? d.layout : d.displayName;
                names.Add(n + " (" + side + ")");
            }
            return names.Count == 0 ? "" : string.Join(", ", names);
        }

        static InputAction Button(InputActionMap map, string name, params string[] paths)
        {
            InputAction a = map.AddAction(name, InputActionType.Button);
            foreach (string p in paths) a.AddBinding(p);
            return a;
        }

        public void Dispose()
        {
            asset.Disable();
            Object.Destroy(asset);
        }

        /// <summary>
        /// Makes sure there is exactly one EventSystem and that it uses these UI actions.
        /// 'trackingOrigin' is the VR rig (controller poses are relative to it); null on the desktop.
        /// </summary>
        public EventSystem SetUpEventSystem(Transform trackingOrigin)
        {
            EventSystem es = Object.FindAnyObjectByType<EventSystem>();
            if (es == null) es = new GameObject("EventSystem").AddComponent<EventSystem>();

            var old = es.GetComponent<StandaloneInputModule>();
            if (old != null) Object.Destroy(old);
            var module = es.GetComponent<InputSystemUIInputModule>();
            if (module == null) module = es.gameObject.AddComponent<InputSystemUIInputModule>();

            module.UnassignActions();
            module.point = InputActionReference.Create(point);
            module.leftClick = InputActionReference.Create(click);
            module.scrollWheel = InputActionReference.Create(scroll);
            // no tracked-device pointer in the UI module: the laser is VrLaser
            module.move = InputActionReference.Create(move);
            module.submit = InputActionReference.Create(submit);
            module.cancel = InputActionReference.Create(cancel);
            module.xrTrackingOrigin = trackingOrigin;
            module.moveRepeatDelay = 0.45f;
            module.moveRepeatRate = 0.18f;
            module.deselectOnBackgroundClick = false;
            module.pointerBehavior = UIPointerBehavior.SingleMouseOrPenButMultiTouchAndTrack;
            return es;
        }

        // ------------------------------------------------------------------ stick "flicks"

        /// <summary>
        /// Turns a held stick into single steps: Flick returns -1 / +1 once when the stick is pushed past 0.7
        /// on that axis, and not again until it has come back below 0.35. One push, one step.
        /// </summary>
        public class Flicker
        {
            bool armedX = true, armedY = true;

            public int FlickX(Vector2 stick) { return Flick(stick.x, Mathf.Abs(stick.y), ref armedX); }
            public int FlickY(Vector2 stick) { return Flick(stick.y, Mathf.Abs(stick.x), ref armedY); }

            static int Flick(float v, float other, ref bool armed)
            {
                float m = Mathf.Abs(v);
                if (m < 0.35f) { armed = true; return 0; }
                if (armed && m > 0.7f && m > other)
                {
                    armed = false;
                    return v > 0f ? 1 : -1;
                }
                return 0;
            }
        }
    }
}
