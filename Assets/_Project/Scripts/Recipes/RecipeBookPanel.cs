using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using Vineyard.Drinks;
using Vineyard.UI;
using Vineyard.Winery;

namespace Vineyard.Recipes
{
    /// <summary>
    /// [T] the recipe book: every drink in Resources/Drinks as a card (what it is, what goes in, the production chain,
    /// taste / strength / price) and whether the team can make it yet. Ingredients without a source and steps without a
    /// station are greyed out. Local only, added to the local player by <see cref="PlayerInteractor"/>.
    /// Drawn with the vineyard UI kit (<see cref="WineUI"/>) over the game; [T] / [Esc] / ✕ closes.
    /// </summary>
    public class RecipeBookPanel : MonoBehaviour
    {
        public bool Open { get; private set; }

        PlayerInteractor interactor;
        float openAnim;
        Vector2 scroll;

        void Awake() => interactor = GetComponent<PlayerInteractor>();

        void OnDisable() { if (Open) SetOpen(false); }
        void OnDestroy() { if (Open) UiFocus.Modal = false; }

        void Update()
        {
            if (interactor == null || !interactor.isLocalPlayer) return;
            var kb = Keyboard.current;
            if (kb == null) return;
            if (Open)
            {
                if (kb.tKey.wasPressedThisFrame || kb.escapeKey.wasPressedThisFrame) SetOpen(false);
                return;
            }
            // Not over another panel, a minigame or the chat-free build mode's own keys.
            if (UiFocus.Modal || UiFocus.Frozen || Cursor.lockState != CursorLockMode.Locked) return;
            if (kb.tKey.wasPressedThisFrame) SetOpen(true);
        }

        public void SetOpen(bool on)
        {
            if (Open == on) return;
            Open = on;
            UiFocus.Modal = on;
            if (on)
            {
                openAnim = 0f;
                scroll = Vector2.zero;
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
            }
            else
            {
                Cursor.lockState = CursorLockMode.Locked;
                Cursor.visible = false;
            }
        }

        static string Hex(Color c) => ColorUtility.ToHtmlStringRGB(c);

        void OnGUI()
        {
            if (!Open || interactor == null || !interactor.isLocalPlayer) return;
            GUI.depth = -10;   // over the HUD
            float ui = WineUI.Scale;
            if (Event.current.type == EventType.Repaint) openAnim = Mathf.MoveTowards(openAnim, 1f, Time.unscaledDeltaTime * 7f);
            float a = 1f - Mathf.Pow(1f - openAnim, 3f);
            var oldColor = GUI.color;
            GUI.color = new Color(1f, 1f, 1f, a);

            float w = Screen.width, h = Screen.height;
            WineUI.Box(new Rect(0, 0, w, h), new Color(0f, 0f, 0f, 0.35f));

            var drinks = Drink.All;
            int makeable = drinks.Count(d => d.CanBeMade);

            float pad = 22f * ui, headerH = 64f * ui, footerH = 34f * ui, gap = 12f * ui;
            float cardH = 150f * ui;
            float winW = Mathf.Min(1180f * ui, w - 40f);
            int cols = winW > 820f * ui ? 2 : 1;
            float cardW = (winW - pad * 2 - (cols - 1) * gap) / cols;
            int rows = Mathf.CeilToInt(drinks.Length / (float)cols);
            float contentH = rows * cardH + Mathf.Max(0, rows - 1) * gap;
            float winH = Mathf.Min(h - 40f, headerH + pad + contentH + pad * 0.6f + footerH + 10f * ui);
            Rect win = new Rect((w - winW) / 2f, (h - winH) / 2f + (1f - a) * 16f * ui, winW, winH);

            WineUI.Shadow(win, a);
            WineUI.PanelBig(win);

            // Header: title, how many the team can make, close.
            float closeS = 34f * ui;
            WineUI.Text(new Rect(win.x + 104f, win.y + 6f * ui, win.width * 0.5f, headerH), "Recipe Book", WineUI.Ink, WineUI.Font(24), FontStyle.Bold);
            WineUI.Text(new Rect(win.x + pad, win.y + 6f * ui, win.width - pad * 2 - closeS - 18f * ui, headerH),
                        $"<b>{makeable}</b> of {drinks.Length} can be made today", WineUI.InkSoft, WineUI.Font(15), FontStyle.Normal, TextAnchor.MiddleRight);
            if (WineUI.Close(new Rect(win.xMax - pad - closeS, win.y + 6f * ui + (headerH - closeS) / 2f, closeS, closeS)))
            {
                GUI.color = oldColor;
                SetOpen(false);
                return;
            }
            WineUI.Box(new Rect(win.x + pad, win.y + 6f * ui + headerH - 1f, win.width - pad * 2, 1f), new Color(WineUI.Beige.r, WineUI.Beige.g, WineUI.Beige.b, 0.9f));

            // Cards (scrolls when the screen is short).
            Rect view = new Rect(win.x + pad, win.y + 6f * ui + headerH + pad * 0.6f, win.width - pad * 2, win.height - headerH - pad * 1.2f - footerH - 14f * ui);
            bool scrolls = contentH > view.height;
            Rect inner = new Rect(0, 0, view.width - (scrolls ? 16f : 0f), contentH);
            if (scrolls) cardW = (inner.width - (cols - 1) * gap) / cols;
            scroll = GUI.BeginScrollView(view, scroll, inner, false, false, GUIStyle.none, scrolls ? GUI.skin.verticalScrollbar : GUIStyle.none);
            for (int i = 0; i < drinks.Length; i++)
            {
                int c = i % cols, r = i / cols;
                DrawCard(drinks[i], new Rect(c * (cardW + gap), r * (cardH + gap), cardW, cardH), ui, a);
            }
            GUI.EndScrollView();

            // Footer.
            Rect foot = new Rect(win.x + pad + 8f, win.yMax - footerH - 14f * ui, win.width - pad * 2 - 16f, footerH);
            WineUI.Text(foot, "Grey ingredients and steps aren't in the village yet. Buy cocktail ingredients at the market stall by the meyhane.",
                        WineUI.InkSoft, WineUI.Font(13));
            WineUI.Text(foot, $"<color=#{Hex(WineUI.Wine)}><b>[T]</b></color> close", WineUI.InkSoft, WineUI.Font(13), FontStyle.Normal, TextAnchor.MiddleRight);

            GUI.color = oldColor;
        }

