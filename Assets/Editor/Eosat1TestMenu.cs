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
