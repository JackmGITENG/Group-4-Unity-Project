using UnityEngine;

namespace EOSAT1
{
    /// <summary>
    /// The four viewpoints of the test plan (Test 6) and of the client's request ("those four views are the
    /// minimum"). The spacecraft is always at the origin and always looked at.
    ///
    ///   1  Earth behind     camera on the far side of the spacecraft from the Earth: the Earth is the backdrop
    ///                       and a spinning spacecraft is seen against a steady Earth. (fixed to the world)
    ///   2  Opposite         camera on the Earth side, looking up through the spacecraft towards the zenith,
    ///                       the opposite direction to view 1. (fixed to the world)
    ///   3  Spacecraft-fixed camera fixed in the spacecraft's own axes, looking along the camera direction:
    ///                       the spacecraft stays still in view and the world rotates around it.
    ///   4  Free orbit       drag with the mouse to go round the spacecraft, scroll wheel to zoom.
    ///   5  Towards the Sun  camera on the side away from the Sun, looking past the spacecraft towards the Sun
    ///                       (extra view: shows where the Sun is, also through the see-through Earth in eclipse).
    ///
    /// If a camera ends up inside the Earth sphere the Earth is hidden for that frame (cut away), so it can
    /// never hide the spacecraft. Keys 1-4 or the on-screen buttons change the view (one input).
    /// </summary>
    public class CameraRig : MonoBehaviour
    {
        public Camera cam;
        public Transform earth;
        public float distance = 1.8f;      // metres from the spacecraft (1 unit = 1 m at modelScale 1); keep well under the altitude

        public static readonly string[] ViewNames =
        {
            "1  Earth behind",
            "2  Opposite (zenith)",
            "3  Spacecraft-fixed",
            "4  Free orbit (drag)",
            "5  Towards the Sun"
        };

        public int CurrentIndex { get; private set; }

        const float DefaultYaw = 35f;
        const float DefaultPitch = 20f;
        float yaw = DefaultYaw;
        float pitch = DefaultPitch;

        Renderer earthRenderer;
        bool inited;
        VizController viz;
        bool vizSearched;

        void Start() { EnsureInit(); }

        void EnsureInit()
        {
            if (inited) return;
            if (cam == null) cam = Camera.main;
            if (earth != null) earthRenderer = earth.GetComponent<Renderer>();
            inited = true;
        }

        public void SetView(int index)
        {
            CurrentIndex = Mathf.Clamp(index, 0, ViewNames.Length - 1);
        }

        /// <summary>Puts the free-orbit camera back at its starting angle.</summary>
        public void ResetFreeOrbit()
        {
            yaw = DefaultYaw;
            pitch = DefaultPitch;
        }

        /// <summary>Call once per rendered frame with the interpolated pose (Unity axes).</summary>
        public void Apply(ScenePose p)
        {
            EnsureInit();
            if (cam == null) return;

            Vector3 down = (-p.PosKm).normalized;     // towards the Earth's centre
            Vector3 pos;
            Vector3 up;

            switch (CurrentIndex)
            {
                case 0:   // Earth behind
                {
                    Vector3 side = Perp(down);
                    pos = -down * distance + side * (0.3f * distance);
                    up = SafeUp(-pos);
                    break;
                }
                case 1:   // opposite: from the Earth side, looking up through the spacecraft
                {
                    Vector3 side = Perp(down);
                    pos = down * distance + side * (0.3f * distance);
                    up = SafeUp(-pos);
                    break;
                }
                case 2:   // spacecraft-fixed: zenith side, looking along the camera direction (+Y local)
                {
                    pos = p.Rot * (new Vector3(0.35f, -1f, 0.35f).normalized * distance);
                    up = p.Rot * Vector3.right;
                    break;
                }
                case 4:   // towards the Sun: spacecraft in the middle, Sun about 17 deg off-centre so the body does not hide it
                {
                    Vector3 sun = p.SunDir.sqrMagnitude > 1e-6f ? p.SunDir.normalized : Vector3.forward;
                    Vector3 side = Perp(sun);
                    pos = -sun * distance + side * (0.3f * distance);
                    up = SafeUp(-pos);
                    break;
                }
                default:  // free orbit
                {
                    pos = Quaternion.Euler(pitch, yaw, 0f) * (Vector3.back * distance);
                    up = Vector3.up;
                    break;
                }
            }

            cam.transform.position = pos;
            cam.transform.LookAt(Vector3.zero, up);

            // never let the Earth hide the spacecraft: cut it away when the camera is inside it
            if (earth != null && earthRenderer != null)
            {
                float radius = earth.lossyScale.x * 0.5f;
                bool inside = (pos - earth.position).magnitude < radius;
                earthRenderer.enabled = !inside;
            }
        }

        static Vector3 Perp(Vector3 v)
        {
            Vector3 r = Vector3.Cross(v, Vector3.up);
            if (r.sqrMagnitude < 0.01f) r = Vector3.Cross(v, Vector3.right);
            return r.normalized;
        }

        static Vector3 SafeUp(Vector3 forward)
        {
            return Mathf.Abs(Vector3.Dot(forward.normalized, Vector3.up)) > 0.95f ? Vector3.forward : Vector3.up;
        }

        void OnGUI()
        {
            if (!vizSearched)
            {
                viz = FindAnyObjectByType<VizController>();   // once, not on every GUI event
                vizSearched = true;
            }

            if (viz != null && viz.hideInterfaceFor2D)
                return;

            Event e = Event.current;
            if (e != null)
            {
                if (e.type == EventType.KeyDown)
                {
                    switch (e.keyCode)
                    {
                        case KeyCode.Alpha1: SetView(0); break;
                        case KeyCode.Alpha2: SetView(1); break;
                        case KeyCode.Alpha3: SetView(2); break;
                        case KeyCode.Alpha4: SetView(3); break;
                        case KeyCode.Alpha5: SetView(4); break;
                    }
                }
                else if (CurrentIndex == 3 && e.type == EventType.MouseDrag && e.button == 0)
                {
                    yaw += e.delta.x * 0.4f;
                    pitch = Mathf.Clamp(pitch + e.delta.y * 0.4f, -85f, 85f);
                }
                else if (CurrentIndex == 3 && e.type == EventType.ScrollWheel)
                {
                    distance = Mathf.Clamp(distance + e.delta.y * 0.1f, 0.8f, 6f);
                }
            }

            const float w = 230f, h = 30f, gap = 4f;
            float x = 10f;
            float y = Screen.height - 10f - (h + gap) * ViewNames.Length;
            Color saved = GUI.backgroundColor;
            for (int i = 0; i < ViewNames.Length; i++)
            {
                GUI.backgroundColor = i == CurrentIndex ? Color.cyan : Color.white;
                if (GUI.Button(new Rect(x, y + (h + gap) * i, w, h), ViewNames[i]))
                    SetView(i);
            }
            GUI.backgroundColor = saved;
        }
    }
}
