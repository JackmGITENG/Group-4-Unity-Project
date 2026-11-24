using UnityEngine;
using UnityEngine.Rendering;

namespace EOSAT1
{
    /// <summary>
    /// The spacecraft's three reference axes, drawn as arrows from its centre and attached to it, so the attitude
    /// from the data can be read at a glance. Each arrow has its letter at the tip; a thinner, dimmer line carries
    /// on through the centre on the negative side.
    ///
    /// Which direction is called X, Y or Z is NOT decided here: it comes from AxisConvention (the client's frame since 18 Nov 2026, +Z zenith),
    /// the one place that holds the display convention. The directions themselves are ICD body directions put
    /// through AxisConverter, like everything else.
    ///
    /// The arrows copy the Spacecraft object's position and rotation every frame instead of being its children,
    /// so the LP tests that measure the spacecraft's size (Test 6, Test 9) never count them.
    /// Press X in Play mode (desktop) or use the VR menu to show or hide them.
    /// </summary>
    public class BodyAxes : MonoBehaviour
    {
        public VizController viz;
        [Tooltip("How far each arrow reaches from the centre, in real metres (0.5 = 50 cm).")]
        public float halfLengthMeters = 0.5f;
        [Tooltip("Line thickness in real metres (0.004 = 4 mm).")]
        public float widthMeters = 0.004f;
        public bool visible = true;
        [Tooltip("Letters at the arrow tips.")]
        public bool showLabels = true;

        Transform root;
        readonly Transform[] arrows = new Transform[3];
        readonly WorldLabel[] labels = new WorldLabel[3];
        readonly Vector3[] labelDirs = new Vector3[3];
        [Tooltip("Letter height as a fraction of the viewing distance (0.035 = 3.5 cm at 1 m), so the letters stay readable and on their arrow tips near and far.")]
        public float labelSize = 0.035f;
        float scale = 1f;

        void Start()
        {
            if (viz == null) viz = FindAnyObjectByType<VizController>();
            if (viz == null || viz.spacecraft == null)
            {
                Debug.LogWarning("BodyAxes: needs the VizController with its Spacecraft slot.");
                enabled = false;
                return;
            }
            scale = Mathf.Max(viz.modelScale, 0.0001f);   // the model is shown modelScale times real size
            Build();
            AxisConvention.Changed += Build;
        }

        void Build()
        {
            if (root != null) Destroy(root.gameObject);
            root = new GameObject("BodyAxesLines").transform;
            AxisConvention.Arrow[] set = AxisConvention.BodyArrows;
            for (int i = 0; i < 3; i++)
            {
                Vector3 dir = AxisConvention.UnityLocal(set[i].IcdBodyDir).normalized;
                arrows[i] = MakeArrow("Body " + set[i].Label + " (" + set[i].Meaning + ")", dir, set[i].Color);
                labels[i] = SceneKit.Label(root, set[i].Label, set[i].Color, labelSize);
                labels[i].constantApparentSize = true;
                labelDirs[i] = dir;
            }
        }

        Transform MakeArrow(string name, Vector3 localDir, Color color)
        {
            var go = new GameObject(name);
            go.transform.SetParent(root, false);
            float len = halfLengthMeters * scale;
            float w = widthMeters * scale;
            Material bright = SceneKit.Unlit(color);
            Material dim = SceneKit.Unlit(new Color(color.r * 0.45f, color.g * 0.45f, color.b * 0.45f));

            // positive side: the shaft, then a head that tapers to a point
            Line(go.transform, "shaft", Vector3.zero, localDir * (len * 0.9f), w, w, bright);
            Line(go.transform, "head", localDir * (len * 0.9f), localDir * len, w * 5f, 0f, bright);
            // negative side: thinner and dimmer, so the direction is unmistakable
            Line(go.transform, "tail", Vector3.zero, -localDir * len, w * 0.6f, w * 0.6f, dim);
            return go.transform;
        }

        static void Line(Transform parent, string name, Vector3 a, Vector3 b, float startWidth, float endWidth, Material m)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var lr = go.AddComponent<LineRenderer>();
            lr.useWorldSpace = false;
            lr.positionCount = 2;
            lr.SetPosition(0, a);
            lr.SetPosition(1, b);
            lr.startWidth = startWidth;
            lr.endWidth = endWidth;
            lr.alignment = LineAlignment.View;
            lr.numCapVertices = endWidth > 0f ? 2 : 0;
            lr.shadowCastingMode = ShadowCastingMode.Off;
            lr.receiveShadows = false;
            lr.sharedMaterial = m;
        }

        /// <summary>Direction the i-th drawn arrow points in the world right now (0, 1, 2 = shown X, Y, Z). For tests.</summary>
        public Vector3 ArrowWorldDirection(int i)
        {
            if (root == null || arrows[i] == null) return Vector3.zero;
            LineRenderer shaft = arrows[i].Find("shaft").GetComponent<LineRenderer>();
            Vector3 a = shaft.transform.TransformPoint(shaft.GetPosition(0));
            Vector3 b = shaft.transform.TransformPoint(shaft.GetPosition(1));
            return (b - a).normalized;
        }

        /// <summary>Copy the spacecraft's pose now (also called by tests right after a frame is applied).</summary>
        public void Sync()
        {
            if (root == null) return;
            root.gameObject.SetActive(visible);
            root.SetPositionAndRotation(viz.spacecraft.position, viz.spacecraft.rotation);
            for (int i = 0; i < 3; i++)
            {
                if (labels[i] == null) continue;
                labels[i].gameObject.SetActive(showLabels);
                if (!showLabels || !visible) continue;
                Vector3 tip = root.TransformPoint(labelDirs[i] * (halfLengthMeters * scale));
                labels[i].PlaceAtTip(tip, root.TransformDirection(labelDirs[i]));
            }
        }

        void LateUpdate()   // after VizController has rotated the spacecraft this frame
        {
            Sync();
        }

        void OnGUI()
        {
            Event e = Event.current;
            if (e != null && e.type == EventType.KeyDown && e.keyCode == KeyCode.X)
            {
                visible = !visible;
                e.Use();
            }
        }

        void OnDestroy()
        {
            AxisConvention.Changed -= Build;
            if (root != null) Destroy(root.gameObject);
        }
    }
}
