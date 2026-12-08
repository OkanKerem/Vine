using System.Collections.Generic;
using Mirror;
using UnityEngine;
using UnityEngine.AI;
using Vineyard.Winery;

namespace Vineyard.NPC
{
    /// <summary>What a villager is busy with. Everything but <see cref="Wander"/> owns the NavMeshAgent.</summary>
    public enum VillagerMood : byte
    {
        Wander = 0,
        /// <summary>Walking to a place in the line at the wine tap.</summary>
        ToTavern = 1,
        /// <summary>In the line at the wine tap (patience runs while waiting).</summary>
        Waiting = 2,
        /// <summary>Was served: walks off a few metres and drinks the glass.</summary>
        Drinking = 3,
        /// <summary>Drunk: goes to a wall and relieves himself.</summary>
        Peeing = 4,
        /// <summary>Drunk: stands, sways and sings.</summary>
        Singing = 5,
        /// <summary>Wasted: lies on his back and snores for a while.</summary>
        PassedOut = 6,
        /// <summary>Harvest Festival night: dances in the square around the bottle (Villager.Festival.cs).</summary>
        Dancing = 7,
        /// <summary>Drunk: trips mid-walk, lands flat on his face, lies there a moment, gets up (Villager.Antics.cs).</summary>
        Stumble = 8,
        /// <summary>Drunk: arms out, spins like a helicopter, then (often) falls over dizzy.</summary>
        Spinning = 9,
        /// <summary>Drunk: chases an imaginary butterfly in zigzags, grabbing at the air.</summary>
        Butterfly = 10,
        /// <summary>Drunk: walks up to a player or another villager and hugs them.</summary>
        Hugging = 11,
    }

    /// <summary>What a villager says in his speech bubble (sent as a byte; the text is picked on each client).</summary>
    public enum VillagerLine : byte { None = 0, Thanks, Tip, Angry, NoWine, Cheers, Hic, Relief, WakeUp, Joined, Festival,
                                    Oops, Dizzy, ButterflyChase, Hug, Hugged, MustPee }

    /// <summary>
    /// Tavern customers and drunk villagers (part of <see cref="Villager"/>, so the prefab needs no new component).
    ///
    /// Host: a small director picks wandering villagers and sends them to the line at the Giant Wine Bottle's tap.
    ///       A player clicks the tap to serve the first customer: the bottle loses a litre, the team gets paid
    ///       (<see cref="GiantWineBottleController.ServerServeCustomer"/>). The customer walks off, drinks, and gets drunker.
    ///       Drunk villagers stagger, sing, relieve themselves against walls and finally pass out.
    /// All:  mood / drunk level are SyncVars; poses (sway, glass in hand, lying down), the stream and the puddles are
    ///       built locally from them. Speech bubbles: <see cref="VillagerBubbles"/>.
    /// </summary>
    public partial class Villager
    {
        // Tuning lives in code so the prefab and the scene stay untouched.
        /// <summary>Host: the director sends customers to the tap. Tests switch it off to watch plain wandering.</summary>
        public static bool CustomersEnabled = true;
        /// <summary>Host: drunk villagers sing, pee and pass out on their own.</summary>
        public static bool DrunkAntics = true;

        public const int MaxQueue = 5;
        /// <summary>Seconds a customer waits in line before leaving without paying.</summary>
        public const float Patience = 70f;
        /// <summary>Seconds from being served to the empty glass.</summary>
        public const float DrinkSeconds = 6.5f;
        /// <summary>Drunk level one glass adds (0..1).</summary>
        public const float DrunkPerGlass = 0.24f;
        const float SoberPerSecond = 1f / 300f;
        const float PeeSeconds = 6f, SingSeconds = 8f, PassOutSeconds = 22f;
        /// <summary>Seconds between two customers (day, night). Evenings are busier.</summary>
        static readonly Vector2 CustomerInterval = new Vector2(11f, 6f);

        [SyncVar] byte mood;
        [SyncVar] double moodSince;
        [SyncVar] float drunk;
        /// <summary>Standing at the spot the current mood walked to (the wall for peeing).</summary>
        [SyncVar] bool moodThere;

