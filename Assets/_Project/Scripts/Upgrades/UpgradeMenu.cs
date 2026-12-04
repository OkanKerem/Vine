using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using Vineyard.Building;
using Vineyard.Player;
using Vineyard.UI;
using Vineyard.Winery;

namespace Vineyard.Upgrades
{
    /// <summary>
    /// Upgrades of the local player (added at runtime by <see cref="PlayerInteractor"/>).
    ///
    ///  Hold [U] while aiming at a machine   buys that machine's next level, no window. The HUD chip under the
    ///                                       interaction prompt shows the hold progress (<see cref="HoldProgress"/>).
    ///  [Tab]                                team upgrades: three cards (speed, jump, bucket), bought with a click
    ///                                       or with [1] [2] [3]. [Tab] / [Esc] / ✕ closes.
    /// </summary>
    public class UpgradeMenu : MonoBehaviour
    {
        /// <summary>One card of the team panel.</summary>
        class Row
        {
            public string title, description;
            public Texture2D icon;
            public int level, maxLevel;
            public float cost;
            public readonly List<UpgradeStat> stats = new List<UpgradeStat>();
            public Action buy;
        }

        /// <summary>Seconds U must be held to buy a machine level.</summary>
        public const float HoldDuration = 0.6f;

        public bool Open { get; private set; }

        /// <summary>0..1 while U is held on an affordable machine upgrade.</summary>
        public float HoldProgress { get; private set; }
        /// <summary>Unscaled time of the last refused U press (not enough money), for the HUD shake.</summary>
        public float DeniedAt { get; private set; } = -99f;
        /// <summary>Unscaled time of the last machine purchase request, for the HUD flash.</summary>
        public float BoughtAt { get; private set; } = -99f;

        PlayerInteractor interactor;
        PlayerBuilder builder;
        PlayerMotor motor;
        readonly List<Row> rows = new List<Row>();
        float openAnim, pendingUntil;
        string message;
        bool messageOk;
        float messageTime = -99f;
        IUpgradeable holdTarget;
        bool holdConsumed;                   // bought during this press: wait for release before the next one
        int flashCard = -1;
        float flashAt = -99f;

        // ---- style ----
        GUIStyle sTitle, sCardTitle, sBody, sStatLabel, sStatValue, sButton, sButtonLabel, sClose, sSmall, sHint, sMoney, sIcon, sKey;
        Texture2D texButton, texButtonHover, texButtonDown, texClose, texCloseHover;
        static readonly Color WindowBg = new Color(0.11f, 0.09f, 0.075f, 0.97f);
        static readonly Color CardBg = new Color(0.16f, 0.125f, 0.095f, 1f);
        static readonly Color CardHover = new Color(0.2f, 0.155f, 0.115f, 1f);
        static readonly Color Line = new Color(1f, 0.86f, 0.55f, 0.16f);
        static readonly Color Gold = new Color(1f, 0.86f, 0.55f);
        static readonly Color Text = new Color(0.93f, 0.9f, 0.84f);
        static readonly Color Muted = new Color(0.72f, 0.68f, 0.6f);
        static readonly Color Good = new Color(0.62f, 0.92f, 0.5f);
        static readonly Color Bad = new Color(1f, 0.5f, 0.42f);

        void Awake()
        {
            interactor = GetComponent<PlayerInteractor>();
            builder = GetComponent<PlayerBuilder>();
            motor = GetComponent<PlayerMotor>();
            if (interactor != null) interactor.Feedback += OnFeedback;
        }

        void OnDestroy()
        {
            if (interactor != null) interactor.Feedback -= OnFeedback;
            if (Open) UiFocus.Modal = false;
            foreach (var t in new[] { texButton, texButtonHover, texButtonDown, texClose, texCloseHover })
                if (t != null) Destroy(t);
        }

        void OnDisable() { if (Open) SetOpen(false); }

        /// <summary>The host's answer to a purchase made in this panel.</summary>
        void OnFeedback(string msg, bool ok)
        {
            if (Time.unscaledTime > pendingUntil) return;
            pendingUntil = 0f;
            message = msg; messageOk = ok; messageTime = Time.unscaledTime;
        }

        static bool CanAfford(float cost)
        {
            var bank = GiantWineBottleController.Instance;
            return bank != null && bank.Money + 1e-6 >= cost;
        }

