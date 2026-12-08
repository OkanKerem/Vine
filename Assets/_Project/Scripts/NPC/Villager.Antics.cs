using Mirror;
using UnityEngine;
using UnityEngine.AI;

namespace Vineyard.NPC
{
    /// <summary>
    /// The extra-silly drunk antics (part of <see cref="Villager"/>), on top of the activities in Villager.Drinking.cs.
    ///
    /// Host: a drunk villager walking about now and then trips over nothing and lands on his face
    ///       (<see cref="VillagerAct.Stumble"/>). When idle he may spin like a helicopter until he falls over
    ///       (<see cref="VillagerAct.Spin"/>), chase an imaginary butterfly (<see cref="VillagerAct.Butterfly"/>) or walk
    ///       up to someone, a player first, and hug them (<see cref="VillagerAct.Hug"/>). About one round of drinks in
    ///       five (<see cref="PeeChance"/>) leaves him needing to pee a few seconds later, whatever he is doing.
    /// All:  the poses are built in <see cref="AnticPose"/> from the synced activity and its age, so clients only animate.
    /// </summary>
    public partial class Villager
    {
        /// <summary>Host: share of finished rounds at the tap after which the villager has to pee. Tests set 0 or 1.</summary>
        public static float PeeChance = 0.2f;

        const float StumbleSeconds = 3.4f, SpinSeconds = 4.5f, ButterflySeconds = 7f, HugSeconds = 5f, HugGiveUp = 16f;
        /// <summary>Seconds on the face after a trip (getting up takes the rest of <see cref="StumbleSeconds"/>).</summary>
        const float PlantUntil = 2.5f;

        /// <summary>Hug: standing in the hug (false while walking up to them).</summary>
        [SyncVar] bool actThere;

        // host
        bool mustPee, saidOops;
        float peeAt, nextTripCheck, repathAt, hugEnd;
        Vector3 stumbleDir;
        Transform hugTarget;
        Villager hugVillager;

        // everyone (pose)
        float plant, spinYaw, spinVel;
        GameObject butterfly;
        Transform wingL, wingR;
        static Material wingMat, wingMat2;

        static void AnticsResetStatics() => PeeChance = 0.2f;

        /// <summary>Standing at the one being hugged.</summary>
        public bool ActThere => actThere;
        /// <summary>Host: this villager will hurry off to pee soon (rolled per finished round of drinks).</summary>
        public bool ServerMustPee => mustPee;

        // ------------------------------------------------------------------ host: test hooks

        /// <summary>Host: set how drunk the villager is (0..1) directly (tests).</summary>
        [Server]
        public void ServerSetDrunk(float level)
        {
            litres = Mathf.Clamp01(level) * Tolerance;
            drankTonight = Mathf.Max(drankTonight, litres);
        }

        /// <summary>Host: one litre down the hatch right now, like the end of a round at the tap (tests).</summary>
        [Server]
        public void ServerDrinkUp()
        {
            litres += 1f;
            drankTonight += 1f;
            AfterDrinking();
        }

        /// <summary>Host: go for a drink at the tap now, as if thirsty (tests). False if there is no free spot or no wine.</summary>
        [Server]
        public bool ServerGoForDrink()
        {
            var bottle = Vineyard.Winery.GiantWineBottleController.Instance;
            return Act == VillagerAct.Wander && !stationary && bottle != null && bottle.Wine > 0 && TryStartDrinking(bottle);
        }

        /// <summary>Host: start an activity now (tests). Only from <see cref="VillagerAct.Wander"/>.</summary>
        [Server]
        public bool ServerStartAntic(VillagerAct a)
        {
            if (Act != VillagerAct.Wander || stationary || !agent.enabled || !agent.isOnNavMesh) return false;
            switch (a)
            {
                case VillagerAct.Stumble: StartStumble(); return true;
                case VillagerAct.Spin: StartSpin(); return true;
                case VillagerAct.Butterfly: StartButterfly(); return true;
                case VillagerAct.Hug: return StartHug();
                case VillagerAct.Pee: StartPee(); return true;
                case VillagerAct.Dance: Stand(VillagerAct.Dance, Random.Range(6f, 11f)); return true;
                case VillagerAct.PassedOut: Stand(VillagerAct.PassedOut, Random.Range(8f, 14f)); return true;
            }
            return false;
        }

        // ------------------------------------------------------------------ host: hooks from Villager.Drinking.cs

        /// <summary>A round at the tap is over: cheers (or hic), and maybe he will need to pee soon.</summary>
        void AfterDrinking()
        {
            Say(DrunkLevel > 0.45f ? VillagerLine.Hic : VillagerLine.Cheers);
            if (!mustPee && Random.value < PeeChance)
            {
                mustPee = true;
                peeAt = Time.time + Random.Range(5f, 12f);
            }
        }