        public VillagerMood Mood => (VillagerMood)mood;
        /// <summary>0..1 (synced in 0.02 steps).</summary>
        public float Drunk => drunk;
        /// <summary>NetworkTime when the current mood started.</summary>
        public double MoodSince => moodSince;
        /// <summary>1 → just got in line, 0 → about to leave. Only meaningful while <see cref="VillagerMood.Waiting"/>.</summary>
        public float PatienceLeft => Mood == VillagerMood.Waiting ? Mathf.Clamp01(1f - (float)((NetworkTime.time - moodSince) / Patience)) : 0f;
        /// <summary>Standing at the spot the current mood walked to (peeing: at the wall; hugging: in the hug).</summary>
        public bool MoodThere => moodThere;
        bool LyingDown => Mood == VillagerMood.PassedOut || Mood == VillagerMood.Stumble;
        /// <summary>The head is posed by the tavern code (no looking at players).</summary>
        bool HeadBusy => Mood == VillagerMood.PassedOut || Mood == VillagerMood.Singing || Mood == VillagerMood.Stumble
                      || Mood == VillagerMood.Spinning || Mood == VillagerMood.Butterfly
                      || (moodThere && (Mood == VillagerMood.Peeing || Mood == VillagerMood.Hugging));

        // ------------------------------------------------------------------ host

        float drunkTrue;
        float lastServedAt = -999f, nextAnticAt, lastPeeAt = -999f;
        bool moodWalking, moodArrived;
        Vector3 moodTarget, faceDir;
        float moodArrivedAt;
        int queueIndexShown = -1;

        // Shared by every villager on the host.
        static readonly List<Villager> queue = new List<Villager>();
        static int directorFrame = -1;
        static float nextCustomerAt;
        static Vector3[] slots;
        static Vector3 slotOut, tapPoint;
        static float slotsAt = -999f;
        static GiantWineBottleController slotsFor;

        /// <summary>Host: villagers in line (front first). Read-only for tests.</summary>
        public static IReadOnlyList<Villager> Queue => queue;

        /// <summary>Host: the customer the tap would serve now (first in line, standing there), or null.</summary>
        public static Villager ServerFrontCustomer()
        {
            if (queue.Count == 0) return null;
            var v = queue[0];
            return v != null && v.Mood == VillagerMood.Waiting && v.moodArrived ? v : null;
        }

        /// <summary>Host: this customer got a glass. False if he is not first in line any more.</summary>
        [Server]
        public bool ServerServe(out bool tip)
        {
            tip = false;
            if (ServerFrontCustomer() != this) return false;
            tip = PatienceLeft > 0.5f;
            queue.Remove(this);
            lastServedAt = Time.time;
            SetMood(VillagerMood.Drinking);
            GoTo(DrinkSpot());
            RpcSay(tip ? VillagerLine.Tip : VillagerLine.Thanks, (byte)Random.Range(0, 8));
            return true;
        }

        /// <summary>Host: send this villager to the line now (tests; the director does it on its own).</summary>
        [Server]
        public bool ServerJoinQueue()
        {
            if (stationary || Mood != VillagerMood.Wander || queue.Count >= MaxQueue || !agent.enabled) return false;
            queue.Add(this);
            SetMood(VillagerMood.ToTavern);
            queueIndexShown = -1;
            if (Random.value < 0.5f) RpcSay(VillagerLine.Joined, (byte)Random.Range(0, 8));
            return true;
        }

        /// <summary>Host: everyone in line goes back to wandering, silently (tests).</summary>
        [Server]
        public static void ServerClearQueue()
        {
            foreach (var v in queue.ToArray()) if (v != null) v.LeaveLine(VillagerLine.None);
            queue.Clear();
        }

        /// <summary>Host: set the drunk level (0..1) directly (tests, future drinks).</summary>
        [Server]
        public void ServerSetDrunk(float level)
        {
            drunkTrue = Mathf.Clamp01(level);
            drunk = Quantize(drunkTrue);
        }

        /// <summary>Host: start a drunk antic now (tests). Only from <see cref="VillagerMood.Wander"/>.</summary>
        [Server]
        public bool ServerStartAntic(VillagerMood m)
        {
            if (Mood != VillagerMood.Wander || stationary || !agent.enabled) return false;
            switch (m)
            {
                case VillagerMood.Peeing: StartPee(); return true;
                case VillagerMood.Singing: SetMood(VillagerMood.Singing); return true;
                case VillagerMood.PassedOut: SetMood(VillagerMood.PassedOut); return true;
                case VillagerMood.Stumble: StartStumble(); return true;
                case VillagerMood.Spinning: StartSpin(); return true;
                case VillagerMood.Butterfly: StartButterfly(); return true;
                case VillagerMood.Hugging: return StartHug();
            }
            return false;
        }

