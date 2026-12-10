using Mirror;
using UnityEngine;
using Vineyard.Winery;

namespace Vineyard.Guard
{
    /// <summary>
    /// The guard's rack by the vineyard: a wooden club (part index 0) and a slingshot (index 1). Click one to buy it
    /// with team money: it goes into your hands, and whatever you held is put down at your feet.
    /// Built by Tools > Vineyard > Setup Vineyard Guard (Village/Guard).
    /// </summary>
    public class WeaponRack : WineryStation
    {
        [Tooltip("Prices (team money). 0 = free.")]
        [SyncVar] public int clubPrice = 8;
        [SyncVar] public int slingshotPrice = 15;

        public static WeaponKind KindOf(WineryInteractable target) => target != null && target.index == 1 ? WeaponKind.Slingshot : WeaponKind.Club;
        public int Price(WeaponKind k) => k == WeaponKind.Slingshot ? slingshotPrice : clubPrice;

        static bool CanAfford(int p)
        {
            if (p <= 0) return true;
            var bank = GiantWineBottleController.Instance;
            return bank != null && bank.Money + 1e-6 >= p;
        }

        public override InteractionPrompt GetPrompt(WineryInteractable target, PlayerBucket bucket)
        {
            var k = KindOf(target);
            int price = Price(k);
            string title = WeaponTable.Name(k);
            string use = k == WeaponKind.Club ? "[LMB] swing at thieves up close" : "Hold [LMB] to pull, let go to shoot";
            string status = price > 0 ? $"Price {price} · {use}" : use;
            if (bucket == null) return Blocked(title, status, "");
            var pw = bucket.GetComponent<PlayerWeapon>();
            if (pw != null && pw.Held == k) return Blocked(title, status, $"You already have a {title.ToLowerInvariant()}");
            if (bucket.IsBusy) return Blocked(title, status, "Hands busy");
            if (!CanAfford(price)) return Blocked(title, status, $"Not enough money ({price})");
            string held = PlayerHands.Held(bucket);
            string verb = price > 0 ? $"Buy the {title.ToLowerInvariant()} — {price}" : $"Take the {title.ToLowerInvariant()}";
            return Action(title, status, verb + (held != null ? $" ({held.ToLowerInvariant()} is put down)" : ""));
        }

        [Server]
        public override string ServerInteract(WineryInteractable target, PlayerBucket bucket, out bool success, out string floatText)
        {
            success = false; floatText = null;
            if (target.part != InteractionPart.WeaponRack || bucket == null) return null;
            var pw = bucket.GetComponent<PlayerWeapon>();
            if (pw == null) return null;
            var k = KindOf(target);
            string name = WeaponTable.Name(k).ToLowerInvariant();
            if (pw.Held == k) return $"You already have a {name}";
            if (bucket.IsBusy) return "Hands busy";
            int price = Price(k);
            var bank = GiantWineBottleController.Instance;
            if (price > 0 && (bank == null || !bank.ServerTrySpend(price))) return $"Not enough money ({price})";

            var player = bucket.transform;
            Vector3 spot = WorldBucket.FindGroundSpot(player.position, -player.forward, 0.7f);
            if (!PlayerHands.ServerDropHeld(bucket, spot, player.eulerAngles.y))
            {
                if (price > 0) bank.ServerAddMoney(price);
                return "Hands busy";
            }
            pw.ServerGive(k);
            success = true;
            floatText = price > 0 ? $"-{price}" : null;
            return k == WeaponKind.Club ? "Took the club — swing at grape thieves" : "Took the slingshot — hold and release to shoot";
        }

        public override Vector3 PourPoint(WineryInteractable target) => target ? target.FeedbackPoint : transform.position;
    }
}
