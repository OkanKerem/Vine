using System.Collections.Generic;
using Mirror;
using UnityEngine;
using UnityEngine.AI;

namespace Vineyard.NPC
{
    /// <summary>Which palette a tinted renderer draws its colour from.</summary>
    public enum VillagerRegion { Skin, Shirt, Pants, Hair, Boots, Hat, Accent, Cloth, Fixed }

    /// <summary>One material slot of one renderer that gets the region's colour.</summary>
    [System.Serializable]
    public struct VillagerTint
    {
        public Renderer renderer;
        public int slot;
        public VillagerRegion region;
    }

    /// <summary>
    /// Ambient villager wandering around the village. Every villager is the same base body (Assets/Villager.fbx);
    /// a single synced seed picks the skin tone, clothes colours, hat and extras, so all clients see the same person.
    ///
    /// Server: NavMeshAgent wanders between random NavMesh points near home, idles a few seconds in between,
    ///         turns towards a player standing close by. Position/rotation reach clients via NetworkTransformUnreliable.
    /// All:    procedural limb swing (from the observed movement, so it works on clients that have no agent)
    ///         and a head that follows the nearest player.
    /// Spawned by the host from Resources/Villager (registered in <see cref="Vineyard.Networking.GameNetworkManager"/>).
    /// Drinking at the giant bottle and what drunk villagers get up to: Villager.Drinking.cs (host) and
    /// Villager.Fx.cs (poses and effects on every client); the extra antics (tripping, spinning, butterfly, hugs) in
    /// Villager.Antics.cs, festival dancing in Villager.Festival.cs, speech in Villager.Speech.cs.
    /// </summary>
    [RequireComponent(typeof(NavMeshAgent))]
    public partial class Villager : NetworkBehaviour
    {
        public const string ResourcePath = "Villager";

        static GameObject prefab;
        public static GameObject Prefab => prefab != null ? prefab : prefab = Resources.Load<GameObject>(ResourcePath);

        /// <summary>Every live villager (host and clients). Used by tests and spawning.</summary>
        public static readonly List<Villager> All = new List<Villager>();

        [Header("Rig (filled by Tools > Vineyard > Setup Villagers)")]
        public Transform legL, legR, armL, armR, head;
        public VillagerTint[] tints;
        public GameObject[] hats;
        public GameObject beard, moustache, apron, bag, basket;
        [Tooltip("The vines' grape bunch (Assets/GrapeBunch.fbx): what a drunk villager eats off your vines. Set by Setup Village Drinking.")]
        public GameObject grapeBunch;

        [Header("Wander")]
        public float walkSpeed = 1.15f;
        public float wanderRadius = 16f;
        public Vector2 idleSeconds = new Vector2(2f, 7f);
        [Tooltip("Turn to face a player closer than this while idle (m).")]
        public float noticeDistance = 4f;
        [Tooltip("Stays where it was spawned (shopkeepers such as the fisherman): no wandering, only turns to players.")]
        public bool stationary;

        [Header("Walk animation")]
        public float strideDegrees = 32f;
        public float armSwingDegrees = 26f;
        public float stepsPerMetre = 1.35f;

        [SyncVar(hook = nameof(OnSeedChanged))]
        int seed;
        public int Seed => seed;

        NavMeshAgent agent;
        Vector3 home;
        float idleUntil;
        bool walking;
        Vector3 lastProgressPos;
        float lastProgressTime;

        // animation state (everyone)
        Vector3 lastPos;
        float speed, phase, bob;
        Quaternion legLRest, legRRest, armLRest, armRRest, headRest;
        Transform model;
        Vector3 modelRest;
        bool looked;

        /// <summary>Smoothed ground speed in m/s (works on clients too).</summary>
        public float Speed => speed;
        public Vector3 Home => home;

        void Awake()
        {
            agent = GetComponent<NavMeshAgent>();
            agent.enabled = false;   // the server turns it on; clients only animate
            if (legL) legLRest = legL.localRotation;
            if (legR) legRRest = legR.localRotation;
            if (armL) armLRest = armL.localRotation;
            if (armR) armRRest = armR.localRotation;
            if (head) headRest = head.localRotation;
            model = transform.childCount > 0 ? transform.GetChild(0) : null;
            if (model) modelRest = model.localPosition;
            InitFx();
        }

