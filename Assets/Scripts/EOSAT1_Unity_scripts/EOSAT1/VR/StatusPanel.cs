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
    ///   sunlight            sun.in_eclipse, sun.sun_fraction
    ///   solar wings         deploy.wing_py / wing_my: fraction as "% deployed" (each wing), with a bar
    ///   antenna             deploy.antenna.state: DEPLOYED / NOT DEPLOYED / JAMMED
    ///   attitude mode       attitude.aocs_mode (and attitude.pointing)
    ///   mission mode        mission.sc_mode (and mission.phase)
    ///   ground station      mission.in_contact, mission.ground_station: IN CONTACT (name) / NO CONTACT. This is the
    ///                       spacecraft's radio pass, not our link to the cloud (that one is the warning strip). While
    ///                       no data comes in it says "unknown", so an old "in contact" is never left on screen.
    ///   over the Earth      orbit.lat_deg, orbit.lon_deg, orbit.alt_km
    ///   solar power         power.generated_w, power.wings.wing_py/wing_my.power_w, power.battery.soc_pct
    ///                       (ICD issue 2 channel 2, section 5a; only when the power channel or a power file is used)
    ///
    /// A field that the data does not carry is shown as "not in the data", never guessed.
    /// The data warning (late, lost or unreadable data) and the JAMMED warning appear at the top of this panel.
    ///
    /// Layout (Design Day pass, 22 Nov 2026): each row is a small label ABOVE its value, both using the full panel
    /// width, and the rows are stacked by the measured height of their text. A long French value ("EN ÉCLIPSE
    /// depuis 12:34", a mission phase name) therefore wraps onto a second line and pushes the next row down instead
    /// of running into it. The panel grows if the text needs it; values shrink a little (auto-size, 28-34 px) only
    /// for a single word too long for the line. Order: sunlight first, then wings, antenna, modes, position, power.
    /// </summary>
    public class StatusPanel : MonoBehaviour
    {
        public const float Width = 620f, Height = 864f;
        const int Rows = 9;
        const float Side = 24f, TitleH = 78f, RowGap = 16f, LabelGap = 2f;
        const float WingTextW = 300f, BarX = Side + 316f, BarWidth = 250f, BarH = 16f;

        /// <summary>Order on screen (row numbers as in ValueText): sunlight, wing, wing, antenna, attitude, mission, ground station, position, power.</summary>
        static readonly int[] DisplayOrder = { 1, 2, 3, 4, 5, 6, 8, 0, 7 };

        VizController viz;
        Canvas canvas;
        RectTransform background;
        Image warnBox;
        TextMeshProUGUI warnText, title;
        readonly TextMeshProUGUI[] names = new TextMeshProUGUI[Rows];
        readonly TextMeshProUGUI[] values = new TextMeshProUGUI[Rows];
        Image barBackA, barBackB, barA, barB;
        RectTransform body;
        float warnHeight;

        // time spent in eclipse (N3): counted in simulator time from the moment the display saw it begin
        bool wasEclipse;
        bool eclipseStartKnown;
        DateTime eclipseStart, lastSim;

        /// <summary>The texts as shown (for tests): 0 lat/lon/alt, 1 sunlight, 2 wing +Y, 3 wing -Y, 4 antenna, 5 attitude mode, 6 mission mode, 7 solar power, 8 ground station.</summary>
        public string ValueText(int row) { return values[row] != null ? values[row].text : ""; }
        public string WarningText { get { return warnBox != null && warnBox.gameObject.activeSelf ? warnText.text : ""; } }
        public Canvas Canvas { get { return canvas; } }
        /// <summary>Panel height after the last layout, in panel pixels (for tests and screenshots).</summary>
        public float CurrentHeight { get; private set; }

        /// <summary>
        /// Tests: true when no two rows overlap and every text fits inside its row (checked on the layout as drawn).
        /// 'detail' names the first problem.
        /// </summary>
        public bool LayoutIsClean(out string detail)
        {
            Layout();
            float lastBottom = -1f;
            for (int k = 0; k < DisplayOrder.Length; k++)
            {
                int i = DisplayOrder[k];
                float top = -names[i].rectTransform.anchoredPosition.y;
                float labelBottom = top + names[i].preferredHeight;
                float valueTop = -values[i].rectTransform.anchoredPosition.y;
                float valueBottom = valueTop + values[i].preferredHeight;
                if (top < lastBottom - 0.5f) { detail = "row '" + names[i].text + "' starts inside the row above it"; return false; }
                if (valueTop < labelBottom - 0.5f) { detail = "value of '" + names[i].text + "' overlaps its label"; return false; }
                if (values[i].isTextOverflowing) { detail = "value of '" + names[i].text + "' overflows"; return false; }
                lastBottom = valueBottom;
            }
            detail = "";
            return true;
        }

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
            Transform bg = t.Find("Background");
            background = bg != null ? (RectTransform)bg : null;
            title = VrUi.Text(t, Side, 14, Width - 2 * Side, 56, "", VrUi.TitleText, TextAlignmentOptions.Left, VrUi.TextColor, true);

            warnBox = VrUi.Box(t, 16, TitleH, Width - 32, 118, VrUi.WarnPanelColor);
            warnText = VrUi.Text(warnBox.transform, 14, 8, Width - 60, 106, "", VrUi.SmallText, TextAlignmentOptions.TopLeft, VrUi.WarnTextColor, true);
            warnText.lineSpacing = 4f;
            warnBox.gameObject.SetActive(false);

            body = VrUi.Group(t, "Rows", 0, TitleH, Width, Height - TitleH);
            for (int i = 0; i < Rows; i++)
            {
                names[i] = VrUi.Text(body, Side, 0, Width - 2 * Side, 34, "", VrUi.SmallText, TextAlignmentOptions.TopLeft, VrUi.DimTextColor);
                names[i].lineSpacing = 2f;
                bool wing = i == 2 || i == 3;
                values[i] = VrUi.Text(body, Side, 0, wing ? WingTextW : Width - 2 * Side, 40, "", VrUi.BodyText, TextAlignmentOptions.TopLeft, VrUi.TextColor, true);
                values[i].lineSpacing = 6f;
                values[i].enableAutoSizing = true;          // only kicks in for one word longer than the line
                values[i].fontSizeMin = 28f;
                values[i].fontSizeMax = VrUi.BodyText;
                if (wing)
                {
                    Image back = VrUi.Box(body, BarX, 0, BarWidth, BarH, VrUi.ButtonColor);
                    Image bar = VrUi.Box(body, BarX, 0, 1, BarH, VrUi.GoodTextColor);
                    if (i == 2) { barBackA = back; barA = bar; } else { barBackB = back; barB = bar; }
                }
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
            names[8].text = Loc.T("st_gs");
            shownSeq = long.MinValue;   // rebuild the value texts in the new language
            Layout();
        }

        // ------------------------------------------------------------------ layout

        /// <summary>Stacks the rows by the height their text needs, then sizes the panel to fit.</summary>
        void Layout()
        {
            if (body == null) return;
            float y = 0f;
            for (int k = 0; k < DisplayOrder.Length; k++)
            {
                int i = DisplayOrder[k];
                TextMeshProUGUI n = names[i], v = values[i];
                float labelH = Mathf.Ceil(n.GetPreferredValues(n.text, n.rectTransform.sizeDelta.x, 0f).y);
                Place(n, y, labelH);
                float vy = y + labelH + LabelGap;
                float valueH = Mathf.Ceil(v.GetPreferredValues(string.IsNullOrEmpty(v.text) ? " " : v.text, v.rectTransform.sizeDelta.x, 0f).y);
                Place(v, vy, valueH);
                if (i == 2 || i == 3)
                {
                    // the bar sits on the value's first line, to the right of the text
                    float barY = vy + Mathf.Max(0f, (VrUi.BodyText * 1.2f - BarH) * 0.5f);
                    PlaceBox(i == 2 ? barBackA : barBackB, BarX, barY, BarWidth);
                    PlaceBox(i == 2 ? barA : barB, BarX, barY, (i == 2 ? barA : barB).rectTransform.sizeDelta.x);
                }
                y = vy + valueH + RowGap;
            }

            float top = TitleH + (warnBox.gameObject.activeSelf ? warnHeight + 8f : 0f);
            body.anchoredPosition = new Vector2(0f, -top);
            float h = Mathf.Max(Height, top + y + 8f);
            if (Mathf.Abs(h - CurrentHeight) > 0.5f)
            {
                CurrentHeight = h;
                ((RectTransform)canvas.transform).sizeDelta = new Vector2(Width, h);
                if (background != null) background.sizeDelta = new Vector2(Width, h);
            }
        }

        static void Place(TextMeshProUGUI t, float y, float h)
        {
            RectTransform r = t.rectTransform;
            r.anchoredPosition = new Vector2(r.anchoredPosition.x, -y);
            r.sizeDelta = new Vector2(r.sizeDelta.x, Mathf.Max(h, 1f));
        }

        static void PlaceBox(Image b, float x, float y, float w)
        {
            RectTransform r = b.rectTransform;
            r.anchoredPosition = new Vector2(x, -y);
            r.sizeDelta = new Vector2(w, BarH);
        }

        // ------------------------------------------------------------------ values

        long shownSeq = long.MinValue;
        DateTime shownSim;
        HealthLevel shownLevel = (HealthLevel)(-1);
        bool shownJam;
        string shownUnusual = "";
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
            // the power of each wing goes on its label line, so it never covers the deployment bar
            // rows 2 / 3 are always the data's wing_py / wing_my; only the side named follows the axis names shown
            names[2].text = Loc.T("st_wing", AxisConvention.WingLabel(true)) + (pw != null && pw.HasWings ? "   " + Loc.T("st_wing_power", pw.WingPyW) : "");
            names[3].text = Loc.T("st_wing", AxisConvention.WingLabel(false)) + (pw != null && pw.HasWings ? "   " + Loc.T("st_wing_power", pw.WingMyW) : "");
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
            // a phase name such as SEPARATION_TIMER has no spaces: break after underscores so it wraps cleanly
            values[6].text = string.IsNullOrEmpty(f.ScMode) ? Loc.T("st_not_sent")
                : f.ScMode + (string.IsNullOrEmpty(f.Phase) ? "" : "  (" + f.Phase.Replace("_", "_​") + ")");

            ContactText(f);

            // channel 2 is optional (client, 18 Nov 2026): "off" is a normal state, not missing data
            values[7].text = pw == null ? (f.Power == null && !viz.PowerOn ? Loc.T("st_power_off") : Loc.T("st_not_sent"))
                : Loc.T("st_power_val", pw.GeneratedW, pw.ConsumedW) + (pw.HasBattery ? Loc.T("st_battery", pw.BatterySocPct) : "");
            Layout();
        }

        /// <summary>Row 8: the ground-station pass from the frame on screen; "unknown" while no data comes in.</summary>
        void ContactText(StateFrame f)
        {
            Color c;
            values[8].text = ContactLine(f, viz.Health.Level, out c);
            values[8].color = c;
        }

        /// <summary>The ground-station text for a frame and the data health (also used by LP Test 26).</summary>
        public static string ContactLine(StateFrame f, HealthLevel level, out Color color)
        {
            color = VrUi.TextColor;
            if (level == HealthLevel.Stale || level == HealthLevel.Disconnected || f == null)
            {
                color = VrUi.WarnTextColor;
                return Loc.T("st_gs_unknown");
            }
            if (!f.HasContact) return Loc.T("st_not_sent");
            if (!f.InContact) return Loc.T("st_gs_out");
            color = VrUi.GoodTextColor;
            return string.IsNullOrEmpty(f.GroundStation) ? Loc.T("st_gs_in_any") : Loc.T("st_gs_in", f.GroundStation);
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
            bar.rectTransform.sizeDelta = new Vector2(Mathf.Max(1f, BarWidth * k), BarH);
            bar.color = k >= 0.999f ? VrUi.GoodTextColor : VrUi.WarnTextColor;
        }

        void Update()
        {
            if (viz == null || viz.Source == null) return;

            // warning strip: data health first, then the jammed antenna
            HealthLevel level = viz.Health.Level;
            bool jam = viz.Shown.Antenna == "Jammed";
            bool stale = level == HealthLevel.Stale;
            string unusual = "";
            foreach (Plausibility.Issue i in viz.Unusual) unusual += (unusual.Length > 0 ? "; " : "") + i.Text;
            if (level == shownLevel && jam == shownJam && unusual == shownUnusual && !(stale && Time.unscaledTime >= nextWarnRefresh)) return;
            bool linkChanged = level != shownLevel;
            shownLevel = level;
            shownJam = jam;
            shownUnusual = unusual;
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
            if (unusual.Length > 0) w += (w.Length > 0 ? "\n" : "") + Loc.T("warn_unusual", unusual);

            bool show = w.Length > 0;
            warnBox.gameObject.SetActive(show);
            warnText.text = w;
            if (show)
            {
                // the strip is as tall as its text (French warnings run to three lines)
                float th = Mathf.Ceil(warnText.GetPreferredValues(w, Width - 60f, 0f).y);
                warnHeight = th + 16f;
                warnText.rectTransform.sizeDelta = new Vector2(Width - 60f, th + 4f);
                warnBox.rectTransform.sizeDelta = new Vector2(Width - 32f, warnHeight);
            }

            if (linkChanged) ContactText(viz.CurrentFrame);     // "unknown" as soon as the data stops, back when it returns
            if (viz.CurrentFrame == null)
                for (int i = 0; i < values.Length; i++) values[i].text = i == 1 ? Loc.T("st_no_data") : "";
            Layout();
        }
    }
}
