using UnityEngine;
using UnityEngine.AI;
using Mirror;

namespace Vineyard.NPC
{
    /// <summary>
    /// Drunk antics (part of <see cref="Villager"/>): the silly half of being drunk.
    ///
    /// Host: drunk walking zigzags and lurches (stop, burst, sideways stagger) instead of just being slower.
    ///       Now and then a drunk villager trips mid-walk and lands on his face, spins like a helicopter until he
    ///       falls over, chases an imaginary butterfly, or walks up to someone (a player first) and hugs them.
    ///       About one glass in five (<see cref="PeeChance"/>) leaves him needing to pee: a few seconds later he
    ///       hurries to the nearest wall, whatever else he was doing.
    /// All:  every pose is built from the synced mood / mood time / moodThere / drunk level, so clients only animate.
    /// </summary>
    public partial class Villager
    {
        /// <summary>Host: share of finished glasses after which the villager has to pee. Tests set 0 or 1.</summary>
        public static float PeeChance = 0.2f;

        const float StumbleSeconds = 3.4f, SpinSeconds = 4.5f, ButterflySeconds = 7f, HugSeconds = 5f, HugGiveUp = 16f;
        /// <summary>Seconds on the face after a trip (getting up takes the rest of <see cref="StumbleSeconds"/>).</summary>
        const float PlantUntil = 2.5f;

        // host
        bool mustPee, saidOops;
        float peeAt, lurchUntil, nextLurchAt, lurchSide, repathAt, hugEnd;
        bool lurchFreeze;
        Vector3 stumbleDir;
        Transform hugTarget;
        Villager hugVillager;

        // everyone (pose)
        float plant, spinYaw, spinVel;
        GameObject butterfly;
        Transform wingL, wingR;
        static Material wingMat, wingMat2;

        static void AnticsResetStatics() => PeeChance = 0.2f;

        /// <summary>Host: this villager will hurry off to pee soon (rolled per finished glass).</summary>
        public bool ServerMustPee => mustPee;

        /// <summary>Host: apply one finished glass right now, like the end of <see cref="VillagerMood.Drinking"/> (tests).</summary>
        [Server]
        public void ServerDrinkUp() => FinishGlass();

        void FinishGlass()
        {
            drunkTrue = Mathf.Clamp01(drunkTrue + DrunkPerGlass * Random.Range(0.85f, 1.15f));
            drunk = Quantize(drunkTrue);
            nextAnticAt = Time.time + Random.Range(2f, 5f);
            if (!mustPee && Random.value < PeeChance)
            {
                mustPee = true;
                peeAt = Time.time + Random.Range(5f, 12f);
            }
        }

        // ------------------------------------------------------------------ host: walking and picking antics

        /// <summary>Host: speed factor for the drunk walk; also pushes the agent sideways (zigzag, lurches).</summary>
        float DrunkGait()
        {
            if (drunkTrue <= 0.2f || !agent.hasPath || agent.isStopped) return 1f;
            float now = Time.time, dt = Time.deltaTime;
            // Wide zigzag.
            agent.Move(transform.right * Mathf.Sin(now * 2.1f + seed % 17) * drunkTrue * 1.8f * dt);
            if (drunkTrue < 0.3f) return 1f;
            // Every couple of seconds: freeze (wobbles on the spot) or lurch off sideways.
            if (now >= nextLurchAt)
            {
                lurchUntil = now + Random.Range(0.35f, 0.75f);
                nextLurchAt = lurchUntil + Random.Range(1.2f, 3f) * (1.4f - drunkTrue);
                lurchFreeze = Random.value < 0.45f;
                lurchSide = Random.value < 0.5f ? -1f : 1f;
            }
            if (now >= lurchUntil) return 1f;
            if (lurchFreeze) return 0.08f;
            agent.Move(transform.right * lurchSide * 1.6f * drunkTrue * dt);
            return 1.8f;
        }

        /// <summary>Host, while wandering: true if an antic took over the agent.</summary>
        bool WanderAntics(float now)
        {
            if (mustPee && now >= peeAt)
            {
                StartPee();
                RpcSay(VillagerLine.MustPee, (byte)Random.Range(0, 8));
                return true;
            }
            if (drunkTrue < 0.2f || now < nextAnticAt) return false;
            if (walking)
            {
                // Trips over nothing now and then.
                if (drunkTrue > 0.3f && Random.value < (0.1f + 0.3f * drunkTrue) * Time.deltaTime)
                {
                    StartStumble();
                    return true;
                }
                return false;
            }
            return TryAntic();
        }

