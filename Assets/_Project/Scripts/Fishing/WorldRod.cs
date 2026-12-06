using Mirror;
using UnityEngine;
using Vineyard.Winery;

namespace Vineyard.Fishing
{
    /// <summary>
    /// A fishing rod lying on the ground (put down with [Q]). Click it to pick it up; whatever is in your hands
    /// (bucket / hammer) is put down where the rod was. Spawned by the host from Resources/WorldRod
    /// (registered in <see cref="Vineyard.Networking.GameNetworkManager"/>).
    /// </summary>
    public class WorldRod : WineryStation
    {
        public const string ResourcePath = "WorldRod";

        static GameObject prefab;
        public static GameObject Prefab => prefab != null ? prefab : prefab = Resources.Load<GameObject>(ResourcePath);

        public override InteractionPrompt GetPrompt(WineryInteractable target, PlayerBucket bucket)
        {
            const string title = "Fishing Rod";
            const string status = "Cast it into the stream";
            if (bucket == null) return Blocked(title, "", "");
            if (bucket.IsBusy) return Blocked(title, status, "Hands busy");
            if (PlayerHands.HoldsRod(bucket)) return Blocked(title, status, "You already have a rod");
            string held = PlayerHands.Held(bucket);
            return Action(title, status, held != null ? $"Swap {held.ToLowerInvariant()} for the rod" : "Pick up");
        }

        [Server]
        public override string ServerInteract(WineryInteractable target, PlayerBucket bucket, out bool success, out string floatText)
        {
            success = false; floatText = null;
            if (target.part != InteractionPart.RodPickup || bucket == null || bucket.IsBusy) return null;
            var rod = bucket.GetComponent<PlayerRod>();
            if (rod == null || rod.HasRod) return null;
            if (!PlayerHands.ServerDropHeld(bucket, transform.position, transform.eulerAngles.y)) return null;
            rod.ServerGiveRod();
            NetworkServer.Destroy(gameObject);
            success = true;
            return "Picked up the fishing rod";
        }

        /// <summary>Host: lay a rod on the ground.</summary>
        [Server]
        public static WorldRod ServerSpawn(Vector3 position, float yaw)
        {
            if (Prefab == null) { Debug.LogError($"[Fishing] Resources/{ResourcePath} prefab missing — run Tools > Vineyard > Setup Fishing."); return null; }
            var go = Instantiate(Prefab, position, Quaternion.Euler(0f, yaw, 0f));
            NetworkServer.Spawn(go);
            return go.GetComponent<WorldRod>();
        }
    }
}
