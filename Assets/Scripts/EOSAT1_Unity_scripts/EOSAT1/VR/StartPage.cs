using System.Collections.Generic;
using System.IO;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using UnityEngine.Video;

namespace EOSAT1
{
    /// <summary>
    /// The start (home) page (25 Nov 2026): what the user sees when the app opens, floating in empty space.
    ///
    ///   START              hides this page and starts the simulation (VrInterface.StartSimulation)
    ///   English / Français the language, as on the Info page
    ///   CONTROLS           the controller diagram (the same panel as Info > Controls)
    ///   TUTORIAL           a large panel that plays Assets/StreamingAssets/EOSAT1 Tutorial.mp4
    ///   MISSION            a panel with the mission statement
    /// Each of the three sub-pages has a Back button under it; B (Backspace on the PC) also goes back.
    /// Info > "Return to home" brings this page back. VrInterface places the panels and hides the scene while it is open.
    /// </summary>
    public class StartPage : MonoBehaviour
    {
        public enum Sub { Closed, Home, Controls, Tutorial, Mission }

        public const float HomeWidth = 760f, HomeHeight = 790f;
        public const float BigWidth = 2200f, BigHeight = 1200f;          // tutorial: same size as the controls diagram
        public const float MissionWidth = 1500f, MissionHeight = 900f;
        public const float StripWidth = 760f, StripHeight = 120f;
        public const string TutorialFile = "EOSAT1 Tutorial.mp4";

        VrInterface ui;
        Canvas home, tutorial, mission, strip;
        RectTransform homeFrame, stripFrame;
        VrButton startButton, enButton, frButton, backButton, playButton, restartButton;
        TextMeshProUGUI tutorialNote;
        RawImage video;
        VideoPlayer player;
        RenderTexture videoTex;
        readonly List<System.Action> relabelers = new List<System.Action>();

        public Sub Current { get; private set; }
        public bool IsOpen { get { return Current != Sub.Closed; } }
        public Canvas HomeCanvas { get { return home; } }
        public Canvas TutorialCanvas { get { return tutorial; } }
        public Canvas MissionCanvas { get { return mission; } }
        public Canvas BackStrip { get { return strip; } }
        public IEnumerable<Canvas> Canvases { get { yield return home; yield return tutorial; yield return mission; yield return strip; } }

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
            Button(t, m, 528, w, 110, "home_tutorial", () => Open(Sub.Tutorial), VrUi.TitleText - 4f);
            Button(t, m, 652, w, 110, "home_mission", () => Open(Sub.Mission), VrUi.TitleText - 4f);
            homeFrame = VrUi.FocusFrame(t);

            BuildTutorial(cam);
            BuildMission(cam);
            BuildStrip(cam);

            Relabel();
            Loc.Changed += Relabel;
            Current = Sub.Closed;
            ShowCanvases();
        }

        void BuildTutorial(Camera cam)
        {
            tutorial = VrUi.Panel("VR Tutorial", BigWidth, BigHeight, cam);
            Transform t = tutorial.transform;
            TextMeshProUGUI title = VrUi.Text(t, 40, 22, BigWidth - 80, 64, "", 60f, TextAlignmentOptions.Left, VrUi.TextColor, true);
            relabelers.Add(() => title.text = Loc.T("home_tutorial_title"));
            const float vy = 100f, vh = BigHeight - vy - 26f, vw = vh * 16f / 9f;
            float vx = (BigWidth - vw) * 0.5f;
            VrUi.Box(t, vx, vy, vw, vh, new Color(0f, 0f, 0f, 1f));
            var go = new GameObject("Video", typeof(RectTransform));
            go.transform.SetParent(t, false);
            VrUi.Place((RectTransform)go.transform, vx, vy, vw, vh);
            video = go.AddComponent<RawImage>();
            video.raycastTarget = false;
            video.enabled = false;
            tutorialNote = VrUi.Text(t, vx + 60, vy + vh * 0.5f - 120, vw - 120, 240, "", 48f, TextAlignmentOptions.Center, VrUi.DimTextColor);

            player = tutorial.gameObject.AddComponent<VideoPlayer>();
            player.playOnAwake = false;
            player.isLooping = false;
            player.source = VideoSource.Url;
            player.renderMode = VideoRenderMode.RenderTexture;
            player.audioOutputMode = VideoAudioOutputMode.Direct;
            videoTex = new RenderTexture(1920, 1080, 0) { name = "EOSAT1 tutorial video" };
            player.targetTexture = videoTex;
            video.texture = videoTex;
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
            playButton = Button(t, 262, 12, 236, StripHeight - 24, null, TogglePlay, VrUi.BodyText);
            restartButton = Button(t, 512, 12, 236, StripHeight - 24, "tut_restart", Restart, VrUi.BodyText);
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
            if (videoTex != null) videoTex.Release();
        }

