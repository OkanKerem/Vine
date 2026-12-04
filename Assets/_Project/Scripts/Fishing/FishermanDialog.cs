using UnityEngine;
using UnityEngine.InputSystem;
using Vineyard.Player;
using Vineyard.UI;
using Vineyard.Winery;

namespace Vineyard.Fishing
{
    /// <summary>
    /// Local speech bubble above the fisherman (added to the local player by <see cref="PlayerFish"/>), opened by
    /// clicking him. Three choices — [1] sell your fish, [2] rakı-balık for the table (paid), [3] finish the
    /// rakı-balık — sent to the host through the normal interaction request, and his answer shows in the bubble.
    /// [Esc] or walking away closes it. The cursor is free while it is open (<see cref="UiFocus.Modal"/>).
    /// </summary>
    public class FishermanDialog : MonoBehaviour
    {
        public bool Open { get; private set; }

        FishermanStation station;
        PlayerInteractor interactor;
        PlayerFish fish;
        NetworkPlayer player;
        float openedAt, pendingUntil = -1f, replyAt = -99f, closeAt = -1f;
        string reply;
        bool replyOk;
        int greeting;

        static readonly string[] Greetings =
        {
            "Hoş geldin! The fish are biting today. What'll it be?",
            "Ahoy, neighbour! Got something for me, or are you hungry?",
            "Welcome! Nothing beats fresh fish and a glass of rakı by the stream.",
        };

        static readonly Color Paper = new Color(0.99f, 0.96f, 0.89f, 0.97f);
        static readonly Color Ink = new Color(0.22f, 0.14f, 0.08f);
        static readonly Color Edge = new Color(0.36f, 0.24f, 0.13f);
        static readonly Color Accent = new Color(0.86f, 0.55f, 0.18f);
        GUIStyle nameStyle, textStyle, optStyle, subStyle, keyStyle, footStyle;

        void Awake()
        {
            interactor = GetComponent<PlayerInteractor>();
            fish = GetComponent<PlayerFish>();
            player = GetComponent<NetworkPlayer>();
            if (interactor != null) interactor.Feedback += OnFeedback;
        }

        void OnDestroy()
        {
            if (interactor != null) interactor.Feedback -= OnFeedback;
            if (Open) UiFocus.Modal = false;
        }

        void OnDisable() { if (Open) Close(); }

        public void Show(FishermanStation st)
        {
            if (st == null || UiFocus.Modal) return;
            station = st;
            Open = true;
            openedAt = Time.unscaledTime;
            reply = null; closeAt = -1f; pendingUntil = -1f;
            greeting = Random.Range(0, Greetings.Length);
            UiFocus.Modal = true;
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }

        void Close()
        {
            Open = false;
            UiFocus.Modal = false;
            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
        }

        void OnFeedback(string msg, bool ok)
        {
            if (!Open || Time.unscaledTime > pendingUntil) return;
            pendingUntil = -1f;
            if (!string.IsNullOrEmpty(msg)) { reply = msg; replyOk = ok; replyAt = Time.unscaledTime; }
            if (ok) closeAt = Time.unscaledTime + 2.2f;
        }

        void Choose(InteractionPart part)
        {
            if (station == null || interactor == null || pendingUntil > Time.unscaledTime) return;
            var target = station.Find(part, 0);
            if (target == null) return;
            var prompt = station.GetPrompt(target, interactor.Bucket);
            if (!prompt.actionable) { reply = prompt.blockReason; replyOk = false; replyAt = Time.unscaledTime; return; }
            interactor.RequestInteract(target);
            pendingUntil = Time.unscaledTime + 3f;
        }

