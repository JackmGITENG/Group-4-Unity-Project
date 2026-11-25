using UnityEngine;

namespace EOSAT1
{
    /// <summary>
    /// The look of the VR panels in one place (24 Nov 2026), so each part can be tweaked or switched off on its own.
    ///
    /// Edit it in the Project window: Assets/Resources/EOSAT1 VR Look (select it, change values in the Inspector).
    /// Every switch put back to off gives the look from before this change:
    ///   glass off          -> solid panels          rounded corners off -> square corners
    ///   outline off        -> no edge line          single accent off   -> the earlier teal / green highlights
    ///   short wording off  -> the earlier, longer texts
    ///   side angle 45, side distance 1.15 -> the earlier positions of the side panels
    /// The side panels' angle and distance update live while playing; the rest applies the next time Play is pressed.
    /// Changes made to this asset during Play are kept (it is an asset, not a scene object).
    /// </summary>
    [CreateAssetMenu(menuName = "EOSAT1/VR Look", fileName = "EOSAT1 VR Look")]
    public class VrLook : ScriptableObject
    {
        [Header("Panels")]
        [Tooltip("Slightly see-through panel backgrounds. Off = solid.")]
        public bool glass = true;
        [Tooltip("How solid the glass is (1 = solid). Lower is more see-through but harder to read against the Earth.")]
        [Range(0.5f, 1f)] public float panelOpacity = 0.86f;
        [Tooltip("Rounded corners on panels and buttons. Off = square.")]
        public bool roundedCorners = true;
        [Tooltip("Corner radius of the panels, in panel pixels (buttons use about two thirds of it).")]
        [Range(4f, 40f)] public float cornerRadius = 18f;
        [Tooltip("A thin line round each panel, in the accent colour.")]
        public bool outline = true;
        [Tooltip("How strong the outline is (0 = invisible, 1 = full accent colour).")]
        [Range(0f, 1f)] public float outlineStrength = 0.35f;

        [Header("Colour")]
        [Tooltip("One accent colour for everything that is selected, switched on or pointed at. Off = the earlier teal buttons and green 'on' strips.")]
        public bool singleAccent = true;
        [Tooltip("The accent colour. Keep it bright: the active button colour is made from it, darkened.")]
        public Color accent = new Color(0.25f, 0.85f, 0.95f, 1f);

        [Header("Words")]
        [Tooltip("Shorter labels on the panels (same meaning, fewer words). The menu tabs are never changed. Off = the earlier texts.")]
        public bool shortWording = true;

        [Header("Layout (updates live)")]
        [Tooltip("How far round to each side the status panel (left) and the mission data column (right) sit, in degrees from straight ahead. Lower = closer together, like a triple-monitor desk. Earlier layout: 45.")]
        [Range(25f, 60f)] public float sideAngleDeg = 48f;
        [Tooltip("Distance of the side panels from the eyes, before Panel Distance (Vr Interface) is applied, in metres. Earlier layout: 1.15.")]
        [Range(0.9f, 1.5f)] public float sideDistance = 1.15f;

        [Header("Mission data column (updates live)")]
        [Tooltip("Size of the spin-rate plot. Earlier layout: 0.85.")]
        [Range(0.6f, 1.6f)] public float plotScale = 1.1f;
        [Tooltip("Size of the ground-track panel. Earlier layout: 0.85 (and the panel itself was narrower).")]
        [Range(0.6f, 1.6f)] public float groundTrackScale = 0.9f;
        [Tooltip("Height of the middle of the spin-rate plot, metres above (+) or below (-) the eyes, before Panel Distance. Earlier: 0.13.")]
        [Range(-0.4f, 0.6f)] public float plotHeight = 0.27f;
        [Tooltip("Height of the middle of the ground-track panel. Earlier: -0.29.")]
        [Range(-0.8f, 0.4f)] public float groundTrackHeight = -0.27f;

        static VrLook current;

        /// <summary>The look in use: the asset in a Resources folder, or the defaults above if it is missing.</summary>
        public static VrLook Current
        {
            get
            {
                if (current == null)
                {
                    current = Resources.Load<VrLook>("EOSAT1 VR Look");
                    if (current == null) current = CreateInstance<VrLook>();
                }
                return current;
            }
        }
    }
}
