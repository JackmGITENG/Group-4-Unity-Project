using UnityEngine;

namespace EOSAT1
{
    /// <summary>
    /// Puts the four exported CAD variants under one parent and shows exactly one of them,
    /// chosen from the deployment data:
    ///
    ///                        antenna stowed     antenna out
    ///   wings stowed         baseModel          antennaOnly
    ///   wings out            wingsOnly          fullyDeployed
    ///
    /// Honesty rules (the brief asks the display to be "honest about what the data does and doesn't show"):
    ///  - wings count as "out" only when BOTH wings report DEPLOYED. While a wing is DEPLOYING the
    ///    stowed variant stays on screen and the on-screen readout shows the fraction.
    ///  - a JAMMED antenna is NOT drawn as out. The base/stowed look stays and an optional red
    ///    marker blinks so the failure is obvious.
    ///
    /// All four variants must share the same origin and orientation (exported from the same assembly).
    /// This component sits on the "ModelRoot" object; VizController scales it and fixes the axes.
    /// </summary>
    public class SpacecraftModel : MonoBehaviour
    {
        [Header("The four exported variants (children of this object)")]
        public GameObject baseModel;        // body only, everything stowed
        public GameObject antennaOnly;      // antenna out, wings stowed
        public GameObject wingsOnly;        // both wings out, antenna stowed
        public GameObject fullyDeployed;    // antenna and both wings out

        [Header("Optional")]
        public GameObject jamMarker;        // e.g. a small red sphere near the antenna base

        public string CurrentName { get; private set; }

        GameObject current;
        MaterialPropertyBlock block;
        bool tinted;
        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");   // URP shaders
        static readonly int ColorId = Shader.PropertyToID("_Color");           // built-in shaders
        static readonly Color JamColor = new Color(1f, 0.25f, 0.25f);

        /// <summary>True while the red jam tint is on (it blinks about twice a second).</summary>
        public bool JamTintOn { get { return tinted; } }

        public void Apply(StateFrame f)
        {
            bool wingsOut = f.WingPy.State == DeployState.Deployed
                         && f.WingMy.State == DeployState.Deployed;
            bool antennaOut = f.Antenna.State == DeployState.Deployed;
            bool jammed = f.Antenna.State == DeployState.Jammed;

            GameObject target;
            if (wingsOut) target = antennaOut ? fullyDeployed : wingsOnly;
            else target = antennaOut ? antennaOnly : baseModel;

            Show(target);

            bool blink = jammed && Mathf.Repeat(Time.unscaledTime, 1f) < 0.5f;
            if (jamMarker != null) jamMarker.SetActive(blink);
            SetTint(blink);
        }

        void Show(GameObject target)
        {
            if (target == null || target == current) return;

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
