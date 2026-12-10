using Mirror;
using UnityEngine;
using UnityEngine.AI;
using Vineyard.Fishing;
using Vineyard.Upgrades;
using Vineyard.Winery;
using Vineyard.World;

namespace Vineyard.NPC
{
    /// <summary>What a villager is up to. Synced as one byte: every client poses the body from it (Villager.Fx.cs).</summary>
    public enum VillagerAct : byte
    {
        Wander = 0, ToTap = 1, Drinking = 2, Run = 3, Dance = 4, Pee = 5, ToWater = 6, Swim = 7,
        ToVine = 8, EatGrape = 9, PeeOnVine = 10, PassedOut = 11,
        // Villager.Antics.cs / Villager.Festival.cs. Append only: the value is synced.
        Stumble = 12, Spin = 13, Butterfly = 14, Hug = 15, ToDance = 16,
        // Villager.Guard.cs: hit by a player's club / slingshot.
        Ouch = 17, Flee = 18,
        // Villager.Bar.cs: the meyhane.
        ToBar = 19, BarSit = 20, LeaveBar = 21,
    }

    /// <summary>
    /// Drinking (host side). When an idle villager decides what to do next it may get thirsty (rarely by day, often
    /// in the evening and at night): it walks to a free spot at the giant bottle's tap and buys the wine litre by
    /// litre (<see cref="GiantWineBottleController.ServerSell"/>: the team's income). It never drinks more than its
    /// <see cref="MaxLitres"/> (team upgrade "Thirst" × its own 80–120 %); the drink wears off slowly.
    ///
    /// How drunk it is (<see cref="DrunkLevel"/>: litres in the blood / its own tolerance) decides what else it gets
    /// up to when idle: running around, hopping, dancing, peeing, swimming in the stream, and sabotage: eating a
    /// grape off a vine or peeing on a vine (it withers until a player waters it). Sabotage has a shared cooldown,
    /// so the fields are never ruined all at once.
    ///
    /// Cheap by design: decisions are only made when a villager finishes something; per frame there is a timer
    /// check and an arrival test. Three small SyncVars per villager (activity, litres, litres tonight), nothing per frame.
    /// </summary>
    public partial class Villager
    {
        [Header("Drinking (host)")]
        [Tooltip("Seconds to drink one litre at the tap.")]
        public float secondsPerLitre = 4f;
        [Tooltip("Litres that wear off per minute.")]
        public float soberLitresPerMinute = 0.6f;
        [Tooltip("Litres of a strength-4 drink (Köpek Öldüren) that get a villager fully drunk; each villager is somewhere in this range.")]
        public Vector2 toleranceLitres = new Vector2(2.5f, 5f);
        [Tooltip("Chance that a villager who finished something goes for a drink: by day / at night (the evening is in between).")]
        [Range(0f, 1f)] public float dayThirst = 0.025f;
        [Range(0f, 1f)] public float nightThirst = 0.5f;
        [Tooltip("Chance that an idle drunk villager gets up to something (× how drunk it is).")]
        [Range(0f, 1f)] public float mischief = 0.65f;
        [Tooltip("Seconds between two grapes eaten off the vines (all villagers together).")]
        public float eatCooldown = 25f;
        [Tooltip("Seconds between two vines peed on (all villagers together).")]
        public float witherCooldown = 60f;

        [SyncVar] byte act;
        [SyncVar] double actSince;
        [SyncVar] float litres;
        [SyncVar] float drankTonight;

        public VillagerAct Act => (VillagerAct)act;
        /// <summary>Seconds since the current activity started (same on every client: poses are timed from it).</summary>
        public float ActAge => (float)(NetworkTime.time - actSince);
        /// <summary>Host: villagers go for drinks and get up to mischief on their own. Tests switch it off.</summary>
        public static bool ActivitiesEnabled = true;
        /// <summary>Litres in the blood (wears off).</summary>
        public float Litres => litres;
        /// <summary>Litres drunk since the villager was last sober.</summary>
        public float DrankTonight => drankTonight;
        /// <summary>0 = sober, 1 = as drunk as it gets.</summary>
        public float DrunkLevel => Mathf.Clamp01(litres / Mathf.Max(0.1f, Tolerance));