        /// <summary>Whatever ended, the antic state goes with it.</summary>
        void AnticsEndAct()
        {
            actThere = false;
            hugTarget = null;
            hugVillager = null;
            festivalDancer = false;
            if (agent.enabled && agent.isOnNavMesh) agent.isStopped = false;
        }

        /// <summary>Host, every frame while wandering: true if an antic took over.</summary>
        bool AnticsWanderTick(float now)
        {
            if (!ActivitiesEnabled || stationary) return false;
            if (mustPee && now >= peeAt)
            {
                StartPee();
                Say(VillagerLine.MustPee);
                return true;
            }
            // Trips over nothing now and then while walking (checked twice a second).
            float lvl = DrunkLevel;
            if (!walking || lvl < 0.3f || now < nextTripCheck) return false;
            nextTripCheck = now + 0.5f;
            if (Random.value < (0.05f + 0.15f * lvl) * 0.5f)
            {
                StartStumble();
                return true;
            }
            return false;
        }

        void StartPee()
        {
            mustPee = false;
            transform.rotation = Quaternion.Euler(0f, Random.Range(0f, 360f), 0f);   // turns his back on someone
            Stand(VillagerAct.Pee, Random.Range(4f, 6f));
        }

        /// <summary>Host, every frame for the four antics.</summary>
        void AnticTick(VillagerAct a, float now)
        {
            switch (a)
            {
                case VillagerAct.Stumble: StumbleTick(); break;
                case VillagerAct.Spin: SpinTick(); break;
                case VillagerAct.Butterfly: ButterflyTick(now); break;
                case VillagerAct.Hug: HugTick(now); break;
            }
        }

        // ------------------------------------------------------------------ host: the antics

        void StartStumble()
        {
            if (agent.isOnNavMesh) agent.ResetPath();
            walking = false;
            stumbleDir = transform.forward;
            saidOops = false;
            SetAct(VillagerAct.Stumble, StumbleSeconds);
        }

        void StumbleTick()
        {
            float age = ActAge;
            if (agent.enabled && agent.isOnNavMesh)
            {
                if (age < 0.35f) agent.Move(stumbleDir * 2.4f * Time.deltaTime);   // the lurch forward before the fall
                else if (!agent.isStopped) { agent.isStopped = true; agent.velocity = Vector3.zero; }   // nobody shoves him around
            }
            if (!saidOops && age >= PlantUntil)
            {
                saidOops = true;
                Say(VillagerLine.Oops);
            }
            if (Time.time > actUntil) EndAct();
        }

        void StartSpin() => Stand(VillagerAct.Spin, SpinSeconds);

        void SpinTick()
        {
            if (Time.time <= actUntil) return;
            Say(VillagerLine.Dizzy);
            // Dizzy: more often than not straight onto his face.
            if (Random.value < 0.55f) StartStumble();
            else EndAct();
        }

        void StartButterfly()
        {
            walking = false;
            repathAt = 0f;
            SetAct(VillagerAct.Butterfly, ButterflySeconds);
            Say(VillagerLine.ButterflyChase);
        }

        void ButterflyTick(float now)
        {
            if (now > actUntil)
            {
                EndAct();
                Say(VillagerLine.Hic);
                return;
            }
            if (!agent.enabled || !agent.isOnNavMesh) { EndAct(); return; }
            agent.speed = walkSpeed * 2.1f;
            if (now < repathAt) return;
            repathAt = now + Random.Range(0.6f, 1.2f);
            // Darts off somewhere close by, a new way each time.
            Vector3 dir = Quaternion.Euler(0f, Random.Range(-120f, 120f), 0f) * transform.forward;
            if (NavMesh.SamplePosition(transform.position + dir * Random.Range(2.5f, 4.5f), out var hit, 1.5f, NavMesh.AllAreas))
                agent.SetDestination(hit.position);
        }

        /// <summary>Picks someone to hug: a player close by first, else the nearest wandering villager.</summary>
        bool StartHug()
        {
            Transform target = null;
            Villager tv = null;
            var player = NearestPlayer(15f);
            if (player != null && Random.value < 0.65f) target = player;
            else
            {
                float best = 15f * 15f;
                foreach (var v in All)
                {
                    if (v == null || v == this || v.stationary || v.Act != VillagerAct.Wander) continue;
                    float sq = (v.transform.position - transform.position).sqrMagnitude;
                    if (sq < best) { best = sq; tv = v; }
                }
                target = tv != null ? tv.transform : player;
            }
            if (target == null || !agent.enabled || !agent.isOnNavMesh) return false;
            walking = false;
            SetAct(VillagerAct.Hug, HugGiveUp);
            hugTarget = target;
            hugVillager = tv;
            actThere = false;
            repathAt = 0f;
            Say(VillagerLine.Hug);
            return true;
        }

