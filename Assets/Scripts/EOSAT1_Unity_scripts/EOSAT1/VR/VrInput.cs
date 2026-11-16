using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;

namespace EOSAT1
{
    /// <summary>
    /// All controller input in one place (Quest 2 Touch controllers through OpenXR), plus keyboard stand-ins so
    /// the same code can be exercised at a desk.
    ///
    ///   Controller                    Keyboard stand-in (desktop / simulated headset)
    ///   left Menu button, or Y        Tab
    ///   left stick                    H / K (left / right), U / J (up / down)
    ///   right stick                   [ / ] (left / right), PageUp / PageDown (up / down)
    ///   A  (right, lower button)      Space
    ///   B  (right, upper button)      Backspace
    ///   X  (left, lower button)       N
    ///   left grip / right grip        , / .
    ///   right stick click             Home
    ///   in the menu: stick + A + B    W A S D + Enter + Esc
    ///
    /// It also sets up Unity's UI input (EventSystem + InputSystemUIInputModule) so that world-space panels
    /// work with the mouse, with the right controller's ray + trigger, and with stick + A / B navigation.
    /// </summary>
    public class VrInput
    {
        public readonly InputAction MenuButton, A, B, X, LeftGrip, RightGrip, RightStickClick, LeftStick, RightStick;
        readonly InputActionAsset asset;      // the UI module can only refer to actions that belong to an asset
        readonly InputActionMap controls, ui;
        readonly InputAction point, click, trackedPosition, trackedRotation, move, submit, cancel, scroll;

        public VrInput()
        {
            asset = ScriptableObject.CreateInstance<InputActionAsset>();
            asset.name = "EOSAT1 input (made in code)";
            controls = asset.AddActionMap("EOSAT1 controls");
            MenuButton = Button(controls, "Menu", "<XRController>{LeftHand}/menu", "<XRController>{LeftHand}/secondaryButton", "<Keyboard>/tab");
            A = Button(controls, "A", "<XRController>{RightHand}/primaryButton", "<Keyboard>/space");
            B = Button(controls, "B", "<XRController>{RightHand}/secondaryButton", "<Keyboard>/backspace");
            X = Button(controls, "X", "<XRController>{LeftHand}/primaryButton", "<Keyboard>/n");
            LeftGrip = Button(controls, "Left grip", "<XRController>{LeftHand}/gripPressed", "<Keyboard>/comma");
            RightGrip = Button(controls, "Right grip", "<XRController>{RightHand}/gripPressed", "<Keyboard>/period");
            RightStickClick = Button(controls, "Right stick click", "<XRController>{RightHand}/thumbstickClicked", "<Keyboard>/home");

            LeftStick = controls.AddAction("Left stick", InputActionType.Value, expectedControlLayout: "Vector2");
            LeftStick.AddBinding("<XRController>{LeftHand}/thumbstick");
            LeftStick.AddCompositeBinding("2DVector")
                .With("Up", "<Keyboard>/u").With("Down", "<Keyboard>/j").With("Left", "<Keyboard>/h").With("Right", "<Keyboard>/k");

            RightStick = controls.AddAction("Right stick", InputActionType.Value, expectedControlLayout: "Vector2");
            RightStick.AddBinding("<XRController>{RightHand}/thumbstick");
            RightStick.AddCompositeBinding("2DVector")
                .With("Up", "<Keyboard>/pageUp").With("Down", "<Keyboard>/pageDown").With("Left", "<Keyboard>/leftBracket").With("Right", "<Keyboard>/rightBracket");

            ui = asset.AddActionMap("EOSAT1 UI");
            point = ui.AddAction("Point", InputActionType.PassThrough, "<Mouse>/position", expectedControlLayout: "Vector2");
            click = ui.AddAction("Click", InputActionType.PassThrough, expectedControlLayout: "Button");
            click.AddBinding("<Mouse>/leftButton");
            click.AddBinding("<XRController>{RightHand}/triggerPressed");
            scroll = ui.AddAction("Scroll", InputActionType.PassThrough, "<Mouse>/scroll", expectedControlLayout: "Vector2");
            trackedPosition = ui.AddAction("Tracked position", InputActionType.PassThrough, "<XRController>{RightHand}/pointerPosition", expectedControlLayout: "Vector3");
            trackedRotation = ui.AddAction("Tracked rotation", InputActionType.PassThrough, "<XRController>{RightHand}/pointerRotation", expectedControlLayout: "Quaternion");
            move = ui.AddAction("Move", InputActionType.PassThrough, expectedControlLayout: "Vector2");
            move.AddBinding("<XRController>{LeftHand}/thumbstick");
            move.AddBinding("<XRController>{RightHand}/thumbstick");
            move.AddCompositeBinding("2DVector")
                .With("Up", "<Keyboard>/w").With("Down", "<Keyboard>/s").With("Left", "<Keyboard>/a").With("Right", "<Keyboard>/d");
            submit = ui.AddAction("Submit", InputActionType.Button);
            submit.AddBinding("<XRController>{RightHand}/primaryButton");
            submit.AddBinding("<Keyboard>/enter");
            cancel = ui.AddAction("Cancel", InputActionType.Button);
            cancel.AddBinding("<XRController>{RightHand}/secondaryButton");
            cancel.AddBinding("<Keyboard>/escape");

            controls.Enable();
            ui.Enable();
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
            module.trackedDevicePosition = InputActionReference.Create(trackedPosition);
            module.trackedDeviceOrientation = InputActionReference.Create(trackedRotation);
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