        void Update()
        {
            if (!Open) return;
            if (station == null || !station.isActiveAndEnabled) { Close(); return; }
            var me = player != null ? player.transform.position : transform.position;
            var him = station.fisherman != null ? station.fisherman.transform.position : station.transform.position;
            if ((me - him).sqrMagnitude > 7f * 7f) { Close(); return; }
            if (closeAt > 0f && Time.unscaledTime >= closeAt) { Close(); return; }

            var kb = Keyboard.current;
            if (kb == null || Time.unscaledTime - openedAt < 0.05f) return;
            if (kb.escapeKey.wasPressedThisFrame) { Close(); return; }
            if (kb.digit1Key.wasPressedThisFrame || kb.numpad1Key.wasPressedThisFrame) Choose(InteractionPart.FishermanSell);
            if (kb.digit2Key.wasPressedThisFrame || kb.numpad2Key.wasPressedThisFrame) Choose(InteractionPart.FishermanRakiBalik);
            if (kb.digit3Key.wasPressedThisFrame || kb.numpad3Key.wasPressedThisFrame) Choose(InteractionPart.FishermanFinish);
        }

        // ------------------------------------------------------------------ bubble

        void Styles()
        {
            if (nameStyle != null) return;
            nameStyle = new GUIStyle(GUI.skin.label) { fontSize = 13, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleLeft };
            textStyle = new GUIStyle(GUI.skin.label) { fontSize = 16, alignment = TextAnchor.UpperLeft, wordWrap = true };
            optStyle = new GUIStyle(GUI.skin.label) { fontSize = 16, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleLeft };
            subStyle = new GUIStyle(GUI.skin.label) { fontSize = 13, alignment = TextAnchor.MiddleRight };
            keyStyle = new GUIStyle(GUI.skin.label) { fontSize = 13, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
            footStyle = new GUIStyle(GUI.skin.label) { fontSize = 12, alignment = TextAnchor.MiddleCenter };
        }

        static void Box(Rect r, Color c) { var old = GUI.color; GUI.color = GuiGamma.C(c); GUI.DrawTexture(r, Texture2D.whiteTexture); GUI.color = old; }

        static void Text(Rect r, string s, GUIStyle st, Color c)
        {
            st.normal.textColor = GuiGamma.C(c);
            GUI.Label(new Rect(Mathf.Round(r.x), Mathf.Round(r.y), Mathf.Round(r.width), Mathf.Round(r.height)), s, st);
        }

        void OnGUI()
        {
            if (!Open || station == null) return;
            Styles();
            float w = Screen.width, h = Screen.height, now = Time.unscaledTime;
            float pop = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((now - openedAt) / 0.18f));

            // Anchor above the fisherman's head.
            var cam = player != null && player.playerCamera != null ? player.playerCamera : Camera.main;
            Vector3 head = (station.fisherman != null ? station.fisherman.transform.position : station.transform.position) + Vector3.up * 2.05f;
            Vector2 anchor = new Vector2(w * 0.5f, h * 0.42f);
            if (cam != null)
            {
                Vector3 sp = cam.WorldToScreenPoint(head);
                if (sp.z > 0f) anchor = new Vector2(sp.x, h - sp.y);
            }

            string text = reply != null ? reply : Greetings[greeting];
            bool waiting = pendingUntil > now;
            if (waiting) text = "Hmm, let me see...";
            const float bw = 400f, pad = 16f;
            const int options = 3;
            float textH = textStyle.CalcHeight(new GUIContent(text), bw - pad * 2);
            float bh = 30f + textH + 12f + options * 50f + 30f;
            float bx = Mathf.Clamp(anchor.x - bw / 2f, 12f, w - bw - 12f);
            float by = Mathf.Clamp(anchor.y - bh - 26f, 12f, h - bh - 140f);
            by += (1f - pop) * 14f;

            var oldColor = GUI.color;
            GUI.color = new Color(1f, 1f, 1f, pop);

            // Shadow, border, paper, tail.
            Box(new Rect(bx + 4, by + 5, bw, bh), new Color(0f, 0f, 0f, 0.28f));
            Box(new Rect(bx - 2, by - 2, bw + 4, bh + 4), Edge);
            Box(new Rect(bx, by, bw, bh), Paper);
            float tailX = Mathf.Clamp(anchor.x, bx + 30f, bx + bw - 30f);
            var m = GUI.matrix;
            GUIUtility.RotateAroundPivot(45f, new Vector2(tailX, by + bh));
            Box(new Rect(tailX - 11f, by + bh - 11f, 22f, 22f), Edge);
            Box(new Rect(tailX - 9f, by + bh - 9f, 18f, 18f), Paper);
            GUI.matrix = m;
            Box(new Rect(tailX - 14f, by + bh - 6f, 28f, 6f), Paper);   // hide the tail's upper half

            float y = by + 8f;
            Text(new Rect(bx + pad, y, bw - pad * 2, 18), (station.displayName ?? "Fisherman").ToUpperInvariant(), nameStyle, Accent);
            y += 22f;
            Color textColor = reply != null && !replyOk && !waiting ? new Color(0.62f, 0.18f, 0.12f) : Ink;
            Text(new Rect(bx + pad, y, bw - pad * 2, textH), text, textStyle, textColor);
            y += textH + 12f;

            // Options.
            int n = fish != null ? fish.Total : 0;
            int value = fish != null ? fish.Value : 0;
            string sellSub = n > 0 ? $"{n} fish → +{value}" : "no fish yet";
            if (Option(new Rect(bx + 10, y, bw - 20, 44), 1, "Sell my fish", sellSub, n > 0 && !waiting)) Choose(InteractionPart.FishermanSell);
            y += 50f;
            string rbBlock = station.RakiBalikBlocked();
            int people = station.MealPeople;
            string rbSub = rbBlock ?? $"{people} {(people == 1 ? "person" : "people")} · {station.MealPrice(people)} money";
            if (Option(new Rect(bx + 10, y, bw - 20, 44), 2, "Rakı-balık for the table", rbSub, rbBlock == null && !waiting)) Choose(InteractionPart.FishermanRakiBalik);
            y += 50f;
            bool meal = station.table != null && station.table.MealActive;
            if (Option(new Rect(bx + 10, y, bw - 20, 44), 3, "Finish the rakı-balık", meal ? "clear the table · music stops" : "nothing to finish", meal && !waiting)) Choose(InteractionPart.FishermanFinish);
            y += 50f;

            Text(new Rect(bx, y + 2, bw, 22), "[Esc]  Goodbye", footStyle, new Color(Ink.r, Ink.g, Ink.b, 0.6f));
            GUI.color = oldColor;
        }