        // ------------------------------------------------------------------ input

        void Update()
        {
            if (interactor == null || !interactor.isLocalPlayer) return;
            var kb = Keyboard.current;
            bool locked = Cursor.lockState == CursorLockMode.Locked;

            if (Open)
            {
                HoldProgress = 0f;
                if (kb == null) return;
                if (kb.tabKey.wasPressedThisFrame || kb.escapeKey.wasPressedThisFrame) { SetOpen(false); return; }
                BuildRows();
                for (int i = 0; i < rows.Count && i < 9; i++)
                    if (kb[Key.Digit1 + i].wasPressedThisFrame || kb[Key.Numpad1 + i].wasPressedThisFrame) TryBuy(i);
                return;
            }

            if (locked && kb != null && kb.tabKey.wasPressedThisFrame) { SetOpen(true); return; }
            UpdateMachineHold(kb, locked);
        }

        /// <summary>Hold U on an upgradeable machine to buy its next level.</summary>
        void UpdateMachineHold(Keyboard kb, bool locked)
        {
            var aimed = interactor.AimedUpgradeable;
            bool held = locked && kb != null && kb.uKey.isPressed;
            if (!ReferenceEquals(aimed, holdTarget)) { holdTarget = aimed; HoldProgress = 0f; }
            if (!held) { HoldProgress = 0f; holdConsumed = false; return; }
            if (aimed == null || holdConsumed || aimed.UpgradeLevel >= aimed.MaxUpgradeLevel) { HoldProgress = 0f; return; }

            if (!CanAfford(aimed.NextUpgradeCost))
            {
                if (kb.uKey.wasPressedThisFrame) DeniedAt = Time.unscaledTime;
                HoldProgress = 0f;
                return;
            }
            HoldProgress = Mathf.MoveTowards(HoldProgress, 1f, Time.unscaledDeltaTime / HoldDuration);
            if (HoldProgress >= 1f)
            {
                interactor.RequestUpgradeAimed();
                BoughtAt = Time.unscaledTime;
                HoldProgress = 0f;
                holdConsumed = true;
            }
        }

        void SetOpen(bool on)
        {
            Open = on;
            UiFocus.Modal = on;
            HoldProgress = 0f;
            if (on)
            {
                openAnim = 0f;
                message = null;
                if (builder != null) builder.ExitBuildMode();
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
            }
            else
            {
                Cursor.lockState = CursorLockMode.Locked;
                Cursor.visible = false;
            }
        }

        void TryBuy(int i)
        {
            if (i < 0 || i >= rows.Count) return;
            var r = rows[i];
            if (r.level >= r.maxLevel) return;
            if (!CanAfford(r.cost))
            {
                var bank = GiantWineBottleController.Instance;
                message = $"{r.title}: {GiantWineBottleController.FormatMoney(r.cost - (bank != null ? bank.Money : 0))} more needed";
                messageOk = false; messageTime = Time.unscaledTime;
                return;
            }
            pendingUntil = Time.unscaledTime + 2f;
            flashCard = i; flashAt = Time.unscaledTime;
            r.buy?.Invoke();
        }

        // ------------------------------------------------------------------ content

        /// <summary>The team upgrade cards, built from live data. Add new cards here.</summary>
        void BuildRows()
        {
            rows.Clear();
            var team = TeamUpgrades.Instance;
            if (team == null) return;
            foreach (TeamUpgrade u in new[] { TeamUpgrade.Speed, TeamUpgrade.Jump, TeamUpgrade.Bucket })
            {
                var track = team.Get(u);
                bool max = team.IsMax(u);
                var r = new Row
                {
                    title = string.IsNullOrEmpty(track.label) ? u.ToString() : track.label,
                    description = team.Description(u), icon = track.icon,
                    level = team.Level(u), maxLevel = TeamUpgrades.MaxLevel, cost = team.NextCost(u),
                };
                var captured = u;
                r.buy = () => interactor.RequestTeamUpgrade(captured);
                float now = team.Value(u), next = team.NextValue(u);
                switch (u)
                {
                    case TeamUpgrade.Speed:
                        float walk = motor ? motor.walkSpeed : 5f, sprint = motor ? motor.sprintSpeed : 8.5f;
                        r.stats.Add(new UpgradeStat("Walk", max ? $"{walk * now:0.0} m/s" : $"{walk * now:0.0}", max ? null : $"{walk * next:0.0} m/s"));
                        r.stats.Add(new UpgradeStat("Sprint", max ? $"{sprint * now:0.0} m/s" : $"{sprint * now:0.0}", max ? null : $"{sprint * next:0.0} m/s"));
                        break;
                    case TeamUpgrade.Jump:
                        float jh = motor ? motor.jumpHeight : 1.2f;
                        r.stats.Add(new UpgradeStat("Height", max ? $"{jh * now:0.0} m" : $"{jh * now:0.0}", max ? null : $"{jh * next:0.0} m"));
                        break;
                    default:
                        r.stats.Add(new UpgradeStat("Holds", max ? $"{Mathf.RoundToInt(now)} L" : $"{Mathf.RoundToInt(now)}", max ? null : $"{Mathf.RoundToInt(next)} L"));
                        break;
                }
                rows.Add(r);
            }
        }