        // ------------------------------------------------------------------ pages

        /// <summary>Show the home page itself, or one of its sub-pages (Closed hides everything).</summary>
        public void Open(Sub s)
        {
            Current = s;
            ShowCanvases();
            if (s == Sub.Tutorial) StartVideo(); else StopVideo();
            if (ui.Menu != null) ui.Menu.SetControlsVisible(s == Sub.Controls);
            EventSystem es = EventSystem.current;
            if (es != null)
                es.SetSelectedGameObject(s == Sub.Closed ? null : s == Sub.Home ? startButton.gameObject : backButton.gameObject);
        }

        /// <summary>B / Back: from a sub-page back to the home page.</summary>
        public void Back()
        {
            if (Current == Sub.Controls || Current == Sub.Tutorial || Current == Sub.Mission) Open(Sub.Home);
        }

        void ShowCanvases()
        {
            home.gameObject.SetActive(Current == Sub.Home);
            tutorial.gameObject.SetActive(Current == Sub.Tutorial);
            mission.gameObject.SetActive(Current == Sub.Mission);
            bool sub = Current == Sub.Controls || Current == Sub.Tutorial || Current == Sub.Mission;
            strip.gameObject.SetActive(sub);
            bool videoButtons = Current == Sub.Tutorial && HasVideo;
            playButton.gameObject.SetActive(videoButtons);
            restartButton.gameObject.SetActive(videoButtons);
            // the strip is only as wide as the buttons on it: just Back, or Back + Play + Restart
            float w = videoButtons ? StripWidth : 260f;
            ((RectTransform)strip.transform).sizeDelta = new Vector2(w, StripHeight);
            Transform bg = strip.transform.Find("Background");
            if (bg != null) ((RectTransform)bg).sizeDelta = new Vector2(w, StripHeight);
        }

        // ------------------------------------------------------------------ tutorial video

        static string VideoPath { get { return Path.Combine(Application.streamingAssetsPath, TutorialFile); } }
        static bool HasVideo { get { return File.Exists(VideoPath); } }

        void StartVideo()
        {
            if (!HasVideo)
            {
                video.enabled = false;
                tutorialNote.text = Loc.T("tut_missing", TutorialFile);
                tutorialNote.gameObject.SetActive(true);
                return;
            }
            tutorialNote.gameObject.SetActive(false);
            video.enabled = true;
            if (player.url != VideoPath) player.url = VideoPath;
            player.Play();
        }

        void StopVideo()
        {
            if (player != null && player.isPlaying) player.Pause();
        }

        void TogglePlay()
        {
            if (!HasVideo) return;
            if (player.isPlaying) player.Pause(); else player.Play();
        }

        void Restart()
        {
            if (!HasVideo) return;
            player.time = 0;
            player.Play();
        }

        // ------------------------------------------------------------------ every frame

        void LateUpdate()
        {
            if (playButton.gameObject.activeSelf) playButton.Label = Loc.T(player.isPlaying ? "tut_pause" : "tut_play");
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