        bool TryAntic()
        {
            nextAnticAt = Time.time + Random.Range(3.5f, 7f);
            if (Random.value > 0.35f + drunkTrue * 0.6f) return false;
            if (drunkTrue >= 0.75f && Random.value < 0.25f) { SetMood(VillagerMood.PassedOut); return true; }
            float r = Random.value;
            if (r < 0.2f) SetMood(VillagerMood.Singing);
            else if (r < 0.42f) StartSpin();
            else if (r < 0.62f) StartButterfly();
            else if (r < 0.85f && StartHug()) { }
            else { RpcSay(VillagerLine.Hic, (byte)Random.Range(0, 8)); return false; }
            return true;
        }

        // ------------------------------------------------------------------ host: the antics

        void StartStumble()
        {
            SetMood(VillagerMood.Stumble);
            stumbleDir = transform.forward;
            saidOops = false;
            nextAnticAt = Time.time + StumbleSeconds + Random.Range(3f, 6f);
        }

        void StumbleUpdate()
        {
            float age = (float)(NetworkTime.time - moodSince);
            if (age < 0.35f) agent.Move(stumbleDir * 2.4f * Time.deltaTime);   // the lurch forward before the fall
            if (!saidOops && age >= PlantUntil)
            {
                saidOops = true;
                RpcSay(VillagerLine.Oops, (byte)Random.Range(0, 8));
            }
            if (age >= StumbleSeconds) SetMood(VillagerMood.Wander);
        }

        void StartSpin() => SetMood(VillagerMood.Spinning);

        void SpinUpdate()
        {
            if (NetworkTime.time - moodSince < SpinSeconds) return;
            // Dizzy: more often than not straight onto his face.
            if (Random.value < 0.55f) StartStumble();
            else SetMood(VillagerMood.Wander);
            RpcSay(VillagerLine.Dizzy, (byte)Random.Range(0, 8));
        }

        void StartButterfly()
        {
            SetMood(VillagerMood.Butterfly);
            repathAt = 0f;
            RpcSay(VillagerLine.ButterflyChase, (byte)Random.Range(0, 8));
        }

        void ButterflyUpdate(float now)
        {
            if (NetworkTime.time - moodSince >= ButterflySeconds)
            {
                SetMood(VillagerMood.Wander);
                RpcSay(VillagerLine.Hic, (byte)Random.Range(0, 8));
                return;
            }
            agent.speed = walkSpeed * 2.1f;
            if (now < repathAt) return;
            repathAt = now + Random.Range(0.6f, 1.2f);
            // Darts off somewhere close by, a new way each time.
            Vector3 dir = Quaternion.Euler(0f, Random.Range(-120f, 120f), 0f) * transform.forward;
            if (NavMesh.SamplePosition(transform.position + dir * Random.Range(2.5f, 4.5f), out var hit, 1.5f, NavMesh.AllAreas))
                agent.SetDestination(hit.position);
        }