        static float Quantize(float v) => Mathf.Round(v * 50f) / 50f;

        void SetMood(VillagerMood m)
        {
            mood = (byte)m;
            moodSince = NetworkTime.time;
            moodWalking = moodArrived = false;
            moodThere = false;
            walking = false;
            if (agent.enabled && agent.isOnNavMesh)
            {
                bool down = m == VillagerMood.PassedOut || m == VillagerMood.Stumble;
                agent.ResetPath();
                agent.isStopped = down;   // after ResetPath, which clears it
                // Lying on the ground: nobody shoves him around (walkers step past him instead).
                if (down) agent.velocity = Vector3.zero;
                agent.obstacleAvoidanceType = down ? ObstacleAvoidanceType.NoObstacleAvoidance : avoidRest;
            }
            if (m == VillagerMood.Wander) idleUntil = Time.time + Random.Range(1f, 3f);
        }

        void GoTo(Vector3 p)
        {
            moodTarget = p;
            moodWalking = agent.enabled && agent.isOnNavMesh && agent.SetDestination(p);
            moodArrived = !moodWalking;
            moodThere = moodArrived;
            lastProgressPos = transform.position;
            lastProgressTime = Time.time;
        }

        /// <summary>Walks toward <see cref="moodTarget"/>; true once standing there (or stuck close enough).</summary>
        bool Walk()
        {
            if (moodArrived) return true;
            float now = Time.time;
            if ((transform.position - lastProgressPos).sqrMagnitude > 0.25f) { lastProgressPos = transform.position; lastProgressTime = now; }
            bool there = !agent.pathPending && agent.remainingDistance <= agent.stoppingDistance + 0.25f;
            bool stuck = now - lastProgressTime > 5f;
            if (there || stuck || agent.pathStatus == NavMeshPathStatus.PathInvalid)
            {
                agent.ResetPath();
                moodWalking = false;
                moodArrived = true;
                moodArrivedAt = now;
                moodThere = true;
            }
            return moodArrived;
        }

        void Face(Vector3 dir)
        {
            dir.y = 0f;
            if (dir.sqrMagnitude > 0.001f)
                transform.rotation = Quaternion.RotateTowards(transform.rotation, Quaternion.LookRotation(dir), 160f * Time.deltaTime);
        }

        /// <summary>Host, every frame from <see cref="Update"/>: true while the tavern code owns the agent.</summary>
        bool TavernServerUpdate()
        {
            DirectorTick();
            SoberTick();
            // Drunk walking is not slower, it is worse: big zigzags and stop-start lurches (Villager.Antics.cs).
            agent.speed = walkSpeed * DrunkGait() * (Mood == VillagerMood.ToTavern ? 1.15f : 1f);

            float now = Time.time;
            switch (Mood)
            {
                case VillagerMood.Wander:
                    return DrunkAntics && WanderAntics(now);

                case VillagerMood.ToTavern:
                case VillagerMood.Waiting:
                    UpdateInLine();
                    return true;

                case VillagerMood.Drinking:
                    if (Walk() && bottleFace.sqrMagnitude > 0.01f) Face(bottleFace);
                    if (NetworkTime.time - moodSince >= DrinkSeconds)
                    {
                        FinishGlass();
                        SetMood(VillagerMood.Wander);
                        RpcSay(drunkTrue > 0.45f ? VillagerLine.Hic : VillagerLine.Cheers, (byte)Random.Range(0, 8));
                    }
                    return true;

                case VillagerMood.Stumble: StumbleUpdate(); return true;
                case VillagerMood.Spinning: SpinUpdate(); return true;
                case VillagerMood.Butterfly: ButterflyUpdate(now); return true;
                case VillagerMood.Hugging: HugUpdate(now); return true;

                case VillagerMood.Peeing:
                    agent.speed *= 1.35f;   // in a hurry
                    if (!Walk()) moodArrivedAt = now;
                    else
                    {
                        Face(faceDir);
                        if (now - moodArrivedAt >= PeeSeconds)
                        {
                            SetMood(VillagerMood.Wander);
                            RpcSay(VillagerLine.Relief, (byte)Random.Range(0, 8));
                        }
                    }
                    return true;

                case VillagerMood.Singing:
                    if (NetworkTime.time - moodSince >= SingSeconds) SetMood(VillagerMood.Wander);
                    return true;

                case VillagerMood.Dancing:
                    DanceUpdate();
                    return true;

                case VillagerMood.PassedOut:
                    if (NetworkTime.time - moodSince >= PassOutSeconds)
                    {
                        drunkTrue = Mathf.Max(0f, drunkTrue - 0.3f);
                        drunk = Quantize(drunkTrue);
                        SetMood(VillagerMood.Wander);
                        RpcSay(VillagerLine.WakeUp, (byte)Random.Range(0, 8));
                    }
                    return true;
            }
            return false;
        }

