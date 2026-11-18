using UnityEditor;
using UnityEngine;

namespace EOSAT1.EditorTools
{
    /// <summary>
    /// Runs the LP tests from the Editor menu (EOSAT1 > Tests) while in Play mode and writes the report to the
    /// Console (and so to the Editor log). Same tests as the on-screen "LP tests" panel; nothing extra is tested here.
    /// </summary>
    public static class Eosat1TestMenu
    {
        static LpTestRunner Runner()
        {
            if (!EditorApplication.isPlaying) { Debug.LogWarning("EOSAT1 tests: enter Play mode first."); return null; }
            LpTestRunner r = Object.FindAnyObjectByType<LpTestRunner>();
            if (r == null) Debug.LogWarning("EOSAT1 tests: no LpTestRunner in the open scene.");
            return r;
        }

        [MenuItem("EOSAT1/Tests/Run all offline LP tests")]
        static void RunAll()
        {
            LpTestRunner r = Runner();
            if (r == null) return;
            r.RunAllOffline();
            Debug.Log("EOSAT1 LP REPORT\n" + r.Report);
        }

        [MenuItem("EOSAT1/Tests/Performance run - 1 minute")]
        static void Perf1() { StartPerf(60f); }

        [MenuItem("EOSAT1/Tests/Performance run - 10 minutes (DC26)")]
        static void Perf10() { StartPerf(600f); }

        static void StartPerf(float seconds)
        {
            if (!EditorApplication.isPlaying) { Debug.LogWarning("EOSAT1 tests: enter Play mode first."); return; }
            PerfRecorder p = Object.FindAnyObjectByType<PerfRecorder>();
            if (p == null) { Debug.LogWarning("EOSAT1 tests: no PerfRecorder in the open scene."); return; }
            p.StartRun(seconds);
        }

        [MenuItem("EOSAT1/Tests/Run the new-feature tests 11-19 (about 2 minutes)")]
        static void RunNew()
        {
            LpTestRunner r = Runner();
            if (r != null) r.RunExtended();   // the report is written to the Console when it finishes
        }

        [MenuItem("EOSAT1/Tests/Test 8 - cut the feed")]
        static void CutFeed() { LpTestRunner r = Runner(); if (r != null) r.PauseReplay(); }

        [MenuItem("EOSAT1/Tests/Test 8 - restore the feed")]
        static void RestoreFeed() { LpTestRunner r = Runner(); if (r != null) r.ResumeReplay(); }

        [MenuItem("EOSAT1/Tests/Test 8 - show trials")]
        static void ShowTrials()
        {
            LpTestRunner r = Runner();
            if (r == null) return;
            r.ShowTrials();
            Debug.Log("EOSAT1 LP REPORT\n" + r.Report);
        }
    }
}
