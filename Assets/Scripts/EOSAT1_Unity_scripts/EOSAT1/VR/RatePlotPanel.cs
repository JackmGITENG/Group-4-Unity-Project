using System;
using System.Collections.Generic;
using System.Globalization;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace EOSAT1
{
    /// <summary>
    /// "How fast is it spinning": a plot of the body angular rate over time, in the headset (G10).
    /// "Spin rate" and "angular rate" are the same quantity here: attitude.rate_body_deg_s, in deg/s.
    ///
    /// The numbers are the ICD field attitude.rate_body_deg_s of each frame shown, nothing derived from the
    /// quaternion. Three lines give the rate about the three axes drawn on the spacecraft, in the same colours
    /// and with the same letters (AxisConvention decides the letters), plus the total rate. The latest value about
    /// each axis is also written out in large type under the plot, so the numbers can be read (and checked against
    /// the data) even when the lines are flat: in the nadir hold of the sample orbit the spacecraft spins slowly
    /// about Y, the solar-panel axis (client, 18 Nov 2026): the data is (0, -0.0635, 0) deg/s in ICD body axes,
    /// shown as +0.0635 deg/s about Y in the client's axis names (Y = ICD -Y), and zero about X and Z.
    ///
    /// Y axis (Design Day, 22 Nov 2026): auto-scaled around the data in the window (lowest to highest of the
    /// three axes and the total), with 10 % margin and a minimum span of MinSpanDegS, so a tiny constant rate
    /// is not squashed into a flat line on a +/-5 deg/s axis, and noise is not blown up either.
    /// With no data yet the axes are hidden and the panel says so ("No data yet: connect a source").
    ///
    /// The panel starts hidden (29 Nov 2026; VrInterface.Build) and is opened from the menu (Show > Spin-rate plot).
    /// It keeps collecting while hidden, so the last window of data is there as soon as it is opened.
    ///
    /// The time axis is simulator time: the last 'windowSeconds' of the data that has been shown. A jump in time
    /// (scrubbing, restart, loop) starts the plot again.
    /// </summary>
    public class RatePlotPanel : MonoBehaviour
    {
        public const float Width = 720f, Height = 560f;
        /// <summary>Smallest span of the Y axis (deg/s): a constant rate is drawn mid-height on this span.</summary>
        public const float MinSpanDegS = 0.02f;
        public float windowSeconds = 300f;

        struct Sample { public double t; public Vector3 rate; public float total; }

        VizController viz;
        Canvas canvas;
        TextMeshProUGUI title, axisTop, axisMid, axisBottom, timeLabel, empty, total;
        readonly TextMeshProUGUI[] axisName = new TextMeshProUGUI[3];
        readonly TextMeshProUGUI[] axisValue = new TextMeshProUGUI[3];
        Image plotBox;
        LineGraph graph;
        readonly List<Sample> samples = new List<Sample>(512);
        DateTime lastSim;
        long lastSeq = long.MinValue;
        DateTime t0;
        bool haveT0;
        bool dirty;
        float nextEmptyCheck;

        /// <summary>Latest rate about the three SHOWN axes (deg/s), as plotted (for tests).</summary>
        public Vector3 LatestShownRate { get; private set; }
        /// <summary>Latest rate in ICD body axes (deg/s), as received (for tests).</summary>
        public Vector3 LatestIcdRate { get; private set; }
        public int SampleCount { get { return samples.Count; } }
        /// <summary>The numbers under the plot as one line (for tests and the log).</summary>
        public string ReadoutText { get; private set; }
        public Canvas Canvas { get { return canvas; } }
        /// <summary>Y axis bottom / top after the last redraw (deg/s), and the lowest / highest plotted value in the window.</summary>
        public float ScaleMin { get; private set; }
        public float ScaleMax { get; private set; }
        public float DataMin { get; private set; }
        public float DataMax { get; private set; }
        /// <summary>The message shown instead of the axes, or "" while data is plotted.</summary>
        public string EmptyMessage { get { return empty != null && empty.gameObject.activeSelf ? empty.text : ""; } }

        public static RatePlotPanel Create(VizController viz, Camera eventCamera)
        {
            Canvas c = VrUi.Panel("VR Rate Plot", Width, Height, eventCamera);
            var p = c.gameObject.AddComponent<RatePlotPanel>();
            p.viz = viz;
            p.canvas = c;
            p.Build();
            return p;
        }

        const float PlotX = 130f, PlotY = 80f, PlotW = Width - 154f, PlotH = 240f;
        const float ReadY = PlotY + PlotH + 44f;

        void Build()
        {
            Transform t = canvas.transform;
            title = VrUi.Text(t, 24, 14, Width - 48, 56, "", VrUi.TitleText, TextAlignmentOptions.Left, VrUi.TextColor, true);
            title.enableAutoSizing = true;       // "Vitesse de rotation (vitesse angulaire, deg/s)" is long
            title.fontSizeMin = 26f;
            title.fontSizeMax = VrUi.TitleText;
            title.textWrappingMode = TextWrappingModes.NoWrap;

            plotBox = VrUi.Box(t, PlotX, PlotY, PlotW, PlotH, new Color(0.01f, 0.015f, 0.025f, 1f));
            var go = new GameObject("Graph", typeof(RectTransform));
            go.transform.SetParent(t, false);
            VrUi.Place((RectTransform)go.transform, PlotX, PlotY, PlotW, PlotH);
            graph = go.AddComponent<LineGraph>();
            graph.raycastTarget = false;

            axisTop = VrUi.Text(t, 4, PlotY - 16, PlotX - 12, 34, "", VrUi.LabelText, TextAlignmentOptions.Right, VrUi.DimTextColor);
            axisMid = VrUi.Text(t, 4, PlotY + PlotH * 0.5f - 17, PlotX - 12, 34, "", VrUi.LabelText, TextAlignmentOptions.Right, VrUi.DimTextColor);
            axisBottom = VrUi.Text(t, 4, PlotY + PlotH - 18, PlotX - 12, 34, "", VrUi.LabelText, TextAlignmentOptions.Right, VrUi.DimTextColor);
            timeLabel = VrUi.Text(t, PlotX, PlotY + PlotH + 4, PlotW, 34, "", VrUi.LabelText, TextAlignmentOptions.Right, VrUi.DimTextColor);

            // large numbers, one column per axis, in the axis colour
            float colW = (Width - 48f) / 3f;
            for (int i = 0; i < 3; i++)
            {
                axisName[i] = VrUi.Text(t, 24 + i * colW, ReadY, colW - 8, 34, "", VrUi.SmallText, TextAlignmentOptions.Left, VrUi.TextColor, true);
                axisValue[i] = VrUi.Text(t, 24 + i * colW, ReadY + 34, colW - 8, 60, "", VrUi.ValueText, TextAlignmentOptions.Left, VrUi.TextColor, true);
                axisValue[i].enableAutoSizing = true;
                axisValue[i].fontSizeMin = 32f;
                axisValue[i].fontSizeMax = VrUi.ValueText;
                axisValue[i].textWrappingMode = TextWrappingModes.NoWrap;
            }
            total = VrUi.Text(t, 24, ReadY + 100, Width - 48, 40, "", VrUi.LabelText, TextAlignmentOptions.Left, VrUi.DimTextColor);

            empty = VrUi.Text(t, 40, PlotY + 20, Width - 80, Height - PlotY - 60, "", VrUi.BodyText, TextAlignmentOptions.Center, VrUi.DimTextColor);
            ReadoutText = "";

            Relabel();
            Loc.Changed += Relabel;
            AxisConvention.Changed += Restart;
            viz.PoseApplied += OnPose;
            viz.SourceChanged += Restart;
        }

        void OnDestroy()
        {
            Loc.Changed -= Relabel;
            AxisConvention.Changed -= Restart;
            if (viz != null) { viz.PoseApplied -= OnPose; viz.SourceChanged -= Restart; }
        }

        void Relabel()
        {
            title.text = Loc.T("plot_title");
            timeLabel.text = Loc.T("plot_window", windowSeconds);
            dirty = true;
        }

        void Restart()
        {
            samples.Clear();
            haveT0 = false;
            lastSeq = long.MinValue;
            dirty = true;
        }

        void OnPose(StateFrame f, ScenePose p)
        {
            if (f.Seq == lastSeq && f.SimTimeUtc == lastSim) return;      // same frame as last time
            bool jumped = haveT0 && (f.SimTimeUtc < lastSim || (f.SimTimeUtc - lastSim).TotalSeconds > 120.0);
            if (jumped) Restart();
            lastSeq = f.Seq;
            lastSim = f.SimTimeUtc;
            if (!f.HasRate) { dirty = true; return; }

            if (!haveT0) { t0 = f.SimTimeUtc; haveT0 = true; }
            Sample s;
            s.t = (f.SimTimeUtc - t0).TotalSeconds;
            s.rate = AxisConvention.RateAboutShownAxes(f.RateBodyDegS);
            s.total = f.RateBodyDegS.magnitude;
            samples.Add(s);
            LatestIcdRate = f.RateBodyDegS;
            LatestShownRate = s.rate;

            // keep the window (and a little more, removed in blocks so this is cheap)
            double cut = s.t - windowSeconds;
            int drop = 0;
            while (drop < samples.Count && samples[drop].t < cut) drop++;
            if (drop > 64 || (drop > 0 && samples.Count > 4096)) samples.RemoveRange(0, drop);
            dirty = true;
        }

        void LateUpdate()
        {
            if (!canvas.gameObject.activeInHierarchy) return;
            // while empty, look again once a second: the message depends on whether a source is connected
            if (samples.Count == 0 && Time.unscaledTime >= nextEmptyCheck) { nextEmptyCheck = Time.unscaledTime + 1f; dirty = true; }
            if (!dirty) return;
            dirty = false;
            Redraw();
        }

        /// <summary>Redraw at once (tests: the panel normally redraws in LateUpdate when new data has arrived).</summary>
        public void RedrawNow() { dirty = false; Redraw(); }

        /// <summary>
        /// The Y axis for data between lo and hi: centred on the data, 10 % margin, at least MinSpanDegS tall.
        /// Public and static so the test can check the rule on its own.
        /// </summary>
        public static void AutoScale(float lo, float hi, out float min, out float max)
        {
            float span = Mathf.Max(hi - lo, 0f) * 1.2f;
            if (span < MinSpanDegS) span = MinSpanDegS;
            float mid = 0.5f * (lo + hi);
            min = mid - 0.5f * span;
            max = mid + 0.5f * span;
        }

        void Redraw()
        {
            CultureInfo inv = CultureInfo.InvariantCulture;
            AxisConvention.Arrow[] arrows = AxisConvention.BodyArrows;
            bool none = samples.Count == 0;
            empty.gameObject.SetActive(none);
            plotBox.enabled = !none;
            foreach (TextMeshProUGUI x in new[] { axisTop, axisMid, axisBottom, timeLabel, total }) x.gameObject.SetActive(!none);
            for (int i = 0; i < 3; i++) { axisName[i].gameObject.SetActive(!none); axisValue[i].gameObject.SetActive(!none); }
            graph.Clear();
            if (none)
            {
                // no axes to read: say why instead
                bool frames = viz != null && viz.CurrentFrame != null;
                empty.text = frames ? Loc.T("plot_none") : Loc.T("plot_waiting");
                ReadoutText = "";
                graph.SetVerticesDirty();
                return;
            }

            double tEnd = samples[samples.Count - 1].t;
            double tStart = tEnd - windowSeconds;
            float lo = float.MaxValue, hi = float.MinValue;
            int first = 0;
            for (int i = 0; i < samples.Count; i++)
            {
                if (samples[i].t < tStart) { first = i + 1; continue; }
                Sample s = samples[i];
                lo = Mathf.Min(lo, Mathf.Min(s.rate.x, Mathf.Min(s.rate.y, Mathf.Min(s.rate.z, s.total))));
                hi = Mathf.Max(hi, Mathf.Max(s.rate.x, Mathf.Max(s.rate.y, Mathf.Max(s.rate.z, s.total))));
            }
            DataMin = lo;
            DataMax = hi;
            float min, max;
            AutoScale(lo, hi, out min, out max);
            ScaleMin = min;
            ScaleMax = max;
            string fmt = Format(max - min);
            axisTop.text = max.ToString(fmt, inv);
            axisMid.text = (0.5f * (min + max)).ToString(fmt, inv);
            axisBottom.text = min.ToString(fmt, inv);

            graph.AddHorizontal(0.5f, new Color(0.2f, 0.22f, 0.25f, 1f), 2f);
            graph.AddHorizontal(0.25f, new Color(0.2f, 0.22f, 0.25f, 1f), 2f);
            graph.AddHorizontal(0.75f, new Color(0.2f, 0.22f, 0.25f, 1f), 2f);
            if (min < 0f && max > 0f)
                graph.AddHorizontal((0f - min) / (max - min), new Color(0.45f, 0.48f, 0.52f, 1f), 3f);   // the zero line, when in view

            Color totalColor = VrUi.TextColor;
            for (int line = 3; line >= 0; line--)      // total first, so the three axes are drawn on top of it
            {
                List<Vector2> pts = graph.BeginLine(line == 3 ? totalColor : arrows[line].Color, line == 3 ? 4f : 5f);
                for (int i = first; i < samples.Count; i++)
                {
                    Sample s = samples[i];
                    float v = line == 0 ? s.rate.x : line == 1 ? s.rate.y : line == 2 ? s.rate.z : s.total;
                    float x = (float)((s.t - tStart) / windowSeconds);
                    float y = Mathf.Clamp01((v - min) / (max - min));
                    pts.Add(new Vector2(x, y));
                }
            }
            graph.SetVerticesDirty();

            Sample last = samples[samples.Count - 1];
            var line1 = new System.Text.StringBuilder(160);
            for (int i = 0; i < 3; i++)
            {
                float v = i == 0 ? last.rate.x : i == 1 ? last.rate.y : last.rate.z;
                axisName[i].text = Loc.T("plot_about", arrows[i].Label);
                axisName[i].color = arrows[i].Color;
                axisValue[i].text = v.ToString("+0.0000;-0.0000;0.0000", inv);
                axisValue[i].color = arrows[i].Color;
                line1.Append(Loc.T("plot_about", arrows[i].Label)).Append(' ').Append(axisValue[i].text).Append("   ");
            }
            total.text = Loc.T("plot_total") + " " + last.total.ToString("0.0000", inv) + " deg/s   (" + Loc.T("plot_units") + ")";
            ReadoutText = line1.ToString() + total.text;
        }

        /// <summary>Enough decimals for the axis labels to differ on this span.</summary>
        static string Format(float span)
        {
            if (span >= 5f) return "+0.0;-0.0;0";
            if (span >= 0.5f) return "+0.00;-0.00;0";
            if (span >= 0.05f) return "+0.000;-0.000;0";
            return "+0.0000;-0.0000;0";
        }
    }

    /// <summary>
    /// A UI element that draws straight-line plots. Points are given in 0..1 across and up the element's rect.
    ///
    /// The lines are drawn into a small texture (one texel per panel pixel) that is shown like a picture
    /// (24 Nov 2026). The earlier version built its own UI mesh, and in the headset nothing of it ever showed:
    /// the plot box stayed black and the 2D orbit view had no ellipse. A textured quad is the same thing every
    /// Image on the panels is, so it shows wherever they do.
    /// The texture is only redrawn when SetVerticesDirty is called (when new data arrives), never every frame.
    /// </summary>
    public class LineGraph : RawImage
    {
        class Line { public readonly List<Vector2> Points = new List<Vector2>(512); public Color32 Color; public float Width; }

        readonly List<Line> lines = new List<Line>();
        int used;
        Texture2D tex;
        Color32[] pixels;
        bool drawing;

        public void Clear() { used = 0; }

        public List<Vector2> BeginLine(Color color, float widthPixels)
        {
            if (used == lines.Count) lines.Add(new Line());
            Line l = lines[used++];
            l.Points.Clear();
            l.Color = color;
            l.Width = widthPixels;
            return l.Points;
        }

        public void AddHorizontal(float y01, Color color, float widthPixels)
        {
            List<Vector2> p = BeginLine(color, widthPixels);
            p.Add(new Vector2(0f, y01));
            p.Add(new Vector2(1f, y01));
        }

        public override void SetVerticesDirty()
        {
            if (!drawing) Draw();
            base.SetVerticesDirty();
        }

        void Draw()
        {
            Rect r = rectTransform.rect;
            int w = Mathf.RoundToInt(r.width), h = Mathf.RoundToInt(r.height);
            if (w < 2 || h < 2) return;
            drawing = true;
            if (tex == null || tex.width != w || tex.height != h)
            {
                if (tex != null) Destroy(tex);
                tex = new Texture2D(w, h, TextureFormat.RGBA32, false) { name = "LineGraph", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
                pixels = new Color32[w * h];
                texture = tex;
            }
            System.Array.Clear(pixels, 0, pixels.Length);   // transparent: the box behind shows through
            for (int li = 0; li < used; li++)
            {
                Line l = lines[li];
                float rad = Mathf.Max(0.75f, l.Width * 0.5f);
                for (int i = 0; i + 1 < l.Points.Count; i++)
                {
                    Vector2 a = new Vector2(l.Points[i].x * (w - 1), l.Points[i].y * (h - 1));
                    Vector2 b = new Vector2(l.Points[i + 1].x * (w - 1), l.Points[i + 1].y * (h - 1));
                    int steps = Mathf.Max(1, Mathf.CeilToInt(Vector2.Distance(a, b) * 2f));
                    for (int k = 0; k <= steps; k++) Dot(Vector2.Lerp(a, b, (float)k / steps), rad, l.Color, w, h);
                }
            }
            tex.SetPixels32(pixels);
            tex.Apply(false);
            drawing = false;
        }

        void Dot(Vector2 c, float rad, Color32 col, int w, int h)
        {
            int x0 = Mathf.Max(0, Mathf.FloorToInt(c.x - rad)), x1 = Mathf.Min(w - 1, Mathf.CeilToInt(c.x + rad));
            int y0 = Mathf.Max(0, Mathf.FloorToInt(c.y - rad)), y1 = Mathf.Min(h - 1, Mathf.CeilToInt(c.y + rad));
            float r2 = rad * rad;
            for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                {
                    float dx = x - c.x, dy = y - c.y;
                    if (dx * dx + dy * dy <= r2) pixels[y * w + x] = col;
                }
        }

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            if (tex == null) { vh.Clear(); return; }   // nothing drawn yet: show nothing, not a white box
            base.OnPopulateMesh(vh);
        }

        protected override void OnDestroy()
        {
            if (tex != null) Destroy(tex);
            base.OnDestroy();
        }
    }
}
