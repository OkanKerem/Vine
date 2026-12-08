using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;
using Vineyard.UI;

namespace Vineyard.Player
{
    /// <summary>
    /// Local-only feedback of <see cref="PlayerVitals"/> (added to the local player by it):
    ///  * tired (low happiness): the eyelids droop and blink slowly, more and longer the more tired you are;
    ///  * hurt (low health): a high-priority post-processing volume drains the colour out of the screen;
    ///  * the health / happiness bars in the bottom-left of the scene UI (GameUI.vitals).
    /// </summary>
    public class VitalsEffect : MonoBehaviour
    {
        PlayerVitals vitals;
        Volume volume;
        VolumeProfile profile;
        ColorAdjustments colour;
        Vignette vignette;
        float tiredShown, greyShown, nextBlink = -1f, blinkAt = -99f, blinkLength = 0.6f;
        Texture2D lidTex;
        Sprite lidSprite;

        void Awake() => vitals = GetComponent<PlayerVitals>();

        void Start()
        {
            profile = ScriptableObject.CreateInstance<VolumeProfile>();
            profile.name = "Vitals (runtime)";
            colour = profile.Add<ColorAdjustments>(false);
            colour.saturation.Override(-100f);
            colour.contrast.Override(8f);
            colour.postExposure.Override(-0.25f);
            vignette = profile.Add<Vignette>(false);
            vignette.color.Override(Color.black);
            vignette.intensity.Override(0.45f);
            vignette.smoothness.Override(0.8f);

            var go = new GameObject("VitalsVolume (local)");
            go.transform.SetParent(transform, false);
            volume = go.AddComponent<Volume>();
            volume.isGlobal = true;
            volume.priority = 110f;   // over the drunk volume: grey wins over the drunk colours
            volume.weight = 0f;
            volume.sharedProfile = profile;
        }

        void OnDestroy()
        {
            if (volume) Destroy(volume.gameObject);
            if (profile) Destroy(profile);
            if (lidSprite) Destroy(lidSprite);
            if (lidTex) Destroy(lidTex);
        }

        void LateUpdate()
        {
            if (vitals == null || !vitals.isLocalPlayer) return;
            float dt = Time.deltaTime, t = Time.time;
            tiredShown = Mathf.MoveTowards(tiredShown, vitals.Tired, dt * 0.25f);
            greyShown = Mathf.MoveTowards(greyShown, vitals.Grey, dt * 0.2f);

            if (volume)
            {
                volume.weight = greyShown;
                volume.enabled = greyShown > 0.002f;
            }

            PushUI(Lids(t));
        }

        /// <summary>0 = eyes open, 1 = shut. Droops with tiredness, plus slow heavy blinks.</summary>
        float Lids(float t)
        {
            float k = tiredShown;
            if (k <= 0.001f) { nextBlink = -1f; return 0f; }
            if (nextBlink < 0f) nextBlink = t + Random.Range(2f, 4f);
            if (t >= nextBlink)
            {
                blinkAt = t;
                // Tired: blinks come more often and the eyes stay shut longer ("nodding off").
                blinkLength = Mathf.Lerp(0.5f, 2.2f, k) * Random.Range(0.8f, 1.3f);
                nextBlink = t + blinkLength + Mathf.Lerp(7f, 2.5f, k) * Random.Range(0.7f, 1.3f);
            }
            float droop = k * (0.38f + 0.06f * Mathf.Sin(t * 0.9f));
            float age = t - blinkAt, blink = 0f;
            if (age < blinkLength)
            {
                float close = 0.18f, open = blinkLength * 0.55f;
                blink = age < close ? age / close
                      : age < blinkLength - open ? 1f
                      : 1f - (age - (blinkLength - open)) / open;
                blink = Mathf.SmoothStep(0f, 1f, blink) * Mathf.Lerp(0.75f, 1f, k);
            }
            return Mathf.Clamp01(Mathf.Max(droop, blink));
        }

