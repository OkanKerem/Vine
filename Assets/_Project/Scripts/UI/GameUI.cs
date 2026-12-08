using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace Vineyard.UI
{
    /// <summary>
    /// The game's UI as real scene objects (one uGUI Canvas, built by Tools > Vineyard > Setup UI, so it can be seen
    /// and adjusted in the editor). This component only holds the references; the gameplay scripts of the local
    /// player (WineryHUD, UpgradeMenu, FishermanDialog, FishingMinigame, DrunkEffect, VitalsEffect, PlayerSeat, Clarinetist) fill
    /// it every frame. Without a GameUI in the scene they fall back to their old IMGUI drawing.
    /// </summary>
    [DisallowMultipleComponent]
    public class GameUI : MonoBehaviour
    {
        public static GameUI Instance { get; private set; }

        // ------------------------------------------------------------------ parts

        [Serializable]
        public class Bar
        {
            public RectTransform root;
            public Image fill;
            /// <summary>0..1; the fill keeps its rounded ends (it shrinks to a minimum width first).</summary>
            public void Set(float t, Sprite fillSprite = null)
            {
                if (root == null || fill == null) return;
                if (fillSprite != null && fill.sprite != fillSprite) fill.sprite = fillSprite;
                t = float.IsNaN(t) ? 0f : Mathf.Clamp01(t);
                if (fill.gameObject.activeSelf != t > 0.0001f) fill.gameObject.SetActive(t > 0.0001f);
                var rt = fill.rectTransform;
                rt.anchorMin = new Vector2(0f, 0f);
                rt.anchorMax = new Vector2(t, 1f);
                float w = root.rect.width * t, min = Mathf.Min(24f, root.rect.width);
                rt.pivot = new Vector2(0f, 0.5f);
                rt.sizeDelta = new Vector2(w < min ? min - w : 0f, 0f);
                rt.anchoredPosition = Vector2.zero;
            }
        }

        [Serializable]
        public class Option
        {
            public Button button;
            public Image image;
            public Text label, sub, key;
        }

        [Serializable] public class PromptRefs { public GameObject root; public Text title, action, status; public Bar bar; }
        [Serializable] public class ChipRefs { public GameObject root; public Image hold; public Text key, price, delta; public Image[] pips; }
        [Serializable] public class MoneyRefs { public GameObject root; public Text value, hint; }
        [Serializable] public class GoalRefs { public GameObject root; public Text value; public Bar bar; }
        [Serializable] public class HandRefs { public GameObject root; public Image icon; public Text name, amount, detail, keys; public Bar bar; }
        [Serializable] public class TipRefs { public CanvasGroup root; public Text text; public Image timer; }
        [Serializable] public class MeterRefs { public GameObject root; public Text value; public Bar bar; }
        [Serializable] public class ListRefs { public GameObject root; public Text value, list; }
        [Serializable] public class ToastRefs { public CanvasGroup root; public Text title, sub; }
        [Serializable] public class NoteRefs { public GameObject root; public Text title, sub; }
        [Serializable] public class VitalsRefs { public GameObject root; public Graphic healthIcon, happinessIcon; public Bar health, happiness; }
        [Serializable] public class LidRefs { public Image top, bottom; }
        [Serializable] public class VillagerTagRefs { public RectTransform root; public Text name, info, act; public Bar bar; }

        [Serializable]
        public class FishingRefs
        {
            public GameObject root;
            public RectTransform shake;
            public Text title, help;
            public Image[] pips;
            public Image trackEdge;
            public RectTransform zone, marker;
            public Image zoneImage;
        }

        [Serializable]
        public class DialogRefs
        {
            public GameObject root;
            public CanvasGroup group;
            public Text name, text, footer;
            public Button close;
            public Option[] options;
        }

        [Serializable]
        public class CardRefs
        {
            public GameObject root;
            public Image background, icon, flash;
            public Text key, letter, title, stats, warning;
            public Image[] pips;
            public Option buy;
        }

        [Serializable]
        public class UpgradeRefs
        {
            public GameObject root;
            public CanvasGroup group;
            public Text money, footer, hint;
            public Button close;
            public RectTransform cardRow;
            public CardRefs cardTemplate;
            [NonSerialized] public List<CardRefs> cards = new List<CardRefs>();
        }

        [Header("Sprites (from Resources/UI/Wine)")]
        public Sprite buttonCream;
        public Sprite buttonGreen, buttonRed, buttonGrey, barFill, barFillWine, iconBucket;

        [Header("HUD")]
        public Image crosshair;
        public PromptRefs prompt;
        public ChipRefs chip;
        public MoneyRefs money;
        public GoalRefs goal;
        public HandRefs hand;
        public TipRefs tip;
        public Text buildHint, seatHint;
        public Text floaterTemplate;
        public MeterRefs drunk;
        public VitalsRefs vitals;
        public LidRefs lids;
        public VillagerTagRefs villagerTag;
        public ListRefs fishBag;
        public ToastRefs drinkToast, fishBanner;
        public NoteRefs earNote;
        public FishingRefs fishing;

        [Header("Windows")]
        public DialogRefs dialog;
        public UpgradeRefs upgrades;

        RectTransform canvasRect;
        readonly List<Text> floaters = new List<Text>();
        int floaterUsed;

        void Awake()
        {
            Instance = this;
            canvasRect = transform as RectTransform;
            if (floaterTemplate) floaterTemplate.gameObject.SetActive(false);
            if (upgrades != null && upgrades.cardTemplate != null && upgrades.cardTemplate.root) upgrades.cardTemplate.root.SetActive(false);
            HideAll();
        }

        void OnDestroy() { if (Instance == this) Instance = null; }

        /// <summary>Everything starts hidden; each script shows its part while it has something to show.</summary>
        public void HideAll()
        {
            Show(crosshair ? crosshair.gameObject : null, false);
            Show(prompt?.root, false); Show(chip?.root, false); Show(money?.root, false); Show(goal?.root, false);
            Show(hand?.root, false); Show(tip?.root ? tip.root.gameObject : null, false);
            Show(buildHint ? buildHint.gameObject : null, false); Show(seatHint ? seatHint.gameObject : null, false);
            Show(drunk?.root, false); Show(fishBag?.root, false); Show(vitals?.root, false);
            Show(lids?.top ? lids.top.gameObject : null, false); Show(lids?.bottom ? lids.bottom.gameObject : null, false);
            Show(villagerTag?.root ? villagerTag.root.gameObject : null, false);
            Show(drinkToast?.root ? drinkToast.root.gameObject : null, false); Show(fishBanner?.root ? fishBanner.root.gameObject : null, false);
            Show(earNote?.root, false); Show(fishing?.root, false); Show(dialog?.root, false); Show(upgrades?.root, false);
        }

        // ------------------------------------------------------------------ helpers

        public static void Show(GameObject go, bool on)
        {
            if (go != null && go.activeSelf != on) go.SetActive(on);
        }

        public static void Set(Text t, string s)
        {
            if (t == null) return;
            bool on = !string.IsNullOrEmpty(s);
            if (t.gameObject.activeSelf != on) t.gameObject.SetActive(on);
            if (on && t.text != s) t.text = s;
        }

        public static void Set(Text t, string s, Color c)
        {
            Set(t, s);
            if (t != null && t.color != c) t.color = c;
        }

        /// <summary>Hex for rich-text colour tags in uGUI texts (uGUI handles the colour space itself).</summary>
        public static string Hex(Color c) => ColorUtility.ToHtmlStringRGB(c);

        public enum Kind { Cream, Green, Red, Grey }

        Sprite ButtonSprite(Kind k) => k switch { Kind.Green => buttonGreen, Kind.Red => buttonRed, Kind.Grey => buttonGrey, _ => buttonCream };

        /// <summary>Colours, sprite and interactable state of an option button.</summary>
        public void Style(Option o, Kind kind, bool enabled, string label, string sub = null)
        {
            if (o == null || o.button == null) return;
            o.button.interactable = enabled;
            var sprite = ButtonSprite(enabled ? kind : Kind.Grey);
            if (o.image && sprite && o.image.sprite != sprite) o.image.sprite = sprite;
            bool light = enabled && (kind == Kind.Green || kind == Kind.Red);
            Color fg = !enabled ? new Color(0.4f, 0.38f, 0.36f) : light ? WineUI.Cream : WineUI.Ink;
            Set(o.label, label, fg);
            Set(o.sub, sub, !enabled ? WineUI.Bad : light ? new Color(WineUI.Cream.r, WineUI.Cream.g, WineUI.Cream.b, 0.85f) : WineUI.InkSoft);
        }

        /// <summary>Replaces the click handler of a button.</summary>
        public static void OnClick(Button b, Action a)
        {
            if (b == null) return;
            b.onClick.RemoveAllListeners();
            if (a != null) b.onClick.AddListener(() => a());
        }

        static readonly Dictionary<Button, Action> bound = new Dictionary<Button, Action>();

        /// <summary>Like <see cref="OnClick"/>, but only rebinds when called with a new handler target (safe every frame).</summary>
        public static void OnClickOnce(Button b, Action a)
        {
            if (b == null || a == null) return;
            if (bound.TryGetValue(b, out var old) && old != null && old.Method == a.Method && Equals(old.Target?.GetType(), a.Target?.GetType())
                && SameCapture(old, a)) return;
            bound[b] = a;
            OnClick(b, a);
        }

        // Closures differ every frame; compare their captured values (index / owner) instead.
        static bool SameCapture(Action x, Action y)
        {
            var tx = x.Target; var ty = y.Target;
            if (tx == null || ty == null) return tx == ty;
            foreach (var f in tx.GetType().GetFields())
                if (!Equals(f.GetValue(tx), f.GetValue(ty))) return false;
            return true;
        }

        /// <summary>Canvas position of a world point (false when it is behind the camera).</summary>
        public bool WorldToCanvas(Camera cam, Vector3 world, out Vector2 local)
        {
            local = default;
            if (cam == null || canvasRect == null) return false;
            Vector3 sp = cam.WorldToScreenPoint(world);
            if (sp.z <= 0f) return false;
            return RectTransformUtility.ScreenPointToLocalPointInRectangle(canvasRect, sp, null, out local);
        }

        // ------------------------------------------------------------------ floating texts ("+8 Grapes")

        /// <summary>Call once per frame before <see cref="Floater"/>.</summary>
        public void BeginFloaters() => floaterUsed = 0;

        public void Floater(Camera cam, Vector3 world, string text, Color c)
        {
            if (floaterTemplate == null || cam == null || canvasRect == null) return;
            Vector3 sp = cam.WorldToScreenPoint(world);
            if (sp.z <= 0f) return;
            if (floaterUsed >= floaters.Count)
            {
                var t = Instantiate(floaterTemplate, floaterTemplate.transform.parent);
                t.name = "Floater";
                floaters.Add(t);
            }
            var f = floaters[floaterUsed++];
            Show(f.gameObject, true);
            RectTransformUtility.ScreenPointToLocalPointInRectangle(canvasRect, sp, null, out var local);
            f.rectTransform.anchoredPosition = local;
            if (f.text != text) f.text = text;
            f.color = c;
        }

        /// <summary>Call once per frame after the floaters: hides the unused ones.</summary>
        public void EndFloaters()
        {
            for (int i = floaterUsed; i < floaters.Count; i++) Show(floaters[i].gameObject, false);
        }

        // ------------------------------------------------------------------ upgrade cards

        /// <summary>Makes sure there are <paramref name="n"/> cards (copies of the template).</summary>
        public List<CardRefs> Cards(int n)
        {
            var u = upgrades;
            if (u == null || u.cardTemplate == null || u.cardTemplate.root == null) return u?.cards ?? new List<CardRefs>();
            while (u.cards.Count < n)
            {
                var go = Instantiate(u.cardTemplate.root, u.cardRow);
                go.name = $"Card_{u.cards.Count + 1}";
                go.SetActive(true);
                u.cards.Add(Rebind(u.cardTemplate, u.cardTemplate.root.transform, go.transform));
            }
            for (int i = 0; i < u.cards.Count; i++) Show(u.cards[i].root, i < n);
            return u.cards;
        }

        /// <summary>The same references as <paramref name="src"/>, found by path in the copy.</summary>
        static CardRefs Rebind(CardRefs src, Transform srcRoot, Transform copy)
        {
            T Map<T>(T c) where T : Component
            {
                if (c == null) return null;
                string path = PathOf(c.transform, srcRoot);
                var t = path == null ? null : path.Length == 0 ? copy : copy.Find(path);
                return t ? t.GetComponent<T>() : null;
            }
            var r = new CardRefs
            {
                root = copy.gameObject, background = Map(src.background), icon = Map(src.icon), flash = Map(src.flash),
                key = Map(src.key), letter = Map(src.letter), title = Map(src.title), stats = Map(src.stats), warning = Map(src.warning),
                pips = src.pips != null ? Array.ConvertAll(src.pips, Map) : new Image[0],
                buy = src.buy == null ? null : new Option { button = Map(src.buy.button), image = Map(src.buy.image), label = Map(src.buy.label), sub = Map(src.buy.sub), key = Map(src.buy.key) },
            };
            return r;
        }

        static string PathOf(Transform t, Transform root)
        {
            if (t == root) return "";
            var parts = new List<string>();
            for (var p = t; p != null && p != root; p = p.parent) parts.Insert(0, p.name);
            return t.IsChildOf(root) ? string.Join("/", parts) : null;
        }
    }
}
