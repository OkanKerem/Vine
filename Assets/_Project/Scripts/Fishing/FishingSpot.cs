using UnityEngine;
using Vineyard.Winery;

namespace Vineyard.Fishing
{
    /// <summary>
    /// The fishable water (trigger boxes laid over the stream by Tools > Vineyard > Setup Fishing).
    /// Click it to cast: the host opens a session for that player and the local <see cref="FishingMinigame"/> starts.
    /// With a bucket in hand instead of a rod, clicking fills the bucket with water (for withered grapevines).
    /// </summary>
    public class FishingSpot : WineryStation
    {
        public override InteractionPrompt GetPrompt(WineryInteractable target, PlayerBucket bucket)
        {
            string title = string.IsNullOrEmpty(displayName) ? "Stream" : displayName;
            var fish = bucket ? bucket.GetComponent<PlayerFish>() : null;
            if (fish == null) return Blocked(title, "", "Can't fish");
            if (!PlayerHands.HoldsRod(bucket))
            {
                if (bucket != null && bucket.HasBucket)
                {
                    if (!bucket.CanHold(ResourceType.Water)) return Blocked(title, "Water brings withered grapevines back", HoldsOther(bucket));
                    if (bucket.Free <= 0) return Blocked(title, "Water brings withered grapevines back", "Bucket Full");
                    return Action(title, "Water brings withered grapevines back", $"Fill Bucket With Water — {bucket.Free} L");
                }
                return Blocked(title, "Buy one in the fishing hut — or pick yours up", "You need a fishing rod");
            }
            var game = bucket.GetComponent<FishingMinigame>();
            if (game != null && game.Active) return Blocked(title, "", "Already fishing");
            string status = fish.Total > 0 ? $"Fish in your bag: {fish.Total} (worth {fish.Value})" : "Sell your catch to the fisherman";
            return Action(title, status, "Fish");
        }

        public override void ClientPredict(WineryInteractable target, PlayerBucket bucket)
        {
            if (!PlayerHands.HoldsRod(bucket)) return;   // filling a bucket with water
            var game = bucket ? bucket.GetComponent<FishingMinigame>() : null;
            if (game != null) game.Begin(target);
        }

        public override string ServerInteract(WineryInteractable target, PlayerBucket bucket, out bool success, out string floatText)
        {
            success = false; floatText = null;
            var fish = bucket ? bucket.GetComponent<PlayerFish>() : null;
            if (fish == null) return "Can't fish";
            if (!PlayerHands.HoldsRod(bucket))
            {
                if (bucket == null || !bucket.HasBucket) return "You need a fishing rod";
                if (!bucket.CanHold(ResourceType.Water)) return "Wrong Resource Type";
                int n = bucket.ServerAdd(ResourceType.Water, bucket.Free);
                if (n <= 0) return "Bucket Full";
                success = true; floatText = $"+{n} L Water";
                return $"Filled {n} L of water";
            }
            fish.ServerBeginSession(this);
            success = true;
            return null;   // the minigame does the talking
        }

        public override Vector3 PourPoint(WineryInteractable target) => target ? target.FeedbackPoint : transform.position;
    }
}