        // ------------------------------------------------------------------ traits from the seed (same on every client)

        static readonly string[] Names =
        {
            "Hasan", "Hüseyin", "Mehmet", "Ali", "Osman", "Mustafa", "İsmail", "Rıza", "Cemal", "Kemal", "Yusuf", "İbrahim",
            "Halil", "Recep", "Şükrü", "Nuri", "Fikri", "Sabri", "Necati", "Ramazan", "Hayri", "Bekir", "Cafer", "Rüstem",
            "Temel", "Veysel", "Ahmet", "Hilmi", "Selami", "Zeki",
        };
        static readonly string[] Titles = { " Amca", " Dayı", " Efendi", " Usta", " Ağa", "", "" };

        int traitsFor = -1;
        float tolerance01, thirst01, phase01;
        string villagerName = "";

        void Traits()
        {
            if (traitsFor == seed) return;
            traitsFor = seed;
            var r = new System.Random(unchecked(seed * 7919 + 13));
            tolerance01 = (float)r.NextDouble();
            thirst01 = (float)r.NextDouble();
            phase01 = (float)r.NextDouble();
            villagerName = Names[r.Next(Names.Length)] + Titles[r.Next(Titles.Length)];
        }

        public string VillagerName { get { Traits(); return villagerName; } }

        /// <summary>Strength of what the bottle sells (Köpek Öldüren: 4).</summary>
        static float DrinkStrength
        {
            get
            {
                var b = GiantWineBottleController.Instance;
                var d = b != null ? b.Contents : Vineyard.Drinks.Drink.Wine;
                return d != null ? d.drunkenness : 4f;
            }
        }

        /// <summary>Litres in the blood that make this villager fully drunk.</summary>
        public float Tolerance { get { Traits(); return Mathf.Lerp(toleranceLitres.x, toleranceLitres.y, tolerance01) * 4f / Mathf.Max(1f, DrinkStrength); } }

        /// <summary>Most litres this villager has in the blood before it stops buying.</summary>
        public int MaxLitres { get { Traits(); return Mathf.Max(1, Mathf.RoundToInt(TeamUpgrades.ThirstLitres * Mathf.Lerp(0.8f, 1.2f, thirst01))); } }

        /// <summary>0 by day, 1 at night (golden hour counts a bit).</summary>
        public static float Evening
        {
            get
            {
                var dn = DayNightCycle.Instance;
                if (dn == null) return 0.3f;
                float golden = dn.Current != null ? dn.Current.golden : 0f;
                return Mathf.Clamp01(Mathf.Max(dn.Night, golden * 0.7f));
            }
        }

        // ------------------------------------------------------------------ host state

        // Spots in front of the tap; one villager each (shared by all villagers on the host).
        static readonly Villager[] tapSlots = new Villager[8];
        static readonly Vector3[] slotPos = new Vector3[8];
        static readonly bool[] slotOk = new bool[8];
        static GiantWineBottleController slotsFor;
        static float nextEatAt, nextWitherAt;
        static FishingSpot water;

        int slot = -1, sipsLeft, vineIndex;
        float actUntil, actStart, nextSip, soberAcc, progressTime, swimEnd;
        Vector3 progressPos, swimShore, swimA, swimB, swimExitFrom;
        bool swimLeaving;
        VineyardController vineyard;
        VillagerAct afterArrive;

        [Server]
        void SetAct(VillagerAct a, float seconds)
        {
            act = (byte)a;
            actSince = NetworkTime.time;
            actStart = Time.time;
            actUntil = Time.time + seconds;
        }

        void ReleaseTapSlot()
        {
            if (slot >= 0 && slot < tapSlots.Length && tapSlots[slot] == this) tapSlots[slot] = null;
            slot = -1;
        }

        /// <summary>Back to wandering (also after anything that went wrong).</summary>
        [Server]
        void EndAct()
        {
            ReleaseTapSlot();
            ReleaseBarSeat();
            AnticsEndAct();
            act = (byte)VillagerAct.Wander;
            vineyard = null;
            if (!agent.enabled)
            {
                agent.enabled = true;
                if (NavMesh.SamplePosition(transform.position, out var h, 5f, NavMesh.AllAreas)) agent.Warp(h.position);
            }
            if (agent.isOnNavMesh) agent.ResetPath();
            agent.speed = walkSpeed;
            walking = false;
            idleUntil = Time.time + Random.Range(1f, 3.5f);
        }