        /// <summary>One clickable row. Returns true on the click.</summary>
        bool Option(Rect r, int key, string label, string sub, bool enabled)
        {
            var e = Event.current;
            bool hover = enabled && r.Contains(e.mousePosition);
            Box(r, hover ? new Color(1f, 0.86f, 0.6f, 0.95f) : new Color(0.93f, 0.87f, 0.75f, enabled ? 0.9f : 0.5f));
            Box(new Rect(r.x, r.y, 4, r.height), enabled ? Accent : new Color(0.6f, 0.55f, 0.5f));
            Rect k = new Rect(r.x + 12, r.y + r.height / 2 - 12, 24, 24);
            Box(k, enabled ? Edge : new Color(0.55f, 0.5f, 0.45f));
            Text(k, key.ToString(), keyStyle, Paper);
            Color ink = enabled ? Ink : new Color(Ink.r, Ink.g, Ink.b, 0.45f);
            Text(new Rect(r.x + 46, r.y, r.width - 56, r.height), label, optStyle, ink);
            Text(new Rect(r.x + 46, r.y, r.width - 58, r.height), sub, subStyle, enabled ? new Color(0.45f, 0.3f, 0.12f) : new Color(0.62f, 0.2f, 0.14f, 0.85f));
            // (the click that opened the bubble must not pick an option)
            if (enabled && Time.unscaledTime - openedAt > 0.2f && e.type == EventType.MouseDown && e.button == 0 && r.Contains(e.mousePosition))
            {
                e.Use();
                return true;
            }
            return false;
        }
    }
}
