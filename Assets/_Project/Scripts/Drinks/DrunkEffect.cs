using System.Text.RegularExpressions;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using Vineyard.Player;
using Vineyard.UI;

namespace Vineyard.Drinks
{
    /// <summary>
    /// Local-only drunk screen (added to the local player by <see cref="PlayerDrunk"/>). Strength follows
    /// <see cref="PlayerDrunk.Level"/> smoothly:
    ///  * a high-priority global post-processing volume (wavy lens distortion, colour fringes, vignette, motion blur,
    ///    a little extra saturation) whose weight is the drunk level, so sober = the village's own look;
    ///  * the camera rolls and sways, the field of view breathes, and now and then a dizzy
    ///    spell turns the world for a few seconds;
    ///  * a meter under the money panel and a toast when a drink goes down ("Delicious! Rakı").
    /// Staggering while walking is <see cref="PlayerDrunk.Stagger"/> (input, so the host sees it too).
    /// </summary>
    public class DrunkEffect : MonoBehaviour
    {
        /// <summary>Height of the meter (the fish bag is drawn under it).</summary>
        public static float HudHeight { get; private set; }

        PlayerDrunk drunk;
        NetworkPlayer player;
        Volume volume;
        VolumeProfile profile;
        LensDistortion lens;
        ChromaticAberration fringe;
        Vignette vignette;
        MotionBlur blur;
        ColorAdjustments colour;
        float shown, baseFov = -1f, hiccupAt = -99f, nextHiccup, spellAt = -99f, nextSpell, spellDir = 1f;
        const float SpellLength = 3f;
        string toast, toastSub;
        float toastAt = -99f;

        static readonly Color Panel = new Color(0.08f, 0.06f, 0.05f, 0.62f);
        static readonly Color Gold = new Color(1f, 0.86f, 0.55f);
        static readonly Color Light = new Color(0.85f, 0.82f, 0.75f);
        GUIStyle left, toastStyle, subStyle;

        void Awake()
        {
            drunk = GetComponent<PlayerDrunk>();
            player = GetComponent<NetworkPlayer>();
            if (drunk != null) drunk.Drank += OnDrank;
        }

        void Start()
        {
            profile = ScriptableObject.CreateInstance<VolumeProfile>();
            profile.name = "Drunk (runtime)";
            // Only the parameters set below are overridden: the volume blends from the village's values to these.
            lens = profile.Add<LensDistortion>(false);
            lens.intensity.overrideState = true;
            lens.scale.Override(0.92f);
            lens.xMultiplier.overrideState = true;
            lens.yMultiplier.overrideState = true;
            fringe = profile.Add<ChromaticAberration>(false);
            fringe.intensity.Override(1f);
            vignette = profile.Add<Vignette>(false);
            vignette.intensity.Override(0.5f);
            vignette.smoothness.Override(0.65f);
            blur = profile.Add<MotionBlur>(false);
            blur.intensity.Override(0.85f);
            colour = profile.Add<ColorAdjustments>(false);
            colour.saturation.Override(35f);

            var go = new GameObject("DrunkVolume (local)");
            go.transform.SetParent(transform, false);
            volume = go.AddComponent<Volume>();
            volume.isGlobal = true;
            volume.priority = 100f;
            volume.weight = 0f;
            volume.sharedProfile = profile;
        }

        void OnDestroy()
        {
            if (drunk != null) drunk.Drank -= OnDrank;
            if (volume) Destroy(volume.gameObject);
            if (profile) Destroy(profile);
            HudHeight = 0f;
        }

        void OnDrank(string head, string sub)
        {
            toast = head; toastSub = sub; toastAt = Time.unscaledTime;
        }

        void LateUpdate()
        {
            if (drunk == null || player == null || !player.isLocalPlayer) return;
            PushUI();
            float dt = Time.deltaTime, t = Time.time;
            float target = drunk.Level;
            // Kicks in quickly after a drink, wears off with the level itself.
            shown = Mathf.MoveTowards(shown, target, dt * (target > shown ? 0.35f : 0.12f));
            // Felt early: even a little drink shows, being drunk is a lot.
            float s = 1f - (1f - shown) * (1f - shown);

            // Dizzy spells: every so often the world turns for a few seconds.
            if (s > 0.3f && t > nextSpell)
            {
                if (nextSpell > 0f) { spellAt = t; spellDir = Random.value < 0.5f ? -1f : 1f; }
                nextSpell = t + SpellLength + Random.Range(6f, 14f) * (1.3f - s);
            }
            float spell = t - spellAt < SpellLength ? Mathf.Sin(Mathf.PI * (t - spellAt) / SpellLength) * s : 0f;

            if (volume)
            {
                volume.weight = s;
                volume.enabled = s > 0.002f;
                lens.intensity.value = Mathf.Sin(t * 1.25f) * 0.5f + Mathf.Sin(t * 0.47f) * 0.2f + spell * 0.25f;
                lens.xMultiplier.value = 0.75f + 0.25f * Mathf.Sin(t * 0.7f);
                lens.yMultiplier.value = 0.75f + 0.25f * Mathf.Cos(t * 0.55f);
                fringe.intensity.value = 0.6f + 0.4f * Mathf.Sin(t * 2.1f);
            }

            var cam = player.playerCamera;
            if (cam != null)
            {
                if (baseFov < 0f) baseFov = cam.fieldOfView;
                cam.fieldOfView = baseFov + (Mathf.Sin(t * 1.1f) * 7f + spell * 8f) * s;
            }

            // Hiccups once properly drunk: a little jolt of the view.
            if (s > 0.4f && t > nextHiccup)
            {
                if (nextHiccup > 0f) hiccupAt = t;
                nextHiccup = t + Random.Range(6f, 14f) * (1.4f - s);
            }
            float hic = Mathf.Clamp01(1f - (t - hiccupAt) / 0.35f);

            if (player.cameraRoot && s > 0.002f)
            {
                float k = Mathf.Pow(s, 1.1f);
                float roll = (Mathf.Sin(t * 0.73f) * 11f + Mathf.Sin(t * 1.9f) * 2.5f) * k + spell * spellDir * 22f;
                float yawSway = (Mathf.Sin(t * 0.51f) * 8f + Mathf.Sin(t * 1.37f) * 2f) * k + spell * spellDir * 14f;
                float pitchSway = (Mathf.Sin(t * 0.83f + 1f) * 5f + Mathf.Sin(t * 2.6f) * 1f) * k - hic * 6f;
                player.cameraRoot.localRotation *= Quaternion.Euler(pitchSway, yawSway, roll);
            }
        }

