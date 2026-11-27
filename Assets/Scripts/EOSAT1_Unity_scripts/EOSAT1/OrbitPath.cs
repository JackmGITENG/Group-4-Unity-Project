using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace EOSAT1
{
    /// <summary>
    /// Draws the spacecraft's orbit around the Earth from the data itself. The part already flown is DOTTED, the part
    /// still to come is SOLID, and it works the same for every data source (27 Nov 2026):
    ///
    ///   - CSV replay or a recorded session: the WHOLE file is the path (every point is a recorded position).
    ///   - Live feed (TCP or the cloud WebSocket): the positions received so far (OrbitHistory: in simulator-time
    ///     order, never joined across a gap or a restart) plus a PREDICTED path one orbit ahead, carried forward from
    ///     the newest position and velocity (OrbitPredict).
    ///   - Going back in time (Time page) only moves the split between dotted and solid: the history is not changed.
    ///   - Changing the data source starts the path again from the new source.
    ///   - Colour comes from each frame's own sun.in_eclipse flag (predicted points: the Earth's shadow): blue in the
    ///     Earth's shadow, yellow in sunlight.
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
        [Tooltip("Data file the path is drawn from while no CSV source is running. Empty = none (the source decides).")]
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
        [Tooltip("Live feeds: draw the predicted path (one orbit ahead, from the newest position and velocity).")]
        public bool showPrediction = true;
        public Color sunlitColor = new Color(0.85f, 0.72f, 0.15f);    // kept below the bloom threshold
        public Color eclipseColor = new Color(0.25f, 0.50f, 0.85f);

        readonly List<OrbitPoint> filePts = new List<OrbitPoint>();
        readonly OrbitHistory history = new OrbitHistory();
        readonly List<OrbitPoint> predicted = new List<OrbitPoint>(512);
        bool fromFile;
        double predictedFrom = double.NaN;
        bool subscribed;
        IFrameSource loadedFor;      // the source the path was built for (VizController sets its first one directly)

        MeshFilter sunFilter, eclFilter;
        Mesh sunMesh, eclMesh;
        readonly List<Vector3> sunV = new List<Vector3>(), eclV = new List<Vector3>();
        readonly List<int> sunT = new List<int>(), eclT = new List<int>();
        Vector3 camPos;
        float tanHalf;
        Vector3 earthCentre;
        float earthRadius;

        // ---- for the tests (LP Test 24) and the Info page
        /// <summary>True while the path is a whole file (CSV / recording); false for a live feed.</summary>
        public bool FromFile { get { return fromFile; } }
        public OrbitHistory History { get { return history; } }
        public IList<OrbitPoint> Predicted { get { return predicted; } }
        /// <summary>The points the path is drawn through now (the file, or the live history).</summary>
        public IList<OrbitPoint> PathPoints { get { return fromFile ? (IList<OrbitPoint>)filePts : history.Points; } }
        /// <summary>Index of the point just before the spacecraft at the last drawing (-1 before the first).</summary>
        public int LastSplit { get; private set; }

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
            sunFilter = MakeLayer("OrbitPath_Sunlit", sunlitColor, out sunMesh);
            eclFilter = MakeLayer("OrbitPath_Eclipse", eclipseColor, out eclMesh);
            LastSplit = -1;
            Subscribe();
            Reload();
        }

        void OnEnable() { Subscribe(); }

        void Subscribe()
        {
            if (subscribed || viz == null) return;
            viz.FrameReceived += OnFrame;
            viz.SourceChanged += Reload;
            subscribed = true;
        }

        void OnDestroy()
        {
            if (subscribed && viz != null) { viz.FrameReceived -= OnFrame; viz.SourceChanged -= Reload; }
            if (sunMesh != null) Destroy(sunMesh);
            if (eclMesh != null) Destroy(eclMesh);
        }

        /// <summary>The data source changed (or the app started): start the path again from it.</summary>
        public void Reload()
        {
            filePts.Clear();
            history.Clear();
            predicted.Clear();
            predictedFrom = double.NaN;
            fromFile = false;
            loadedFor = viz != null ? viz.Source : null;

            var csv = viz != null ? viz.Source as CsvFrameSource : null;
            if (csv != null) LoadRows(csv.JsonRows);
            else if (viz != null && viz.Source == null && dataFile != null) LoadRows(new CsvFrameSource(dataFile.text, 1.0, false).JsonRows);
            fromFile = filePts.Count > 1;
            if (!fromFile) filePts.Clear();
        }

        void LoadRows(IList<string> rows)
        {
            // same code path as the replay itself: CSV row -> JSON line -> FrameParser
            foreach (string json in rows)
            {
                StateFrame f;
                string err;
                if (FrameParser.Parse(json, out f, out err) == ParseKind.State) filePts.Add(OrbitHistory.PointOf(f));
            }
        }

        /// <summary>Every frame taken from the data source, in arrival order (live feeds only).</summary>
        public void OnFrame(StateFrame f)
        {
            if (viz != null && viz.Source != loadedFor) Reload();
            if (fromFile || f == null) return;
            if (!history.Add(f)) return;
            UpdatePrediction(f);
        }

        void UpdatePrediction(StateFrame f)
        {
            predicted.Clear();
            predictedFrom = double.NaN;
            if (!showPrediction) return;
            List<OrbitPoint> h = history.Points;
            int n = h.Count;
            if (n == 0) return;
            OrbitPoint newest = h[n - 1];
            Vector3 vel;
            if (f.HasVel) vel = AxisConverter.Vec(f.VelEciKmS);
            else if (n >= 2 && !newest.breakBefore && newest.t - h[n - 2].t <= 30.0)
                vel = (newest.km - h[n - 2].km) / (float)(newest.t - h[n - 2].t);   // no velocity in the frame: from the last step
            else return;
            if (OrbitPredict.Predict(newest.km, vel, newest.t, AxisConverter.Vec(f.SunDirEci), predicted)) predictedFrom = newest.t;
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
            mr.sharedMaterial = SceneKit.Unlit(color);   // copy of a material asset, so the shader is present in a build
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;
            return mf;
        }

        void LateUpdate()   // after VizController has placed the Earth and the camera this frame
        {
            if (sunMesh == null) return;
            if (viz.Source != loadedFor) Reload();

            // The path is built in scene coordinates, so this object must sit exactly on the scene origin (where the
            // spacecraft is). "Create Empty" drops new objects wherever the Scene view is looking, so lock it here.
            if (transform.parent != null) transform.SetParent(null, false);
            transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            transform.localScale = Vector3.one;

            sunV.Clear(); sunT.Clear(); eclV.Clear(); eclT.Clear();
            IList<OrbitPoint> pts = PathPoints;
            if (pts.Count >= 2 && viz.CurrentFrame != null)
            {
                Camera cam = cameraRig != null && cameraRig.cam != null ? cameraRig.cam : Camera.main;
                camPos = cam != null ? cam.transform.position : Vector3.zero;
                tanHalf = Mathf.Tan(lineWidthDeg * 0.5f * Mathf.Deg2Rad);
                BuildPath(pts);
            }
            Upload(sunMesh, sunV, sunT);
            Upload(eclMesh, eclV, eclT);
        }

        void BuildPath(IList<OrbitPoint> pts)
        {
            float k = viz.kmToUnits;
            Vector3 earthPos = viz.earth.position;     // the Earth's centre is at -position (scaled), so a point
                                                       // at ECI position p (km) sits at p * k + earthPos in the scene
            Vector3 scKm = -earthPos / Mathf.Max(k, 1e-9f);   // where the spacecraft is drawn right now (km)
            earthCentre = earthPos;
            earthRadius = viz.EarthScaleRadiusKm * k;

            // the spacecraft (scene origin) splits the path into past and future, for every source the same way
            int split = FindSplit(pts, scKm);
            LastSplit = split;
            Vector3 here = Vector3.zero;

            // past: dotted, measured backwards from the spacecraft so the pattern stays still on screen
            BeginDots();
            DottedSegment(here, W(pts[split], k, earthPos), pts[split].eclipse);
            for (int i = split; i > 0; i--)
                if (!pts[i].breakBefore) DottedSegment(W(pts[i], k, earthPos), W(pts[i - 1], k, earthPos), pts[i - 1].eclipse);

            // future: solid, from the spacecraft onwards (the rest of the file, or the rest of the live history ...)
            int last = pts.Count - 1;
            if (split < last && !pts[split + 1].breakBefore) AddQuad(here, W(pts[split + 1], k, earthPos), pts[split].eclipse);
            for (int i = split + 1; i < last; i++)
                if (!pts[i + 1].breakBefore) AddQuad(W(pts[i], k, earthPos), W(pts[i + 1], k, earthPos), pts[i].eclipse);

            // ... then, for a live feed, the predicted path from the newest point
            if (fromFile || predicted.Count == 0 || predictedFrom != pts[last].t) return;
            Vector3 prev = split < last ? W(pts[last], k, earthPos) : here;
            bool prevEcl = pts[last].eclipse;
            for (int i = 0; i < predicted.Count; i++)
            {
                Vector3 p = W(predicted[i], k, earthPos);
                AddQuad(prev, p, prevEcl);
                prev = p;
                prevEcl = predicted[i].eclipse;
            }
        }

        static Vector3 W(OrbitPoint p, float k, Vector3 earthPos) { return p.km * k + earthPos; }

        /// <summary>Index of the data point just before the spacecraft's current (interpolated) position.</summary>
        int FindSplit(IList<OrbitPoint> pts, Vector3 scKm)
        {
            // start from the frame on screen (by simulator time), then pick the nearest segment around it;
            // using time first avoids confusing the start and end of a closed orbit
            int guess = pts.Count - 1;
            StateFrame cur = viz.CurrentFrame;
            if (cur != null)
            {
                double now = OrbitHistory.Seconds(cur.SimTimeUtc), best = double.MaxValue;
                for (int i = 0; i < pts.Count; i++)
                {
                    double d = System.Math.Abs(pts[i].t - now);
                    if (d < best) { best = d; guess = i; }
                }
            }
            int bestSeg = Mathf.Clamp(guess - 1, 0, pts.Count - 2);
            float bestDist = float.MaxValue;
            for (int i = Mathf.Max(0, guess - 3); i <= Mathf.Min(pts.Count - 2, guess + 2); i++)
            {
                if (pts[i + 1].breakBefore) continue;            // not a real piece of the orbit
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
        // Dots are laid out by distance along the WHOLE past path measured BACK from the spacecraft, not tied to the
        // data points, so they do not stream past while the replay runs. Each dot's spacing is a fixed viewing angle
        // at its real distance from the camera, so the dots look equally small near the spacecraft and far away.

        float walked;        // distance along the past path covered so far (scene units)
        float dotStart;      // start of the current dot period
        float dotPeriod;     // length of the current dot period

        void BeginDots()
        {
            walked = 0f;
            dotStart = 0f;
            dotPeriod = Period(Vector3.zero);
        }

        float Period(Vector3 at)
        {
            return Mathf.Max(0.5f, Vector3.Distance(camPos, at)) * Mathf.Tan(dotSpacingDeg * Mathf.Deg2Rad);
        }

        void DottedSegment(Vector3 a, Vector3 b, bool eclipse)
        {
            float len = Vector3.Distance(a, b);
            if (len <= 0f) return;
            float segStart = walked, segEnd = walked + len;
            int guard = 0;
            while (guard++ < 100000)
            {
                float on0 = dotStart, on1 = dotStart + dotPeriod * dotFraction;
                float c0 = Mathf.Max(on0, segStart), c1 = Mathf.Min(on1, segEnd);
                if (c1 > c0)
                    AddQuad(Vector3.Lerp(a, b, (c0 - segStart) / len), Vector3.Lerp(a, b, (c1 - segStart) / len), eclipse);
                if (dotStart + dotPeriod >= segEnd) break;          // the next dot starts in a later segment
                dotStart += dotPeriod;
                dotPeriod = Period(Vector3.Lerp(a, b, (dotStart - segStart) / len));
            }
            walked = segEnd;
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
    }
}
