using UnityEngine;
using Vineyard.Winery;

namespace Vineyard.Fishing
{
    /// <summary>
    /// The fishable water (trigger boxes laid over the stream by Tools > Vineyard > Setup Fishing).
    /// Click it to cast: the host opens a session for that player and the local <see cref="FishingMinigame"/> starts.
    /// </summary>
    public class FishingSpot : WineryStation
    {
        public override InteractionPrompt GetPrompt(WineryInteractable target, PlayerBucket bucket)
        {
            string title = string.IsNullOrEmpty(displayName) ? "Stream" : displayName;
            var fish = bucket ? bucket.GetComponent<PlayerFish>() : null;
            if (fish == null) return Blocked(title, "", "Can't fish");
            if (!PlayerHands.HoldsRod(bucket))
                return Blocked(title, "Buy one in the fishing hut — or pick yours up", "You need a fishing rod");
            var game = bucket.GetComponent<FishingMinigame>();
            if (game != null && game.Active) return Blocked(title, "", "Already fishing");
            string status = fish.Total > 0 ? $"Fish in your bag: {fish.Total} (worth {fish.Value})" : "Sell your catch to the fisherman";
            return Action(title, status, "Fish");
        }

        public override void ClientPredict(WineryInteractable target, PlayerBucket bucket)
        {
            var game = bucket ? bucket.GetComponent<FishingMinigame>() : null;
            if (game != null) game.Begin(target);
        }

        public override string ServerInteract(WineryInteractable target, PlayerBucket bucket, out bool success, out string floatText)
        {
            success = false; floatText = null;
            var fish = bucket ? bucket.GetComponent<PlayerFish>() : null;
            if (fish == null) return "Can't fish";
            if (!PlayerHands.HoldsRod(bucket)) return "You need a fishing rod";
            fish.ServerBeginSession(this);
            success = true;
            return null;   // the minigame does the talking
        }

        public override Vector3 PourPoint(WineryInteractable target) => target ? target.FeedbackPoint : transform.position;
    }
}
