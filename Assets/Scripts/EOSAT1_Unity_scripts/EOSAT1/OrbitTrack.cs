using System;
using System.Collections.Generic;
using UnityEngine;

namespace EOSAT1
{
    /// <summary>One point of the orbit path, in Unity axes (km from the Earth's centre).</summary>
    public struct OrbitPoint
    {
        public Vector3 km;
        public bool eclipse;
        public double t;              // simulator time, seconds (OrbitHistory.Seconds)
        public bool breakBefore;      // true: do not join this point to the one before it (gap or jump)
    }

    /// <summary>
    /// The positions received from a live feed (TCP or cloud WebSocket), kept in simulator-time order (27 Nov 2026).
    ///
    /// Before this, the orbit path appended whatever frame was on screen each time its seq changed. That joined the
    /// history across gaps, reconnects and simulator restarts (straight lines across the scene), and while the user
    /// went back in time on the live feed it appended the old reviewed frames after the new ones, so the path folded
    /// back on itself and its dashes ran together. Now:
    ///   - every received frame is offered once, in arrival order (VizController.FrameReceived);
    ///   - a frame with the same simulator time as the newest one (keepalive, duplicate) is ignored;
    ///   - a frame slightly older than the newest (late, out of order) is ignored;
    ///   - a frame much older than the newest (the simulator restarted, time went backwards) starts a new history;
    ///   - a long time gap or a position jump faster than any orbit starts a new run: the path is not joined there.
    /// Going back in time does not change this list at all; OrbitPath just moves the past / future split.
    /// </summary>
    public class OrbitHistory
    {
        public readonly List<OrbitPoint> Points = new List<OrbitPoint>(4096);

        public double GapSeconds = 120.0;      // no frame for this long (simulator time): new run
        public double LateSeconds = 10.0;      // up to this much older than the newest: ignored
        public double KeepSeconds = 6000.0;    // about one orbit of past trail
        public int MaxPoints = 8000;
        const double MaxOrbitSpeedKmS = 12.0;                  // faster than this between two frames = a jump

        public int Ignored { get; private set; }
        public int Resets { get; private set; }
        public int Breaks { get; private set; }

        static readonly DateTime Epoch = new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        public static double Seconds(DateTime utc) { return (utc.ToUniversalTime() - Epoch).TotalSeconds; }

        public static OrbitPoint PointOf(StateFrame f)
        {
            return new OrbitPoint { km = AxisConverter.Vec(f.PosEciKm), eclipse = f.InEclipse, t = Seconds(f.SimTimeUtc) };
        }

        public void Clear() { Points.Clear(); }

        /// <summary>Offer one received frame. Returns true when it was added.</summary>
        public bool Add(StateFrame f)
        {
            if (f == null) return false;
            OrbitPoint p = PointOf(f);
            int n = Points.Count;
            if (n > 0)
            {
                OrbitPoint last = Points[n - 1];
                double dt = p.t - last.t;
                if (dt == 0.0) { Ignored++; return false; }
                if (dt < 0.0)
                {
                    if (-dt <= LateSeconds) { Ignored++; return false; }
                    Points.Clear();                 // time went back a long way: a new simulator run
                    Resets++;
                }
                else
                {
                    double gap = Math.Max(GapSeconds, 10.0 * Math.Max(1.0, f.Speed));
                    double jump = (p.km - last.km).magnitude;
                    if (dt > gap || jump > MaxOrbitSpeedKmS * dt + 50.0) { p.breakBefore = true; Breaks++; }
                }
            }
            Points.Add(p);

            // keep about one orbit
            int drop = 0;
            while (drop < Points.Count - 2 && (Points.Count - drop > MaxPoints || p.t - Points[drop].t > KeepSeconds)) drop++;
            if (drop > 0) Points.RemoveRange(0, drop);
            if (Points.Count > 0 && Points[0].breakBefore) { OrbitPoint q = Points[0]; q.breakBefore = false; Points[0] = q; }
            return true;
        }

        /// <summary>Number of separate pieces (1 + the breaks still in the list).</summary>
        public int RunCount
        {
            get
            {
                if (Points.Count == 0) return 0;
                int r = 1;
                for (int i = 1; i < Points.Count; i++) if (Points[i].breakBefore) r++;
                return r;
            }
        }

        /// <summary>Longest straight piece the path joins (km), for the tests.</summary>
        public static float LongestJoinKm(IList<OrbitPoint> pts)
        {
            float best = 0f;
            for (int i = 1; i < pts.Count; i++)
                if (!pts[i].breakBefore) best = Mathf.Max(best, (pts[i].km - pts[i - 1].km).magnitude);
            return best;
        }
    }

