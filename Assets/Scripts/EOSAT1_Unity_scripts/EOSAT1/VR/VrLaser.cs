using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace EOSAT1
{
    /// <summary>
    /// The right controller's laser pointer for the world-space panels, done directly (24 Nov 2026).
    ///
    /// Unity's UI module did not react to the controller ray in the headset (no hover, no click), so this does
    /// the pointing itself: each frame it casts the ray from the right hand against the panels, finds the
    /// button or slider under it, and
    ///   - in the menu, makes that control the highlighted one (the same highlight the right stick moves),
    ///   - presses it when the trigger is pulled (a slider follows the ray while the trigger is held),
    ///   - shortens the drawn laser so it ends on the panel it hits.
    /// The mouse on the desktop still goes through Unity's UI module as before.
    /// </summary>
    public class VrLaser
    {
        readonly List<Selectable> found = new List<Selectable>();
        Selectable hovered;
        Slider dragging;

        /// <summary>The control the laser is on now (null when none). For tests and the log.</summary>
        public Selectable Hovered { get { return hovered; } }

        /// <summary>Reach of the pointer (metres). The drawn laser stops on the panel it hits, or at drawLength.</summary>
        public float maxLength = 10f;

        public void Update(Transform hand, LineRenderer ray, float drawLength, bool pressed, bool held,
            IList<Canvas> panels, IList<Canvas> highlightIn)
        {
            if (hand == null || !hand.gameObject.activeInHierarchy)
            {
                hovered = null;
                dragging = null;
                return;
            }

            Ray r = new Ray(hand.position, hand.forward);
            float best = maxLength;
            bool hitPanel = false;
            Selectable target = null, disabledUnder = null;
            Vector3 targetHit = Vector3.zero;

            for (int i = 0; i < panels.Count; i++)
            {
                Canvas c = panels[i];
                if (c == null || !c.gameObject.activeInHierarchy) continue;
                var crt = (RectTransform)c.transform;
                var plane = new Plane(crt.forward, crt.position);
                float d;
                if (!plane.Raycast(r, out d) || d <= 0f || d >= best) continue;
                Vector3 hit = r.GetPoint(d);
                if (!crt.rect.Contains((Vector2)crt.InverseTransformPoint(hit))) continue;

                best = d;
                hitPanel = true;
                target = null;
                disabledUnder = null;
                targetHit = hit;
                found.Clear();
                c.GetComponentsInChildren(false, found);          // active controls only
                foreach (Selectable s in found)
                {
                    var srt = (RectTransform)s.transform;
                    if (!srt.rect.Contains((Vector2)srt.InverseTransformPoint(hit))) continue;
                    if (s.IsInteractable()) target = s;            // last = drawn on top
                    else disabledUnder = s;
                }
            }

            if (ray != null) ray.SetPosition(1, Vector3.forward * (hitPanel ? best : drawLength));

            // hover: in the menu (and on the start page) the laser moves the same highlight as the right stick
            if (target != hovered)
            {
                hovered = target;
                EventSystem es = EventSystem.current;
                if (hovered != null && es != null && highlightIn != null)
                    foreach (Canvas c in highlightIn)
                        if (c != null && hovered.transform.IsChildOf(c.transform)) { es.SetSelectedGameObject(hovered.gameObject); break; }
            }

            // trigger: press what the laser is on; a slider follows the ray while the trigger is held
            if (pressed && hovered == null && disabledUnder != null && disabledUnder.gameObject.activeInHierarchy)
                AudioManager.ClickDisabled();                     // trigger on a greyed-out button: the duller tick
            if (pressed && hovered != null)
            {
                var slider = hovered as Slider;
                if (slider != null) dragging = slider;
                else if (EventSystem.current != null)
                    ExecuteEvents.Execute(hovered.gameObject, new PointerEventData(EventSystem.current), ExecuteEvents.pointerClickHandler);
            }
            if (dragging != null)
            {
                if (!held) dragging = null;
                else if (hovered == dragging)
                {
                    var srt = (RectTransform)dragging.transform;
                    Vector2 local = srt.InverseTransformPoint(targetHit);
                    float t = Mathf.InverseLerp(srt.rect.xMin, srt.rect.xMax, local.x);
                    dragging.value = Mathf.Lerp(dragging.minValue, dragging.maxValue, t);
                }
            }
        }
    }
}
