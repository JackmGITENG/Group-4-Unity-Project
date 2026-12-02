using System.Collections.Concurrent;
using UnityEngine.XR.OpenXR.Features;
#if UNITY_EDITOR
using UnityEditor;
using UnityEditor.XR.OpenXR.Features;
#endif

namespace EOSAT1
{
    /// <summary>
    /// Reports the OpenXR session state (IDLE, READY, SYNCHRONIZED, VISIBLE, FOCUSED, STOPPING ...) to XrSession, which
    /// writes each change to the session log and puts the view back when the headset is focused again.
    ///
    /// Why (Nov 20 headset test): the player log showed the session dropping FOCUSED -> VISIBLE -> ... -> IDLE and back
    /// several times; that is the runtime pausing the app (headset taken off / proximity sensor, the Quest dashboard,
    /// or the Link connection), and the runtime shows its own grey/white loading view and recentres while it does.
    /// No extension is needed: this only listens to the state changes every OpenXR runtime sends. Enabled by
    /// EOSAT1 > Project > Configure XR. If it is not enabled, XrSession still notices focus and headset-presence
    /// changes by polling (less detail).
    /// </summary>
#if UNITY_EDITOR
    [OpenXRFeature(
        UiName = "EOSAT1 session state log",
        Desc = "Logs OpenXR session state changes (focus lost / regained) for the EOSAT-1 VR app and re-applies the view.",
        Company = "Artemis 3 - GP4",
        Version = "1.0.0",
        BuildTargetGroups = new[] { BuildTargetGroup.Standalone, BuildTargetGroup.Android },   // Android: Quest standalone (1 Dec 2026)
        FeatureId = FeatureId
    )]
#endif
    public class SessionStateFeature : OpenXRFeature
    {
        public const string FeatureId = "com.artemis3gp4.eosat1.sessionstate";

        /// <summary>(old, new) state pairs, filled by the OpenXR callback and read on the main thread by XrSession.</summary>
        public static readonly ConcurrentQueue<(int oldState, int newState)> Changes = new ConcurrentQueue<(int, int)>();

        /// <summary>The latest state, or 0 if no change has been seen.</summary>
        public static volatile int Current;

        protected override void OnSessionStateChange(int oldState, int newState)
        {
            Current = newState;
            Changes.Enqueue((oldState, newState));
        }

        /// <summary>XrSessionState names from the OpenXR specification.</summary>
        public static string Name(int state)
        {
            switch (state)
            {
                case 1: return "IDLE";
                case 2: return "READY";
                case 3: return "SYNCHRONIZED";
                case 4: return "VISIBLE";
                case 5: return "FOCUSED";
                case 6: return "STOPPING";
                case 7: return "LOSS_PENDING";
                case 8: return "EXITING";
                default: return "UNKNOWN(" + state + ")";
            }
        }
    }
}
