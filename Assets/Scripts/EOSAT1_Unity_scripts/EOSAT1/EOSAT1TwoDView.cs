using UnityEngine;

namespace EOSAT1
{
    /// <summary>
    /// Anna-Maria Jebran's 2D view (EARTH ORBIT: the Earth, an orbit ellipse, EOSAT-1's marker and the MET / AOCS /
    /// eclipse / wings / antenna lines).
    ///
    /// Design Day (22 Nov 2026): the view used to be a full-screen OnGUI overlay. The HUD text behind it bled through,
    /// and it could not be seen in the headset. Its picture and status lines now live in OrbitMapPanel, a world-space
    /// panel in the right-hand "mission data" column (with the spin-rate plot and the ground track), in the headset and
    /// on the desktop. This component keeps the desktop button, now "Mission data (2D view)", which opens and closes
    /// that column. Her angular-rate graph is covered by the spin-rate plot next to it (per axis, from the data's rate
    /// field). The serialized fields are kept so the scene still loads them.
    /// </summary>
    public class EOSAT1TwoDView : MonoBehaviour
    {
        [Header("Optional 2D Images (kept for the scene; the world-space panel draws its own)")]
        [SerializeField] private Sprite earthGlobeSprite;
        [SerializeField] private Sprite spacecraftSprite;

        [Header("Angular Rate Graph (now the spin-rate plot panel)")]
#pragma warning disable 0414   // kept so the scene still loads the value
        [SerializeField] private float graphWindowSeconds = 120f;
#pragma warning restore 0414

        private VizController viz;
        private VrInterface ui;

        private void Awake()
        {
            viz = FindAnyObjectByType<VizController>();
        }

        private void OnGUI()
        {
            if (viz == null) viz = FindAnyObjectByType<VizController>();
            if (ui == null) ui = FindAnyObjectByType<VrInterface>();
            if (viz == null || ui == null || !ui.Built || XrSession.DesktopOverlayHidden || XrSession.HeadsetLike)
                return;
            if (VrInterface.CoversDesktopOverlay) return;     // the start page / tutorial / a question is open

            // under the Info button and the "Current View" box (same place as before)
            int fs = VizController.OverlayFontSize;
            var style = new GUIStyle(GUI.skin.button) { fontSize = fs };
            float w = Mathf.Max(200f, fs * 14f), h = fs * 2f;
            bool open = ui.ShowMissionData;
            if (GuiSound.Button(new Rect(10f, VizController.OverlaySecondRowY + 30f + 4f * fs, w, h),
                    Loc.T(open ? "mission_data_close" : "mission_data_btn"), style))
                ui.SetShowMissionData(!open);
        }
    }
}
