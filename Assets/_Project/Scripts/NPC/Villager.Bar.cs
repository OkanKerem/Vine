using Mirror;
using UnityEngine;
using Vineyard.Bar;

namespace Vineyard.NPC
{
    /// <summary>
    /// Villagers at the meyhane (part of <see cref="Villager"/>), through <see cref="BarController"/>'s customer API.
    ///
    /// Host: a thirsty villager goes to the bar instead of the giant bottle's tap now and then (<see cref="barChance"/>)
    ///       when a seat is free: walks to the door (<see cref="VillagerAct.ToBar"/>), steps in to his stool and sits
    ///       down (<see cref="VillagerAct.BarSit"/>), orders a jug and waits for the bartender. Served, he drinks
    ///       (litres go into his blood as at the tap), then walks out (<see cref="VillagerAct.LeaveBar"/>). If the bar
    ///       has no wine for too long he gives up and leaves without paying.
    /// All:  sitting on the stool (hips on its top, legs forward, arms on the counter / the cup to the mouth) and the
    ///       bartender pouring while he makes an order.
    /// </summary>
    public partial class Villager
    {
        [Header("Meyhane (host)")]
        [Tooltip("Chance that a thirsty villager tries the bar first (when it has a free seat) instead of the tap.")]
        [Range(0f, 1f)] public float barChance = 0.55f;

        /// <summary>The seat this villager has at the bar (-1: none). Synced for the sitting pose.</summary>
        [SyncVar] int barSeat = -1;
        public int BarSeatIndex => barSeat;

        // host
        readonly Vector3[] slidePath = new Vector3[3];
        int slideLeg;
        bool barDrinking;
        float barDrinkUntil, nextBarSip;
        int barSipsLeft;

        // everyone (pose)
        float hipLocal = -1f;
        Vector3 legLDown, legRDown;

        // ------------------------------------------------------------------ host

        bool TryStartBar()
        {
            var bar = BarController.Instance;
            if (bar == null || bar.doorOutside == null || bar.doorInside == null || stationary) return false;
            int s = bar.ServerReserveSeat(netIdentity);
            if (s < 0) return false;
            if (!GoTo(bar.doorOutside.position, VillagerAct.ToBar, 1f + 0.2f * DrunkLevel, 70f))
            {
                bar.ServerLeave(s);
                return false;
            }
            barSeat = s;
            slideLeg = -1;
            return true;
        }

        /// <summary>Host, from EndAct / OnDisable: give the seat back.</summary>
        void ReleaseBarSeat()
        {
            if (!isServer || barSeat < 0) return;
            var bar = BarController.Instance;
            if (bar != null && bar.Seat(barSeat).customer == netId) bar.ServerLeave(barSeat);
            barSeat = -1;
        }

        /// <summary>Starts sliding (agent off) along a..b..c: into the bar or out of it.</summary>
        void StartSlide(Vector3 a, Vector3 b, Vector3 c)
        {
            if (agent.enabled)
            {
                if (agent.isOnNavMesh) agent.ResetPath();
                agent.enabled = false;
            }
            slidePath[0] = a; slidePath[1] = b; slidePath[2] = c;
            slideLeg = 0;
        }

        /// <summary>One frame along the slide path at walking speed. True when the end is reached.</summary>
        bool SlideTick()
        {
            if (slideLeg < 0 || slideLeg >= 2) return true;
            Vector3 target = slidePath[slideLeg + 1];
            Vector3 pos = Vector3.MoveTowards(transform.position, target, walkSpeed * 1.1f * Time.deltaTime);
            Vector3 d = Flat(target - transform.position);
            if (d.sqrMagnitude > 1e-4f)
                transform.rotation = Quaternion.RotateTowards(transform.rotation, Quaternion.LookRotation(d), 360f * Time.deltaTime);
            transform.position = pos;
            if ((pos - target).sqrMagnitude < 1e-4f) slideLeg++;
            return slideLeg >= 2;
        }

        void LeaveBar()
        {
            var bar = BarController.Instance;
            if (bar == null || bar.doorOutside == null || bar.doorInside == null) { EndAct(); return; }
            if (barSeat >= 0 && bar.Seat(barSeat).customer == netId) bar.ServerLeave(barSeat);
            barSeat = -1;
            StartSlide(transform.position, bar.doorInside.position, bar.doorOutside.position);
            SetAct(VillagerAct.LeaveBar, 30f);
        }

