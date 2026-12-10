using UnityEngine;
using Vineyard.Building;
using Vineyard.Fishing;
using Vineyard.Guard;

namespace Vineyard.Winery
{
    /// <summary>
    /// Hands hold one thing at a time: the bucket, the hammer, the fishing rod or a guard weapon (club / slingshot). Host helpers for swapping.
    /// </summary>
    public static class PlayerHands
    {
        public static bool HoldsHammer(Component player)
        {
            var b = player ? player.GetComponent<PlayerBuilder>() : null;
            return b != null && b.HasHammer;
        }

        public static bool HoldsRod(Component player)
        {
            var r = player ? player.GetComponent<PlayerRod>() : null;
            return r != null && r.HasRod;
        }

        public static bool HoldsWeapon(Component player)
        {
            var w = player ? player.GetComponent<PlayerWeapon>() : null;
            return w != null && w.HasWeapon;
        }

        /// <summary>Something other than the bucket: hammer, rod or weapon.</summary>
        public static bool HoldsTool(Component player) => HoldsHammer(player) || HoldsRod(player) || HoldsWeapon(player);

        /// <summary>"Hammer", "Fishing rod", "Wooden Club", "Slingshot", "Bucket" or null for empty hands.</summary>
        public static string Held(PlayerBucket bucket)
        {
            if (HoldsHammer(bucket)) return "Hammer";
            if (HoldsRod(bucket)) return "Fishing rod";
            if (HoldsWeapon(bucket)) return WeaponTable.Name(bucket.GetComponent<PlayerWeapon>().Held);
            return bucket != null && bucket.HasBucket ? "Bucket" : null;
        }

        /// <summary>
        /// Host only: puts whatever the player holds on the ground at <paramref name="position"/> (bucket with its
        /// contents, hammer or rod). False if the hands are busy (pouring) and nothing changed.
        /// </summary>
        public static bool ServerDropHeld(PlayerBucket bucket, Vector3 position, float yaw)
        {
            if (bucket == null || bucket.IsBusy) return false;
            var builder = bucket.GetComponent<PlayerBuilder>();
            if (builder != null && builder.HasHammer && builder.ServerTakeHammer()) WorldHammer.ServerSpawn(position, yaw);
            var rod = bucket.GetComponent<PlayerRod>();
            if (rod != null && rod.HasRod && rod.ServerTakeRod()) WorldRod.ServerSpawn(position, yaw);
            var weapon = bucket.GetComponent<PlayerWeapon>();
            if (weapon != null && weapon.HasWeapon && weapon.ServerTake(out var kind)) WorldWeapon.ServerSpawn(position, yaw, kind);
            if (bucket.HasBucket)
            {
                if (!bucket.ServerTakeBucket(out var t, out int n, out int cap, out string d)) return false;
                WorldBucket.ServerSpawn(position, yaw, t, n, cap, d);
            }
            return true;
        }
    }
}