        Vector3 bottleFace;

        void SoberTick()
        {
            if (drunkTrue <= 0f || Mood == VillagerMood.Drinking) return;
            drunkTrue = Mathf.Max(0f, drunkTrue - SoberPerSecond * Time.deltaTime);
            float q = Quantize(drunkTrue);
            if (!Mathf.Approximately(q, drunk)) drunk = q;
        }

        /// <summary>Finds the closest wall (NavMesh edge) that is not next to the tavern line and walks there.</summary>
        void StartPee()
        {
            lastPeeAt = Time.time;
            mustPee = false;
            SetMood(VillagerMood.Peeing);
            Vector3 me = transform.position;
            Vector3 target = me;
            faceDir = transform.forward;
            bool found = false;
            for (int attempt = 0; attempt < 6 && !found; attempt++)
            {
                Vector3 from = me;
                if (attempt > 0)
                {
                    Vector2 r = Random.insideUnitCircle * 8f;
                    if (!NavMesh.SamplePosition(me + new Vector3(r.x, 0f, r.y), out var s, 2f, NavMesh.AllAreas)) continue;
                    from = s.position;
                }
                if (!NavMesh.FindClosestEdge(from, out var edge, NavMesh.AllAreas) || (edge.position - me).magnitude > 14f) continue;
                if (slots != null && slots.Length > 0 && Flat(edge.position - slots[0]).magnitude < 5f) continue;   // not at the bar
                target = edge.position + edge.normal * 0.2f;
                faceDir = -edge.normal;
                found = true;
            }
            GoTo(target);
        }

        // ------------------------------------------------------------------ the line at the tap (host)

        void UpdateInLine()
        {
            int i = queue.IndexOf(this);
            var bottle = GiantWineBottleController.Instance;
            if (i < 0 || bottle == null || !ComputeSlots(bottle)) { LeaveLine(VillagerLine.None); return; }
            if (i != queueIndexShown)
            {
                queueIndexShown = i;
                GoTo(slots[Mathf.Min(i, slots.Length - 1)]);
            }
            bool there = Walk();
            if (Mood == VillagerMood.ToTavern)
            {
                if (there) SetMoodKeepPlace(VillagerMood.Waiting);
                else if (NetworkTime.time - moodSince > 70f) LeaveLine(VillagerLine.None);   // could not get there
                return;
            }
            // Waiting: look at the tap, give up when patience runs out.
            if (there) Face(tapPoint - transform.position);
            if (PatienceLeft <= 0f) LeaveLine(bottle.Wine <= 0 ? VillagerLine.NoWine : VillagerLine.Angry);
        }

        /// <summary>Waiting starts the patience clock without dropping the place in line.</summary>
        void SetMoodKeepPlace(VillagerMood m)
        {
            mood = (byte)m;
            moodSince = NetworkTime.time;
        }

        void LeaveLine(VillagerLine say)
        {
            queue.Remove(this);
            lastServedAt = Time.time;   // no instant come-back
            SetMood(VillagerMood.Wander);
            if (say != VillagerLine.None) RpcSay(say, (byte)Random.Range(0, 8));
        }