    /// <summary>
    /// Predicted orbit for the live feeds (27 Nov 2026): the newest position and velocity carried forward with plain
    /// two-body gravity (no drag, no J2), one orbit ahead. Good to a few km over one orbit, which is far below what can
    /// be seen at the scale of the scene. Eclipse colour from the Earth's shadow (a cylinder behind the Earth).
    /// </summary>
    public static class OrbitPredict
    {
        public const double MuKm3S2 = 398600.4418;
        public const double EarthRadiusKm = 6378.137;

        /// <summary>
        /// Fills 'output' with predicted points after 'start' (not including it), every stepSeconds, up to
        /// fractionOfOrbit of one orbital period. Returns false (and leaves 'output' empty) when the state is not a
        /// sensible closed orbit.
        /// </summary>
        public static bool Predict(Vector3 posKm, Vector3 velKmS, double t0, Vector3 sunDir, List<OrbitPoint> output,
            double stepSeconds = 20.0, double fractionOfOrbit = 0.97)
        {
            output.Clear();
            double[] s = { posKm.x, posKm.y, posKm.z, velKmS.x, velKmS.y, velKmS.z };
            double r = Math.Sqrt(s[0] * s[0] + s[1] * s[1] + s[2] * s[2]);
            double v2 = s[3] * s[3] + s[4] * s[4] + s[5] * s[5];
            if (r < EarthRadiusKm || v2 < 1.0 || v2 > 144.0) return false;
            double inv = 2.0 / r - v2 / MuKm3S2;
            if (inv <= 0.0) return false;                         // not a closed orbit
            double a = 1.0 / inv;
            double period = 2.0 * Math.PI * Math.Sqrt(a * a * a / MuKm3S2);
            if (period < 3000.0 || period > 50000.0) return false;
            double end = period * fractionOfOrbit;
            Vector3 sun = sunDir.sqrMagnitude > 1e-6f ? sunDir.normalized : Vector3.zero;

            for (double t = stepSeconds; t <= end + 1e-6; t += stepSeconds)
            {
                Rk4(s, stepSeconds);
                var p = new Vector3((float)s[0], (float)s[1], (float)s[2]);
                output.Add(new OrbitPoint { km = p, t = t0 + t, eclipse = InShadow(p, sun) });
            }
            return output.Count > 0;
        }

        /// <summary>One position carried forward by 'seconds' (for the tests).</summary>
        public static Vector3 Propagate(Vector3 posKm, Vector3 velKmS, double seconds, double stepSeconds = 10.0)
        {
            double[] s = { posKm.x, posKm.y, posKm.z, velKmS.x, velKmS.y, velKmS.z };
            int n = Math.Max(1, (int)Math.Ceiling(Math.Abs(seconds) / stepSeconds));
            double h = seconds / n;
            for (int i = 0; i < n; i++) Rk4(s, h);
            return new Vector3((float)s[0], (float)s[1], (float)s[2]);
        }

        public static bool InShadow(Vector3 p, Vector3 sunUnit)
        {
            if (sunUnit == Vector3.zero) return false;
            float along = Vector3.Dot(p, sunUnit);
            return along < 0f && (p - along * sunUnit).magnitude < EarthRadiusKm;
        }

        static readonly double[] k1 = new double[6], k2 = new double[6], k3 = new double[6], k4 = new double[6], tmp = new double[6];

        static void Rk4(double[] s, double h)
        {
            Deriv(s, k1);
            for (int i = 0; i < 6; i++) tmp[i] = s[i] + 0.5 * h * k1[i];
            Deriv(tmp, k2);
            for (int i = 0; i < 6; i++) tmp[i] = s[i] + 0.5 * h * k2[i];
            Deriv(tmp, k3);
            for (int i = 0; i < 6; i++) tmp[i] = s[i] + h * k3[i];
            Deriv(tmp, k4);
            for (int i = 0; i < 6; i++) s[i] += h / 6.0 * (k1[i] + 2.0 * k2[i] + 2.0 * k3[i] + k4[i]);
        }

        static void Deriv(double[] s, double[] d)
        {
            double r2 = s[0] * s[0] + s[1] * s[1] + s[2] * s[2];
            double r = Math.Sqrt(r2);
            double k = -MuKm3S2 / (r2 * r);
            d[0] = s[3]; d[1] = s[4]; d[2] = s[5];
            d[3] = k * s[0]; d[4] = k * s[1]; d[5] = k * s[2];
        }
    }
}
