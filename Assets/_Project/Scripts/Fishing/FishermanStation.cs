using System.Text;
using Mirror;
using UnityEngine;
using Vineyard.NPC;
using Vineyard.Winery;

namespace Vineyard.Fishing
{
    /// <summary>
    /// The fisherman in the hut by the stream. Click him to talk: a speech bubble (<see cref="FishermanDialog"/>)
    /// offers <see cref="InteractionPart.FishermanSell"/>: he buys every fish you carry (team money).
    /// The clickable collider sits on the villager (<see cref="fisherman"/>), not on the hut.
    /// </summary>
    public class FishermanStation : WineryStation
    {
        [Tooltip("The villager standing in the hut (a scene object, stationary).")]
        public Villager fisherman;

        public static string PriceList()
        {
            var t = FishTable.Instance;
            if (t == null) return "";
            var sb = new StringBuilder();
            foreach (var f in t.fish)
            {
                if (!f) continue;
                if (sb.Length > 0) sb.Append("  ·  ");
                sb.Append(f.displayName).Append(' ').Append(f.sellPrice);
            }
            return sb.ToString();
        }

        public override InteractionPrompt GetPrompt(WineryInteractable target, PlayerBucket bucket)
        {
            string title = string.IsNullOrEmpty(displayName) ? "Fisherman" : displayName;
            var fish = bucket ? bucket.GetComponent<PlayerFish>() : null;
            switch (target.part)
            {
                case InteractionPart.FishermanSell:
                    if (fish == null || fish.Total == 0) return Blocked(title, PriceList(), "You have no fish");
                    return Action(title, PriceList(), $"Sell {fish.Total} fish (+{fish.Value} money)");
                default:
                    string bag = fish != null && fish.Total > 0 ? $"You carry {fish.Total} fish (worth {fish.Value})" : "Buys fish";
                    return Action(title, bag, "Talk");
            }
        }

        /// <summary>Talking opens the speech bubble locally; the host has nothing to do for it.</summary>
        public override void ClientPredict(WineryInteractable target, PlayerBucket bucket)
        {
            if (target.part != InteractionPart.FishermanTalk || bucket == null) return;
            var dialog = bucket.GetComponent<FishermanDialog>();
            if (dialog != null) dialog.Show(this);
        }

        [Server]
        public override string ServerInteract(WineryInteractable target, PlayerBucket bucket, out bool success, out string floatText)
        {
            success = false; floatText = null;
            if (target.part != InteractionPart.FishermanSell) return null;
            var bank = GiantWineBottleController.Instance;
            var fish = bucket ? bucket.GetComponent<PlayerFish>() : null;
            if (fish == null || fish.Total == 0) return "You have no fish to sell";
            if (bank == null) return "I have no money today";
            int money = fish.ServerSellAll(out int sold);
            bank.ServerAddMoney(money);
            success = true;
            floatText = $"+{money} Money";
            return $"Thanks! {sold} fish — here's {money} money";
        }
    }
}
