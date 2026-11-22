using System.Collections.Generic;
using System.Globalization;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace EOSAT1
{
    /// <summary>
    /// The 2D orbit view as a world-space panel, based on Anna-Maria Jebran's 2D view (EOSAT1TwoDView, "EARTH ORBIT").
    ///
    /// Her view was a full-screen overlay drawn with OnGUI, so the desktop HUD bled through it and it could not be seen
    /// in the headset. The same picture now lives on an opaque panel in the right-hand "mission data" column, next to
    /// the spin-rate plot and the ground track, in the headset and on the desktop:
    ///   - the Earth in the middle and an illustrative orbit ellipse around it;
    ///   - EOSAT-1's marker placed on the ellipse at the angle of its ECI position (atan2(y, x)), as in her view;
    ///   - her status lines: MET, AOCS mode, sunlight / eclipse, both wings and the antenna (now in English and French,
    ///     with the wing sides named as on the rest of the interface).
    /// Her angular-rate graph is not repeated here: the spin-rate plot next to this panel shows the same motion from the
    /// data's own rate field (attitude.rate_body_deg_s) per axis.
    /// </summary>
    public class OrbitMapPanel : MonoBehaviour
    {
        public const float Width = 720f, Height = 520f;
        const float MapX = 24f, MapY = 76f, MapW = Width - 48f, MapH = 280f;
        const float RadiusX = 0.40f, RadiusY = 0.40f;          // ellipse radii as fractions of the map area

        VizController viz;
        Canvas canvas;
        TextMeshProUGUI title, status, satLabel;
        RectTransform marker;
        LineGraph ellipse;
        RawImage earth;
        Texture2D earthTex;
        long shownSeq = long.MinValue;

        public Canvas Canvas { get { return canvas; } }
        /// <summary>The status lines as shown (for tests).</summary>
        public string StatusText { get { return status != null ? status.text : ""; } }
        /// <summary>Marker position in the map, 0..1 across and up (for tests).</summary>
        public Vector2 Marker01 { get; private set; }

        public static OrbitMapPanel Create(VizController viz, Camera eventCamera)
        {
            Canvas c = VrUi.Panel("VR Orbit Map", Width, Height, eventCamera);
            var p = c.gameObject.AddComponent<OrbitMapPanel>();
            p.viz = viz;
            p.canvas = c;
            p.Build();
            return p;
        }

        void Build()
        {
            Transform t = canvas.transform;
            title = VrUi.Text(t, 24, 14, Width - 48, 56, "", VrUi.TitleText, TextAlignmentOptions.Left, VrUi.TextColor, true);
            title.enableAutoSizing = true;
            title.fontSizeMin = 26f;
            title.fontSizeMax = VrUi.TitleText;
            title.textWrappingMode = TextWrappingModes.NoWrap;

            VrUi.Box(t, MapX, MapY, MapW, MapH, new Color(0.015f, 0.025f, 0.055f, 1f));   // Anna's dark blue

            // the Earth: a generated globe (same recipe as her placeholder), centred, inside the ellipse
            float earthSize = MapH * 0.52f;
            var eg = new GameObject("Earth", typeof(RectTransform));
            eg.transform.SetParent(t, false);
            VrUi.Place((RectTransform)eg.transform, MapX + (MapW - earthSize) * 0.5f, MapY + (MapH - earthSize) * 0.5f, earthSize, earthSize);
            earth = eg.AddComponent<RawImage>();
            earth.raycastTarget = false;
            earthTex = MakeEarth(128);
            earth.texture = earthTex;

            var lg = new GameObject("Orbit ellipse", typeof(RectTransform));
            lg.transform.SetParent(t, false);
            VrUi.Place((RectTransform)lg.transform, MapX, MapY, MapW, MapH);
            ellipse = lg.AddComponent<LineGraph>();
            ellipse.raycastTarget = false;
            List<Vector2> pts = ellipse.BeginLine(new Color(0.2f, 0.65f, 0.85f, 1f), 3f);
            for (int i = 0; i <= 96; i++)
            {
                float a = i * Mathf.PI * 2f / 96f;
                pts.Add(new Vector2(0.5f + RadiusX * Mathf.Cos(a), 0.5f + RadiusY * Mathf.Sin(a)));
            }
            ellipse.SetVerticesDirty();

            // EOSAT-1 marker: a body and two blue wings, as in her icon
            marker = VrUi.Group(t, "EOSAT-1 marker", 0, 0, 1, 1);
            VrUi.Box(marker, -10f, -10f, 20f, 20f, new Color(0.8f, 0.82f, 0.86f, 1f));
            VrUi.Box(marker, -34f, -6f, 20f, 12f, new Color(0.1f, 0.4f, 0.85f, 1f));
            VrUi.Box(marker, 14f, -6f, 20f, 12f, new Color(0.1f, 0.4f, 0.85f, 1f));
            satLabel = VrUi.Text(marker, 16f, -46f, 160f, 34f, "EOSAT-1", VrUi.SmallText, TextAlignmentOptions.Left, VrUi.TextColor, true);
            marker.gameObject.SetActive(false);

            status = VrUi.Text(t, 24, MapY + MapH + 10, Width - 48, Height - MapY - MapH - 20, "", 28f, TextAlignmentOptions.TopLeft, VrUi.TextColor);
            status.richText = true;
            status.enableAutoSizing = true;
            status.fontSizeMin = 22f;
            status.fontSizeMax = 30f;
            status.lineSpacing = 8f;

            Relabel();
            Loc.Changed += Relabel;
            AxisConvention.Changed += Relabel;
            viz.PoseApplied += OnPose;
        }

        void OnDestroy()
        {
            Loc.Changed -= Relabel;
            AxisConvention.Changed -= Relabel;
            if (viz != null) viz.PoseApplied -= OnPose;
            if (earthTex != null) Destroy(earthTex);
        }

        void Relabel()
        {
            title.text = Loc.T("orbit2d_title");
            shownSeq = long.MinValue;
            if (viz != null && viz.CurrentFrame != null) Fill(viz.CurrentFrame);
            else status.text = Loc.T("orbit2d_waiting");
        }

        void OnPose(StateFrame f, ScenePose p)
        {
            if (f.Seq == shownSeq) return;
            shownSeq = f.Seq;
            Fill(f);
        }

        void Fill(StateFrame f)
        {
            // marker on the illustrative ellipse at the angle of the ECI position (Anna's placement)
            float angle = Mathf.Atan2((float)f.PosEciKm.y, (float)f.PosEciKm.x);
            Vector2 m01 = new Vector2(0.5f + RadiusX * Mathf.Cos(angle), 0.5f + RadiusY * Mathf.Sin(angle));
            Marker01 = m01;
            marker.anchoredPosition = new Vector2(MapX + m01.x * MapW, -(MapY + (1f - m01.y) * MapH));
            marker.gameObject.SetActive(true);

            CultureInfo inv = CultureInfo.InvariantCulture;
            string warn = "#" + ColorUtility.ToHtmlStringRGB(VrUi.WarnTextColor);
            string good = "#" + ColorUtility.ToHtmlStringRGB(VrUi.GoodTextColor);
            string light = f.InEclipse ? "<color=" + warn + ">" + Loc.T("st_eclipse") + "</color>" : Loc.T("st_in_sun");
            string line1 = Loc.T("orbit2d_met", f.MetS.ToString("0", inv)) + "     AOCS " + (string.IsNullOrEmpty(f.AocsMode) ? "-" : f.AocsMode) + "     " + light;
            string line2 = Loc.T("st_wing", AxisConvention.WingLabel(true)) + ": " + Deploy(f.WingPy) + "     "
                + Loc.T("st_wing", AxisConvention.WingLabel(false)) + ": " + Deploy(f.WingMy);
            string ant = f.Antenna.State == DeployState.Jammed ? "<color=" + warn + ">" + Loc.T("st_ant_jam") + "</color>"
                : f.Antenna.State == DeployState.Deployed ? "<color=" + good + ">" + Loc.T("st_ant_out") + "</color>"
                : f.Antenna.State == DeployState.Stowed ? Loc.T("st_ant_in") : Loc.T("st_not_sent");
            status.text = line1 + "\n" + line2 + "\n" + Loc.T("st_antenna") + ": " + ant;
        }

        static string Deploy(DeployInfo d)
        {
            if (d.State == DeployState.Unknown) return Loc.T("st_not_sent");
            if (d.State == DeployState.Jammed) return Loc.T("st_ant_jam");
            return Loc.T("st_deployed_pct", d.Fraction * 100f);
        }

        /// <summary>A small stylised globe (Anna's placeholder recipe): ocean, land blobs, a little shading.</summary>
        static Texture2D MakeEarth(int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            var ocean = new Color(0.025f, 0.16f, 0.42f);
            var land = new Color(0.16f, 0.36f, 0.18f);
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float nx = (x - size / 2f) / (size / 2f), ny = (y - size / 2f) / (size / 2f);
                    float r = Mathf.Sqrt(nx * nx + ny * ny);
                    if (r > 1f) { tex.SetPixel(x, y, Color.clear); continue; }
                    float l = Mathf.Sin(nx * 6f + ny * 3f) + Mathf.Cos(ny * 7f - nx * 2f) + Mathf.Sin(nx * 9f) * Mathf.Cos(ny * 5f);
                    Color c = (l > 0.65f ? land : ocean) * (1f - r * 0.25f);
                    c.a = 1f;
                    tex.SetPixel(x, y, c);
                }
            }
            tex.Apply();
            return tex;
        }
    }
}
