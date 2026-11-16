using System;
using UnityEngine;

namespace EOSAT1
{
    /// <summary>What the scene needs, already in UNITY axes. Positions are kilometres.</summary>
    public struct ScenePose
    {
        public Vector3 PosKm;          // spacecraft position from Earth centre
        public Quaternion Rot;         // spacecraft attitude
        public Vector3 SunDir;         // unit vector towards the Sun
        public float WingPyFraction;   // 0..1
        public float WingMyFraction;   // 0..1
        public float SadaAngleDeg;
    }

    /// <summary>
    /// Main-thread only. Frames arrive about once per second; the display runs at 72+ Hz.
    /// Strategy: each new frame starts a blend from "what is on screen right now" to the new
    /// frame over one frame interval. The display therefore runs about one frame behind the data,
    /// never overshoots (no extrapolation), and always shows values that were really received.
    ///
    /// Snap (jump, no blend) when: first frame, simulator time went backwards, the time step is
    /// huge, or time acceleration is above 10 (ICD section 3).
    /// Frames with the same sim_time as the previous one (keepalives, duplicates) are ignored here.
    /// </summary>
    public class FrameBuffer
    {
        const double SnapIfSimStepOverSeconds = 30.0;
        const double SnapIfSpeedOver = 10.0;
        // A blend may last up to 6 s so that data arriving every 5 s (the course sample file played in real time)
        // is still shown as smooth motion. For the real 1-frame-per-second feed the blend lasts about 1 s.
        const double MaxSegmentSeconds = 6.0;

        public StateFrame Latest { get; private set; }
        public long SnapCount { get; private set; }
        public long DuplicateCount { get; private set; }

        ScenePose from, to;
        double segStart;
        double segDuration = 1.0;
        double lastArrival;

        /// <summary>Forget everything (used when the data source is changed or a replay jumps).</summary>
        public void Reset()
        {
            Latest = null;
            SnapCount = 0;
            DuplicateCount = 0;
            segDuration = 1.0;
        }

        public void Push(StateFrame f)
        {
            Push(f, f.ReceivedAtRealtime);
        }

        /// <summary>Push a frame as if it arrived at the given time (used when a recording is played back
        /// from memory: its frames keep their original arrival times).</summary>
        public void Push(StateFrame f, double arrivalTime)
        {
            if (Latest != null && f.SimTimeUtc == Latest.SimTimeUtc)
            {
                DuplicateCount++;
                return;
            }

            ScenePose target = ToPose(f);
            double t = arrivalTime;

            bool snap = Latest == null
                || f.SimTimeUtc < Latest.SimTimeUtc
                || (f.SimTimeUtc - Latest.SimTimeUtc).TotalSeconds > SnapIfSimStepOverSeconds
                || f.Speed > SnapIfSpeedOver;

            if (snap)
            {
                from = target;
                to = target;
                segDuration = 1.0;
                SnapCount++;
            }
            else
            {
                from = Evaluate(t);
                double interval = t - lastArrival;
                if (interval > 0)
                    segDuration = Math.Min(MaxSegmentSeconds, Math.Max(0.1, 0.5 * segDuration + 0.5 * interval));
                to = target;
            }

            segStart = t;
            lastArrival = t;
            Latest = f;
        }

        public bool Sample(double now, out ScenePose pose)
        {
            if (Latest == null)
            {
                pose = default(ScenePose);
                return false;
            }
            pose = Evaluate(now);
            return true;
        }

        ScenePose Evaluate(double now)
        {
            float k = segDuration > 0
                ? (float)Math.Min(1.0, Math.Max(0.0, (now - segStart) / segDuration))
                : 1f;

            ScenePose p;
            p.PosKm = Vector3.Lerp(from.PosKm, to.PosKm, k);
            p.Rot = Quaternion.Slerp(from.Rot, to.Rot, k);
            Vector3 sun = Vector3.Lerp(from.SunDir, to.SunDir, k);
            p.SunDir = sun.sqrMagnitude > 1e-6f ? sun.normalized : to.SunDir;
            p.WingPyFraction = Mathf.Lerp(from.WingPyFraction, to.WingPyFraction, k);
            p.WingMyFraction = Mathf.Lerp(from.WingMyFraction, to.WingMyFraction, k);
            p.SadaAngleDeg = Mathf.Lerp(from.SadaAngleDeg, to.SadaAngleDeg, k);
            return p;
        }

        /// <summary>Converts one frame to Unity axes (also used by the LP tests).</summary>
        public static ScenePose ToPose(StateFrame f)
        {
            ScenePose p;
            p.PosKm = AxisConverter.Vec(f.PosEciKm);
            p.Rot = AxisConverter.Quat(f.QBodyToEci);
            p.SunDir = AxisConverter.Vec(f.SunDirEci).normalized;
            p.WingPyFraction = f.WingPy.Fraction;
            p.WingMyFraction = f.WingMy.Fraction;
            p.SadaAngleDeg = f.SadaAngleDeg;
            return p;
        }
    }
}
