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
    ///
    /// 30 Nov 2026: while the spacecraft is in contact (mission.in_contact), the Earth arrow and its reach line go to
    /// the ground station it is talking to (mission.ground_station), labelled with its name. Out of contact it is the
    /// Earth-centre arrow as before. Switch: earthToStation.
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
        [Tooltip("30 Nov 2026: while the spacecraft is in contact, the Earth arrow points at the ground station it is talking to " +
                 "(label: the station's name) instead of the Earth's centre. Untick for the plain Earth-centre arrow.")]
        public bool earthToStation = true;

        /// <summary>
        /// The simulator's ground stations (name, latitude, longitude in degrees), copied from the client's vr_stub.py
        /// (GROUND_STATIONS). mission.ground_station names one of these while mission.in_contact is true.
        /// </summary>
        public static readonly (string name, double lat, double lon)[] Stations =
        {
            ("Iqaluit", 63.747, -68.518),
            ("Troll", -72.012, 2.535),
            ("Svalbard", 78.2297, 15.3975),
            ("Inuvik", 68.3195, -133.5495),
            ("O'Higgins", -63.3211, -57.9008),
        };

        /// <summary>The station's point in the Earth's own (mesh) axes, or false if the name is not in the table.</summary>
        public static bool StationLocal(string name, out Vector3 local)
        {
            local = Vector3.zero;
            if (string.IsNullOrEmpty(name)) return false;
            foreach (var st in Stations)
            {
                if (!string.Equals(st.name, name.Trim(), System.StringComparison.OrdinalIgnoreCase)) continue;
                // the same ellipsoid point as EarthMesh (radius 0.5 before the Earth's scale), with AxisConverter's swap
                double lat = st.lat * System.Math.PI / 180.0, lon = st.lon * System.Math.PI / 180.0;
                double sLat = System.Math.Sin(lat), cLat = System.Math.Cos(lat);
                double n = 0.5 / System.Math.Sqrt(1.0 - EarthMesh.E2 * sLat * sLat);
                local = new Vector3((float)(n * cLat * System.Math.Cos(lon)), (float)(n * (1.0 - EarthMesh.E2) * sLat), (float)(n * cLat * System.Math.Sin(lon)));
                return true;
            }
            return false;
        }

        /// <summary>True while the Earth arrow points at a ground station; StationName is its name.</summary>
        public bool StationLinked { get; private set; }
        bool noContact;
        public string StationName { get; private set; } = "";
        /// <summary>World point the Earth arrow is aimed at: the station while linked, else the Earth's centre (tests).</summary>
        public Vector3 EarthTargetWorld { get; private set; }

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
            // (30 Nov 2026) the Earth label sits on the Earth, far away: about a third of the Sun label's size, so it
            // reads as distant instead of filling the view (the size is still kept at any distance)
            earthLabel.heightMeters = 0.012f;
            sunLabel.constantApparentSize = true;
            Loc.Changed += Relabel;
            if (!subscribed) { viz.PoseApplied += OnPose; subscribed = true; }
        }

        void Relabel()
        {
            if (earthLabel != null)
                earthLabel.text.text = StationLinked ? Loc.T("vec_station", StationName)
                    : noContact ? Loc.T("vec_earth_nocontact") : Loc.T("vec_earth");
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
            float earthReachTo = viz.earth != null ? (viz.earth.position - root.position).magnitude : p.PosKm.magnitude * viz.kmToUnits;
            Vector3 earthTarget = viz.earth != null ? viz.earth.position : root.position - p.PosKm * viz.kmToUnits;

            // in contact: aim at the ground station instead (its point on the Earth, which turns with the Earth)
            Vector3 stLocal;
            bool linked = earthToStation && frame != null && frame.InContact && viz.earth != null
                          && StationLocal(frame.GroundStation, out stLocal);
            if (linked)
            {
                StationLocal(frame.GroundStation, out stLocal);
                earthTarget = viz.earth.TransformPoint(stLocal);
                Vector3 d = earthTarget - root.position;
                if (d.sqrMagnitude > 1e-6f) { toEarth = d.normalized; earthReachTo = d.magnitude; }
                else linked = false;
            }
            string name = linked ? frame.GroundStation.Trim() : "";
            // the data says out of contact: the arrow goes to the Earth's centre, labelled so (no station to point at)
            bool nc = earthToStation && !linked && frame != null && frame.HasContact && !frame.InContact;
            if (linked != StationLinked || name != StationName || nc != noContact)
            {
                StationLinked = linked;
                StationName = name;
                noContact = nc;
                Relabel();
            }
            EarthTargetWorld = earthTarget;

            Vector3 toSun = p.SunDir.sqrMagnitude > 1e-8f ? p.SunDir.normalized : Vector3.forward;
            Point(earthArrow, toEarth);
            Point(sunArrow, toSun);
            // the reach lines: from the arrow tip to the Earth's centre (or the station) and to the Sun disc (local units of the arrow)
            float tipLocal = lengthMeters * scale;
            Reach(earthReach, tipLocal, earthReachTo);
            Reach(sunReach, tipLocal, viz.sunDisc != null ? viz.SunDiscDistance : 20000f);

            float tip = lengthMeters * scale;
            // (30 Nov 2026) the Earth label sits on the Earth, at the far end of the line: on the ground station while
            // in contact, otherwise on the ground straight below. It is lifted just off the surface towards the
            // spacecraft so the Earth never covers it, and keeps its apparent size at that distance.
            Vector3 ground = earthTarget;
            if (!StationLinked && viz.earth != null)
                ground = viz.earth.position - toEarth * (viz.earth.lossyScale.x * 0.5f);
            earthLabel.PlaceAtTip(ground, -toEarth);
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
