using System;
using System.Collections.Generic;

namespace UniBlocks
{
    /// <summary>
    /// The touch controls the app shows over the run screen, set per project (ProjectSettings/UniBlocksControls.json,
    /// edited in Window ▸ UniBlocks Remote). The game reads them with UniBlocks.Input.RemoteInput:
    /// Move (stick), LookDelta (drag) and GetButton/GetButtonDown("id").
    /// </summary>
    [Serializable]
    public class ControlLayout
    {
        [Serializable]
        public class Button
        {
            public string id;        // what the game asks RemoteInput for
            public string label;     // shown on the button; empty = a built-in name for well-known ids
            public bool toggle;      // tap on / tap off instead of held while touched
        }

        public bool stick = true;    // left: movement stick → RemoteInput.Move
        public bool look = true;     // right: drag to look → RemoteInput.LookDelta
        public List<Button> buttons = new List<Button>();

        public static ControlLayout Default() => new ControlLayout
        {
            buttons = new List<Button>
            {
                new Button { id = "fire" },
                new Button { id = "jump" },
                new Button { id = "sprint", toggle = true },
            }
        };

        /// <summary>Names for common ids, in the app's language.</summary>
        public static string LabelFor(Button b)
        {
            if (!string.IsNullOrWhiteSpace(b.label)) return b.label;
            switch (b.id)
            {
                case "fire": return L.T("발사");
                case "jump": return L.T("점프");
                case "sprint": return L.T("달리기");
                case "crouch": return L.T("앉기");
                case "aim": return L.T("조준");
                case "reload": return L.T("재장전");
                case "use": return L.T("사용");
                case "ragdoll": return L.T("래그돌");
                case "dash": return L.T("대시");
                default: return b.id;
            }
        }

        /// <summary>Drops empty and repeated ids; at most 8 buttons fit on a phone.</summary>
        public ControlLayout Clean()
        {
            var seen = new HashSet<string>();
            var list = new List<Button>();
            foreach (var b in buttons ?? new List<Button>())
            {
                var id = (b?.id ?? "").Trim();
                if (id.Length == 0 || !seen.Add(id) || list.Count >= 8) continue;
                list.Add(new Button { id = id, label = (b.label ?? "").Trim(), toggle = b.toggle });
            }
            buttons = list;
            return this;
        }
    }
}
