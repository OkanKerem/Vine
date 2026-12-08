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
    ///  [Tab]                                team upgrades: four cards (speed, jump, bucket, thirst), bought with a
    ///                                       click or with [1]–[4]. [Tab] / [Esc] / ✕ closes.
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
        // Ink on the parchment of the vineyard UI kit (WineUI).
        static readonly Color Line = new Color(WineUI.Beige.r, WineUI.Beige.g, WineUI.Beige.b, 0.9f);
        static readonly Color Gold = WineUI.Wine;
        static readonly Color Text = WineUI.Ink;
        static readonly Color Muted = WineUI.InkSoft;
        static readonly Color Good = WineUI.LeafDark;
        static readonly Color Bad = WineUI.Bad;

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

            if (UiFocus.Frozen) { HoldProgress = 0f; return; }   // fishing: no panel, no machine upgrades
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
            foreach (TeamUpgrade u in new[] { TeamUpgrade.Speed, TeamUpgrade.Jump, TeamUpgrade.Bucket, TeamUpgrade.Thirst })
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
                    case TeamUpgrade.Thirst:
                        r.stats.Add(new UpgradeStat("Max / villager", max ? $"{Mathf.RoundToInt(now)} L" : $"{Mathf.RoundToInt(now)}", max ? null : $"{Mathf.RoundToInt(next)} L"));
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

        // ------------------------------------------------------------------ scene UI (GameUI canvas)

        void LateUpdate()
        {
            var ui = GameUI.Instance;
            if (ui == null || ui.upgrades == null || ui.upgrades.root == null || interactor == null || !interactor.isLocalPlayer) return;
            var u = ui.upgrades;
            GameUI.Show(u.root, Open);
            if (!Open) return;
            openAnim = Mathf.MoveTowards(openAnim, 1f, Time.unscaledDeltaTime * 7f);
            float a = 1f - Mathf.Pow(1f - openAnim, 3f);
            if (u.group) u.group.alpha = a;
            GameUI.OnClickOnce(u.close, () => SetOpen(false));

            var bank = GiantWineBottleController.Instance;
            GameUI.Set(u.money, bank != null ? GiantWineBottleController.FormatMoney(bank.Money) : "0");

            BuildRows();
            var cards = ui.Cards(rows.Count);
            int hovered = -1;
            for (int i = 0; i < rows.Count && i < cards.Count; i++)
            {
                var r = rows[i];
                var c = cards[i];
                int index = i;
                GameUI.OnClickOnce(c.buy?.button, () => TryBuy(index));
                if (c.buy?.button != null && IsHovered(c.root)) hovered = i;
                bool max = r.level >= r.maxLevel;
                bool afford = max || CanAfford(r.cost);
                GameUI.Set(c.key, (i + 1).ToString());
                if (c.icon)
                {
                    c.icon.sprite = r.icon != null ? IconSprite(r.icon) : null;
                    GameUI.Show(c.icon.gameObject, r.icon != null);
                }
                GameUI.Set(c.letter, r.icon == null && !string.IsNullOrEmpty(r.title) ? r.title.Substring(0, 1).ToUpperInvariant() : null);
                GameUI.Set(c.title, r.title);
                for (int d = 0; d < c.pips.Length; d++)
                {
                    if (!c.pips[d]) continue;
                    GameUI.Show(c.pips[d].gameObject, d < r.maxLevel);
                    c.pips[d].color = d < r.level ? Good : new Color(0.36f, 0.22f, 0.1f, 0.2f);
                }
                var sb = new System.Text.StringBuilder();
                foreach (var st in r.stats)
                {
                    if (sb.Length > 0) sb.Append('\n');
                    sb.Append(st.label).Append("   ").Append(st.now);
                    if (st.next != null) sb.Append("  →  <color=#").Append(GameUI.Hex(Good)).Append("><b>").Append(st.next).Append("</b></color>");
                }
                GameUI.Set(c.stats, sb.ToString());
                GameUI.Set(c.warning, !max && !afford ? "Not enough money" : null);
                string label = max ? "MAX" : $"Upgrade   {GiantWineBottleController.FormatMoney(r.cost)}";
                ui.Style(c.buy, max ? GameUI.Kind.Green : GameUI.Kind.Red, !max && afford, label);
                if (max && c.buy?.image) { c.buy.image.sprite = ui.buttonGreen; c.buy.label.color = WineUI.Cream; }
                float flash = i == flashCard ? Mathf.Clamp01(1f - (Time.unscaledTime - flashAt) / 0.6f) : 0f;
                if (c.flash) c.flash.color = new Color(WineUI.Leaf.r, WineUI.Leaf.g, WineUI.Leaf.b, 0.3f * flash);
            }

            // Footer: purchase result, else the hovered card's description, else what the team pays with.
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
            GameUI.Set(u.footer, footText, footColor);
        }

        static bool IsHovered(GameObject go)
        {
            var m = Mouse.current;
            if (go == null || m == null) return false;
            var rt = go.transform as RectTransform;
            return rt != null && RectTransformUtility.RectangleContainsScreenPoint(rt, m.position.ReadValue(), null);
        }

        static readonly Dictionary<Texture2D, Sprite> iconSprites = new Dictionary<Texture2D, Sprite>();
        static Sprite IconSprite(Texture2D t)
        {
            if (iconSprites.TryGetValue(t, out var s) && s) return s;
            s = Sprite.Create(t, new Rect(0, 0, t.width, t.height), new Vector2(0.5f, 0.5f), 100f);
            iconSprites[t] = s;
            return s;
        }

        void OnGUI()
        {
            if (!Open || interactor == null || !interactor.isLocalPlayer || GameUI.Instance != null) return;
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
            float winH = 6f * ui + headerH + pad + cardH + pad * 0.6f + footerH + 14f;
            Rect win = new Rect((w - winW) / 2f, (h - winH) / 2f + (1f - a) * 16f * ui, winW, winH);

            WineUI.Shadow(win, a);
            WineUI.PanelBig(win);

            // Header: title, team money, close.
            Label(new Rect(win.x + 104f, win.y + 6f * ui, win.width * 0.6f, headerH), "Team Upgrades", sTitle, Text);
            float closeS = 34f * ui;
            var bank = GiantWineBottleController.Instance;
            float pillW = 170f * ui, pillH = 44f;
            WineUI.CoinPill(new Rect(win.xMax - pad - closeS - 14f * ui - pillW, win.y + 6f * ui + (headerH - pillH) / 2f, pillW, pillH),
                            bank != null ? GiantWineBottleController.FormatMoney(bank.Money) : "0", Mathf.RoundToInt(20 * ui));
            if (WineUI.Close(new Rect(win.xMax - pad - closeS, win.y + 6f * ui + (headerH - closeS) / 2f, closeS, closeS)))
            {
                GUI.color = oldColor;
                SetOpen(false);
                return;
            }
            Box(new Rect(win.x + pad, win.y + 6f * ui + headerH - 1f, win.width - pad * 2, 1f), Line);

            // Cards.
            int hovered = -1;
            Vector2 mouse = Event.current.mousePosition;
            for (int i = 0; i < rows.Count; i++)
            {
                Rect card = new Rect(win.x + pad + i * (cardW + gap), win.y + 6f * ui + headerH + pad, cardW, cardH);
                if (card.Contains(mouse)) hovered = i;
                DrawCard(i, rows[i], card, ui, hovered == i);
            }

            // Footer: purchase result, else the hovered card's description, else what the team pays with.
            Rect foot = new Rect(win.x + pad + 8f, win.yMax - footerH - 14f, win.width - pad * 2 - 70f, footerH);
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
            Label(foot, $"<color=#{Hex(Gold)}>[1]–[4]</color> buy    <color=#{Hex(Gold)}>[Tab]</color> close", RichHint(), Muted);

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

            float flash = index == flashCard ? Mathf.Clamp01(1f - (Time.unscaledTime - flashAt) / 0.6f) : 0f;
            WineUI.Sliced(rect, "BtnCream", hover ? new Color(1.06f, 1.04f, 1f, 1f) : Color.white);
            if (flash > 0f) Box(new Rect(rect.x + 6, rect.y + 6, rect.width - 12, rect.height - 12), new Color(0.33f, 0.47f, 0.14f, 0.3f * flash));

            // Key hint (top-left).
            Rect key = new Rect(rect.x + 12f * ui, rect.y + 12f * ui, 22f * ui, 22f * ui);
            Box(key, new Color(0.36f, 0.22f, 0.1f, 0.85f));
            Label(key, (index + 1).ToString(), sKey, WineUI.Cream);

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
                Box(new Rect(rect.center.x - pipsW / 2f + d * (pip + pipGap), y, pip, pipH), d < r.level ? Good : new Color(0.36f, 0.22f, 0.1f, 0.2f));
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
            int fs = Mathf.RoundToInt(16 * ui);
            if (max) { WineUI.Box(new Rect(btn.x, btn.y, btn.width, btn.height), new Color(WineUI.Leaf.r, WineUI.Leaf.g, WineUI.Leaf.b, 0.15f)); Label(btn, "MAX", sButtonLabel, Good); }
            // Can't afford: disabled with the price; "Not enough money" (and how much is missing) under it / in the footer.
            else if (!afford)
            {
                WineUI.Button(btn, $"Upgrade   {GiantWineBottleController.FormatMoney(r.cost)}", WineUI.Btn.Grey, false, null, null, fs);
                Label(new Rect(btn.x, btn.y - 22f * ui, btn.width, 20f * ui), "Not enough money", sStatLabel, Bad);
            }
            else if (WineUI.Button(btn, $"Upgrade   {GiantWineBottleController.FormatMoney(r.cost)}", WineUI.Btn.Red, true, null, null, fs))
                TryBuy(index);
        }
    }
}
