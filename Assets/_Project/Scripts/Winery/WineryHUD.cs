using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using Vineyard.UI;

namespace Vineyard.Winery
{
    /// <summary>
    /// Compact gameplay HUD for the local player (IMGUI, like the existing connection panel):
    /// crosshair, interaction prompt with status / progress, bucket contents, feedback messages and
    /// floating "+8 Grapes" texts. Draws nothing for remote players.
    /// </summary>
    [RequireComponent(typeof(PlayerInteractor))]
    public class WineryHUD : MonoBehaviour
    {
        PlayerInteractor interactor;
        PlayerBucket bucket;
        Vineyard.Building.PlayerBuilder builder;
        Vineyard.Fishing.PlayerRod rod;
        Vineyard.Guard.PlayerWeapon weapon;
        Vineyard.Upgrades.UpgradeMenu menu;

        [Tooltip("Optional hand-slot icon (transparent PNG). Without one a drawn placeholder is shown.")]
        public Texture2D bucketIcon;
        [Tooltip("Optional hand-slot icon (transparent PNG). Without one a drawn placeholder is shown.")]
        public Texture2D hammerIcon;
        [Tooltip("Hand-slot icon for the fishing rod (Tools > Vineyard > Setup Fishing renders one).")]
        public Texture2D rodIcon;
        [Tooltip("Hand-slot icons for the guard weapons (Tools > Vineyard > Setup Vineyard Guard renders them).")]
        public Texture2D clubIcon;
        public Texture2D slingshotIcon;

        struct Floater { public Vector3 pos; public string text; public float time; }
        readonly List<Floater> floaters = new List<Floater>();

        GUIStyle title, body, small, center, right, floatStyle;
        Texture2D white;
        float bucketPulse, moneyPulse;
        int lastAmount = -1;
        double lastMoney = -1;
        Text goalTitleText;   // the goal card title (festival / Grand Bottle), found once
        Camera playerCam;
        readonly OnboardingHints hints = new OnboardingHints();
        GUIStyle hintStyle, hintLabel;

        static readonly Color Panel = new Color(0.08f, 0.06f, 0.05f, 0.62f);
        static readonly Color Gold = new Color(1f, 0.86f, 0.55f);

        void Awake()
        {
            interactor = GetComponent<PlayerInteractor>();
            bucket = GetComponent<PlayerBucket>();
            builder = GetComponent<Vineyard.Building.PlayerBuilder>();
            rod = GetComponent<Vineyard.Fishing.PlayerRod>();
            weapon = GetComponent<Vineyard.Guard.PlayerWeapon>();
            interactor.FloatingText += (p, t) => floaters.Add(new Floater { pos = p, text = t, time = Time.unscaledTime });
        }

        void Update()
        {
            if (interactor != null && interactor.isLocalPlayer) hints.Tick(interactor, bucket);
        }

        // ------------------------------------------------------------------ scene UI (GameUI canvas)

        void LateUpdate()
        {
            var ui = GameUI.Instance;
            if (ui == null || interactor == null || !interactor.isLocalPlayer) return;
            PushUI(ui);
        }

