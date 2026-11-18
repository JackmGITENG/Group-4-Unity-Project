using System;
using System.Globalization;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace EOSAT1
{
    /// <summary>
    /// The essential status, readable in the headset (G7). Everything shown comes straight from the ICD fields of
    /// the frame that is on screen; nothing is worked out from the 3-D scene:
    ///
    ///   over the Earth      orbit.lat_deg, orbit.lon_deg, orbit.alt_km
    ///   sunlight            sun.in_eclipse, sun.sun_fraction
    ///   solar wings         deploy.wing_py / wing_my: fraction as "% deployed" (each wing), with a bar
    ///   antenna             deploy.antenna.state: DEPLOYED / NOT DEPLOYED / JAMMED
    ///   attitude mode       attitude.aocs_mode (and attitude.pointing)
    ///   mission mode        mission.sc_mode (and mission.phase)
    ///   solar power         power.generated_w, power.wings.wing_py/wing_my.power_w, power.battery.soc_pct
    ///                       (ICD issue 2 channel 2, section 5a; only when the power channel or a power file is used)
    ///
    /// A field that the data does not carry is shown as "not in the data", never guessed.
    /// The data warning (late, lost or unreadable data) and the JAMMED warning appear at the top of this panel,
    /// and stay in view even when the panel itself is hidden (VrInterface keeps the warning strip up).
    /// </summary>
    public class StatusPanel : MonoBehaviour
    {
        public const float Width = 620f, Height = 864f;
        const int Rows = 8;

        VizController viz;
        Canvas canvas;
        Image warnBox;
        TextMeshProUGUI warnText, title;
        readonly TextMeshProUGUI[] names = new TextMeshProUGUI[Rows];
        readonly TextMeshProUGUI[] values = new TextMeshProUGUI[Rows];
        Image barA, barB;
        RectTransform body;
        const float BarWidth = 250f;

        // time spent in eclipse (N3): counted in simulator time from the moment the display saw it begin
        bool wasEclipse;
        bool eclipseStartKnown;
        DateTime eclipseStart, lastSim;

        /// <summary>The texts as shown (for tests): 0 lat/lon/alt, 1 sunlight, 2 wing +Y, 3 wing -Y, 4 antenna, 5 attitude mode, 6 mission mode, 7 solar power.</summary>
        public string ValueText(int row) { return values[row] != null ? values[row].text : ""; }
        public string WarningText { get { return warnBox != null && warnBox.gameObject.activeSelf ? warnText.text : ""; } }
        public Canvas Canvas { get { return canvas; } }

        public static StatusPanel Create(VizController viz, Camera eventCamera)
        {
            Canvas c = VrUi.Panel("VR Status Panel", Width, Height, eventCamera);
            var p = c.gameObject.AddComponent<StatusPanel>();
            p.viz = viz;
            p.canvas = c;
            p.Build();
            return p;
        }

        void Build()
        {
            Transform t = canvas.transform;
            title = VrUi.Text(t, 24, 14, Width - 48, 56, "", VrUi.TitleText, TextAlignmentOptions.Left, VrUi.TextColor, true);

            warnBox = VrUi.Box(t, 16, 78, Width - 32, 118, VrUi.WarnPanelColor);
            warnText = VrUi.Text(warnBox.transform, 14, 6, Width - 60, 106, "", VrUi.SmallText, TextAlignmentOptions.Left, VrUi.WarnTextColor, true);

            body = VrUi.Group(t, "Rows", 0, 78, Width, Height - 78);
            float y = 0f;
            for (int i = 0; i < Rows; i++)
            {
                float h = i == 6 ? 130f : (i == 0 || i == 7 ? 96f : 78f);   // mission mode + phase can wrap to 3 lines
                names[i] = VrUi.Text(body, 24, y, 250, h, "", VrUi.SmallText, TextAlignmentOptions.TopLeft, VrUi.DimTextColor);
                values[i] = VrUi.Text(body, 280, y, Width - 304, h, "", VrUi.BodyText, TextAlignmentOptions.TopLeft, VrUi.TextColor, true);
                if (i == 2 || i == 3)
                {
                    VrUi.Box(body, 280, y + 46, BarWidth, 14, VrUi.ButtonColor);
                    Image bar = VrUi.Box(body, 280, y + 46, 1, 14, VrUi.GoodTextColor);
                    if (i == 2) barA = bar; else barB = bar;
                }
                y += h + 6f;
            }

            Relabel();
            Loc.Changed += Relabel;
            viz.PoseApplied += OnPose;
        }

        void OnDestroy()
        {
            Loc.Changed -= Relabel;
            if (viz != null) viz.PoseApplied -= OnPose;
        }

        void Relabel()
        {
            title.text = Loc.T("status");
            names[0].text = Loc.T("st_position");
            names[1].text = Loc.T("st_sunlight");
            names[2].text = Loc.T("st_wing", AxisConvention.WingLabel(true));      // wing_py: ICD +Y, the client's -Y
            names[3].text = Loc.T("st_wing", AxisConvention.WingLabel(false));
            names[4].text = Loc.T("st_antenna");
            names[5].text = Loc.T("st_aocs");
            names[6].text = Loc.T("st_mission");
            names[7].text = Loc.T("st_power");
            shownSeq = long.MinValue;   // rebuild the value texts in the new language
        }

        long shownSeq = long.MinValue;
        DateTime shownSim;
        HealthLevel shownLevel = (HealthLevel)(-1);
        bool shownJam;
        float nextWarnRefresh;

        void OnPose(StateFrame f, ScenePose p)
        {
            // one new frame = one text update (about once a second), not one per rendered frame
            if (f.Seq == shownSeq && f.SimTimeUtc == shownSim) return;
            shownSeq = f.Seq;
            shownSim = f.SimTimeUtc;
            TrackEclipse(f);
            Fill(f);
        }

        void TrackEclipse(StateFrame f)
        {
            bool jumped = f.SimTimeUtc < lastSim || (f.SimTimeUtc - lastSim).TotalSeconds > 120.0;
            if (jumped)
            {
                eclipseStartKnown = false;          // a jump in time: the start of this eclipse was not seen
                wasEclipse = f.InEclipse;
            }
            else if (f.InEclipse && !wasEclipse)
            {
                eclipseStart = f.SimTimeUtc;
                eclipseStartKnown = true;
            }
            if (!f.InEclipse) eclipseStartKnown = false;
            wasEclipse = f.InEclipse;
            lastSim = f.SimTimeUtc;
        }

        void Fill(StateFrame f)
        {
            CultureInfo inv = CultureInfo.InvariantCulture;

            values[0].text = f.HasGeo
                ? Loc.T("st_lat") + " " + f.LatDeg.ToString("0.0", inv) + "°   " + Loc.T("st_lon") + " " + f.LonDeg.ToString("0.0", inv) + "°\n"
                    + Loc.T("st_alt") + " " + f.AltKm.ToString("0", inv) + " km"
                : Loc.T("st_not_sent");

            string sun;
            if (f.InEclipse)
            {
                sun = Loc.T("st_eclipse");
                if (eclipseStartKnown) sun += "  " + Loc.T("st_ecl_for", VrUi.Clock(f.SimTimeUtc - eclipseStart));
            }
            else if (f.SunFraction < 0.999f) sun = Loc.T("st_penumbra") + " " + (f.SunFraction * 100f).ToString("0", inv) + " %";
            else sun = Loc.T("st_in_sun");
            values[1].text = sun;
            values[1].color = f.InEclipse ? VrUi.WarnTextColor : VrUi.TextColor;

            PowerData pw = viz.PowerFor(f);
            values[2].text = WingText(f.WingPy);
            values[3].text = WingText(f.WingMy);
            // the power of each wing goes under its name (left column), so it never covers the deployment bar
            // rows 2 / 3 are always the data's wing_py / wing_my; only the side named follows the axis names shown
            names[2].text = Loc.T("st_wing", AxisConvention.WingLabel(true)) + (pw != null && pw.HasWings ? "\n" + Loc.T("st_wing_power", pw.WingPyW) : "");
            names[3].text = Loc.T("st_wing", AxisConvention.WingLabel(false)) + (pw != null && pw.HasWings ? "\n" + Loc.T("st_wing_power", pw.WingMyW) : "");
            SetBar(barA, f.WingPy);
            SetBar(barB, f.WingMy);

            string ant;
            bool jam = f.Antenna.State == DeployState.Jammed;
            if (jam) ant = Loc.T("st_ant_jam");
            else if (f.Antenna.State == DeployState.Deployed) ant = Loc.T("st_ant_out");
            else if (f.Antenna.State == DeployState.Stowed) ant = Loc.T("st_ant_in");
            else ant = Loc.T("st_not_sent");
            values[4].text = ant;
            values[4].color = jam ? VrUi.WarnTextColor : f.Antenna.State == DeployState.Deployed ? VrUi.GoodTextColor : VrUi.TextColor;

            values[5].text = string.IsNullOrEmpty(f.AocsMode) ? Loc.T("st_not_sent")
                : f.AocsMode + (string.IsNullOrEmpty(f.Pointing) ? "" : "  (" + f.Pointing + ")");
            values[6].text = string.IsNullOrEmpty(f.ScMode) ? Loc.T("st_not_sent")
                : f.ScMode + (string.IsNullOrEmpty(f.Phase) ? "" : "  (" + f.Phase + ")");

            // channel 2 is optional (client, 18 Nov 2026): "off" is a normal state, not missing data
            values[7].text = pw == null ? (f.Power == null && !viz.PowerOn ? Loc.T("st_power_off") : Loc.T("st_not_sent"))
                : Loc.T("st_power_val", pw.GeneratedW, pw.ConsumedW) + (pw.HasBattery ? Loc.T("st_battery", pw.BatterySocPct) : "");
        }

        static string WingText(DeployInfo d)
        {
            if (d.State == DeployState.Unknown) return Loc.T("st_not_sent");
            if (d.State == DeployState.Jammed) return Loc.T("st_ant_jam");
            return Loc.T("st_deployed_pct", d.Fraction * 100f);
        }

        static void SetBar(Image bar, DeployInfo d)
        {
            float k = d.State == DeployState.Unknown ? 0f : Mathf.Clamp01(d.Fraction);
            bar.rectTransform.sizeDelta = new Vector2(Mathf.Max(1f, BarWidth * k), 14f);
            bar.color = k >= 0.999f ? VrUi.GoodTextColor : VrUi.WarnTextColor;
        }

        void Update()
        {
            if (viz == null || viz.Source == null) return;

            // warning strip: data health first, then the jammed antenna
            HealthLevel level = viz.Health.Level;
            bool jam = viz.Shown.Antenna == "Jammed";
            bool stale = level == HealthLevel.Stale;
            if (level == shownLevel && jam == shownJam && !(stale && Time.unscaledTime >= nextWarnRefresh)) return;
            shownLevel = level;
            shownJam = jam;
            nextWarnRefresh = Time.unscaledTime + 1f;

            string w = "";
            switch (level)
            {
                case HealthLevel.Stale: w = Loc.T("warn_data") + ": " + Loc.T("warn_stale", viz.Source.SecondsSinceLastFrame); break;
                case HealthLevel.Disconnected: w = Loc.T("warn_data") + ": " + Loc.T("warn_disconnected"); break;
                case HealthLevel.BadData: w = Loc.T("warn_data") + ": " + Loc.T("warn_bad"); break;
                case HealthLevel.WaitingForData: w = Loc.T("warn_waiting"); break;
            }
            if (jam) w += (w.Length > 0 ? "\n" : "") + Loc.T("warn_jam");

            bool show = w.Length > 0;
            warnBox.gameObject.SetActive(show);
            warnText.text = w;
            body.anchoredPosition = new Vector2(0f, show ? -(78f + 126f) : -78f);   // rows move down to make room

            if (viz.CurrentFrame == null)
                for (int i = 0; i < values.Length; i++) values[i].text = i == 0 ? Loc.T("st_no_data") : "";
        }
    }
}
