using UnityEngine;
using UnityEngine.Rendering;

namespace EOSAT1
{
    /// <summary>
    /// Two arrows from the spacecraft that the client asked for by name:
    ///
    ///   spacecraft -> Earth   towards the Earth's centre (the point directly below is where it meets the ground)
    ///   spacecraft -> Sun     towards the Sun
    ///
    /// Both come straight from the frame on screen: the Earth direction is -position, the Sun direction is
    /// sun.dir_eci, converted by AxisConverter like everything else. They are updated in the same call that
    /// puts a frame on screen (VizController.PoseApplied), so they can never lag the spacecraft; LP Test 2
    /// checks them against the raw data on every frame.
    ///
    /// Each can be switched on and off (VR menu, or keys V = Earth vector, B = Sun vector on the desktop).
    ///
    /// 27 Nov 2026: each arrow carries on as a straight "reach" line all the way to its body: the Earth line to the
    /// Earth's centre (through the see-through Earth), the Sun line to the Sun disc. The arrowhead and the label stay
    /// near the spacecraft, where the direction is read. The reach line widens with distance so that it keeps about
    /// the same apparent width from the viewer near the spacecraft, instead of thinning to nothing.
    /// </summary>
    public class ReferenceVectors : MonoBehaviour
    {
        public VizController viz;
        [Tooltip("Arrow length in real metres.")]
        public float lengthMeters = 0.75f;
        [Tooltip("Line thickness in real metres.")]
        public float widthMeters = 0.006f;
        public bool showEarthVector = true;
        public bool showSunVector = true;
        public bool showLabels = true;

        // below the bloom threshold (0.9), and different from the red / green / blue of the axes
        public static readonly Color EarthColor = new Color(0.25f, 0.80f, 0.85f);   // cyan
        // orange (29 Nov 2026; was amber, too close to the yellow sunlit orbit line): the hue of RGB (1.0, 0.55, 0.0),
        // scaled to stay under the bloom threshold. Well apart from the red X axis (0.85, 0.20, 0.20) and the yellow
        // orbit line (0.85, 0.72, 0.15). The arrow, its reach line and its "Sun" label all use it.
        public static readonly Color SunColor = new Color(0.89f, 0.49f, 0.0f);      // orange

        Transform root, earthArrow, sunArrow;
        LineRenderer earthReach, sunReach;
        WorldLabel earthLabel, sunLabel;
        float scale = 1f;
        bool subscribed;

        void Start()
        {
            if (viz == null) viz = FindAnyObjectByType<VizController>();
            if (viz == null || viz.spacecraft == null)
            {
                Debug.LogWarning("ReferenceVectors: needs the VizController with its Spacecraft slot.");
                enabled = false;
                return;
            }
            EnsureBuilt();
        }

        void EnsureBuilt()
        {
            if (root != null) return;
            scale = Mathf.Max(viz.modelScale, 0.0001f);
            root = new GameObject("ReferenceVectors").transform;
            earthArrow = MakeArrow("Vector to Earth", EarthColor);
            sunArrow = MakeArrow("Vector to Sun", SunColor);
            earthReach = Line(earthArrow, "reach", Vector3.forward * (lengthMeters * scale), Vector3.forward * (lengthMeters * scale * 2f), widthMeters * scale * 0.6f, widthMeters * scale * 0.6f, SceneKit.Unlit(EarthColor));
            sunReach = Line(sunArrow, "reach", Vector3.forward * (lengthMeters * scale), Vector3.forward * (lengthMeters * scale * 2f), widthMeters * scale * 0.6f, widthMeters * scale * 0.6f, SceneKit.Unlit(SunColor));
            earthLabel = SceneKit.Label(root, Loc.T("vec_earth"), EarthColor, 0.035f);
            sunLabel = SceneKit.Label(root, Loc.T("vec_sun"), SunColor, 0.035f);
            earthLabel.constantApparentSize = true;   // readable and on the arrow tip near and far
            sunLabel.constantApparentSize = true;
            Loc.Changed += Relabel;
            if (!subscribed) { viz.PoseApplied += OnPose; subscribed = true; }
        }

        void Relabel()
        {
            if (earthLabel != null) earthLabel.text.text = Loc.T("vec_earth");
            if (sunLabel != null) sunLabel.text.text = Loc.T("vec_sun");
        }

        Transform MakeArrow(string name, Color color)
        {
            // built pointing along local +Z; the whole object is then turned to the wanted direction
            var go = new GameObject(name);
            go.transform.SetParent(root, false);
            float len = lengthMeters * scale;
            float w = widthMeters * scale;
            Material m = SceneKit.Unlit(color);
            Line(go.transform, "shaft", Vector3.zero, Vector3.forward * (len * 0.92f), w, w, m);
            Line(go.transform, "head", Vector3.forward * (len * 0.92f), Vector3.forward * len, w * 5f, 0f, m);
            return go.transform;
        }

        static LineRenderer Line(Transform parent, string name, Vector3 a, Vector3 b, float startWidth, float endWidth, Material m)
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
            return lr;
        }

