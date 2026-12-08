using Mirror;
using UnityEngine;
using UnityEngine.AI;
using Vineyard.Winery;

namespace Vineyard.NPC
{
    /// <summary>
    /// Harvest Festival night (part of <see cref="Villager"/>): the host sends wandering villagers to dance in a ring
    /// around the Giant Wine Bottle while <see cref="GiantWineBottleController.FestivalLive"/>, and everyone is
    /// thirstier. The dance itself is the <see cref="VillagerAct.Dance"/> pose (Villager.Fx.cs).
    /// </summary>
    public partial class Villager
    {
        /// <summary>Share of the free villagers that dance at once.</summary>
        const float DancerShare = 0.6f;
        const int MaxDancers = 14;
        /// <summary>Villagers go for a drink this much more often on festival night.</summary>
        const float FestivalThirstFactor = 1.8f;

        bool festivalDancer;
        float danceUntil;
        static float nextDancerAt;

        static void FestivalResetStatics() => nextDancerAt = 0f;

        static float FestivalThirst(GiantWineBottleController bottle) => bottle != null && bottle.FestivalLive ? FestivalThirstFactor : 1f;

        /// <summary>Host, every frame of festival night (from the bottle): keeps enough dancers in the square.</summary>
        [Server]
        public static void ServerFestivalDirector(GiantWineBottleController bottle)
        {
            float now = Time.time;
            if (nextDancerAt - now > 2f) nextDancerAt = 0f;   // left over from an earlier play session
            if (now < nextDancerAt) return;
            nextDancerAt = now + Random.Range(0.8f, 1.8f);

            int dancers = 0, free = 0;
            foreach (var v in All)
            {
                if (v == null || v.stationary) continue;
                if (v.festivalDancer) dancers++;
                free++;
            }
            if (dancers >= MaxDancers || dancers >= Mathf.CeilToInt(free * DancerShare)) return;

            Villager pick = null;
            float best = float.MaxValue;
            Vector3 centre = FestivalCentre(bottle);
            foreach (var v in All)
            {
                if (v == null || v.stationary || v.Act != VillagerAct.Wander || !v.agent.enabled || !v.agent.isOnNavMesh) continue;
                if (v.DrunkLevel >= 0.85f) continue;   // too far gone to dance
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
            if (bottle == null || stationary || Act != VillagerAct.Wander) return false;
            if (!GoTo(DanceSpot(bottle), VillagerAct.ToDance, 1.1f, 40f)) return false;
            festivalDancer = true;
            danceUntil = Time.time + Random.Range(35f, 80f);
            if (Random.value < 0.6f) Say(VillagerLine.Festival);
            return true;
        }

        /// <summary>True while this villager is one of the festival dancers (walking there or dancing).</summary>
        public bool FestivalDancer => festivalDancer;

        /// <summary>A spot 4–7 m from the bottle, on the NavMesh, away from the tap.</summary>
        Vector3 DanceSpot(GiantWineBottleController bottle)
        {
            Vector3 c = FestivalCentre(bottle), tap = bottle.TapPoint;
            for (int attempt = 0; attempt < 12; attempt++)
            {
                float ang = Random.Range(0f, 360f);
                Vector3 p = c + Quaternion.Euler(0f, ang, 0f) * Vector3.forward * Random.Range(4f, 7f);
                if (!NavMesh.SamplePosition(p, out var hit, 1.2f, NavMesh.AllAreas)) continue;
                if (Flat(hit.position - tap).magnitude < 3.5f) continue;   // the drinkers stand there
                return hit.position;
            }
            return transform.position;
        }

        /// <summary>Host: on the way to the dance spot.</summary>
        void DanceWalkTick(float now)
        {
            var bottle = GiantWineBottleController.Instance;
            if (bottle == null || !bottle.FestivalLive) { EndAct(); return; }
            if (Arrived())
            {
                agent.ResetPath();
                SetAct(VillagerAct.Dance, Mathf.Max(5f, danceUntil - now));
                festivalDancer = true;
            }
            else if (Stuck() || now > actUntil) EndAct();
        }

        /// <summary>Host, while dancing: false for an ordinary (drunk) dance, which just runs on its timer.</summary>
        bool FestivalDanceTick()
        {
            if (!festivalDancer) return false;
            var bottle = GiantWineBottleController.Instance;
            if (bottle == null || !bottle.FestivalLive || Time.time >= danceUntil) { EndAct(); return true; }
            Face(FestivalCentre(bottle));
            return true;
        }
    }
}
