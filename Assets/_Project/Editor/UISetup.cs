using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;
using Vineyard.UI;

namespace Vineyard.EditorTools
{
    /// <summary>
    /// Tools > Vineyard > Setup UI: builds the game UI as a real uGUI Canvas ("GameUI") in the open scene, following
    /// Winery_UI_Design_Guide.md: the pieces of the vineyard sprite sheet (Resources/UI/Wine) imported as sliced
    /// sprites, a 1920×1080 Canvas Scaler, and every HUD element / window as scene objects that can be moved and
    /// restyled in the editor. The gameplay scripts only fill them (<see cref="GameUI"/>).
    /// Running it again rebuilds the Canvas (changes made by hand to the old one are lost).
    /// </summary>
    public static class UISetup
    {
        const string SpriteDir = "Assets/_Project/Resources/UI/Wine/";
        const string RootName = "GameUI";
        const string ReportDir = "Logs/UISetup";

        // 9-slice borders in sprite pixels: L, B, R, T (the guide's values, halved: the pieces are cut at 50 %).
        static readonly Dictionary<string, Vector4> Borders = new Dictionary<string, Vector4>
        {
            { "Panel", new Vector4(65, 15, 15, 52) },
            { "PanelBig", new Vector4(97, 50, 70, 77) },
            { "CoinPill", new Vector4(50, 10, 24, 10) },
            { "BtnCream", new Vector4(22, 10, 22, 10) },
            { "BtnGreen", new Vector4(22, 10, 22, 10) },
            { "BtnRed", new Vector4(22, 10, 22, 10) },
            { "BtnGrey", new Vector4(22, 10, 22, 10) },
            { "BarEmpty", new Vector4(12, 5, 12, 5) },
            { "BarFill", new Vector4(12, 5, 12, 5) },
            { "BarFillWine", new Vector4(12, 5, 12, 5) },
        };

        static Font font;
        static readonly Dictionary<string, Sprite> sprites = new Dictionary<string, Sprite>();

        [MenuItem("Tools/Vineyard/Setup UI")]
        public static void Menu()
        {
            string msg = Run();
            Debug.Log("[UISetup] " + msg);
            EditorUtility.DisplayDialog("Setup UI", msg, "OK");
        }

        public static string Run()
        {
            string imported = ImportSprites();
            var scene = EditorSceneManager.GetActiveScene();
            foreach (var go in scene.GetRootGameObjects())
                if (go.name == RootName) Object.DestroyImmediate(go);

            font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            var root = new GameObject(RootName, typeof(RectTransform));
            var canvas = root.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 10;
            canvas.vertexColorAlwaysGammaSpace = true;   // colours mean what the hex codes say (Linear project)
            var scaler = root.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;
            scaler.referencePixelsPerUnit = 100;
            root.AddComponent<GraphicRaycaster>();
            var ui = root.AddComponent<GameUI>();

            ui.buttonCream = S("BtnCream"); ui.buttonGreen = S("BtnGreen"); ui.buttonRed = S("BtnRed"); ui.buttonGrey = S("BtnGrey");
            ui.barFill = S("BarFill"); ui.barFillWine = S("BarFillWine"); ui.iconBucket = S("IconBucket");

            var t = root.transform;
            BuildLids(ui, t);
            BuildHud(ui, t);
            BuildFishing(ui, t);
            BuildDialog(ui, t);
            BuildUpgrades(ui, t);

            string es = EnsureEventSystem();
            string prefab = SetupPlayerPrefab();
            EditorUtility.SetDirty(ui);
            EditorSceneManager.MarkSceneDirty(scene);

            Directory.CreateDirectory(ReportDir);
            string msg = $"GameUI built in '{scene.name}' ({imported}; {es}; {prefab}). Save the scene (Ctrl+S).";
            File.WriteAllText(Path.Combine(ReportDir, "report.txt"), msg + "\n");
            Selection.activeGameObject = root;
            return msg;
        }

        // ------------------------------------------------------------------ sprites

        static string ImportSprites()
        {
            int changed = 0, total = 0;
            foreach (var path in Directory.GetFiles(SpriteDir, "*.png"))
            {
                string p = path.Replace('\\', '/');
                var imp = AssetImporter.GetAtPath(p) as TextureImporter;
                if (imp == null) continue;
                total++;
                string name = Path.GetFileNameWithoutExtension(p);
                Vector4 border = Borders.TryGetValue(name, out var b) ? b : Vector4.zero;
                bool dirty = imp.textureType != TextureImporterType.Sprite || imp.spriteImportMode != SpriteImportMode.Single
                             || imp.spriteBorder != border || imp.mipmapEnabled || imp.textureCompression != TextureImporterCompression.Uncompressed
                             || imp.wrapMode != TextureWrapMode.Clamp || !imp.alphaIsTransparency;
                if (!dirty) continue;
                imp.textureType = TextureImporterType.Sprite;
                imp.spriteImportMode = SpriteImportMode.Single;
                imp.spritePixelsPerUnit = 100;
                imp.mipmapEnabled = false;
                imp.alphaIsTransparency = true;
                imp.wrapMode = TextureWrapMode.Clamp;
                imp.filterMode = FilterMode.Bilinear;
                imp.textureCompression = TextureImporterCompression.Uncompressed;
                var settings = new TextureImporterSettings();
                imp.ReadTextureSettings(settings);
                settings.spriteMeshType = SpriteMeshType.FullRect;
                imp.SetTextureSettings(settings);
                imp.spriteBorder = border;
                imp.SaveAndReimport();
                changed++;
            }
            sprites.Clear();
            return $"{total} sprites ({changed} re-imported)";
        }

