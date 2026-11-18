using UnityEngine;

namespace EOSAT1
{
    /// <summary>
    /// Shows the spacecraft model and its deployment state. Two ways to work:
    ///
    /// A) ARTICULATED (preferred, used when 'Articulated Model' is set): one model with moving parts.
    ///    - each solar wing swings about its hinge: angle = deployment fraction x Wing Deployed Angle,
    ///      using the smoothly interpolated fraction, so DEPLOYING is shown as real motion
    ///    - the antenna slides out over 'Antenna Deploy Seconds' when the data says DEPLOYED
    ///    Setup: put each wing under an empty "hinge" object placed on the hinge pin (rotation 0,0,0 when stowed),
    ///    and the antenna under an empty "slider" object. Import the model in the STOWED pose.
    ///
    /// B) FOUR VARIANTS (fallback when no articulated model is set): shows exactly one exported variant:
    ///
    ///                        antenna stowed     antenna out
    ///   wings stowed         baseModel          antennaOnly
    ///   wings out            wingsOnly          fullyDeployed
    ///
    /// Honesty rules (the brief asks the display to be "honest about what the data does and doesn't show"):
    ///  - wings: in A they move exactly as far as the data's fraction says; in B they count as "out" only when
    ///    BOTH wings report DEPLOYED (the on-screen readout shows the fraction while DEPLOYING).
    ///  - a JAMMED antenna is NOT drawn as out (it stays stowed) and a red tint blinks so the failure is obvious.
    ///
    /// All models must share the same origin and orientation (exported from the same assembly).
    /// This component sits on the "ModelRoot" object; VizController scales it and fixes the axes.
    /// </summary>
    public class SpacecraftModel : MonoBehaviour
    {
        [Header("A) Articulated model (optional; used instead of the four variants when set)")]
        public GameObject articulatedModel;     // the one imported model, child of this object
        public Transform hingePy;               // empty object on the +Y wing's hinge pin; the wing is its child
        public Transform hingeMy;               // same for the -Y wing
        public Transform antennaSlider;         // empty object; the antenna is its child
        [Tooltip("Local axis (and direction) of Hinge Py that swings the +Y wing OPEN, e.g. (1,0,0) or (-1,0,0). Find it by changing the hinge's Rotation in the Inspector.")]
        public Vector3 hingePyAxis = Vector3.right;
        [Tooltip("Same for the -Y wing. Often the opposite sign of the +Y wing.")]
        public Vector3 hingeMyAxis = Vector3.left;
        [Tooltip("Hinge angle when fully deployed. ICD smo-vr/1 issue 2, section 6b: the wings are fixed flaps hinged at the " +
                 "zenith edge of each long side (-Z in ICD axes, +Z in the client's frame); hinge angle = 90 x deploy fraction (0 = folded down the side, " +
                 "90 = level with the top deck, cells facing zenith). They never rotate after that.")]
        public float wingDeployedAngleDeg = 90f;
        [Tooltip("Direction the antenna moves OUT, in the axes shown in the slider's Position fields, e.g. (0,0,1).")]
        public Vector3 antennaOutDirection = Vector3.forward;
        [Tooltip("How far the antenna slides out, in real metres.")]
        public float antennaTravelMeters = 0.20f;
        [Tooltip("The data only says STOWED or DEPLOYED for the antenna, so the slide is animated over this time.")]
        public float antennaDeploySeconds = 3f;

        [Header("B) The four exported variants (children of this object)")]
        public GameObject baseModel;        // body only, everything stowed
        public GameObject antennaOnly;      // antenna out, wings stowed
        public GameObject wingsOnly;        // both wings out, antenna stowed
        public GameObject fullyDeployed;    // antenna and both wings out

        [Header("Optional")]
        public GameObject jamMarker;        // e.g. a small red sphere near the antenna base

        [Header("Centring")]
        [Tooltip("Shift the model once at start so the middle of the stowed spacecraft sits exactly on the Spacecraft " +
                 "object's origin: the point the data's position refers to, the point it rotates about, the point the " +
                 "cameras look at and where the orbit line passes. Untick to keep the model where the CAD export put it.")]
        public bool centreOnOrigin = true;

        public string CurrentName { get; private set; }
        public bool IsArticulated { get { return articulatedModel != null; } }
        public float WingDeployedAngle { get { return wingDeployedAngleDeg; } }
        /// <summary>Antenna extension shown right now, 0 (in) to 1 (out). Articulated mode only.</summary>
        public float AntennaShown { get { return antennaShown; } }

        GameObject current;
        MaterialPropertyBlock block;
        bool tinted;
        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");   // URP shaders
        static readonly int ColorId = Shader.PropertyToID("_Color");           // built-in shaders
        static readonly Color JamColor = new Color(1f, 0.25f, 0.25f);

        // stowed poses, remembered once
        bool stowedSaved;
        Quaternion pyStowed, myStowed;
        Vector3 antennaStowed;
        float antennaShown;
        float lastAntennaTime = -1f;

        /// <summary>True while the red jam tint is on (it blinks about twice a second).</summary>
        public bool JamTintOn { get { return tinted; } }

        /// <summary>Uses the frame's own fractions (no smoothing).</summary>
        public void Apply(StateFrame f)
        {
            Apply(f, f.WingPy.Fraction, f.WingMy.Fraction);
        }

