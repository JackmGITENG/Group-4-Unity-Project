using UnityEngine;

namespace EOSAT1
{
    /// <summary>
    /// The four viewpoints of the test plan (Test 6) and of the client's request ("those four views are the
    /// minimum"). The spacecraft is always at the origin and always looked at.
    ///
    ///   1  Earth behind     camera on the far side of the spacecraft from the Earth: the Earth is the backdrop
    ///                       and a spinning spacecraft is seen against a steady Earth. (fixed to the world)
    ///   2  Towards space    camera on the Earth side, looking up through the spacecraft towards the zenith,
    ///                       the opposite direction to view 1. It FOLLOWS the spacecraft round its orbit (27 Nov 2026):
    ///                       re-aimed every frame in the orbit's own axes (zenith ahead, along-track up, offset along
    ///                       the orbit normal), so it never jumps over the poles and needs no 20-degree re-aim blink.
    ///                       In a headset the user is glided round at the orbit's rate (about 0.06 deg/s).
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

        /// <summary>Desktop only: extra camera turn after looking at the spacecraft (yaw, pitch in degrees). Set by the
        /// VR interface while the tutorial runs; zero otherwise.</summary>
        [System.NonSerialized] public Vector2 desktopAimOffsetDeg;

        public const float MinDistance = 0.8f, MaxDistance = 6f;
        /// <summary>Index of the spacecraft-fixed view and of the free view.</summary>
        public const int BodyFixedView = 2, FreeView = 3;
        /// <summary>Index of the "Towards space" view (follows the orbit).</summary>
        public const int TowardsSpaceView = 1;

        // the orbit's plane, from the positions seen (the pose carries no velocity): normal = r(before) x r(now)
        Vector3 orbitNormal, normalFrom;
        bool hasNormal;

        void TrackOrbitNormal(Vector3 posKm)
        {
            if (normalFrom.sqrMagnitude < 1f) { normalFrom = posKm; return; }
            if ((posKm - normalFrom).sqrMagnitude < 1f) return;           // wait for at least 1 km of motion
            Vector3 n = Vector3.Cross(normalFrom, posKm);
            if (n.sqrMagnitude > 1e-6f * normalFrom.sqrMagnitude * posKm.sqrMagnitude)
            {
                n.Normalize();
                // time going back (a restart, a review) gives the reversed motion of the same orbit: keep the sign
                if (hasNormal && Vector3.Dot(n, orbitNormal) < 0f) n = -n;
                orbitNormal = n;
                hasNormal = true;
            }
            normalFrom = posKm;
        }

        /// <summary>The orbit normal now (unit), or false before two positions have been seen.</summary>
        public bool OrbitNormal(out Vector3 n) { n = orbitNormal; return hasNormal; }

        const float DefaultYaw = 35f;
        const float DefaultPitch = 20f;
        float yaw = DefaultYaw;       // free view: where the viewer is on the sphere around the spacecraft
        float pitch = DefaultPitch;
        float bodyYaw, bodyPitch;     // spacecraft-fixed view: the same, in the spacecraft's own axes

        Renderer earthRenderer;
        bool inited;
        VizController viz;
        bool vizSearched;

        void Start() { EnsureInit(); }

        void EnsureInit()
        {
            if (inited) return;
            startView = CurrentIndex;          // what "Reset view" goes back to: the view and distance at start-up
            startDistance = distance;
            if (cam == null) cam = Camera.main;
            if (earth != null) earthRenderer = earth.GetComponent<Renderer>();
            inited = true;
        }

        public void SetView(int index)
        {
            CurrentIndex = Mathf.Clamp(index, 0, ViewNames.Length - 1);
        }

        int startView;
        float startDistance = 1.8f;

