using System.Collections.Generic;
using UnityEngine;

namespace Vineyard.Fishing
{
    /// <summary>
    /// Everything that can be caught, with the minigame tuning. Lives at Resources/Fishing/FishTable.asset
    /// (created by Tools > Vineyard > Setup Fishing; re-running it keeps your edits).
    /// Host and clients read the same asset: the host rolls the fish and pays, clients only show it.
    /// The order matters: players' fish counts are stored by index, so add new fish at the end.
    /// </summary>
    [CreateAssetMenu(menuName = "Vineyard/Fish Table", fileName = "FishTable")]
    public class FishTable : ScriptableObject
    {
        public const string ResourcePath = "Fishing/FishTable";

        public List<FishData> fish = new List<FishData>();

        [Header("Minigame")]
        [Tooltip("Green hits needed to land a fish.")]
        [Min(1)] public int hitsNeeded = 3;
        [Tooltip("Width of the green zone at the start, as a fraction of the bar.")]
        [Range(0.05f, 0.9f)] public float startZone = 0.3f;
        [Tooltip("Each hit multiplies the green zone by this (smaller = harder).")]
        [Range(0.2f, 1f)] public float shrinkPerHit = 0.62f;
        [Tooltip("Marker speed in bar widths per second.")]
        [Min(0.1f)] public float markerSpeed = 0.85f;
        [Tooltip("Extra marker speed per hit (0.2 = 20 % faster each step).")]
        [Min(0f)] public float speedUpPerHit = 0.2f;
        [Tooltip("Host check: a catch faster than this after casting is refused (s).")]
        [Min(0f)] public float minSeconds = 1f;

        [Header("Visuals")]
        [Tooltip("Rod model held while fishing (needs children Rod_LineTip and Rod_ReelHandle for the grip).")]
        public GameObject rodModel;

        static FishTable cached;
        public static FishTable Instance => cached != null ? cached : cached = Resources.Load<FishTable>(ResourcePath);

        public FishData Get(int i) => i >= 0 && i < fish.Count ? fish[i] : null;

        public float TotalWeight
        {
            get
            {
                float t = 0f;
                foreach (var f in fish) if (f) t += Mathf.Max(0f, f.weight);
                return t;
            }
        }

        /// <summary>0..1 chance of fish <paramref name="i"/>.</summary>
        public float Chance(int i)
        {
            var f = Get(i);
            float total = TotalWeight;
            return f && total > 0f ? Mathf.Max(0f, f.weight) / total : 0f;
        }

        /// <summary>Random fish index by weight, or -1 if the table is empty.</summary>
        public int Roll()
        {
            float total = TotalWeight;
            if (total <= 0f) return -1;
            float r = Random.value * total;
            for (int i = 0; i < fish.Count; i++)
            {
                if (!fish[i]) continue;
                r -= Mathf.Max(0f, fish[i].weight);
                if (r < 0f) return i;
            }
            for (int i = fish.Count - 1; i >= 0; i--) if (fish[i] && fish[i].weight > 0f) return i;   // float edge case
            return -1;
        }
    }
}
