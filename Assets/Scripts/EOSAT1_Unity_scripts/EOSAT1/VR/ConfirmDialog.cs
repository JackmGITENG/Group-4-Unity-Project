using System;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace EOSAT1
{
    /// <summary>
    /// A small yes / no question on its own panel, in front of the menu (27 Nov 2026). Used for "Return to home":
    /// "Are you sure you want to leave the mission?"  [ Stay ]  [ Leave ].
    ///
    /// Safe by design:
    ///   - Stay is selected when it opens (A / trigger / Enter on the highlight keeps the user in the mission);
    ///   - it ignores every press for ArmSeconds after it opens AND until the button that opened it has been let go,
    ///     so a double press (or a held trigger) can never answer it;
    ///   - B, Esc or the menu button answer Stay;
    ///   - while it is open the menu behind it cannot be pressed (laser, stick or mouse).
    /// Works with the laser (VrLaser), the right stick + A, and the desktop mouse / keyboard.
    /// </summary>
    public class ConfirmDialog : MonoBehaviour
    {
        public const float Width = 900f, Height = 380f;
        public const float ArmSeconds = 0.5f;

        Canvas canvas;
        TextMeshProUGUI question, note;
        VrButton stayButton, leaveButton;
        RectTransform frame;
        VrInput input;
        CanvasGroup blocked;               // the panel behind (the menu), made unpressable while open
        Action onLeave, onStay;
        string questionKey, noteKey;
        float openedAt;
        bool released;

        public Canvas Canvas { get { return canvas; } }
        public bool IsOpen { get { return canvas != null && canvas.gameObject.activeSelf; } }
        /// <summary>True once presses count (ArmSeconds passed and the opening press was let go).</summary>
        public bool Armed { get { return IsOpen && released && Time.unscaledTime - openedAt >= ArmSeconds; } }
        public VrButton StayButton { get { return stayButton; } }
        public VrButton LeaveButton { get { return leaveButton; } }
        /// <summary>How the last question was answered ("leave", "stay", or "" while open / never asked). For tests.</summary>
        public string LastAnswer { get; private set; }
        /// <summary>Presses that came too early and were ignored (for tests).</summary>
        public int IgnoredPresses { get; private set; }

        public static ConfirmDialog Create(VrInput input, Camera eventCamera)
        {
            Canvas c = VrUi.Panel("VR Confirm", Width, Height, eventCamera);
            c.sortingOrder = 10;                         // drawn over the menu it sits in front of
            var d = c.gameObject.AddComponent<ConfirmDialog>();
            d.canvas = c;
            d.input = input;
            d.LastAnswer = "";
            Transform t = c.transform;
            d.question = VrUi.Text(t, 40, 40, Width - 80, 110, "", VrUi.TitleText, TextAlignmentOptions.Center, VrUi.TextColor, true);
            d.question.enableAutoSizing = true;
            d.question.fontSizeMin = 30f;
            d.question.fontSizeMax = VrUi.TitleText;
            d.note = VrUi.Text(t, 40, 152, Width - 80, 50, "", VrUi.SmallText, TextAlignmentOptions.Center, VrUi.DimTextColor);
            float bw = (Width - 80f - VrUi.Gap) / 2f;
            d.stayButton = VrUi.Button(t, 40, Height - 40 - 120, bw, 120, "", () => d.Answer(false), VrUi.BodyText + 4f);
            d.leaveButton = VrUi.Button(t, 40 + bw + VrUi.Gap, Height - 40 - 120, bw, 120, "", () => d.Answer(true), VrUi.BodyText + 4f);
            d.stayButton.gameObject.AddComponent<VrHoverSelect>();
            d.leaveButton.gameObject.AddComponent<VrHoverSelect>();
            d.stayButton.SetActive(true);                // the safe answer carries the accent strip
            // the stick moves only between the two answers
            Link(d.stayButton, null, d.leaveButton);
            Link(d.leaveButton, d.stayButton, null);
            d.frame = VrUi.FocusFrame(t);
            Loc.Changed += d.Relabel;
            c.gameObject.SetActive(false);
            return d;
        }

        static void Link(VrButton b, VrButton left, VrButton right)
        {
            b.button.navigation = new Navigation
            {
                mode = Navigation.Mode.Explicit,
                selectOnLeft = left != null ? left.button : null,
                selectOnRight = right != null ? right.button : null
            };
        }

        void OnDestroy() { Loc.Changed -= Relabel; }

        void Relabel()
        {
            if (questionKey == null) return;
            question.text = Loc.T(questionKey);
            note.text = noteKey != null ? Loc.T(noteKey) : "";
            stayButton.Label = Loc.T("confirm_stay");
            leaveButton.Label = Loc.T("confirm_leave");
        }

        /// <summary>Ask. 'behind' (the menu) cannot be pressed until the question is answered.</summary>
        public void Open(string questionKey, string noteKey, Action onLeave, Action onStay, Canvas behind)
        {
            this.questionKey = questionKey;
            this.noteKey = noteKey;
            this.onLeave = onLeave;
            this.onStay = onStay;
            Relabel();
            LastAnswer = "";
            openedAt = Time.unscaledTime;
            released = false;
            canvas.gameObject.SetActive(true);
            if (behind != null)
            {
                blocked = behind.GetComponent<CanvasGroup>();
                if (blocked == null) blocked = behind.gameObject.AddComponent<CanvasGroup>();
                blocked.interactable = false;
                blocked.blocksRaycasts = false;
            }
            EventSystem es = EventSystem.current;
            if (es != null) es.SetSelectedGameObject(stayButton.gameObject);
        }

        /// <summary>Stay (B, Esc, the menu button, or closing from outside).</summary>
        public void Cancel() { if (IsOpen) Close(false); }

        void Answer(bool leave)
        {
            if (!IsOpen) return;
            if (!Armed) { IgnoredPresses++; return; }      // too soon, or still the press that opened it
            Close(leave);
        }

        void Close(bool leave)
        {
            canvas.gameObject.SetActive(false);
            if (blocked != null) { blocked.interactable = true; blocked.blocksRaycasts = true; blocked = null; }
            LastAnswer = leave ? "leave" : "stay";
            Action a = leave ? onLeave : onStay;
            onLeave = null;
            onStay = null;
            if (a != null) a();
        }

        /// <summary>True while any "press" control is held: A, the right trigger, the mouse button, Enter or Space.</summary>
        bool AnyPressHeld()
        {
            if (input != null && (input.A.IsPressed() || input.RightTrigger.IsPressed())) return true;
            Mouse m = Mouse.current;
            if (m != null && m.leftButton.isPressed) return true;
            Keyboard k = Keyboard.current;
            return k != null && (k.enterKey.isPressed || k.numpadEnterKey.isPressed || k.spaceKey.isPressed);
        }

        void Update()
        {
            if (!IsOpen) return;
            if (!released && !AnyPressHeld()) released = true;
            Keyboard k = Keyboard.current;
            if (k != null && k.escapeKey.wasPressedThisFrame) { Cancel(); return; }

            // keep the highlight on one of the two answers (a stray stick push or mouse move cannot leave it)
            EventSystem es = EventSystem.current;
            if (es != null)
            {
                GameObject sel = es.currentSelectedGameObject;
                if (sel != stayButton.gameObject && sel != leaveButton.gameObject) es.SetSelectedGameObject(stayButton.gameObject);
            }
            FollowFrame();
        }

        void FollowFrame()
        {
            EventSystem es = EventSystem.current;
            GameObject sel = es != null ? es.currentSelectedGameObject : null;
            bool mine = sel != null && sel.transform.IsChildOf(canvas.transform);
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

        // ---- tests: the same path a real press takes (through the button's onClick)
        public void PressStay() { stayButton.button.onClick.Invoke(); }
        public void PressLeave() { leaveButton.button.onClick.Invoke(); }
        /// <summary>Tests only: act as if the dialog was opened 'seconds' ago and the opening press was let go.</summary>
        public void TestArm(float seconds) { openedAt = Time.unscaledTime - seconds; released = true; }
    }
}