        // ------------------------------------------------------------------ drawing

        static Texture2D Solid(Color c)
        {
            var t = new Texture2D(1, 1) { hideFlags = HideFlags.DontSave };
            t.SetPixel(0, 0, GuiGamma.C(c));
            t.Apply();
            return t;
        }

        void Styles(float ui)
        {
            if (sTitle == null)
            {
                texButton = Solid(new Color(0.55f, 0.36f, 0.12f));
                texButtonHover = Solid(new Color(0.68f, 0.46f, 0.16f));
                texButtonDown = Solid(new Color(0.45f, 0.29f, 0.1f));
                texClose = Solid(new Color(1f, 1f, 1f, 0.06f));
                texCloseHover = Solid(new Color(0.7f, 0.2f, 0.15f));
                sTitle = new GUIStyle(GUI.skin.label) { fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleLeft };
                sCardTitle = new GUIStyle(GUI.skin.label) { fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
                sBody = new GUIStyle(GUI.skin.label) { wordWrap = true, alignment = TextAnchor.MiddleLeft };
                sStatLabel = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleLeft };
                sStatValue = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleRight, richText = true };
                sSmall = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter };
                sMoney = new GUIStyle(GUI.skin.label) { fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleRight };
                sIcon = new GUIStyle(GUI.skin.label) { fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
                sKey = new GUIStyle(GUI.skin.label) { fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
                sButton = new GUIStyle(GUI.skin.button) { fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter, border = new RectOffset(0, 0, 0, 0) };
                sButton.normal.background = texButton; sButton.hover.background = texButtonHover; sButton.active.background = texButtonDown;
                sButton.normal.textColor = sButton.hover.textColor = sButton.active.textColor = Color.white;
                // Plain label (not a copy of the button style): the skin button's backgrounds painted a grey slab here.
                sButtonLabel = new GUIStyle(GUI.skin.label) { fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter, richText = true };
                sHint = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleRight };
                sClose = new GUIStyle(sButton);
                sClose.normal.background = texClose; sClose.hover.background = texCloseHover; sClose.active.background = texCloseHover;
                sClose.normal.textColor = GuiGamma.C(Muted);
            }
            sTitle.fontSize = Mathf.RoundToInt(22 * ui);
            sCardTitle.fontSize = Mathf.RoundToInt(19 * ui);
            sBody.fontSize = Mathf.RoundToInt(13 * ui);
            sStatLabel.fontSize = sStatValue.fontSize = Mathf.RoundToInt(15 * ui);
            sSmall.fontSize = sHint.fontSize = Mathf.RoundToInt(13 * ui);
            sMoney.fontSize = Mathf.RoundToInt(18 * ui);
            sIcon.fontSize = Mathf.RoundToInt(44 * ui);
            sKey.fontSize = Mathf.RoundToInt(13 * ui);
            sButton.fontSize = sButtonLabel.fontSize = Mathf.RoundToInt(15 * ui);
            sClose.fontSize = Mathf.RoundToInt(16 * ui);
        }

        static void Box(Rect r, Color c) { var o = GUI.color; GUI.color = GuiGamma.C(c) * o; GUI.DrawTexture(r, Texture2D.whiteTexture); GUI.color = o; }

        static void Frame(Rect r, float t, Color c)
        {
            Box(new Rect(r.x, r.y, r.width, t), c);
            Box(new Rect(r.x, r.yMax - t, r.width, t), c);
            Box(new Rect(r.x, r.y + t, t, r.height - 2 * t), c);
            Box(new Rect(r.xMax - t, r.y + t, t, r.height - 2 * t), c);
        }

