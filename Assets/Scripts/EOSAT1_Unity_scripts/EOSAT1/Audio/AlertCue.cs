namespace EOSAT1
{
    /// <summary>
    /// When to play the bad-data chime (27 Nov 2026). Pure logic, no sound, so LP Test 23 can check it exactly.
    ///
    ///   - the chime plays once when the data CHANGES from good to bad, never every frame and never on a loop
    ///     (it does not repeat while the data stays bad: decided with Jack, 27 Nov 2026);
    ///   - at most one chime every MinIntervalSeconds, so a flickering feed cannot spam it;
    ///   - the softer "back to normal" note plays when the data is good again, only after a chime was really played
    ///     for that bad spell and the spell lasted RecoverAfterSeconds or more;
    ///   - quiet while the tutorial runs, and for GraceSeconds after the data source changes (a new source always
    ///     starts with "waiting for data"); the state is still followed meanwhile, so nothing fires late.
    /// </summary>
    public class AlertCue
    {
        public enum Cue { None, Bad, Recovered }

        public float MinIntervalSeconds = 20f;
        public float RecoverAfterSeconds = 3f;
        public float GraceSeconds = 3f;

        public int BadCount { get; private set; }
        public int RecoveredCount { get; private set; }
        /// <summary>Changes into bad that were not sounded (rate limit, grace, tutorial).</summary>
        public int HeldBack { get; private set; }
        public bool IsBad { get { return bad; } }

        bool bad;
        bool chimedThisSpell;
        float badSince;
        float lastChime = float.NegativeInfinity;
        float quietUntil = float.NegativeInfinity;

        /// <summary>The data source changed: start quiet for a moment.</summary>
        public void SourceChanged(float now) { quietUntil = now + GraceSeconds; }

        /// <summary>Call every frame (or whenever the state may have changed).</summary>
        public Cue Update(float now, bool isBad, bool quiet)
        {
            if (isBad == bad) return Cue.None;
            bad = isBad;
            bool silent = quiet || now < quietUntil;
            if (isBad)
            {
                badSince = now;
                chimedThisSpell = false;
                if (silent || now - lastChime < MinIntervalSeconds) { HeldBack++; return Cue.None; }
                lastChime = now;
                chimedThisSpell = true;
                BadCount++;
                return Cue.Bad;
            }
            bool sound = chimedThisSpell && !silent && now - badSince >= RecoverAfterSeconds;
            chimedThisSpell = false;
            if (!sound) return Cue.None;
            RecoveredCount++;
            return Cue.Recovered;
        }
    }
}
