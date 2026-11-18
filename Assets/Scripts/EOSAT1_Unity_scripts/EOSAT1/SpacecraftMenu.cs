using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace EOSAT1
{
    /// <summary>
    /// 3D menu panel that floats beside the spacecraft on the DESKTOP view (world space).
    ///
    ///   - five buttons, one per camera view (same as keys 1-5)
    ///   - solar wing status as "% deployed", from the data (deploy.wing_py / wing_my fraction)
    ///
    /// In a headset this panel is switched off: the VR menu and status panel (VrInterface) replace it.
    ///
    /// Everything is built in code when Play starts, so the scene only holds one empty object with this script.
    /// To remove the prototype: delete that object (or untick this component). Nothing else depends on it.
    ///
    /// Placement: a fixed spot beside the spacecraft, defined relative to the Earth (level with the horizon), so it
    /// stays put as the spacecraft tumbles. By default it turns to face the viewer so it stays readable from every
    /// view; untick 'Turn Toward Viewer' to lock its orientation too.
    ///
    /// Mouse clicks work in the Game view.
    /// </summary>
    public class SpacecraftMenu : MonoBehaviour
    {
        [Header("Wiring")]
        public VizController viz;
        public CameraRig cameraRig;

        [Header("Placement (metres; the spacecraft is true size)")]
        [Tooltip("Sideways distance from the spacecraft.")]
        public float sideOffset = 0.9f;
        [Tooltip("Height above the spacecraft (away from the Earth).")]
        public float upOffset = 0.15f;
        [Tooltip("Panel height. 0.45 m is about the size of a small tablet held at arm's length.")]
        public float panelHeight = 0.45f;
        [Tooltip("Slight angle (degrees) so the panel is turned in towards the spacecraft.")]
        public float angleDeg = 15f;
        [Tooltip("On: the panel rotates to face the viewer (readable from every view). Off: orientation fixed beside the spacecraft.")]
        public bool turnTowardViewer = true;

        // canvas size in canvas units (scaled down to panelHeight metres)
        const float W = 400f, H = 440f;
        static readonly Color PanelColor = new Color(0.05f, 0.07f, 0.10f, 0.88f);
        static readonly Color ButtonColor = new Color(0.22f, 0.25f, 0.30f, 1f);
        static readonly Color ActiveColor = new Color(0.10f, 0.55f, 0.65f, 1f);
        static readonly Color TextColor = new Color(0.86f, 0.86f, 0.86f, 1f);      // kept below the bloom threshold

        Transform panel;
        Canvas canvas;
        Font font;
        Image[] viewButtonImages;
        Text wingPyText, wingMyText;

        void Start()
        {
            if (viz == null) viz = FindAnyObjectByType<VizController>();
            if (cameraRig == null) cameraRig = FindAnyObjectByType<CameraRig>();
            if (viz == null || viz.spacecraft == null || viz.earth == null)
            {
                Debug.LogWarning("SpacecraftMenu: needs the VizController (with its Spacecraft and Earth slots) in the scene.");
                enabled = false;
                return;
            }
            font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            EnsureEventSystem();
            Build();
        }

        // ------------------------------------------------------------------ building the panel

        void Build()
        {
            var root = new GameObject("SpacecraftMenuPanel", typeof(RectTransform));   // created as a UI object from the start
            canvas = root.AddComponent<Canvas>();
            panel = root.transform;                          // read after the Canvas is added, never before
            canvas.renderMode = RenderMode.WorldSpace;
            canvas.worldCamera = ViewCamera();
            var scaler = root.AddComponent<CanvasScaler>();
            scaler.dynamicPixelsPerUnit = 3f;                 // sharper text in world space
            root.AddComponent<GraphicRaycaster>();
            var rt = root.GetComponent<RectTransform>();
            rt.sizeDelta = new Vector2(W, H);
            panel.localScale = Vector3.one * (panelHeight / H);

            MakeImage(panel, 0, 0, W, H, PanelColor);
            MakeText(panel, 12, 8, W - 24, 36, "EOSAT-1   Views", 26, TextAnchor.MiddleLeft, TextColor, FontStyle.Bold);

            // the five views
            int n = CameraRig.ViewNames.Length;
            viewButtonImages = new Image[n];
            float y = 50f;
            for (int i = 0; i < n; i++)
            {
                int index = i;
                viewButtonImages[i] = MakeButton(panel, 12, y, W - 24, 44, CameraRig.ViewNames[i], 22, () => SelectView(index));
                y += 50f;
            }

            // solar wings
            y += 6f;
            MakeText(panel, 12, y, W - 24, 30, "Solar wings", 22, TextAnchor.MiddleLeft, TextColor, FontStyle.Bold);
            y += 32f;
            wingPyText = MakeText(panel, 20, y, W - 32, 30, "", 20, TextAnchor.MiddleLeft, TextColor, FontStyle.Normal);
            y += 32f;
            wingMyText = MakeText(panel, 20, y, W - 32, 30, "", 20, TextAnchor.MiddleLeft, TextColor, FontStyle.Normal);
        }

        Image MakeImage(Transform parent, float x, float y, float w, float h, Color color)
        {
            var go = new GameObject("Image", typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var img = go.AddComponent<Image>();
            img.color = color;
            Place(go.GetComponent<RectTransform>(), x, y, w, h);
            return img;
        }

        Text MakeText(Transform parent, float x, float y, float w, float h, string s, int size, TextAnchor align, Color color, FontStyle style)
        {
            var go = new GameObject("Text", typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var t = go.AddComponent<Text>();
            t.font = font;
            t.text = s;
            t.fontSize = size;
            t.fontStyle = style;
            t.alignment = align;
            t.color = color;
            t.raycastTarget = false;
            t.horizontalOverflow = HorizontalWrapMode.Wrap;
            t.verticalOverflow = VerticalWrapMode.Overflow;
            Place(go.GetComponent<RectTransform>(), x, y, w, h);
            return t;
        }

        Image MakeButton(Transform parent, float x, float y, float w, float h, string label, int size, UnityEngine.Events.UnityAction onClick)
        {
            Image img = MakeImage(parent, x, y, w, h, ButtonColor);
            img.gameObject.name = "Button " + label;
            var b = img.gameObject.AddComponent<Button>();
            b.targetGraphic = img;
            var colors = b.colors;
            colors.normalColor = new Color(0.82f, 0.82f, 0.82f, 1f);       // hover makes it a little brighter
            colors.highlightedColor = Color.white;
            colors.selectedColor = new Color(0.82f, 0.82f, 0.82f, 1f);
            colors.pressedColor = new Color(0.65f, 0.65f, 0.65f, 1f);
            b.colors = colors;
            b.onClick.AddListener(onClick);
            Text t = MakeText(img.transform, 0, 0, w, h, label, size, TextAnchor.MiddleCenter, TextColor, FontStyle.Normal);
            t.rectTransform.anchorMin = Vector2.zero;
            t.rectTransform.anchorMax = Vector2.one;
            t.rectTransform.offsetMin = Vector2.zero;
            t.rectTransform.offsetMax = Vector2.zero;
            return img;
        }

        /// <summary>Positions a rect in canvas units, measured from the top-left corner of its parent.</summary>
        static void Place(RectTransform r, float x, float y, float w, float h)
        {
            r.anchorMin = r.anchorMax = new Vector2(0f, 1f);
            r.pivot = new Vector2(0f, 1f);
            r.anchoredPosition = new Vector2(x, -y);
            r.sizeDelta = new Vector2(w, h);
        }

        static void EnsureEventSystem()
        {
            if (FindAnyObjectByType<EventSystem>() != null) return;
            var go = new GameObject("EventSystem");
            go.AddComponent<EventSystem>();
            // Use the new Input System's UI module when that package is in the project (it is in this one),
            // found by name so this script compiles either way.
            Type t = Type.GetType("UnityEngine.InputSystem.UI.InputSystemUIInputModule, Unity.InputSystem");
            if (t != null)
            {
                Component m = go.AddComponent(t);
                var assign = t.GetMethod("AssignDefaultActions");
                if (assign != null) assign.Invoke(m, null);
            }
            else go.AddComponent<StandaloneInputModule>();
        }

        // ------------------------------------------------------------------ buttons

        void SelectView(int index)
        {
            if (cameraRig != null) cameraRig.SetView(index);
        }

        // ------------------------------------------------------------------ every frame

        Camera ViewCamera()
        {
            return cameraRig != null && cameraRig.cam != null ? cameraRig.cam : Camera.main;
        }

        void LateUpdate()   // after VizController has moved the Earth and the camera this frame
        {
            if (panel == null) return;
            Camera cam = ViewCamera();
            canvas.worldCamera = cam;

            // a fixed spot beside the spacecraft, defined relative to the Earth so it does not tumble with the spacecraft
            Vector3 sc = viz.spacecraft.position;
            Vector3 down = (viz.earth.position - sc).normalized;
            Vector3 up = -down;
            Vector3 side = Vector3.Cross(down, Vector3.up);
            if (side.sqrMagnitude < 0.01f) side = Vector3.Cross(down, Vector3.right);
            side.Normalize();
            Vector3 pos = sc - side * sideOffset + up * upOffset;
            panel.position = pos;

            // orientation: face the viewer (or a fixed viewpoint above the spacecraft), turned slightly towards the spacecraft
            Vector3 viewer, viewerUp;
            if (turnTowardViewer && cam != null) { viewer = cam.transform.position; viewerUp = cam.transform.up; }
            else { viewer = sc + up * 1.8f + side * 0.54f; viewerUp = up; }
            Vector3 fwd = pos - viewer;
            if (fwd.sqrMagnitude > 1e-6f)
                panel.rotation = Quaternion.AngleAxis(angleDeg, viewerUp) * Quaternion.LookRotation(fwd.normalized, viewerUp);

            // highlight the active view
            if (cameraRig != null)
                for (int i = 0; i < viewButtonImages.Length; i++)
                    viewButtonImages[i].color = i == cameraRig.CurrentIndex ? ActiveColor : ButtonColor;

            // wing status
            StateFrame f = viz.CurrentFrame;
            wingPyText.text = WingLine(AxisConvention.WingLabel(true) + " wing", f != null ? f.WingPy : default(DeployInfo), f != null);
            wingMyText.text = WingLine(AxisConvention.WingLabel(false) + " wing", f != null ? f.WingMy : default(DeployInfo), f != null);
        }

        string WingLine(string name, DeployInfo d, bool haveData)
        {
            if (!haveData) return name + "   no data yet";
            switch (d.State)
            {
                case DeployState.Deployed:  return name + "   DEPLOYED    100 %";
                case DeployState.Deploying: return name + "   DEPLOYING   " + (d.Fraction * 100f).ToString("0") + " %";
                case DeployState.Stowed:    return name + "   STOWED      0 %";
                case DeployState.Jammed:    return name + "   JAMMED";
                default:                    return name + "   unknown";
            }
        }

        // switching the component off hides the panel (VrInterface does this in a headset)
        void OnDisable() { if (panel != null) panel.gameObject.SetActive(false); }
        void OnEnable() { if (panel != null) panel.gameObject.SetActive(true); }

        void OnDestroy()
        {
            if (panel != null) Destroy(panel.gameObject);
        }
    }
}
