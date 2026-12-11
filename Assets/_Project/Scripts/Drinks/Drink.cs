using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Vineyard.Winery;

namespace Vineyard.Drinks
{
    /// <summary>
    /// A drink: put it on a bottle prefab (Resources/Drinks/Raki.prefab is Rakı.fbx with this component). The numbers
    /// are read by the host when someone drinks: <see cref="drunkenness"/> raises the drinker's
    /// <see cref="PlayerDrunk"/> level, <see cref="taste"/> decides what they say about it.
    /// Wine from the bucket uses Resources/Drinks/Wine.prefab. Add a new drink: a prefab in Resources/Drinks with this.
    ///
    /// Recipe: <see cref="ingredients"/> and the production <see cref="steps"/> (in order). The recipe book lists every
    /// drink in Resources/Drinks (<see cref="All"/>); <see cref="RecipeBook"/> says which of them can be made yet.
    /// Tools > Vineyard > Setup Recipes writes the ten recipes (the prefab names are the ids: keep "Wine" and "Raki").
    /// </summary>
    public class Drink : MonoBehaviour
    {
        public const string Folder = "Drinks";

        public string displayName = "Rakı";
        [Tooltip("Servings in one bottle (glasses for rakı, litres for wine from the bucket).")]
        [Min(1)] public int amount = 8;
        [Tooltip("What a bottle costs (rakı-balık adds this to the fish).")]
        [Min(0)] public int price = 15;
        [Tooltip("How much one serving gets you drunk (1 = barely, 10 = knocks you over).")]
        [Range(1, 10)] public int drunkenness = 7;
        [Tooltip("How good it tastes (1 = awful, 10 = heavenly).")]
        [Range(1, 10)] public int taste = 8;
        [Header("Selling (the giant bottle's tap)")]
        [Tooltip("What a villager pays for one litre of it at the giant bottle's tap.")]
        [Min(0)] public float pricePerLitre = 2f;
        [Header("Recipe")]
        [Tooltip("Litres made from one grape (Köpek Öldüren: 1 grape → 1 L).")]
        [Min(0.01f)] public float litresPerGrape = 1f;
        [Tooltip("How it is made, in a line (shown when the steps say nothing more).")]
        public string recipe = "Grapes → press → ferment";
        [Tooltip("What kind of drink it is (\"Cheap red wine\", \"Cocktail\").")]
        public string kind = "";
        [Tooltip("What goes in. Grapes = red grapes.")]
        public ResourceType[] ingredients = { };
        [Tooltip("The production chain, in order.")]
        public RecipeStep[] steps = { };
        [Tooltip("Place in the recipe book (lowest first).")]
        public int bookOrder = 100;
        [Tooltip("Colour of the drink in a glass.")]
        public Color liquidColor = new Color(0.94f, 0.94f, 0.9f, 0.92f);
        [TextArea] public string description = "Aniseed spirit. Add water and it turns milky white: lion's milk.";

        public string TasteWord => taste >= 9 ? "Heavenly" : taste >= 7 ? "Delicious" : taste >= 5 ? "Not bad" : taste >= 3 ? "Rough" : "Awful";

        /// <summary>"Taste 8/10 · Strength 7/10".</summary>
        public string Stats => $"Taste {taste}/10 · Strength {drunkenness}/10";

        static readonly Dictionary<string, Drink> cache = new Dictionary<string, Drink>();

        /// <summary>Resources/Drinks/<paramref name="id"/>.prefab's drink, or null.</summary>
        public static Drink Load(string id)
        {
            if (cache.TryGetValue(id, out var d) && d != null) return d;
            var go = Resources.Load<GameObject>($"{Folder}/{id}");
            d = go ? go.GetComponent<Drink>() : null;
            cache[id] = d;
            return d;
        }

        static Drink[] all;

        /// <summary>Every drink in Resources/Drinks, in recipe-book order.</summary>
        public static Drink[] All => all ??= Resources.LoadAll<GameObject>(Folder)
            .Select(g => g.GetComponent<Drink>()).Where(d => d != null)
            .OrderBy(d => d.bookOrder).ThenBy(d => d.displayName).ToArray();

        /// <summary>The prefab name: what <see cref="Load"/> takes and what a bucket remembers.</summary>
        public string Id => gameObject.name;

        /// <summary>"Vodka + Peach Liqueur + Fruit Juice".</summary>
        public string IngredientsText => ingredients == null || ingredients.Length == 0 ? "—" : string.Join(" + ", ingredients.Select(RecipeBook.IngredientName));

        /// <summary>"Press → Ferment".</summary>
        public string ChainText => steps == null || steps.Length == 0 ? recipe : string.Join(" → ", steps.Select(RecipeBook.StepName));

        /// <summary>Every ingredient has a source and every step a station.</summary>
        public bool CanBeMade => steps != null && steps.Length > 0 && steps.All(RecipeBook.IsBuilt)
                                 && ingredients != null && ingredients.All(RecipeBook.HasSource);

        /// <summary>A mixer drink: its only step is <see cref="RecipeStep.Mix"/>.</summary>
        public bool IsMixed => steps != null && steps.Length == 1 && steps[0] == RecipeStep.Mix;

        public static Drink Raki => Load("Raki");
        /// <summary>The bottle's wine: Köpek Öldüren (Resources/Drinks/Wine).</summary>
        public static Drink Wine => Load("Wine");

        static readonly Dictionary<string, Texture2D> icons = new Dictionary<string, Texture2D>();

        /// <summary>The recipe-book picture: Resources/UI/Drinks/&lt;id&gt;.png (rendered by Art/drink_icons.py), or null.</summary>
        public Texture2D Icon
        {
            get
            {
                if (!icons.TryGetValue(Id, out var t)) icons[Id] = t = Resources.Load<Texture2D>($"UI/Drinks/{Id}");
                return t;
            }
        }

        /// <summary>"2 / L".</summary>
        public string PriceText => $"{pricePerLitre:0.##} / L";
    }
}
