using UnityEngine;

namespace EOSAT1
{
    /// <summary>
    /// Which spacecraft body frame an INCOMING stream uses, and the conversion into the ICD smo-vr/1 body axes that the
    /// rest of the app is built on (AxisConverter, the model, the tests).
    ///
    ///   Nadir  = smo-vr/1 (ICD issue 2, section 6): +X along-track, +Y wing, +Z nadir (imager). The default, and what
    ///            vr_stub.py, the sample files and wss://ops.c2o.live/vr send today.
    ///   Zenith = the simulator's own body frame (client, 18 Nov 2026; ICD section 6, ruling Q4): +Z zenith, +Y = +orbit
    ///            normal, X along-track. Prof. Newland will also publish a stream in this frame.
    ///
    /// The two differ by a 180 deg turn about X:  v_vr = diag(1, -1, -1) v_sim  (ICD section 6). So, for a zenith stream:
    ///   body vectors and body rates   (x, y, z)     -> (x, -y, -z)
    ///   q_body_to_eci [x, y, z, w]    q_vr = q_sim (x) (1, 0, 0, 0)   = [w, z, -y, -x]
    /// Vectors in ECI (position, Sun) are not body-frame quantities and do not change.
    ///
    /// Since 29 Nov 2026 the LIVE stream is always read as Nadir (ICD issue 2, section 6: the simulator's bridge converts
    /// from its internal +Z zenith before sending; a zenith stream would be smo-vr/2, which does not exist, and its hello
    /// is refused by FrameParser). There is no setting or menu switch any more. The conversion code below is kept (LP Test
    /// 19 uses it). The on-screen axis NAMES (client's +Z zenith, AxisConvention) are display only and separate.
    /// </summary>
    public static class BodyFrame
    {
        public enum Kind { Nadir, Zenith }

        /// <summary>Parse a settings value ("nadir" / "zenith"). Anything else is Nadir.</summary>
        public static Kind FromSetting(string s)
        {
            return s != null && s.Trim().ToLowerInvariant() == "zenith" ? Kind.Zenith : Kind.Nadir;
        }

        public static string ToSetting(Kind k) { return k == Kind.Zenith ? "zenith" : "nadir"; }

        /// <summary>A body vector or body rate from a zenith stream, in smo-vr/1 body axes.</summary>
        public static Vector3 ZenithVecToIcd(Vector3 v) { return new Vector3(v.x, -v.y, -v.z); }

        /// <summary>q_body_to_eci from a zenith stream, as the smo-vr/1 q_body_to_eci of the same attitude.</summary>
        public static Quaternion ZenithQuatToIcd(Quaternion q)
        {
            // Hamilton product q (x) i, with q = w + xi + yj + zk:  = -x + w i + z j - y k
            return new Quaternion(q.w, q.z, -q.y, -q.x);
        }

        /// <summary>The inverse (smo-vr/1 -> zenith), used by the tests to build a zenith stream from the sample file.</summary>
        public static Quaternion IcdQuatToZenith(Quaternion q)
        {
            // q (x) i^-1 = q (x) (-i): the same rotation as q (x) i up to sign, so the same formula with the sign flipped
            return new Quaternion(-q.w, -q.z, q.y, q.x);
        }

        /// <summary>
        /// Bring a frame parsed from a zenith stream into smo-vr/1 body axes. Called once, by FrameParser, before the frame
        /// is queued; nothing after the parser ever sees zenith values.
        /// </summary>
        public static void ConvertZenithFrame(StateFrame f, bool swapSideNames)
        {
            f.QBodyToEci = ZenithQuatToIcd(f.QBodyToEci);
            if (f.HasRate) f.RateBodyDegS = ZenithVecToIcd(f.RateBodyDegS);
            if (!swapSideNames) return;

            // the stream names the wings by the spacecraft's own sides: its +Y wing is smo-vr/1 wing_my
            DeployInfo t = f.WingPy;
            f.WingPy = f.WingMy;
            f.WingMy = t;
            if (f.Power != null && f.Power.HasWings)
            {
                float w = f.Power.WingPyW; f.Power.WingPyW = f.Power.WingMyW; f.Power.WingMyW = w;
                float a = f.Power.WingPyA; f.Power.WingPyA = f.Power.WingMyA; f.Power.WingMyA = a;
            }
        }
    }
}
