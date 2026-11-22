using System.Globalization;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.XR;

namespace EOSAT1
{
    /// <summary>
    /// Quality presets for an unknown, possibly weaker demo laptop (Design Day task D).
    ///
    ///   High    as built: render scale 1.0, shadows to 50 m, post-processing on, headset eye textures at 100 %
    ///   Medium  render scale 0.85, shadows to 25 m, eye textures at 90 %
    ///   Low     render scale 0.70, no shadows, no post-processing, eye textures at 75 %
    ///
    /// The preset comes from eosat1_settings.json ("quality": "high" | "medium" | "low", or -quality on the command
    /// line) and can be changed on the VR menu (Info page). With "autoQuality": true (default) the app steps down one
    /// preset at a time (High -> Medium -> Low) when the average frame time stays over the 72 fps budget (13.9 ms)
    /// for 15 s in a row, never back up on its own. Not while the frame-rate test runs (it must measure the preset it
    /// started with), nor while the window or headset is not focused (the runtime throttles the app then).
    ///
    /// The render-pipeline asset is copied at run time and the copy is changed, so the project's asset on disk is
    /// never modified (also not in the Editor).
    /// </summary>
    public class QualityManager : MonoBehaviour
    {
        public enum Preset { High = 0, Medium = 1, Low = 2 }

        public static QualityManager Instance { get; private set; }

        public Preset Current { get; private set; }
        public bool Auto { get; private set; }
        /// <summary>Why the preset is what it is ("settings", "menu", "auto: 16.8 ms average").</summary>
        public string Reason { get; private set; }

        const float BudgetSeconds = 1f / 72f;
        const float WindowSeconds = 5f;
        const int WindowsOverToDrop = 3;
        const float StartGraceSeconds = 10f;

        UniversalRenderPipelineAsset runtimeAsset;
        RenderPipelineAsset originalAsset;
        float windowSum;
        int windowFrames;
        float windowStart;
        int windowsOver;
        float startedAt;

        public static string Name(Preset p) { return p == Preset.High ? "high" : p == Preset.Medium ? "medium" : "low"; }

        public static Preset Parse(string s)
        {
            switch ((s ?? "").Trim().ToLowerInvariant())
            {
                case "low": return Preset.Low;
                case "medium": return Preset.Medium;
                default: return Preset.High;
            }
        }

        void Awake()
        {
            Instance = this;
            AppSettings st = AppSettings.Current;
            Auto = st.autoQuality;
            startedAt = Time.unscaledTime;
            Apply(Parse(st.quality), "settings");
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
            // put the project's own asset back (matters in the Editor: Play mode ends, the asset stays untouched)
            if (runtimeAsset != null)
            {
                QualitySettings.renderPipeline = originalAsset;
                Destroy(runtimeAsset);
            }
        }

        /// <summary>Menu button: High -> Medium -> Low -> High. Saved for next time.</summary>
        public void Cycle()
        {
            Preset next = (Preset)(((int)Current + 1) % 3);
            Apply(next, "menu");
            AppSettings.Current.quality = Name(next);
            AppSettings.Current.Save();
        }

        public void SetAuto(bool on)
        {
            Auto = on;
            AppSettings.Current.autoQuality = on;
            AppSettings.Current.Save();
            windowsOver = 0;
        }

        public void Apply(Preset p, string why)
        {
            Current = p;
            Reason = why;
            if (runtimeAsset == null)
            {
                var asset = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
                if (asset != null)
                {
                    originalAsset = QualitySettings.renderPipeline;
                    runtimeAsset = Instantiate(asset);
                    runtimeAsset.name = asset.name + " (runtime copy)";
                    QualitySettings.renderPipeline = runtimeAsset;
                }
            }
            if (runtimeAsset != null)
            {
                runtimeAsset.renderScale = p == Preset.High ? 1f : p == Preset.Medium ? 0.85f : 0.7f;
                runtimeAsset.shadowDistance = p == Preset.High ? 50f : p == Preset.Medium ? 25f : 0f;
            }
            if (XRSettings.enabled)
                XRSettings.eyeTextureResolutionScale = p == Preset.High ? 1f : p == Preset.Medium ? 0.9f : 0.75f;
            foreach (Camera c in Camera.allCameras)
            {
                var data = c.GetComponent<UniversalAdditionalCameraData>();
                if (data != null) data.renderPostProcessing = p != Preset.Low;
            }
            windowsOver = 0;
            VizController viz = FindAnyObjectByType<VizController>();
            string line = "quality preset " + Name(p) + " (" + why + ")" + (Auto ? ", auto-drop on" : ", auto-drop off");
            if (viz != null) viz.LogNote(line); else Debug.Log("EOSAT1 " + line);
        }

        void Update()
        {
            float dt = Time.unscaledDeltaTime;
            if (!Auto || Current == Preset.Low || Time.unscaledTime - startedAt < StartGraceSeconds) return;
            PerfRecorder perf = PerfRecorder.Active;
            bool unfocused = !Application.isFocused || (SessionStateFeature.Current != 0 && SessionStateFeature.Current != 5);
            if ((perf != null && perf.Running) || unfocused || dt > 0.5f)
            {
                // not a fair measurement: start the window again
                windowSum = 0f; windowFrames = 0; windowStart = Time.unscaledTime; windowsOver = 0;
                return;
            }
            windowSum += dt;
            windowFrames++;
            if (Time.unscaledTime - windowStart < WindowSeconds) return;
            float avg = windowFrames > 0 ? windowSum / windowFrames : 0f;
            windowSum = 0f; windowFrames = 0; windowStart = Time.unscaledTime;
            windowsOver = avg > BudgetSeconds * 1.1f ? windowsOver + 1 : 0;
            if (windowsOver >= WindowsOverToDrop)
                Apply(Current + 1, "auto: frames took " + (avg * 1000f).ToString("0.0", CultureInfo.InvariantCulture) + " ms on average for 15 s");
        }
    }
}