        /// <summary>Host, every frame: sobering, and the current activity. True while the activity drives the villager.</summary>
        bool ServerDrinkTick()
        {
            float now = Time.time, dt = Time.deltaTime;

            // Wearing off, in small steps (a SyncVar written every frame would be sent every sync interval).
            if (litres > 0f)
            {
                soberAcc += soberLitresPerMinute / 60f * dt;
                if (soberAcc >= 0.05f)
                {
                    litres = Mathf.Max(0f, litres - soberAcc);
                    soberAcc = 0f;
                    if (litres <= 0f) drankTonight = 0f;
                }
            }

            var a = Act;
            if (a == VillagerAct.Wander)
            {
                // Drunk: a bit faster, and the path zigzags.
                if (agent.enabled && agent.isOnNavMesh)
                {
                    float lvl = DrunkLevel;
                    agent.speed = walkSpeed * (1f + 0.25f * lvl);
                    if (walking && lvl > 0.3f)
                        agent.Move(transform.right * (Mathf.Sin(now * 2.1f + phase01 * 6.3f) * lvl * 0.9f * dt));
                }
                return AnticsWanderTick(now);   // has to pee, or trips over nothing (Villager.Antics.cs)
            }

            var bottle = GiantWineBottleController.Instance;
            switch (a)
            {
                case VillagerAct.ToTap:
                    if (bottle == null || bottle.Wine <= 0) { EndAct(); break; }
                    if (Arrived()) { agent.ResetPath(); SetAct(VillagerAct.Drinking, 90f); nextSip = now + secondsPerLitre; }
                    else if (Stuck() || now > actUntil) EndAct();
                    break;

                case VillagerAct.Drinking:
                    if (bottle == null) { EndAct(); break; }
                    Face(bottle.TapPoint);
                    if (now >= nextSip)
                    {
                        if (!bottle.ServerSell(1, out _)) { EndAct(); Say(VillagerLine.NoWine); break; }   // dry: off it goes
                        litres += 1f;
                        drankTonight += 1f;
                        sipsLeft--;
                        nextSip = now + secondsPerLitre;
                        if (sipsLeft <= 0 || litres + 1f > MaxLitres) { EndAct(); AfterDrinking(); }
                    }
                    else if (now > actUntil) EndAct();
                    break;

                case VillagerAct.Run:
                    if (Arrived() || Stuck() || now > actUntil) EndAct();
                    break;

                case VillagerAct.ToVine:
                    if (vineyard == null || !vineyard.vines[vineIndex]) { EndAct(); break; }
                    if (Arrived() || (now - progressTime > 3f && (transform.position - vineyard.vines[vineIndex].transform.position).sqrMagnitude < 9f))
                    {
                        agent.ResetPath();
                        if (afterArrive == VillagerAct.EatGrape)
                        {
                            if (vineyard.ServerSteal(vineIndex)) SetAct(VillagerAct.EatGrape, Random.Range(6f, 9f));
                            else EndAct();
                        }
                        else if (vineyard.IsWithered(vineIndex)) EndAct();
                        else SetAct(VillagerAct.PeeOnVine, Random.Range(4.5f, 6f));
                    }
                    else if (Stuck() || now > actUntil) EndAct();
                    break;

                case VillagerAct.PeeOnVine:
                    if (vineyard != null && vineyard.vines[vineIndex]) Face(vineyard.vines[vineIndex].transform.position);
                    if (now > actUntil)
                    {
                        if (vineyard != null) vineyard.ServerWither(vineIndex);
                        EndAct();
                    }
                    break;

                case VillagerAct.ToWater:
                    if (Arrived())
                    {
                        agent.ResetPath();
                        agent.enabled = false;   // swims off the NavMesh; the position goes out through NetworkTransform
                        swimLeaving = false;
                        swimEnd = now + Random.Range(9f, 15f);
                        SetAct(VillagerAct.Swim, 40f);
                    }
                    else if (Stuck() || now > actUntil) EndAct();
                    break;

                case VillagerAct.Swim:
                    Swim(now);
                    break;

                case VillagerAct.Stumble:
                case VillagerAct.Spin:
                case VillagerAct.Butterfly:
                case VillagerAct.Hug:
                    AnticTick(a, now);   // Villager.Antics.cs
                    break;

                case VillagerAct.ToDance:
                    DanceWalkTick(now);   // Villager.Festival.cs
                    break;

                case VillagerAct.Dance:
                    if (!FestivalDanceTick() && now > actUntil) EndAct();
                    break;

                case VillagerAct.Ouch:
                    OuchTick(now);   // Villager.Guard.cs
                    break;

                case VillagerAct.Flee:
                    if (Arrived() || Stuck() || now > actUntil) EndAct();
                    break;

                case VillagerAct.ToBar:
                case VillagerAct.BarSit:
                case VillagerAct.LeaveBar:
                    BarTick(a, now);   // Villager.Bar.cs
                    break;

                default:   // Pee, EatGrape, PassedOut: standing activities with a timer
                    if (now > actUntil)
                    {
                        EndAct();
                        if (a == VillagerAct.Pee) Say(VillagerLine.Relief);
                        else if (a == VillagerAct.PassedOut) Say(VillagerLine.WakeUp);
                    }
                    break;
            }
            return true;
        }