        /// <summary>Host, every frame of the three bar activities.</summary>
        void BarTick(VillagerAct a, float now)
        {
            var bar = BarController.Instance;
            if (bar == null) { EndAct(); return; }
            switch (a)
            {
                case VillagerAct.ToBar:
                {
                    if (barSeat < 0 || bar.Seat(barSeat).customer != netId) { EndAct(); return; }
                    if (slideLeg < 0)
                    {
                        // Walking to the door on the NavMesh.
                        bool there = Flat(transform.position - bar.doorOutside.position).sqrMagnitude < 1.3f * 1.3f;
                        if (Arrived() || there) StartSlide(transform.position, bar.doorInside.position, bar.SeatPosition(barSeat));
                        else if (Stuck() || now > actUntil) EndAct();
                        return;
                    }
                    // Stepping in to the stool.
                    if (!SlideTick()) return;
                    transform.SetPositionAndRotation(bar.SeatPosition(barSeat), bar.SeatRotation(barSeat));
                    barDrinking = false;
                    SetAct(VillagerAct.BarSit, 900f);
                    bar.ServerSitDown(barSeat);
                    Say(VillagerLine.BarOrder);
                    return;
                }
                case VillagerAct.BarSit:
                {
                    transform.rotation = Quaternion.RotateTowards(transform.rotation, bar.SeatRotation(barSeat), 180f * Time.deltaTime);
                    var s = bar.Seat(barSeat);
                    if (barSeat < 0 || s.customer != netId || s.State == BarSeatState.Free || now > actUntil) { LeaveBar(); return; }
                    if (s.State == BarSeatState.GaveUp) { Say(VillagerLine.NoWine); LeaveBar(); return; }
                    if (s.State != BarSeatState.Drinking) return;
                    if (!barDrinking)
                    {
                        barDrinking = true;
                        barSipsLeft = Mathf.Clamp(Mathf.FloorToInt(MaxLitres - litres), 0, s.litres);
                        barDrinkUntil = now + Random.Range(12f, 20f);
                        nextBarSip = now + 2.5f;
                        Say(VillagerLine.Cheers);
                    }
                    if (barSipsLeft > 0 && now >= nextBarSip)
                    {
                        litres += 1f;
                        drankTonight += 1f;
                        barSipsLeft--;
                        nextBarSip = now + 3.5f;
                    }
                    if (now >= barDrinkUntil)
                    {
                        AfterDrinking();
                        LeaveBar();
                    }
                    return;
                }
                case VillagerAct.LeaveBar:
                    if (SlideTick() || now > actUntil) EndAct();   // agent back on at the door
                    return;
            }
        }

        // ------------------------------------------------------------------ everyone: poses

        /// <summary>Sitting at the bar and served: the cup to the mouth.</summary>
        bool BarDrinkingNow
        {
            get
            {
                var bar = BarController.Instance;
                return Act == VillagerAct.BarSit && bar != null && barSeat >= 0 && bar.Seat(barSeat).State == BarSeatState.Drinking;
            }
        }

        /// <summary>The bartender while he makes an order.</summary>
        bool ServingBehindBar
        {
            get
            {
                var bar = BarController.Instance;
                return bar != null && bar.bartender == this && bar.ServingSeat >= 0;
            }
        }

        void MeasureSitting()
        {
            if (hipLocal >= 0f) return;
            hipLocal = legL && model ? Mathf.Max(0.3f, model.InverseTransformPoint(legL.position).y) : 0.85f;
            legLDown = ArmDown(legL, null);
            legRDown = ArmDown(legR, null);
        }

        /// <summary>Sitting on the stool, and the bartender pouring. False when neither applies.</summary>
        bool BarPose(VillagerAct a, float t, ref Quaternion rot, ref Vector3 offset, ref Vector3 dirL, ref Vector3 dirR)
        {
            Vector3 fwd = transform.forward, right = transform.right, up = Vector3.up;
            if (a == VillagerAct.Wander && ServingBehindBar)
            {
                // Jug in the right hand tipped over the cup in the left.
                float pour = Mathf.Sin(t * 2f) * 0.1f;
                dirR = (fwd * 0.75f - up * (0.25f + pour) + right * 0.05f).normalized;
                dirL = (fwd * 0.7f - up * 0.55f - right * 0.1f).normalized;
                if (head) head.localRotation = headRest * Quaternion.Euler(18f, 0f, 0f);
                return true;
            }
            var bar = BarController.Instance;
            if (a != VillagerAct.BarSit || bar == null || barSeat < 0) return false;
            MeasureSitting();

            // Hips on the stool's top.
            float hip = hipLocal * (model ? model.lossyScale.y : 1f);
            offset.y += bar.SeatTop(barSeat) - transform.position.y - hip + 0.03f;
            // Thighs forward, feet hanging down a little apart.
            Vector3 leg = (fwd * 0.8f - up * 0.6f).normalized;
            AimArm(legL, legLRest, legLDown, (leg - right * 0.1f).normalized, 1f);
            AimArm(legR, legRRest, legRDown, (leg + right * 0.1f).normalized, 1f);

            if (BarDrinkingNow)
            {
                float sip = 0.5f + 0.5f * Mathf.Sin(t * 1.4f);
                dirR = Vector3.Slerp(fwd * 0.8f - up * 0.3f, fwd * 0.45f + up * 0.9f, sip).normalized;
                dirL = (fwd * 0.8f - up * 0.45f - right * 0.2f).normalized;
                if (head) head.localRotation = headRest * Quaternion.Euler(-15f * sip, 0f, 0f);
            }
            else
            {
                // Elbows on the counter, drumming the fingers.
                float drum = Mathf.Sin(t * 6f) * 0.05f;
                dirL = (fwd * 0.85f - up * (0.45f + drum) - right * 0.2f).normalized;
                dirR = (fwd * 0.85f - up * (0.45f - drum) + right * 0.2f).normalized;
            }
            return true;
        }
    }
}