        void PushUI(GameUI ui)
        {
            var prompt = interactor.CurrentPrompt;
            bool hasTarget = interactor.Current != null;
            if (menu == null) menu = GetComponent<Vineyard.Upgrades.UpgradeMenu>();
            bool menuOpen = menu != null && menu.Open;

            // Crosshair dot.
            if (ui.crosshair)
            {
                GameUI.Show(ui.crosshair.gameObject, !UiFocus.Modal);
                float cs = hasTarget ? (prompt.actionable ? 9f : 7f) : 5f;
                ui.crosshair.rectTransform.sizeDelta = new Vector2(cs, cs);
                ui.crosshair.color = hasTarget && prompt.actionable ? WineUI.Cream : new Color(1f, 1f, 1f, 0.8f);
            }

            // Prompt.
            bool showPrompt = hasTarget && !UiFocus.Modal;
            var p = ui.prompt;
            GameUI.Show(p.root, showPrompt);
            if (showPrompt)
            {
                GameUI.Set(p.title, prompt.title);
                // Light text straight over the world (no panel).
                GameUI.Set(p.action, prompt.actionable ? $"<color=#FFD98A><b>[LMB]</b></color>  {prompt.action}" : prompt.blockReason,
                           prompt.actionable ? new Color(0.98f, 0.96f, 0.92f) : new Color(1f, 0.55f, 0.45f));
                GameUI.Set(p.status, prompt.status);
                bool bar = prompt.progress >= 0f;
                if (p.bar.root) GameUI.Show(p.bar.root.parent.gameObject, bar);
                if (bar) p.bar.Set(prompt.progress);
            }

            // Machine upgrade chip.
            var up = showPrompt ? interactor.AimedUpgradeable : null;
            GameUI.Show(ui.chip.root, up != null);
            if (up != null) PushChip(ui.chip, up);

            // Hand, money, goal.
            // Only what is held: an empty hand shows nothing.
            bool holding = bucket != null && (bucket.HasBucket || (builder != null && builder.HasHammer) || (rod != null && rod.HasRod) || (weapon != null && weapon.HasWeapon));
            GameUI.Show(ui.hand.root, holding && !menuOpen && !(builder != null && builder.HasHammer && builder.BuildMode));
            GameUI.Show(ui.buildHint ? ui.buildHint.gameObject : null, builder != null && builder.HasHammer && builder.BuildMode);
            if (ui.hand.root && ui.hand.root.activeSelf) PushHand(ui.hand, ui);

            var bottle = GiantWineBottleController.Instance;
            GameUI.Show(ui.money.root, bottle != null);
            GameUI.Show(ui.goal.root, bottle != null);
            if (bottle != null)
            {
                double m = bottle.Money;
                if (m != lastMoney) { if (lastMoney >= 0) moneyPulse = 1f; lastMoney = m; }
                moneyPulse = Mathf.MoveTowards(moneyPulse, 0f, Time.unscaledDeltaTime * 2f);
                GameUI.Set(ui.money.value, GiantWineBottleController.FormatMoney(m));
                ui.money.value.transform.localScale = Vector3.one * (1f + moneyPulse * 0.18f);
                // Under the connection panel (IMGUI, screen pixels) when it is there.
                var mrt = (RectTransform)ui.money.root.transform;
                var canvas = ui.GetComponent<Canvas>();
                float scale = canvas ? Mathf.Max(0.01f, canvas.scaleFactor) : 1f;
                mrt.anchoredPosition = new Vector2(mrt.anchoredPosition.x, -Mathf.Max(20f, Vineyard.UI.ConnectionUI.PanelBottom / scale + 10f));
                // Harvest Festival goal until it is held, then the bottle level (GiantWineBottleController.Festival.cs).
                bottle.GoalCard(out string goalTitle, out string goalValue, out float goalFill);
                if (goalTitleText == null && ui.goal.root)
                {
                    var tt = ui.goal.root.transform.Find("Title");
                    goalTitleText = tt ? tt.GetComponent<Text>() : null;
                }
                GameUI.Set(goalTitleText, goalTitle);
                GameUI.Set(ui.goal.value, goalValue);
                ui.goal.bar.Set(goalFill);
            }

            // Tip.
            float now = Time.unscaledTime;
            GameUI.Show(ui.tip.root.gameObject, hints.Visible);
            if (hints.Visible)
            {
                float age = now - hints.ShownAt;
                ui.tip.root.alpha = Mathf.Clamp01(age / 0.25f) * Mathf.Clamp01((OnboardingHints.Duration - age) / 0.6f);
                GameUI.Set(ui.tip.text, hints.Text);
                if (ui.tip.timer) ui.tip.timer.fillAmount = Mathf.Clamp01(1f - age / OnboardingHints.Duration);
            }

            // Floating texts.
            floaters.RemoveAll(f => now - f.time > 1.6f);
            if (playerCam == null) playerCam = GetComponentInChildren<Camera>();
            var cam = playerCam != null && playerCam.enabled ? playerCam : Camera.main;
            ui.BeginFloaters();
            foreach (var f in floaters)
            {
                float age = now - f.time;
                Color c = f.text.StartsWith("-") ? new Color(1f, 0.85f, 0.6f) : new Color(0.8f, 1f, 0.6f);
                c.a = Mathf.Clamp01((1.6f - age) / 0.5f);
                ui.Floater(cam, f.pos + Vector3.up * age * 0.6f, f.text, c);
            }
            ui.EndFloaters();

            // Name / drink tag over the villager under the crosshair.
            Vineyard.NPC.VillagerTag.Push(ui, cam, !UiFocus.Modal && !hasTarget);
        }

        void PushChip(GameUI.ChipRefs c, IUpgradeable up)
        {
            float now = Time.unscaledTime;
            int max = up.MaxUpgradeLevel, lvl = up.UpgradeLevel;
            bool maxed = lvl >= max;
            var bank = GiantWineBottleController.Instance;
            bool afford = maxed || (bank != null && bank.Money + 1e-6 >= up.NextUpgradeCost);
            float hold = menu != null ? menu.HoldProgress : 0f;
            float denied = menu != null ? Mathf.Clamp01(1f - (now - menu.DeniedAt) / 0.45f) : 0f;
            float bought = menu != null ? Mathf.Clamp01(1f - (now - menu.BoughtAt) / 0.5f) : 0f;
            string delta = null;
            if (!maxed && up.UpgradeStats != null)
                foreach (var st in up.UpgradeStats)
                    if (st.next != null) { delta = $"{st.label}  {st.now}  →  <color=#{GameUI.Hex(WineUI.LeafDark)}><b>{st.next}</b></color>"; break; }
            var le = c.root.GetComponent<LayoutElement>();
            if (le) le.preferredHeight = le.minHeight = delta != null ? 70f : 46f;
            c.root.transform.localPosition = new Vector3(Mathf.Sin(now * 70f) * 6f * denied, c.root.transform.localPosition.y, 0f);
            if (c.hold) { c.hold.fillAmount = Mathf.Max(hold, bought); }
            GameUI.Set(c.key, maxed ? "" : afford ? "Hold <b>[U]</b>" : "<b>[U]</b>");
            for (int i = 0; i < c.pips.Length; i++)
            {
                if (!c.pips[i]) continue;
                GameUI.Show(c.pips[i].gameObject, i < max);
                c.pips[i].color = i < lvl ? WineUI.Leaf : new Color(0.36f, 0.22f, 0.1f, 0.25f);
            }
            GameUI.Set(c.price, maxed ? "<b>MAX</b>" : $"<b>{GiantWineBottleController.FormatMoney(up.NextUpgradeCost)}</b>",
                       maxed ? WineUI.LeafDark : afford ? WineUI.Ink : WineUI.Bad);
            GameUI.Set(c.delta, delta);
        }

