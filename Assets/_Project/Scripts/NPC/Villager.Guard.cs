using Mirror;
using UnityEngine;
using UnityEngine.AI;
using Vineyard.Guard;

namespace Vineyard.NPC
{
    /// <summary>Who the player hit (for the floating text): see <see cref="Villager.ServerHitBy"/>.</summary>
    public enum VillagerHit : byte { Ignored = 0, Innocent = 1, Drunk = 2, Thief = 3 }

    /// <summary>
    /// Chasing villagers off (part of <see cref="Villager"/>): the reaction to the guard's club and slingshot
    /// (<see cref="PlayerWeapon"/>).
    ///
    /// Host: a villager that is hit flinches (<see cref="VillagerAct.Ouch"/>), then runs off away from whoever hit
    ///       him (<see cref="VillagerAct.Flee"/>). Whatever he was doing stops: a thief caught eating a grape leaves it
    ///       on the vine, one peeing on a vine runs before it withers. The blow sobers him up a little, and for
    ///       <see cref="shooedSeconds"/> he keeps away from the vines (half that if he was only drunk).
    ///       Hitting a sober villager who did nothing makes him sulk: no wine for <see cref="grudgeSeconds"/>.
    ///       Thieves also avoid vines a player with a weapon in hand is standing next to (<see cref="GuardRadius"/>).
    /// All:  the flinch and the flight are posed from the synced activity (<see cref="GuardPose"/>).
    /// </summary>
    public partial class Villager
    {
        [Header("Guard (host)")]
        [Tooltip("Seconds a villager caught stealing keeps away from the vines (half for one that was only drunk).")]
        public float shooedSeconds = 150f;
        [Tooltip("Seconds a sober villager who was hit for nothing refuses to buy wine.")]
        public float grudgeSeconds = 90f;

        /// <summary>Host: vines this close to a player holding a weapon are left alone by thieves (m).</summary>
        public static float GuardRadius = 7f;

        const float OuchSeconds = 0.65f;

        float shooedUntil, grudgeUntil;
        Vector3 fleeFrom;
        VillagerHit lastHit;

        /// <summary>Host: was chased off recently and keeps away from the vines.</summary>
        public bool Shooed => Time.time < shooedUntil;
        /// <summary>Host: was hit for nothing and won't buy wine for now.</summary>
        public bool Sulking => Time.time < grudgeUntil;

        /// <summary>
        /// Host: a player at <paramref name="from"/> hit this villager with <paramref name="weapon"/>.
        /// Returns who he was (a thief at work, a drunk, or someone who did nothing).
        /// </summary>
        [Server]
        public VillagerHit ServerHitBy(Vector3 from, WeaponKind weapon)
        {
            var a = Act;
            bool thief = ActIsMischief;
            var result = thief ? VillagerHit.Thief : DrunkLevel > 0.2f ? VillagerHit.Drunk : VillagerHit.Innocent;
            // Hit again while running off: still the thief he was.
            if ((a == VillagerAct.Ouch || a == VillagerAct.Flee) && lastHit > result) result = lastHit;
            lastHit = result;
            float now = Time.time;

            // A knock on the head sobers you up.
            litres = Mathf.Max(0f, litres - (weapon == WeaponKind.Club ? 1f : 0.5f));
            if (litres <= 0f) drankTonight = 0f;
            shooedUntil = Mathf.Max(shooedUntil, now + (result == VillagerHit.Thief ? shooedSeconds : shooedSeconds * 0.5f));
            if (result == VillagerHit.Innocent) grudgeUntil = now + grudgeSeconds;
            thief = result == VillagerHit.Thief;

            var line = result == VillagerHit.Thief ? VillagerLine.Caught : result == VillagerHit.Drunk ? VillagerLine.Shooed : VillagerLine.Ouch;
            if (stationary) { Say(VillagerLine.Ouch); return result; }   // the fisherman stays at his post
            if (a == VillagerAct.Swim)
            {
                swimEnd = 0f;   // out of the water first (Swim leaves on its own)
                Say(line);
                return result;
            }
            // Caught with a grape in his hand: it goes back on the vine.
            if (a == VillagerAct.EatGrape && vineyard != null) vineyard.ServerReturnGrape(vineIndex);

            EndAct();
            mustPee = false;
            fleeFrom = from;
            Stand(VillagerAct.Ouch, OuchSeconds);
            if (agent.enabled && agent.isOnNavMesh) agent.isStopped = false;
            Say(line);
            return result;
        }