        /// <summary>Somewhere a few metres from the bar, off to the side of the line, facing the bottle.</summary>
        Vector3 DrinkSpot()
        {
            Vector3 centre = slots != null && slots.Length > 0 ? slots[0] : transform.position;
            for (int attempt = 0; attempt < 10; attempt++)
            {
                float ang = Random.Range(50f, 140f) * (Random.value < 0.5f ? -1f : 1f);
                Vector3 p = centre + Quaternion.Euler(0f, ang, 0f) * slotOut * Random.Range(3f, 6f);
                if (!NavMesh.SamplePosition(p, out var hit, 1.5f, NavMesh.AllAreas)) continue;
                bottleFace = tapPoint - hit.position;
                return hit.position;
            }
            bottleFace = tapPoint - transform.position;
            return transform.position;
        }

        /// <summary>
        /// Line places in front of the tap: the first one beside the tap (the serving player stands right in front
        /// of it and must still be able to aim at it), the rest trailing away at an angle.
        /// </summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            queue.Clear();
            directorFrame = -1;
            nextCustomerAt = 0f;
            slots = null;
            slotsFor = null;
            slotsAt = -999f;
            CustomersEnabled = true;
            DrunkAntics = true;
            FestivalResetStatics();
            AnticsResetStatics();
        }

        static bool ComputeSlots(GiantWineBottleController bottle)
        {
            if (slots != null && slotsFor == bottle && Time.time - slotsAt < 10f) return slots.Length > 0;
            slotsFor = bottle;
            slotsAt = Time.time;
            var tap = bottle.Find(InteractionPart.BottleTap, 0);
            if (tap == null) { slots = new Vector3[0]; return false; }
            tapPoint = tap.FeedbackPoint;
            Vector3 centre = bottle.wineLiquid ? bottle.wineLiquid.position : bottle.transform.position;
            Vector3 outDir = Flat(tapPoint - centre);
            if (outDir.sqrMagnitude < 0.01f) outDir = Vector3.forward;
            outDir.Normalize();
            Vector3 side = Vector3.Cross(Vector3.up, outDir);
            slotOut = outDir;

            // Front place: in front of the tap and a step to one side.
            Vector3 front = Vector3.zero; float sideSign = 1f; bool ok = false;
            foreach (float d in new[] { 1.3f, 1.7f, 2.2f, 2.8f, 3.5f })
            {
                foreach (float s in new[] { 1.0f, -1.0f, 1.6f, -1.6f, 0.5f, -0.5f })
                {
                    if (!NavMesh.SamplePosition(tapPoint + outDir * d + side * s, out var hit, 0.6f, NavMesh.AllAreas)) continue;
                    front = hit.position; sideSign = Mathf.Sign(s); ok = true; break;
                }
                if (ok) break;
            }
            if (!ok && NavMesh.SamplePosition(tapPoint + outDir * 2f, out var any, 6f, NavMesh.AllAreas)) { front = any.position; ok = true; }
            if (!ok) { slots = new Vector3[0]; return false; }

            Vector3 trail = (outDir * 0.55f + side * sideSign * 0.85f).normalized;
            slots = new Vector3[MaxQueue];
            slots[0] = front;
            for (int i = 1; i < MaxQueue; i++)
            {
                Vector3 want = front + trail * 0.95f * i;
                slots[i] = NavMesh.SamplePosition(want, out var hit, 0.8f, NavMesh.AllAreas) ? hit.position
                         : NavMesh.SamplePosition(front + outDir * 0.95f * i, out hit, 1.2f, NavMesh.AllAreas) ? hit.position
                         : slots[i - 1];
            }
            return true;
        }

        /// <summary>Host: line places (front first), for tests. Empty if the bottle has no tap.</summary>
        public static Vector3[] ServerQueueSlots()
        {
            var b = GiantWineBottleController.Instance;
            return b != null && ComputeSlots(b) ? (Vector3[])slots.Clone() : new Vector3[0];
        }

        static Vector3 Flat(Vector3 v) { v.y = 0f; return v; }

