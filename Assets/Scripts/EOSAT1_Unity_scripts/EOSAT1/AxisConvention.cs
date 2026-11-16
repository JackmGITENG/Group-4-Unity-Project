using UnityEngine;

namespace EOSAT1
{
    /// <summary>
    /// THE ONE PLACE that says how the spacecraft's axes are NAMED on screen (open question Q1).
    ///
    /// This is a display convention only. The incoming data is always read exactly as the ICD defines it
    /// (FrameParser + AxisConverter); nothing here changes how the quaternion or the vectors are interpreted.
    /// A convention is a list of three arrows, each one a fixed direction in the ICD's body axes with a name.
    ///
    ///   ICD body axes (smo-vr/1 section 6):  +X along-track (flight), +Y wing / solar-array-drive axis,
    ///                                        +Z nadir (imager, faces the Earth)
    ///
    ///   Client, 10 Nov 2026:  "Y axis is up, X along the line of flight, Z completes it."
    ///        shown X = ICD +X  (flight)
    ///        shown Y = ICD -Z  (up = away from the Earth, the side opposite the camera)
    ///        shown Z = ICD +Y  (completes the right-handed set: X x Y = Z; it is the wing axis)
    ///
    /// The team's decision is to show the client's 10 Nov convention. To show the ICD's own names instead,
    /// change 'Display' below (or call AxisConvention.Use at run time). Nothing else needs to change.
    /// </summary>
    public static class AxisConvention
    {
        public enum Kind { ClientNov10, Icd }

        public struct Arrow
        {
            public string Label;          // letter shown at the tip
            public string Meaning;        // short description (shown in the help page)
            public Vector3 IcdBodyDir;    // unit direction in ICD body axes
            public Color Color;
        }

        /// <summary>Which convention is shown.</summary>
        public static Kind Display = Kind.ClientNov10;

        // kept just below the Sun glow's bloom threshold (0.9) so the lines do not glow
        static readonly Color Red = new Color(0.85f, 0.20f, 0.20f);
        static readonly Color Green = new Color(0.20f, 0.80f, 0.30f);
        static readonly Color Blue = new Color(0.30f, 0.50f, 0.88f);

        static readonly Arrow[] ClientNov10Arrows =
        {
            new Arrow { Label = "X", Meaning = "line of flight", IcdBodyDir = new Vector3(1f, 0f, 0f), Color = Red },
            new Arrow { Label = "Y", Meaning = "up (away from Earth)", IcdBodyDir = new Vector3(0f, 0f, -1f), Color = Green },
            new Arrow { Label = "Z", Meaning = "completes the set (wing axis)", IcdBodyDir = new Vector3(0f, 1f, 0f), Color = Blue }
        };

        static readonly Arrow[] IcdArrows =
        {
            new Arrow { Label = "X", Meaning = "along-track (flight)", IcdBodyDir = new Vector3(1f, 0f, 0f), Color = Red },
            new Arrow { Label = "Y", Meaning = "wing axis", IcdBodyDir = new Vector3(0f, 1f, 0f), Color = Green },
            new Arrow { Label = "Z", Meaning = "nadir (camera)", IcdBodyDir = new Vector3(0f, 0f, 1f), Color = Blue }
        };

        public static Arrow[] BodyArrows { get { return Display == Kind.Icd ? IcdArrows : ClientNov10Arrows; } }

        public static string Name { get { return Display == Kind.Icd ? "ICD smo-vr/1" : "client, 10 Nov 2026"; } }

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

#if UNITY_EDITOR
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetForPlayMode() { Changed = null; }
#endif
    }
}
