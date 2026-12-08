using System.Text;
using Mirror;
using UnityEngine;
using Vineyard.Dining;
using Vineyard.Drinks;
using Vineyard.NPC;
using Vineyard.Winery;

namespace Vineyard.Fishing
{
    /// <summary>
    /// The fisherman in the hut by the stream. Click him to talk: a speech bubble (<see cref="FishermanDialog"/>)
    /// offers two things, each sent back here as its own part:
    ///  * <see cref="InteractionPart.FishermanSell"/>: he buys every fish you carry (team money).
    ///  * <see cref="InteractionPart.FishermanRakiBalik"/>: pay for rakı-balık — a grilled fish on the
    ///    <see cref="DinnerTable"/> for every player in the game and a bottle of rakı (<see cref="DinnerTable.drink"/>).
    ///  * <see cref="InteractionPart.FishermanFinish"/>: ends the evening — clears the table, the clarinet stops.
    /// The clickable collider sits on the villager (<see cref="fisherman"/>), not on the hut.
    /// </summary>
    public class FishermanStation : WineryStation
    {
        [Tooltip("The villager standing in the hut (a scene object, stationary).")]
        public Villager fisherman;
        [Tooltip("Where rakı-balık is served.")]
        public DinnerTable table;
        [Tooltip("Price of one grilled fish for rakı-balık; the bottle's own price is added.")]
        [SyncVar] public int fishPricePerPerson = 5;

        /// <summary>
        /// Scenes set up before "Finish the rakı-balık" existed have no part for it, so the dialog button did nothing.
        /// Adds the missing part at runtime (every peer does the same, so host and clients agree), next to the sell option.
        /// </summary>
        void Awake()
        {
            if (interactables == null || Find(InteractionPart.FishermanFinish, 0) != null) return;
            WineryInteractable like = Find(InteractionPart.FishermanSell, 0) ?? Find(InteractionPart.FishermanTalk, 0);
            if (like == null) return;
            var go = new GameObject("Option_FinishRakiBalik (runtime)");
            go.transform.SetParent(like.transform, false);
            var wi = go.AddComponent<WineryInteractable>();
            wi.station = this; wi.part = InteractionPart.FishermanFinish; wi.index = 0;
            wi.highlightRenderers = new Renderer[0];
            wi.colliders = like.colliders;
            var list = new System.Collections.Generic.List<WineryInteractable>(interactables) { wi };
            interactables = list.ToArray();
        }

        static Player.NetworkPlayer[] players = new Player.NetworkPlayer[0];
        static float playersAt = -1f;

        /// <summary>Players in the game (everyone gets a fish).</summary>
        public static int PlayerCount
        {
            get
            {
                if (NetworkServer.active)
                {
                    int n = 0;
                    foreach (var c in NetworkServer.connections.Values) if (c != null && c.identity != null) n++;
                    return Mathf.Max(1, n);
                }
                if (Time.unscaledTime - playersAt > 0.5f || playersAt < 0f)
                {
                    players = FindObjectsByType<Player.NetworkPlayer>(FindObjectsSortMode.None);
                    playersAt = Time.unscaledTime;
                }
                return Mathf.Max(1, players.Length);
            }
        }

        /// <summary>How many plates rakı-balık fills now.</summary>
        public int MealPeople => table != null ? Mathf.Clamp(PlayerCount, 1, Mathf.Max(1, table.SeatCount)) : PlayerCount;

        public int MealPrice(int people)
        {
            var d = table != null && table.drink != null ? table.drink : Drink.Raki;
            return fishPricePerPerson * people + (d ? d.price : 0);
        }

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

        /// <summary>Why rakı-balık can't be ordered now, or null.</summary>
        public string RakiBalikBlocked()
        {
            if (table == null) return "No table to serve at";
            if (table.HasFish) return "The table is set — eat the fish first";
            var bank = GiantWineBottleController.Instance;
            int price = MealPrice(MealPeople);
            if (bank == null || bank.Money + 1e-6 < price) return $"Not enough money ({price})";
            return null;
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
                case InteractionPart.FishermanRakiBalik:
                {
                    string why = RakiBalikBlocked();
                    string status = $"For {MealPeople}: {MealPrice(MealPeople)} money";
                    return why != null ? Blocked(title, status, why) : Action(title, status, "Rakı-balık");
                }
                case InteractionPart.FishermanFinish:
                    if (table == null || !table.MealActive) return Blocked(title, "", "No rakı-balık going on");
                    return Action(title, "Clears the table, the music stops", "Finish the rakı-balık");
                default:
                    string bag = fish != null && fish.Total > 0 ? $"You carry {fish.Total} fish (worth {fish.Value})" : "Buys fish · serves rakı-balık";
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
            var bank = GiantWineBottleController.Instance;
            switch (target.part)
            {
                case InteractionPart.FishermanSell:
                {
                    var fish = bucket ? bucket.GetComponent<PlayerFish>() : null;
                    if (fish == null || fish.Total == 0) return "You have no fish to sell";
                    if (bank == null) return "I have no money today";
                    int money = fish.ServerSellAll(out int sold);
                    bank.ServerAddMoney(money);
                    success = true;
                    floatText = $"+{money} Money";
                    return $"Thanks! {sold} fish — here's {money} money";
                }
                case InteractionPart.FishermanRakiBalik:
                {
                    if (table == null) return "No table to serve at";
                    if (table.HasFish) return "The table is already set — eat your fish first!";
                    int people = MealPeople;
                    int price = MealPrice(people);
                    if (bank == null || !bank.ServerTrySpend(price)) return $"That's {price} money — you don't have enough";
                    table.ServerServe(people);
                    success = true;
                    floatText = $"-{price}";
                    return $"Rakı-balık for {people}! Sit at the table — afiyet olsun!";
                }
                case InteractionPart.FishermanFinish:
                {
                    if (table == null || !table.MealActive) return "There's no rakı-balık going on";
                    table.ServerFinish();
                    success = true;
                    return "Good night then! I'll clear the table.";
                }
            }
            return null;
        }
    }
}
