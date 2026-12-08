using System;
using Mirror;
using UnityEngine;
using UnityEngine.InputSystem;
using Vineyard.Winery;

namespace Vineyard.Drinks
{
    /// <summary>
    /// How drunk a player is: 0..100, owned by the host, synced to everyone. Every serving adds
    /// <see cref="Drink.drunkenness"/> × <see cref="pointsPerStrength"/>; it wears off slowly, eating helps a little.
    /// [F] with wine in the bucket drinks one litre of it. The local player gets a <see cref="DrunkEffect"/>
    /// (wobbly camera, blur, staggering) that follows <see cref="Level"/>.
    /// </summary>
    public class PlayerDrunk : NetworkBehaviour
    {
        [Tooltip("Drunk points per point of a drink's strength (strength 7 → +24.5 of 100).")]
        public float pointsPerStrength = 3.5f;
        [Tooltip("Points that wear off per second (1.1 → fully drunk to sober in about a minute and a half).")]
        public float soberPerSecond = 1.1f;
        [Tooltip("Points a plate of fish takes away.")]
        public float eatSober = 6f;
        [Tooltip("Minimum time between two sips from the bucket (s).")]
        public float sipInterval = 1f;

        [SyncVar] float drunk;

        /// <summary>0..100.</summary>
        public float Drunk => drunk;
        /// <summary>0..1.</summary>
        public float Level => Mathf.Clamp01(drunk / 100f);

        public static string LevelName(float level) =>
            level <= 0.001f ? "Sober" : level < 0.2f ? "Tipsy" : level < 0.45f ? "Merry" : level < 0.7f ? "Drunk" : level < 0.9f ? "Very drunk" : "Wasted";

        /// <summary>Owner: a drink went down (headline, detail).</summary>
        public event Action<string, string> Drank;

        PlayerBucket bucket;
        Vineyard.Player.PlayerVitals vitals;
        float soberAcc;
        double lastSip;

        void Awake()
        {
            bucket = GetComponent<PlayerBucket>();
            vitals = GetComponent<Vineyard.Player.PlayerVitals>();
        }

        public override void OnStartLocalPlayer()
        {
            if (!GetComponent<DrunkEffect>()) gameObject.AddComponent<DrunkEffect>();
        }

        // ------------------------------------------------------------------ host

        /// <summary>Host: one serving of <paramref name="d"/>. Returns the message for the drinker.</summary>
        [Server]
        public string ServerDrink(Drink d, float servings = 1f)
        {
            if (d == null) return null;
            if (vitals != null) vitals.ServerDrank(d, servings);   // before: the joy depends on how drunk you were
            drunk = Mathf.Clamp(drunk + d.drunkenness * pointsPerStrength * servings, 0f, 100f);
            soberAcc = 0f;
            string head = $"{d.TasteWord}! {d.displayName}";
            string sub = $"{d.Stats} · you are {LevelName(Level).ToLowerInvariant()}";
            TargetDrank(head, sub);
            return $"Drank {d.displayName} — {d.TasteWord.ToLowerInvariant()}";
        }

        /// <summary>Host: food soaks some of it up.</summary>
        [Server]
        public void ServerEat()
        {
            drunk = Mathf.Max(0f, drunk - eatSober);
            if (vitals != null) vitals.ServerAte();
        }

        [ServerCallback]
        void Update()
        {
            if (drunk <= 0f) return;
            // Applied in small steps: a SyncVar written every frame would be sent every sync interval.
            soberAcc += soberPerSecond * Time.deltaTime;
            if (soberAcc >= 0.25f) { drunk = Mathf.Max(0f, drunk - soberAcc); soberAcc = 0f; }
        }

        [TargetRpc]
        void TargetDrank(string head, string sub) => Drank?.Invoke(head, sub);

        /// <summary>
        /// Owner, while sampling movement input: from "tipsy" on, walking drifts sideways and comes in waves; very drunk,
        /// you sway on the spot even when standing still. The host simulates the input it receives, so everyone sees
        /// the same staggering.
        /// </summary>
        public void Stagger(ref float x, ref float y)
        {
            float l = Level, t = Time.time;
            if (l < 0.1f) return;
            bool idle = Mathf.Abs(x) < 0.01f && Mathf.Abs(y) < 0.01f;
            if (idle)
            {
                if (l < 0.6f) return;
                float w = (l - 0.6f) / 0.4f;
                x = Mathf.Sin(t * 0.9f) * 0.3f * w;
                y = Mathf.Sin(t * 0.63f + 1f) * 0.18f * w;
                return;
            }
            float k = (l - 0.1f) / 0.9f;
            x = Mathf.Clamp(x + (Mathf.Sin(t * 1.7f) * 0.85f + Mathf.Sin(t * 4.3f) * 0.25f) * k, -1f, 1f);
            y *= 1f - 0.5f * k * (0.5f + 0.5f * Mathf.Sin(t * 2.3f));
        }

        // ------------------------------------------------------------------ wine from the bucket ([F])

        void LateUpdate()
        {
            if (!isLocalPlayer || bucket == null) return;
            var kb = Keyboard.current;
            bool input = Cursor.lockState == CursorLockMode.Locked && !Vineyard.UI.UiFocus.Frozen && !Vineyard.UI.UiFocus.Modal;
            if (input && kb != null && kb.fKey.wasPressedThisFrame && CanSipFromBucket) CmdSipWine();
        }

        /// <summary>Wine in the bucket and the hands are free to lift it.</summary>
        public bool CanSipFromBucket => bucket != null && bucket.Type == ResourceType.Wine && bucket.Amount > 0 && !bucket.IsBusy;

        [Command]
        void CmdSipWine()
        {
            if (NetworkTime.time - lastSip < sipInterval) return;
            lastSip = NetworkTime.time;
            var wine = Drink.Wine;
            if (wine == null || !CanSipFromBucket) return;
            if (bucket.ServerRemove(ResourceType.Wine, 1) <= 0) return;
            ServerDrink(wine);
        }
    }
}
