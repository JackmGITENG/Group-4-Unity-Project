using UnityEngine;

namespace EOSAT1
{
    /// <summary>
    /// The ONLY place raw simulator axes are converted to Unity axes.
    /// Source of the rules: VR_INTERFACE_ICD (smo-vr/1) section 6.
    ///
    ///   Simulator: right-handed, ECI, Z through the North Pole.
    ///   Unity:     left-handed, Y up.
    ///   Vector     (x, y, z)    ->  (x, z, y)
    ///   Quaternion (x, y, z, w) ->  (-x, -z, -y, w)      (w stays last)
    ///
    /// IMPORTANT (model axes): because of the swap, the spacecraft MODEL must be
    /// built so that   body +X -> Unity local +X
    ///                 body +Y -> Unity local +Z   (solar wing axis)
    ///                 body +Z -> Unity local +Y   (camera face, points at Earth)
    /// i.e. the camera face is the model's local UP (+Y) axis, not +Z.
    ///
    /// "body" here is always the ICD smo-vr/1 body frame (+Z nadir). A stream in the client's +Z zenith frame is turned
    /// into it first, in the parser (BodyFrame); the on-screen axis NAMES are AxisConvention's business. Neither changes
    /// this conversion or the model's axes.
    /// </summary>
    public static class AxisConverter
    {
        public static Vector3 Vec(Vector3 eci)
        {
            return new Vector3(eci.x, eci.z, eci.y);
        }

        public static Quaternion Quat(Quaternion qEci)
        {
            return new Quaternion(-qEci.x, -qEci.z, -qEci.y, qEci.w);
        }
    }
}
