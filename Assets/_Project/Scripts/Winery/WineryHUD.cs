using System.Collections.Generic;
using UnityEngine;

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
        Vineyard.Upgrades.UpgradeMenu menu;

        [Tooltip("Optional hand-slot icon (transparent PNG). Without one a drawn placeholder is shown.")]
        public Texture2D bucketIcon;
        [Tooltip("Optional hand-slot icon (transparent PNG). Without one a drawn placeholder is shown.")]
        public Texture2D hammerIcon;
        [Tooltip("Hand-slot icon for the fishing rod (Tools > Vineyard > Setup Fishing renders one).")]
        public Texture2D rodIcon;

        struct Floater { public Vector3 pos; public string text; public float time; }
        readonly List<Floater> floaters = new List<Floater>();

        GUIStyle title, body, small, center, right, floatStyle;
        Texture2D white;
        float bucketPulse, moneyPulse;
        int lastAmount = -1;
        double lastMoney = -1;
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
            interactor.FloatingText += (p, t) => floaters.Add(new Floater { pos = p, text = t, time = Time.unscaledTime });
        }

        void Update()
        {
            if (interactor != null && interactor.isLocalPlayer) hints.Tick(interactor, bucket);
        }

        static Color ColorOf(ResourceType t)
        {
            switch (t)
            {
                case ResourceType.Grapes: return new Color(0.72f, 0.45f, 0.95f);
                case ResourceType.GrapeJuice: return new Color(0.85f, 0.45f, 0.85f);
                case ResourceType.Wine: return new Color(0.95f, 0.35f, 0.4f);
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
            if (interactor == null || !interactor.isLocalPlayer) return;
            Styles();
            float w = Screen.width, h = Screen.height;
            var prompt = interactor.CurrentPrompt;
            bool hasTarget = interactor.Current != null;

            // Crosshair (grows and turns gold when something is clickable).
            float cs = hasTarget ? (prompt.actionable ? 9f : 7f) : 4f;
            Color cc = hasTarget ? (prompt.actionable ? Gold : new Color(1f, 1f, 1f, 0.8f)) : new Color(1f, 1f, 1f, 0.7f);
            Box(new Rect(w / 2 - cs / 2 - 1, h / 2 - 1.5f, cs + 2, 3), new Color(0, 0, 0, 0.5f));
            Box(new Rect(w / 2 - 1.5f, h / 2 - cs / 2 - 1, 3, cs + 2), new Color(0, 0, 0, 0.5f));
            Box(new Rect(w / 2 - cs / 2, h / 2 - 0.5f, cs, 1), cc);
            Box(new Rect(w / 2 - 0.5f, h / 2 - cs / 2, 1, cs), cc);

            // Interaction prompt under the crosshair.
            float promptBottom = 0f;
            if (hasTarget)
            {
                float pw = 380f, y = h / 2 + 34f;
                bool bar = prompt.progress >= 0f;
                float ph = bar ? 104f : 86f;
                Box(new Rect(w / 2 - pw / 2, y, pw, ph), Panel);
                Shadowed(new Rect(w / 2 - pw / 2, y + 4, pw, 26), prompt.title, title, Color.white);
                string action = prompt.actionable ? $"<color=#FFD98A>[LMB]</color>  {prompt.action}" : $"<color=#FF9A80>{prompt.blockReason}</color>";
                Shadowed(new Rect(w / 2 - pw / 2, y + 30, pw, 24), action, body, Color.white);
                Shadowed(new Rect(w / 2 - pw / 2, y + 54, pw, 22), prompt.status, small, new Color(0.9f, 0.88f, 0.82f));
                if (bar) Bar(new Rect(w / 2 - pw / 2 + 20, y + 80, pw - 40, 14), prompt.progress, new Color(0.62f, 0.15f, 0.3f));

                // Upgradeable machine: "Hold [U]  ● ● ○  price", fills while U is held; next line shows what changes.
                var up = interactor.AimedUpgradeable;
                promptBottom = up != null ? DrawUpgradeChip(up, w, y + ph + 6) : y + ph;
            }

            // Hand slot (bottom-centre).
            if (menu == null) menu = GetComponent<Vineyard.Upgrades.UpgradeMenu>();
            if (bucket != null && (menu == null || !menu.Open)) DrawHandSlot(w, h, promptBottom);

            // Team money (top-right).
            var bottle = GiantWineBottleController.Instance;
            if (bottle != null)
            {
                double m = bottle.Money;
                if (m != lastMoney) { if (lastMoney >= 0) moneyPulse = 1f; lastMoney = m; }
                moneyPulse = Mathf.MoveTowards(moneyPulse, 0f, Time.unscaledDeltaTime * 2f);
                Rect r = new Rect(w - 190, 20, 170, 56);
                Box(r, Panel);
                Box(new Rect(r.xMax - 4, r.y, 4, r.height), Gold);
                Shadowed(new Rect(r.x + 14, r.y + 4, 150, 18), "<b>MONEY</b>", center, new Color(0.85f, 0.82f, 0.75f));
                Shadowed(new Rect(r.x + 14, r.y + 22, 150, 30),
                         $"<size={20 + Mathf.RoundToInt(moneyPulse * 5)}><b>{GiantWineBottleController.FormatMoney(m)}</b></size>", center, Gold);
                Shadowed(new Rect(r.x, r.yMax + 4, r.width, 18), "<color=#FFD98A>[Tab]</color> Upgrades", right, new Color(0.85f, 0.82f, 0.75f));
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
                Rect r = new Rect(w / 2 - tw / 2, 28f + slide, tw, textH + 40f);
                Box(r, new Color(Panel.r, Panel.g, Panel.b, Panel.a * a));
                Box(new Rect(r.x, r.y, 4, r.height), new Color(Gold.r, Gold.g, Gold.b, a));
                Shadowed(new Rect(r.x + pad + 4, r.y + 8, tw - pad * 2, 16), "TIP", hintLabel, new Color(Gold.r, Gold.g, Gold.b, a));
                Shadowed(new Rect(r.x + pad + 4, r.y + 26, tw - pad * 2 - 4, textH), hints.Text, hintStyle, new Color(1f, 0.97f, 0.9f, a));
                // Thin timer line so the player knows it will go away by itself.
                float left = Mathf.Clamp01(1f - age / OnboardingHints.Duration);
                Box(new Rect(r.x + 4, r.yMax - 2, (r.width - 4) * left, 2), new Color(Gold.r, Gold.g, Gold.b, 0.5f * a));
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
                    if (st.next != null) { delta = $"{st.label}  {st.now}  →  <color=#A8EB80><b>{st.next}</b></color>"; break; }

            float cw = 260f, ch = delta != null ? 52f : 30f;
            float shake = Mathf.Sin(now * 70f) * 6f * denied;
            Rect ur = new Rect(w / 2 - cw / 2 + shake, top, cw, ch);
            Box(ur, Panel);
            if (hold > 0f) Box(new Rect(ur.x, ur.y, ur.width * hold, ur.height), new Color(Gold.r, Gold.g, Gold.b, 0.28f));
            if (bought > 0f) Box(ur, new Color(Gold.r, Gold.g, Gold.b, 0.35f * bought));

            Rect row = new Rect(ur.x, ur.y, ur.width, 30f);
            string key = maxed ? "" : afford ? "Hold <color=#FFD98A>[U]</color>" : "<color=#FFD98A>[U]</color>";
            Shadowed(new Rect(row.x + 10, row.y, 100, row.height), key, center, Color.white);
            float dot = 11f, gap = 7f, dx = row.x + 104;
            for (int d = 0; d < max; d++)
            {
                Rect dr = new Rect(dx + d * (dot + gap), row.y + row.height / 2 - dot / 2, dot, dot);
                Box(dr, new Color(0f, 0f, 0f, 0.5f));
                if (d < lvl) Box(new Rect(dr.x + 2, dr.y + 2, dr.width - 4, dr.height - 4), Gold);
            }
            string price = maxed ? "<b>MAX</b>" : $"<b>{GiantWineBottleController.FormatMoney(up.NextUpgradeCost)}</b>";
            Color priceColor = maxed ? new Color(0.75f, 1f, 0.6f) : afford ? Gold : new Color(1f, 0.55f, 0.45f);
            Shadowed(new Rect(row.x, row.y, row.width - 12, row.height), price, right, priceColor);
            if (delta != null)
                Shadowed(new Rect(ur.x + 10, ur.y + 28, ur.width - 20, 20), delta, small, new Color(0.9f, 0.88f, 0.82f));
            return ur.yMax;
        }

        // ------------------------------------------------------------------ hand slot

        void DrawHandSlot(float w, float h, float promptBottom)
        {
            var light = new Color(0.85f, 0.82f, 0.75f);
            bool hammer = builder != null && builder.HasHammer;

            // Build mode owns the bottom-centre (block carousel): only the way out is shown.
            if (hammer && builder.BuildMode)
            {
                Shadowed(new Rect(w / 2 - 150, h - 30, 300, 22), "<color=#FFD98A>[B]</color> Exit build mode", small, light);
                return;
            }

            if (bucket.Amount != lastAmount) { if (lastAmount >= 0) bucketPulse = 1f; lastAmount = bucket.Amount; }
            bucketPulse = Mathf.MoveTowards(bucketPulse, 0f, Time.unscaledDeltaTime * 2.5f);
            var t = bucket.Type;
            bool rodHeld = !hammer && rod != null && rod.HasRod;
            bool hasBucket = !hammer && !rodHeld && bucket.HasBucket;
            bool empty = !hammer && !rodHeld && !hasBucket;

            // The slot: centred on the screen, info to its right. On short screens where the prompt reaches
            // down to it, it moves to the bottom-left corner instead of covering the prompt.
            float s = 76f + bucketPulse * 6f;
            float slotX = promptBottom > h - 24 - 76 - 8 ? 20 + 38 : w / 2;
            Rect slot = new Rect(slotX - s / 2, h - 24 - 76 + (76 - s) / 2, s, s);
            Box(new Rect(slot.x, slot.y + 3, slot.width, slot.height), new Color(0f, 0f, 0f, 0.35f));   // shadow
            Box(slot, new Color(0.06f, 0.045f, 0.035f, 0.72f));
            Color edge = empty ? new Color(1f, 1f, 1f, 0.18f) : rodHeld ? Gold : hasBucket ? Color.Lerp(Gold, ColorOf(t), t == ResourceType.Empty ? 0f : 0.6f) : Gold;
            Frame(slot, 2f, edge);
            Rect inner = new Rect(slot.x + 8, slot.y + 8, slot.width - 16, slot.height - 16);

            if (hammer)
            {
                if (hammerIcon != null) GUI.DrawTexture(inner, Vineyard.UI.GuiGamma.Tex(hammerIcon), ScaleMode.ScaleToFit, true);
                else DrawHammerGlyph(inner);
            }
            else if (rodHeld)
            {
                if (rodIcon != null) GUI.DrawTexture(inner, Vineyard.UI.GuiGamma.Tex(rodIcon), ScaleMode.ScaleToFit, true);
                else DrawRodGlyph(inner);
            }
            else if (hasBucket)
            {
                if (bucketIcon != null)
                {
                    GUI.DrawTexture(inner, Vineyard.UI.GuiGamma.Tex(bucketIcon), ScaleMode.ScaleToFit, true);
                    if (bucket.Amount > 0) Box(new Rect(inner.x, inner.yMax - 4, inner.width * bucket.Fill, 4), ColorOf(t));
                }
                else DrawBucketGlyph(inner, bucket.Fill, ColorOf(t));
            }

            // Info: what's in hand, amount, the keys that act on it.
            float ix = slotX + 38 + 14, iw = 240;
            float iy = h - 24 - 76;
            string name, detail = null, keys = null;
            Color nameColor = Color.white;
            if (hammer)
            {
                name = "Hammer"; nameColor = Gold;
                keys = "<color=#FFD98A>[B]</color> Build    <color=#FFD98A>[Q]</color> Put down";
            }
            else if (rodHeld)
            {
                name = "Fishing Rod"; nameColor = Gold;
                detail = "Click the stream to fish";
                keys = "<color=#FFD98A>[Q]</color> Put down";
            }
            else if (hasBucket)
            {
                name = t == ResourceType.Empty ? "Empty bucket" : t.Label();
                nameColor = t == ResourceType.Empty ? light : ColorOf(t);
                detail = $"{bucket.Amount} / {bucket.Capacity}{(t.IsLiquid() ? " L" : "")}";
                if (!bucket.IsPouring)
                    keys = (t == ResourceType.Wine && bucket.Amount > 0 ? "<color=#FFD98A>[F]</color> Drink    " : "")
                         + (bucket.Amount > 0 ? "<color=#FFD98A>[G]</color> Empty    " : "") + "<color=#FFD98A>[Q]</color> Put down";
            }
            else
            {
                name = "Empty hand"; nameColor = new Color(0.8f, 0.8f, 0.8f);
                detail = "Click a bucket, hammer or rod to pick it up";
            }
            Shadowed(new Rect(ix, iy + 4, iw, 24), $"<size={18 + Mathf.RoundToInt(bucketPulse * 3)}><b>{name}</b></size>", center, nameColor);
            if (detail != null) Shadowed(new Rect(ix, iy + 28, iw + 60, 20), detail, center, hasBucket ? Color.white : light);
            if (keys != null) Shadowed(new Rect(ix, iy + 52, iw + 60, 20), keys, center, light);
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