        void HugTick(float now)
        {
            bool targetBusy = hugVillager != null && hugVillager.Act != VillagerAct.Wander;
            if (hugTarget == null || targetBusy || (!actThere && now > actUntil) || !agent.enabled || !agent.isOnNavMesh)
            {
                EndAct();
                return;
            }
            Vector3 to = Flat(hugTarget.position - transform.position);
            float d = to.magnitude;
            if (!actThere)
            {
                agent.speed = walkSpeed * 1.3f;   // eager
                if (d < 1.0f)
                {
                    agent.ResetPath();
                    actThere = true;
                    hugEnd = now + HugSeconds;
                    if (hugVillager != null) hugVillager.Say(VillagerLine.Hugged);
                }
                else if (now >= repathAt)
                {
                    repathAt = now + 0.4f;
                    Vector3 spot = hugTarget.position - (d > 0.01f ? to / d : transform.forward) * 0.75f;
                    if (NavMesh.SamplePosition(spot, out var hit, 1.5f, NavMesh.AllAreas)) agent.SetDestination(hit.position);
                }
                return;
            }
            Face(hugTarget.position);
            if (hugVillager != null) hugVillager.HeldInHug(transform.position);
            if (d > 1.9f) { actThere = false; repathAt = 0f; actUntil = now + HugGiveUp; }   // they walked off: after them
            else if (now >= hugEnd)
            {
                EndAct();
                Say(VillagerLine.Hic);
            }
        }

        /// <summary>Host: a hugged (wandering) villager stands still and turns to the hugger.</summary>
        void HeldInHug(Vector3 from)
        {
            walking = false;
            if (agent.enabled && agent.isOnNavMesh && agent.hasPath) agent.ResetPath();
            idleUntil = Mathf.Max(idleUntil, Time.time + 1.5f);
            Face(from);
        }

        // ------------------------------------------------------------------ everyone: poses

        /// <summary>
        /// Everyone, from <see cref="AnimateActivity"/>: the pose for the antics (body rotation and offset, where the
        /// arms point). False when the activity has no pose here.
        /// </summary>
        bool AnticPose(VillagerAct a, float t, float dt, ref Quaternion rot, ref Vector3 offset, ref Vector3 dirL, ref Vector3 dirR)
        {
            float age = ActAge;
            Vector3 fwd = transform.forward, right = transform.right, up = Vector3.up;

            // Face down after a trip: falls fast, gets up slowly.
            float plantTarget = a == VillagerAct.Stumble && age >= 0.12f && age < PlantUntil ? 1f : 0f;
            plant = Mathf.MoveTowards(plant, plantTarget, dt * (plantTarget > plant ? 5f : 1.1f));
            spinYaw = SpinYaw(a == VillagerAct.Spin, age, dt);

            switch (a)
            {
                case VillagerAct.Stumble:
                {
                    float p = Ease(plant);
                    rot = modelRestRot * Quaternion.Euler(84f * p, 0f, 0f);
                    offset.y += 0.16f * p;
                    if (age < 0.3f)
                    {
                        // Windmilling while tripping.
                        dirL = Quaternion.AngleAxis(t * 900f, right) * fwd;
                        dirR = Quaternion.AngleAxis(t * 900f + 180f, right) * fwd;
                    }
                    else
                    {
                        // Flat out, arms over the head (along the body, which now lies forward).
                        Vector3 over = Vector3.Slerp(-up, fwd, p);
                        dirL = (over - right * 0.25f).normalized;
                        dirR = (over + right * 0.25f).normalized;
                    }
                    float kick = Mathf.Sin(t * 8f) * 22f * plant;   // swims on the ground
                    if (legL) legL.localRotation = legLRest * Quaternion.Euler(kick, 0f, 0f);
                    if (legR) legR.localRotation = legRRest * Quaternion.Euler(-kick, 0f, 0f);
                    if (head) head.localRotation = headRest * Quaternion.Euler(-25f * plant, 0f, 0f);
                    return true;
                }
                case VillagerAct.Spin:
                {
                    // Helicopter: arms straight out, turning with the body.
                    Quaternion yaw = Quaternion.AngleAxis(spinYaw, up);
                    rot = Quaternion.Euler(0f, spinYaw, 0f) * modelRestRot;
                    dirL = yaw * -right;
                    dirR = yaw * right;
                    if (head) head.localRotation = headRest * Quaternion.Euler(-25f, 0f, Mathf.Sin(t * 3f) * 15f);
                    return true;
                }
                case VillagerAct.Butterfly:
                {
                    // Grabbing at the air in front, above the head.
                    float g = Mathf.Sin(t * 13f) * 0.35f;
                    dirL = (up * 0.8f + fwd * (0.6f + g) - right * 0.2f).normalized;
                    dirR = (up * 0.8f + fwd * (0.6f - g) + right * 0.2f).normalized;
                    if (head) head.localRotation = headRest * Quaternion.Euler(-28f, Mathf.Sin(t * 2.3f) * 30f, 0f);
                    return true;
                }
                case VillagerAct.Hug:
                {
                    if (!actThere)
                    {
                        // Arms out, here I come.
                        float w = Mathf.Sin(t * 5f) * 0.12f;
                        dirL = (fwd - right * (0.35f + w)).normalized;
                        dirR = (fwd + right * (0.35f + w)).normalized;
                        return true;
                    }
                    // Wrapped round, rocking.
                    dirL = (fwd * 0.8f + right * 0.45f).normalized;
                    dirR = (fwd * 0.8f - right * 0.45f).normalized;
                    rot = modelRestRot * Quaternion.Euler(9f, 0f, Mathf.Sin(t * 2.2f) * 8f);
                    if (head) head.localRotation = headRest * Quaternion.Euler(10f, 0f, 22f);
                    return true;
                }
            }
            if (plant > 0.001f)
            {
                // Getting up again after a trip.
                rot = rot * Quaternion.Euler(84f * Ease(plant), 0f, 0f);
                offset.y += 0.16f * Ease(plant);
            }
            return false;
        }

