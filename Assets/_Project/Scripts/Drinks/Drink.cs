using System.Collections.Generic;
using UnityEngine;

namespace Vineyard.Drinks
{
    /// <summary>
    /// A drink: put it on a bottle prefab (Resources/Drinks/Raki.prefab is Rakı.fbx with this component). The numbers
    /// are read by the host when someone drinks: <see cref="drunkenness"/> raises the drinker's
    /// <see cref="PlayerDrunk"/> level, <see cref="taste"/> decides what they say about it.
    /// Wine from the bucket uses Resources/Drinks/Wine.prefab. Add a new drink: a prefab in Resources/Drinks with this.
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
        [Tooltip("How it is made, in a line (mixing comes later).")]
        public string recipe = "Grapes → press → ferment";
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

        public static Drink Raki => Load("Raki");
        /// <summary>The bottle's wine: Köpek Öldüren (Resources/Drinks/Wine).</summary>
        public static Drink Wine => Load("Wine");

        /// <summary>"2 / L".</summary>
        public string PriceText => $"{pricePerLitre:0.##} / L";
    }
}
