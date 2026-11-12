using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace EOSAT1
{
    /// <summary>
    /// Draws the spacecraft's orbit around the Earth from the data itself.
    ///
    ///   - CSV replay: the WHOLE data file is the path. The part already flown is DOTTED, the part still to come
    ///     is SOLID. Nothing is predicted: every point is a recorded simulator position.
    ///   - Live feed (TCP): only the positions received so far exist, so only the dotted past trace is drawn.
    ///   - Colour comes from each frame's own sun.in_eclipse flag: blue in the Earth's shadow, yellow in sunlight.
    ///
    /// The line is built as a flat ribbon that always faces the camera, with its width set as an angle, so it looks
    /// equally thick next to the spacecraft and on the far side of the orbit (also in VR). It is opaque, so the Earth
    /// hides the far side of the orbit (and shows it faintly while the Earth is see-through in eclipse).
    ///
    /// Setup: an empty GameObject with this component. Delete it (or untick it) to remove the orbit path.
    /// </summary>
    public class OrbitPath : MonoBehaviour
    {
        [Header("Wiring (found automatically when empty)")]
        public VizController viz;
        public CameraRig cameraRig;
        [Tooltip("Data file the path is drawn from. Empty = the Controller's Csv File.")]
        public TextAsset dataFile;

        [Header("Look")]
        [Tooltip("Line thickness as a viewing angle (degrees), so it looks the same near and far.")]
        public float lineWidthDeg = 0.12f;
        [Tooltip("Spacing of the dots on the past part, as a viewing angle (degrees). Smaller = more, finer dots.")]
        [Range(0.3f, 10f)] public float dotSpacingDeg = 1.2f;
        [Tooltip("How much of each dot spacing is drawn (0.5 = dots and gaps the same length).")]
        [Range(0.1f, 0.9f)] public float dotFraction = 0.5f;
        [Tooltip("Do not draw the parts of the orbit that are behind the Earth as seen from the camera.")]
        public bool hideBehindEarth = true;
        public Color sunlitColor = new Color(0.85f, 0.72f, 0.15f);    // kept below the bloom threshold
        public Color eclipseColor = new Color(0.25f, 0.50f, 0.85f);

        struct Pt { public Vector3 km; public bool eclipse; public double met; }

        readonly List<Pt> pts = new List<Pt>();
        bool fromFile;
        long lastSeq = long.MinValue;
        const int MaxLivePoints = 4000;

        MeshFilter sunFilter, eclFilter;
        Mesh sunMesh, eclMesh;
        readonly List<Vector3> sunV = new List<Vector3>(), eclV = new List<Vector3>();
        readonly List<int> sunT = new List<int>(), eclT = new List<int>();
        Vector3 camPos;
        float tanHalf;
        Vector3 earthCentre;
        float earthRadius;

        void Start()
        {
            if (viz == null) viz = FindAnyObjectByType<VizController>();
            if (cameraRig == null) cameraRig = FindAnyObjectByType<CameraRig>();
            if (viz == null || viz.earth == null)
            {
                Debug.LogWarning("OrbitPath: needs the VizController (with its Earth slot) in the scene.");
                enabled = false;
                return;
            }

            TextAsset ta = dataFile != null ? dataFile
                         : viz.sourceKind == VizController.SourceKind.CsvFile ? viz.csvFile : null;
            if (ta != null) LoadFile(ta);

            sunFilter = MakeLayer("OrbitPath_Sunlit", sunlitColor, out sunMesh);
            eclFilter = MakeLayer("OrbitPath_Eclipse", eclipseColor, out eclMesh);
        }

        void LoadFile(TextAsset ta)
        {
            // same code path as the replay itself: CSV row -> JSON line -> FrameParser
            var src = new CsvFrameSource(ta.text, 1.0, false);
            foreach (string json in src.JsonRows)
            {
                StateFrame f;
                string err;
                if (FrameParser.Parse(json, out f, out err) == ParseKind.State)
                    pts.Add(new Pt { km = AxisConverter.Vec(f.PosEciKm), eclipse = f.InEclipse, met = f.MetS });
            }
            fromFile = pts.Count > 1;
            if (!fromFile) pts.Clear();
        }

        MeshFilter MakeLayer(string name, Color color, out Mesh mesh)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            mesh = new Mesh { name = name, indexFormat = IndexFormat.UInt32 };
            mesh.MarkDynamic();
            var mf = go.AddComponent<MeshFilter>();
            mf.sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = MakeMaterial(color);
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;
            return mf;
        }

        static Material MakeMaterial(Color c)
        {
            Shader sh = Shader.Find("Universal Render Pipeline/Unlit");
            if (sh == null) sh = Shader.Find("Unlit/Color");
            var m = new Material(sh);
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
            if (m.HasProperty("_Color")) m.SetColor("_Color", c);
            return m;
        }

        void LateUpdate()   // after VizController has placed the Earth and the camera this frame
        {
            if (sunMesh == null) return;

            // The path is built in scene coordinates, so this object must sit exactly on the scene origin (where the
            // spacecraft is). "Create Empty" drops new objects wherever the Scene view is looking, so lock it here.
            if (transform.parent != null) transform.SetParent(null, false);
            transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            transform.localScale = Vector3.one;

            // live feed: collect positions as they arrive (past trace only)
            if (!fromFile)
            {
                StateFrame f = viz.CurrentFrame;
                if (f != null && !viz.IsFrozen && f.Seq != lastSeq)
                {
                    lastSeq = f.Seq;
                    pts.Add(new Pt { km = AxisConverter.Vec(f.PosEciKm), eclipse = f.InEclipse, met = f.MetS });
                    if (pts.Count > MaxLivePoints) pts.RemoveAt(0);
                }
            }

            sunV.Clear(); sunT.Clear(); eclV.Clear(); eclT.Clear();
            if (pts.Count >= 2)
            {
                Camera cam = cameraRig != null && cameraRig.cam != null ? cameraRig.cam : Camera.main;
                camPos = cam != null ? cam.transform.position : Vector3.zero;
                tanHalf = Mathf.Tan(lineWidthDeg * 0.5f * Mathf.Deg2Rad);
                BuildPath();
            }
            Upload(sunMesh, sunV, sunT);
            Upload(eclMesh, eclV, eclT);
        }

        void BuildPath()
        {
            float k = viz.kmToUnits;
            Vector3 earthPos = viz.earth.position;     // the Earth's centre is at -position (scaled), so a point
                                                       // at ECI position p (km) sits at p * k + earthPos in the scene
            Vector3 scKm = -earthPos / Mathf.Max(k, 1e-9f);   // where the spacecraft is drawn right now (km)
            earthCentre = earthPos;
            earthRadius = viz.EarthScaleRadiusKm * k;

            // the spacecraft (scene origin) splits the path into past and future
            int split = fromFile ? FindSplit(scKm) : pts.Count - 1;
            Vector3 here = Vector3.zero;

            // past: dotted, measured backwards from the spacecraft so the pattern stays still on screen
            BeginDots();
            DottedSegment(here, W(split, k, earthPos), pts[split].eclipse);
            for (int i = split; i > 0; i--) DottedSegment(W(i, k, earthPos), W(i - 1, k, earthPos), pts[i - 1].eclipse);

            // future: solid, from the spacecraft onwards
            if (!fromFile || split >= pts.Count - 1) return;
            AddQuad(here, W(split + 1, k, earthPos), pts[split].eclipse);
            for (int i = split + 1; i < pts.Count - 1; i++) AddQuad(W(i, k, earthPos), W(i + 1, k, earthPos), pts[i].eclipse);
        }

        Vector3 W(int i, float k, Vector3 earthPos) { return pts[i].km * k + earthPos; }

        /// <summary>Index of the data point just before the spacecraft's current (interpolated) position.</summary>
        int FindSplit(Vector3 scKm)
        {
            // start from the frame on screen (by mission time), then pick the nearest segment around it;
            // using time first avoids confusing the start and end of a closed orbit
            int guess = 0;
            StateFrame cur = viz.CurrentFrame;
            if (cur != null)
            {
                double best = double.MaxValue;
                for (int i = 0; i < pts.Count; i++)
                {
                    double d = System.Math.Abs(pts[i].met - cur.MetS);
                    if (d < best) { best = d; guess = i; }
                }
            }
            int bestSeg = Mathf.Clamp(guess - 1, 0, pts.Count - 2);
            float bestDist = float.MaxValue;
            for (int i = Mathf.Max(0, guess - 3); i <= Mathf.Min(pts.Count - 2, guess + 2); i++)
            {
                float d = DistToSegment(scKm, pts[i].km, pts[i + 1].km);
                if (d < bestDist) { bestDist = d; bestSeg = i; }
            }
            return bestSeg;
        }

        static float DistToSegment(Vector3 p, Vector3 a, Vector3 b)
        {
            Vector3 ab = b - a;
            float t = ab.sqrMagnitude > 0f ? Mathf.Clamp01(Vector3.Dot(p - a, ab) / ab.sqrMagnitude) : 0f;
            return (p - (a + ab * t)).magnitude;
        }

        // ---- dotted past trace -------------------------------------------------------------
        // Dots are laid out by distance along the path measured BACK from the spacecraft, not tied to the data
        // points, so they do not stream past while the replay runs. Their spacing grows with distance (a fixed
        // viewing angle), so they look equally small next to the spacecraft and on the far side of the orbit.

        float walked;        // distance along the past path covered so far (scene units)
        float dotStart;      // start of the current dot period
        float dotPeriod;     // length of the current dot period

        void BeginDots()
        {
            walked = 0f;
            dotStart = 0f;
            dotPeriod = NextPeriod(0f);
        }

        float NextPeriod(float s)
        {
            // near the spacecraft the viewer is about one camera distance from the line, further out about s
            float near = Mathf.Max(0.5f, Vector3.Distance(camPos, Vector3.zero));
            return Mathf.Max(s, near) * Mathf.Tan(dotSpacingDeg * Mathf.Deg2Rad);
        }

        void DottedSegment(Vector3 a, Vector3 b, bool eclipse)
        {
            float len = Vector3.Distance(a, b);
            if (len <= 0f) return;
            float segStart = walked, segEnd = walked + len;
            int guard = 0;
            while (dotStart < segEnd && guard++ < 100000)
            {
                float on0 = dotStart, on1 = dotStart + dotPeriod * dotFraction;
                float c0 = Mathf.Max(on0, segStart), c1 = Mathf.Min(on1, segEnd);
                if (c1 > c0)
                    AddQuad(Vector3.Lerp(a, b, (c0 - segStart) / len), Vector3.Lerp(a, b, (c1 - segStart) / len), eclipse);
                if (on1 > segEnd) break;                       // this dot continues into the next segment
                if (dotStart + dotPeriod > segEnd) { break; }  // next dot starts in the next segment
                dotStart += dotPeriod;
                dotPeriod = NextPeriod(dotStart);
            }
            walked = segEnd;
            // move on to the next dot if the current period has ended inside this segment
            while (dotStart + dotPeriod <= walked && guard++ < 100000)
            {
                dotStart += dotPeriod;
                dotPeriod = NextPeriod(dotStart);
            }
        }

        /// <summary>True when the Earth is between the camera and point p (the point is beyond the horizon).</summary>
        bool HiddenByEarth(Vector3 p)
        {
            // ray from the camera to p against the Earth sphere, in double precision (distances are ~7,000 units)
            double dx = p.x - camPos.x, dy = p.y - camPos.y, dz = p.z - camPos.z;
            double len = System.Math.Sqrt(dx * dx + dy * dy + dz * dz);
            if (len < 1e-6) return false;
            dx /= len; dy /= len; dz /= len;
            double mx = camPos.x - earthCentre.x, my = camPos.y - earthCentre.y, mz = camPos.z - earthCentre.z;
            double b = mx * dx + my * dy + mz * dz;
            double c = mx * mx + my * my + mz * mz - (double)earthRadius * earthRadius;
            double disc = b * b - c;
            if (disc < 0) return false;
            double t = -b - System.Math.Sqrt(disc);     // where the ray first meets the Earth
            return t > 0 && t < len - 1e-3;
        }

        /// <summary>Draws only the part of a to b that is not behind the Earth.</summary>
        void AddQuad(Vector3 a, Vector3 b, bool eclipse)
        {
            if (hideBehindEarth && earthRadius > 0f)
            {
                bool ha = HiddenByEarth(a), hb = HiddenByEarth(b);
                if (ha && hb) return;
                if (ha != hb)
                {
                    // find the horizon crossing along the segment, then keep the visible part
                    float lo = 0f, hi = 1f;                       // lo stays on a's side, hi on b's side
                    for (int i = 0; i < 14; i++)
                    {
                        float mid = (lo + hi) * 0.5f;
                        if (HiddenByEarth(Vector3.Lerp(a, b, mid)) == ha) lo = mid; else hi = mid;
                    }
                    Vector3 cut = Vector3.Lerp(a, b, ha ? hi : lo);
                    if (ha) a = cut; else b = cut;
                }
            }
            DrawQuad(a, b, eclipse);
        }

        /// <summary>A flat strip from a to b that faces the camera, as wide as lineWidthDeg at each end.</summary>
        void DrawQuad(Vector3 a, Vector3 b, bool eclipse)
        {
            Vector3 dir = b - a;
            if (dir.sqrMagnitude < 1e-12f) return;
            Vector3 side = Vector3.Cross(dir, camPos - (a + b) * 0.5f);
            if (side.sqrMagnitude < 1e-12f) return;
            side.Normalize();
            float wa = Vector3.Distance(camPos, a) * tanHalf;
            float wb = Vector3.Distance(camPos, b) * tanHalf;

            List<Vector3> v = eclipse ? eclV : sunV;
            List<int> t = eclipse ? eclT : sunT;
            int n = v.Count;
            v.Add(a + side * wa); v.Add(a - side * wa); v.Add(b + side * wb); v.Add(b - side * wb);
            // both windings, so the strip is visible from either side
            t.Add(n); t.Add(n + 2); t.Add(n + 1);  t.Add(n + 1); t.Add(n + 2); t.Add(n + 3);
            t.Add(n); t.Add(n + 1); t.Add(n + 2);  t.Add(n + 1); t.Add(n + 3); t.Add(n + 2);
        }

        static void Upload(Mesh m, List<Vector3> v, List<int> t)
        {
            m.Clear();
            m.SetVertices(v);
            m.SetTriangles(t, 0);
            m.RecalculateBounds();
        }

        void OnDestroy()
        {
            if (sunMesh != null) Destroy(sunMesh);
            if (eclMesh != null) Destroy(eclMesh);
        }
    }
}