        static void Label(Rect r, string text, GUIStyle style, Color color)
        {
            var o = style.normal.textColor;
            style.normal.textColor = GuiGamma.C(color);
            GUI.Label(new Rect(Mathf.Round(r.x), Mathf.Round(r.y), Mathf.Round(r.width), Mathf.Round(r.height)), text, style);
            style.normal.textColor = o;
        }

        static string Hex(Color c) => GuiGamma.Hex(c);

        void OnGUI()
        {
            if (!Open || interactor == null || !interactor.isLocalPlayer) return;
            float ui = Mathf.Clamp(Screen.height / 1080f, 0.75f, 1.6f);
            Styles(ui);
            if (Event.current.type == EventType.Layout) BuildRows();

            if (Event.current.type == EventType.Repaint) openAnim = Mathf.MoveTowards(openAnim, 1f, Time.unscaledDeltaTime * 7f);
            float a = 1f - Mathf.Pow(1f - openAnim, 3f);   // ease-out
            var oldColor = GUI.color;
            GUI.color = new Color(1f, 1f, 1f, a);

            float w = Screen.width, h = Screen.height;
            Box(new Rect(0, 0, w, h), new Color(0f, 0f, 0f, 0.35f));   // dim the game behind the panel

            int n = Mathf.Max(1, rows.Count);
            float pad = 22f * ui, headerH = 60f * ui, footerH = 40f * ui, gap = 14f * ui;
            float cardW = 228f * ui, cardH = 300f * ui;
            float winW = Mathf.Min(n * cardW + (n - 1) * gap + pad * 2, w - 40f);
            cardW = (winW - pad * 2 - (n - 1) * gap) / n;
            float winH = headerH + pad + cardH + pad * 0.6f + footerH;
            Rect win = new Rect((w - winW) / 2f, (h - winH) / 2f + (1f - a) * 16f * ui, winW, winH);

            Box(new Rect(win.x, win.y + 6f * ui, win.width, win.height), new Color(0f, 0f, 0f, 0.35f));   // drop shadow
            Box(win, WindowBg);

            // Header: title, team money, close.
            Label(new Rect(win.x + pad, win.y, win.width * 0.6f, headerH), "Team Upgrades", sTitle, Text);
            float closeS = 34f * ui;
            var bank = GiantWineBottleController.Instance;
            Label(new Rect(win.x, win.y, win.width - pad - closeS - 14f * ui, headerH),
                  bank != null ? GiantWineBottleController.FormatMoney(bank.Money) : "", sMoney, Gold);
            if (GUI.Button(new Rect(win.xMax - pad - closeS, win.y + (headerH - closeS) / 2f, closeS, closeS), "X", sClose))
            {
                GUI.color = oldColor;
                SetOpen(false);
                return;
            }
            Box(new Rect(win.x + pad, win.y + headerH - 1f, win.width - pad * 2, 1f), Line);

            // Cards.
            int hovered = -1;
            Vector2 mouse = Event.current.mousePosition;
            for (int i = 0; i < rows.Count; i++)
            {
                Rect card = new Rect(win.x + pad + i * (cardW + gap), win.y + headerH + pad, cardW, cardH);
                if (card.Contains(mouse)) hovered = i;
                DrawCard(i, rows[i], card, ui, hovered == i);
            }

            // Footer: purchase result, else the hovered card's description, else what the team pays with.
            Rect foot = new Rect(win.x + pad, win.yMax - footerH, win.width - pad * 2, footerH);
            float mAge = Time.unscaledTime - messageTime;
            string footText; Color footColor;
            if (message != null && mAge < 3f) { footText = message; footColor = messageOk ? Good : Bad; }
            else if (hovered >= 0 && rows[hovered].level < rows[hovered].maxLevel && !CanAfford(rows[hovered].cost))
            {
                footText = $"Need {GiantWineBottleController.FormatMoney(rows[hovered].cost - (bank != null ? bank.Money : 0))} more team money for {rows[hovered].title}.";
                footColor = Bad;
            }
            else if (hovered >= 0) { footText = rows[hovered].description; footColor = Text; }
            else { footText = "Paid from the team money. Every player gets them."; footColor = Muted; }
            Label(new Rect(foot.x, foot.y, foot.width - 250f * ui, foot.height), footText, sBody, footColor);
            Label(foot, $"<color=#{Hex(Gold)}>[1] [2] [3]</color> buy    <color=#{Hex(Gold)}>[Tab]</color> close", RichHint(), Muted);

            GUI.color = oldColor;
        }

