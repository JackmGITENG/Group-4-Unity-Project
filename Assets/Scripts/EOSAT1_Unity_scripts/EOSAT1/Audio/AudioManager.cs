using UnityEngine;
using UnityEngine.Audio;

namespace EOSAT1
{
    /// <summary>
    /// All the app's sound in one place (27 Nov 2026). Quiet and calm: this is a mission-control tool, not a game.
    ///
    ///   Ambience  a soft, slow pad that loops without a seam, low by default          (Ambience group)
    ///   UI        a short soft tick on every panel button press; a duller one on a greyed-out button  (UI group)
    ///   Alerts    a short clashing "wrong" sound when the data goes bad (the ambience ducks under it), a soft note
    ///             when it is good again                                                                (Alerts group)
    ///
    /// The sounds are made by tools/make_sounds.py (no downloaded audio) and live in Assets/Resources/Audio, with the
    /// mixer "EOSAT1 Audio" (Master > Ambience / UI / Alerts, made by EOSAT1 > Project > Create audio mixer).
    /// Every source is 2D (not spatial), so a sound is heard the same in the headset and on the desktop.
    /// Sound on/off, ambience on/off and the volume are user preferences (Info > Sound, saved).
    ///
    /// Never in the way: PlayOneShot only (nothing waits for it), the clips are loaded once at start-up, and with no
    /// audio device (batch mode, LP tests on a server) every call simply does nothing.
    /// </summary>
    public class AudioManager : MonoBehaviour
    {
        public const string Folder = "Audio/";
        public const string MixerName = "EOSAT1 Audio";
        // group levels in dB (with the clip levels in make_sounds.py): the ambience is a clearly audible bed that still sits
        // behind the ticks and the alerts (raised from -17 dB on 29 Nov 2026), the alert is clear
        public const float AmbienceDb = -10f, UiDb = -5f, AlertsDb = -1f;
        const float Off = -80f;
        /// <summary>How far the ambience is lowered while the bad-data alert plays, so the alert always cuts through.</summary>
        public const float DuckDb = -12f;
        const float DuckAttackSeconds = 0.04f, DuckReleaseSeconds = 0.6f;

        public static AudioManager Instance { get; private set; }

        public AudioMixer Mixer { get; private set; }
        public bool HasExposedVolumes { get; private set; }
        public int GroupCount { get; private set; }
        public int ClipsLoaded { get; private set; }

        /// <summary>What was asked to play (counted even when the sound is off, for the tests).</summary>
        public int Clicks { get; private set; }
        public int DisabledClicks { get; private set; }
        public int BadCues { get; private set; }
        public int RecoveredCues { get; private set; }

        public readonly AlertCue Alerts = new AlertCue();

        AudioClip ambience, click, clickDisabled, bad, recovered;
        AudioSource ambienceSource, uiSource, alertSource;
        float ambienceFade;
        VizController viz;
        float nextVizSearch;
        bool subscribed;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            if (Instance != null) return;
            var go = new GameObject("EOSAT1 Audio");
            DontDestroyOnLoad(go);
            go.AddComponent<AudioManager>();
        }