        /// <summary>
        /// "Reset view": back to exactly how the app opens (same view, same distance, free-move angles and the
        /// spacecraft-fixed angles back to their start), lined up with where the user is facing now.
        /// </summary>
        public void ResetView()
        {
            EnsureInit();
            SetView(startView);
            distance = startDistance;
            yaw = DefaultYaw;
            pitch = DefaultPitch;
            bodyYaw = 0f;
            bodyPitch = 0f;
            orbitVersion++;
            Recentre();
        }

        /// <summary>Everything about where the viewer is (view, distance, angles), for the tutorial to put back.</summary>
        public struct ViewState { public int view; public float distance, yaw, pitch, bodyYaw, bodyPitch; }

        public ViewState Capture()
        {
            EnsureInit();
            return new ViewState { view = CurrentIndex, distance = distance, yaw = yaw, pitch = pitch, bodyYaw = bodyYaw, bodyPitch = bodyPitch };
        }

        public void Restore(ViewState s)
        {
            EnsureInit();
            SetView(s.view);
            distance = s.distance;
            yaw = s.yaw;
            pitch = s.pitch;
            bodyYaw = s.bodyYaw;
            bodyPitch = s.bodyPitch;
            orbitVersion++;
        }

        /// <summary>Puts the free-orbit camera back at its starting angle.</summary>
        public void ResetFreeOrbit()
        {
            yaw = DefaultYaw;
            pitch = DefaultPitch;
            orbitVersion++;
        }

        /// <summary>Closer to (negative) or further from (positive) the spacecraft, within MinDistance..MaxDistance.</summary>
        public void ChangeDistance(float deltaMeters)
        {
            distance = Mathf.Clamp(distance + deltaMeters, MinDistance, MaxDistance);
        }

        /// <summary>
        /// Moves the viewer round the spacecraft by the given angles. In the spacecraft-fixed view the move is in
        /// the spacecraft's own axes (the viewer stays fixed to the spacecraft). From any other view it continues,
        /// from where the viewer is now, as the free view.
        /// </summary>
        public void OrbitBy(float yawDeg, float pitchDeg)
        {
            orbitVersion++;
            if (CurrentIndex == BodyFixedView)
            {
                bodyYaw += yawDeg;
                bodyPitch = Mathf.Clamp(bodyPitch + pitchDeg, -85f, 85f);
                return;
            }
            if (CurrentIndex != FreeView)
            {
                // carry on from the present viewpoint
                Vector3 from = lastViewPos.sqrMagnitude > 1e-6f ? lastViewPos.normalized : Vector3.back;
                pitch = Mathf.Asin(Mathf.Clamp(from.y, -1f, 1f)) * Mathf.Rad2Deg;
                yaw = Mathf.Atan2(-from.x, -from.z) * Mathf.Rad2Deg;
                CurrentIndex = FreeView;
            }
            yaw += yawDeg;
            pitch = Mathf.Clamp(pitch + pitchDeg, -85f, 85f);
        }

        /// <summary>
        /// Smooth version of OrbitBy, for "smooth" free move: call it every frame with small angles while the
        /// stick is held. In a headset the viewer glides round the spacecraft with no blink (the comfort ring
        /// narrows the view while it turns). From a world-fixed view the first call switches to the free view
        /// (one blink), then the glide carries on from there.
        /// </summary>
        public void OrbitSmooth(float yawDeg, float pitchDeg)
        {
            if (CurrentIndex != FreeView && CurrentIndex != BodyFixedView)
            {
                OrbitBy(yawDeg, pitchDeg);
                return;
            }
            if (CurrentIndex == BodyFixedView)
            {
                bodyYaw += yawDeg;
                bodyPitch = Mathf.Clamp(bodyPitch + pitchDeg, -85f, 85f);
            }
            else
            {
                yaw += yawDeg;
                pitch = Mathf.Clamp(pitch + pitchDeg, -85f, 85f);
            }
            smoothMoved = true;
            lastSmoothTime = Time.unscaledTime;
        }

        bool smoothMoved;
        float lastSmoothTime = -10f;

