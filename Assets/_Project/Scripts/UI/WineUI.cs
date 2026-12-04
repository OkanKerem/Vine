using System.Collections.Generic;
using UnityEngine;

namespace Vineyard.UI
{
    /// <summary>
    /// The vineyard UI kit (pieces cut from "Şarap Bağı Oyun Arayüzü Sprite Sayfası.png" into Resources/UI/Wine):
    /// cream parchment panels with a wooden frame and vine leaves, wooden buttons, a coin pill and a green bar.
    /// IMGUI helpers that 9-slice them, so every HUD draws the same look. Texts on the parchment use <see cref="Ink"/>.
    /// All colours / textures go through <see cref="GuiGamma"/> here, so callers pass plain colours.
    /// </summary>
    public static class WineUI
    {
        public enum Btn { Cream, Green, Red, Grey }

        // Palette from Winery_UI_Design_Guide.md.
        static Color Hex(int rgb) => new Color(((rgb >> 16) & 255) / 255f, ((rgb >> 8) & 255) / 255f, (rgb & 255) / 255f);
        /// <summary>Dark Wood #493526: main text and titles.</summary>
        public static readonly Color Ink = Hex(0x493526);
        /// <summary>Muted Brown #776751: secondary text.</summary>
        public static readonly Color InkSoft = Hex(0x776751);
        /// <summary>Wine Burgundy #783C49: main action, wine.</summary>
        public static readonly Color Wine = Hex(0x783C49);
        public static readonly Color WineDeep = Hex(0x592632);
        /// <summary>Olive Green #7B8650: success, progress.</summary>
        public static readonly Color Leaf = Hex(0x7B8650);
        public static readonly Color LeafDark = Hex(0x526138);
        public static readonly Color Parchment = Hex(0xEAE0CC);
        /// <summary>Light Cream #FCF5E7: inner cards, text on coloured buttons.</summary>
        public static readonly Color Cream = Hex(0xFCF5E7);
        public static readonly Color Beige = Hex(0xCDBBA1);
        /// <summary>Gold #D4B16A: money, prices.</summary>
        public static readonly Color Gold = Hex(0xD4B16A);
        public static readonly Color Disabled = Hex(0x96908A);
        /// <summary>Warnings ("not enough money"): the deep burgundy, readable on the parchment.</summary>
        public static readonly Color Bad = Hex(0x9A3A2A);

        // name -> 9-slice border in texture pixels (left, right, top, bottom)
        // Plain numbers: Unity forbids creating a RectOffset in a static initializer (it may run inside a MonoBehaviour constructor).
        static readonly Dictionary<string, (int l, int r, int t, int b)> Borders = new Dictionary<string, (int l, int r, int t, int b)>
        {
            // The design guide's borders (source pixels) halved: the pieces were cut at 50 %.
            { "Panel", (65, 15, 52, 15) },
            { "PanelBig", (97, 70, 77, 50) },
            { "CoinPill", (50, 24, 10, 10) },
            { "BtnCream", (22, 22, 10, 10) },
            { "BtnGreen", (22, 22, 10, 10) },
            { "BtnRed", (22, 22, 10, 10) },
            { "BtnGrey", (22, 22, 10, 10) },
            { "BarEmpty", (12, 12, 5, 5) },
            { "BarFill", (12, 12, 5, 5) },
            { "BarFillWine", (12, 12, 5, 5) },
        };

        static readonly Dictionary<string, Texture> textures = new Dictionary<string, Texture>();
        static readonly Dictionary<string, GUIStyle> slices = new Dictionary<string, GUIStyle>();
        static GUIStyle label;

        /// <summary>The (gamma-fixed) texture of a kit piece, e.g. "IconCoin". Null if missing.</summary>
        public static Texture Get(string name)
        {
            if (textures.TryGetValue(name, out var t) && t != null) return t;
            var raw = Resources.Load<Texture2D>("UI/Wine/" + name);
            t = raw != null ? GuiGamma.Tex(raw) : null;
            textures[name] = t;
            return t;
        }

        public static bool Available => Get("Panel") != null;

        /// <summary>Minimum size a sliced piece can be drawn at without its corners overlapping.</summary>
        public static Vector2 MinSize(string name) =>
            Borders.TryGetValue(name, out var b) ? new Vector2(b.l + b.r, b.t + b.b) : Vector2.zero;

        static GUIStyle Slice(string name)
        {
            if (slices.TryGetValue(name, out var s) && s != null && s.normal.background != null) return s;
            var tex = Get(name) as Texture2D;
            if (tex == null) return null;
            s = new GUIStyle { border = Borders.TryGetValue(name, out var b) ? new RectOffset(b.l, b.r, b.t, b.b) : new RectOffset() };
            s.normal.background = tex;
            slices[name] = s;
            return s;
        }

