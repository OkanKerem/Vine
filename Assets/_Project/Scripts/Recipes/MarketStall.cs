using Mirror;
using UnityEngine;
using Vineyard.Drinks;
using Vineyard.Winery;

namespace Vineyard.Recipes
{
    /// <summary>
    /// The market stall: recipe ingredients the village doesn't grow, bought with team money straight into the bucket
    /// (it fills up to the bucket's free space, or to what the team can pay). One clickable crate / jug per good:
    /// <see cref="InteractionPart.MarketBuy"/> with index = position in <see cref="goods"/>.
    /// Built by Tools > Vineyard > Setup Recipes (Village/Recipes).
    /// </summary>
    public class MarketStall : WineryStation
    {
        [Tooltip("What is sold; index = the WineryInteractable's index.")]
        public ResourceType[] goods = { ResourceType.Vodka, ResourceType.PeachLiqueur, ResourceType.FruitJuice };
        [Tooltip("Team money per litre (per unit) of each good, same order as goods.")]
        public float[] prices = { 3f, 2f, 1f };

        public ResourceType Good(int i) => goods != null && i >= 0 && i < goods.Length ? goods[i] : ResourceType.Empty;
        public float Price(int i) => prices != null && prices.Length > 0 ? prices[Mathf.Clamp(i, 0, prices.Length - 1)] : 1f;

        static double Money => GiantWineBottleController.Instance != null ? GiantWineBottleController.Instance.Money : 0;
        static string Fmt(double m) => GiantWineBottleController.FormatMoney(m);

        string Status(int i) => $"{RecipeBook.IngredientName(Good(i))} · {Price(i):0.##} money / {(Good(i).IsLiquid() ? "L" : "unit")} · team money {Fmt(Money)}";

        public override InteractionPrompt GetPrompt(WineryInteractable target, PlayerBucket bucket)
        {
            const string title = "Market Stall";
            int i = target ? target.index : 0;
            var t = Good(i);
            if (t == ResourceType.Empty) return Blocked(title, "", "Nothing for sale");
            string status = Status(i);
            if (bucket == null) return Blocked(title, status, "");
            if (!bucket.HasBucket) return Blocked(title, status, "No bucket — pick one up");
            string why = CannotReceive(bucket, t);
            if (why != null) return Blocked(title, status, why);
            float price = Price(i);
            int afford = price > 0f ? Mathf.FloorToInt((float)(Money / price) + 1e-4f) : bucket.Free;
            int n = Mathf.Min(bucket.Free, afford);
            if (n <= 0) return Blocked(title, status, $"Not enough money — {Fmt(price)} per {(t.IsLiquid() ? "litre" : "unit")}");
            return Action(title, status, $"Buy {t.Amount(n)} — {Fmt(n * price)} money");
        }

        [Server]
        public override string ServerInteract(WineryInteractable target, PlayerBucket bucket, out bool success, out string floatText)
        {
            success = false; floatText = null;
            if (target.part != InteractionPart.MarketBuy || bucket == null) return null;
            int i = target.index;
            var t = Good(i);
            if (t == ResourceType.Empty) return null;
            if (!bucket.HasBucket) return "No bucket — pick one up";
            if (!bucket.CanHold(t)) return "Wrong Resource Type";
            var bank = GiantWineBottleController.Instance;
            if (bank == null) return "No money yet";
            float price = Price(i);
            int afford = price > 0f ? Mathf.FloorToInt((float)(bank.Money / price) + 1e-4f) : bucket.Free;
            int n = Mathf.Min(bucket.Free, afford);
            if (bucket.Free <= 0) return "Bucket Full";
            if (n <= 0) return "Not enough money";
            if (!bank.ServerTrySpend(n * price)) return "Not enough money";
            int added = bucket.ServerAdd(t, n);
            if (added < n) bank.ServerAddMoney((n - added) * price);   // never charge for what didn't fit
            if (added <= 0) return "Bucket Full";
            success = true;
            floatText = $"-{Fmt(added * price)} Money";
            return $"Bought {t.Amount(added)} for {Fmt(added * price)}";
        }
    }
}
