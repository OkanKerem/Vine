using UnityEngine;
using UnityEngine.InputSystem;
using Vineyard.Player;
using Vineyard.UI;
using Vineyard.Winery;

namespace Vineyard.Fishing
{
    /// <summary>
    /// Local dialog window in the middle of the screen (added to the local player by <see cref="PlayerFish"/>), opened by
    /// clicking him. Three choices — [1] sell your fish, [2] rakı-balık for the table (paid), [3] finish the rakı-balık — sent to the host through
    /// the normal interaction request, and his answer shows in the window. [Esc] or walking away closes it.
    /// The cursor is free while it is open (<see cref="UiFocus.Modal"/>).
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
            var ui = GameUI.Instance;
            if (ui != null && ui.dialog != null)
            {
                // The scene window's buttons call back here (the click that opened it can't pick an option).
                var o = ui.dialog.options;
                InteractionPart[] parts = { InteractionPart.FishermanSell, InteractionPart.FishermanRakiBalik, InteractionPart.FishermanFinish };
                for (int i = 0; i < o.Length && i < parts.Length; i++)
                {
                    var part = parts[i];
                    GameUI.OnClick(o[i].button, () => { if (Time.unscaledTime - openedAt > 0.2f) Choose(part); });
                }
                GameUI.OnClick(ui.dialog.close, Close);
            }
        }

        void Close()
        {
            Open = false;
            if (GameUI.Instance != null) GameUI.Show(GameUI.Instance.dialog.root, false);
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

        // ------------------------------------------------------------------ dialog window (centre of the screen)

        /// <summary>The scene window (GameUI canvas), filled every frame while open.</summary>
        void LateUpdate()
        {
            var ui = GameUI.Instance;
            if (ui == null || ui.dialog == null || ui.dialog.root == null) return;
            var d = ui.dialog;
            GameUI.Show(d.root, Open && station != null);
            if (!Open || station == null) return;
            float now = Time.unscaledTime;
            float pop = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((now - openedAt) / 0.15f));
            if (d.group) d.group.alpha = pop;
            d.root.transform.localScale = Vector3.one * Mathf.Lerp(0.96f, 1f, pop);

            bool waiting = pendingUntil > now;
            string text = waiting ? "Hmm, let me see..." : reply ?? Greetings[greeting];
            GameUI.Set(d.name, station.displayName ?? "Fisherman");
            GameUI.Set(d.text, text, reply != null && !replyOk && !waiting ? WineUI.Bad : WineUI.Ink);

            int n = fish != null ? fish.Total : 0;
            int value = fish != null ? fish.Value : 0;
            string rbBlock = station.RakiBalikBlocked();
            int people = station.MealPeople;
            bool meal = station.table != null && station.table.MealActive;
            if (d.options != null && d.options.Length >= 3)
            {
                ui.Style(d.options[0], GameUI.Kind.Red, n > 0 && !waiting, "Sell my fish", n > 0 ? $"{n} fish → +{value}" : "no fish yet");
                ui.Style(d.options[1], GameUI.Kind.Red, rbBlock == null && !waiting, "Rakı-balık for the table",
                         rbBlock ?? $"{people} {(people == 1 ? "person" : "people")} · {station.MealPrice(people)} money");
                ui.Style(d.options[2], GameUI.Kind.Cream, meal && !waiting, "Finish the rakı-balık", meal ? "clear the table · music stops" : "nothing to finish");
            }
        }

        void OnGUI()
        {
            if (!Open || station == null || GameUI.Instance != null) return;
            float w = Screen.width, h = Screen.height, now = Time.unscaledTime;
            float pop = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((now - openedAt) / 0.18f));

            string text = reply != null ? reply : Greetings[greeting];
            bool waiting = pendingUntil > now;
            if (waiting) text = "Hmm, let me see...";

            float k = WineUI.Scale;
            float bw = Mathf.Min(580f * k, w - 40f), padX = 40f * k;
            float textH = Mathf.Max(24f * k, WineUI.TextHeight(text, bw - padX * 2, WineUI.Font(20)));
            float optH = 48f * k, optGap = 10f * k;
            float bh = 78f * k + textH + 20f * k + 3 * (optH + optGap) + 40f * k;
            float bx = Mathf.Round(w / 2 - bw / 2);
            float by = Mathf.Round(h / 2 - bh / 2 + (1f - pop) * 16f);

            var oldColor = GUI.color;
            GUI.color = new Color(1f, 1f, 1f, pop);
            var win = new Rect(bx, by, bw, bh);
            WineUI.Shadow(win, pop);
            WineUI.PanelBig(win);

            // Name plate, then what he says.
            WineUI.Text(new Rect(bx, by + 24 * k, bw, 34 * k), station.displayName ?? "Fisherman", WineUI.Ink, WineUI.Font(28), FontStyle.Bold, TextAnchor.MiddleCenter);
            if (WineUI.Close(new Rect(bx + bw - 52 * k, by + 18 * k, 34 * k, 34 * k))) { Close(); GUI.color = oldColor; return; }
            float y = by + 74f * k;
            Color textColor = reply != null && !replyOk && !waiting ? WineUI.Bad : WineUI.Ink;
            WineUI.Text(new Rect(bx + padX, y, bw - padX * 2, textH), text, textColor, WineUI.Font(20), FontStyle.Normal, TextAnchor.UpperCenter, true);
            y += textH + 20f * k;

            // Options.
            int n = fish != null ? fish.Total : 0;
            int value = fish != null ? fish.Value : 0;
            string sellSub = n > 0 ? $"{n} fish → +{value}" : "no fish yet";
            string rbBlock = station.RakiBalikBlocked();
            int people = station.MealPeople;
            string rbSub = rbBlock ?? $"{people} {(people == 1 ? "person" : "people")} · {station.MealPrice(people)} money";
            bool meal = station.table != null && station.table.MealActive;
            float ox = bx + 34f * k, ow = bw - 68f * k;
            int fs = WineUI.Font(19);
            bool click = now - openedAt > 0.2f;   // the click that opened the dialog must not pick an option
            if (WineUI.Button(new Rect(ox, y, ow, optH), "Sell my fish", WineUI.Btn.Red, n > 0 && !waiting, "1", sellSub, fs) && click) Choose(InteractionPart.FishermanSell);
            y += optH + optGap;
            if (WineUI.Button(new Rect(ox, y, ow, optH), "Rakı-balık for the table", WineUI.Btn.Red, rbBlock == null && !waiting, "2", rbSub, fs) && click) Choose(InteractionPart.FishermanRakiBalik);
            y += optH + optGap;
            if (WineUI.Button(new Rect(ox, y, ow, optH), "Finish the rakı-balık", WineUI.Btn.Cream, meal && !waiting, "3", meal ? "clear the table · music stops" : "nothing to finish", fs) && click) Choose(InteractionPart.FishermanFinish);
            y += optH + optGap;

            WineUI.Text(new Rect(bx, y + 2, bw, 24 * k), "[Esc]  Goodbye", WineUI.InkSoft, WineUI.Font(16), FontStyle.Normal, TextAnchor.MiddleCenter);
            GUI.color = oldColor;
        }
    }
}
