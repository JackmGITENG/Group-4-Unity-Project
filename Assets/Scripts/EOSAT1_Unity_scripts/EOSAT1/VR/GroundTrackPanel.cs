using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace EOSAT1
{
    /// <summary>
    /// The client's ground track (G6, DC21). Prof. Newland (18 Nov 2026): it is a web page, https://wall.c2o.live, part of
    /// the live simulation (not in the offline kit); he can run it at an agreed time.
    ///
    /// Unity has no built-in web view and the paid ones break the $50 limit (DC35), so:
    ///   1. "Open ground track" (Info page, and the button on this panel) opens the page in the PC's own browser.
    ///      In the headset it is seen through the Quest Link desktop view. Always available.
    ///   2. Optional (groundTrackSnapshot = true in eosat1_settings.json): a picture of the page, taken every
    ///      groundTrackSnapshotSeconds by a hidden Microsoft Edge (--headless --screenshot), shown on this panel.
    ///      View only. It uses its own Edge profile folder, so it never touches the user's browser.
    /// The URL comes from the settings (groundTrackUrl, or -groundtrack on the command line), so it changes without a rebuild.
    ///
    /// The page always shows the LIVE simulator, whatever data source is selected. So (29 Nov 2026, decided with Jack)
    /// while the selected source is not live (the sample file or a recorded session) no picture is taken or shown, and
    /// this panel and the large one (Info > Open ground track) say that the ground track is from the live simulation only.
    /// The picture comes back as soon as a live source (cloud WebSocket or TCP) is selected again.
    ///
    /// 30 Nov 2026: for those sources the panel now draws its own ground track from the data instead (TrackMap): the
    /// path so far, the next orbit, the ground stations and EOSAT-1, on a flat map of the scene's Earth.
    /// A button on the Info page (under Map Fullscreen) swaps the two: our map on live data too, or the client's page on
    /// the sample file (with a note that the page always shows the live simulator). A change of source puts back the
    /// usual one (page for live, map otherwise).
    /// </summary>
    public class GroundTrackPanel : MonoBehaviour
    {
        // wider than before (720 px) so the picture of the page is easier to read (24 Nov 2026)
        public const float Width = 960f;
        const float PicX = 24f, PicY = 112f, PicW = Width - 48f, PicH = (Width - 48f) * 9f / 16f;
        public const float Height = PicY + PicH + 22f;
        const int ShotW = 1280, ShotH = 720;
        const int ShotTimeoutMs = 45000;

        Canvas canvas;
        TextMeshProUGUI title, text;
        RawImage picture;
        Image pictureBox;
        Texture2D pictureTex;
        VrButton openButton;
        bool swapped;              // the user swapped page <-> map with the button

        /// <summary>True while the client's page is shown (live, unless swapped; or the sample file, swapped).</summary>
        public bool ShowsClientPage { get { return PageAvailable && SourceIsLive != swapped; } }

        /// <summary>
        /// The picture of the client's page is taken by Microsoft Edge on a Windows PC. In the Quest standalone app
        /// (Android, 1 Dec 2026) there is no Edge, so the panel always shows our own map there and the swap button is off.
        /// </summary>
        public static bool PageAvailable
        {
            get { return Application.platform == RuntimePlatform.WindowsPlayer || Application.platform == RuntimePlatform.WindowsEditor; }
        }

        /// <summary>Swap between the client's page and our own map (the button on this panel and on the large one).</summary>
        public void SwapView()
        {
            swapped = !swapped;
            if (ShowsClientPage && !picture.enabled) nextShotAt = 0f;     // no picture showing: take one now
            Refresh();
        }

        /// <summary>For the swap button (Info page): what is shown now.</summary>
        public string SwapLabel { get { return Loc.T(ShowsClientPage ? "track_to_page" : "track_to_map"); } }
        TrackMap ownMap;
        /// <summary>True while the panel shows our own ground track (sample file or a recording).</summary>
        public bool ShowsOwnMap { get { return ownMap != null && ownMap.Root.gameObject.activeSelf; } }

        // snapshot worker (background thread) -> main thread
        Thread worker;
        volatile bool shotRunning;
        volatile string shotReadyPath;
        volatile string shotError;        // a Loc key (track_r_...) saying why there is no picture; null = fine
        volatile string shotDetail;       // the value for that text (HTTP code, seconds, message)
        float nextShotAt;
        string shotWhen = "";

        public Canvas Canvas { get { return canvas; } }
        /// <summary>Last thing that happened (opened / picture / error), for the Info page and the tests.</summary>
        public string LastMessage { get; private set; }
        public bool HasPicture { get { return pictureTex != null; } }
        /// <summary>The latest picture of the page (null until one has loaded), for the large view (Info > Ground track).</summary>
        public Texture PictureTexture { get { return pictureTex != null && picture.enabled && ShowsClientPage ? pictureTex : null; } }
        /// <summary>The line under the title ("Updated ..." or why there is no picture yet).</summary>
        public string StatusLine { get { return text != null ? text.text : ""; } }

        public static GroundTrackPanel Create(Camera eventCamera)
        {
            Canvas c = VrUi.Panel("VR Ground Track", Width, Height, eventCamera);
            var p = c.gameObject.AddComponent<GroundTrackPanel>();
            p.canvas = c;
            p.LastMessage = "";
            p.title = VrUi.Text(c.transform, 24, 14, Width - 300, 56, "", VrUi.TitleText, TextAlignmentOptions.Left, VrUi.TextColor, true);
            p.title.enableAutoSizing = true;
            p.title.fontSizeMin = 28f;
            p.title.fontSizeMax = VrUi.TitleText;
            p.openButton = VrUi.Button(c.transform, Width - 24 - 260, 14, 260, 64, "", () => p.OpenInBrowser(), VrUi.SmallText);
            p.text = VrUi.Text(c.transform, 24, 78, Width - 48, 54, "", VrUi.LabelText, TextAlignmentOptions.TopLeft, VrUi.DimTextColor);

            p.pictureBox = VrUi.Box(c.transform, PicX, PicY, PicW, PicH, new Color(0.01f, 0.015f, 0.025f, 1f));
            var go = new GameObject("Ground track picture", typeof(RectTransform));
            go.transform.SetParent(c.transform, false);
            VrUi.Place((RectTransform)go.transform, PicX, PicY, PicW, PicH);
            p.picture = go.AddComponent<RawImage>();
            p.picture.raycastTarget = false;
            p.picture.enabled = false;
            p.ownMap = TrackMap.Build(c.transform, PicX, PicY, PicW, PicH, 22f);
            p.ownMap.SetActive(false);

            p.Refresh();
            Loc.Changed += p.Refresh;
            return p;
        }

        static string Url { get { return (AppSettings.Current.groundTrackUrl ?? "").Trim(); } }

        bool subscribedToViz, lastLive = true;

        VizController Viz
        {
            get
            {
                if (viz == null) viz = FindAnyObjectByType<VizController>();
                if (viz != null && !subscribedToViz) { viz.SourceChanged += OnSourceChanged; subscribedToViz = true; }
                return viz;
            }
        }

        /// <summary>True while the selected data source is the live simulator (cloud WebSocket or TCP): only then does the
        /// client's page match what is shown. False for the sample file and recorded sessions.</summary>
        public bool SourceIsLive
        {
            get
            {
                VizController v = Viz;
                return v == null || v.Source == null || v.Source is WsFrameSource || v.Source is TcpFrameSource;
            }
        }

        void OnSourceChanged()
        {
            bool live = SourceIsLive;
            if (live && !lastLive) { if (picture != null) picture.enabled = false; nextShotAt = 0f; shotWhen = ""; }   // no old picture: a fresh one
            swapped = false;             // a new source starts on its usual view
            lastLive = live;
            Refresh();
        }

        void OnEnable() { if (text != null) { nextShotAt = 0f; Refresh(); } }

        void OnDestroy()
        {
            Loc.Changed -= Refresh;
            if (subscribedToViz && viz != null) viz.SourceChanged -= OnSourceChanged;
            if (pictureTex != null) Destroy(pictureTex);
        }

        /// <summary>Redraw the texts (also after the picture was switched on or off in the menu).</summary>
        public void Refresh()
        {
            if (text == null) return;
            if (!AppSettings.Current.groundTrackSnapshot) { shotError = null; nextShotAt = 0f; }
            string url = Url;
            // the picture area only exists when snapshots are on; otherwise the text gets the whole panel
            bool snap = AppSettings.Current.groundTrackSnapshot;
            pictureBox.enabled = snap;
            if (!snap) picture.enabled = false;
            VrUi.Place(text.rectTransform, 24, 82, Width - 48, snap ? PicY - 86 : Height - 100);
            text.enableAutoSizing = true;           // the URL line and the French note must fit above the picture
            text.fontSizeMin = 20f;
            text.fontSizeMax = snap ? 26f : VrUi.SmallText;
            text.lineSpacing = 6f;
            title.text = Loc.T("show_track");
            openButton.Label = Loc.T("track_browser");
            openButton.SetDisabled(url.Length == 0);
            if (!ShowsClientPage)
            {
                // the page is the live simulator: it would not match the sample file or a recording, so (30 Nov 2026)
                // our own ground track, drawn from the data, is shown instead
                pictureBox.enabled = false;
                picture.enabled = false;
                openButton.gameObject.SetActive(false);
                VrUi.Place(text.rectTransform, 24, 82, Width - 48, PicY - 86);
                text.fontSizeMax = 26f;
                text.text = Loc.T("track_own");
                if (ownMap != null) { ownMap.SetActive(true); ownMap.Refresh(Viz); }
                return;
            }
            if (ownMap != null) ownMap.SetActive(false);
            if (url.Length == 0) { text.text = Loc.T("track_waiting"); return; }
            // with a picture on the panel, the picture is the content: just one small line about when it was taken,
            // and no "open in browser" button (no use inside the headset)
            openButton.gameObject.SetActive(!snap);
            if (snap && pictureTex != null && picture.enabled && shotError == null)
            {
                text.text = Loc.T("track_snap_at", shotWhen, AppSettings.Current.groundTrackSnapshotSeconds)
                    + (SourceIsLive ? "" : "\n" + Loc.T("track_page_live_only"));
                return;
            }
            string line2 = !AppSettings.Current.groundTrackSnapshot ? Loc.T("track_r_off")
                : shotError != null ? ReasonText()
                : shotWhen.Length > 0 ? Loc.T("track_snap_at", shotWhen, AppSettings.Current.groundTrackSnapshotSeconds)
                : Loc.T("track_snap_wait");
            text.text = Loc.T("track_ready") + " " + url + "\n" + line2;
        }

        /// <summary>Open the ground track in the PC's browser (works with the buttons only: Info page, DC20).</summary>
        public void OpenInBrowser()
        {
            string url = Url;
            if (!url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) && !url.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
            {
                LastMessage = Loc.T("track_waiting");
                return;
            }
            Application.OpenURL(url);
            LastMessage = Loc.T("track_opened");
            UnityEngine.Debug.Log("EOSAT1 ground track: opened " + url + " in the default browser");
        }

        void Update() { Tick(); if (ShowsOwnMap) ownMap.Refresh(Viz); }


        /// <summary>The reason there is no picture, in plain words (EN / FR).</summary>
        string ReasonText()
        {
            string key = shotError;
            if (key == null) return "";
            return Loc.T("track_snap_fail", key.StartsWith("track_r_") ? Loc.T(key, shotDetail ?? "") : key);
        }

        /// <summary>The reason code of the last failed picture (a Loc key such as track_r_noedge), null when fine. For tests.</summary>
        public string FailReason { get { return shotError; } }

        string loggedReason;
        VizController viz;

        /// <summary>Each new reason goes once into the events file (vr_logs/events_*.txt) and the Unity log.</summary>
        void LogReason()
        {
            string r = shotError == null ? null : shotError + (string.IsNullOrEmpty(shotDetail) ? "" : " (" + shotDetail + ")");
            if (r == loggedReason) return;
            loggedReason = r;
            string line = r == null ? "ground track picture OK" : "ground track picture failed: " + r;
            if (viz == null) viz = FindAnyObjectByType<VizController>();
            if (viz != null) viz.LogNote(line); else UnityEngine.Debug.Log("EOSAT1 " + line);
        }

        /// <summary>One step of the picture loop. The large view calls it while this panel is switched off.</summary>
        public void Tick()
        {
            AppSettings st = AppSettings.Current;
            bool live = SourceIsLive;
            if (live != lastLive) OnSourceChanged();
            if (!ShowsClientPage || !st.groundTrackSnapshot || Url.Length == 0) return;      // pictures only while the page is shown

            // a finished picture: load it (Texture2D must be made on the main thread)
            string ready = shotReadyPath;
            if (ready != null)
            {
                shotReadyPath = null;
                try
                {
                    byte[] png = File.ReadAllBytes(ready);
                    if (pictureTex == null) pictureTex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                    if (!ShowsClientPage) { }    // swapped to the map while the picture was being taken: not shown
                    else if (pictureTex.LoadImage(png))
                    {
                        picture.texture = pictureTex;
                        picture.enabled = true;
                        shotWhen = DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
                        LastMessage = Loc.T("track_snap_at", shotWhen, st.groundTrackSnapshotSeconds);
                    }
                    else { shotDetail = ""; shotError = "track_r_nopic"; }
                }
                catch (Exception e) { shotDetail = e.Message; shotError = "track_r_other"; }
                LogReason();
                Refresh();
            }
            else if (shotError != null && !shotRunning && LastMessage != ReasonText())
            {
                LastMessage = ReasonText();
                LogReason();
                Refresh();
            }

            // the next picture, only while the panel is shown; all the slow work (finding Edge, asking the website,
            // running Edge) happens on the worker thread, never here
            if (!shotRunning && Time.unscaledTime >= nextShotAt)
            {
                nextShotAt = Time.unscaledTime + Mathf.Max(5, st.groundTrackSnapshotSeconds);
                string folder = Path.Combine(Application.temporaryCachePath, "groundtrack");
                string url = Url;
                float zoom = Mathf.Clamp(st.groundTrackZoom, 1f, 2f);
                shotRunning = true;
                worker = new Thread(() => TakeShot(folder, url, zoom)) { IsBackground = true, Name = "EOSAT1-GroundTrackShot" };
                worker.Start();
            }
        }

        static int profileRun;             // a new Edge profile folder after a run that had to be stopped

        void Fail(string key, string detail) { shotDetail = detail ?? ""; shotError = key; }

        /// <summary>Background thread: find Edge, check the website answers, then one headless Edge run that writes a PNG.</summary>
        void TakeShot(string folder, string url, float zoom)
        {
            try
            {
                string edge = FindEdge();
                if (edge == null) { Fail("track_r_noedge", ""); return; }

                // ask the website first: a clear reason when there is no internet or the site is down
                string site = CheckSite(url);
                if (site != null) return;

                Directory.CreateDirectory(folder);
                string png = Path.Combine(folder, "track.png");
                // its own profile: never the user's browser. A new folder after a stopped run (a stuck Edge can keep the old one locked).
                string profile = Path.Combine(folder, "edge-profile" + (profileRun == 0 ? "" : "-" + profileRun));
                if (File.Exists(png)) File.Delete(png);
                var psi = new ProcessStartInfo
                {
                    FileName = edge,
                    // zoom: the page is laid out in a smaller window and drawn at 'zoom' times the resolution, so the
                    // picture stays about 1280 x 720 but its text and map come out 'zoom' times bigger
                    Arguments = "--headless=new --disable-gpu --hide-scrollbars --no-first-run --no-default-browser-check"
                        + " --force-device-scale-factor=" + zoom.ToString("0.##", CultureInfo.InvariantCulture)
                        + " --user-data-dir=\"" + profile + "\" --window-size=" + Mathf.RoundToInt(ShotW / zoom) + "," + Mathf.RoundToInt(ShotH / zoom)
                        + " --virtual-time-budget=10000 --screenshot=\"" + png + "\" \"" + url + "\"",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };
                using (Process pr = Process.Start(psi))
                {
                    if (pr == null) { Fail("track_r_noedge", ""); return; }
                    pr.StandardOutput.ReadToEndAsync();
                    pr.StandardError.ReadToEndAsync();
                    if (!pr.WaitForExit(ShotTimeoutMs))
                    {
                        KillTree(pr);
                        profileRun++;
                        Fail("track_r_timeout", (ShotTimeoutMs / 1000).ToString(CultureInfo.InvariantCulture));
                        return;
                    }
                }
                if (!File.Exists(png)) { Fail("track_r_nopic", ""); return; }
                shotError = null;
                shotDetail = null;
                shotReadyPath = png;
            }
            catch (Exception e) { Fail("track_r_other", e.Message); }
            finally { shotRunning = false; }
        }

        /// <summary>Null when the page answers; otherwise records the reason and returns it.</summary>
        string CheckSite(string url)
        {
            try
            {
                var req = (System.Net.HttpWebRequest)System.Net.WebRequest.Create(url);
                req.Method = "GET";
                req.Timeout = 10000;
                req.ReadWriteTimeout = 10000;
                req.AllowAutoRedirect = true;
                req.UserAgent = "EOSAT1-VR";
                using (var resp = (System.Net.HttpWebResponse)req.GetResponse()) { }
                return null;
            }
            catch (System.Net.WebException e)
            {
                var resp = e.Response as System.Net.HttpWebResponse;
                if (resp != null)
                {
                    int code = (int)resp.StatusCode;
                    resp.Close();
                    Fail("track_r_http", code.ToString(CultureInfo.InvariantCulture));
                }
                else Fail("track_r_offline", "");
                return shotError;
            }
            catch (Exception e)
            {
                Fail("track_r_other", e.Message);
                return shotError;
            }
        }

        /// <summary>Stops Edge and every process it started (a headless Edge runs several).</summary>
        static void KillTree(Process pr)
        {
            try
            {
                var tk = new ProcessStartInfo("taskkill", "/PID " + pr.Id + " /T /F") { UseShellExecute = false, CreateNoWindow = true };
                using (Process k = Process.Start(tk)) { if (k != null) k.WaitForExit(5000); }
            }
            catch { }
            try { if (!pr.HasExited) pr.Kill(); } catch { }
        }

        static string edgePath;
        static bool edgeSearched;

        /// <summary>
        /// Where msedge.exe is on this PC (worker thread; the answer is kept): the path Windows itself registers
        /// (App Paths, machine and user), the usual install folders, then PATH. Works on any Windows PC.
        /// </summary>
        static string FindEdge()
        {
            if (edgeSearched && (edgePath == null || File.Exists(edgePath))) return edgePath;
            edgeSearched = true;
            edgePath = null;
            foreach (string key in new[]
            {
                @"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\msedge.exe",
                @"HKCU\SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\msedge.exe",
                @"HKLM\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\App Paths\msedge.exe"
            })
            {
                string p = RegistryDefault(key);
                if (p != null && File.Exists(p)) return edgePath = p;
            }
            foreach (string r in new[]
            {
                Environment.GetEnvironmentVariable("ProgramFiles(x86)"),
                Environment.GetEnvironmentVariable("ProgramFiles"),
                Environment.GetEnvironmentVariable("ProgramW6432"),
                Environment.GetEnvironmentVariable("LOCALAPPDATA")
            })
            {
                if (string.IsNullOrEmpty(r)) continue;
                string p = Path.Combine(r, "Microsoft", "Edge", "Application", "msedge.exe");
                if (File.Exists(p)) return edgePath = p;
            }
            foreach (string dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';'))
            {
                try
                {
                    if (dir.Trim().Length == 0) continue;
                    string p = Path.Combine(dir.Trim().Trim('"'), "msedge.exe");
                    if (File.Exists(p)) return edgePath = p;
                }
                catch { }
            }
            return null;
        }

        /// <summary>The default value of a registry key, read with reg.exe (no extra assemblies needed). Null if missing.</summary>
        static string RegistryDefault(string key)
        {
            try
            {
                var psi = new ProcessStartInfo("reg", "query \"" + key + "\" /ve")
                { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
                using (Process pr = Process.Start(psi))
                {
                    if (pr == null) return null;
                    string output = pr.StandardOutput.ReadToEnd();
                    pr.WaitForExit(5000);
                    foreach (string line in output.Split('\n'))
                    {
                        int i = line.IndexOf("REG_SZ", StringComparison.Ordinal);
                        if (i < 0) i = line.IndexOf("REG_EXPAND_SZ", StringComparison.Ordinal);
                        if (i < 0) continue;
                        string v = line.Substring(line.IndexOf("_SZ", i, StringComparison.Ordinal) + 3).Trim().Trim('"');
                        return Environment.ExpandEnvironmentVariables(v);
                    }
                }
            }
            catch { }
            return null;
        }
    }
}