        static Sprite S(string name)
        {
            if (sprites.TryGetValue(name, out var s) && s) return s;
            s = AssetDatabase.LoadAssetAtPath<Sprite>(SpriteDir + name + ".png");
            if (s == null) Debug.LogWarning($"[UISetup] sprite missing: {name}");
            sprites[name] = s;
            return s;
        }

        // ------------------------------------------------------------------ building blocks

        static RectTransform R(string name, Transform parent, Vector2 anchor, Vector2 pivot, Vector2 pos, Vector2 size)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var rt = (RectTransform)go.transform;
            rt.anchorMin = rt.anchorMax = anchor;
            rt.pivot = pivot;
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
            return rt;
        }

        /// <summary>Fills the parent, inset by left, bottom, right, top.</summary>
        static RectTransform Fill(string name, Transform parent, float l = 0, float b = 0, float r = 0, float top = 0)
        {
            var rt = R(name, parent, Vector2.zero, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
            rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(l, b); rt.offsetMax = new Vector2(-r, -top);
            return rt;
        }

        /// <summary>A strip across the parent's top: <paramref name="y"/> down from the top, <paramref name="h"/> high.</summary>
        static RectTransform Row(string name, Transform parent, float y, float h, float l = 0, float r = 0)
        {
            var rt = R(name, parent, new Vector2(0, 1), new Vector2(0.5f, 1), Vector2.zero, Vector2.zero);
            rt.anchorMin = new Vector2(0, 1); rt.anchorMax = new Vector2(1, 1);
            rt.offsetMin = new Vector2(l, -y - h); rt.offsetMax = new Vector2(-r, -y);
            return rt;
        }

        static Image Img(Component on, Sprite s, Color? c = null, bool sliced = true, bool raycast = false)
        {
            var img = on.gameObject.AddComponent<Image>();
            img.sprite = s;
            img.type = s != null && sliced && s.border != Vector4.zero ? Image.Type.Sliced : Image.Type.Simple;
            img.preserveAspect = s != null && img.type == Image.Type.Simple;
            img.color = c ?? Color.white;
            img.raycastTarget = raycast;
            return img;
        }

        static Text Txt(Transform parent, string name, string text, int size, Color c, TextAnchor align = TextAnchor.MiddleLeft, FontStyle style = FontStyle.Normal, RectTransform rt = null)
        {
            rt ??= Fill(name, parent);
            var t = rt.gameObject.AddComponent<Text>();
            t.font = font;
            t.text = text;
            t.fontSize = size;
            t.fontStyle = style;
            t.color = c;
            t.alignment = align;
            t.supportRichText = true;
            t.horizontalOverflow = HorizontalWrapMode.Wrap;
            t.verticalOverflow = VerticalWrapMode.Overflow;
            t.raycastTarget = false;
            return t;
        }

        static void Shadowed(Graphic g, float a = 0.6f)
        {
            var s = g.gameObject.AddComponent<Shadow>();
            s.effectColor = new Color(0, 0, 0, a);
            s.effectDistance = new Vector2(1.5f, -1.5f);
        }

        static void CardShadow(Graphic g)
        {
            var s = g.gameObject.AddComponent<Shadow>();
            s.effectColor = new Color(0, 0, 0, 0.22f);
            s.effectDistance = new Vector2(3, -4);
        }

        static GameUI.Bar Bar(Transform parent, string name, RectTransform rt, bool wine = false)
        {
            rt.name = name;
            Img(rt, S("BarEmpty"));
            var fill = Fill("Fill", rt);
            fill.pivot = new Vector2(0f, 0.5f);
            fill.anchorMax = new Vector2(0.6f, 1f);
            var fi = Img(fill, S(wine ? "BarFillWine" : "BarFill"));
            return new GameUI.Bar { root = rt, fill = fi };
        }

        static LayoutElement Layout(Component c, float h = -1, float w = -1)
        {
            var le = c.gameObject.AddComponent<LayoutElement>();
            if (h >= 0) { le.preferredHeight = h; le.minHeight = h; }
            if (w >= 0) { le.preferredWidth = w; le.minWidth = w; }
            return le;
        }

        static VerticalLayoutGroup Column(Component c, int l, int r, int top, int b, float spacing, TextAnchor align = TextAnchor.UpperCenter)
        {
            var v = c.gameObject.AddComponent<VerticalLayoutGroup>();
            v.padding = new RectOffset(l, r, top, b);
            v.spacing = spacing;
            v.childAlignment = align;
            v.childControlWidth = true; v.childControlHeight = true;
            v.childForceExpandWidth = true; v.childForceExpandHeight = false;
            return v;
        }

        static void FitHeight(Component c, bool width = false)
        {
            var f = c.gameObject.AddComponent<ContentSizeFitter>();
            f.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            if (width) f.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
        }

        static GameUI.Option Button(Transform parent, string name, RectTransform rt, string sprite, string label, string sub, string key, int size = 19)
        {
            rt.name = name;
            var img = Img(rt, S(sprite), null, true, true);
            var b = rt.gameObject.AddComponent<Button>();
            b.targetGraphic = img;
            var cb = b.colors;
            cb.normalColor = new Color(0.96f, 0.96f, 0.96f);
            cb.highlightedColor = Color.white;
            cb.selectedColor = new Color(0.96f, 0.96f, 0.96f);
            cb.pressedColor = new Color(0.82f, 0.8f, 0.78f);
            cb.disabledColor = Color.white;   // disabled uses the grey sprite instead
            cb.fadeDuration = 0.08f;
            b.colors = cb;
            var nav = b.navigation; nav.mode = Navigation.Mode.None; b.navigation = nav;
            float x = 18;
            Text k = null;
            if (key != null)
            {
                var badge = R("Key", rt, new Vector2(0, 0.5f), new Vector2(0, 0.5f), new Vector2(16, 0), new Vector2(28, 28));
                Img(badge, null, new Color(0.29f, 0.2f, 0.13f, 0.85f));
                k = Txt(badge, "Text", key, 16, WineUI.Cream, TextAnchor.MiddleCenter, FontStyle.Bold);
                x = 56;
            }
            var lab = Txt(rt, "Label", label, size, WineUI.Ink, sub != null || key != null ? TextAnchor.MiddleLeft : TextAnchor.MiddleCenter, FontStyle.Bold, Fill("Label", rt, x, 0, 18, 0));
            Text s = sub != null ? Txt(rt, "Sub", sub, size - 4, WineUI.InkSoft, TextAnchor.MiddleRight, FontStyle.Normal, Fill("Sub", rt, x, 0, 20, 0)) : null;
            return new GameUI.Option { button = b, image = img, label = lab, sub = s, key = k };
        }

        // ------------------------------------------------------------------ eyelids (tiredness), behind the HUD

        static void BuildLids(GameUI ui, Transform root)
        {
            var lids = Fill("Eyelids", root);
            ui.lids = new GameUI.LidRefs();
            var top = Fill("Top", lids);
            top.anchorMin = new Vector2(0, 0.7f);
            ui.lids.top = Img(top, null, Color.white, false);
            var bottom = Fill("Bottom", lids);
            bottom.anchorMax = new Vector2(1, 0.25f);
            ui.lids.bottom = Img(bottom, null, Color.white, false);
        }

        // ------------------------------------------------------------------ player prefab

        const string PlayerPrefabPath = "Assets/_Project/Prefabs/NetworkPlayer.prefab";

        /// <summary>Health / happiness on the player, and the drunkenness tuning (slower to get drunk, sobers faster).</summary>
        static string SetupPlayerPrefab()
        {
            if (AssetDatabase.LoadAssetAtPath<GameObject>(PlayerPrefabPath) == null) return "player prefab not found";
            using (var scope = new PrefabUtility.EditPrefabContentsScope(PlayerPrefabPath))
            {
                var root = scope.prefabContentsRoot;
                if (!root.GetComponent<Vineyard.Player.PlayerVitals>()) root.AddComponent<Vineyard.Player.PlayerVitals>();
                var drunk = root.GetComponent<Vineyard.Drinks.PlayerDrunk>();
                if (drunk)
                {
                    drunk.pointsPerStrength = 3.5f;
                    drunk.soberPerSecond = 1.1f;
                    drunk.sipInterval = 1f;
                }
            }
            return "player prefab: PlayerVitals, drunk tuning";
        }

        // ------------------------------------------------------------------ HUD

        static void BuildHud(GameUI ui, Transform root)
        {
            var hud = Fill("HUD", root);

            // Crosshair: a small dot.
            var ch = R("Crosshair", hud, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(7, 7));
            ui.crosshair = Img(ch, null, Color.white);
            var chOutline = ch.gameObject.AddComponent<Outline>();
            chOutline.effectColor = new Color(0, 0, 0, 0.45f);

            // Interaction prompt + machine-upgrade chip, stacked under the crosshair.
            // No panel: shadowed light text under the crosshair, as wide as the text.
            var stack = R("PromptStack", hud, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 1f), new Vector2(0, -28), new Vector2(440, 0));
            Column(stack, 0, 0, 0, 0, 5).childForceExpandWidth = false;
            FitHeight(stack);

            var pr = R("Prompt", stack, Vector2.zero, new Vector2(0.5f, 1), Vector2.zero, Vector2.zero);
            Column(pr, 4, 4, 0, 2, 0);
            var p = ui.prompt = new GameUI.PromptRefs { root = pr.gameObject };
            p.title = Txt(pr, "Title", "Wine Press", 17, new Color(0.95f, 0.93f, 0.88f, 0.85f), TextAnchor.MiddleCenter, FontStyle.Bold, R("Title", pr, Vector2.zero, Vector2.zero, Vector2.zero, Vector2.zero));
            p.action = Txt(pr, "Action", "<color=#FFD98A><b>[LMB]</b></color>  Pour grapes", 19, new Color(0.98f, 0.96f, 0.92f), TextAnchor.MiddleCenter, FontStyle.Normal, R("Action", pr, Vector2.zero, Vector2.zero, Vector2.zero, Vector2.zero));
            p.status = Txt(pr, "Status", "12 / 20 kg", 15, new Color(0.9f, 0.88f, 0.82f, 0.85f), TextAnchor.MiddleCenter, FontStyle.Normal, R("Status", pr, Vector2.zero, Vector2.zero, Vector2.zero, Vector2.zero));
            Shadowed(p.title, 0.75f); Shadowed(p.action, 0.8f); Shadowed(p.status, 0.75f);
            var barHolder = R("BarRow", pr, Vector2.zero, Vector2.zero, Vector2.zero, Vector2.zero);
            Layout(barHolder, 15, 170);
            p.bar = Bar(barHolder, "Bar", Fill("Bar", barHolder, 0, 2, 0, 3));

            var chip = R("UpgradeChip", stack, Vector2.zero, new Vector2(0.5f, 1), Vector2.zero, Vector2.zero);
            Layout(chip, 70, 300);
            CardShadow(Img(chip, S("BtnCream")));
            var c = ui.chip = new GameUI.ChipRefs { root = chip.gameObject };
            var hold = Fill("Hold", chip, 8, 6, 8, 6);
            c.hold = Img(hold, null, new Color(WineUI.Leaf.r, WineUI.Leaf.g, WineUI.Leaf.b, 0.3f));
            c.hold.type = Image.Type.Filled; c.hold.fillMethod = Image.FillMethod.Horizontal; c.hold.fillAmount = 0f;
            c.hold.sprite = null;
            c.key = Txt(chip, "Key", "Hold <b>[U]</b>", 18, WineUI.Ink, TextAnchor.MiddleLeft, FontStyle.Normal, Row("Key", chip, 6, 34, 20, 0));
            var pips = new List<Image>();
            for (int i = 0; i < 5; i++)
            {
                var pip = R($"Pip_{i + 1}", chip, new Vector2(0, 1), new Vector2(0, 0.5f), new Vector2(150 + i * 20, -23), new Vector2(13, 13));
                pips.Add(Img(pip, null, WineUI.Leaf));
            }
            c.pips = pips.ToArray();
            c.price = Txt(chip, "Price", "<b>120</b>", 18, WineUI.Ink, TextAnchor.MiddleRight, FontStyle.Normal, Row("Price", chip, 6, 34, 0, 20));
            c.delta = Txt(chip, "Delta", "Tank 20 L → 30 L", 16, WineUI.InkSoft, TextAnchor.MiddleCenter, FontStyle.Normal, Row("Delta", chip, 38, 24, 12, 12));

            // Money (top-left, coin pill) + the upgrades key.
            var money = R("Money", hud, new Vector2(0, 1), new Vector2(0, 1), new Vector2(20, -20), new Vector2(230, 56));
            CardShadow(Img(money, S("CoinPill")));
            ui.money = new GameUI.MoneyRefs { root = money.gameObject };
            ui.money.value = Txt(money, "Value", "2,450", 27, WineUI.Ink, TextAnchor.MiddleCenter, FontStyle.Bold, Fill("Value", money, 58, 0, 16, 0));
            var hint = Txt(money, "Hint", "<color=#FFD98A>[Tab]</color> Upgrades", 17, new Color(0.95f, 0.93f, 0.88f), TextAnchor.MiddleLeft, FontStyle.Normal,
                           R("Hint", money, new Vector2(0, 0), new Vector2(0, 1), new Vector2(8, -4), new Vector2(230, 24)));
            Shadowed(hint);
            ui.money.hint = hint;

            // Right column: the Grand Bottle goal, then the drunk meter and the fish bag (each only while it matters).
            var col = R("RightColumn", hud, new Vector2(1, 1), new Vector2(1, 1), new Vector2(-20, -20), new Vector2(310, 0));
            Column(col, 0, 0, 0, 0, 10);
            FitHeight(col);

            var goal = R("GrandBottle", col, Vector2.zero, new Vector2(0.5f, 1), Vector2.zero, Vector2.zero);
            Layout(goal, 70);
            CardShadow(Img(goal, S("BtnCream")));
            var icon = R("Icon", goal, new Vector2(0, 0.5f), new Vector2(0, 0.5f), new Vector2(16, 0), new Vector2(26, 52));
            Img(icon, S("IconBottle"), null, false);
            Txt(goal, "Title", "Grand Bottle", 20, WineUI.Ink, TextAnchor.MiddleLeft, FontStyle.Bold, Row("Title", goal, 8, 26, 54, 18));
            ui.goal = new GameUI.GoalRefs { root = goal.gameObject };
            ui.goal.value = Txt(goal, "Value", "340 / 1,000 L", 19, WineUI.Wine, TextAnchor.MiddleRight, FontStyle.Bold, Row("Value", goal, 8, 26, 54, 18));
            ui.goal.bar = Bar(goal, "Bar", Row("Bar", goal, 42, 14, 54, 18), wine: true);

            var drunk = R("Drunkenness", col, Vector2.zero, new Vector2(0.5f, 1), Vector2.zero, Vector2.zero);
            Layout(drunk, 62);
            CardShadow(Img(drunk, S("BtnCream")));
            Txt(drunk, "Title", "Drunkenness", 19, WineUI.Ink, TextAnchor.MiddleLeft, FontStyle.Bold, Row("Title", drunk, 8, 24, 18, 18));
            ui.drunk = new GameUI.MeterRefs { root = drunk.gameObject };
            ui.drunk.value = Txt(drunk, "Value", "Tipsy", 18, WineUI.Wine, TextAnchor.MiddleRight, FontStyle.Bold, Row("Value", drunk, 8, 24, 18, 18));
            ui.drunk.bar = Bar(drunk, "Bar", Row("Bar", drunk, 36, 14, 18, 18), wine: true);

            var bag = R("FishBag", col, Vector2.zero, new Vector2(0.5f, 1), Vector2.zero, Vector2.zero);
            CardShadow(Img(bag, S("BtnCream")));
            Column(bag, 18, 18, 8, 12, 2);
            var bagHead = R("Header", bag, Vector2.zero, Vector2.zero, Vector2.zero, Vector2.zero);
            Layout(bagHead, 26);
            Txt(bagHead, "Title", "Fish", 19, WineUI.Ink, TextAnchor.MiddleLeft, FontStyle.Bold);
            ui.fishBag = new GameUI.ListRefs { root = bag.gameObject };
            ui.fishBag.value = Txt(bagHead, "Value", "worth 24", 18, WineUI.Wine, TextAnchor.MiddleRight, FontStyle.Bold);
            ui.fishBag.list = Txt(bag, "List", "2× Trout\n1× Sea Bass", 17, WineUI.InkSoft, TextAnchor.UpperLeft, FontStyle.Normal, R("List", bag, Vector2.zero, Vector2.zero, Vector2.zero, Vector2.zero));

            // What's in hand (bottom-right): just the item's picture, a thin fill line under a bucket.
            var hand = R("Hand", hud, new Vector2(1, 0), new Vector2(1, 0), new Vector2(-24, 20), new Vector2(92, 102));
            ui.hand = new GameUI.HandRefs { root = hand.gameObject };
            var hi = R("Icon", hand, new Vector2(0.5f, 1), new Vector2(0.5f, 1), Vector2.zero, new Vector2(88, 88));
            ui.hand.icon = Img(hi, S("IconBucket"), null, false);
            var iconShadow = hi.gameObject.AddComponent<Shadow>();
            iconShadow.effectColor = new Color(0, 0, 0, 0.45f);
            iconShadow.effectDistance = new Vector2(2, -3);
            ui.hand.bar = Bar(hand, "Bar", R("Bar", hand, new Vector2(0.5f, 0), new Vector2(0.5f, 0), Vector2.zero, new Vector2(76, 10)), wine: true);

            // Health and happiness (bottom-left): an icon and a bar each, on a small card.
            var vit = R("Vitals", hud, Vector2.zero, Vector2.zero, new Vector2(20, 20), new Vector2(286, 0));
            CardShadow(Img(vit, S("BtnCream")));
            Column(vit, 16, 18, 11, 12, 6, TextAnchor.UpperLeft);
            FitHeight(vit);
            ui.vitals = new GameUI.VitalsRefs { root = vit.gameObject };
            ui.vitals.health = VitalRow(vit, "Health", "\u2665", new Color(0.86f, 0.25f, 0.27f), "BarFillWine", out ui.vitals.healthIcon);
            ui.vitals.happiness = VitalRow(vit, "Happiness", "\u263A", new Color(0.95f, 0.78f, 0.3f), "BarFill", out ui.vitals.happinessIcon);

            // One-time tip (top-centre).
            var tip = R("Tip", hud, new Vector2(0.5f, 1), new Vector2(0.5f, 1), new Vector2(0, -24), new Vector2(580, 0));
            CardShadow(Img(tip, S("Panel")));
            Column(tip, 66, 28, 16, 22, 4, TextAnchor.UpperLeft);
            FitHeight(tip);
            ui.tip = new GameUI.TipRefs { root = tip.gameObject.AddComponent<CanvasGroup>() };
            ui.tip.root.blocksRaycasts = false;
            Txt(tip, "Label", "TIP", 14, WineUI.Wine, TextAnchor.UpperLeft, FontStyle.Bold, R("Label", tip, Vector2.zero, Vector2.zero, Vector2.zero, Vector2.zero));
            ui.tip.text = Txt(tip, "Text", "Click the grape vines to harvest grapes into your bucket.", 19, WineUI.Ink, TextAnchor.UpperLeft, FontStyle.Normal, R("Text", tip, Vector2.zero, Vector2.zero, Vector2.zero, Vector2.zero));
            var timer = R("Timer", tip, new Vector2(0, 0), new Vector2(0, 0), new Vector2(18, 12), new Vector2(544, 3));
            timer.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
            ui.tip.timer = Img(timer, null, new Color(WineUI.Wine.r, WineUI.Wine.g, WineUI.Wine.b, 0.45f));
            ui.tip.timer.type = Image.Type.Filled; ui.tip.timer.fillMethod = Image.FillMethod.Horizontal;

            // Small hints over the world.
            ui.buildHint = Txt(hud, "BuildHint", "<color=#FFD98A>[B]</color> Exit build mode", 18, new Color(0.95f, 0.93f, 0.88f), TextAnchor.MiddleCenter, FontStyle.Normal,
                               R("BuildHint", hud, new Vector2(0.5f, 0), new Vector2(0.5f, 0), new Vector2(0, 14), new Vector2(400, 26)));
            Shadowed(ui.buildHint);
            ui.seatHint = Txt(hud, "SeatHint", "<color=#FFD98A>[Space]</color> Stand up", 18, new Color(0.95f, 0.93f, 0.88f), TextAnchor.MiddleCenter, FontStyle.Normal,
                              R("SeatHint", hud, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0, -170), new Vector2(400, 26)));
            Shadowed(ui.seatHint);