        /// <summary>Host, once per frame: tell the bottle about the line, and now and then send a new customer.</summary>
        static void DirectorTick()
        {
            if (directorFrame == Time.frameCount) return;
            directorFrame = Time.frameCount;
            queue.RemoveAll(v => v == null || (v.Mood != VillagerMood.ToTavern && v.Mood != VillagerMood.Waiting));

            var bottle = GiantWineBottleController.Instance;
            if (bottle == null) return;
            bottle.ServerSetCustomers(queue.Count, ServerFrontCustomer() != null);
            FestivalDirector(bottle);   // dancers on festival night (Villager.Festival.cs)

            float now = Time.time;
            if (!CustomersEnabled || now < nextCustomerAt) return;
            float night = Vineyard.World.DayNightCycle.Instance != null ? Vineyard.World.DayNightCycle.Instance.Night : 0f;
            nextCustomerAt = now + Mathf.Lerp(CustomerInterval.x, CustomerInterval.y, night) * Random.Range(0.75f, 1.25f)
                                 * (bottle.FestivalLive ? FestivalCustomerFactor : 1f);
            // Only as many customers as there are glasses in the bottle.
            if (queue.Count >= MaxQueue || bottle.Wine <= queue.Count || !ComputeSlots(bottle)) return;

            Villager best = null;
            float bestScore = float.MaxValue;
            foreach (var v in All)
            {
                if (v == null || v.stationary || v.Mood != VillagerMood.Wander || !v.agent.enabled || !v.agent.isOnNavMesh) continue;
                if (v.drunkTrue >= 0.9f || now - v.lastServedAt < 35f) continue;
                // Close ones and the already-merry ones (they want another) come first, with some luck.
                float score = Flat(v.transform.position - slots[0]).magnitude - v.drunkTrue * 15f + Random.Range(0f, 12f);
                if (score < bestScore) { bestScore = score; best = v; }
            }
            if (best != null) best.ServerJoinQueue();
        }

        public override void OnStopServer()
        {
            queue.Remove(this);
        }

        // ------------------------------------------------------------------ speech (everyone)

        /// <summary>Last thing said: line, variant, local time.</summary>
        public VillagerLine Line { get; private set; }
        public byte LineVariant { get; private set; }
        public float LineTime { get; private set; } = -999f;

        [ClientRpc]
        void RpcSay(VillagerLine line, byte variant)
        {
            Line = line;
            LineVariant = variant;
            LineTime = Time.time;
        }

        // ------------------------------------------------------------------ poses and props (everyone)

        Quaternion modelRotRest = Quaternion.identity;
        Transform handR;
        float armForwardSign = 1f;
        float lie, sway, glassTilt;
        GameObject glass;
        LineRenderer stream;
        VillagerPuddle puddle;
        double puddleFor = -1;

        ObstacleAvoidanceType avoidRest = ObstacleAvoidanceType.HighQualityObstacleAvoidance;

        void TavernAwake()
        {
            if (agent) avoidRest = agent.obstacleAvoidanceType;
            if (model) modelRotRest = model.localRotation;
            handR = armR ? FindDeep(armR, "HandR") : null;
            // Which way round the arm's X rotation swings the hand forward (depends on how the model was imported).
            if (armR)
            {
                Transform probe = handR ? handR : (armR.childCount > 0 ? armR.GetChild(0) : null);
                if (probe)
                {
                    var rest = armR.localRotation;
                    armR.localRotation = rest * Quaternion.Euler(80f, 0f, 0f);
                    float plus = Vector3.Dot(probe.position - armR.position, transform.forward);
                    armR.localRotation = rest * Quaternion.Euler(-80f, 0f, 0f);
                    float minus = Vector3.Dot(probe.position - armR.position, transform.forward);
                    armR.localRotation = rest;
                    armForwardSign = plus >= minus ? 1f : -1f;
                }
            }
        }

        static Transform FindDeep(Transform t, string name)
        {
            if (t.name == name) return t;
            foreach (Transform c in t)
            {
                var r = FindDeep(c, name);
                if (r) return r;
            }
            return null;
        }

