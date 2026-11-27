using System.Collections.Generic;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.XR;

namespace EOSAT1
{
    /// <summary>
    /// The name of the button or key that does something, taken from the real bindings in VrInput (27 Nov 2026), so
    /// captions ("Press Y to open the menu") stay right on every controller and on the desktop:
    ///   - headset: the binding's usage ({SecondaryButton}, {GripButton} ...) on the controller that is connected,
    ///     named as printed on it (Quest / Touch: X Y A B; Index: A B; Vive / WMR: Menu, trackpad ...), the same names
    ///     as the controls diagram;
    ///   - desktop: the keyboard binding, as Unity's Input System spells it (Tab, Space, Backspace ...).
    /// </summary>
    public static class ControlNames
    {
        public enum Pad { Touch, Index, Vive, Wmr }

        /// <summary>The kind of controller connected now (Quest / Touch when nothing is connected).</summary>
        public static Pad Current
        {
            get
            {
                foreach (InputDevice d in InputSystem.devices)
                {
                    if (!(d is XRController)) continue;
                    string n = ((d.displayName ?? "") + " " + (d.layout ?? "")).ToLowerInvariant();
                    if (n.Contains("index") || n.Contains("knuckles")) return Pad.Index;
                    if (n.Contains("vive")) return Pad.Vive;
                    if (n.Contains("mixed reality") || n.Contains("wmr") || n.Contains("reverb")) return Pad.Wmr;
                }
                return Pad.Touch;
            }
        }

        /// <summary>True when captions should name controller buttons (headset or simulated headset), not keys.</summary>
        public static bool Headset
        {
            get
            {
                XrSession xr = XrSession.Instance;
                return xr != null && (xr.CurrentMode == XrSession.Mode.Headset || xr.CurrentMode == XrSession.Mode.SimulatedHeadset);
            }
        }

        /// <summary>The name for an action: its best controller button in a headset, its key on the desktop.</summary>
        public static string For(InputAction action) { return For(action, Headset, Current); }

        public static string For(InputAction action, bool headset, Pad pad)
        {
            if (action == null) return "?";
            if (!headset) return KeyName(action);
            string best = null;
            int bestRank = int.MaxValue;
            foreach (InputBinding b in action.bindings)
            {
                if (b.isComposite || b.isPartOfComposite) continue;
                string p = b.effectivePath ?? "";
                if (!p.StartsWith("<XRController>")) continue;
                int rank;
                string n = XrName(p, pad, out rank);
                if (n != null && rank < bestRank) { best = n; bestRank = rank; }
            }
            return best ?? KeyName(action);
        }

        /// <summary>The keyboard key(s) of an action, e.g. "Tab", or "H / K / U / J" for a stick stand-in.</summary>
        public static string KeyName(InputAction action)
        {
            var keys = new List<string>();
            foreach (InputBinding b in action.bindings)
            {
                if (b.isComposite) continue;
                string p = b.effectivePath ?? "";
                if (!p.StartsWith("<Keyboard>")) continue;
                string k = InputControlPath.ToHumanReadableString(p, InputControlPath.HumanReadableStringOptions.OmitDevice);
                if (k.Length == 1) k = k.ToUpperInvariant();
                if (!keys.Contains(k)) keys.Add(k);
            }
            return keys.Count == 0 ? "?" : string.Join(" / ", keys.ToArray());
        }

        /// <summary>Controller button name for one binding path; rank: lower = preferred (face buttons first).</summary>
        static string XrName(string path, Pad pad, out int rank)
        {
            bool left = path.Contains("{LeftHand}");
            string usage = path.Substring(path.IndexOf('/') + 1);
            rank = 9;
            switch (usage)
            {
                case "{PrimaryButton}":
                    rank = 0;
                    if (pad == Pad.Vive || pad == Pad.Wmr) return null;          // no face buttons
                    return pad == Pad.Index ? "A" : left ? "X" : "A";
                case "{SecondaryButton}":
                    rank = 0;
                    if (pad == Pad.Vive || pad == Pad.Wmr) return null;
                    return pad == Pad.Index ? "B" : left ? "Y" : "B";
                case "{MenuButton}":
                case "menuButton":
                    rank = 1;
                    return pad == Pad.Index ? Loc.T("btn_system") : Loc.T("btn_menu");
                case "{GripButton}":
                    rank = 2;
                    return Loc.T(left ? "btn_grip_l" : "btn_grip_r");
                case "{TriggerButton}":
                    rank = 2;
                    return Loc.T(left ? "btn_trigger_l" : "btn_trigger_r");
                case "{PointerActivated}":
                    rank = 5;
                    return Loc.T("btn_pinch");
                case "{Primary2DAxisClick}":
                    rank = 3;
                    return Loc.T(pad == Pad.Vive ? (left ? "btn_pad_click_l" : "btn_pad_click_r") : (left ? "btn_stick_click_l" : "btn_stick_click_r"));
                case "{Primary2DAxis}":
                    rank = 2;
                    return Loc.T(pad == Pad.Vive ? (left ? "btn_pad_l" : "btn_pad_r") : (left ? "btn_stick_l" : "btn_stick_r"));
            }
            return null;
        }

        /// <summary>What pressing a highlighted panel button is called: "trigger" (laser) in a headset, "click" on the desktop.</summary>
        public static string PressName(VrInput input)
        {
            if (!Headset) return Loc.T("btn_click");
            return input != null ? For(input.RightTrigger) : Loc.T("btn_trigger_r");
        }
    }
}