        /// <summary>Host, every frame of the flinch: knocked back a step, then off he runs.</summary>
        void OuchTick(float now)
        {
            if (agent.enabled && agent.isOnNavMesh && ActAge < 0.25f)
            {
                Vector3 away = Flat(transform.position - fleeFrom);
                if (away.sqrMagnitude > 1e-4f) agent.Move(away.normalized * (3f * Time.deltaTime));
            }
            Vector3 look = Flat(fleeFrom - transform.position);
            if (look.sqrMagnitude > 0.01f)
                transform.rotation = Quaternion.RotateTowards(transform.rotation, Quaternion.LookRotation(look), 360f * Time.deltaTime);
            if (now > actUntil && !StartFlee()) EndAct();
        }

        /// <summary>Runs 12–20 m away from whoever hit him (straight away if the NavMesh allows, else at an angle).</summary>
        bool StartFlee()
        {
            Vector3 away = Flat(transform.position - fleeFrom);
            away = away.sqrMagnitude > 1e-4f ? away.normalized : -transform.forward;
            foreach (float ang in new[] { 0f, 35f, -35f, 70f, -70f, 110f, -110f })
            {
                Vector3 p = transform.position + Quaternion.Euler(0f, ang, 0f) * away * Random.Range(12f, 20f);
                if (GoTo(p, VillagerAct.Flee, 2.6f, 12f)) return true;
            }
            return false;
        }

        /// <summary>Host: is a player with a weapon in hand within <paramref name="radius"/> of <paramref name="p"/>?</summary>
        bool ArmedPlayerNear(Vector3 p, float radius)
        {
            NearestPlayer(0.01f);   // refreshes the shared player list
            float r2 = radius * radius;
            foreach (var pl in players)
            {
                if (pl == null || (pl.transform.position - p).sqrMagnitude > r2) continue;
                if (pl.TryGetComponent(out PlayerWeapon w) && w.HasWeapon) return true;
            }
            return false;
        }

        // ------------------------------------------------------------------ everyone: poses

        /// <summary>Flinch (hands to the head, leaning back) and flight (arms flailing, leaning forward).</summary>
        bool GuardPose(VillagerAct a, float t, ref Quaternion rot, ref Vector3 dirL, ref Vector3 dirR)
        {
            Vector3 fwd = transform.forward, right = transform.right, up = Vector3.up;
            switch (a)
            {
                case VillagerAct.Ouch:
                {
                    float k = Mathf.Clamp01(ActAge / 0.12f);
                    rot = modelRestRot * Quaternion.Euler(-16f * k, 0f, Mathf.Sin(t * 30f) * 4f * k);
                    dirL = (up * 0.85f + fwd * 0.35f - right * 0.25f).normalized;
                    dirR = (up * 0.85f + fwd * 0.35f + right * 0.25f).normalized;
                    if (head) head.localRotation = headRest * Quaternion.Euler(-12f * k, 0f, 0f);
                    return true;
                }
                case VillagerAct.Flee:
                {
                    float w = Mathf.Sin(t * 14f);
                    rot = modelRestRot * Quaternion.Euler(12f, 0f, 0f);
                    dirL = (up * 0.75f - right * 0.45f + fwd * (0.2f + 0.3f * w)).normalized;
                    dirR = (up * 0.75f + right * 0.45f + fwd * (0.2f - 0.3f * w)).normalized;
                    return true;
                }
            }
            return false;
        }
    }
}