        void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(gameObject); return; }
            Instance = this;
            Load();
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
            if (subscribed && viz != null) viz.SourceChanged -= OnSourceChanged;
        }

        void Load()
        {
            Mixer = Resources.Load<AudioMixer>(Folder + MixerName);
            AudioMixerGroup masterG = null, ambienceG = null, uiG = null, alertsG = null;
            if (Mixer != null)
            {
                AudioMixerGroup[] all = Mixer.FindMatchingGroups("");
                GroupCount = all.Length;
                foreach (AudioMixerGroup g in all)
                {
                    if (g.name == "Master") masterG = g;
                    else if (g.name == "Ambience") ambienceG = g;
                    else if (g.name == "UI") uiG = g;
                    else if (g.name == "Alerts") alertsG = g;
                }
                float v;
                HasExposedVolumes = Mixer.GetFloat("MasterVol", out v) && Mixer.GetFloat("AmbienceVol", out v)
                    && Mixer.GetFloat("UiVol", out v) && Mixer.GetFloat("AlertsVol", out v);
            }
            ambience = Clip("ambience_pad");
            click = Clip("ui_click");
            clickDisabled = Clip("ui_click_disabled");
            bad = Clip("alert_bad");
            recovered = Clip("alert_ok");

            ambienceSource = Source("Ambience", ambienceG ?? masterG, 200);
            uiSource = Source("UI", uiG ?? masterG, 64);
            alertSource = Source("Alerts", alertsG ?? masterG, 0);
            if (ambience != null)
            {
                ambienceSource.clip = ambience;
                ambienceSource.loop = true;
            }
        }

        AudioClip Clip(string name)
        {
            AudioClip c = Resources.Load<AudioClip>(Folder + name);
            if (c != null) ClipsLoaded++;
            else Debug.Log("EOSAT1 audio: " + Folder + name + " not found (run tools/make_sounds.py); that sound is off.");
            return c;
        }

        AudioSource Source(string name, AudioMixerGroup group, int priority)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            AudioSource s = go.AddComponent<AudioSource>();
            s.playOnAwake = false;
            s.spatialBlend = 0f;               // 2D: the same in the headset and on the desktop
            s.bypassReverbZones = true;
            s.dopplerLevel = 0f;
            s.priority = priority;
            s.outputAudioMixerGroup = group;
            return s;
        }

        void Start()
        {
            ApplySettings();
            if (ambience != null && AppSettings.Current.ambienceOn)
            {
                ambienceFade = 0f;               // fades in over a few seconds
                ambienceSource.Play();
            }
        }

        // ------------------------------------------------------------------ settings (Info > Sound)

        static float ToDb(float linear) { return linear <= 0.0001f ? Off : Mathf.Max(Off, 20f * Mathf.Log10(linear)); }
        static float FromDb(float db) { return db <= Off ? 0f : Mathf.Pow(10f, db / 20f); }

        /// <summary>Sound on/off, ambience on/off and the volume, from the settings.</summary>
        public void ApplySettings()
        {
            AppSettings st = AppSettings.Current;
            float master = st.soundOn ? Mathf.Clamp01(st.soundVolume) : 0f;
            bool amb = st.soundOn && st.ambienceOn;
            if (HasExposedVolumes)
            {
                Mixer.SetFloat("MasterVol", ToDb(master));
                Mixer.SetFloat("AmbienceVol", amb ? AmbienceDb : Off);
                Mixer.SetFloat("UiVol", UiDb);
                Mixer.SetFloat("AlertsVol", AlertsDb);
                uiSource.volume = 1f;
                alertSource.volume = 1f;
            }
            else
            {
                // no mixer volumes (mixer missing): the same levels set on the sources
                uiSource.volume = master * FromDb(UiDb);
                alertSource.volume = master * FromDb(AlertsDb);
            }
            if (ambience != null)
            {
                if (amb && !ambienceSource.isPlaying) { ambienceFade = 0f; ambienceSource.Play(); }
                else if (!amb && ambienceSource.isPlaying) ambienceSource.Pause();
            }
        }

        public static void SetSoundOn(bool on) { AppSettings.Current.soundOn = on; Changed(); }
        public static void SetAmbienceOn(bool on) { AppSettings.Current.ambienceOn = on; Changed(); }
        public static void SetVolume(float v) { AppSettings.Current.soundVolume = Mathf.Clamp01(Mathf.Round(v * 10f) / 10f); Changed(); }

        static void Changed()
        {
            AppSettings.Current.Save();              // user preferences: kept for next time (not during the tutorial)
            if (Instance != null) Instance.ApplySettings();
        }

        // ------------------------------------------------------------------ UI ticks

        /// <summary>A panel button was pressed (laser, stick + A, mouse, keyboard).</summary>
        public static void Click() { if (Instance != null) Instance.PlayUi(false); }

        /// <summary>A greyed-out button was pressed: a duller tick (it does nothing).</summary>
        public static void ClickDisabled() { if (Instance != null) Instance.PlayUi(true); }

        float lastUi = -1f;

        void PlayUi(bool disabled)
        {
            if (disabled) DisabledClicks++; else Clicks++;
            if (Time.unscaledTime - lastUi < 0.03f) return;        // one tick for one press, even if two handlers saw it
            lastUi = Time.unscaledTime;
            AudioClip c = disabled ? clickDisabled : click;
            if (c != null && AppSettings.Current.soundOn) uiSource.PlayOneShot(c);
        }

        // ------------------------------------------------------------------ bad-data chime

        void OnSourceChanged() { Alerts.SourceChanged(Time.unscaledTime); }

        /// <summary>Bad = the feed is stale, lost or unreadable (HealthMonitor), or a value is physically unrealistic.</summary>
        public static bool DataIsBad(VizController v)
        {
            if (v == null || v.Source == null || !v.isActiveAndEnabled) return false;
            HealthLevel l = v.Health.Level;
            if (l == HealthLevel.Stale || l == HealthLevel.BadData || l == HealthLevel.Disconnected) return true;
            return v.Unusual != null && v.Unusual.Count > 0;
        }

        float duckUntil = float.NegativeInfinity;
        float duckGain = 1f;

        /// <summary>The ambience's duck gain now (1 = not ducked), for the tests.</summary>
        public float DuckGain { get { return duckGain; } }

        void Update()
        {
            // the ambience fades in gently after start-up and after being switched back on, and ducks quickly under the
            // bad-data alert, coming back up gently after it
            if (ambienceSource != null && ambienceSource.isPlaying)
            {
                float dt = Time.unscaledDeltaTime;
                if (ambienceFade < 1f) ambienceFade = Mathf.Min(1f, ambienceFade + dt / 4f);
                float duckTarget = Time.unscaledTime < duckUntil ? FromDb(DuckDb) : 1f;
                float rate = (1f - FromDb(DuckDb)) * dt / (duckTarget < duckGain ? DuckAttackSeconds : DuckReleaseSeconds);
                duckGain = Mathf.MoveTowards(duckGain, duckTarget, rate);
                float target = HasExposedVolumes ? 1f : Mathf.Clamp01(AppSettings.Current.soundVolume) * FromDb(AmbienceDb);
                ambienceSource.volume = target * ambienceFade * duckGain;
            }

            if (viz == null && Time.unscaledTime >= nextVizSearch)
            {
                nextVizSearch = Time.unscaledTime + 1f;
                viz = FindAnyObjectByType<VizController>();
                if (viz != null) { viz.SourceChanged += OnSourceChanged; subscribed = true; Alerts.SourceChanged(Time.unscaledTime); }
            }
            if (viz == null) return;

            AlertCue.Cue cue = Alerts.Update(Time.unscaledTime, DataIsBad(viz), Tutorial.Active);
            if (cue == AlertCue.Cue.Bad) PlayAlert(bad, true);
            else if (cue == AlertCue.Cue.Recovered) PlayAlert(recovered, false);
        }

        void PlayAlert(AudioClip c, bool isBad)
        {
            if (isBad) BadCues++; else RecoveredCues++;
            if (viz != null) viz.LogNote(isBad ? "sound: bad-data chime" : "sound: data good again");
            if (c != null && AppSettings.Current.soundOn)
            {
                alertSource.PlayOneShot(c);
                if (isBad) duckUntil = Time.unscaledTime + c.length;     // the ambience steps back while it plays
            }
        }
    }
}

namespace EOSAT1
{
    /// <summary>The desktop overlay's IMGUI buttons, with the same soft tick as the panel buttons.</summary>
    public static class GuiSound
    {
        static bool Tick(bool pressed) { if (pressed) AudioManager.Click(); return pressed; }

        public static bool Button(Rect r, string text) { return Tick(GUI.Button(r, text)); }
        public static bool Button(Rect r, string text, GUIStyle style) { return Tick(GUI.Button(r, text, style)); }
        public static bool Button(Rect r, GUIContent content) { return Tick(GUI.Button(r, content)); }
        public static bool Button(Rect r, GUIContent content, GUIStyle style) { return Tick(GUI.Button(r, content, style)); }
        public static bool LayoutButton(string text, params GUILayoutOption[] options) { return Tick(GUILayout.Button(text, options)); }
        public static bool LayoutButton(string text, GUIStyle style, params GUILayoutOption[] options) { return Tick(GUILayout.Button(text, style, options)); }
    }
}