        // ------------------------------------------------------------------ deciding (host, when idle)

        /// <summary>Host: the villager finished something. Maybe a drink, maybe something silly. True if it started one.</summary>
        bool ServerTryStartActivity()
        {
            if (!ActivitiesEnabled) return false;
            var bottle = GiantWineBottleController.Instance;
            bool thirsty = litres + 1f <= MaxLitres && !Sulking
                           && Random.value < Mathf.Lerp(dayThirst, nightThirst, Evening) * FestivalThirst(bottle);
            if (thirsty)
            {
                // The meyhane first now and then (Villager.Bar.cs), else the giant bottle's tap.
                if (Random.value < barChance && TryStartBar()) return true;
                if (bottle != null && bottle.Wine > 0 && TryStartDrinking(bottle)) return true;
            }
            float lvl = DrunkLevel;
            return lvl > 0.2f && Random.value < mischief * Mathf.Clamp01(lvl * 1.4f) && TryStartMischief(lvl);
        }

        bool TryStartDrinking(GiantWineBottleController bottle)
        {
            EnsureTapSlots(bottle);
            int best = -1;
            float bestSq = float.MaxValue;
            for (int i = 0; i < tapSlots.Length; i++)
            {
                if (!slotOk[i] || tapSlots[i] != null) continue;
                float sq = (slotPos[i] - transform.position).sqrMagnitude;
                if (sq < bestSq) { bestSq = sq; best = i; }
            }
            if (best < 0 || !GoTo(slotPos[best], VillagerAct.ToTap, 1f + 0.2f * DrunkLevel, 80f)) return false;
            slot = best;
            tapSlots[best] = this;
            // A glass or two by day, more in the evening; never past its maximum.
            sipsLeft = Mathf.Clamp(Random.Range(1, 3) + (Evening > 0.5f ? 1 : 0), 1, Mathf.Max(1, Mathf.FloorToInt(MaxLitres - litres)));
            return true;
        }

        /// <summary>Two rings of spots in front of the tap, on the NavMesh.</summary>
        static void EnsureTapSlots(GiantWineBottleController bottle)
        {
            if (slotsFor == bottle) return;
            slotsFor = bottle;
            System.Array.Clear(tapSlots, 0, tapSlots.Length);
            Vector3 tap = bottle.TapPoint, dir = tap - bottle.BodyCentre;
            dir.y = 0f;
            dir = dir.sqrMagnitude > 1e-4f ? dir.normalized : bottle.transform.forward;
            for (int i = 0; i < slotPos.Length; i++)
            {
                bool inner = i < 5;
                float angle = inner ? -60f + i * 30f : -40f + (i - 5) * 40f;
                float radius = inner ? 1.5f : 2.7f;
                Vector3 p = tap + Quaternion.Euler(0f, angle, 0f) * dir * radius;
                slotOk[i] = NavMesh.SamplePosition(p, out var hit, 3f, NavMesh.AllAreas);
                slotPos[i] = slotOk[i] ? hit.position : p;
            }
        }

