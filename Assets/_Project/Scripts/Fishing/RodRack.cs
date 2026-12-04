using Mirror;
using UnityEngine;
using Vineyard.Winery;

namespace Vineyard.Fishing
{
    /// <summary>
    /// Rods for sale inside the fishing hut. Click one to buy a rod with team money: it goes into your hands, and
    /// whatever you held (bucket / hammer) is put down at your feet. You need a rod in hand to fish.
    /// </summary>
    public class RodRack : WineryStation
    {
        [Tooltip("Price of one fishing rod (team money).")]
        [SyncVar] public int price = 10;

        static bool CanAfford(int p)
        {
            var bank = GiantWineBottleController.Instance;
            return bank != null && bank.Money + 1e-6 >= p;
        }

        public override InteractionPrompt GetPrompt(WineryInteractable target, PlayerBucket bucket)
        {
            const string title = "Fishing Rod";
            string status = $"Price {price} · cast it into the stream to fish";
            if (bucket == null) return Blocked(title, status, "");
            if (PlayerHands.HoldsRod(bucket)) return Blocked(title, status, "You already have a rod");
            if (bucket.IsBusy) return Blocked(title, status, "Hands busy");
            if (!CanAfford(price)) return Blocked(title, status, $"Not enough money ({price})");
            string held = PlayerHands.Held(bucket);
            return Action(title, status, $"Buy a fishing rod — {price}" + (held != null ? $" ({held.ToLowerInvariant()} is put down)" : ""));
        }

        [Server]
        public override string ServerInteract(WineryInteractable target, PlayerBucket bucket, out bool success, out string floatText)
        {
            success = false; floatText = null;
            if (target.part != InteractionPart.RodRack || bucket == null) return null;
            var rod = bucket.GetComponent<PlayerRod>();
            if (rod == null) return null;
            if (rod.HasRod) return "You already have a rod";
            if (bucket.IsBusy) return "Hands busy";
            var bank = GiantWineBottleController.Instance;
            if (bank == null || !bank.ServerTrySpend(price)) return $"Not enough money ({price})";

            var player = bucket.transform;
            Vector3 spot = WorldBucket.FindGroundSpot(player.position, -player.forward, 0.7f);
            if (!PlayerHands.ServerDropHeld(bucket, spot, player.eulerAngles.y))
            {
                bank.ServerAddMoney(price);
                return "Hands busy";
            }
            rod.ServerGiveRod();
            success = true;
            floatText = $"-{price}";
            return "Bought a fishing rod — click the stream to fish";
        }

        public override Vector3 PourPoint(WineryInteractable target) => target ? target.FeedbackPoint : transform.position;
    }
}