        /// <summary>Model yaw for the helicopter spin: winds up, whirls, slows down; turns back afterwards.</summary>
        float SpinYaw(bool spinning, float age, float dt)
        {
            if (!spinning)
            {
                spinVel = 0f;
                return Mathf.MoveTowardsAngle(spinYaw, 0f, 540f * dt);
            }
            float want = 950f * Mathf.Clamp01(age / 0.6f) * Mathf.Clamp01((SpinSeconds - age) / 0.9f);
            spinVel = Mathf.Lerp(spinVel, want, 1f - Mathf.Exp(-6f * dt));
            return Mathf.Repeat(spinYaw + spinVel * dt, 360f);
        }

        /// <summary>A little jump on every "hic".</summary>
        float HiccupLift()
        {
            if (Line != VillagerLine.Hic) return 0f;
            float k = (Time.time - LineTime) / 0.3f;
            return k >= 0f && k < 1f ? Mathf.Sin(k * Mathf.PI) * 0.1f : 0f;
        }

        // ------------------------------------------------------------------ everyone: the imaginary butterfly

        /// <summary>A tiny fluttering butterfly that stays just out of reach in front of the chaser.</summary>
        void UpdateButterfly(bool show, float t)
        {
            if (!show) { if (butterfly) butterfly.SetActive(false); return; }
            if (!butterfly) BuildButterfly();
            butterfly.SetActive(true);
            Vector3 p = transform.position + transform.forward * 1.0f + transform.right * (Mathf.Sin(t * 2.3f) * 0.35f)
                      + Vector3.up * (1.85f + Mathf.Sin(t * 3.1f) * 0.18f);
            butterfly.transform.SetPositionAndRotation(p, Quaternion.LookRotation(transform.forward) * Quaternion.Euler(0f, Mathf.Sin(t * 4f) * 40f, 0f));
            float flap = 15f + Mathf.Abs(Mathf.Sin(t * 26f)) * 65f;
            wingL.localRotation = Quaternion.Euler(0f, 0f, flap);
            wingR.localRotation = Quaternion.Euler(0f, 0f, -flap);
        }

        void BuildButterfly()
        {
            wingMat ??= MakeMat(new Color(1f, 0.78f, 0.12f), 0.3f);
            wingMat2 ??= MakeMat(new Color(0.2f, 0.12f, 0.08f), 0.3f);
            butterfly = new GameObject("Butterfly (runtime)");
            butterfly.transform.localScale = Vector3.one * 2.4f;   // big enough to read from across the square
            Wing(out wingL, -1f);
            Wing(out wingR, 1f);
            Box(butterfly.transform, wingMat2, Vector3.zero, new Vector3(0.018f, 0.018f, 0.07f));
        }

        void Wing(out Transform pivot, float side)
        {
            pivot = new GameObject(side < 0f ? "WingL" : "WingR").transform;
            pivot.SetParent(butterfly.transform, false);
            Box(pivot, wingMat, new Vector3(side * 0.05f, 0f, 0f), new Vector3(0.09f, 0.004f, 0.08f));
        }

        static void Box(Transform parent, Material mat, Vector3 pos, Vector3 scale)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Object.Destroy(go.GetComponent<Collider>());
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localScale = scale;
            var r = go.GetComponent<MeshRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        void OnDestroy()
        {
            if (butterfly) Object.Destroy(butterfly);
        }
    }
}
