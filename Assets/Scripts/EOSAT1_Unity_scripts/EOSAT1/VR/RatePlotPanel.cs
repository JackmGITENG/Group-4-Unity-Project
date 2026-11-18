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
    ///
    /// The numbers are the ICD field attitude.rate_body_deg_s of each frame shown, nothing derived from the
    /// quaternion. Three lines give the rate about the three axes drawn on the spacecraft, in the same colours
    /// and with the same letters (AxisConvention decides the letters), plus the total rate. The latest values are
    /// also written out, so the plot can be checked against the data: in the nadir hold of the sample orbit the
    /// spacecraft spins slowly about Y, the solar-panel axis (client, 18 Nov 2026): the data is (0, -0.0635, 0) deg/s
    /// in ICD body axes, shown as +0.0635 deg/s about Y in the client's axis names (Y = ICD -Y), and zero about X and Z.
    ///
    /// The time axis is simulator time: the last 'windowSeconds' of the data that has been shown. A jump in time
    /// (scrubbing, restart, loop) starts the plot again.
    /// </summary>
    public class RatePlotPanel : MonoBehaviour
    {
        public const float Width = 720f, Height = 560f;
        public float windowSeconds = 300f;

        struct Sample { public double t; public Vector3 rate; public float total; }

        VizController viz;
        Canvas canvas;
        TextMeshProUGUI title, readout, axisTop, axisMid, axisBottom, timeLabel, empty;
        LineGraph graph;
        readonly List<Sample> samples = new List<Sample>(512);
        DateTime lastSim;
        long lastSeq = long.MinValue;
        DateTime t0;
        bool haveT0;
        bool dirty;

        /// <summary>Latest rate about the three SHOWN axes (deg/s), as plotted (for tests).</summary>
        public Vector3 LatestShownRate { get; private set; }
        /// <summary>Latest rate in ICD body axes (deg/s), as received (for tests).</summary>
        public Vector3 LatestIcdRate { get; private set; }
        public int SampleCount { get { return samples.Count; } }
        public string ReadoutText { get { return readout != null ? readout.text : ""; } }
        public Canvas Canvas { get { return canvas; } }

        public static RatePlotPanel Create(VizController viz, Camera eventCamera)
        {
            Canvas c = VrUi.Panel("VR Rate Plot", Width, Height, eventCamera);
            var p = c.gameObject.AddComponent<RatePlotPanel>();
            p.viz = viz;
            p.canvas = c;
            p.Build();
            return p;
        }

        const float PlotX = 110f, PlotY = 84f, PlotW = Width - 134f, PlotH = 290f;

        void Build()
        {
            Transform t = canvas.transform;
            title = VrUi.Text(t, 24, 14, Width - 48, 56, "", VrUi.TitleText, TextAlignmentOptions.Left, VrUi.TextColor, true);

            VrUi.Box(t, PlotX, PlotY, PlotW, PlotH, new Color(0.01f, 0.015f, 0.025f, 1f));
            var go = new GameObject("Graph", typeof(RectTransform));
            go.transform.SetParent(t, false);
            VrUi.Place((RectTransform)go.transform, PlotX, PlotY, PlotW, PlotH);
            graph = go.AddComponent<LineGraph>();
            graph.raycastTarget = false;

            axisTop = VrUi.Text(t, 4, PlotY - 16, PlotX - 12, 34, "", VrUi.SmallText, TextAlignmentOptions.Right, VrUi.DimTextColor);
            axisMid = VrUi.Text(t, 4, PlotY + PlotH * 0.5f - 17, PlotX - 12, 34, "0", VrUi.SmallText, TextAlignmentOptions.Right, VrUi.DimTextColor);
            axisBottom = VrUi.Text(t, 4, PlotY + PlotH - 18, PlotX - 12, 34, "", VrUi.SmallText, TextAlignmentOptions.Right, VrUi.DimTextColor);
            timeLabel = VrUi.Text(t, PlotX, PlotY + PlotH + 4, PlotW, 34, "", VrUi.SmallText, TextAlignmentOptions.Right, VrUi.DimTextColor);
            empty = VrUi.Text(t, PlotX, PlotY, PlotW, PlotH, "", VrUi.BodyText, TextAlignmentOptions.Center, VrUi.DimTextColor);

            readout = VrUi.Text(t, 24, PlotY + PlotH + 44, Width - 48, 130, "", VrUi.BodyText, TextAlignmentOptions.TopLeft, VrUi.TextColor);
            readout.richText = true;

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
            empty.text = Loc.T("plot_none");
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
            if (!dirty || !canvas.gameObject.activeInHierarchy) return;
            dirty = false;
            Redraw();
        }

        void Redraw()
        {
            CultureInfo inv = CultureInfo.InvariantCulture;
            AxisConvention.Arrow[] arrows = AxisConvention.BodyArrows;
            empty.gameObject.SetActive(samples.Count == 0);
            graph.Clear();
            if (samples.Count == 0)
            {
                readout.text = "";
                axisTop.text = axisBottom.text = "";
                graph.SetVerticesDirty();
                return;
            }

            double tEnd = samples[samples.Count - 1].t;
            double tStart = tEnd - windowSeconds;
            float max = 0.02f;
            int first = 0;
            for (int i = 0; i < samples.Count; i++)
            {
                if (samples[i].t < tStart) { first = i + 1; continue; }
                max = Mathf.Max(max, samples[i].total, Mathf.Abs(samples[i].rate.x), Mathf.Max(Mathf.Abs(samples[i].rate.y), Mathf.Abs(samples[i].rate.z)));
            }
            float range = NiceCeiling(max * 1.1f);
            axisTop.text = "+" + range.ToString("0.###", inv);
            axisBottom.text = "-" + range.ToString("0.###", inv);

            graph.AddHorizontal(0.5f, new Color(0.45f, 0.48f, 0.52f, 1f), 2f);
            graph.AddHorizontal(0.25f, new Color(0.2f, 0.22f, 0.25f, 1f), 1.5f);
            graph.AddHorizontal(0.75f, new Color(0.2f, 0.22f, 0.25f, 1f), 1.5f);

            Color totalColor = VrUi.TextColor;
            for (int line = 3; line >= 0; line--)      // total first, so the three axes are drawn on top of it
            {
                List<Vector2> pts = graph.BeginLine(line == 3 ? totalColor : arrows[line].Color, line == 3 ? 3f : 4.5f);
                for (int i = first; i < samples.Count; i++)
                {
                    Sample s = samples[i];
                    float v = line == 0 ? s.rate.x : line == 1 ? s.rate.y : line == 2 ? s.rate.z : s.total;
                    float x = (float)((s.t - tStart) / windowSeconds);
                    float y = 0.5f + 0.5f * Mathf.Clamp(v / range, -1f, 1f);
                    pts.Add(new Vector2(x, y));
                }
            }
            graph.SetVerticesDirty();

            Sample last = samples[samples.Count - 1];
            var sb = new System.Text.StringBuilder(200);
            for (int i = 0; i < 3; i++)
            {
                float v = i == 0 ? last.rate.x : i == 1 ? last.rate.y : last.rate.z;
                sb.Append("<color=#").Append(ColorUtility.ToHtmlStringRGB(arrows[i].Color)).Append(">");
                sb.Append(Loc.T("plot_about", arrows[i].Label)).Append("</color> ");
                sb.Append(v.ToString("+0.0000;-0.0000;0.0000", inv));
                sb.Append(i < 2 ? "    " : "\n");
            }
            sb.Append(Loc.T("plot_total")).Append(" ").Append(last.total.ToString("0.0000", inv)).Append(" deg/s");
            readout.text = sb.ToString();
        }

        /// <summary>The next "round" number at or above v (1, 2 or 5 times a power of ten), for the scale.</summary>
        static float NiceCeiling(float v)
        {
            float p = Mathf.Pow(10f, Mathf.Floor(Mathf.Log10(v)));
            float m = v / p;
            return (m <= 1f ? 1f : m <= 2f ? 2f : m <= 5f ? 5f : 10f) * p;
        }
    }

    /// <summary>
    /// A UI element that draws straight-line plots. Points are given in 0..1 across and up the element's rect.
    /// The mesh is only rebuilt when SetVerticesDirty is called (when new data arrives), never every frame.
    /// </summary>
    public class LineGraph : MaskableGraphic
    {
        class Line { public readonly List<Vector2> Points = new List<Vector2>(512); public Color Color; public float Width; }

        readonly List<Line> lines = new List<Line>();
        int used;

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

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            Rect r = rectTransform.rect;
            UIVertex v = UIVertex.simpleVert;
            for (int li = 0; li < used; li++)
            {
                Line l = lines[li];
                v.color = l.Color;
                float half = l.Width * 0.5f;
                for (int i = 0; i + 1 < l.Points.Count; i++)
                {
                    Vector2 a = new Vector2(r.xMin + l.Points[i].x * r.width, r.yMin + l.Points[i].y * r.height);
                    Vector2 b = new Vector2(r.xMin + l.Points[i + 1].x * r.width, r.yMin + l.Points[i + 1].y * r.height);
                    Vector2 d = b - a;
                    float len = d.magnitude;
                    if (len < 1e-4f) continue;
                    Vector2 n = new Vector2(-d.y, d.x) / len * half;
                    int idx = vh.currentVertCount;
                    v.position = a + n; vh.AddVert(v);
                    v.position = a - n; vh.AddVert(v);
                    v.position = b + n; vh.AddVert(v);
                    v.position = b - n; vh.AddVert(v);
                    vh.AddTriangle(idx, idx + 2, idx + 1);
                    vh.AddTriangle(idx + 1, idx + 2, idx + 3);
                }
            }
        }
    }
}
