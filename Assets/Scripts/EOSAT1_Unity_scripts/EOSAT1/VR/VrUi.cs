using System;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

namespace EOSAT1
{
    /// <summary>
    /// Building blocks for the VR panels: one look, one set of sizes, built in code.
    ///
    /// Sizes are in "panel pixels". Every panel is scaled so that 1000 pixels are 0.80 m wide, i.e. a pixel
    /// is 0.8 mm. At the usual 0.9 - 1.1 m from the eyes:
    ///   body text 34 px  = 27 mm tall  (about 1.5 degrees: comfortable to read in a Quest 2)
    ///   buttons at least 96 px = 77 mm tall and much wider: large, forgiving targets (the client found
    ///   precise point-and-click hard). Every control can also be reached WITHOUT pointing: the thumbstick
    ///   moves a highlight from control to control and A selects.
    ///
    /// Colours: light text on dark, opaque panels. VrUi.ContrastRatio gives the WCAG ratio; the pairs used
    /// here are all above 7:1 (DC25 asks for at least 4.5:1) and LP Test 7 checks them.
    /// </summary>
    public static class VrUi
    {
        public const float MetersPerPixel = 0.0008f;
        public const float BodyText = 34f, SmallText = 28f, TitleText = 44f;
        public const float ButtonHeight = 96f, Gap = 14f;

        public const float RestTint = 0.8f;

        public static readonly Color PanelColor = new Color(0.035f, 0.05f, 0.075f, 1f);
        public static readonly Color ButtonColor = new Color(0.19f, 0.24f, 0.31f, 1f);     // brightest state (pointed at)
        public static readonly Color ActiveColor = new Color(0.02f, 0.27f, 0.36f, 1f);
        public static readonly Color DisabledColor = new Color(0.09f, 0.11f, 0.14f, 1f);
        public static readonly Color TextColor = new Color(0.90f, 0.90f, 0.90f, 1f);       // below the bloom threshold
        public static readonly Color DimTextColor = new Color(0.66f, 0.70f, 0.75f, 1f);
        public static readonly Color WarnTextColor = new Color(1f, 0.82f, 0.6f, 1f);        // same as the desktop overlay
        public static readonly Color GoodTextColor = new Color(0.60f, 0.88f, 0.66f, 1f);
        public static readonly Color WarnPanelColor = new Color(0.32f, 0.13f, 0.03f, 1f);
        public static readonly Color FocusColor = new Color(0.25f, 0.85f, 0.95f, 1f);

        /// <summary>Text / background pairs used by the panels, with a name each (checked by LP Test 7).</summary>
        public static readonly (string name, Color text, Color background)[] ColorPairs =
        {
            ("text on panel", TextColor, PanelColor),
            ("dim text on panel", DimTextColor, PanelColor),
            ("text on button", TextColor, ButtonColor),
            ("text on active button", TextColor, ActiveColor),
            ("dim text on disabled button", DimTextColor, DisabledColor),
            ("warning text on panel", WarnTextColor, PanelColor),
            ("warning text on warning panel", WarnTextColor, WarnPanelColor),
            ("good text on panel", GoodTextColor, PanelColor),
        };

        // ------------------------------------------------------------------ contrast (WCAG 2.x)

        static float Linear(float c) { return c <= 0.03928f ? c / 12.92f : Mathf.Pow((c + 0.055f) / 1.055f, 2.4f); }

        public static float Luminance(Color c) { return 0.2126f * Linear(c.r) + 0.7152f * Linear(c.g) + 0.0722f * Linear(c.b); }

        public static float ContrastRatio(Color a, Color b)
        {
            float la = Luminance(a), lb = Luminance(b);
            return (Mathf.Max(la, lb) + 0.05f) / (Mathf.Min(la, lb) + 0.05f);
        }

        // ------------------------------------------------------------------ panels

        /// <summary>A world-space panel of the given size in panel pixels, with its dark background.</summary>
        public static Canvas Panel(string name, float width, float height, Camera eventCamera)
        {
            var root = new GameObject(name, typeof(RectTransform));
            var canvas = root.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            canvas.worldCamera = eventCamera;
            canvas.additionalShaderChannels |= AdditionalCanvasShaderChannels.TexCoord1 | AdditionalCanvasShaderChannels.Normal | AdditionalCanvasShaderChannels.Tangent;
            root.AddComponent<GraphicRaycaster>();          // mouse (desktop)
            root.AddComponent<TrackedDeviceRaycaster>();    // controller ray (headset)
            var rt = (RectTransform)root.transform;
            rt.sizeDelta = new Vector2(width, height);
            rt.localScale = Vector3.one * MetersPerPixel;
            Image bg = Box(rt, 0, 0, width, height, PanelColor);
            bg.gameObject.name = "Background";
            bg.raycastTarget = true;                        // the ray stops on the panel, not on what is behind it
            return canvas;
        }