        void PushHand(GameUI.HandRefs hd, GameUI ui)
        {
            bool hammer = builder != null && builder.HasHammer;
            if (bucket.Amount != lastAmount) { if (lastAmount >= 0) bucketPulse = 1f; lastAmount = bucket.Amount; }
            bucketPulse = Mathf.MoveTowards(bucketPulse, 0f, Time.unscaledDeltaTime * 2.5f);
            var t = bucket.Type;
            bool rodHeld = !hammer && rod != null && rod.HasRod;
            var weaponHeld = !hammer && !rodHeld && weapon != null ? weapon.Held : Vineyard.Guard.WeaponKind.None;
            bool armed = weaponHeld != Vineyard.Guard.WeaponKind.None;
            bool hasBucket = !hammer && !rodHeld && !armed && bucket.HasBucket;

            string name, detail = null, keys = null;
            Color nameColor = WineUI.Ink;
            Texture2D tex = null;
            if (hammer) { name = "Hammer"; keys = "<b>[B]</b> Build    <b>[Q]</b> Put down"; tex = hammerIcon; }
            else if (rodHeld) { name = "Fishing Rod"; detail = "Click the stream to fish"; keys = "<b>[Q]</b> Put down"; tex = rodIcon; }
            else if (armed) WeaponCard(weaponHeld, out name, out detail, out keys, out tex);
            else if (hasBucket)
            {
                name = t == ResourceType.Empty ? "Empty bucket" : bucket.ContentsLabel;
                nameColor = t == ResourceType.Wine ? WineUI.Wine : WineUI.Ink;
                tex = bucketIcon;
                if (!bucket.IsPouring)
                    keys = (bucket.Drink != null && bucket.Amount > 0 ? "<b>[F]</b> Drink    " : "")
                         + (bucket.Amount > 0 ? "<b>[G]</b> Empty    " : "") + "<b>[Q]</b> Put down";
            }
            else { name = "Empty hand"; nameColor = WineUI.InkSoft; detail = "Click a bucket, hammer or rod"; }

            if (hd.icon)
            {
                hd.icon.sprite = tex != null ? IconSprite(tex) : ui.iconBucket;
                hd.icon.color = hammer || rodHeld || armed || hasBucket ? Color.white : new Color(1f, 1f, 1f, 0.25f);
                hd.icon.transform.localScale = Vector3.one * (1f + bucketPulse * 0.08f);
            }
            GameUI.Set(hd.name, name, nameColor);
            GameUI.Set(hd.amount, hasBucket ? $"{bucket.Amount} / {bucket.Capacity}{(t.IsLiquid() ? " L" : "")}" : null);
            // The slingshot's pull shows in the bar while drawing.
            bool pullBar = weaponHeld == Vineyard.Guard.WeaponKind.Slingshot && weapon.Pull > 0f;
            if (hd.bar.root) GameUI.Show(hd.bar.root.gameObject, hasBucket || pullBar);
            if (hasBucket) hd.bar.Set(bucket.Fill, t == ResourceType.Wine ? ui.barFillWine : ui.barFill);
            else if (pullBar) hd.bar.Set(weapon.Pull, ui.barFillWine);
            GameUI.Set(hd.detail, hasBucket || pullBar ? null : detail);
            GameUI.Set(hd.keys, keys);
        }

        /// <summary>Hand-slot text for the club / slingshot.</summary>
        void WeaponCard(Vineyard.Guard.WeaponKind k, out string name, out string detail, out string keys, out Texture2D tex)
        {
            name = Vineyard.Guard.WeaponTable.Name(k);
            if (k == Vineyard.Guard.WeaponKind.Club)
            {
                detail = "Chase thieves off the vines";
                keys = "<b>[LMB]</b> Swing    <b>[Q]</b> Put down";
                tex = clubIcon;
            }
            else
            {
                detail = "Hit thieves from afar";
                keys = "Hold <b>[LMB]</b> pull, let go: shoot    <b>[Q]</b> Put down";
                tex = slingshotIcon;
            }
        }

