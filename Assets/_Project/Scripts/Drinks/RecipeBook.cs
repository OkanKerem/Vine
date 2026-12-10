using Vineyard.Winery;

namespace Vineyard.Drinks
{
    /// <summary>One production step of a recipe. Stored in prefabs as ints: append only.</summary>
    public enum RecipeStep : byte
    {
        Press = 0,
        Ferment = 1,
        Distill = 2,
        Age = 3,
        /// <summary>Grain processing: barley is cracked and malted.</summary>
        Mill = 4,
        /// <summary>Malt left longer in the grain station: dark malt for stout.</summary>
        Roast = 5,
        Mix = 6,
    }

    /// <summary>
    /// What the recipes can use today. A recipe is makeable when each step has a station in the world and each
    /// ingredient a source (the vineyard, or the market stall). Extend these when a new station or crop lands.
    /// </summary>
    public static class RecipeBook
    {
        /// <summary>A station for this step is in the game.</summary>
        public static bool IsBuilt(RecipeStep s) => s == RecipeStep.Press || s == RecipeStep.Ferment || s == RecipeStep.Mix;

        /// <summary>The market stall sells it (team money).</summary>
        public static bool SoldAtMarket(ResourceType t) =>
            t == ResourceType.Vodka || t == ResourceType.PeachLiqueur || t == ResourceType.FruitJuice;

        /// <summary>The player can get it: grown in the vineyard or sold at the market.</summary>
        public static bool HasSource(ResourceType t) => t == ResourceType.Grapes || SoldAtMarket(t);

        /// <summary>Ingredient name in a recipe (the vineyard's grapes are the red ones).</summary>
        public static string IngredientName(ResourceType t) => t == ResourceType.Grapes ? "Red Grapes" : t.Label();

        public static string StepName(RecipeStep s)
        {
            switch (s)
            {
                case RecipeStep.Press: return "Press";
                case RecipeStep.Ferment: return "Ferment";
                case RecipeStep.Distill: return "Distill";
                case RecipeStep.Age: return "Age";
                case RecipeStep.Mill: return "Grain mill";
                case RecipeStep.Roast: return "Roast";
                case RecipeStep.Mix: return "Mix";
                default: return s.ToString();
            }
        }
    }
}