        void OnEnable() => All.Add(this);
        void OnDisable()
        {
            All.Remove(this);
            ReleaseTapSlot();
            ReleaseBarSeat();
        }

        public override void OnStartServer()
        {
            home = transform.position;
            homeRotation = transform.rotation;
            if (seed == 0) seed = Random.Range(1, int.MaxValue);
            ApplyLook();
            lastPos = transform.position;
            if (stationary) return;   // no agent: it never walks, and its spot may be off the NavMesh (inside a hut)
            agent.enabled = true;
            agent.speed = walkSpeed;
            if (!agent.isOnNavMesh && NavMesh.SamplePosition(transform.position, out var hit, 3f, NavMesh.AllAreas))
                agent.Warp(hit.position);
            idleUntil = Time.time + Random.Range(0f, idleSeconds.y);
            lastPos = transform.position;
        }

        public override void OnStartClient()
        {
            if (!isServer) agent.enabled = false;
            VillagerBubbles.Ensure();
            ApplyLook();
            lastPos = transform.position;
        }

        void OnSeedChanged(int _, int __) => ApplyLook();

        // ------------------------------------------------------------------ looks

        static readonly Color[] SkinTones =
        {
            new Color(0.96f, 0.80f, 0.66f), new Color(0.89f, 0.69f, 0.53f), new Color(0.78f, 0.56f, 0.40f),
            new Color(0.62f, 0.42f, 0.29f), new Color(0.45f, 0.30f, 0.21f),
        };
        static readonly Color[] ShirtColors =
        {
            new Color(0.47f, 0.58f, 0.33f), new Color(0.30f, 0.45f, 0.62f), new Color(0.66f, 0.28f, 0.24f),
            new Color(0.85f, 0.73f, 0.45f), new Color(0.46f, 0.32f, 0.52f), new Color(0.88f, 0.86f, 0.80f),
            new Color(0.27f, 0.50f, 0.48f), new Color(0.72f, 0.45f, 0.25f),
        };
        static readonly Color[] PantsColors =
        {
            new Color(0.32f, 0.24f, 0.17f), new Color(0.22f, 0.25f, 0.33f), new Color(0.45f, 0.40f, 0.32f),
            new Color(0.20f, 0.20f, 0.20f), new Color(0.38f, 0.30f, 0.22f),
        };
        static readonly Color[] HairColors =
        {
            new Color(0.16f, 0.10f, 0.06f), new Color(0.36f, 0.22f, 0.11f), new Color(0.62f, 0.42f, 0.20f),
            new Color(0.08f, 0.07f, 0.07f), new Color(0.72f, 0.70f, 0.66f), new Color(0.55f, 0.25f, 0.12f),
        };
        static readonly Color[] HatColors =
        {
            new Color(0.86f, 0.74f, 0.44f), new Color(0.40f, 0.30f, 0.22f), new Color(0.62f, 0.20f, 0.20f),
            new Color(0.30f, 0.38f, 0.52f), new Color(0.40f, 0.48f, 0.30f), new Color(0.90f, 0.88f, 0.82f),
        };
        static readonly Color[] AccentColors =
        {
            new Color(0.45f, 0.27f, 0.15f), new Color(0.30f, 0.20f, 0.13f), new Color(0.58f, 0.40f, 0.22f),
        };
        static readonly Color[] ClothColors =
        {
            new Color(0.92f, 0.89f, 0.80f), new Color(0.80f, 0.74f, 0.62f), new Color(0.60f, 0.66f, 0.70f),
        };
        static readonly Color[] BootColors = { new Color(0.17f, 0.11f, 0.08f), new Color(0.26f, 0.18f, 0.12f) };

        static Color[] Palette(VillagerRegion r) => r switch
        {
            VillagerRegion.Skin => SkinTones,
            VillagerRegion.Shirt => ShirtColors,
            VillagerRegion.Pants => PantsColors,
            VillagerRegion.Hair => HairColors,
            VillagerRegion.Boots => BootColors,
            VillagerRegion.Hat => HatColors,
            VillagerRegion.Accent => AccentColors,
            VillagerRegion.Cloth => ClothColors,
            _ => null,
        };