        /// <summary>Everyone, after the walk animation: drunk sway, drinking / singing arms, lying down, stream.</summary>
        void TavernPose(float dt)
        {
            if (!model) return;
            var m = Mood;
            float t = Time.time + (seed % 100);

            // Lying down eases in (a slow fall) and out (getting up).
            lie = Mathf.MoveTowards(lie, m == VillagerMood.PassedOut ? 1f : 0f, dt * (m == VillagerMood.PassedOut ? 1.4f : 0.8f));
            float drinkingFor = (float)(NetworkTime.time - moodSince);   // = time in the current mood
            // Face down after a trip (Villager.Antics.cs): falls fast, gets up slowly.
            plant = Mathf.MoveTowards(plant, PlantTarget(m, drinkingFor), dt * (PlantTarget(m, drinkingFor) > plant ? 5f : 1.1f));
            float wantSway = drunk > 0.15f ? drunk : 0f;
            if (m == VillagerMood.Singing) wantSway = Mathf.Max(wantSway, 0.6f);
            if (m == VillagerMood.Wander && Line == VillagerLine.Dizzy && Time.time - LineTime < 4f) wantSway = 1f;
            sway = Mathf.Lerp(sway, wantSway, 1f - Mathf.Exp(-2f * dt));

            float down = Mathf.Max(Ease(lie), Ease(plant));
            float roll = Mathf.Sin(t * 1.7f) * (12f + 10f * sway) * sway;
            float pitch = Mathf.Sin(t * 1.1f) * 6f * sway;
            float layAngle = Ease(lie) * -86f + Ease(plant) * 84f;   // on his back / flat on his face
            spinYaw = SpinYaw(m, drinkingFor, dt);
            model.localRotation = Quaternion.Euler(0f, spinYaw, 0f)
                                * Quaternion.Euler(layAngle + pitch * (1f - down), 0f, roll * (1f - down)) * modelRotRest;
            if (down > 0f) model.localPosition = modelRest + Vector3.up * (0.16f * down);
            Hiccup();

            // Arms.
            if (m == VillagerMood.Drinking && armR)
            {
                // Holds the glass at the chest while walking, then three sips.
                float raise = 35f;
                if (speed < 0.25f)
                {
                    float sipT = Mathf.Repeat(drinkingFor, 2f) / 2f;
                    raise = Mathf.Lerp(35f, 112f, Mathf.Sin(Mathf.Clamp01(sipT * 1.25f) * Mathf.PI));
                }
                glassTilt = Mathf.Clamp01((raise - 70f) / 42f) * 75f;
                armR.localRotation = armRRest * Quaternion.Euler(raise * armForwardSign, 0f, 0f);
            }
            else if (m == VillagerMood.Singing)
            {
                float wave = Mathf.Sin(t * 3.2f) * 25f;
                if (armR) armR.localRotation = armRRest * Quaternion.Euler((140f + wave) * armForwardSign, 0f, 0f);
                if (armL) armL.localRotation = armLRest * Quaternion.Euler((140f - wave) * armForwardSign, 0f, 0f);
                if (head) head.localRotation = headRest * Quaternion.Euler(-12f, Mathf.Sin(t * 1.6f) * 20f, 0f);
            }
            else if (m == VillagerMood.Dancing) DancePose(t);
            else if (AnticPose(m, t, drinkingFor)) { }   // trip, spin, butterfly, hug, pee (Villager.Antics.cs)
            else if (lie > 0.01f)
            {
                // Arms flop out to the sides.
                if (armR) armR.localRotation = armRRest * Quaternion.Euler(0f, 0f, 60f * lie);
                if (armL) armL.localRotation = armLRest * Quaternion.Euler(0f, 0f, -60f * lie);
            }
            else BalanceArms(t);   // drunk: arms out for balance while staggering

            UpdateGlass(m == VillagerMood.Drinking && drinkingFor < DrinkSeconds - 0.2f);
            UpdateButterfly(m == VillagerMood.Butterfly, t);
            UpdatePee(m == VillagerMood.Peeing && moodThere && speed < 0.3f);
        }

        static float Ease(float x) => x * x * (3f - 2f * x);

        // A glass of red wine in the right hand.
        void UpdateGlass(bool show)
        {
            if (!show) { if (glass) glass.SetActive(false); return; }
            Transform parent = handR ? handR : armR;
            if (!parent) return;
            if (!glass)
            {
                glass = BuildGlass();
                glass.transform.SetParent(parent, false);
                Vector3 ls = parent.lossyScale;
                glass.transform.localScale = new Vector3(1f / Mathf.Max(ls.x, 1e-4f), 1f / Mathf.Max(ls.y, 1e-4f), 1f / Mathf.Max(ls.z, 1e-4f));
            }
            glass.SetActive(true);
            // Held in front of the fist (the blocky hand is bigger than the glass), upright; tipped towards the face while sipping.
            glass.transform.position = parent.position + transform.forward * 0.1f + Vector3.down * 0.06f;
            glass.transform.rotation = Quaternion.AngleAxis(-glassTilt, transform.right) * Quaternion.LookRotation(transform.forward, Vector3.up);
            // The wine goes down over the three sips.
            var wine = glass.transform.Find("Wine");
            if (wine)
            {
                float left = 1f - Mathf.Clamp01((float)(NetworkTime.time - moodSince - 0.5f) / (DrinkSeconds - 0.8f));
                float h = Mathf.Max(0.006f, 0.112f * left);
                wine.localScale = new Vector3(0.092f, h * 0.5f, 0.092f);
                wine.localPosition = new Vector3(0f, 0.016f + h * 0.5f, 0f);
            }
        }

