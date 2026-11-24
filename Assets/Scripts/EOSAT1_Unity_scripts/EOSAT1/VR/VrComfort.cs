using UnityEngine;
using UnityEngine.Rendering;

namespace EOSAT1
{
    /// <summary>
    /// Comfort screen for the spacecraft-fixed view (the client mentioned headaches from rotation).
    ///
    /// In that view the user is carried round with the spacecraft, so the Earth, Sun and stars sweep past.
    /// A slow sweep is fine. A fast one across the whole field of view is what causes discomfort, and it is
    /// seen mostly at the edges of vision. So when the surroundings turn faster than 'startDegPerSecond', a dark
    /// ring closes in from the edge of the view, leaving the spacecraft in the middle untouched; at
    /// 'fullDegPerSecond' only the middle of the view (about 34 degrees each way) is left open.
    /// Nothing is shown in the other views, where the user is never turned.
    /// </summary>
    public class VrComfort : MonoBehaviour
    {
        public CameraRig cameraRig;
        [Tooltip("Turning speed of the surroundings (degrees per second) at which the ring starts to appear.")]
        public float startDegPerSecond = 4f;
        [Tooltip("Turning speed at which the ring is fully closed in.")]
        public float fullDegPerSecond = 15f;

        /// <summary>0 = no ring, 1 = fully closed in (for tests).</summary>
        public float Strength { get; private set; }
        /// <summary>Smoothed turning speed of the user's frame, degrees per second.</summary>
        public float TurnRate { get; private set; }

        Renderer[] rings;
        float[] ringAlpha;
        MaterialPropertyBlock block;
        Quaternion lastRigRotation;
        bool haveLast;
        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");

        void Start()
        {
            if (cameraRig == null) cameraRig = FindAnyObjectByType<CameraRig>();
            XrSession xr = XrSession.Instance;
            if (xr == null || xr.Head == null || xr.fadeMaterial == null) { enabled = false; return; }

            var m = new Material(xr.fadeMaterial);
            if (m.HasProperty("_Cull")) m.SetFloat("_Cull", (float)CullMode.Off);   // seen from the inside
            block = new MaterialPropertyBlock();

            // three bands on a sphere round the head: soft inner edge, solid outside
            float[] from = { 34f, 40f, 47f };
            float[] to = { 40f, 47f, 120f };
            ringAlpha = new[] { 0.45f, 0.75f, 1f };
            rings = new Renderer[3];
            for (int i = 0; i < 3; i++)
            {
                var go = new GameObject("Comfort ring " + i);
                go.transform.SetParent(xr.Head, false);
                go.AddComponent<MeshFilter>().sharedMesh = Band(from[i], to[i], 0.35f);
                var mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterial = m;
                mr.shadowCastingMode = ShadowCastingMode.Off;
                mr.receiveShadows = false;
                mr.enabled = false;
                rings[i] = mr;
            }
        }

        /// <summary>A band of a sphere of the given radius, between two angles from straight ahead (+Z).</summary>
        static Mesh Band(float fromDeg, float toDeg, float radius)
        {
            const int Segments = 48;
            var verts = new Vector3[(Segments + 1) * 2];
            var tris = new int[Segments * 6];
            for (int s = 0; s <= Segments; s++)
            {
                float az = s * Mathf.PI * 2f / Segments;
                for (int k = 0; k < 2; k++)
                {
                    float a = (k == 0 ? fromDeg : toDeg) * Mathf.Deg2Rad;
                    verts[s * 2 + k] = new Vector3(Mathf.Sin(a) * Mathf.Cos(az), Mathf.Sin(a) * Mathf.Sin(az), Mathf.Cos(a)) * radius;
                }
                if (s == Segments) break;
                int v = s * 2, t = s * 6;
                tris[t] = v; tris[t + 1] = v + 1; tris[t + 2] = v + 2;
                tris[t + 3] = v + 1; tris[t + 4] = v + 3; tris[t + 5] = v + 2;
            }
            var mesh = new Mesh { name = "Comfort band" };
            mesh.vertices = verts;
            mesh.triangles = tris;
            mesh.RecalculateBounds();
            return mesh;
        }

        void LateUpdate()
        {
            XrSession xr = XrSession.Instance;
            if (rings == null || xr == null || xr.Rig == null) return;

            // how fast is the user's frame being turned (only the spacecraft-fixed view turns it at all)
            Quaternion now = xr.Rig.rotation;
            float dt = Time.unscaledDeltaTime;
            float rate = 0f;
            // the spacecraft-fixed view turns the user's frame, and so does a smooth free move
            bool bodyView = cameraRig != null && (cameraRig.CurrentIndex == CameraRig.BodyFixedView || cameraRig.SmoothOrbiting);
            if (haveLast && dt > 1e-5f && bodyView) rate = Quaternion.Angle(lastRigRotation, now) / dt;
            lastRigRotation = now;
            haveLast = true;
            if (rate > 400f) rate = 0f;                          // a jump to another viewpoint is not a turn
            TurnRate = Mathf.Lerp(TurnRate, rate, 1f - Mathf.Exp(-dt * 4f));

            float target = bodyView ? Mathf.InverseLerp(startDegPerSecond, fullDegPerSecond, TurnRate) : 0f;
            Strength = Mathf.MoveTowards(Strength, target, dt * 1.5f);   // ease in and out, never flicker

            for (int i = 0; i < rings.Length; i++)
            {
                bool on = Strength > 0.01f;
                rings[i].enabled = on;
                if (!on) continue;
                rings[i].GetPropertyBlock(block);
                block.SetColor(BaseColorId, new Color(0f, 0f, 0f, ringAlpha[i] * Strength));
                rings[i].SetPropertyBlock(block);
            }
        }
    }
}