        // One material per (template, colour): villagers sharing a colour share a material, which keeps batching intact.
        static readonly Dictionary<(Material, Color), Material> matCache = new Dictionary<(Material, Color), Material>();

        static Material Tinted(Material template, Color c)
        {
            if (template == null) return null;
            if (matCache.TryGetValue((template, c), out var m) && m != null) return m;
            m = new Material(template) { name = $"{template.name}_{ColorUtility.ToHtmlStringRGB(c)}" };
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
            if (m.HasProperty("_Color")) m.SetColor("_Color", c);
            matCache[(template, c)] = m;
            return m;
        }

        /// <summary>Description of the current look, e.g. "Hat_Straw+Beard". For tests and debugging.</summary>
        public string LookName { get; private set; } = "";

        Dictionary<Renderer, Material[]> templates;

        void ApplyLook()
        {
            if (seed == 0) return;
            var rng = new System.Random(seed);
            if (templates == null)
            {
                templates = new Dictionary<Renderer, Material[]>();
                if (tints != null)
                    foreach (var t in tints)
                        if (t.renderer && !templates.ContainsKey(t.renderer)) templates[t.renderer] = t.renderer.sharedMaterials;
            }

            // Pick one colour per region first, so e.g. both arms and the body share the shirt colour.
            var pick = new Dictionary<VillagerRegion, Color>();
            foreach (VillagerRegion r in System.Enum.GetValues(typeof(VillagerRegion)))
            {
                var p = Palette(r);
                if (p != null) pick[r] = p[rng.Next(p.Length)];
            }
            // Hats/scarves never vanish into the shirt.
            if (pick[VillagerRegion.Hat] == pick[VillagerRegion.Shirt]) pick[VillagerRegion.Hat] = HatColors[0];
            // Apron and collar must stand out from a light shirt.
            if (Mathf.Abs(pick[VillagerRegion.Cloth].grayscale - pick[VillagerRegion.Shirt].grayscale) < 0.15f)
                pick[VillagerRegion.Cloth] = ClothColors[2];

            var mats = new Dictionary<Renderer, Material[]>();
            if (tints != null)
                foreach (var t in tints)
                {
                    if (!t.renderer || !templates.TryGetValue(t.renderer, out var src) || t.slot < 0 || t.slot >= src.Length) continue;
                    if (!pick.TryGetValue(t.region, out var c)) continue;
                    if (!mats.TryGetValue(t.renderer, out var arr)) mats[t.renderer] = arr = (Material[])src.Clone();
                    arr[t.slot] = Tinted(src[t.slot], c);
                }
            foreach (var kv in mats) kv.Key.sharedMaterials = kv.Value;

            var parts = new List<string>();
            // ~65% wear something on the head.
            int hat = rng.NextDouble() < 0.65 && hats != null && hats.Length > 0 ? rng.Next(hats.Length) : -1;
            if (hats != null)
                for (int i = 0; i < hats.Length; i++)
                    if (hats[i]) hats[i].SetActive(i == hat);
            if (hat >= 0 && hats[hat]) parts.Add(hats[hat].name);

            double facial = rng.NextDouble();
            Set(beard, facial < 0.22, "Beard", parts);
            Set(moustache, facial >= 0.22 && facial < 0.38, "Moustache", parts);
            double torso = rng.NextDouble();
            Set(apron, torso < 0.25, "Apron", parts);
            Set(bag, torso >= 0.25 && torso < 0.45, "Bag", parts);
            Set(basket, rng.NextDouble() < 0.2, "Basket", parts);

            // A little height variety (93–106%).
            float s = 0.93f + (float)rng.NextDouble() * 0.13f;
            if (model) model.localScale = Vector3.one * s;

            LookName = parts.Count > 0 ? string.Join("+", parts) : "Plain";
            looked = true;
        }

        static void Set(GameObject go, bool on, string label, List<string> parts)
        {
            if (!go) return;
            go.SetActive(on);
            if (on) parts.Add(label);
        }

        // ------------------------------------------------------------------ wandering (server)

        Quaternion homeRotation = Quaternion.identity;

