using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace EOSAT1
{
    /// <summary>
    /// Physically unrealistic values (Design Day, optional task I). The parser already rejects broken frames (bad JSON,
    /// missing fields, NaN, non-unit quaternion, zero vectors); this looks at frames that are well-formed but cannot be
    /// right for EOSAT-1 in low Earth orbit. The frame is still drawn (the data may be a test), but the status panel
    /// shows an amber "Unusual data" line and the event log records it, so nobody trusts a wrong number silently.
    ///
    ///   altitude          150 - 2000 km (from orbit.alt_km, or |pos| - 6371 km)
    ///   latitude          |lat| <= 90 deg;  longitude |lon| <= 180 deg
    ///   speed             7.0 - 8.0 km/s (|orbit.vel_eci_km_s|; about 7.6 km/s at 500 km)
    ///   position jump     the new position more than 20 km from where the previous frame's velocity puts it
    ///                     (frames up to 10 s apart in simulator time; without a velocity: faster than 8.5 km/s)
    ///   body rate         |rate| <= 30 deg/s (a tumbling cubesat after separation is a few deg/s)
    ///   power             generated 0 - 200 W, used 0 - 200 W, battery 0 - 100 %
    ///   deploy fraction   a wing fraction outside 0 - 1 (the display clamps it; now it also says so)
    ///   eclipse flag      sun.in_eclipse disagrees with the Earth's shadow (cylinder model, 150 km margin at the edge)
    /// Every limit is a public constant, so the LP test (Test 20) and this summary cannot drift apart.
    /// </summary>
    public static class Plausibility
    {
        public const double EarthRadiusKm = 6371.0;
        public const double MinAltKm = 150, MaxAltKm = 2000;
        public const double MinSpeedKmS = 7.0, MaxSpeedKmS = 8.0;
        public const double MaxJumpKm = 20, MaxFrameGapS = 10, MaxSpeedNoVelKmS = 8.5;
        public const double MaxRateDegS = 30;
        public const double MaxPowerW = 200;
        public const double ShadowMarginKm = 150;

        /// <summary>Kinds of problem (stable names, used by the test and the log).</summary>
        public const string Altitude = "altitude", Latitude = "latitude", Longitude = "longitude", Speed = "speed",
            Jump = "jump", Rate = "rate", Power = "power", Battery = "battery", Fraction = "fraction", Eclipse = "eclipse";

        public struct Issue
        {
            public string Kind;
            public string Text;     // in the current language, for the status panel
            public override string ToString() { return Kind + ": " + Text; }
        }

        /// <summary>All problems with 'f'; 'prev' (may be null) is the frame shown before it, for the jump check.</summary>
        public static List<Issue> Check(StateFrame f, StateFrame prev)
        {
            var list = new List<Issue>();
            if (f == null) return list;
            CultureInfo inv = CultureInfo.InvariantCulture;
            double r = f.PosEciKm.magnitude;
            double alt = f.HasGeo ? f.AltKm : r - EarthRadiusKm;
            if (alt < MinAltKm || alt > MaxAltKm) Add(list, Altitude, Loc.T("pl_alt", alt.ToString("0", inv), MinAltKm, MaxAltKm));
            if (f.HasGeo && System.Math.Abs(f.LatDeg) > 90) Add(list, Latitude, Loc.T("pl_lat", f.LatDeg.ToString("0.0", inv)));
            if (f.HasGeo && System.Math.Abs(f.LonDeg) > 180) Add(list, Longitude, Loc.T("pl_lon", f.LonDeg.ToString("0.0", inv)));

            if (f.HasVel)
            {
                double v = f.VelEciKmS.magnitude;
                if (v < MinSpeedKmS || v > MaxSpeedKmS) Add(list, Speed, Loc.T("pl_speed", v.ToString("0.00", inv), MinSpeedKmS, MaxSpeedKmS));
            }

            if (prev != null)
            {
                double dt = (f.SimTimeUtc - prev.SimTimeUtc).TotalSeconds;
                if (dt > 0 && dt <= MaxFrameGapS)
                {
                    if (prev.HasVel)
                    {
                        Vector3 predicted = prev.PosEciKm + prev.VelEciKmS * (float)dt;
                        double off = (f.PosEciKm - predicted).magnitude;
                        if (off > MaxJumpKm) Add(list, Jump, Loc.T("pl_jump", off.ToString("0", inv), dt.ToString("0.#", inv)));
                    }
                    else
                    {
                        double v = (f.PosEciKm - prev.PosEciKm).magnitude / dt;
                        if (v > MaxSpeedNoVelKmS) Add(list, Jump, Loc.T("pl_jump", ((f.PosEciKm - prev.PosEciKm).magnitude).ToString("0", inv), dt.ToString("0.#", inv)));
                    }
                }
            }

            if (f.HasRate && f.RateBodyDegS.magnitude > MaxRateDegS)
                Add(list, Rate, Loc.T("pl_rate", f.RateBodyDegS.magnitude.ToString("0.0", inv), MaxRateDegS));

            PowerData p = f.Power;
            if (p != null)
            {
                if (p.GeneratedW < 0 || p.GeneratedW > MaxPowerW || p.ConsumedW < 0 || p.ConsumedW > MaxPowerW)
                    Add(list, Power, Loc.T("pl_power", p.GeneratedW.ToString("0.0", inv), p.ConsumedW.ToString("0.0", inv), MaxPowerW));
                if (p.HasBattery && (p.BatterySocPct < 0 || p.BatterySocPct > 100))
                    Add(list, Battery, Loc.T("pl_battery", p.BatterySocPct.ToString("0", inv)));
            }

            foreach (var w in new[] { (f.WingPy, AxisConvention.WingLabel(true)), (f.WingMy, AxisConvention.WingLabel(false)) })
                if (w.Item1.HasRawFraction && (w.Item1.RawFraction < 0f || w.Item1.RawFraction > 1f))
                    Add(list, Fraction, Loc.T("pl_fraction", w.Item2, (w.Item1.RawFraction * 100f).ToString("0", inv)));

            // Earth's shadow as a cylinder behind the Earth (the penumbra at 500 km is far narrower than the margin)
            Vector3 sun = f.SunDirEci;
            if (sun.sqrMagnitude > 0.5f)
            {
                double along = Vector3.Dot(f.PosEciKm, sun);
                double perp = (f.PosEciKm - sun * (float)along).magnitude;
                bool clearlyShadow = along < 0 && perp < EarthRadiusKm - ShadowMarginKm;
                bool clearlySun = along > 0 || perp > EarthRadiusKm + ShadowMarginKm;
                if ((f.InEclipse && clearlySun) || (!f.InEclipse && clearlyShadow))
                    Add(list, Eclipse, Loc.T(f.InEclipse ? "pl_ecl_sun" : "pl_ecl_shadow"));
            }
            return list;
        }

        static void Add(List<Issue> l, string kind, string text) { l.Add(new Issue { Kind = kind, Text = text }); }

        /// <summary>True if the list has a problem of this kind.</summary>
        public static bool Has(List<Issue> l, string kind)
        {
            foreach (Issue i in l) if (i.Kind == kind) return true;
            return false;
        }
    }
}