        /// <summary>Black, fading to clear towards the bottom (the top lid's edge; the bottom lid is flipped).</summary>
        Sprite LidSprite()
        {
            if (lidSprite) return lidSprite;
            lidTex = new Texture2D(1, 64, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "Eyelid" };
            for (int y = 0; y < 64; y++)
            {
                float a = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(y / 24f));
                lidTex.SetPixel(0, y, new Color(0.02f, 0.01f, 0.01f, a));
            }
            lidTex.Apply();
            lidSprite = Sprite.Create(lidTex, new Rect(0, 0, 1, 64), new Vector2(0.5f, 0.5f), 100f);
            return lidSprite;
        }

        void PushUI(float lids)
        {
            var ui = GameUI.Instance;
            if (ui == null) return;

            var l = ui.lids;
            if (l != null && l.top && l.bottom)
            {
                bool on = lids > 0.002f;
                GameUI.Show(l.top.gameObject, on);
                GameUI.Show(l.bottom.gameObject, on);
                if (on)
                {
                    var s = LidSprite();
                    // The bottom lid is flipped so its soft edge faces up.
                    if (l.top.sprite != s) l.top.sprite = s;
                    if (l.bottom.sprite != s) { l.bottom.sprite = s; l.bottom.rectTransform.localScale = new Vector3(1f, -1f, 1f); }
                    // Each lid covers up to 62 % of the screen so the soft edges overlap when shut.
                    float h = lids * 0.62f;
                    var top = l.top.rectTransform;
                    top.anchorMin = new Vector2(0f, 1f - h); top.anchorMax = Vector2.one;
                    top.offsetMin = top.offsetMax = Vector2.zero;
                    var bot = l.bottom.rectTransform;
                    bot.anchorMin = Vector2.zero; bot.anchorMax = new Vector2(1f, h * 0.8f);
                    bot.offsetMin = bot.offsetMax = Vector2.zero;
                }
            }

            var v = ui.vitals;
            if (v == null || v.root == null) return;
            GameUI.Show(v.root, !UiFocus.Modal);
            float t = Time.unscaledTime;
            v.health.Set(vitals.Health / 100f);
            v.happiness.Set(vitals.Happiness / 100f);
            // The icon of a low value pulses.
            if (v.healthIcon) v.healthIcon.color = Pulse(new Color(0.86f, 0.25f, 0.27f), vitals.Health < 30f, t);
            if (v.happinessIcon) v.happinessIcon.color = Pulse(new Color(0.95f, 0.78f, 0.3f), vitals.Happiness < vitals.tiredBelow, t);
        }

        static Color Pulse(Color c, bool low, float t)
        {
            if (!low) return c;
            float k = 0.5f + 0.5f * Mathf.Sin(t * 6f);
            return Color.Lerp(c, Color.white, k * 0.6f);
        }

        // ------------------------------------------------------------------ fallback (no GameUI in the scene)

        void OnGUI()
        {
            if (vitals == null || !vitals.isLocalPlayer || GameUI.Instance != null) return;
            float w = Screen.width, h = Screen.height, k = WineUI.Scale;
            float lids = Lids(Time.time);
            if (lids > 0.002f)
            {
                var tex = LidSprite().texture;
                float lh = lids * 0.62f * h;
                GUI.DrawTexture(new Rect(0, 0, w, lh), tex);
                GUI.DrawTextureWithTexCoords(new Rect(0, h - lh * 0.8f, w, lh * 0.8f), tex, new Rect(0, 1, 1, -1));   // flipped: soft edge up
            }
            float bw = 200 * k, bh = 13 * k, x = 20 + 28 * k, y = h - 20 - 2 * bh - 10 * k;
            WineUI.Text(new Rect(20, y - 4 * k, 26 * k, bh + 8 * k), "♥", new Color(0.86f, 0.25f, 0.27f), WineUI.Font(20), FontStyle.Bold, TextAnchor.MiddleCenter);
            WineUI.Bar(new Rect(x, y, bw, bh), vitals.Health / 100f, wine: true);
            y += bh + 10 * k;
            WineUI.Text(new Rect(20, y - 4 * k, 26 * k, bh + 8 * k), "☺", new Color(0.95f, 0.78f, 0.3f), WineUI.Font(20), FontStyle.Bold, TextAnchor.MiddleCenter);
            WineUI.Bar(new Rect(x, y, bw, bh), vitals.Happiness / 100f);
        }
    }
}