        [ServerCallback]
        void Update()
        {
            if (stationary)
            {
                // Faces a nearby player, otherwise turns back to its post.
                var p = NearestPlayer(noticeDistance + 2f);
                Quaternion want = homeRotation;
                if (p != null)
                {
                    Vector3 d = p.position - transform.position; d.y = 0f;
                    if (d.sqrMagnitude > 0.01f) want = Quaternion.LookRotation(d);
                }
                transform.rotation = Quaternion.RotateTowards(transform.rotation, want, 120f * Time.deltaTime);
                return;
            }
            // Drinking at the tap, swimming, dancing...: the activity drives the villager (Villager.Drinking.cs).
            if (ServerDrinkTick()) return;
            if (!agent.enabled || !agent.isOnNavMesh) return;
            float now = Time.time;

            if (walking)
            {
                bool arrived = !agent.pathPending && agent.remainingDistance <= agent.stoppingDistance + 0.15f;
                if ((transform.position - lastProgressPos).sqrMagnitude > 0.25f)
                {
                    lastProgressPos = transform.position;
                    lastProgressTime = now;
                }
                bool stuck = now - lastProgressTime > 4f;
                if (arrived || stuck || agent.pathStatus == NavMeshPathStatus.PathInvalid)
                {
                    walking = false;
                    agent.ResetPath();
                    idleUntil = now + Random.Range(idleSeconds.x, idleSeconds.y);
                }
                return;
            }

            // Idle: face a nearby player (villagers like to watch you work).
            var player = NearestPlayer(noticeDistance);
            if (player != null)
            {
                Vector3 d = player.position - transform.position; d.y = 0f;
                if (d.sqrMagnitude > 0.01f)
                    transform.rotation = Quaternion.RotateTowards(transform.rotation, Quaternion.LookRotation(d), 120f * Time.deltaTime);
                // Someone is talking to us: stay a little longer.
                idleUntil = Mathf.Max(idleUntil, now + 0.5f);
            }

            // Thirsty (mostly in the evening) or drunk enough to get up to something.
            if (now >= idleUntil && ServerTryStartActivity()) return;
            if (now >= idleUntil && TryPickDestination(out var target))
            {
                agent.SetDestination(target);
                walking = true;
                lastProgressPos = transform.position;
                lastProgressTime = now;
            }
            else if (now >= idleUntil) idleUntil = now + 1f;
        }

        NavMeshPath path;

        bool TryPickDestination(out Vector3 target)
        {
            path ??= new NavMeshPath();
            for (int attempt = 0; attempt < 8; attempt++)
            {
                Vector2 r = Random.insideUnitCircle * wanderRadius;
                Vector3 p = home + new Vector3(r.x, 0f, r.y);
                if (!NavMesh.SamplePosition(p, out var hit, 2.5f, NavMesh.AllAreas)) continue;
                if ((hit.position - transform.position).sqrMagnitude < 9f) continue;   // at least 3 m away
                if (!agent.CalculatePath(hit.position, path) || path.status != NavMeshPathStatus.PathComplete) continue;
                target = hit.position;
                return true;
            }
            target = default;
            return false;
        }

        // Player list refreshed at most twice a second (shared by all villagers).
        static Player.NetworkPlayer[] players = new Player.NetworkPlayer[0];
        static float playersAt = -1f;

        Transform NearestPlayer(float maxDist)
        {
            if (Time.unscaledTime - playersAt > 0.5f || playersAt < 0f)
            {
                players = FindObjectsByType<Player.NetworkPlayer>(FindObjectsSortMode.None);
                playersAt = Time.unscaledTime;
            }
            Transform best = null;
            float bestSq = maxDist * maxDist;
            Vector3 me = transform.position;
            foreach (var p in players)
            {
                if (p == null) continue;
                float sq = (p.transform.position - me).sqrMagnitude;
                if (sq < bestSq) { bestSq = sq; best = p.transform; }
            }
            return best;
        }

        // ------------------------------------------------------------------ animation (everyone)