        bool TryStartMischief(float lvl)
        {
            float now = Time.time;
            // Shared cooldowns survive a restart of play mode (static): never further away than one cooldown.
            if (nextEatAt - now > eatCooldown) nextEatAt = 0f;
            if (nextWitherAt - now > witherCooldown) nextWitherAt = 0f;
            // Chased off by a guard lately: keeps away from the vines (Villager.Guard.cs).
            bool canEat = now >= nextEatAt && VineyardController.All.Count > 0 && !Shooed;
            bool canWither = now >= nextWitherAt && VineyardController.All.Count > 0 && !Shooed;

            float wRun = lvl > 0.2f ? 1f : 0f, wDance = lvl > 0.25f ? 1.2f : 0f, wPee = lvl > 0.4f ? 0.8f : 0f;
            float wSwim = lvl > 0.5f ? 0.7f : 0f, wEat = lvl > 0.3f && canEat ? 1.1f : 0f;
            float wWither = lvl > 0.55f && canWither ? 0.9f : 0f, wOut = lvl > 0.9f ? 0.5f : 0f;
            // The silly ones (Villager.Antics.cs).
            float wSpin = lvl > 0.3f ? 0.9f : 0f, wFly = lvl > 0.25f ? 0.9f : 0f, wHug = lvl > 0.3f ? 0.9f : 0f;
            float r = Random.value * (wRun + wDance + wPee + wSwim + wEat + wWither + wSpin + wFly + wHug + wOut);

            if ((r -= wRun) < 0f) return TryRun();
            if ((r -= wDance) < 0f) { Stand(VillagerAct.Dance, Random.Range(6f, 11f)); return true; }
            if ((r -= wPee) < 0f)
            {
                transform.rotation = Quaternion.Euler(0f, Random.Range(0f, 360f), 0f);   // turns its back on someone
                Stand(VillagerAct.Pee, Random.Range(4f, 6f));
                return true;
            }
            if ((r -= wSwim) < 0f) return TryStartSwim();
            if ((r -= wEat) < 0f)
            {
                if (!TryStartVine(VillagerAct.EatGrape)) return false;
                nextEatAt = now + eatCooldown;
                return true;
            }
            if ((r -= wWither) < 0f)
            {
                if (!TryStartVine(VillagerAct.PeeOnVine)) return false;
                nextWitherAt = now + witherCooldown;
                return true;
            }
            if ((r -= wSpin) < 0f) { StartSpin(); return true; }
            if ((r -= wFly) < 0f) { StartButterfly(); return true; }
            if ((r -= wHug) < 0f) return StartHug();
            Stand(VillagerAct.PassedOut, Random.Range(8f, 14f));
            return true;
        }

        void Stand(VillagerAct a, float seconds)
        {
            if (agent.isOnNavMesh) agent.ResetPath();
            walking = false;
            SetAct(a, seconds);
        }

        bool TryRun()
        {
            for (int i = 0; i < 6; i++)
            {
                Vector2 r = Random.insideUnitCircle.normalized * Random.Range(8f, wanderRadius * 1.5f);
                if (GoTo(transform.position + new Vector3(r.x, 0f, r.y), VillagerAct.Run, 2.8f, 20f)) return true;
            }
            return false;
        }

        /// <summary>A vine to eat from (has grapes) or to pee on (alive): the nearest of a few random ones.</summary>
        bool TryStartVine(VillagerAct what)
        {
            VineyardController bestV = null;
            int bestI = -1;
            float bestSq = 80f * 80f;
            var all = VineyardController.All;
            for (int k = 0; k < 12; k++)
            {
                var vc = all[Random.Range(0, all.Count)];
                if (vc == null || vc.Count == 0) continue;
                int i = Random.Range(0, vc.Count);
                var v = vc.vines[i];
                if (!v || vc.IsWithered(i) || (what == VillagerAct.EatGrape && vc.Available(i) <= 0)) continue;
                if (ArmedPlayerNear(v.transform.position, GuardRadius)) continue;   // a guard stands there
                float sq = (v.transform.position - transform.position).sqrMagnitude;
                if (sq < bestSq) { bestSq = sq; bestV = vc; bestI = i; }
            }
            if (bestV == null || !GoTo(bestV.vines[bestI].transform.position, VillagerAct.ToVine, 1f + 0.2f * DrunkLevel, 60f)) return false;
            vineyard = bestV;
            vineIndex = bestI;
            afterArrive = what;
            Say(VillagerLine.Sneak);
            return true;
        }

