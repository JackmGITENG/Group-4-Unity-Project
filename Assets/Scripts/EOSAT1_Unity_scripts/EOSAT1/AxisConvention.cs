using UnityEngine;

namespace EOSAT1
{
    /// <summary>
    /// THE ONE PLACE that says how the spacecraft's axes are NAMED on screen.
    ///
    /// This is a display convention only. The incoming data is always brought into the ICD smo-vr/1 body axes first
    /// (FrameParser + BodyFrame), then into Unity (AxisConverter); nothing here changes how the quaternion or the
    /// vectors are interpreted. A convention is a list of three arrows, each one a fixed direction in the ICD's body
    /// axes with a name.
    ///
    ///   ICD body axes (smo-vr/1 section 6):  +X along-track (flight), +Y wing / cross-track, +Z nadir (imager)
    ///
    ///   Client, 18 Nov 2026 (Prof. Newland): "+Z is away from the payload camera, towards the face with the deployed
    ///   panels, 'zenith' direction ... the axis along which the panels are deployed is the +/-Y axis ... the X then
    ///   completes the list." This is the simulator's own body frame (ICD section 6, ruling Q4: +Z zenith, +Y = +orbit
    ///   normal), which the VR bridge turns into smo-vr/1 with v_vr = diag(1, -1, -1) v_sim (180 deg about X). So:
    ///        shown X = ICD +X  (line of flight)
    ///        shown Y = ICD -Y  (solar-panel deployment axis)
    ///        shown Z = ICD -Z  (zenith: away from the camera, towards the deployed panels)
    ///   It is right-handed: (-Y) x (-Z) = +X. In nadir pointing the slow spin is about Y, as the client says.
    ///
    /// The client's frame is the default. The ICD's own names stay one press away (Info page) for checking against the
    /// ICD, vr_stub.py and vr_test.py, which all use the smo-vr/1 names.
    /// </summary>
    public static class AxisConvention
    {
        public enum Kind { Client, Icd }

        public struct Arrow
        {
            public string Label;          // letter shown at the tip
            public string Meaning;        // short description (shown in the help page)
            public Vector3 IcdBodyDir;    // unit direction in ICD body axes
            public Color Color;
        }

        /// <summary>Which convention is shown.</summary>
        public static Kind Display = Kind.Client;

        // kept just below the Sun glow's bloom threshold (0.9) so the lines do not glow
        static readonly Color Red = new Color(0.85f, 0.20f, 0.20f);
        static readonly Color Green = new Color(0.20f, 0.80f, 0.30f);
        static readonly Color Blue = new Color(0.30f, 0.50f, 0.88f);

        static readonly Arrow[] ClientArrows =
        {
            new Arrow { Label = "X", Meaning = "line of flight", IcdBodyDir = new Vector3(1f, 0f, 0f), Color = Red },
            new Arrow { Label = "Y", Meaning = "solar-panel axis", IcdBodyDir = new Vector3(0f, -1f, 0f), Color = Green },
            new Arrow { Label = "Z", Meaning = "zenith (away from the camera)", IcdBodyDir = new Vector3(0f, 0f, -1f), Color = Blue }
        };

        static readonly Arrow[] IcdArrows =
        {
            new Arrow { Label = "X", Meaning = "along-track (flight)", IcdBodyDir = new Vector3(1f, 0f, 0f), Color = Red },
            new Arrow { Label = "Y", Meaning = "wing axis", IcdBodyDir = new Vector3(0f, 1f, 0f), Color = Green },
            new Arrow { Label = "Z", Meaning = "nadir (camera)", IcdBodyDir = new Vector3(0f, 0f, 1f), Color = Blue }
        };

        public static Arrow[] BodyArrows { get { return Display == Kind.Icd ? IcdArrows : ClientArrows; } }

        public static string Name { get { return Display == Kind.Icd ? "ICD smo-vr/1 (+Z nadir)" : "client, 18 Nov 2026 (+Z zenith)"; } }

        /// <summary>Raised when the convention is changed at run time, so the drawn axes can relabel themselves.</summary>
        public static event System.Action Changed;

        public static void Use(Kind kind)
        {
            if (Display == kind) return;
            Display = kind;
            if (Changed != null) Changed();
        }

        /// <summary>
        /// The same direction in the Spacecraft object's local Unity axes. This is AxisConverter's vector rule
        /// (x, y, z) -> (x, z, y), the only ICD-to-Unity conversion there is.
        /// </summary>
        public static Vector3 UnityLocal(Vector3 icdBodyDir) { return AxisConverter.Vec(icdBodyDir); }

        /// <summary>
        /// A body angular rate (ICD body X, Y, Z components, deg/s) expressed about the SHOWN axes, so a rate
        /// plot can use the same letters as the arrows on the spacecraft.
        /// </summary>
        public static Vector3 RateAboutShownAxes(Vector3 rateIcdBody)
        {
            Arrow[] a = BodyArrows;
            return new Vector3(Vector3.Dot(rateIcdBody, a[0].IcdBodyDir), Vector3.Dot(rateIcdBody, a[1].IcdBodyDir), Vector3.Dot(rateIcdBody, a[2].IcdBodyDir));
        }

        /// <summary>
        /// The side a wing is on, in the SHOWN axes: "+Y" or "-Y". wing_py (the ICD name, also the request name
        /// deploy_wing_py) is the wing on ICD +Y; in the client's frame that is the -Y side.
        /// </summary>
        public static string WingSide(bool icdPlusY)
        {
            float s = Vector3.Dot(icdPlusY ? Vector3.up : Vector3.down, BodyArrows[1].IcdBodyDir);   // here (0,1,0) means ICD +Y
            return s >= 0f ? "+Y" : "-Y";
        }

        /// <summary>
        /// The wing's side as shown, followed by its ICD side when the two differ, e.g. "-Y (ICD +Y)", so the label can
        /// still be matched with vr_stub.py, vr_test.py and the ICD, which use the smo-vr/1 names.
        /// </summary>
        public static string WingLabel(bool icdPlusY)
        {
            string shown = WingSide(icdPlusY);
            string icd = icdPlusY ? "+Y" : "-Y";
            return shown == icd ? shown : shown + " (ICD " + icd + ")";
        }

#if UNITY_EDITOR
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetForPlayMode() { Changed = null; }
#endif
    }
}