        static readonly Dictionary<Texture2D, Sprite> iconSprites = new Dictionary<Texture2D, Sprite>();

        /// <summary>A sprite for one of the hand icons (assigned as textures on the player prefab).</summary>
        static Sprite IconSprite(Texture2D t)
        {
            if (iconSprites.TryGetValue(t, out var s) && s) return s;
            s = Sprite.Create(t, new Rect(0, 0, t.width, t.height), new Vector2(0.5f, 0.5f), 100f);
            s.name = t.name;
            iconSprites[t] = s;
            return s;
        }

        static Color ColorOf(ResourceType t)
        {
            switch (t)
            {
                case ResourceType.Grapes: return new Color(0.72f, 0.45f, 0.95f);
                case ResourceType.GrapeJuice: return new Color(0.85f, 0.45f, 0.85f);
                case ResourceType.Wine: return new Color(0.95f, 0.35f, 0.4f);
                case ResourceType.Water: return new Color(0.55f, 0.78f, 0.95f);
                default: return new Color(0.8f, 0.8f, 0.8f);
            }
        }

        void Styles()
        {
            if (white != null) return;
            white = Texture2D.whiteTexture;
            title = new GUIStyle(GUI.skin.label) { fontSize = 18, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter, richText = true };
            body = new GUIStyle(GUI.skin.label) { fontSize = 15, alignment = TextAnchor.MiddleCenter, richText = true };
            small = new GUIStyle(GUI.skin.label) { fontSize = 13, alignment = TextAnchor.MiddleCenter, richText = true };
            center = new GUIStyle(GUI.skin.label) { fontSize = 14, alignment = TextAnchor.MiddleLeft, richText = true };
            right = new GUIStyle(GUI.skin.label) { fontSize = 13, alignment = TextAnchor.MiddleRight, richText = true };
            floatStyle = new GUIStyle(GUI.skin.label) { fontSize = 22, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
            hintStyle = new GUIStyle(GUI.skin.label) { fontSize = 16, alignment = TextAnchor.UpperLeft, wordWrap = true, richText = false };
            hintLabel = new GUIStyle(GUI.skin.label) { fontSize = 11, fontStyle = FontStyle.Bold, alignment = TextAnchor.UpperLeft };
        }

        void Box(Rect r, Color c) { var old = GUI.color; GUI.color = Vineyard.UI.GuiGamma.C(c); GUI.DrawTexture(r, white); GUI.color = old; }

        static readonly System.Text.RegularExpressions.Regex ColorTags =
            new System.Text.RegularExpressions.Regex("</?color[^>]*>", System.Text.RegularExpressions.RegexOptions.Compiled);

        /// <summary>Rect on whole pixels: text drawn at half-pixel positions is resampled and looks blurry.</summary>
        static Rect Snap(Rect r) => new Rect(Mathf.Round(r.x), Mathf.Round(r.y), Mathf.Round(r.width), Mathf.Round(r.height));

        void Shadowed(Rect r, string text, GUIStyle style, Color color)
        {
            var old = GUI.color;
            r = Snap(r);
            // Shadow: 1 px down-right, colour tags removed so coloured words don't get a coloured ghost copy.
            GUI.color = new Color(0f, 0f, 0f, color.a * 0.6f);
            GUI.Label(new Rect(r.x + 1f, r.y + 1f, r.width, r.height), style.richText ? ColorTags.Replace(text, "") : text, style);
            GUI.color = Vineyard.UI.GuiGamma.C(color);
            GUI.Label(r, style.richText ? Vineyard.UI.GuiGamma.Rich(text) : text, style);
            GUI.color = old;
        }

        void Bar(Rect r, float t, Color fill)
        {
            Box(r, new Color(0f, 0f, 0f, 0.55f));
            Box(new Rect(r.x + 2, r.y + 2, (r.width - 4) * Mathf.Clamp01(t), r.height - 4), fill);
        }

        void OnGUI()
        {
            if (interactor == null || !interactor.isLocalPlayer || GameUI.Instance != null) return;   // the scene UI draws instead
            Styles();
            float w = Screen.width, h = Screen.height;
            var prompt = interactor.CurrentPrompt;
            bool hasTarget = interactor.Current != null;

            float k = WineUI.Scale;

            // Crosshair: a small dot, a little bigger when something is clickable.
            float cs = (hasTarget ? (prompt.actionable ? 7f : 5f) : 4f) * k;
            Color cc = hasTarget && prompt.actionable ? WineUI.Cream : new Color(1f, 1f, 1f, 0.8f);
            Box(new Rect(w / 2 - cs / 2 - 1, h / 2 - cs / 2 - 1, cs + 2, cs + 2), new Color(0, 0, 0, 0.45f));
            Box(new Rect(w / 2 - cs / 2, h / 2 - cs / 2, cs, cs), cc);

            // Interaction prompt under the crosshair: a small cream card, only while something is aimed at.
            if (hasTarget && !UiFocus.Modal)
            {
                bool bar = prompt.progress >= 0f;
                bool status = !string.IsNullOrEmpty(prompt.status);
                string action = prompt.actionable ? $"<color=#{GuiGamma.Hex(WineUI.Wine)}><b>[LMB]</b></color>  {prompt.action}" : prompt.blockReason;
                float pw = 420f * k, y = h / 2 + 30f * k;
                float ph = (14f + 26f + 26f + (status ? 22f : 0f) + (bar ? 24f : 0f) + 10f) * k;
                Rect pr = new Rect(w / 2 - pw / 2, y, pw, ph);
                WineUI.Shadow(pr);
                WineUI.Card(pr);
                float ty = y + 12f * k;
                WineUI.Text(new Rect(pr.x + 20, ty, pw - 40, 26 * k), prompt.title, WineUI.Ink, WineUI.Font(22), FontStyle.Bold, TextAnchor.MiddleCenter);
                ty += 26f * k;
                WineUI.Text(new Rect(pr.x + 20, ty, pw - 40, 26 * k), action, prompt.actionable ? WineUI.Ink : WineUI.Bad, WineUI.Font(19), FontStyle.Normal, TextAnchor.MiddleCenter);
                ty += 26f * k;
                if (status) { WineUI.Text(new Rect(pr.x + 20, ty, pw - 40, 22 * k), prompt.status, WineUI.InkSoft, WineUI.Font(16), FontStyle.Normal, TextAnchor.MiddleCenter); ty += 22f * k; }
                if (bar) WineUI.Bar(new Rect(pr.x + 30, ty + 4 * k, pw - 60, 14 * k), prompt.progress);

                // Upgradeable machine: "Hold [U]  ● ● ○  price", fills while U is held; next line shows what changes.
                var up = interactor.AimedUpgradeable;
                if (up != null) DrawUpgradeChip(up, w, y + ph + 6);
            }

            // Hand (bottom-left).
            if (menu == null) menu = GetComponent<Vineyard.Upgrades.UpgradeMenu>();
            if (bucket != null && (menu == null || !menu.Open)) DrawHandSlot(w, h, k);

            var bottle = GiantWineBottleController.Instance;
            if (bottle != null)
            {
                // Team money (top-left, under the connection panel).
                double m = bottle.Money;
                if (m != lastMoney) { if (lastMoney >= 0) moneyPulse = 1f; lastMoney = m; }
                moneyPulse = Mathf.MoveTowards(moneyPulse, 0f, Time.unscaledDeltaTime * 2f);
                float top = Mathf.Max(20f, Vineyard.UI.ConnectionUI.PanelBottom + 10f);
                Rect r = new Rect(20, top, 210 * k, 52 * k);
                WineUI.Shadow(r);
                WineUI.CoinPill(r, GiantWineBottleController.FormatMoney(m), WineUI.Font(24 + moneyPulse * 5));
                Shadowed(new Rect(r.x + 8, r.yMax + 4, r.width, 20 * k), "<color=#FFD98A>[Tab]</color> Upgrades", center, new Color(0.95f, 0.93f, 0.88f));

                // The Grand Bottle goal (top-right): bottle icon, litres, a thin burgundy bar.
                Rect g = new Rect(w - 20 - GoalWidth, 20, GoalWidth, GoalHeight);
                WineUI.Shadow(g);
                WineUI.Card(g);
                Rect icon = new Rect(g.x + 16 * k, g.y + 9 * k, 22 * k, g.height - 18 * k);
                WineUI.Icon(icon, "IconBottle");
                float gx = icon.xMax + 12 * k, gw = g.xMax - 18 * k - gx;
                bottle.GoalCard(out string goalTitle, out string goalValue, out float goalFill);
                WineUI.Text(new Rect(gx, g.y + 8 * k, gw, 24 * k), goalTitle, WineUI.Ink, WineUI.Font(19), FontStyle.Bold);
                WineUI.Text(new Rect(gx, g.y + 8 * k, gw, 24 * k), goalValue, WineUI.Wine, WineUI.Font(18), FontStyle.Bold, TextAnchor.MiddleRight);
                WineUI.Bar(new Rect(gx, g.y + 38 * k, gw, 14 * k), goalFill, wine: true);
            }

            float now = Time.unscaledTime;

            // One-time tip (top-centre): fades and slides in, holds, fades out.
            if (hints.Visible)
            {
                float age = now - hints.ShownAt;
                float a = Mathf.Clamp01(age / 0.25f) * Mathf.Clamp01((OnboardingHints.Duration - age) / 0.6f);
                float slide = (1f - Mathf.Clamp01(age / 0.25f)) * -10f;
                float tw = Mathf.Min(520f, w - 40f), pad = 16f;
                float textH = hintStyle.CalcHeight(new GUIContent(hints.Text), tw - pad * 2 - 4);
                textH = WineUI.TextHeight(hints.Text, tw - 90, 16);
                Rect r = new Rect(w / 2 - tw / 2, 24f + slide, tw, textH + 58f);
                var oldC = GUI.color;
                GUI.color = new Color(1f, 1f, 1f, a);
                WineUI.Shadow(r);
                WineUI.Panel(r);
                WineUI.Text(new Rect(r.x + 56, r.y + 12, tw - 90, 16), "TIP", WineUI.Wine, 12, FontStyle.Bold, TextAnchor.UpperLeft);
                WineUI.Text(new Rect(r.x + 56, r.y + 30, tw - 90, textH), hints.Text, WineUI.Ink, 16, FontStyle.Normal, TextAnchor.UpperLeft, true);
                // Thin timer line so the player knows it will go away by itself.
                float left = Mathf.Clamp01(1f - age / OnboardingHints.Duration);
                WineUI.Box(new Rect(r.x + 14, r.yMax - 14, (r.width - 28) * left, 2), new Color(WineUI.Wine.r, WineUI.Wine.g, WineUI.Wine.b, 0.45f));
                GUI.color = oldC;
            }

            // Floating texts rising from the station.
            var cam = Camera.current != null ? Camera.current : Camera.main;
            floaters.RemoveAll(f => now - f.time > 1.6f);
            if (playerCam == null) playerCam = GetComponentInChildren<Camera>();   // cached: OnGUI runs several times per frame
            if (playerCam != null && playerCam.enabled) cam = playerCam;
            if (cam != null)
                foreach (var f in floaters)
                {
                    float age = now - f.time;
                    Vector3 sp = cam.WorldToScreenPoint(f.pos + Vector3.up * age * 0.6f);
                    if (sp.z <= 0) continue;
                    Color c = f.text.StartsWith("-") ? new Color(1f, 0.85f, 0.6f) : new Color(0.8f, 1f, 0.6f);
                    c.a = Mathf.Clamp01((1.6f - age) / 0.5f);
                    Shadowed(new Rect(sp.x - 120, h - sp.y - 16, 240, 32), f.text, floatStyle, c);
                }
        }
            // ------------------------------------------------------------------ machine upgrade chip

        /// <summary>Draws the chip and returns its bottom edge.</summary>
        float DrawUpgradeChip(IUpgradeable up, float w, float top)
        {
            float now = Time.unscaledTime;
            int max = up.MaxUpgradeLevel, lvl = up.UpgradeLevel;
            bool maxed = lvl >= max;
            var bank = GiantWineBottleController.Instance;
            bool afford = maxed || (bank != null && bank.Money + 1e-6 >= up.NextUpgradeCost);
            float hold = menu != null ? menu.HoldProgress : 0f;
            float denied = menu != null ? Mathf.Clamp01(1f - (now - menu.DeniedAt) / 0.45f) : 0f;
            float bought = menu != null ? Mathf.Clamp01(1f - (now - menu.BoughtAt) / 0.5f) : 0f;

            // First stat that changes: "Tank 20 L → 30 L".
            string delta = null;
            if (!maxed && up.UpgradeStats != null)
                foreach (var st in up.UpgradeStats)
                    if (st.next != null) { delta = $"{st.label}  {st.now}  →  <color=#4E7A1E><b>{st.next}</b></color>"; break; }

            float cw = 280f, ch = delta != null ? 62f : 42f;
            float shake = Mathf.Sin(now * 70f) * 6f * denied;
            Rect ur = new Rect(w / 2 - cw / 2 + shake, top, cw, ch);
            WineUI.Card(ur);
            if (hold > 0f) WineUI.Box(new Rect(ur.x + 8, ur.y + 8, (ur.width - 16) * hold, ur.height - 16), new Color(WineUI.Leaf.r, WineUI.Leaf.g, WineUI.Leaf.b, 0.25f));
            if (bought > 0f) WineUI.Box(new Rect(ur.x + 8, ur.y + 8, ur.width - 16, ur.height - 16), new Color(WineUI.Leaf.r, WineUI.Leaf.g, WineUI.Leaf.b, 0.3f * bought));

            Rect row = new Rect(ur.x + 6, ur.y + 6, ur.width - 12, 30f);
            string key = maxed ? "" : afford ? "Hold <b>[U]</b>" : "<b>[U]</b>";
            WineUI.Text(new Rect(row.x + 14, row.y, 100, row.height), key, WineUI.Ink, 15);
            float dot = 11f, gap = 7f, dx = row.x + 112;
            for (int d = 0; d < max; d++)
            {
                Rect dr = new Rect(dx + d * (dot + gap), row.y + row.height / 2 - dot / 2, dot, dot);
                WineUI.Box(dr, new Color(0.36f, 0.22f, 0.1f, 0.45f));
                if (d < lvl) WineUI.Box(new Rect(dr.x + 2, dr.y + 2, dr.width - 4, dr.height - 4), WineUI.Leaf);
            }
            string price = maxed ? "<b>MAX</b>" : $"<b>{GiantWineBottleController.FormatMoney(up.NextUpgradeCost)}</b>";
            Color priceColor = maxed ? WineUI.Leaf : afford ? WineUI.Ink : WineUI.Bad;
            WineUI.Text(new Rect(row.x, row.y, row.width - 14, row.height), price, priceColor, 14, FontStyle.Normal, TextAnchor.MiddleRight);
            if (delta != null)
                WineUI.Text(new Rect(ur.x + 10, ur.y + 34, ur.width - 20, 20), delta, WineUI.InkSoft, 13, FontStyle.Normal, TextAnchor.MiddleCenter);
            return ur.yMax;
        }

        // ------------------------------------------------------------------ hand slot

        /// <summary>Top-right goal card size; the meters below it (drunk, fish) line up with it.</summary>
        public static float GoalWidth => 300f * WineUI.Scale;
        public static float GoalHeight => 64f * WineUI.Scale;
        /// <summary>Where the top-right column continues under the goal card.</summary>
        public static float RightColumnTop => 20f + GoalHeight + 10f;

        void DrawHandSlot(float w, float h, float k)
        {
            bool hammer = builder != null && builder.HasHammer;

            // Build mode owns the bottom-centre (block carousel): only the way out is shown.
            if (hammer && builder.BuildMode)
            {
                Shadowed(new Rect(w / 2 - 150, h - 30, 300, 22), "<color=#FFD98A>[B]</color> Exit build mode", small, new Color(0.92f, 0.9f, 0.84f));
                return;
            }

            if (bucket.Amount != lastAmount) { if (lastAmount >= 0) bucketPulse = 1f; lastAmount = bucket.Amount; }
            bucketPulse = Mathf.MoveTowards(bucketPulse, 0f, Time.unscaledDeltaTime * 2.5f);
            var t = bucket.Type;
            bool rodHeld = !hammer && rod != null && rod.HasRod;
            var weaponHeld = !hammer && !rodHeld && weapon != null ? weapon.Held : Vineyard.Guard.WeaponKind.None;
            bool armed = weaponHeld != Vineyard.Guard.WeaponKind.None;
            bool hasBucket = !hammer && !rodHeld && !armed && bucket.HasBucket;
            bool empty = !hammer && !rodHeld && !armed && !hasBucket;
            Texture2D weaponTex = null;

            string name, detail = null, keys = null;
            Color nameColor = WineUI.Ink;
            if (hammer)
            {
                name = "Hammer";
                keys = "<b>[B]</b> Build    <b>[Q]</b> Put down";
            }
            else if (rodHeld)
            {
                name = "Fishing Rod";
                detail = "Click the stream to fish";
                keys = "<b>[Q]</b> Put down";
            }
            else if (armed) WeaponCard(weaponHeld, out name, out detail, out keys, out weaponTex);
            else if (hasBucket)
            {
                name = t == ResourceType.Empty ? "Empty bucket" : bucket.ContentsLabel;
                nameColor = t == ResourceType.Wine ? WineUI.Wine : WineUI.Ink;
                if (!bucket.IsPouring)
                    keys = (bucket.Drink != null && bucket.Amount > 0 ? "<b>[F]</b> Drink    " : "")
                         + (bucket.Amount > 0 ? "<b>[G]</b> Empty    " : "") + "<b>[Q]</b> Put down";
            }
            else
            {
                name = "Empty hand"; nameColor = WineUI.InkSoft;
                detail = "Click a bucket, hammer or rod";
            }

            // Compact card: icon on the left; name (+ amount) and a fill bar or a hint; the keys underneath.
            float cw = 330f * k, ch = (keys != null ? 92f : 70f) * k;
            Rect card = new Rect(20, h - 20 - ch, cw, ch);
            WineUI.Shadow(card);
            WineUI.Card(card);
            float s = 52f * k * (1f + bucketPulse * 0.08f);
            Rect icon = new Rect(card.x + 14 * k + (52f * k - s) / 2, card.y + (Mathf.Min(ch, 70f * k) - s) / 2, s, s);
            if (hammer) { if (hammerIcon != null) GUI.DrawTexture(icon, GuiGamma.Tex(hammerIcon), ScaleMode.ScaleToFit, true); else DrawHammerGlyph(icon); }
            else if (rodHeld) { if (rodIcon != null) GUI.DrawTexture(icon, GuiGamma.Tex(rodIcon), ScaleMode.ScaleToFit, true); else DrawRodGlyph(icon); }
            else if (armed) { if (weaponTex != null) GUI.DrawTexture(icon, GuiGamma.Tex(weaponTex), ScaleMode.ScaleToFit, true); else DrawRodGlyph(icon); }
            else if (hasBucket)
            {
                if (bucketIcon != null) GUI.DrawTexture(icon, GuiGamma.Tex(bucketIcon), ScaleMode.ScaleToFit, true);
                else WineUI.Icon(icon, "IconBucket");
            }
            else WineUI.Icon(icon, "IconBucket", 0.25f);

            float ix = card.x + 14 * k + 52f * k + 14 * k, iw = card.xMax - 16 * k - ix;
            float iy = card.y + 10 * k;
            WineUI.Text(new Rect(ix, iy, iw, 24 * k), name, nameColor, WineUI.Font(21 + bucketPulse * 3), FontStyle.Bold);
            if (hasBucket)
            {
                string amount = $"{bucket.Amount} / {bucket.Capacity}{(t.IsLiquid() ? " L" : "")}";
                WineUI.Text(new Rect(ix, iy, iw, 24 * k), amount, WineUI.Ink, WineUI.Font(18), FontStyle.Bold, TextAnchor.MiddleRight);
                WineUI.Bar(new Rect(ix, iy + 30 * k, iw, 13 * k), bucket.Fill, wine: t == ResourceType.Wine);
            }
            else if (weaponHeld == Vineyard.Guard.WeaponKind.Slingshot && weapon.Pull > 0f) WineUI.Bar(new Rect(ix, iy + 30 * k, iw, 13 * k), weapon.Pull, wine: true);
            else if (detail != null) WineUI.Text(new Rect(ix, iy + 26 * k, iw, 22 * k), detail, WineUI.InkSoft, WineUI.Font(16));
            if (keys != null) WineUI.Text(new Rect(card.x + 16 * k, card.yMax - 30 * k, card.width - 32 * k, 22 * k), keys, WineUI.InkSoft, WineUI.Font(16), FontStyle.Normal, TextAnchor.MiddleLeft);
        }

        void Frame(Rect r, float t, Color c)
        {
            Box(new Rect(r.x, r.y, r.width, t), c);
            Box(new Rect(r.x, r.yMax - t, r.width, t), c);
            Box(new Rect(r.x, r.y + t, t, r.height - 2 * t), c);
            Box(new Rect(r.xMax - t, r.y + t, t, r.height - 2 * t), c);
        }

        /// <summary>Placeholder until a bucket icon is assigned: a tapered pail with its contents.</summary>
        void DrawBucketGlyph(Rect r, float fill, Color liquid)
        {
            var wall = new Color(0.62f, 0.5f, 0.38f);
            float top = r.y + r.height * 0.22f, bottom = r.yMax - 2, hgt = bottom - top;
            int steps = 12;
            for (int i = 0; i < steps; i++)
            {
                float k = i / (float)steps;
                float y = top + hgt * k, sh = hgt / steps + 0.5f;
                float half = Mathf.Lerp(r.width * 0.42f, r.width * 0.32f, k);
                Box(new Rect(r.center.x - half, y, half * 2, sh), new Color(0f, 0f, 0f, 0.35f));
                Box(new Rect(r.center.x - half, y, 2, sh), wall);
                Box(new Rect(r.center.x + half - 2, y, 2, sh), wall);
                if (1f - k <= fill + 0.001f && fill > 0f) Box(new Rect(r.center.x - half + 2, y, half * 2 - 4, sh), liquid);
            }
            Box(new Rect(r.center.x - r.width * 0.44f, top - 2, r.width * 0.88f, 3), wall);   // rim
            Box(new Rect(r.center.x - r.width * 0.32f, bottom - 2, r.width * 0.64f, 2), wall);  // base
            // Handle.
            Box(new Rect(r.center.x - r.width * 0.3f, r.y + 2, r.width * 0.6f, 2), new Color(0.75f, 0.72f, 0.68f));
            Box(new Rect(r.center.x - r.width * 0.3f, r.y + 2, 2, top - r.y - 2), new Color(0.75f, 0.72f, 0.68f));
            Box(new Rect(r.center.x + r.width * 0.3f - 2, r.y + 2, 2, top - r.y - 2), new Color(0.75f, 0.72f, 0.68f));
        }

        /// <summary>Placeholder until a rod icon is assigned.</summary>
        void DrawRodGlyph(Rect r)
        {
            var old = GUI.matrix;
            GUIUtility.RotateAroundPivot(35f, r.center);
            Box(new Rect(r.center.x - 1.5f, r.y + 2, 3, r.height - 4), new Color(0.55f, 0.38f, 0.22f));        // pole
            Box(new Rect(r.center.x - 5, r.yMax - r.height * 0.3f, 10, 8), new Color(0.6f, 0.62f, 0.66f));      // reel
            GUI.matrix = old;
        }

        /// <summary>Placeholder until a hammer icon is assigned.</summary>
        void DrawHammerGlyph(Rect r)
        {
            var old = GUI.matrix;
            GUIUtility.RotateAroundPivot(-35f, r.center);
            Box(new Rect(r.center.x - 3, r.y + r.height * 0.28f, 6, r.height * 0.7f), new Color(0.6f, 0.42f, 0.25f));   // handle
            Box(new Rect(r.center.x - r.width * 0.3f, r.y + r.height * 0.12f, r.width * 0.6f, r.height * 0.2f), new Color(0.7f, 0.72f, 0.76f));   // head
            GUI.matrix = old;
        }
    }
}