        /// <summary>To the bank of the stream (one of the fishing zones), then in for a swim.</summary>
        bool TryStartSwim()
        {
            if (water == null) water = FindFirstObjectByType<FishingSpot>();
            if (water == null || water.interactables == null || water.interactables.Length == 0) return false;
            BoxCollider best = null;
            float bestSq = 90f * 90f;
            for (int k = 0; k < 8; k++)
            {
                var it = water.interactables[Random.Range(0, water.interactables.Length)];
                var box = it != null && it.colliders != null && it.colliders.Length > 0 ? it.colliders[0] as BoxCollider : null;
                if (box == null) continue;
                float sq = (box.transform.position - transform.position).sqrMagnitude;
                if (sq < bestSq) { bestSq = sq; best = box; }
            }
            if (best == null) return false;
            var t = best.transform;
            // The zone box sits 0.15 m under the stream's surface, 0.4 m high.
            Vector3 centre = t.TransformPoint(best.center) + Vector3.up * 0.15f;
            Vector3 along = t.forward * (best.size.z * 0.35f);
            if (!NavMesh.SamplePosition(centre, out var bank, 7f, NavMesh.AllAreas)) return false;
            if (!GoTo(bank.position, VillagerAct.ToWater, 1.3f, 60f)) return false;
            swimShore = bank.position;
            swimA = centre - along;
            swimB = centre + along;
            return true;
        }

        void Swim(float now)
        {
            float t = now - actStart;
            Vector3 mid = (swimA + swimB) * 0.5f, pos;
            if (!swimLeaving && now >= swimEnd) { swimLeaving = true; swimExitFrom = transform.position; actStart = now; t = 0f; }
            if (swimLeaving)
            {
                float k = Mathf.Clamp01(t / 1.6f);
                pos = Vector3.Lerp(swimExitFrom, swimShore, Mathf.SmoothStep(0f, 1f, k));
                if (k >= 1f)
                {
                    transform.position = swimShore;
                    EndAct();   // agent back on at the bank
                    return;
                }
            }
            else if (t < 1.6f) pos = Vector3.Lerp(swimShore, mid, Mathf.SmoothStep(0f, 1f, t / 1.6f));
            else pos = Vector3.Lerp(swimA, swimB, 0.5f + 0.5f * Mathf.Sin((t - 1.6f) * 0.35f));
            Vector3 d = pos - transform.position; d.y = 0f;
            if (d.sqrMagnitude > 1e-6f)
                transform.rotation = Quaternion.RotateTowards(transform.rotation, Quaternion.LookRotation(d), 180f * Time.deltaTime);
            transform.position = pos;
        }

        // ------------------------------------------------------------------ movement helpers

        bool GoTo(Vector3 p, VillagerAct moving, float speedMul, float timeout)
        {
            if (!agent.enabled || !agent.isOnNavMesh) return false;
            if (!NavMesh.SamplePosition(p, out var hit, 2.5f, NavMesh.AllAreas)) return false;
            path ??= new NavMeshPath();
            if (!agent.CalculatePath(hit.position, path) || path.status != NavMeshPathStatus.PathComplete) return false;
            agent.SetPath(path);
            agent.speed = walkSpeed * speedMul;
            walking = false;
            progressPos = transform.position;
            progressTime = Time.time;
            SetAct(moving, timeout);
            return true;
        }

        bool Arrived() => agent.enabled && !agent.pathPending && agent.remainingDistance <= agent.stoppingDistance + 0.35f;

        bool Stuck()
        {
            if ((transform.position - progressPos).sqrMagnitude > 0.25f) { progressPos = transform.position; progressTime = Time.time; }
            return Time.time - progressTime > 5f;
        }

        void Face(Vector3 p)
        {
            Vector3 d = p - transform.position; d.y = 0f;
            if (d.sqrMagnitude > 0.01f)
                transform.rotation = Quaternion.RotateTowards(transform.rotation, Quaternion.LookRotation(d), 240f * Time.deltaTime);
        }
    }
}