        static void DrawCard(Drink d, Rect rect, float ui, float alpha)
        {
            bool can = d.CanBeMade;
            WineUI.Card(rect, can ? 1f : 0.7f);
            float pad = 14f * ui;
            Color ink = can ? WineUI.Ink : WineUI.InkSoft;
            string grey = Hex(WineUI.Disabled);

            // Name + kind, status chip on the right.
            float chipW = 118f * ui, chipH = 24f * ui;
            Rect chip = new Rect(rect.xMax - pad - chipW, rect.y + pad, chipW, chipH);
            WineUI.Box(chip, can ? new Color(WineUI.Leaf.r, WineUI.Leaf.g, WineUI.Leaf.b, 0.22f) : new Color(WineUI.Beige.r, WineUI.Beige.g, WineUI.Beige.b, 0.55f));
            WineUI.Text(chip, can ? "Can be made" : "Coming soon", can ? WineUI.LeafDark : WineUI.InkSoft, WineUI.Font(12), FontStyle.Bold, TextAnchor.MiddleCenter);

            // The picture (Art/drink_icons.py) on a parchment plate; faded until the village can make it.
            float picS = rect.height - pad * 1.4f;
            Rect plate = new Rect(rect.x + pad * 0.7f, rect.y + (rect.height - picS) / 2f, picS * 0.86f, picS);
            WineUI.Box(plate, new Color(WineUI.Parchment.r, WineUI.Parchment.g, WineUI.Parchment.b, can ? 0.75f : 0.45f));
            var icon = d.Icon;
            if (icon)
            {
                var keep = GUI.color;
                GUI.color = new Color(1f, 1f, 1f, alpha * (can ? 1f : 0.72f));
                float picDraw = picS * 1.0f;
                GUI.DrawTexture(new Rect(plate.center.x - picDraw / 2f, plate.center.y - picDraw / 2f, picDraw, picDraw), icon, ScaleMode.ScaleToFit, true);
                GUI.color = keep;
            }
            float x0 = plate.xMax + pad;

            float y = rect.y + pad - 2f * ui;
            float textW = rect.xMax - pad * 2 - chipW - x0;
            WineUI.Text(new Rect(x0, y, textW, 26f * ui), d.displayName, can ? WineUI.Wine : ink, WineUI.Font(19), FontStyle.Bold);
            y += 26f * ui;
            WineUI.Text(new Rect(x0, y, textW, 18f * ui), string.IsNullOrEmpty(d.kind) ? "" : d.kind, WineUI.InkSoft, WineUI.Font(13), FontStyle.Italic);
            y += 28f * ui;

            // Ingredients and chain: what the village lacks is greyed out.
            float labelW = 88f * ui;
            string ingr = d.ingredients == null || d.ingredients.Length == 0 ? "—"
                : string.Join("  +  ", d.ingredients.Select(t => RecipeBook.HasSource(t) ? RecipeBook.IngredientName(t) : $"<color=#{grey}>{RecipeBook.IngredientName(t)}</color>"));
            string chain = d.steps == null || d.steps.Length == 0 ? d.recipe
                : string.Join("  →  ", d.steps.Select(s => RecipeBook.IsBuilt(s) ? RecipeBook.StepName(s) : $"<color=#{grey}>{RecipeBook.StepName(s)}</color>"));
            WineUI.Text(new Rect(x0, y, labelW, 20f * ui), "Ingredients", WineUI.InkSoft, WineUI.Font(13));
            WineUI.Text(new Rect(x0 + labelW, y, rect.xMax - pad - x0 - labelW, 20f * ui), ingr, ink, WineUI.Font(14), FontStyle.Bold);
            y += 25f * ui;
            WineUI.Text(new Rect(x0, y, labelW, 20f * ui), "Made by", WineUI.InkSoft, WineUI.Font(13));
            WineUI.Text(new Rect(x0 + labelW, y, rect.xMax - pad - x0 - labelW, 20f * ui), chain, ink, WineUI.Font(14), FontStyle.Bold);
            y += 25f * ui;

            // Numbers.
            string stats = $"{d.Stats}   ·   {d.TasteWord}   ·   {d.PriceText}";
            WineUI.Text(new Rect(x0, y + 2f * ui, rect.xMax - pad - x0, 18f * ui), stats, WineUI.InkSoft, WineUI.Font(12));
        }
    }
}