            // Floating "+8 Grapes" texts (copies of this template, placed at runtime).
            var fl = R("FloaterTemplate", hud, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(320, 40));
            ui.floaterTemplate = Txt(hud, "FloaterTemplate", "+8 Grapes", 28, new Color(0.8f, 1f, 0.6f), TextAnchor.MiddleCenter, FontStyle.Bold, fl);
            Shadowed(ui.floaterTemplate, 0.7f);

            // Toasts.
            ui.drinkToast = Toast(hud, "DrinkToast", -324, "Delicious! Rakı", "Tipsy");
            ui.fishBanner = Toast(hud, "FishBanner", -260, "You caught a Trout!", "+5 when sold");

            // Over the villager being looked at: name, drink, how drunk, what it's up to (no panel, shadowed text).
            var vt = R("VillagerTag", hud, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0f), Vector2.zero, new Vector2(360, 86));
            ui.villagerTag = new GameUI.VillagerTagRefs { root = vt };
            ui.villagerTag.name = Txt(vt, "Name", "Hasan Amca", 21, new Color(0.98f, 0.96f, 0.92f), TextAnchor.MiddleCenter, FontStyle.Bold, Row("Name", vt, 0, 26));
            ui.villagerTag.info = Txt(vt, "Info", "<b>2.5</b> / 4 L Köpek Öldüren  ·  Merry", 16, new Color(0.92f, 0.9f, 0.85f), TextAnchor.MiddleCenter, FontStyle.Normal, Row("Info", vt, 26, 22));
            ui.villagerTag.bar = Bar(vt, "Bar", R("Bar", vt, new Vector2(0.5f, 1), new Vector2(0.5f, 1), new Vector2(0, -52), new Vector2(150, 9)), wine: true);
            ui.villagerTag.act = Txt(vt, "Act", "Dancing", 16, new Color(1f, 0.86f, 0.55f), TextAnchor.MiddleCenter, FontStyle.Bold, Row("Act", vt, 64, 22));
            Shadowed(ui.villagerTag.name, 0.8f); Shadowed(ui.villagerTag.info, 0.8f); Shadowed(ui.villagerTag.act, 0.8f);

            // "He's playing in your ear" (clarinet player).
            var ear = R("EarNote", hud, new Vector2(0.5f, 1), new Vector2(0.5f, 1), new Vector2(0, -24), new Vector2(400, 70));
            CardShadow(Img(ear, S("BtnCream")));
            ui.earNote = new GameUI.NoteRefs { root = ear.gameObject };
            ui.earNote.title = Txt(ear, "Title", "♪  He's playing in your ear!  ♫", 20, WineUI.Wine, TextAnchor.MiddleCenter, FontStyle.Bold, Row("Title", ear, 10, 28, 16, 16));
            ui.earNote.sub = Txt(ear, "Sub", "18 s · click him to stop", 16, WineUI.InkSoft, TextAnchor.MiddleCenter, FontStyle.Normal, Row("Sub", ear, 38, 22, 16, 16));
        }

        /// <summary>One vitals line: a glyph (shadowed) and a bar.</summary>
        static GameUI.Bar VitalRow(Transform parent, string name, string glyph, Color glyphColor, string fill, out Graphic icon)
        {
            var row = R(name, parent, Vector2.zero, Vector2.zero, Vector2.zero, Vector2.zero);
            Layout(row, 26);
            var glyphText = Txt(row, "Icon", glyph, 26, glyphColor, TextAnchor.MiddleCenter, FontStyle.Bold, R("Icon", row, new Vector2(0, 0.5f), new Vector2(0, 0.5f), Vector2.zero, new Vector2(28, 30)));
            Shadowed(glyphText, 0.7f);
            icon = glyphText;
            var bar = Bar(row, "Bar", R("Bar", row, new Vector2(0, 0.5f), new Vector2(0, 0.5f), new Vector2(36, 0), new Vector2(200, 14)));
            bar.fill.sprite = S(fill);
            return bar;
        }

        static GameUI.ToastRefs Toast(Transform parent, string name, float y, string title, string sub)
        {
            var rt = R(name, parent, new Vector2(0.5f, 1), new Vector2(0.5f, 1), new Vector2(0, y), new Vector2(900, 70));
            var t = new GameUI.ToastRefs { root = rt.gameObject.AddComponent<CanvasGroup>() };
            t.root.blocksRaycasts = false;
            t.title = Txt(rt, "Title", title, 34, new Color(1f, 0.93f, 0.8f), TextAnchor.MiddleCenter, FontStyle.Bold, Row("Title", rt, 0, 42));
            Shadowed(t.title, 0.75f);
            t.sub = Txt(rt, "Sub", sub, 19, new Color(0.95f, 0.93f, 0.88f), TextAnchor.MiddleCenter, FontStyle.Normal, Row("Sub", rt, 42, 26));
            Shadowed(t.sub);
            return t;
        }

        // ------------------------------------------------------------------ fishing minigame

        static void BuildFishing(GameUI ui, Transform root)
        {
            var rt = R("Fishing", root, new Vector2(0.5f, 0), new Vector2(0.5f, 0), new Vector2(0, 140), new Vector2(620, 132));
            var f = ui.fishing = new GameUI.FishingRefs { root = rt.gameObject };
            var shake = f.shake = Fill("Shake", rt);
            CardShadow(Img(shake, S("Panel")));
            f.title = Txt(shake, "Title", "Fishing", 22, WineUI.Ink, TextAnchor.MiddleLeft, FontStyle.Bold, Row("Title", shake, 12, 30, 70, 200));
            var pips = new List<Image>();
            for (int i = 0; i < 6; i++)
            {
                var pip = R($"Pip_{i + 1}", shake, new Vector2(1, 1), new Vector2(1, 0.5f), new Vector2(-26 - (5 - i) * 22, -27), new Vector2(15, 15));
                pips.Add(Img(pip, null, WineUI.Leaf));
            }
            f.pips = pips.ToArray();
            var edge = Row("Track", shake, 50, 36, 26, 26);
            f.trackEdge = Img(edge, null, new Color(0.29f, 0.2f, 0.13f, 0.9f));
            var inner = Fill("Inner", edge, 3, 3, 3, 3);
            Img(inner, null, new Color(0.08f, 0.12f, 0.12f, 0.92f));
            var zone = Fill("Zone", inner);
            zone.anchorMin = new Vector2(0.35f, 0); zone.anchorMax = new Vector2(0.65f, 1);
            f.zone = zone;
            f.zoneImage = Img(zone, null, new Color(0.48f, 0.53f, 0.31f));
            var marker = R("Marker", inner, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(5, 46));
            marker.anchorMin = new Vector2(0.5f, 0); marker.anchorMax = new Vector2(0.5f, 1);
            marker.sizeDelta = new Vector2(5, 12);
            var mi = Img(marker, null, WineUI.Cream);
            var mo = mi.gameObject.AddComponent<Outline>(); mo.effectColor = new Color(0, 0, 0, 0.7f);
            f.marker = marker;
            f.help = Txt(shake, "Help", "<b>[Space]</b> / <b>[LMB]</b> in the green      <b>[Esc]</b> reel in", 17, WineUI.InkSoft, TextAnchor.MiddleCenter, FontStyle.Normal, Row("Help", shake, 92, 26, 20, 20));
        }

        // ------------------------------------------------------------------ fisherman dialog (centre)

        static void BuildDialog(GameUI ui, Transform root)
        {
            var rt = R("FishermanDialog", root, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(620, 0));
            var d = ui.dialog = new GameUI.DialogRefs { root = rt.gameObject, group = rt.gameObject.AddComponent<CanvasGroup>() };
            CardShadow(Img(rt, S("PanelBig"), null, true, true));
            Column(rt, 44, 44, 26, 26, 10);
            FitHeight(rt);
            d.name = Txt(rt, "Name", "Fisherman", 30, WineUI.Ink, TextAnchor.MiddleCenter, FontStyle.Bold, R("Name", rt, Vector2.zero, Vector2.zero, Vector2.zero, Vector2.zero));
            Layout(d.name, 40);
            d.text = Txt(rt, "Text", "Hoş geldin! The fish are biting today. What'll it be?", 21, WineUI.Ink, TextAnchor.UpperCenter, FontStyle.Normal, R("Text", rt, Vector2.zero, Vector2.zero, Vector2.zero, Vector2.zero));
            var spacer = R("Space", rt, Vector2.zero, Vector2.zero, Vector2.zero, Vector2.zero); Layout(spacer, 4);
            var opts = new List<GameUI.Option>();
            string[] labels = { "Sell my fish", "Rakı-balık for the table", "Finish the rakı-balık" };
            string[] subs = { "3 fish → +24", "2 people · 22 money", "clear the table · music stops" };
            string[] spr = { "BtnRed", "BtnRed", "BtnCream" };
            for (int i = 0; i < 3; i++)
            {
                var o = Button(rt, $"Option_{i + 1}", R($"Option_{i + 1}", rt, Vector2.zero, Vector2.zero, Vector2.zero, Vector2.zero), spr[i], labels[i], subs[i], (i + 1).ToString());
                Layout(o.button, 54);
                if (spr[i] != "BtnCream") { o.label.color = WineUI.Cream; o.sub.color = new Color(WineUI.Cream.r, WineUI.Cream.g, WineUI.Cream.b, 0.85f); }
                opts.Add(o);
            }
            d.options = opts.ToArray();
            d.footer = Txt(rt, "Footer", "[Esc]  Goodbye", 17, WineUI.InkSoft, TextAnchor.MiddleCenter, FontStyle.Normal, R("Footer", rt, Vector2.zero, Vector2.zero, Vector2.zero, Vector2.zero));
            Layout(d.footer, 28);
            var close = R("Close", rt, new Vector2(1, 1), new Vector2(1, 1), new Vector2(-22, -20), new Vector2(40, 40));
            close.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
            var ci = Img(close, S("Close"), null, false, true);
            d.close = close.gameObject.AddComponent<Button>();
            d.close.targetGraphic = ci;
        }

        // ------------------------------------------------------------------ team upgrades (cards)

        static void BuildUpgrades(GameUI ui, Transform root)
        {
            var dim = Fill("TeamUpgrades", root);
            Img(dim, null, new Color(0, 0, 0, 0.35f), false, true);   // blocks clicks to the game behind
            var u = ui.upgrades = new GameUI.UpgradeRefs { root = dim.gameObject, group = dim.gameObject.AddComponent<CanvasGroup>() };

            var win = R("Window", dim, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
            CardShadow(Img(win, S("PanelBig"), null, true, true));
            Column(win, 30, 30, 22, 26, 14);
            FitHeight(win, width: true);

            var header = R("Header", win, Vector2.zero, Vector2.zero, Vector2.zero, Vector2.zero);
            Layout(header, 64);
            Txt(header, "Title", "Team Upgrades", 32, WineUI.Ink, TextAnchor.MiddleLeft, FontStyle.Bold, Fill("Title", header, 84, 0, 300, 0));
            var pill = R("Money", header, new Vector2(1, 0.5f), new Vector2(1, 0.5f), new Vector2(-56, 0), new Vector2(200, 50));
            Img(pill, S("CoinPill"));
            u.money = Txt(pill, "Value", "2,450", 24, WineUI.Ink, TextAnchor.MiddleCenter, FontStyle.Bold, Fill("Value", pill, 54, 0, 14, 0));
            var close = R("Close", header, new Vector2(1, 0.5f), new Vector2(1, 0.5f), Vector2.zero, new Vector2(40, 40));
            var ci = Img(close, S("Close"), null, false, true);
            u.close = close.gameObject.AddComponent<Button>();
            u.close.targetGraphic = ci;

            var row = R("Cards", win, Vector2.zero, Vector2.zero, Vector2.zero, Vector2.zero);
            var h = row.gameObject.AddComponent<HorizontalLayoutGroup>();
            h.spacing = 16; h.childAlignment = TextAnchor.UpperCenter;
            h.childControlWidth = true; h.childControlHeight = true;
            h.childForceExpandWidth = false; h.childForceExpandHeight = false;
            u.cardRow = row;

            // The card template (copied once per upgrade at runtime).
            var card = R("CardTemplate", row, Vector2.zero, Vector2.zero, Vector2.zero, Vector2.zero);
            Layout(card, 320, 240);
            var cr = u.cardTemplate = new GameUI.CardRefs { root = card.gameObject };
            cr.background = Img(card, S("BtnCream"));
            var flash = Fill("Flash", card, 6, 6, 6, 6);
            cr.flash = Img(flash, null, new Color(WineUI.Leaf.r, WineUI.Leaf.g, WineUI.Leaf.b, 0f));
            var key = R("Key", card, new Vector2(0, 1), new Vector2(0, 1), new Vector2(14, -14), new Vector2(26, 26));
            Img(key, null, new Color(0.29f, 0.2f, 0.13f, 0.85f));
            cr.key = Txt(key, "Text", "1", 16, WineUI.Cream, TextAnchor.MiddleCenter, FontStyle.Bold);
            var icon = R("Icon", card, new Vector2(0.5f, 1), new Vector2(0.5f, 1), new Vector2(0, -22), new Vector2(96, 96));
            cr.icon = Img(icon, S("IconBucket"), null, false);
            cr.letter = Txt(card, "Letter", "", 52, WineUI.Wine, TextAnchor.MiddleCenter, FontStyle.Bold, R("Letter", card, new Vector2(0.5f, 1), new Vector2(0.5f, 1), new Vector2(0, -22), new Vector2(96, 96)));
            cr.title = Txt(card, "Title", "Bigger Bucket", 22, WineUI.Ink, TextAnchor.MiddleCenter, FontStyle.Bold, Row("Title", card, 124, 30, 12, 12));
            var pips = new List<Image>();
            for (int i = 0; i < 5; i++)
            {
                var pip = R($"Pip_{i + 1}", card, new Vector2(0.5f, 1), new Vector2(0.5f, 0.5f), new Vector2((i - 2) * 28, -164), new Vector2(22, 7));
                pips.Add(Img(pip, null, WineUI.Leaf));
            }
            cr.pips = pips.ToArray();
            cr.stats = Txt(card, "Stats", "Holds   20  →  <b>30 L</b>", 17, WineUI.Ink, TextAnchor.UpperCenter, FontStyle.Normal, Row("Stats", card, 180, 60, 16, 16));
            cr.warning = Txt(card, "Warning", "Not enough money", 15, WineUI.Bad, TextAnchor.MiddleCenter, FontStyle.Normal, Row("Warning", card, 236, 20, 12, 12));
            var btn = R("Buy", card, new Vector2(0.5f, 0), new Vector2(0.5f, 0), new Vector2(0, 16), new Vector2(208, 46));
            cr.buy = Button(card, "Buy", btn, "BtnRed", "Upgrade   120", null, null, 19);
            cr.buy.label.color = WineUI.Cream;

            var foot = R("Footer", win, Vector2.zero, Vector2.zero, Vector2.zero, Vector2.zero);
            Layout(foot, 34);
            u.footer = Txt(foot, "Text", "Paid from the team money. Every player gets them.", 18, WineUI.InkSoft, TextAnchor.MiddleLeft, FontStyle.Normal, Fill("Text", foot, 8, 0, 290, 0));
            u.hint = Txt(foot, "Hint", $"<b>[1]–[4]</b> buy    <b>[Tab]</b> close", 17, WineUI.InkSoft, TextAnchor.MiddleRight, FontStyle.Normal, Fill("Hint", foot, 0, 0, 60, 0));
        }

        // ------------------------------------------------------------------ input

        static string EnsureEventSystem()
        {
            var es = Object.FindFirstObjectByType<EventSystem>(FindObjectsInactive.Include);
            if (es != null)
            {
                if (es.GetComponent<BaseInputModule>() == null) es.gameObject.AddComponent<InputSystemUIInputModule>();
                return "EventSystem kept";
            }
            var go = new GameObject("EventSystem", typeof(EventSystem), typeof(InputSystemUIInputModule));
            return "EventSystem added";
        }
    }
}
