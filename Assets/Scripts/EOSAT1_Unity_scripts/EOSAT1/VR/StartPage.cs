using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace EOSAT1
{
    /// <summary>
    /// The start (home) page (25 Nov 2026): what the user sees when the app opens, floating in empty space.
    ///
    ///   START              hides this page and starts the simulation (VrInterface.StartSimulation)
    ///   English / Français the language, as on the Info page
    ///   CONTROLS           the controller diagram (the same panel as Info > Controls)
    ///   TUTORIAL           the interactive tutorial (Tutorial.cs, 27 Nov 2026; it replaced the planned video)
    ///   MISSION            a panel with the mission statement
    /// The two sub-pages have a Back button under them; B (Backspace on the PC) also goes back.
    /// Info > "Return to home" brings this page back. VrInterface places the panels and hides the scene while it is open.
    /// </summary>
    public class StartPage : MonoBehaviour
    {
        public enum Sub { Closed, Home, Controls, Mission }

        public const float HomeWidth = 760f, HomeHeight = 790f;
        public const float MissionWidth = 1500f, MissionHeight = 900f;
        public const float StripWidth = 260f, StripHeight = 120f;

        VrInterface ui;
        Canvas home, mission, strip;
        RectTransform homeFrame, stripFrame;
        VrButton startButton, enButton, frButton, backButton, tutorialButton;
        readonly List<System.Action> relabelers = new List<System.Action>();

        public Sub Current { get; private set; }
        public bool IsOpen { get { return Current != Sub.Closed; } }
        public Canvas HomeCanvas { get { return home; } }
        public Canvas MissionCanvas { get { return mission; } }
        public Canvas BackStrip { get { return strip; } }
        public IEnumerable<Canvas> Canvases { get { yield return home; yield return mission; yield return strip; } }
        /// <summary>The TUTORIAL button (for the tests).</summary>
        public VrButton TutorialButton { get { return tutorialButton; } }

        public static StartPage Create(VrInterface ui, Camera eventCamera)
        {
            Canvas c = VrUi.Panel("VR Home", HomeWidth, HomeHeight, eventCamera);
            // the logic lives on its own object, which stays active while the panels come and go
            var p = new GameObject("VR Start Page").AddComponent<StartPage>();
            p.ui = ui;
            p.home = c;
            p.Build(eventCamera);
            return p;
        }

        // ------------------------------------------------------------------ building

        void Build(Camera cam)
        {
            const float m = 24f, w = HomeWidth - 2f * m;
            Transform t = home.transform;
            TextMeshProUGUI title = VrUi.Text(t, m, 26, w, 56, "EOSAT-1", VrUi.TitleText, TextAlignmentOptions.Center, VrUi.AccentColor, true);
            TextMeshProUGUI sub = VrUi.Text(t, m, 84, w, 40, "", VrUi.SmallText, TextAlignmentOptions.Center, VrUi.DimTextColor);
            relabelers.Add(() => sub.text = Loc.T("home_sub"));

            startButton = Button(t, m, 140, w, 170, "home_start", () => ui.StartSimulation(), 76f);
            float half = (w - VrUi.Gap) / 2f;
            enButton = Button(t, m, 324, half, 56, null, () => { Loc.SetFrench(false); }, VrUi.SmallText);
            frButton = Button(t, m + half + VrUi.Gap, 324, half, 56, null, () => { Loc.SetFrench(true); }, VrUi.SmallText);
            enButton.Label = "English";
            frButton.Label = "Français";
            Button(t, m, 404, w, 110, "home_controls", () => Open(Sub.Controls), VrUi.TitleText - 4f);
            tutorialButton = Button(t, m, 528, w, 110, "home_tutorial", () => ui.StartTutorial(), VrUi.TitleText - 4f);
            Button(t, m, 652, w, 110, "home_mission", () => Open(Sub.Mission), VrUi.TitleText - 4f);
            homeFrame = VrUi.FocusFrame(t);

            BuildMission(cam);
            BuildStrip(cam);

            Relabel();
            Loc.Changed += Relabel;
            Current = Sub.Closed;
            ShowCanvases();
        }

        void BuildMission(Camera cam)
        {
            mission = VrUi.Panel("VR Mission", MissionWidth, MissionHeight, cam);
            Transform t = mission.transform;
            TextMeshProUGUI title = VrUi.Text(t, 60, 40, MissionWidth - 120, 80, "", 64f, TextAlignmentOptions.Left, VrUi.AccentColor, true);
            TextMeshProUGUI body = VrUi.Text(t, 60, 150, MissionWidth - 120, MissionHeight - 260, "", 46f, TextAlignmentOptions.TopLeft, VrUi.TextColor);
            body.lineSpacing = 12f;
            body.enableAutoSizing = true;          // the French is longer
            body.fontSizeMin = 34f;
            body.fontSizeMax = 46f;
            TextMeshProUGUI team = VrUi.Text(t, 60, MissionHeight - 90, MissionWidth - 120, 50, "", 34f, TextAlignmentOptions.Left, VrUi.DimTextColor);
            relabelers.Add(() => { title.text = Loc.T("home_mission_title"); body.text = Loc.T("home_mission_text"); team.text = Loc.T("home_mission_team"); });
        }

        void BuildStrip(Camera cam)
        {
            strip = VrUi.Panel("VR Home Back", StripWidth, StripHeight, cam);
            Transform t = strip.transform;
            backButton = Button(t, 12, 12, 236, StripHeight - 24, "back", Back, VrUi.BodyText);
            stripFrame = VrUi.FocusFrame(t);
        }

        VrButton Button(Transform parent, float x, float y, float w, float h, string key, UnityEngine.Events.UnityAction onClick, float size)
        {
            VrButton b = VrUi.Button(parent, x, y, w, h, "", onClick, size);
            b.gameObject.AddComponent<VrHoverSelect>();         // pointing at it (mouse) highlights it, as in the menu
            if (key != null) relabelers.Add(() => b.Label = Loc.T(key));
            return b;
        }

        void Relabel()
        {
            foreach (System.Action a in relabelers) a();
            enButton.SetActive(!Loc.French);
            frButton.SetActive(Loc.French);
        }

        void OnDestroy()
        {
            Loc.Changed -= Relabel;
        }

        // ------------------------------------------------------------------ pages

        /// <summary>Show the home page itself, or one of its sub-pages (Closed hides everything).</summary>
        public void Open(Sub s)
        {
            Current = s;
            ShowCanvases();
            if (ui.Menu != null) ui.Menu.SetControlsVisible(s == Sub.Controls);
            EventSystem es = EventSystem.current;
            if (es != null)
                es.SetSelectedGameObject(s == Sub.Closed ? null : s == Sub.Home ? startButton.gameObject : backButton.gameObject);
        }

        /// <summary>B / Back: from a sub-page back to the home page.</summary>
        public void Back()
        {
            if (Current == Sub.Controls || Current == Sub.Mission) Open(Sub.Home);
        }

        void ShowCanvases()
        {
            home.gameObject.SetActive(Current == Sub.Home);
            mission.gameObject.SetActive(Current == Sub.Mission);
            strip.gameObject.SetActive(Current == Sub.Controls || Current == Sub.Mission);
        }

        // ------------------------------------------------------------------ every frame

        void LateUpdate()
        {
            Follow(homeFrame, home);
            Follow(stripFrame, strip);
        }

        /// <summary>The highlight frame sits on the selected control of this panel (stick or laser), as in the menu.</summary>
        static void Follow(RectTransform frame, Canvas c)
        {
            EventSystem es = EventSystem.current;
            GameObject sel = es != null ? es.currentSelectedGameObject : null;
            bool mine = c.gameObject.activeInHierarchy && sel != null && sel.activeInHierarchy && sel.transform.IsChildOf(c.transform);
            frame.gameObject.SetActive(mine);
            if (!mine) return;
            var rt = (RectTransform)sel.transform;
            if (frame.parent != rt) frame.SetParent(rt, false);
            frame.anchorMin = Vector2.zero;
            frame.anchorMax = Vector2.one;
            frame.offsetMin = new Vector2(-7f, -7f);
            frame.offsetMax = new Vector2(7f, 7f);
            frame.SetAsLastSibling();
        }
    }
}
