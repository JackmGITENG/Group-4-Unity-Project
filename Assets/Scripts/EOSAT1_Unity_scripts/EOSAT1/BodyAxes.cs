using UnityEngine;
using UnityEngine.Rendering;

namespace EOSAT1
{
    /// <summary>
    /// Thin lines through the centre of the spacecraft along its three BODY axes (ICD definition), so the attitude
    /// from the data can be read at a glance. Each line goes through the centre and out the same distance both ways.
    ///
    ///   red   = body X  along-track (direction of travel in normal pointing)
    ///   green = body Y  cross-track, the solar wing axis
    ///   blue  = body Z  camera boresight, points at the Earth in normal (nadir) pointing
    ///
    /// The colours follow the BODY axis names (x red, y green, z blue). Because AxisConverter swaps Y and Z between
    /// the simulator and Unity, body Y is Unity's local Z and body Z is Unity's local Y on the Spacecraft object, so
    /// these colours will not match Unity's own move-tool arrows for Y and Z. That is expected.
    ///
    /// The lines copy the Spacecraft object's position and rotation every frame instead of being its children, so the
    /// LP tests that measure the spacecraft's size (Test 6) never count them.
    /// Press X in Play mode to show or hide them. Delete the object (or untick this component) to remove them.
    /// </summary>
    public class BodyAxes : MonoBehaviour
    {
        public VizController viz;
        [Tooltip("How far each line reaches from the centre, in real metres (0.5 = 50 cm each way).")]
        public float halfLengthMeters = 0.5f;
        [Tooltip("Line thickness in real metres (0.004 = 4 mm).")]
        public float widthMeters = 0.004f;
        public bool visible = true;

        // kept just below the Sun glow's bloom threshold (0.9) so the lines do not glow
        static readonly Color XColor = new Color(0.85f, 0.20f, 0.20f);
        static readonly Color YColor = new Color(0.20f, 0.80f, 0.30f);
        static readonly Color ZColor = new Color(0.25f, 0.45f, 0.85f);

        Transform root;

        void Start()
        {
            if (viz == null) viz = FindAnyObjectByType<VizController>();
            if (viz == null || viz.spacecraft == null)
            {
                Debug.LogWarning("BodyAxes: needs the VizController with its Spacecraft slot.");
                enabled = false;
                return;
            }
            root = new GameObject("BodyAxesLines").transform;
            float scale = Mathf.Max(viz.modelScale, 0.0001f);   // the model is shown modelScale times real size
            MakeLine("Body X (along-track)", Vector3.right, XColor, scale);
            MakeLine("Body Y (wing axis)", Vector3.forward, YColor, scale);    // body Y = Unity local Z
            MakeLine("Body Z (camera, nadir)", Vector3.up, ZColor, scale);     // body Z = Unity local Y
        }

        void MakeLine(string name, Vector3 localAxis, Color color, float scale)
        {
            var go = new GameObject(name);
            go.transform.SetParent(root, false);
            var lr = go.AddComponent<LineRenderer>();
            lr.useWorldSpace = false;
            lr.positionCount = 2;
            lr.SetPosition(0, -localAxis * halfLengthMeters * scale);
            lr.SetPosition(1, localAxis * halfLengthMeters * scale);
            lr.widthMultiplier = widthMeters * scale;
            lr.alignment = LineAlignment.View;
            lr.numCapVertices = 2;
            lr.shadowCastingMode = ShadowCastingMode.Off;
            lr.receiveShadows = false;

            Shader sh = Shader.Find("Universal Render Pipeline/Unlit");
            if (sh == null) sh = Shader.Find("Unlit/Color");
            var m = new Material(sh);
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", color);
            if (m.HasProperty("_Color")) m.SetColor("_Color", color);
            lr.sharedMaterial = m;
            lr.startColor = lr.endColor = color;
        }

        void LateUpdate()   // after VizController has rotated the spacecraft this frame
        {
            if (root == null) return;
            root.gameObject.SetActive(visible);
            root.SetPositionAndRotation(viz.spacecraft.position, viz.spacecraft.rotation);
        }

        void OnGUI()
        {
            Event e = Event.current;
            if (e != null && e.type == EventType.KeyDown && e.keyCode == KeyCode.X)
            {
                visible = !visible;
                e.Use();
            }
        }

        void OnDestroy()
        {
            if (root != null) Destroy(root.gameObject);
        }
    }
}
