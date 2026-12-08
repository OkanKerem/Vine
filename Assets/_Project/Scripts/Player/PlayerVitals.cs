using Mirror;
using UnityEngine;

namespace Vineyard.Player
{
    /// <summary>
    /// Health and happiness of a player, 0..100 each, owned by the host and synced to everyone.
    ///
    /// Happiness: every piece of work (harvesting, pressing, pouring into machines...) costs a little; resting a
    /// while, sitting at the table, eating and drinking bring it back. Drinking too much (very drunk and beyond)
    /// drains it again. Below <see cref="tiredBelow"/> the player gets tired: slower walking and slower work, and
    /// the eyelids droop (<see cref="VitalsEffect"/>).
    ///
    /// Health: drained while very drunk and while miserable, healed slowly while happy and by eating. Below
    /// <see cref="greyBelow"/> the screen loses its colour.
    /// The local player gets a <see cref="VitalsEffect"/> (eyelids, grey screen) and the HUD bars.
    /// </summary>
    public class PlayerVitals : NetworkBehaviour
    {
        [Header("Happiness")]
        [Tooltip("Happiness one piece of work costs (a harvest click, pouring into a machine, pulling the press...).")]
        public float workCost = 0.7f;
        [Tooltip("Seconds without work before resting starts to cheer you up.")]
        public float restDelay = 12f;
        [Tooltip("Happiness per second while resting (no work for a while).")]
        public float restPerSecond = 0.35f;
        [Tooltip("Happiness per second while sitting at a table.")]
        public float seatedPerSecond = 1.5f;
        [Tooltip("Happiness a drink gives per point of its taste (rakı, taste 8 → +8).")]
        public float drinkJoyPerTaste = 1f;
        [Tooltip("Happiness a plate of fish gives.")]
        public float eatJoy = 8f;
        [Tooltip("Drunk level (0..1) from which alcohol starts to hurt: happiness and health drain.")]
        [Range(0f, 1f)] public float heavyDrunk = 0.7f;
        [Tooltip("Happiness lost per second while heavily drunk.")]
        public float drunkMisery = 1.2f;

        [Header("Health")]
        [Tooltip("Health lost per second while heavily drunk (doubles when wasted).")]
        public float drunkDamage = 1f;
        [Tooltip("Health lost per second while happiness is under 10.")]
        public float miseryDamage = 0.3f;
        [Tooltip("Health gained per second while happiness is 50+ and not heavily drunk.")]
        public float healPerSecond = 0.25f;
        [Tooltip("Health a plate of fish gives.")]
        public float eatHeal = 12f;

        [Header("Effects")]
        [Tooltip("Happiness under which you get tired: eyelids droop, walking and work slow down.")]
        public float tiredBelow = 35f;
        [Tooltip("Walking speed at zero happiness (× normal).")]
        [Range(0.2f, 1f)] public float tiredSpeed = 0.55f;
        [Tooltip("Time between two harvest / work clicks at zero happiness (× normal).")]
        public float tiredWorkSlowdown = 3f;
        [Tooltip("Health under which the screen turns grey.")]
        public float greyBelow = 60f;

        [SyncVar] float happiness = 80f;
        [SyncVar] float health = 100f;

        /// <summary>0..100.</summary>
        public float Happiness => happiness;
        /// <summary>0..100.</summary>
        public float Health => health;

        /// <summary>0 (fine) .. 1 (exhausted): how far happiness is under <see cref="tiredBelow"/>.</summary>
        public float Tired => tiredBelow <= 0f ? 0f : Mathf.Clamp01((tiredBelow - happiness) / tiredBelow);
        /// <summary>0 (fine) .. 1 (dying): how far health is under <see cref="greyBelow"/>.</summary>
        public float Grey => greyBelow <= 0f ? 0f : Mathf.Clamp01((greyBelow - health) / greyBelow);

        /// <summary>Walking speed factor. Quantised so the host and the predicting owner use the same value.</summary>
        public float SpeedMultiplier => Mathf.Round(Mathf.Lerp(1f, tiredSpeed, Tired) * 50f) / 50f;
        /// <summary>Factor for the time between work clicks.</summary>
        public float WorkSlowdown => Mathf.Lerp(1f, tiredWorkSlowdown, Tired);

        public static string HappinessName(float h) =>
            h >= 80f ? "Joyful" : h >= 55f ? "Content" : h >= 35f ? "Weary" : h >= 15f ? "Exhausted" : "Miserable";

        Vineyard.Drinks.PlayerDrunk drunk;
        Vineyard.Dining.PlayerSeat seat;
        float happyAcc, healthAcc;
        double lastWork = -999;

        void Awake()
        {
            drunk = GetComponent<Vineyard.Drinks.PlayerDrunk>();
            seat = GetComponent<Vineyard.Dining.PlayerSeat>();
        }

        public override void OnStartLocalPlayer()
        {
            if (!GetComponent<VitalsEffect>()) gameObject.AddComponent<VitalsEffect>();
        }

        // ------------------------------------------------------------------ host

        /// <summary>Host: a piece of work was done.</summary>
        [Server]
        public void ServerWork()
        {
            lastWork = NetworkTime.time;
            AddHappiness(-workCost);
        }

        /// <summary>Host: a drink went down (cheers you up; too much of it is handled in Update).</summary>
        [Server]
        public void ServerDrank(Vineyard.Drinks.Drink d, float servings = 1f)
        {
            if (d == null) return;
            // Already heavily drunk: no more joy from it.
            if (drunk != null && drunk.Level >= heavyDrunk) return;
            AddHappiness(d.taste * drinkJoyPerTaste * servings);
        }

        /// <summary>Host: a plate of fish.</summary>
        [Server]
        public void ServerAte()
        {
            AddHappiness(eatJoy);
            health = Mathf.Clamp(health + eatHeal, 0f, 100f);
        }

        [Server]
        void AddHappiness(float d)
        {
            happiness = Mathf.Clamp(happiness + d, 0f, 100f);
        }

        [ServerCallback]
        void Update()
        {
            float dt = Time.deltaTime;
            float level = drunk != null ? drunk.Level : 0f;
            bool heavy = level >= heavyDrunk;

            float dh = 0f;
            if (seat != null && seat.IsSeated) dh += seatedPerSecond;
            else if (NetworkTime.time - lastWork > restDelay) dh += restPerSecond;
            if (heavy) dh -= drunkMisery;
            happyAcc += dh * dt;

            float dl = 0f;
            if (heavy) dl -= drunkDamage * (1f + (level - heavyDrunk) / Mathf.Max(0.01f, 1f - heavyDrunk));
            if (happiness < 10f) dl -= miseryDamage;
            if (!heavy && happiness >= 50f) dl += healPerSecond;
            healthAcc += dl * dt;

            // Applied in small steps: a SyncVar written every frame would be sent every sync interval.
            if (Mathf.Abs(happyAcc) >= 0.25f)
            {
                happiness = Mathf.Clamp(happiness + happyAcc, 0f, 100f);
                happyAcc = 0f;
            }
            if (Mathf.Abs(healthAcc) >= 0.25f)
            {
                health = Mathf.Clamp(health + healthAcc, 0f, 100f);
                healthAcc = 0f;
            }
        }
    }
}
