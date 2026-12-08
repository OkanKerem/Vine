using Mirror;
using UnityEngine;
using UnityEngine.AI;
using Vineyard.Winery;

namespace Vineyard.NPC
{
    /// <summary>
    /// Harvest Festival night (part of <see cref="Villager"/>): the host sends wandering villagers to dance in a ring
    /// around the Giant Wine Bottle while <see cref="GiantWineBottleController.FestivalLive"/>; the bar gets busier.
    /// The dance itself (hops, a little twist, arms up) is posed locally on every client from the synced mood.
    /// </summary>
    public partial class Villager
    {
        /// <summary>Share of the free villagers that dance at once.</summary>
        const float DancerShare = 0.6f;
        const int MaxDancers = 14;
        /// <summary>Customers come this much more often on festival night (interval multiplier).</summary>
        const float FestivalCustomerFactor = 0.55f;
        /// <summary>Hops per second (the clarinet tune is 96 bpm; this sits on its half beat).</summary>
        const float DanceHz = 1.6f;

        float danceUntil;
        static float nextDancerAt;

        static void FestivalResetStatics() => nextDancerAt = 0f;

        /// <summary>Host, once per frame from the director: keeps enough dancers in the square.</summary>
        static void FestivalDirector(GiantWineBottleController bottle)
        {
            if (!bottle.FestivalLive) return;
            float now = Time.time;
            if (now < nextDancerAt) return;
            nextDancerAt = now + Random.Range(0.8f, 1.8f);

            int dancers = 0, free = 0;
            foreach (var v in All)
            {
                if (v == null || v.stationary) continue;
                if (v.Mood == VillagerMood.Dancing) dancers++;
                free++;
            }
            if (dancers >= MaxDancers || dancers >= Mathf.CeilToInt(free * DancerShare)) return;

            Villager pick = null;
            float best = float.MaxValue;
            Vector3 centre = FestivalCentre(bottle);
            foreach (var v in All)
            {
                if (v == null || v.stationary || v.Mood != VillagerMood.Wander || !v.agent.enabled || !v.agent.isOnNavMesh) continue;
                if (v.drunkTrue >= 0.85f) continue;   // too far gone to dance
                float score = Flat(v.transform.position - centre).magnitude + Random.Range(0f, 15f);
                if (score < best) { best = score; pick = v; }
            }
            if (pick != null) pick.ServerStartDance();
        }

        static Vector3 FestivalCentre(GiantWineBottleController bottle) =>
            bottle.wineLiquid ? bottle.wineLiquid.position : bottle.transform.position;

        /// <summary>Host: walk to a free spot in the ring around the bottle and dance (tests; the director does it on its own).</summary>
        [Server]
        public bool ServerStartDance()
        {
            var bottle = GiantWineBottleController.Instance;
            if (bottle == null || stationary || Mood != VillagerMood.Wander || !agent.enabled || !agent.isOnNavMesh) return false;
            SetMood(VillagerMood.Dancing);
            danceUntil = Time.time + Random.Range(35f, 80f);
            GoTo(DanceSpot(bottle));
            if (Random.value < 0.6f) RpcSay(VillagerLine.Festival, (byte)Random.Range(0, 8));
            return true;
        }

        /// <summary>A spot 4–7 m from the bottle, on the NavMesh, away from the line at the tap.</summary>
        Vector3 DanceSpot(GiantWineBottleController bottle)
        {
            Vector3 c = FestivalCentre(bottle);
            bool haveLine = ComputeSlots(bottle);
            for (int attempt = 0; attempt < 12; attempt++)
            {
                float ang = Random.Range(0f, 360f);
                Vector3 p = c + Quaternion.Euler(0f, ang, 0f) * Vector3.forward * Random.Range(4f, 7f);
                if (!NavMesh.SamplePosition(p, out var hit, 1.2f, NavMesh.AllAreas)) continue;
                if (haveLine && Flat(hit.position - slots[0]).magnitude < 3.5f) continue;
                return hit.position;
            }
            return transform.position;
        }

        /// <summary>Host, every frame while dancing.</summary>
        void DanceUpdate()
        {
            var bottle = GiantWineBottleController.Instance;
            if (bottle == null || !bottle.FestivalLive || Time.time >= danceUntil)
            {
                SetMood(VillagerMood.Wander);
                return;
            }
            if (Walk()) Face(FestivalCentre(bottle) - transform.position);
        }

        /// <summary>Everyone: hops on the beat, a little twist, arms up and waving. Walking there looks normal.</summary>
        void DancePose(float t)
        {
            if (!moodThere || speed > 0.3f) return;
            float beat = t * DanceHz * Mathf.PI;
            float hop = Mathf.Abs(Mathf.Sin(beat));
            model.localPosition += Vector3.up * (hop * 0.11f);
            model.localRotation = Quaternion.Euler(0f, Mathf.Sin(beat * 0.5f) * 28f, 0f) * model.localRotation;
            float wave = Mathf.Sin(beat) * 30f;
            if (armR) armR.localRotation = armRRest * Quaternion.Euler((150f + wave) * armForwardSign, 0f, 0f);
            if (armL) armL.localRotation = armLRest * Quaternion.Euler((150f - wave) * armForwardSign, 0f, 0f);
            if (legL) legL.localRotation = legLRest * Quaternion.Euler(hop * 18f, 0f, 0f);
            if (legR) legR.localRotation = legRRest * Quaternion.Euler(-hop * 10f, 0f, 0f);
        }
    }
}