        /// <summary>Draws a 9-sliced kit piece (falls back to a plain box if the texture is missing).</summary>
        public static void Sliced(Rect r, string name, Color tint)
        {
            if (Event.current.type != EventType.Repaint) return;
            var s = Slice(name);
            var old = GUI.color;
            if (s == null)
            {
                GUI.color = GuiGamma.C(new Color(Cream.r * tint.r, Cream.g * tint.g, Cream.b * tint.b, tint.a * old.a));
                GUI.DrawTexture(r, Texture2D.whiteTexture);
                GUI.color = old;
                return;
            }
            GUI.color = new Color(old.r * tint.r, old.g * tint.g, old.b * tint.b, old.a * tint.a);
            // Corners must fit: shrink the borders of very small rects.
            var b = s.border;
            if (r.width < b.left + b.right || r.height < b.top + b.bottom)
            {
                float k = Mathf.Min(r.width / Mathf.Max(1, b.left + b.right), r.height / Mathf.Max(1, b.top + b.bottom));
                var small = new GUIStyle(s) { border = new RectOffset(Mathf.FloorToInt(b.left * k), Mathf.FloorToInt(b.right * k), Mathf.FloorToInt(b.top * k), Mathf.FloorToInt(b.bottom * k)) };
                small.Draw(Snap(r), false, false, false, false);
            }
            else s.Draw(Snap(r), false, false, false, false);
            GUI.color = old;
        }

        public static void Panel(Rect r, float alpha = 1f) => Sliced(r, "Panel", new Color(1f, 1f, 1f, alpha));
        /// <summary>Plain cream card with a thin wooden edge (no vine decoration): prompts, small HUD items.</summary>
        public static void Card(Rect r, float alpha = 1f) => Sliced(r, "BtnCream", new Color(1f, 1f, 1f, alpha));

        /// <summary>HUD scale against the guide's 1920×1080 reference.</summary>
        public static float Scale => Mathf.Clamp(Screen.height / 1080f, 0.8f, 1.6f);
        public static int Font(float px1080) => Mathf.RoundToInt(px1080 * Scale);
        public static void PanelBig(Rect r, float alpha = 1f) => Sliced(r, "PanelBig", new Color(1f, 1f, 1f, alpha));

        /// <summary>Soft drop shadow under a panel.</summary>
        public static void Shadow(Rect r, float alpha = 1f)
        {
            if (Event.current.type != EventType.Repaint) return;
            var old = GUI.color;
            for (int i = 1; i <= 3; i++)
            {
                GUI.color = new Color(0f, 0f, 0f, 0.07f * alpha * old.a);
                GUI.DrawTexture(new Rect(r.x + 2 + i, r.y + 3 + i, r.width - 2, r.height - 2), Texture2D.whiteTexture);
            }
            GUI.color = old;
        }

        /// <summary>Progress bar (0..1): olive (machines, bucket) or burgundy (<paramref name="wine"/>). Rounded ends at any value.</summary>
        public static void Bar(Rect r, float t, bool wine = false, Color? tint = null)
        {
            Sliced(r, "BarEmpty", Color.white);
            t = float.IsNaN(t) ? 0f : Mathf.Clamp01(t);
            if (t <= 0.0001f) return;
            // Below the width of the two rounded ends the fill shrinks from its middle instead of squashing them.
            float minW = Mathf.Min(24f, r.width);
            float w = r.width * t;
            var fillRect = w >= minW ? new Rect(r.x, r.y, w, r.height) : new Rect(r.x, r.y + r.height * 0.5f * (1f - w / minW), minW * Mathf.Max(0.5f, w / minW), r.height * w / minW);
            Sliced(fillRect, wine ? "BarFillWine" : "BarFill", tint ?? Color.white);
        }

        /// <summary>The coin pill (money): the number on the parchment next to the coins.</summary>
        public static void CoinPill(Rect r, string text, int fontSize = 20)
        {
            Sliced(r, "CoinPill", Color.white);
            Text(new Rect(r.x + r.height * 1.05f, r.y, r.width - r.height * 1.05f - 14, r.height), text, Ink, fontSize, FontStyle.Bold, TextAnchor.MiddleCenter);
        }

        /// <summary>Kit icon drawn to fit <paramref name="r"/>.</summary>
        public static void Icon(Rect r, string name, float alpha = 1f)
        {
            var t = Get(name);
            if (t == null || Event.current.type != EventType.Repaint) return;
            var old = GUI.color;
            GUI.color = new Color(old.r, old.g, old.b, old.a * alpha);
            GUI.DrawTexture(r, t, ScaleMode.ScaleToFit, true);
            GUI.color = old;
        }

