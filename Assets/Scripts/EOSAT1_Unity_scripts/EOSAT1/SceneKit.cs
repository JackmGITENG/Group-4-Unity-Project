using TMPro;
using UnityEngine;

namespace EOSAT1
{
    /// <summary>Small shared helpers for things drawn in the 3-D scene (lines, labels).</summary>
    public static class SceneKit
    {
        static Material unlitBase;
        static bool searched;

        /// <summary>
        /// A new unlit material of the given colour. It is a copy of the material asset
        /// Assets/Materials/EOSAT1_Unlit.mat (wired on the XR object), so the shader is always in a build.
        /// Shader.Find is only the fallback: in a build it returns nothing when no asset uses the shader.
        /// </summary>
        public static Material Unlit(Color color)
        {
            if (unlitBase == null && !searched)
            {
                searched = true;
                XrSession xr = XrSession.Instance != null ? XrSession.Instance : Object.FindAnyObjectByType<XrSession>();
                if (xr != null) unlitBase = xr.lineMaterial;
            }
            Material m;
            if (unlitBase != null)
            {
                m = new Material(unlitBase);
            }
            else
            {
                Shader sh = Shader.Find("Universal Render Pipeline/Unlit");
                if (sh == null) sh = Shader.Find("Unlit/Color");
                m = new Material(sh);
            }
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", color);
            if (m.HasProperty("_Color")) m.SetColor("_Color", color);
            return m;
        }

#if UNITY_EDITOR
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetForPlayMode() { unlitBase = null; searched = false; }
#endif

        /// <summary>A text label in the scene that always turns to face the viewer.</summary>
        public static WorldLabel Label(Transform parent, string text, Color color, float heightMeters)
        {
            var go = new GameObject("Label " + text);
            go.transform.SetParent(parent, false);
            var tmp = go.AddComponent<TextMeshPro>();
            tmp.text = text;
            tmp.color = color;
            tmp.fontSize = 10f;                       // 10 font units = 1 m; the object is scaled to the wanted height
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.textWrappingMode = TextWrappingModes.NoWrap;
            tmp.overflowMode = TextOverflowModes.Overflow;
            tmp.fontStyle = FontStyles.Bold;
            tmp.rectTransform.sizeDelta = new Vector2(4f, 1.2f);
            var label = go.AddComponent<WorldLabel>();
            label.text = tmp;
            label.heightMeters = heightMeters;
            return label;
        }
    }

    /// <summary>
    /// Keeps a scene label facing the viewer. With 'constantApparentSize' the label is also scaled with its
    /// distance, so it looks the same size near and far (used for labels on the Earth, thousands of units away).
    /// </summary>
    public class WorldLabel : MonoBehaviour
    {
        public TextMeshPro text;
        [Tooltip("Text height in metres at 1 m (constant apparent size) or in the scene (fixed size).")]
        public float heightMeters = 0.04f;
        public bool constantApparentSize;

        Camera cam;

        void LateUpdate()
        {
            if (cam == null || !cam.isActiveAndEnabled) cam = Camera.main;
            if (cam == null) return;
            Transform c = cam.transform;
            Vector3 away = transform.position - c.position;
            float d = away.magnitude;
            if (d < 1e-4f) return;
            transform.rotation = Quaternion.LookRotation(away / d, c.up);
            float h = constantApparentSize ? heightMeters * d : heightMeters;
            transform.localScale = Vector3.one * h;   // the parent objects used for labels are unscaled
        }
    }
}