        /// <summary>Picks someone to hug: a player close by first, else the nearest free villager.</summary>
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
                    if (v == null || v == this || v.stationary || v.Mood != VillagerMood.Wander) continue;
                    float sq = (v.transform.position - transform.position).sqrMagnitude;
                    if (sq < best) { best = sq; tv = v; }
                }
                if (tv != null) target = tv.transform;
                else target = player;
            }
            if (target == null) return false;
            SetMood(VillagerMood.Hugging);
            hugTarget = target;
            hugVillager = tv;
            repathAt = 0f;
            RpcSay(VillagerLine.Hug, (byte)Random.Range(0, 8));
            return true;
        }

        void HugUpdate(float now)
        {
            bool targetBusy = hugVillager != null && hugVillager.Mood != VillagerMood.Wander;
            if (hugTarget == null || targetBusy || NetworkTime.time - moodSince > HugGiveUp)
            {
                SetMood(VillagerMood.Wander);
                return;
            }
            Vector3 to = Flat(hugTarget.position - transform.position);
            float d = to.magnitude;
            if (!moodThere)
            {
                agent.speed *= 1.3f;   // eager
                if (d < 1.0f)
                {
                    agent.ResetPath();
                    moodThere = true;
                    hugEnd = now + HugSeconds;
                    if (hugVillager != null) hugVillager.RpcSay(VillagerLine.Hugged, (byte)Random.Range(0, 8));
                }
                else if (now >= repathAt)
                {
                    repathAt = now + 0.4f;
                    Vector3 spot = hugTarget.position - (d > 0.01f ? to / d : transform.forward) * 0.75f;
                    if (NavMesh.SamplePosition(spot, out var hit, 1.5f, NavMesh.AllAreas)) agent.SetDestination(hit.position);
                }
                return;
            }
            Face(to);
            if (hugVillager != null) hugVillager.HeldInHug(transform.position);
            if (d > 1.9f) { moodThere = false; repathAt = 0f; }   // they walked off: after them
            else if (now >= hugEnd)
            {
                SetMood(VillagerMood.Wander);
                RpcSay(VillagerLine.Hic, (byte)Random.Range(0, 8));
            }
        }

        /// <summary>Host: a hugged (wandering) villager stands still and turns to the hugger.</summary>
        void HeldInHug(Vector3 from)
        {
            walking = false;
            if (agent.enabled && agent.isOnNavMesh && agent.hasPath) agent.ResetPath();
            idleUntil = Mathf.Max(idleUntil, Time.time + 1.5f);
            Face(from - transform.position);
        }

        // ------------------------------------------------------------------ everyone: poses

        static float PlantTarget(VillagerMood m, float age) =>
            m == VillagerMood.Stumble && age >= 0.12f && age < PlantUntil ? 1f : 0f;

        /// <summary>Model yaw for the helicopter spin: winds up, whirls, slows down; turns back afterwards.</summary>
        float SpinYaw(VillagerMood m, float age, float dt)
        {
            if (m != VillagerMood.Spinning)
            {
                spinVel = 0f;
                return Mathf.MoveTowardsAngle(spinYaw, 0f, 540f * dt);
            }
            float want = 950f * Mathf.Clamp01(age / 0.6f) * Mathf.Clamp01((SpinSeconds - age) / 0.9f);
            spinVel = Mathf.Lerp(spinVel, want, 1f - Mathf.Exp(-6f * dt));
            return Mathf.Repeat(spinYaw + spinVel * dt, 360f);
        }

        /// <summary>A little jump on every "hic".</summary>
        void Hiccup()
        {
            if (Line != VillagerLine.Hic) return;
            float k = (Time.time - LineTime) / 0.3f;
            if (k >= 0f && k < 1f) model.localPosition += Vector3.up * (Mathf.Sin(k * Mathf.PI) * 0.1f);
        }

        /// <summary>Drunk on his feet: arms held out for balance, wobbling.</summary>
        void BalanceArms(float t)
        {
            if (drunk < 0.35f || LyingDown) return;
            float a = 12f + 30f * drunk + Mathf.Sin(t * 2.3f) * 12f;
            if (armR) armR.localRotation *= Quaternion.Euler(0f, 0f, a);
            if (armL) armL.localRotation *= Quaternion.Euler(0f, 0f, -a);
        }

        void Arms(float xR, float zR, float xL, float zL)
        {
            if (armR) armR.localRotation = armRRest * Quaternion.Euler(xR * armForwardSign, 0f, zR);
            if (armL) armL.localRotation = armLRest * Quaternion.Euler(xL * armForwardSign, 0f, zL);
        }

        /// <summary>Arms, legs and head for the antics; false when the mood has no pose of its own.</summary>
        bool AnticPose(VillagerMood m, float t, float age)
        {
            switch (m)
            {
                case VillagerMood.Stumble:
                    if (age < 0.3f)
                    {
                        // Windmilling while tripping.
                        float w = Mathf.Sin(t * 30f) * 50f;
                        Arms(120f + w, 0f, 120f - w, 0f);
                    }
                    else Arms(170f * plant, 15f, 170f * plant, -15f);   // flat out, arms over the head
                    float kick = Mathf.Sin(t * 8f) * 22f * plant;    // swims on the ground
                    if (legL) legL.localRotation = legLRest * Quaternion.Euler(kick, 0f, 0f);
                    if (legR) legR.localRotation = legRRest * Quaternion.Euler(-kick, 0f, 0f);
                    if (head) head.localRotation = headRest * Quaternion.Euler(-25f * plant, 0f, 0f);
                    return true;

                case VillagerMood.Spinning:
                    Arms(0f, 88f, 0f, -88f);   // helicopter
                    if (head) head.localRotation = headRest * Quaternion.Euler(-25f, 0f, Mathf.Sin(t * 3f) * 15f);
                    return true;

                case VillagerMood.Butterfly:
                    float g = Mathf.Sin(t * 13f) * 40f;   // grabbing at the air
                    Arms(150f + g, 0f, 150f - g, 0f);
                    if (head) head.localRotation = headRest * Quaternion.Euler(-28f, Mathf.Sin(t * 2.3f) * 30f, 0f);
                    return true;

                case VillagerMood.Hugging:
                    if (!moodThere)
                    {
                        Arms(90f + Mathf.Sin(t * 5f) * 8f, 0f, 90f - Mathf.Sin(t * 5f) * 8f, 0f);   // arms out, here I come
                        return true;
                    }
                    Arms(80f, -38f, 80f, 38f);   // wrapped round
                    model.localRotation = Quaternion.Euler(9f, 0f, Mathf.Sin(t * 2.2f) * 8f) * model.localRotation;   // rocking
                    if (head) head.localRotation = headRest * Quaternion.Euler(10f, 0f, 22f);
                    return true;

                case VillagerMood.Peeing:
                    if (!moodThere) return false;
                    Arms(30f, -22f, 30f, 22f);   // hands at the belt
                    // Nervous looks over both shoulders.
                    if (head) head.localRotation = headRest * Quaternion.Euler(0f, Mathf.Sin(t * 1.4f) * 65f, 0f);
                    return true;
            }
            return false;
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