        /// <summary>Positions a rect in panel pixels, measured from the top-left corner of its parent.</summary>
        public static void Place(RectTransform r, float x, float y, float w, float h)
        {
            r.anchorMin = r.anchorMax = new Vector2(0f, 1f);
            r.pivot = new Vector2(0f, 1f);
            r.anchoredPosition = new Vector2(x, -y);
            r.sizeDelta = new Vector2(w, h);
        }

        public static RectTransform Group(Transform parent, string name, float x, float y, float w, float h)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var rt = (RectTransform)go.transform;
            Place(rt, x, y, w, h);
            return rt;
        }

        public static Image Box(Transform parent, float x, float y, float w, float h, Color color)
        {
            var go = new GameObject("Box", typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var img = go.AddComponent<Image>();
            img.color = color;
            img.raycastTarget = false;
            Place((RectTransform)go.transform, x, y, w, h);
            return img;
        }

        public static TextMeshProUGUI Text(Transform parent, float x, float y, float w, float h, string s, float size,
            TextAlignmentOptions align, Color color, bool bold = false)
        {
            var go = new GameObject("Text", typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var t = go.AddComponent<TextMeshProUGUI>();
            t.text = s;
            t.fontSize = size;
            t.alignment = align;
            t.color = color;
            t.fontStyle = bold ? FontStyles.Bold : FontStyles.Normal;
            t.raycastTarget = false;
            t.textWrappingMode = TextWrappingModes.Normal;
            t.overflowMode = TextOverflowModes.Overflow;
            t.lineSpacing = 4f;             // a little air between wrapped lines (Design Day readability pass)
            Place((RectTransform)go.transform, x, y, w, h);
            return t;
        }

        // ------------------------------------------------------------------ controls

        /// <summary>A large button. The returned VrButton lets the caller change its label and its "active" look.</summary>
        public static VrButton Button(Transform parent, float x, float y, float w, float h, string label, UnityAction onClick, float textSize = BodyText)
        {
            Image img = Box(parent, x, y, w, h, ButtonColor);
            img.gameObject.name = "Button " + label;
            img.raycastTarget = true;
            var b = img.gameObject.AddComponent<Button>();
            b.targetGraphic = img;
            ColorBlock colors = b.colors;
            // the tint multiplies the button colour: resting buttons are a little darker than the colour
            // itself, so being pointed at shows as clearly brighter
            colors.normalColor = new Color(RestTint, RestTint, RestTint, 1f);
            colors.highlightedColor = Color.white;
            colors.selectedColor = new Color(RestTint, RestTint, RestTint, 1f);   // the focus frame marks the selection
            colors.pressedColor = new Color(0.6f, 0.6f, 0.6f, 1f);
            colors.disabledColor = Color.white;
            colors.colorMultiplier = 1f;
            colors.fadeDuration = 0.05f;
            b.colors = colors;
            if (onClick != null) b.onClick.AddListener(onClick);

            TextMeshProUGUI t = Text(img.transform, 0, 0, w, h, label, textSize, TextAlignmentOptions.Center, TextColor);
            var rt = t.rectTransform;
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(8f, 4f);
            rt.offsetMax = new Vector2(-8f, -4f);
            t.textWrappingMode = TextWrappingModes.Normal;

            // a bright strip down the left edge marks "on" / "selected" (not colour alone: also a shape)
            Image strip = Box(img.transform, 0, 0, 12f, h, GoodTextColor);
            strip.gameObject.name = "On strip";
            strip.gameObject.SetActive(false);

            // in the VR menu, pointing at a button with the laser also highlights it, so the laser and the
            // stick share one highlight (A or the trigger then presses it)
            if (parent.GetComponentInParent<VrMenu>(true) != null) img.gameObject.AddComponent<VrHoverSelect>();

            var vb = img.gameObject.AddComponent<VrButton>();
            vb.button = b;
            vb.image = img;
            vb.label = t;
            vb.onStrip = strip.gameObject;
            return vb;
        }

        /// <summary>A horizontal slider with a tall bar and a big handle (the timeline).</summary>
        public static Slider Slider(Transform parent, float x, float y, float w, float h, UnityAction<float> onChanged)
        {
            RectTransform root = Group(parent, "Slider", x, y, w, h);
            Image hit = root.gameObject.AddComponent<Image>();      // the whole height takes the ray / mouse
            hit.color = new Color(0f, 0f, 0f, 0f);
            hit.raycastTarget = true;

            float barH = h * 0.36f;
            Image bar = Box(root, 0, (h - barH) * 0.5f, w, barH, ButtonColor);
            RectTransform fillArea = Group(root, "Fill Area", 0, (h - barH) * 0.5f, w, barH);
            var fillGo = new GameObject("Fill", typeof(RectTransform));
            fillGo.transform.SetParent(fillArea, false);
            Image fill = fillGo.AddComponent<Image>();
            fill.color = ActiveColor;
            fill.raycastTarget = false;
            var fillRt = (RectTransform)fillGo.transform;
            fillRt.anchorMin = Vector2.zero; fillRt.anchorMax = Vector2.one; fillRt.offsetMin = Vector2.zero; fillRt.offsetMax = Vector2.zero;

            var handleArea = new GameObject("Handle Slide Area", typeof(RectTransform));
            handleArea.transform.SetParent(root, false);
            var haRt = (RectTransform)handleArea.transform;
            haRt.anchorMin = Vector2.zero; haRt.anchorMax = Vector2.one; haRt.offsetMin = new Vector2(h * 0.25f, 0f); haRt.offsetMax = new Vector2(-h * 0.25f, 0f);
            var handleGo = new GameObject("Handle", typeof(RectTransform));
            handleGo.transform.SetParent(handleArea.transform, false);
            Image handle = handleGo.AddComponent<Image>();
            handle.color = TextColor;
            handle.raycastTarget = false;
            var hRt = (RectTransform)handleGo.transform;
            hRt.sizeDelta = new Vector2(h * 0.5f, 0f);

            var s = root.gameObject.AddComponent<Slider>();
            if (parent.GetComponentInParent<VrMenu>(true) != null) root.gameObject.AddComponent<VrHoverSelect>();
            s.targetGraphic = handle;
            s.fillRect = fillRt;
            s.handleRect = hRt;
            s.direction = UnityEngine.UI.Slider.Direction.LeftToRight;
            s.minValue = 0f;
            s.maxValue = 1f;
            s.wholeNumbers = false;
            if (onChanged != null) s.onValueChanged.AddListener(onChanged);
            return s;
        }

        /// <summary>The frame that marks the selected control when navigating with the thumbstick.</summary>
        public static RectTransform FocusFrame(Transform panel)
        {
            RectTransform frame = Group(panel, "Focus Frame", 0, 0, 10, 10);
            const float t = 7f;
            // four bars, anchored to the edges so the frame can be resized to any control
            MakeEdge(frame, new Vector2(0, 1), new Vector2(1, 1), new Vector2(0, -t), new Vector2(0, 0));   // top
            MakeEdge(frame, new Vector2(0, 0), new Vector2(1, 0), new Vector2(0, 0), new Vector2(0, t));    // bottom
            MakeEdge(frame, new Vector2(0, 0), new Vector2(0, 1), new Vector2(0, 0), new Vector2(t, 0));    // left
            MakeEdge(frame, new Vector2(1, 0), new Vector2(1, 1), new Vector2(-t, 0), new Vector2(0, 0));   // right
            frame.gameObject.SetActive(false);
            return frame;
        }

        static void MakeEdge(RectTransform parent, Vector2 min, Vector2 max, Vector2 offMin, Vector2 offMax)
        {
            var go = new GameObject("Edge", typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var img = go.AddComponent<Image>();
            img.color = FocusColor;
            img.raycastTarget = false;
            var rt = (RectTransform)go.transform;
            rt.anchorMin = min; rt.anchorMax = max; rt.offsetMin = offMin; rt.offsetMax = offMax;
        }

        public static string Clock(TimeSpan t)
        {
            if (t < TimeSpan.Zero) t = TimeSpan.Zero;
            return t.TotalHours >= 1.0
                ? string.Format("{0}:{1:00}:{2:00}", (int)t.TotalHours, t.Minutes, t.Seconds)
                : string.Format("{0}:{1:00}", t.Minutes, t.Seconds);
        }
    }

    /// <summary>
    /// Pointing at a menu control (laser or mouse) makes it the selected control, so the focus frame jumps to it
    /// and the right stick carries on from there: one highlight for both ways of choosing.
    /// </summary>
    public class VrHoverSelect : MonoBehaviour, IPointerEnterHandler
    {
        public void OnPointerEnter(PointerEventData eventData)
        {
            // In a real headset the PC mouse still "points" at whatever sits under it in the mirrored view,
            // which follows the head, so the highlight would follow the user's gaze. There, the laser (VrLaser)
            // moves the highlight instead; the mouse only does it on the desktop and in the simulated headset.
            if (XrSession.Instance != null && XrSession.Instance.CurrentMode == XrSession.Mode.Headset) return;
            EventSystem es = EventSystem.current;
            if (es != null && isActiveAndEnabled && es.currentSelectedGameObject != gameObject) es.SetSelectedGameObject(gameObject);
        }
    }

    /// <summary>A panel button: its label, and an "active" look for toggles and for the selected view.</summary>
    public class VrButton : MonoBehaviour
    {
        public Button button;
        public Image image;
        public TextMeshProUGUI label;
        public GameObject onStrip;

        bool active, disabled;

        public string Label { get { return label.text; } set { if (label.text != value) label.text = value; } }

        public void SetActive(bool on)
        {
            active = on;
            Refresh();
        }

        public void SetDisabled(bool off)
        {
            disabled = off;
            button.interactable = !off;
            Refresh();
        }

        void Refresh()
        {
            image.color = disabled ? VrUi.DisabledColor : active ? VrUi.ActiveColor : VrUi.ButtonColor;
            if (onStrip != null) onStrip.SetActive(active && !disabled);
            label.color = disabled ? VrUi.DimTextColor : VrUi.TextColor;
        }
    }
}
