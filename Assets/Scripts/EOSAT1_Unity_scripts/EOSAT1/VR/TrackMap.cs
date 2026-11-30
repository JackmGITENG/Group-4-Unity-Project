using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace EOSAT1
{
    /// <summary>
    /// (30 Nov 2026) Our own ground track, drawn from the data, for the sources the client's live page does not match
    /// (the sample file, a recorded session). A flat world map (the scene's own Earth texture, so it matches the globe)
    /// with:
    ///   - the path flown so far (accent colour), from the points directly below the spacecraft;
    ///   - the next orbit, faint, worked out from the position and velocity in the frame (circular orbit, Earth
    ///     turning underneath): what is about to be flown over;
    ///   - the five ground stations of the simulator (ReferenceVectors.Stations), the one in contact in green;
    ///   - EOSAT-1's position now.
    /// The path so far is kept by TrackHistory, so the small panel and the large one (Info > Open ground track) show the
    /// same thing. Redrawn at most four times a second.
    /// </summary>
    public class TrackMap
    {
        public RectTransform Root { get; private set; }
        RawImage earth;
        LineGraph lines;
        TextMeshProUGUI satLabel;
        readonly TextMeshProUGUI[] stationLabels = new TextMeshProUGUI[ReferenceVectors.Stations.Length];
        float mw, mh;
        long drawnSeq = long.MinValue;
        int drawnTrail = -1;
        float nextDraw;

        static readonly Color StationColor = new Color(0.75f, 0.78f, 0.82f, 1f);
        static readonly Color LinkColor = new Color(0.35f, 0.95f, 0.45f, 1f);

        /// <summary>A map filling (x, y, w, h) of the parent, 2:1 and centred, on a dark box.</summary>
        public static TrackMap Build(Transform parent, float x, float y, float w, float h, float labelSize)
        {
            var m = new TrackMap();
            m.Root = VrUi.Group(parent, "Own ground track", x, y, w, h);
            VrUi.Box(m.Root, 0, 0, w, h, new Color(0.01f, 0.015f, 0.025f, 1f));
            m.mw = Mathf.Min(w, 2f * h);
            m.mh = m.mw * 0.5f;
            float ox = (w - m.mw) * 0.5f, oy = (h - m.mh) * 0.5f;

            var eg = new GameObject("Map", typeof(RectTransform));
            eg.transform.SetParent(m.Root, false);
            VrUi.Place((RectTransform)eg.transform, ox, oy, m.mw, m.mh);
            m.earth = eg.AddComponent<RawImage>();
            m.earth.raycastTarget = false;
            m.earth.color = new Color(0.08f, 0.16f, 0.32f, 1f);         // until the Earth texture is found

            var lg = new GameObject("Track lines", typeof(RectTransform));
            lg.transform.SetParent(m.Root, false);
            VrUi.Place((RectTransform)lg.transform, ox, oy, m.mw, m.mh);
            m.lines = lg.AddComponent<LineGraph>();
            m.lines.raycastTarget = false;

            RectTransform labels = VrUi.Group(m.Root, "Labels", ox, oy, m.mw, m.mh);
            for (int i = 0; i < m.stationLabels.Length; i++)
            {
                TextMeshProUGUI t = VrUi.Text(labels, 0, 0, 260, labelSize * 1.4f, ReferenceVectors.Stations[i].name, labelSize, TextAlignmentOptions.Left, StationColor, true);
                t.textWrappingMode = TextWrappingModes.NoWrap;
                m.stationLabels[i] = t;
            }
            m.satLabel = VrUi.Text(labels, 0, 0, 260, labelSize * 1.5f, "EOSAT-1", labelSize * 1.1f, TextAlignmentOptions.Left, Color.white, true);
            m.satLabel.textWrappingMode = TextWrappingModes.NoWrap;
            m.satLabel.gameObject.SetActive(false);
            return m;
        }

        public void SetActive(bool on) { if (Root != null) Root.gameObject.SetActive(on); }

        Vector2 Map(double latDeg, double lonDeg)
        {
            return new Vector2((float)((lonDeg + 180.0) / 360.0), (float)((latDeg + 90.0) / 180.0));
        }

        void PlaceLabel(TextMeshProUGUI t, Vector2 p01, float dx, float dy)
        {
            VrUi.Place(t.rectTransform, p01.x * mw + dx, (1f - p01.y) * mh + dy, t.rectTransform.sizeDelta.x, t.rectTransform.sizeDelta.y);
        }

        /// <summary>Redraw if there is new data (call every frame while shown).</summary>
        public void Refresh(VizController viz)
        {
            if (Root == null || viz == null || !Root.gameObject.activeInHierarchy) return;
            if (earth.texture == null) FindEarthTexture(viz);
            TrackHistory.Attach(viz);
            StateFrame f = viz.CurrentFrame;
            if (f == null) return;
            if (f.Seq == drawnSeq && TrackHistory.Count == drawnTrail) return;
            if (Time.unscaledTime < nextDraw) return;
            nextDraw = Time.unscaledTime + 0.25f;
            drawnSeq = f.Seq;
            drawnTrail = TrackHistory.Count;

            lines.Clear();
            // the next orbit, faint (needs the velocity; the sample file and the live feeds carry it)
            if (f.HasVel) DrawPolyline(PredictNextOrbit(f), new Color(0.85f, 0.85f, 0.9f, 0.55f), 2f);
            // the path so far
            Color accent = VrUi.AccentColor; accent.a = 1f;
            DrawPolyline(TrackHistory.Points, accent, 3.5f);

            // ground stations
            string linked = f.HasContact && f.InContact ? (f.GroundStation ?? "").Trim() : "";
            for (int i = 0; i < ReferenceVectors.Stations.Length; i++)
            {
                var st = ReferenceVectors.Stations[i];
                bool on = string.Equals(st.name, linked, System.StringComparison.OrdinalIgnoreCase);
                Vector2 p = Map(st.lat, st.lon);
                List<Vector2> dot = lines.BeginLine(on ? LinkColor : StationColor, on ? 14f : 9f);
                dot.Add(p); dot.Add(p);
                stationLabels[i].color = on ? LinkColor : StationColor;
                PlaceLabel(stationLabels[i], p, 10f, -stationLabels[i].rectTransform.sizeDelta.y * 0.5f);
            }

            // EOSAT-1 now
            double lat, lon;
            Below(f.PosEciKm, f.GmstDeg, out lat, out lon);
            Vector2 s = Map(lat, lon);
            List<Vector2> sat = lines.BeginLine(Color.white, 16f);
            sat.Add(s); sat.Add(s);
            if (linked.Length > 0)
            {
                // a line from the spacecraft to the station it is talking to (short ones only: no wrap-around)
                foreach (var st in ReferenceVectors.Stations)
                    if (string.Equals(st.name, linked, System.StringComparison.OrdinalIgnoreCase))
                    {
                        Vector2 g = Map(st.lat, st.lon);
                        if (Mathf.Abs(g.x - s.x) < 0.5f) { List<Vector2> l = lines.BeginLine(LinkColor, 2f); l.Add(s); l.Add(g); }
                    }
            }
            satLabel.gameObject.SetActive(true);
            PlaceLabel(satLabel, s, s.x > 0.85f ? -150f : 14f, -satLabel.rectTransform.sizeDelta.y - 4f);
            lines.SetVerticesDirty();
        }

        static void Below(Vector3 posEciKm, float gmstDeg, out double lat, out double lon)
        {
            if (posEciKm.sqrMagnitude < 1f) { lat = 0; lon = 0; return; }
            EarthMesh.PointBelow(posEciKm, gmstDeg, true, out lat, out lon);
        }

        /// <summary>Lat / lon pairs (as map points) over the next orbit: circular orbit in the plane of r and v.</summary>
        List<Vector2> PredictNextOrbit(StateFrame f)
        {
            var pts = new List<Vector2>(161);
            Vector3 r = f.PosEciKm, v = f.VelEciKmS;
            float rm = r.magnitude, vm = v.magnitude;
            Vector3 hAxis = Vector3.Cross(r, v);
            if (rm < 1f || vm < 1e-3f || hAxis.sqrMagnitude < 1e-6f) return pts;
            Vector3 rHat = r / rm, tHat = Vector3.Cross(hAxis.normalized, rHat);
            double n = vm / rm;                                  // rad/s
            double period = 2.0 * System.Math.PI / n;
            const double EarthDegPerS = 360.98564736629 / 86400.0;
            for (int k = 0; k <= 160; k++)
            {
                double dt = period * k / 160.0, a = n * dt;
                Vector3 p = rm * (rHat * (float)System.Math.Cos(a) + tHat * (float)System.Math.Sin(a));
                double lat, lon;
                Below(p, (float)((f.GmstDeg + EarthDegPerS * dt) % 360.0), out lat, out lon);
                pts.Add(new Vector2((float)lat, (float)lon));
            }
            return pts;
        }

        /// <summary>Draws (lat, lon) points, starting a new line where the path crosses the date line.</summary>
        void DrawPolyline(IList<Vector2> latLon, Color color, float width)
        {
            List<Vector2> cur = null;
            Vector2 prev = Vector2.zero;
            for (int i = 0; i < latLon.Count; i++)
            {
                Vector2 p = Map(latLon[i].x, latLon[i].y);
                if (cur == null || Mathf.Abs(p.x - prev.x) > 0.5f) cur = lines.BeginLine(color, width);
                cur.Add(p);
                prev = p;
            }
        }

        void FindEarthTexture(VizController viz)
        {
            if (viz.earth == null) return;
            Renderer r = viz.earth.GetComponent<Renderer>();
            Material m = r != null ? r.sharedMaterial : null;
            if (m == null) return;
            Texture t = m.HasProperty("_BaseMap") ? m.GetTexture("_BaseMap") : null;
            if (t == null) t = m.mainTexture;
            if (t == null || t.dimension != UnityEngine.Rendering.TextureDimension.Tex2D) return;
            earth.texture = t;
            earth.color = new Color(0.85f, 0.85f, 0.85f, 1f);      // a little dimmed so the lines stand out
        }
    }

    /// <summary>
    /// The points flown over so far (latitude, longitude in degrees), from every frame put on screen. Cleared when the
    /// data source changes or the time goes back (the sample file starting again, a jump back in a recording).
    /// </summary>
    public static class TrackHistory
    {
        static readonly List<Vector2> points = new List<Vector2>(4096);
        static VizController attached;
        static double lastMet = double.NaN;
        static long lastSeq = long.MinValue;
        const int MaxPoints = 6000;

        public static IList<Vector2> Points { get { return points; } }
        public static int Count { get { return points.Count; } }

        public static void Attach(VizController viz)
        {
            if (viz == null || attached == viz) return;
            if (attached != null) { attached.PoseApplied -= OnPose; attached.SourceChanged -= Clear; }
            attached = viz;
            viz.PoseApplied += OnPose;
            viz.SourceChanged += Clear;
            Clear();
        }

        public static void Clear() { points.Clear(); lastMet = double.NaN; lastSeq = long.MinValue; }

        static void OnPose(StateFrame f, ScenePose p)
        {
            if (f == null || f.Seq == lastSeq) return;
            lastSeq = f.Seq;
            if (!double.IsNaN(lastMet) && f.MetS < lastMet - 1.0) points.Clear();      // time went back
            lastMet = f.MetS;
            if (f.PosEciKm.sqrMagnitude < 1f) return;
            double lat, lon;
            EarthMesh.PointBelow(f.PosEciKm, f.GmstDeg, true, out lat, out lon);
            points.Add(new Vector2((float)lat, (float)lon));
            if (points.Count > MaxPoints) points.RemoveRange(0, points.Count - MaxPoints);
        }
    }
}