        /// <summary>True while the viewer is being glided round the spacecraft (for the comfort ring).</summary>
        public bool SmoothOrbiting { get { return Time.unscaledTime - lastSmoothTime < 0.15f; } }

        Vector3 lastViewPos;
        int orbitVersion;          // counts the user's own moves round the spacecraft
        int snapOrbitVersion;

        /// <summary>
        /// Where the viewer is for the current view, relative to the spacecraft (at the origin), and which way is up.
        /// The viewer always looks at the spacecraft. For the spacecraft-fixed view the answer is also given in
        /// the spacecraft's own axes.
        /// </summary>
        void ComputeView(ScenePose p, out Vector3 pos, out Vector3 up, out Vector3 bodyPos, out Vector3 bodyUp)
        {
            Vector3 down = (-p.PosKm).normalized;     // towards the Earth's centre
            bodyPos = Vector3.zero;
            bodyUp = Vector3.up;

            switch (CurrentIndex)
            {
                case 0:   // Earth behind
                {
                    Vector3 side = Perp(down);
                    pos = -down * distance + side * (0.3f * distance);
                    up = SafeUp(-pos);
                    break;
                }
                case TowardsSpaceView:   // from the Earth side, looking up through the spacecraft, following the orbit
                {
                    Vector3 zenith = -down;
                    Vector3 n = hasNormal ? Vector3.ProjectOnPlane(orbitNormal, zenith) : Vector3.zero;
                    if (n.sqrMagnitude < 1e-6f) n = Perp(down);           // before the orbit is known
                    n.Normalize();
                    pos = down * distance + n * (0.3f * distance);
                    up = Vector3.Cross(n, zenith).normalized;             // along-track: continuous everywhere
                    break;
                }
                case BodyFixedView:   // spacecraft-fixed: zenith side, looking along the camera direction (+Y local)
                {
                    Quaternion round = Quaternion.Euler(bodyPitch, bodyYaw, 0f);
                    bodyPos = round * (new Vector3(0.35f, -1f, 0.35f).normalized * distance);
                    bodyUp = round * Vector3.right;
                    pos = p.Rot * bodyPos;
                    up = p.Rot * bodyUp;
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
            lastViewPos = pos;
        }

        /// <summary>Call once per rendered frame with the interpolated pose (Unity axes).</summary>
        public void Apply(ScenePose p)
        {
            EnsureInit();
            if (cam == null) return;

            TrackOrbitNormal(p.PosKm);
            Vector3 pos, up, bodyPos, bodyUp;
            ComputeView(p, out pos, out up, out bodyPos, out bodyUp);

            if (XrSession.HeadsetLike && XrSession.Instance.Rig != null)
            {
                ApplyHeadset(p, pos, up, bodyPos, bodyUp);
            }
            else
            {
                cam.transform.position = pos;
                cam.transform.LookAt(Vector3.zero, up);
                // desktop tutorial (27 Nov 2026): turn the camera a little so the spacecraft sits in the free part of
                // the screen, clear of the caption and the menu (x = yaw, y = pitch, degrees; zero otherwise)
                if (desktopAimOffsetDeg.sqrMagnitude > 1e-6f) cam.transform.rotation *= Quaternion.Euler(desktopAimOffsetDeg.y, desktopAimOffsetDeg.x, 0f);
            }

            // never let the Earth hide the spacecraft: cut it away when the camera is inside it
            if (earth != null && earthRenderer != null)
            {
                float radius = earth.lossyScale.x * 0.5f;
                bool inside = (cam.transform.position - earth.position).magnitude < radius;
                earthRenderer.enabled = !inside;
            }
        }

        // ------------------------------------------------------------------ headset placement
        //
        // In a headset the camera belongs to the user's head, so a view is chosen by placing the RIG (the
        // user's floor), never by turning the camera. Comfort rules:
        //   - the rig is only ever re-placed in one jump, seen through a short blink, never swept or turned;
        //   - in the world-fixed views (1, 2, 4, 5) the rig then stays still. When the Earth or the Sun has
        //     drifted more than ResnapAngleDeg from where the view wants it, the rig is re-placed (blink);
        //   - only the spacecraft-fixed view (3) carries the rig round with the spacecraft, because that is
        //     what that view is. It is the user's own choice, and VrComfort screens the surroundings when
        //     the spacecraft turns fast.
        // Each jump lines the view up with where the user is facing at that moment and puts the spacecraft
        // straight ahead at eye height, 'distance' metres away.

        public const float ResnapAngleDeg = 20f;

        int snapView = -1;
        Vector3 snapForward;       // world axes (body axes in the spacecraft-fixed view)
        float snapDistance;
        Vector3 rigBodyPos;        // spacecraft-fixed view: rig pose in the spacecraft's axes
        Quaternion rigBodyRot = Quaternion.identity;
        bool snapPending;
        bool recentreRequested;
        float settleUntil = -1f;

        /// <summary>Number of rig jumps so far (for tests).</summary>
        public int HeadsetSnapCount { get; private set; }

        /// <summary>
        /// Re-place the rig for the current view, lined up with where the user is facing now: that facing becomes
        /// the new "home" direction that every later view change and move keeps the spacecraft in.
        /// </summary>
        public void Recentre() { recentreRequested = true; recaptureHome = true; }

        // "Home" facing (24 Nov 2026): the direction the seated user faces. It is taken once at start-up (and again
        // on Reset view / Recentre, or when the headset is put back on). Every jump puts the spacecraft in that
        // direction, NOT in whatever direction the head happens to be turned at that moment, so a user can sit
        // facing one way for the whole run.
        float homeYaw;
        bool homeSet;
        bool recaptureHome;

        /// <summary>The seated user's home facing (yaw in the rig, degrees) and head position at the last jump.</summary>
        public float HomeYaw { get { return homeYaw; } }
        public Vector3 SnapHeadPosition { get { return snapHeadPos; } }

        /// <summary>Tests only: place the rig for the current view on the next Apply, at once and without the blink.</summary>
        public void ForceHeadsetSnap() { snapView = -1; snapPending = false; }

        void ApplyHeadset(ScenePose p, Vector3 pos, Vector3 up, Vector3 bodyPos, Vector3 bodyUp)
        {
            XrSession xr = XrSession.Instance;
            Transform rig = xr.Rig;
            bool body = CurrentIndex == BodyFixedView;

            // the view's forward (towards the spacecraft) and up, in the frame the rig is held in
            Vector3 f = body ? (-bodyPos).normalized : (-pos).normalized;
            Vector3 u = body ? bodyUp : up;

            // Just after start-up the headset may not be tracked yet: keep lining up for a moment, without blinking.
            if (settleUntil < 0f) settleUntil = Time.unscaledTime + 1.0f;
            bool settling = Time.unscaledTime < settleUntil;

            bool viewChanged = snapView != CurrentIndex;
            float off = viewChanged ? 180f : Vector3.Angle(f, snapForward);
            bool userMoved = orbitVersion != snapOrbitVersion;   // the user asked to move round the spacecraft
            bool follow = CurrentIndex == TowardsSpaceView;       // glides with the orbit instead of re-aiming in jumps
            bool drifted = !body && !follow && CurrentIndex != FreeView && off > ResnapAngleDeg;

            if (snapView < 0 || settling)
            {
                homeSet = false;          // tracking may only just have started: keep taking the facing until settled
                Snap(p, f, u, body);
            }
            else if ((viewChanged || userMoved || drifted || recentreRequested) && !snapPending)
            {
                snapPending = true;
                recentreRequested = false;
                xr.Blink(() =>
                {
                    // recompute at the dark moment, for the view selected by then
                    Vector3 pos2, up2, bPos2, bUp2;
                    ScenePose now = lastPose;
                    ComputeView(now, out pos2, out up2, out bPos2, out bUp2);
                    bool body2 = CurrentIndex == BodyFixedView;
                    Snap(now, body2 ? (-bPos2).normalized : (-pos2).normalized, body2 ? bUp2 : up2, body2);
                    snapPending = false;
                });
            }
            else if ((smoothMoved || follow) && !snapPending)
            {
                // smooth free move: re-place the rig for the new angle, keeping the user's own facing from the
                // last jump (so turning the head does not drag the view along)
                Place(p, f, u, body, true);
            }
            else if (!snapPending && Mathf.Abs(distance - snapDistance) > 1e-4f)
            {
                // closer / further: slide straight along the line of sight, no turning
                Vector3 slide = -snapForward * (distance - snapDistance);
                if (snapBody) rigBodyPos += slide; else rig.position += slide;
                snapDistance = distance;
            }

            lastPose = p;
            if (snapBody) rig.SetPositionAndRotation(p.Rot * rigBodyPos, p.Rot * rigBodyRot);
        }

        ScenePose lastPose;
        bool snapBody;

        void Snap(ScenePose p, Vector3 forward, Vector3 upHint, bool body) { Place(p, forward, upHint, body, false); }

        float snapHeadYaw;         // the user's facing and head position at the last jump (kept during a glide)
        Vector3 snapHeadPos = new Vector3(0f, 1.6f, 0f);

        void Place(ScenePose p, Vector3 forward, Vector3 upHint, bool body, bool glide)
        {
            XrSession xr = XrSession.Instance;
            Transform rig = xr.Rig, head = xr.Head;

            Vector3 u = Vector3.ProjectOnPlane(upHint, forward);
            if (u.sqrMagnitude < 1e-6f) u = Perp(forward);
            Quaternion level = Quaternion.LookRotation(forward, u.normalized);

            // line the view up with where the user is facing (yaw only; their head tilt stays their own).
            // A glide keeps the facing from the last jump instead.
            if (!glide)
            {
                if (!homeSet || recaptureHome)
                {
                    homeYaw = head.localEulerAngles.y;
                    homeSet = true;
                    recaptureHome = false;
                }
                snapHeadYaw = homeYaw;              // always the home facing, not where the head is turned now
                snapHeadPos = head.localPosition;
            }
            Quaternion rot = level * Quaternion.Euler(0f, -snapHeadYaw, 0f);
            Vector3 position = -forward * distance - rot * snapHeadPos;

            if (body)
            {
                rigBodyRot = rot;
                rigBodyPos = position;
                rig.SetPositionAndRotation(p.Rot * rigBodyPos, p.Rot * rigBodyRot);
            }
            else
            {
                rig.SetPositionAndRotation(position, rot);
            }

            snapBody = body;
            snapView = CurrentIndex;
            snapForward = forward;
            snapDistance = distance;
            snapOrbitVersion = orbitVersion;
            smoothMoved = false;
            if (!glide) HeadsetSnapCount++;   // a glide is not a jump: the panels stay where they are on the rig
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
            if (VrInterface.CoversDesktopOverlay) return;     // the start page / tutorial / a question is open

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
                    orbitVersion++;
                }
                else if (CurrentIndex == 3 && e.type == EventType.ScrollWheel)
                {
                    ChangeDistance(e.delta.y * 0.1f);
                }
            }

            if (XrSession.DesktopOverlayHidden) return;   // simulated headset: the VR menu has the views (F1 shows these)

            const float w = 230f, h = 30f, gap = 4f;
            float x = 10f;
            float y = Screen.height - 10f - (h + gap) * ViewNames.Length;
            Color saved = GUI.backgroundColor;
            for (int i = 0; i < ViewNames.Length; i++)
            {
                GUI.backgroundColor = i == CurrentIndex ? Color.cyan : Color.white;
                if (GuiSound.Button(new Rect(x, y + (h + gap) * i, w, h), ViewNames[i]))
                    SetView(i);
            }
            GUI.backgroundColor = saved;
        }
    }
}