        /// <summary>
        /// A wooden button. Returns true when clicked (left mouse) and <paramref name="enabled"/>.
        /// <paramref name="key"/> (e.g. "1") is shown as a small badge on the left.
        /// </summary>
        public static bool Button(Rect r, string text, Btn kind, bool enabled = true, string key = null, string sub = null, int fontSize = 16)
        {
            var e = Event.current;
            bool hover = enabled && r.Contains(e.mousePosition);
            bool down = hover && Input_MouseHeld;
            string piece = !enabled ? "BtnGrey" : kind switch { Btn.Green => "BtnGreen", Btn.Red => "BtnRed", Btn.Grey => "BtnGrey", _ => "BtnCream" };
            Rect rr = down ? new Rect(r.x, r.y + 1, r.width, r.height) : r;
            // Hover: a little lighter; pressed: a little darker and 1 px down.
            Sliced(rr, piece, down ? new Color(0.86f, 0.84f, 0.82f, 1f) : hover ? new Color(1.08f, 1.06f, 1.02f, 1f) : Color.white);
            if (hover && e.type == EventType.Repaint)
            {
                var old = GUI.color;
                GUI.color = new Color(1f, 1f, 1f, 0.12f * old.a);
                GUI.DrawTexture(new Rect(rr.x + 4, rr.y + 4, rr.width - 8, rr.height - 8), Texture2D.whiteTexture);
                GUI.color = old;
            }
            bool light = enabled && (kind == Btn.Green || kind == Btn.Red);
            Color fg = !enabled ? new Color(0.4f, 0.38f, 0.36f) : light ? Cream : Ink;
            float x = rr.x + 14f;
            if (!string.IsNullOrEmpty(key))
            {
                Rect k = new Rect(x, rr.y + rr.height / 2 - 12, 24, 24);
                Box(k, light ? new Color(0f, 0f, 0f, 0.22f) : new Color(0.36f, 0.22f, 0.1f, enabled ? 0.9f : 0.4f));
                Text(k, key, Cream, 13, FontStyle.Bold, TextAnchor.MiddleCenter);
                x += 34f;
            }
            if (sub != null)
            {
                Text(new Rect(x, rr.y, rr.width - (x - rr.x) - 14, rr.height), text, fg, fontSize, FontStyle.Bold, TextAnchor.MiddleLeft);
                Color sc = !enabled ? Bad : light ? new Color(Cream.r, Cream.g, Cream.b, 0.85f) : InkSoft;
                Text(new Rect(x, rr.y, rr.width - (x - rr.x) - 16, rr.height), sub, sc, 13, FontStyle.Normal, TextAnchor.MiddleRight);
            }
            else
                Text(new Rect(x, rr.y, rr.width - (x - rr.x) - 14, rr.height), text, fg, fontSize, FontStyle.Bold,
                     string.IsNullOrEmpty(key) ? TextAnchor.MiddleCenter : TextAnchor.MiddleLeft);

            if (enabled && e.type == EventType.MouseDown && e.button == 0 && r.Contains(e.mousePosition))
            {
                e.Use();
                return true;
            }
            return false;
        }

        static bool Input_MouseHeld
        {
            get
            {
                var m = UnityEngine.InputSystem.Mouse.current;
                return m != null && m.leftButton.isPressed;
            }
        }

        /// <summary>Close (X) button; true when clicked.</summary>
        public static bool Close(Rect r)
        {
            var e = Event.current;
            bool hover = r.Contains(e.mousePosition);
            if (Get("Close") != null) Icon(hover ? new Rect(r.x - 1, r.y - 1, r.width + 2, r.height + 2) : r, "Close");
            else { Box(r, Wine); Text(r, "X", Cream, 14, FontStyle.Bold, TextAnchor.MiddleCenter); }
            if (e.type == EventType.MouseDown && e.button == 0 && hover) { e.Use(); return true; }
            return false;
        }

        public static void Box(Rect r, Color c)
        {
            if (Event.current.type != EventType.Repaint) return;
            var old = GUI.color;
            GUI.color = GuiGamma.C(new Color(c.r, c.g, c.b, c.a * old.a));
            GUI.DrawTexture(r, Texture2D.whiteTexture);
            GUI.color = old;
        }

        /// <summary>Text in a plain label style (rich text allowed; colour tags are gamma-fixed).</summary>
        public static void Text(Rect r, string s, Color c, int size, FontStyle style = FontStyle.Normal, TextAnchor anchor = TextAnchor.MiddleLeft, bool wrap = false)
        {
            if (string.IsNullOrEmpty(s)) return;
            var st = Style(size, style, anchor, wrap);
            var old = GUI.color;
            GUI.color = GuiGamma.C(new Color(c.r, c.g, c.b, c.a * old.a));
            GUI.Label(Snap(r), GuiGamma.Rich(s), st);
            GUI.color = old;
        }

        /// <summary>Height a wrapped text needs.</summary>
        public static float TextHeight(string s, float width, int size, FontStyle style = FontStyle.Normal) =>
            Style(size, style, TextAnchor.UpperLeft, true).CalcHeight(new GUIContent(s), width);

        static GUIStyle Style(int size, FontStyle style, TextAnchor anchor, bool wrap)
        {
            label ??= new GUIStyle(GUI.skin.label) { richText = true, padding = new RectOffset(0, 0, 0, 0), margin = new RectOffset(0, 0, 0, 0) };
            label.fontSize = size; label.fontStyle = style; label.alignment = anchor; label.wordWrap = wrap;
            label.normal.textColor = Color.white;
            return label;
        }

        static Rect Snap(Rect r) => new Rect(Mathf.Round(r.x), Mathf.Round(r.y), Mathf.Round(r.width), Mathf.Round(r.height));
    }
}