        /// <summary>Uses the smoothly interpolated fractions from the scene pose (what the live display calls).</summary>
        public void Apply(StateFrame f, ScenePose p)
        {
            Apply(f, p.WingPyFraction, p.WingMyFraction);
        }

        void Apply(StateFrame f, float pyFraction, float myFraction)
        {
            CentreOnce();
            bool antennaOut = f.Antenna.State == DeployState.Deployed;
            bool jammed = f.Antenna.State == DeployState.Jammed;

            if (articulatedModel != null)
            {
                Show(articulatedModel);
                SaveStowedPose();
                if (hingePy != null) hingePy.localRotation = pyStowed * Quaternion.AngleAxis(Mathf.Clamp01(pyFraction) * wingDeployedAngleDeg, SafeAxis(hingePyAxis));
                if (hingeMy != null) hingeMy.localRotation = myStowed * Quaternion.AngleAxis(Mathf.Clamp01(myFraction) * wingDeployedAngleDeg, SafeAxis(hingeMyAxis));
                if (jammed) antennaShown = 0f;      // honesty rule: a jammed antenna is never drawn out, not even briefly
                MoveAntenna(antennaOut ? 1f : 0f);
            }
            else
            {
                bool wingsOut = f.WingPy.State == DeployState.Deployed
                             && f.WingMy.State == DeployState.Deployed;
                GameObject target;
                if (wingsOut) target = antennaOut ? fullyDeployed : wingsOnly;
                else target = antennaOut ? antennaOnly : baseModel;
                Show(target);
            }

            bool blink = jammed && Mathf.Repeat(Time.unscaledTime, 1f) < 0.5f;
            if (jamMarker != null) jamMarker.SetActive(blink);
            SetTint(blink);
        }

        bool centred;

        /// <summary>
        /// Moves this object (ModelRoot) so the centre of the stowed model lands on its parent's origin. Runs once,
        /// before any wing is moved, after VizController has applied the model scale.
        /// </summary>
        void CentreOnce()
        {
            if (centred) return;
            centred = true;
            if (!centreOnOrigin || transform.parent == null) return;
            GameObject src = articulatedModel != null ? articulatedModel : baseModel;
            if (src == null) return;

            bool wasActive = src.activeSelf;
            src.SetActive(true);
            Renderer[] rs = src.GetComponentsInChildren<Renderer>();
            if (rs.Length > 0)
            {
                Bounds b = rs[0].bounds;
                for (int i = 1; i < rs.Length; i++) b.Encapsulate(rs[i].bounds);
                Vector3 offset = transform.parent.InverseTransformPoint(b.center);   // centre relative to the parent's origin
                transform.localPosition -= offset;
            }
            src.SetActive(wasActive);
        }

        void SaveStowedPose()
        {
            if (stowedSaved) return;
            if (hingePy != null) pyStowed = hingePy.localRotation;
            if (hingeMy != null) myStowed = hingeMy.localRotation;
            if (antennaSlider != null) antennaStowed = antennaSlider.localPosition;
            stowedSaved = true;
        }

        void MoveAntenna(float target)
        {
            if (antennaSlider == null) return;
            // move towards the target at a steady speed (once per rendered frame, however often Apply is called)
            float now = Time.unscaledTime;
            float dt = lastAntennaTime < 0f ? 0f : Mathf.Max(0f, now - lastAntennaTime);
            lastAntennaTime = now;
            float step = antennaDeploySeconds > 0f ? dt / antennaDeploySeconds : 1f;
            antennaShown = Mathf.MoveTowards(antennaShown, target, step);

            // the travel is in real metres; convert through the parent so any import scale is handled
            Transform parent = antennaSlider.parent;
            Vector3 localDir = SafeAxis(antennaOutDirection);
            Vector3 offset = localDir * antennaTravelMeters * antennaShown;
            if (parent != null)
            {
                Vector3 worldDir = parent.TransformDirection(localDir);
                float worldLength = antennaTravelMeters * antennaShown * transform.lossyScale.x;   // ModelRoot carries modelScale
                offset = parent.InverseTransformVector(worldDir * worldLength);
            }
            antennaSlider.localPosition = antennaStowed + offset;
        }

        static Vector3 SafeAxis(Vector3 v)
        {
            return v.sqrMagnitude > 1e-6f ? v.normalized : Vector3.right;
        }

        void Show(GameObject target)
        {
            if (target == null || target == current) return;

            SetActiveIfSet(articulatedModel, target == articulatedModel);
            SetActiveIfSet(baseModel, target == baseModel);
            SetActiveIfSet(antennaOnly, target == antennaOnly);
            SetActiveIfSet(wingsOnly, target == wingsOnly);
            SetActiveIfSet(fullyDeployed, target == fullyDeployed);

            current = target;
            CurrentName = target.name;
        }

        void SetTint(bool on)
        {
            if (on == tinted) return;
            tinted = on;
            if (block == null) block = new MaterialPropertyBlock();
            foreach (Renderer r in GetComponentsInChildren<Renderer>(true))
            {
                r.GetPropertyBlock(block);
                if (on)
                {
                    block.SetColor(BaseColorId, JamColor);
                    block.SetColor(ColorId, JamColor);
                }
                else block.Clear();
                r.SetPropertyBlock(block);
            }
        }

        static void SetActiveIfSet(GameObject go, bool active)
        {
            if (go != null) go.SetActive(active);
        }
    }
}