        void LateUpdate()
        {
            if (!looked) ApplyLook();
            float dt = Mathf.Max(Time.deltaTime, 1e-4f);
            Vector3 delta = transform.position - lastPos; delta.y = 0f;
            lastPos = transform.position;
            float instSpeed = Mathf.Min(delta.magnitude / dt, 4f);
            speed = Mathf.Lerp(speed, instSpeed, 1f - Mathf.Exp(-10f * dt));

            // Up to 1.4 when running (drunk villagers sprint around).
            float k = Mathf.Clamp(speed / Mathf.Max(walkSpeed, 0.1f), 0f, 1.4f);
            phase += speed * stepsPerMetre * Mathf.PI * dt;
            if (k < 0.05f) phase = Mathf.MoveTowards(phase % Mathf.PI, 0f, dt * 3f);   // settle into a standing pose
            float swing = Mathf.Sin(phase);

            if (legL) legL.localRotation = legLRest * Quaternion.Euler(swing * strideDegrees * k, 0f, 0f);
            if (legR) legR.localRotation = legRRest * Quaternion.Euler(-swing * strideDegrees * k, 0f, 0f);
            if (armL) armL.localRotation = armLRest * Quaternion.Euler(-swing * armSwingDegrees * k, 0f, 0f);
            if (armR) armR.localRotation = armRRest * Quaternion.Euler(swing * armSwingDegrees * k, 0f, 0f);

            // Small bob on each step.
            bob = Mathf.Abs(Mathf.Sin(phase)) * 0.035f * k;
            if (model) model.localPosition = modelRest + Vector3.up * bob;

            // Head follows the nearest player (cosmetic, local on every client).
            if (head)
            {
                var p = NearestPlayer(noticeDistance + 2f);
                Quaternion target = headRest;
                if (p != null)
                {
                    Vector3 local = transform.InverseTransformDirection((p.position + Vector3.up * 1.6f) - head.position);
                    float yaw = Mathf.Clamp(Mathf.Atan2(local.x, local.z) * Mathf.Rad2Deg, -60f, 60f);
                    float pitch = Mathf.Clamp(-Mathf.Atan2(local.y, new Vector2(local.x, local.z).magnitude) * Mathf.Rad2Deg, -20f, 20f);
                    target = Quaternion.Euler(pitch, yaw, 0f) * headRest;
                }
                head.localRotation = Quaternion.Slerp(head.localRotation, target, 1f - Mathf.Exp(-6f * dt));
            }

            AnimateActivity(dt);
        }

        // ------------------------------------------------------------------ spawning (server)

        /// <summary>Host: spawn one villager that stays at <paramref name="position"/> (a shopkeeper).</summary>
        [Server]
        public static Villager ServerSpawnStationary(Vector3 position, Quaternion rotation)
        {
            if (Prefab == null) { Debug.LogError($"[NPC] Resources/{ResourcePath} prefab missing — run Tools > Vineyard > Setup Villagers."); return null; }
            var go = Instantiate(Prefab, position, rotation);
            var v = go.GetComponent<Villager>();
            v.stationary = true;
            NetworkServer.Spawn(go);
            return v;
        }

        /// <summary>Host: spawn <paramref name="count"/> villagers on NavMesh points around <paramref name="centre"/>.</summary>
        [Server]
        public static int ServerSpawnAround(Vector3 centre, float radius, int count)
        {
            if (count <= 0) return 0;
            if (Prefab == null) { Debug.LogError($"[NPC] Resources/{ResourcePath} prefab missing — run Tools > Vineyard > Setup Villagers."); return 0; }
            if (!NavMesh.SamplePosition(centre, out var c, 20f, NavMesh.AllAreas))
            {
                Debug.LogWarning("[NPC] No NavMesh near the village centre; villagers not spawned.");
                return 0;
            }
            var path = new NavMeshPath();
            int spawned = 0;
            for (int attempt = 0; attempt < count * 20 && spawned < count; attempt++)
            {
                Vector2 r = Random.insideUnitCircle * radius;
                if (!NavMesh.SamplePosition(c.position + new Vector3(r.x, 0f, r.y), out var hit, 2f, NavMesh.AllAreas)) continue;
                // Same walkable island as the square, and not on top of another villager.
                if (!NavMesh.CalculatePath(c.position, hit.position, NavMesh.AllAreas, path) || path.status != NavMeshPathStatus.PathComplete) continue;
                bool crowded = false;
                foreach (var v in All) if (v && (v.transform.position - hit.position).sqrMagnitude < 4f) { crowded = true; break; }
                if (crowded) continue;
                var go = Instantiate(Prefab, hit.position, Quaternion.Euler(0f, Random.Range(0f, 360f), 0f));
                NetworkServer.Spawn(go);
                spawned++;
            }
            return spawned;
        }
    }
}
