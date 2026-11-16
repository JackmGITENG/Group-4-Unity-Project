using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace EOSAT1
{
    /// <summary>
    /// The Earth-fixed axes (ECEF) drawn through the centre of the Earth and out past the surface on both sides.
    /// They turn with the Earth, using the same GMST rotation and EarthMesh axes that Test 10 checks.
    ///
    ///   red   = X  through Greenwich on the equator (lat 0, lon 0)      EarthMesh local +X
    ///   green = Y  through lat 0, lon 90 E (perpendicular to X and Z)    EarthMesh local +Z
    ///   blue  = Z  through the poles (+ = North Pole)                    EarthMesh local +Y
    ///
    /// Colours follow the Earth-axis names (x red, y green, z blue). As with the body axes, Unity's own move-tool
    /// colours for Y and Z differ because the simulator's Y and Z are swapped in Unity. That is expected.
    ///
    /// Each line is a thin strip that keeps the same thickness on screen near and far (the Earth is thousands of
    /// units away). It is opaque, so only the parts outside the Earth show (faintly through it in eclipse).
    /// Press E in Play mode to show or hide. Delete the object (or untick this component) to remove.
    /// </summary>
    public class EarthAxes : MonoBehaviour
    {
        public VizController viz;
        public CameraRig cameraRig;
        [Tooltip("How far each line reaches from the Earth's centre, in Earth radii (1.5 = half a radius past the surface).")]
        public float reachInRadii = 1.5f;
        [Tooltip("Line thickness as a viewing angle (degrees), so it looks the same near and far.")]
        public float lineWidthDeg = 0.15f;
        public bool visible = true;

        static readonly Color XColor = new Color(0.85f, 0.20f, 0.20f);   // below the Sun glow's bloom threshold
        static readonly Color YColor = new Color(0.20f, 0.80f, 0.30f);
        static readonly Color ZColor = new Color(0.25f, 0.45f, 0.85f);
        const int Pieces = 48;   // each line is split up so its on-screen width can follow the distance smoothly

        readonly Mesh[] meshes = new Mesh[3];
        readonly GameObject[] layers = new GameObject[3];
        readonly List<Vector3> verts = new List<Vector3>();
        readonly List<int> tris = new List<int>();
        readonly WorldLabel[] labels = new WorldLabel[3];
        Transform labelRoot;
        [Tooltip("Letters at the positive ends of the axes.")]
        public bool showLabels = true;

        void Start()
        {
            if (viz == null) viz = FindAnyObjectByType<VizController>();
            if (cameraRig == null) cameraRig = FindAnyObjectByType<CameraRig>();
            if (viz == null || viz.earth == null)
            {
                Debug.LogWarning("EarthAxes: needs the VizController with its Earth slot.");
                enabled = false;
                return;
            }
            layers[0] = MakeLayer("Earth X (Greenwich)", XColor, out meshes[0]);
            layers[1] = MakeLayer("Earth Y (90 E)", YColor, out meshes[1]);
            layers[2] = MakeLayer("Earth Z (poles)", ZColor, out meshes[2]);

            // letters at the positive ends (X = Greenwich, Y = 90 E, Z = North Pole), same apparent size near and far
            labelRoot = new GameObject("EarthAxesLabels").transform;
            string[] names = { "X", "Y", "Z" };
            Color[] colors = { XColor, YColor, ZColor };
            for (int i = 0; i < 3; i++)
            {
                labels[i] = SceneKit.Label(labelRoot, names[i], colors[i], 0.03f);
                labels[i].constantApparentSize = true;
            }
        }

        GameObject MakeLayer(string name, Color color, out Mesh mesh)
        {
            var go = new GameObject(name);
            mesh = new Mesh { name = name };
            mesh.MarkDynamic();
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = SceneKit.Unlit(color);
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;
            return go;
        }

        void LateUpdate()   // after VizController has placed and turned the Earth this frame
        {
            if (meshes[0] == null) return;
            for (int i = 0; i < 3; i++) layers[i].SetActive(visible);
            if (labelRoot != null) labelRoot.gameObject.SetActive(visible && showLabels);
            if (!visible) return;

            Transform e = viz.earth;
            float reach = reachInRadii * viz.EarthScaleRadiusKm * viz.kmToUnits;
            Camera cam = cameraRig != null && cameraRig.cam != null ? cameraRig.cam : Camera.main;
            Vector3 camPos = cam != null ? cam.transform.position : Vector3.zero;
            float tanHalf = Mathf.Tan(lineWidthDeg * 0.5f * Mathf.Deg2Rad);

            // EarthMesh axes: local +X = Greenwich, local +Y = North Pole, local +Z = 90 E
            Vector3[] dirs = { e.rotation * Vector3.right, e.rotation * Vector3.forward, e.rotation * Vector3.up };
            for (int i = 0; i < 3; i++)
            {
                BuildLine(meshes[i], e.position - dirs[i] * reach, e.position + dirs[i] * reach, camPos, tanHalf);
                if (labels[i] != null) labels[i].transform.position = e.position + dirs[i] * (reach * 1.03f);
            }
        }

        void BuildLine(Mesh mesh, Vector3 a, Vector3 b, Vector3 camPos, float tanHalf)
        {
            verts.Clear();
            tris.Clear();
            for (int p = 0; p < Pieces; p++)
            {
                Vector3 p0 = Vector3.Lerp(a, b, (float)p / Pieces);
                Vector3 p1 = Vector3.Lerp(a, b, (float)(p + 1) / Pieces);
                Vector3 side = Vector3.Cross(p1 - p0, camPos - (p0 + p1) * 0.5f);
                if (side.sqrMagnitude < 1e-12f) continue;
                side.Normalize();
                float w0 = Vector3.Distance(camPos, p0) * tanHalf, w1 = Vector3.Distance(camPos, p1) * tanHalf;
                int n = verts.Count;
                verts.Add(p0 + side * w0); verts.Add(p0 - side * w0); verts.Add(p1 + side * w1); verts.Add(p1 - side * w1);
                tris.Add(n); tris.Add(n + 2); tris.Add(n + 1);  tris.Add(n + 1); tris.Add(n + 2); tris.Add(n + 3);
                tris.Add(n); tris.Add(n + 1); tris.Add(n + 2);  tris.Add(n + 1); tris.Add(n + 3); tris.Add(n + 2);
            }
            mesh.Clear();
            mesh.SetVertices(verts);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();
        }

        void OnGUI()
        {
            Event ev = Event.current;
            if (ev != null && ev.type == EventType.KeyDown && ev.keyCode == KeyCode.E)
            {
                visible = !visible;
                ev.Use();
            }
        }

        void OnDestroy()
        {
            for (int i = 0; i < 3; i++)
            {
                if (layers[i] != null) Destroy(layers[i]);
                if (meshes[i] != null) Destroy(meshes[i]);
            }
            if (labelRoot != null) Destroy(labelRoot.gameObject);
        }
    }
}