        // ------------------------------------------------------------------ HUD

        static readonly Regex ColorTags = new Regex("</?color[^>]*>", RegexOptions.Compiled);
        static Rect Snap(Rect r) => new Rect(Mathf.Round(r.x), Mathf.Round(r.y), Mathf.Round(r.width), Mathf.Round(r.height));
        static void Box(Rect r, Color c) { var old = GUI.color; GUI.color = GuiGamma.C(c); GUI.DrawTexture(r, Texture2D.whiteTexture); GUI.color = old; }

        static void Shadowed(Rect r, string text, GUIStyle style, Color color)
        {
            var old = GUI.color;
            r = Snap(r);
            GUI.color = new Color(0f, 0f, 0f, color.a * 0.6f);
            GUI.Label(new Rect(r.x + 1f, r.y + 1f, r.width, r.height), ColorTags.Replace(text, ""), style);
            GUI.color = GuiGamma.C(color);
            GUI.Label(r, GuiGamma.Rich(text), style);
            GUI.color = old;
        }

        /// <summary>The scene UI (GameUI canvas): meter in the right column, toast in the upper third.</summary>
        void PushUI()
        {
            var ui = Vineyard.UI.GameUI.Instance;
            if (ui == null) return;
            float level = drunk.Level;
            bool meter = level > 0.001f || shown > 0.01f;
            Vineyard.UI.GameUI.Show(ui.drunk.root, meter);
            if (meter)
            {
                Vineyard.UI.GameUI.Set(ui.drunk.value, PlayerDrunk.LevelName(level));
                ui.drunk.bar.Set(level);
            }
            float age = Time.unscaledTime - toastAt;
            bool on = toast != null && age < 2.8f;
            Vineyard.UI.GameUI.Show(ui.drinkToast.root.gameObject, on);
            if (on)
            {
                ui.drinkToast.root.alpha = Mathf.Clamp01(age / 0.15f) * Mathf.Clamp01((2.8f - age) / 0.5f);
                Vineyard.UI.GameUI.Set(ui.drinkToast.title, toast);
                Vineyard.UI.GameUI.Set(ui.drinkToast.sub, toastSub);
            }
        }

        void OnGUI()
        {
            if (drunk == null || player == null || !player.isLocalPlayer || Vineyard.UI.GameUI.Instance != null) return;
            if (left == null)
            {
                left = new GUIStyle(GUI.skin.label) { fontSize = 14, alignment = TextAnchor.MiddleLeft, richText = true };
                toastStyle = new GUIStyle(GUI.skin.label) { fontSize = 28, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter, richText = true };
                subStyle = new GUIStyle(GUI.skin.label) { fontSize = 14, alignment = TextAnchor.MiddleCenter, richText = true };
            }
            float w = Screen.width, h = Screen.height, now = Time.unscaledTime;

            // Meter under the money panel while anything is in the blood.
            float level = drunk.Level;
            if (level > 0.001f || shown > 0.01f)
            {
                float k = Vineyard.UI.WineUI.Scale, cw = Vineyard.Winery.WineryHUD.GoalWidth;
                Rect r = new Rect(w - 20 - cw, Vineyard.Winery.WineryHUD.RightColumnTop, cw, 58 * k);
                Vineyard.UI.WineUI.Shadow(r);
                Vineyard.UI.WineUI.Card(r);
                Vineyard.UI.WineUI.Text(new Rect(r.x + 18, r.y + 7 * k, r.width - 36, 22 * k), "Drunkenness", Vineyard.UI.WineUI.Ink, Vineyard.UI.WineUI.Font(18), FontStyle.Bold);
                Vineyard.UI.WineUI.Text(new Rect(r.x + 18, r.y + 7 * k, r.width - 36, 22 * k), PlayerDrunk.LevelName(level), Vineyard.UI.WineUI.Wine, Vineyard.UI.WineUI.Font(17), FontStyle.Bold, TextAnchor.MiddleRight);
                Vineyard.UI.WineUI.Bar(new Rect(r.x + 18, r.y + 34 * k, r.width - 36, 13 * k), level, wine: true);
                HudHeight = r.height + 8f;
            }
            else HudHeight = 0f;

            // Toast: "Delicious! Rakı".
            float age = now - toastAt;
            if (toast != null && age < 2.8f)
            {
                float a = Mathf.Clamp01(age / 0.15f) * Mathf.Clamp01((2.8f - age) / 0.5f);
                float rise = (1f - Mathf.Clamp01(age / 0.2f)) * 12f;
                Shadowed(new Rect(0, h * 0.3f + rise, w, 36), toast, toastStyle, new Color(1f, 0.93f, 0.8f, a));
                if (toastSub != null) Shadowed(new Rect(0, h * 0.3f + 36 + rise, w, 22), toastSub, subStyle, new Color(Light.r, Light.g, Light.b, a));
            }
        }
    }
}
