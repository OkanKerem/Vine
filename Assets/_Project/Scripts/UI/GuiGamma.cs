using System.Collections.Generic;
using System.Text.RegularExpressions;
using UnityEngine;

namespace Vineyard.UI
{
    /// <summary>
    /// IMGUI colour fix for Linear colour space.
    ///
    /// The project renders in Linear, but IMGUI passes its colours and texture pixels to the sRGB back buffer
    /// without linearising them, so the back buffer gamma-encodes them a second time. Every OnGUI panel came out
    /// washed out (measured: a 0.11 background showed as 0.36, an icon pixel of 175 showed as 215).
    /// GL.sRGBWrite = false does nothing on Metal, so instead every colour and icon is pre-linearised here and
    /// the extra encode brings it back to the intended value.
    ///
    /// Use it only inside the draw helpers (Box / Label / Shadowed / icon draws), never on the stored palette
    /// constants, or colours get darkened twice. Verified on macOS (Metal). If a platform ever shows the HUD too
    /// dark, flip <see cref="Enabled"/> off.
    /// </summary>
    public static class GuiGamma
    {
        public static bool Enabled = true;

        static bool Active => Enabled && QualitySettings.activeColorSpace == ColorSpace.Linear;

        /// <summary>Colour as IMGUI must receive it to show <paramref name="c"/> on screen. Alpha is kept.</summary>
        public static Color C(Color c) => Active ? c.linear : c;

        /// <summary>Hex for a rich-text &lt;color&gt; tag.</summary>
        public static string Hex(Color c) => ColorUtility.ToHtmlStringRGB(C(c));

        static readonly Regex HexTag = new Regex("<color=#([0-9A-Fa-f]{6})([0-9A-Fa-f]{2})?>", RegexOptions.Compiled);
        static readonly Dictionary<string, string> richCache = new Dictionary<string, string>();

        /// <summary>Rewrites every &lt;color=#RRGGBB&gt; tag in a rich-text string.</summary>
        public static string Rich(string text)
        {
            if (!Active || string.IsNullOrEmpty(text) || text.IndexOf("<color=#", System.StringComparison.Ordinal) < 0) return text;
            return HexTag.Replace(text, m =>
            {
                string key = m.Groups[1].Value;
                if (!richCache.TryGetValue(key, out var fixedHex))
                {
                    ColorUtility.TryParseHtmlString("#" + key, out var c);
                    fixedHex = ColorUtility.ToHtmlStringRGB(c.linear);
                    richCache[key] = fixedHex;
                }
                return "<color=#" + fixedHex + m.Groups[2].Value + ">";
            });
        }

        static readonly Dictionary<Texture, Texture> texCache = new Dictionary<Texture, Texture>();

        /// <summary>
        /// Pre-linearised copy of an icon, cached. The icon is copied through an sRGB render target (so no Read/Write
        /// import flag is needed and the bytes read back are the plain sRGB values), then each pixel is converted to
        /// linear on the CPU. The back buffer's extra encode turns those values back into the original colours.
        /// </summary>
        public static Texture Tex(Texture t)
        {
            if (!Active || t == null) return t;
            if (texCache.TryGetValue(t, out var cached) && cached != null) return cached;

            var rt = RenderTexture.GetTemporary(t.width, t.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var prev = RenderTexture.active;
            Graphics.Blit(t, rt);
            RenderTexture.active = rt;
            var read = new Texture2D(t.width, t.height, TextureFormat.RGBA32, false, false) { hideFlags = HideFlags.DontSave };
            read.ReadPixels(new Rect(0, 0, t.width, t.height), 0, 0, false);
            RenderTexture.active = prev;
            RenderTexture.ReleaseTemporary(rt);

            var px = read.GetPixels32();
            Object.Destroy(read);
            var lut = Lut();
            for (int i = 0; i < px.Length; i++)
                px[i] = new Color32(lut[px[i].r], lut[px[i].g], lut[px[i].b], px[i].a);

            // Marked sRGB on purpose: IMGUI re-encodes textures flagged linear (_ManualTex2SRGB), which would undo the fix.
            var copy = new Texture2D(t.width, t.height, TextureFormat.RGBA32, true, false)
            {
                name = t.name + "_GuiLinear", filterMode = t.filterMode, wrapMode = TextureWrapMode.Clamp,
                anisoLevel = t.anisoLevel, hideFlags = HideFlags.DontSave
            };
            copy.SetPixels32(px);
            copy.Apply(true, true);
            texCache[t] = copy;
            return copy;
        }

        static byte[] lut;
        static byte[] Lut()
        {
            if (lut != null) return lut;
            lut = new byte[256];
            for (int i = 0; i < 256; i++) lut[i] = (byte)Mathf.RoundToInt(Mathf.GammaToLinearSpace(i / 255f) * 255f);
            return lut;
        }
    }
}