        static Material glassMat, wineMat, streamMat;

        internal static Material MakeMat(Color c, float smooth)
        {
            var sh = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            var m = new Material(sh);
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
            if (m.HasProperty("_Color")) m.SetColor("_Color", c);
            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", smooth);
            if (m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", smooth);
            return m;
        }

        static GameObject Cylinder(string name, Transform parent, Material mat, Vector3 pos, Vector3 scale)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            go.name = name;
            Object.Destroy(go.GetComponent<Collider>());
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localScale = scale;   // a unit cylinder is 2 m tall: y scale = half height
            var r = go.GetComponent<MeshRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return go;
        }

        /// <summary>A small tumbler (village tavern style) with red wine in it. Origin at the bottom.</summary>
        static GameObject BuildGlass()
        {
            glassMat ??= MakeMat(new Color(0.86f, 0.9f, 0.9f), 0.92f);
            wineMat ??= MakeMat(new Color(0.42f, 0.03f, 0.09f), 0.85f);
            var root = new GameObject("WineGlass (runtime)");
            // Thick glass foot, the wine column above it and a thin glass rim ring at the top.
            Cylinder("Glass", root.transform, glassMat, new Vector3(0f, 0.008f, 0f), new Vector3(0.1f, 0.008f, 0.1f));
            Cylinder("Wine", root.transform, wineMat, new Vector3(0f, 0.072f, 0f), new Vector3(0.092f, 0.056f, 0.092f));
            Cylinder("Rim", root.transform, glassMat, new Vector3(0f, 0.132f, 0f), new Vector3(0.102f, 0.004f, 0.102f));
            return root;
        }

        void UpdatePee(bool on)
        {
            if (!on)
            {
                if (stream) stream.enabled = false;
                return;
            }
            if (!stream)
            {
                streamMat ??= MakeMat(new Color(0.95f, 0.82f, 0.25f), 0.9f);
                var go = new GameObject("PeeStream (runtime)");
                go.transform.SetParent(transform, false);
                stream = go.AddComponent<LineRenderer>();
                stream.sharedMaterial = streamMat;
                stream.positionCount = 10;
                stream.widthMultiplier = 0.03f;
                stream.useWorldSpace = true;
                stream.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                stream.numCapVertices = 2;
            }
            stream.enabled = true;
            // A little arc from the belt to the ground in front, wobbling.
            Vector3 fwd = transform.forward;
            Vector3 start = transform.position + Vector3.up * 0.88f + fwd * 0.16f;
            float reach = 0.55f + Mathf.Sin(Time.time * 7f) * 0.06f;
            Vector3 end = transform.position + fwd * reach + transform.right * Mathf.Sin(Time.time * 3f) * 0.08f + Vector3.up * 0.02f;
            if (Physics.Raycast(end + Vector3.up * 0.6f, Vector3.down, out var hit, 1.5f, ~(1 << 2), QueryTriggerInteraction.Ignore)) end = hit.point + Vector3.up * 0.01f;
            for (int i = 0; i < stream.positionCount; i++)
            {
                float k = i / (float)(stream.positionCount - 1);
                Vector3 p = Vector3.Lerp(start, end, k) + Vector3.up * (Mathf.Sin(k * Mathf.PI) * 0.12f * (1f - k * 0.4f));
                stream.SetPosition(i, p);
            }
            // One puddle per episode, growing while he goes.
            if (puddleFor != moodSince)
            {
                puddleFor = moodSince;
                puddle = VillagerPuddle.Spawn(end, hit.normal.sqrMagnitude > 0.5f ? hit.normal : Vector3.up);
            }
            if (puddle) puddle.Grow(Time.deltaTime / PeeSeconds);
        }
    }
}
