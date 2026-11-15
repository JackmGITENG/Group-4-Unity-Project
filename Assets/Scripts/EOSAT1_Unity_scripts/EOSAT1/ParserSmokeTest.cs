using UnityEngine;

namespace EOSAT1
{
    /// <summary>
    /// Attach to any GameObject and press Play. Look in the Console:
    /// every line should say PASS. Any FAIL means a bug in FrameParser or AxisConverter.
    /// </summary>
    public class ParserSmokeTest : MonoBehaviour
    {
        // Single quotes are swapped for double quotes so the JSON is readable here.
        const string GoodState =
            "{'type':'state','schema':'smo-vr/1','seq':6,'sim_time':'2026-08-20T12:00:06.061Z'," +
            "'met_s':6.0,'speed':1.0," +
            "'orbit':{'pos_eci_km':[-4702.3,2515.9,4406.8]}," +
            "'attitude':{'q_body_to_eci':[0.123,-0.702,0.281,0.643],'aocs_mode':'OFF'}," +
            "'sun':{'dir_eci':[-0.843,0.493,0.214],'in_eclipse':false,'sun_fraction':1.0}," +
            "'earth':{'gmst_deg':156.4}," +
            "'deploy':{'wing_py':{'state':'DEPLOYED','fraction':1.0}," +
            "'wing_my':{'state':'DEPLOYING','fraction':0.43}," +
            "'antenna':{'state':'JAMMED','deployed':false}}}";

        int pass, fail;

        void Start()
        {
            if (!AppInfo.DebugFeatures) return;   // developer build only

            // ---- Parser tests -------------------------------------------
            StateFrame f;
            string err;

            var k = FrameParser.Parse(Q(GoodState), out f, out err);
            Check("good state line parses", k == ParseKind.State && f != null && f.Seq == 6);
            if (f != null)
            {
                Check("sim_time keeps UTC time and milliseconds",
                    f.SimTimeUtc.Hour == 12 && f.SimTimeUtc.Second == 6 && f.SimTimeUtc.Millisecond == 61);
                Check("wing_my is DEPLOYING at 0.43",
                    f.WingMy.State == DeployState.Deploying && Mathf.Abs(f.WingMy.Fraction - 0.43f) < 0.001f);
                Check("antenna JAMMED is read", f.Antenna.State == DeployState.Jammed);
                Check("quaternion is unit length",
                    Mathf.Abs(Mathf.Sqrt(Quaternion.Dot(f.QBodyToEci, f.QBodyToEci)) - 1f) < 0.001f);
            }

            k = FrameParser.Parse(Q("{'type':'state','seq':6,'orbit':{'pos_eci_km':[1,2"), out f, out err);
            Check("truncated line is Bad (skipped, no crash)", k == ParseKind.Bad && f == null);

            k = FrameParser.Parse(Q(GoodState.Replace("'type':'state',", "'type':'state','future_field':{'x':1},")), out f, out err);
            Check("unknown extra field is ignored", k == ParseKind.State);

            k = FrameParser.Parse(Q("{'type':'hello','schema':'smo-vr/1','source':'vr-stub'}"), out f, out err);
            Check("hello is recognised", k == ParseKind.Hello);

            k = FrameParser.Parse(Q("{'type':'hello','schema':'smo-vr/2'}"), out f, out err);
            Check("hello with wrong schema major version is rejected", k == ParseKind.Bad);

            k = FrameParser.Parse(Q("{'type':'banana','seq':1}"), out f, out err);
            Check("unknown message type is ignored", k == ParseKind.Ignored);

            k = FrameParser.Parse(Q("{'type':'state','seq':1,'sim_time':'2026-08-20T12:00:00Z'}"), out f, out err);
            Check("state with missing fields is Bad", k == ParseKind.Bad);

            k = FrameParser.Parse(Q(GoodState.Replace("[0.123,-0.702,0.281,0.643]", "[0,0,0,0]")), out f, out err);
            Check("zero quaternion is Bad", k == ParseKind.Bad);

            // ---- Axis converter test ------------------------------------
            // 90 degrees about the simulator Z axis (north pole) turns +X into +Y.
            // In Unity that must turn +X into +Z.
            var qEci = new Quaternion(0f, 0f, Mathf.Sin(Mathf.PI / 4f), Mathf.Cos(Mathf.PI / 4f));
            Vector3 rotated = AxisConverter.Quat(qEci) * Vector3.right;
            Check("axis converter: ECI 90deg about Z -> Unity X becomes Z",
                (rotated - new Vector3(0f, 0f, 1f)).magnitude < 0.001f);

            Debug.Log("EOSAT1 smoke test finished: " + pass + " passed, " + fail + " failed.");
        }

        static string Q(string s) { return s.Replace('\'', '"'); }

        void Check(string name, bool ok)
        {
            if (ok) { pass++; Debug.Log("PASS  " + name); }
            else { fail++; Debug.LogError("FAIL  " + name); }
        }
    }
}