        GUIStyle richHint;
        GUIStyle RichHint()
        {
            if (richHint == null) richHint = new GUIStyle(sHint) { richText = true };
            richHint.fontSize = sHint.fontSize;
            return richHint;
        }

        void DrawCard(int index, Row r, Rect rect, float ui, bool hover)
        {
            bool max = r.level >= r.maxLevel;
            bool afford = max || CanAfford(r.cost);
            float pad = 14f * ui;

            Box(rect, hover ? CardHover : CardBg);
            float flash = index == flashCard ? Mathf.Clamp01(1f - (Time.unscaledTime - flashAt) / 0.6f) : 0f;
            Frame(rect, 1f, Color.Lerp(hover ? new Color(1f, 0.86f, 0.55f, 0.35f) : Line, Gold, flash));

            // Key hint (top-left).
            Rect key = new Rect(rect.x + 10f * ui, rect.y + 10f * ui, 22f * ui, 22f * ui);
            Frame(key, 1f, new Color(1f, 0.86f, 0.55f, 0.4f));
            Label(key, (index + 1).ToString(), sKey, Gold);

            // Icon (or the first letter until one is assigned).
            float iconS = 92f * ui;
            Rect icon = new Rect(rect.center.x - iconS / 2f, rect.y + 24f * ui, iconS, iconS);
            if (r.icon != null) GUI.DrawTexture(icon, GuiGamma.Tex(r.icon), ScaleMode.ScaleToFit, true);
            else Label(icon, string.IsNullOrEmpty(r.title) ? "?" : r.title.Substring(0, 1).ToUpperInvariant(), sIcon, max ? Muted : Gold);

            // Title + level pips.
            float y = icon.yMax + 8f * ui;
            Label(new Rect(rect.x, y, rect.width, 26f * ui), r.title, sCardTitle, Text);
            y += 30f * ui;
            float pip = 22f * ui, pipH = 6f * ui, pipGap = 5f * ui;
            float pipsW = r.maxLevel * pip + (r.maxLevel - 1) * pipGap;
            for (int d = 0; d < r.maxLevel; d++)
                Box(new Rect(rect.center.x - pipsW / 2f + d * (pip + pipGap), y, pip, pipH), d < r.level ? Gold : new Color(1f, 1f, 1f, 0.12f));
            y += pipH + 14f * ui;

            // Current → next values.
            float lineH = 22f * ui;
            Rect statsArea = new Rect(rect.x + pad, y, rect.width - pad * 2, lineH);
            foreach (var s in r.stats)
            {
                Label(statsArea, s.label, sStatLabel, Muted);
                string val = s.next != null ? $"{s.now}  <color=#{Hex(Muted)}>→</color>  <color=#{Hex(Good)}><b>{s.next}</b></color>" : $"<b>{s.now}</b>";
                Label(statsArea, val, sStatValue, Text);
                statsArea.y += lineH;
            }

            // Buy button: price, max, or how much is missing.
            float btnH = 42f * ui;
            Rect btn = new Rect(rect.x + pad, rect.yMax - pad - btnH, rect.width - pad * 2, btnH);
            if (max)
            {
                Box(btn, new Color(1f, 1f, 1f, 0.04f));
                Label(btn, "Max level", sButtonLabel, Good);
            }
            else if (!afford)
            {
                // Same label as the buyable button, greyed out, with the price in red. How much is missing shows
                // in the footer on hover, so the button never repeats the same number twice.
                Box(btn, new Color(1f, 1f, 1f, 0.04f));
                Frame(btn, 1f, new Color(1f, 1f, 1f, 0.08f));
                Label(btn, $"Upgrade   <color=#{Hex(Bad)}>{GiantWineBottleController.FormatMoney(r.cost)}</color>", sButtonLabel, Muted);
            }
            else if (GUI.Button(btn, $"Upgrade   {GiantWineBottleController.FormatMoney(r.cost)}", sButton))
                TryBuy(index);
        }
    }
}