        void OnPose(StateFrame frame, ScenePose p)
        {
            if (root == null) return;
            root.position = viz.spacecraft.position;

            Vector3 toEarth = (-p.PosKm).normalized;                 // Earth centre is at -position
            Vector3 toSun = p.SunDir.sqrMagnitude > 1e-8f ? p.SunDir.normalized : Vector3.forward;
            Point(earthArrow, toEarth);
            Point(sunArrow, toSun);
            // the reach lines: from the arrow tip to the Earth's centre and to the Sun disc (local units of the arrow)
            float tipLocal = lengthMeters * scale;
            Reach(earthReach, tipLocal, viz.earth != null ? (viz.earth.position - root.position).magnitude : p.PosKm.magnitude * viz.kmToUnits);
            Reach(sunReach, tipLocal, viz.sunDisc != null ? viz.SunDiscDistance : 20000f);

            float tip = lengthMeters * scale;
            earthLabel.PlaceAtTip(root.position + toEarth * tip, toEarth);
            sunLabel.PlaceAtTip(root.position + toSun * tip, toSun);

            earthArrow.gameObject.SetActive(showEarthVector);
            sunArrow.gameObject.SetActive(showSunVector);
            earthLabel.gameObject.SetActive(showEarthVector && showLabels);
            sunLabel.gameObject.SetActive(showSunVector && showLabels);
        }

        void Reach(LineRenderer lr, float tip, float to)
        {
            to = Mathf.Max(tip * 1.01f, to);
            lr.SetPosition(0, Vector3.forward * tip);
            lr.SetPosition(1, Vector3.forward * to);
            float w = widthMeters * scale * 0.6f;
            lr.startWidth = w;
            lr.endWidth = w * (to + 2f) / (tip + 2f);      // about the same apparent width from a viewer ~2 m away
        }

        /// <summary>World points where the reach lines end (tests: the Earth's centre and the Sun disc).</summary>
        public Vector3 EarthReachEnd { get { return earthReach != null ? earthReach.transform.TransformPoint(earthReach.GetPosition(1)) : Vector3.zero; } }
        public Vector3 SunReachEnd { get { return sunReach != null ? sunReach.transform.TransformPoint(sunReach.GetPosition(1)) : Vector3.zero; } }

        /// <summary>Tests: every line of an arrow (shaft, head, reach) on one straight line, in degrees off it (worst).</summary>
        public float StraightnessDeg(bool earthVec)
        {
            Transform a = earthVec ? earthArrow : sunArrow;
            if (a == null) return 999f;
            Vector3 dir = a.forward, o = a.position, worst = Vector3.zero;
            float w = 0f;
            foreach (LineRenderer lr in a.GetComponentsInChildren<LineRenderer>(true))
                for (int i = 0; i < lr.positionCount; i++)
                {
                    Vector3 v = lr.transform.TransformPoint(lr.GetPosition(i)) - o;
                    if (v.magnitude < 1e-4f) continue;
                    // double-precision atan2 (Vector3.Angle's acos stops at about 0.02 deg)
                    double cx = v.y * (double)dir.z - v.z * (double)dir.y, cy = v.z * (double)dir.x - v.x * (double)dir.z, cz = v.x * (double)dir.y - v.y * (double)dir.x;
                    double dot = v.x * (double)dir.x + v.y * (double)dir.y + v.z * (double)dir.z;
                    w = Mathf.Max(w, (float)(System.Math.Atan2(System.Math.Sqrt(cx * cx + cy * cy + cz * cz), dot) * 180.0 / System.Math.PI));
                }
            return w;
        }

        static void Point(Transform arrow, Vector3 dir)
        {
            Vector3 up = Mathf.Abs(Vector3.Dot(dir, Vector3.up)) > 0.99f ? Vector3.right : Vector3.up;
            arrow.rotation = Quaternion.LookRotation(dir, up);
        }

        /// <summary>Direction the drawn Earth arrow points in the world right now, read back from the line itself (for tests).</summary>
        public Vector3 EarthArrowDirection { get { return DrawnDirection(earthArrow); } }
        /// <summary>Direction the drawn Sun arrow points in the world right now (for tests).</summary>
        public Vector3 SunArrowDirection { get { return DrawnDirection(sunArrow); } }

        static Vector3 DrawnDirection(Transform arrow)
        {
            if (arrow == null) return Vector3.zero;
            LineRenderer shaft = arrow.Find("shaft").GetComponent<LineRenderer>();
            Vector3 a = shaft.transform.TransformPoint(shaft.GetPosition(0));
            Vector3 b = shaft.transform.TransformPoint(shaft.GetPosition(1));
            return (b - a).normalized;
        }

        void OnGUI()
        {
            Event e = Event.current;
            if (e == null || e.type != EventType.KeyDown) return;
            if (e.keyCode == KeyCode.V) { showEarthVector = !showEarthVector; e.Use(); }
            else if (e.keyCode == KeyCode.B) { showSunVector = !showSunVector; e.Use(); }
        }

        void OnDestroy()
        {
            Loc.Changed -= Relabel;
            if (subscribed && viz != null) viz.PoseApplied -= OnPose;
            if (root != null) Destroy(root.gameObject);
        }
    }
}
