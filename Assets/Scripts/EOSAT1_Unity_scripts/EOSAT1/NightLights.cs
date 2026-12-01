using UnityEngine;

namespace EOSAT1
{
    /// <summary>
    /// (1 Dec 2026) City lights on the dark side of the Earth. Starts by itself (no scene change): it finds the
    /// VizController's Earth, puts a copy of its mesh just above the surface with the EOSAT1/NightLights shader and
    /// NASA's Black Marble night map, and tells the shader where the Sun is on every frame put on screen. The lights
    /// fade in past the day/night line, so they follow the real terminator of the data.
    ///
    /// Needs the picture at Assets/Resources/EarthNight.jpg (NASA Black Marble 2016, public domain). Without it nothing
    /// is drawn and the Console says so once. Brightness, colour and cut-off: on the material at run time, or the
    /// defaults in the shader. NightLights.Show switches them off and on.
    /// </summary>
    public class NightLights : MonoBehaviour
    {
        public const string TextureName = "EarthNight";
        public static bool Show = true;

        // Settings (1 Dec 2026). To keep your values: add this component to the Controller object in the scene
        // (Add Component > Night Lights) and set them there; it is then used instead of the one made at start-up.
        // They can also be moved while playing and take effect at once.
        [Range(0f, 4f), Tooltip("How bright the city lights are.")]
        public float lightBrightness = 1.6f;
        [Range(0f, 1f), Tooltip("How dark the Earth's night side is: 0 = as bright as now, 1 = black (the lights stay).")]
        public float nightDarkness = 0.6f;
        [Tooltip("Colour of the city lights.")]
        public Color lightColour = new Color(1f, 0.82f, 0.55f, 1f);
        [Range(0f, 0.5f), Tooltip("Cut-off for the faint grey land in the night picture: raise it if the land glows.")]
        public float cutOff = 0.08f;

        Material mat;
        static readonly int IntensityId = Shader.PropertyToID("_Intensity");
        static readonly int DarkId = Shader.PropertyToID("_NightDarkness");
        static readonly int TintId = Shader.PropertyToID("_Tint");
        static readonly int FloorId = Shader.PropertyToID("_Floor");

        void ApplySettings()
        {
            if (mat == null) return;
            mat.SetFloat(IntensityId, lightBrightness);
            mat.SetFloat(DarkId, nightDarkness);
            mat.SetColor(TintId, lightColour);
            mat.SetFloat(FloorId, cutOff);
        }

        void OnValidate() { ApplySettings(); }
        static readonly int SunDirId = Shader.PropertyToID("_EosatSunDir");

        VizController viz;
        Renderer earthRenderer;
        MeshRenderer lights;
        bool built, gaveUp;
        float nextTry;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            if (FindAnyObjectByType<NightLights>() == null) new GameObject("EOSAT1 Night Lights").AddComponent<NightLights>();
        }

        void Update()
        {
            if (gaveUp) return;
            if (!built)
            {
                if (Time.unscaledTime < nextTry) return;
                nextTry = Time.unscaledTime + 0.5f;
                TryBuild();
                return;
            }
            // cut away with the Earth (camera inside it) and hidden with it
            bool on = Show && earthRenderer != null && earthRenderer.enabled && earthRenderer.gameObject.activeInHierarchy;
            if (lights.enabled != on) lights.enabled = on;
            ApplySettings();
        }

        void TryBuild()
        {
            if (viz == null) viz = FindAnyObjectByType<VizController>();
            if (viz == null || viz.earth == null) return;
            MeshFilter mf = viz.earth.GetComponent<MeshFilter>();
            earthRenderer = viz.earth.GetComponent<Renderer>();
            if (mf == null || mf.sharedMesh == null || earthRenderer == null) return;     // the Earth mesh is not made yet

            Texture2D tex = Resources.Load<Texture2D>(TextureName);
            Shader shader = Shader.Find("EOSAT1/NightLights");
            if (tex == null || shader == null)
            {
                Debug.Log("EOSAT1 night lights: off (" + (tex == null ? "no Assets/Resources/" + TextureName + ".jpg" : "shader EOSAT1/NightLights not found") + ").");
                gaveUp = true;
                return;
            }
            tex.wrapModeU = TextureWrapMode.Repeat;       // no seam at the date line
            tex.wrapModeV = TextureWrapMode.Clamp;

            var go = new GameObject("Night lights");
            go.layer = viz.earth.gameObject.layer;
            go.transform.SetParent(viz.earth, false);
            go.transform.localScale = Vector3.one * 1.0015f;         // about 10 km above the ground: no flicker against it
            go.AddComponent<MeshFilter>().sharedMesh = mf.sharedMesh;
            lights = go.AddComponent<MeshRenderer>();
            mat = new Material(shader) { mainTexture = tex, name = "EOSAT1 Night Lights (runtime)" };
            lights.sharedMaterial = mat;
            ApplySettings();
            lights.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            lights.receiveShadows = false;

            Shader.SetGlobalVector(SunDirId, Vector3.right);
            viz.PoseApplied += OnPose;
            built = true;
            Debug.Log("EOSAT1 night lights: on (" + tex.width + "x" + tex.height + " " + TextureName + ").");
        }

        void OnPose(StateFrame f, ScenePose p)
        {
            if (p.SunDir.sqrMagnitude > 1e-8f) Shader.SetGlobalVector(SunDirId, p.SunDir.normalized);
        }

        void OnDestroy()
        {
            if (viz != null) viz.PoseApplied -= OnPose;
        }
    }
}
