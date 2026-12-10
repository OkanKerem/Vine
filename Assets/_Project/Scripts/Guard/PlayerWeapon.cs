using System.Collections.Generic;
using Mirror;
using UnityEngine;
using UnityEngine.InputSystem;
using Vineyard.NPC;
using Vineyard.Player;
using Vineyard.Winery;

namespace Vineyard.Guard
{
    /// <summary>
    /// The guard weapon in the player's hands (single slot, like the hammer and the rod): a wooden club or a slingshot,
    /// taken from the <see cref="WeaponRack"/> by the vineyard and put down with [Q] (<see cref="WorldWeapon"/>).
    ///
    /// Club:      left click swings. The host hits the nearest villager within reach in front of the player.
    /// Slingshot: hold the left button to pull the band (stronger the longer, up to <see cref="WeaponTable.slingPullSeconds"/>),
    ///            let go to shoot a stone. The host flies the stone (<see cref="SlingStone.Step"/>); clients fly a copy.
    /// A villager that is hit runs off (<see cref="Villager.ServerHitBy"/>); one caught stealing grapes leaves them.
    ///
    /// Attacks only happen when the crosshair is not on something clickable, so a weapon never gets in the way of
    /// picking things up. Models are built at runtime: one under the camera for the owner, one in the hand for others.
    /// </summary>
    public class PlayerWeapon : NetworkBehaviour
    {
        [Tooltip("Minimum time between two drop requests from one player (host side, s).")]
        public float serverMinInterval = 0.3f;

        [SyncVar] byte held;
        public WeaponKind Held => (WeaponKind)held;
        public bool HasWeapon => held != 0;

        /// <summary>Owner: how far the slingshot band is pulled (0..1).</summary>
        public float Pull { get; private set; }

        NetworkPlayer player;
        PlayerInteractor interactor;
        double lastRequest, lastAttack;
        float nextLocalAttack;
        bool pulling;

        // models
        WeaponKind builtKind;
        Transform viewPivot, worldPivot;
        GameObject viewModel, worldModel;
        SkinnedMeshRenderer[] bands = new SkinnedMeshRenderer[0];
        int[] bandShapes = new int[0];
        Transform viewStone;
        Transform stoneRest, stonePulled;
        float swingAt = -9f, shotAt = -9f, worldSwingAt = -9f;

        // host: stones in the air
        struct Stone { public Vector3 pos, vel; public float age; }
        readonly List<Stone> stones = new List<Stone>();

        static WeaponTable Table => WeaponTable.Instance;

        void Awake()
        {
            player = GetComponent<NetworkPlayer>();
            interactor = GetComponent<PlayerInteractor>();
        }

        // ------------------------------------------------------------------ host: hand slot

        [Server] public void ServerGive(WeaponKind k) => held = (byte)k;

        [Server]
        public bool ServerTake(out WeaponKind k)
        {
            k = Held;
            if (held == 0) return false;
            held = 0;
            return true;
        }

        /// <summary>Q while holding a weapon: put it on the ground in front of the player.</summary>
        public void RequestDrop()
        {
            if (HasWeapon) CmdDrop();
        }

        [Command]
        void CmdDrop()
        {
            if (NetworkTime.time - lastRequest < serverMinInterval) return;
            lastRequest = NetworkTime.time;
            if (held == 0 || WorldWeapon.Prefab == null) return;
            var k = Held;
            Vector3 spot = WorldBucket.FindGroundSpot(transform.position, transform.forward, 0.9f);
            held = 0;
            WorldWeapon.ServerSpawn(spot, transform.eulerAngles.y + 90f, k);
        }

        // ------------------------------------------------------------------ owner: input

        Vector3 Eye => player != null && player.cameraRoot != null ? player.cameraRoot.position : transform.position + Vector3.up * 1.6f;

        Vector3 AimDir
        {
            get
            {
                var cam = player != null ? player.playerCamera : null;
                return cam != null ? cam.transform.forward : transform.forward;
            }
        }

        bool CanAttack
        {
            get
            {
                if (!HasWeapon || Cursor.lockState != CursorLockMode.Locked || Vineyard.UI.UiFocus.Frozen || Vineyard.UI.UiFocus.Modal) return false;
                // Something clickable under the crosshair (a pickup, the rack...) takes the click.
                return interactor == null || interactor.Current == null;
            }
        }

        void HandleInput()
        {
            var mouse = Mouse.current;
            var t = Table;
            if (mouse == null || t == null) { pulling = false; Pull = 0f; return; }
            bool can = CanAttack;
            if (Held == WeaponKind.Club)
            {
                pulling = false; Pull = 0f;
                if (can && mouse.leftButton.wasPressedThisFrame && Time.time >= nextLocalAttack)
                {
                    nextLocalAttack = Time.time + t.clubCooldown;
                    swingAt = Time.time;
                    CmdSwing(AimDir);
                }
                return;
            }
            if (Held != WeaponKind.Slingshot) { pulling = false; Pull = 0f; return; }

            if (!pulling && can && mouse.leftButton.wasPressedThisFrame && Time.time >= nextLocalAttack) pulling = true;
            if (pulling)
            {
                if (!can && !mouse.leftButton.isPressed) { pulling = false; Pull = 0f; return; }
                Pull = Mathf.Min(1f, Pull + Time.deltaTime / Mathf.Max(0.05f, t.slingPullSeconds));
                if (!mouse.leftButton.isPressed)
                {
                    pulling = false;
                    if (Pull >= 0.15f)
                    {
                        Vector3 dir = AimDir;
                        nextLocalAttack = Time.time + t.slingCooldown;
                        shotAt = Time.time;
                        // The owner sees his stone at once; the host flies the real one.
                        SlingStone.Launch(Eye + dir * 0.45f, dir * StoneSpeed(Pull));
                        CmdShoot(dir, Pull);
                    }
                    Pull = 0f;
                }
            }
        }

        static float StoneSpeed(float pull)
        {
            var t = Table;
            return t != null ? Mathf.Lerp(t.stoneMinSpeed, t.stoneMaxSpeed, pull) : 20f;
        }

        // ------------------------------------------------------------------ host: attacks

        static bool ValidDir(ref Vector3 d)
        {
            if (float.IsNaN(d.x) || float.IsNaN(d.y) || float.IsNaN(d.z) || d.sqrMagnitude < 1e-4f) return false;
            d.Normalize();
            return true;
        }

        [Command]
        void CmdSwing(Vector3 dir)
        {
            var t = Table;
            if (Held != WeaponKind.Club || t == null || !ValidDir(ref dir)) return;
            if (NetworkTime.time - lastAttack < t.clubCooldown * 0.8f) return;
            lastAttack = NetworkTime.time;
            RpcSwing();

            Vector3 eye = Eye;
            Vector3 flat = new Vector3(dir.x, 0f, dir.z);
            if (flat.sqrMagnitude < 1e-4f) flat = transform.forward;
            flat.Normalize();
            Villager best = null;
            float bestD = float.MaxValue;
            foreach (var v in Villager.All)
            {
                if (v == null || !v.isActiveAndEnabled) continue;
                Vector3 to = v.transform.position - eye;
                if (Mathf.Abs(to.y + 0.8f) > 1.8f) continue;          // way above / below
                to.y = 0f;
                float d = to.magnitude;
                if (d > t.clubReach + t.villagerRadius) continue;
                if (d > 0.35f && Vector3.Angle(flat, to) > t.clubAngle) continue;
                if (d < bestD) { bestD = d; best = v; }
            }
            if (best != null) Hit(best, WeaponKind.Club);
        }

        [Command]
        void CmdShoot(Vector3 dir, float pull)
        {
            var t = Table;
            if (Held != WeaponKind.Slingshot || t == null || !ValidDir(ref dir)) return;
            if (NetworkTime.time - lastAttack < t.slingCooldown * 0.8f) return;
            lastAttack = NetworkTime.time;
            pull = Mathf.Clamp(pull, 0.15f, 1f);
            Vector3 origin = Eye + dir * 0.45f;
            Vector3 vel = dir * StoneSpeed(pull);
            stones.Add(new Stone { pos = origin, vel = vel });
            RpcShot(origin, vel);
        }

        [Server]
        void FlyStones(float dt)
        {
            var t = Table;
            float radius = t != null ? t.villagerRadius : 0.42f;
            for (int i = stones.Count - 1; i >= 0; i--)
            {
                var s = stones[i];
                s.age += dt;
                bool done = s.age > SlingStone.MaxLife;
                int steps = Mathf.Max(1, Mathf.CeilToInt(dt / 0.02f));
                float h = dt / steps;
                for (int k = 0; k < steps && !done; k++)
                {
                    if (!SlingStone.Step(ref s.pos, ref s.vel, h, radius, out var v, out _)) continue;
                    done = true;
                    if (v != null) Hit(v, WeaponKind.Slingshot);
                }
                if (done) stones.RemoveAt(i);
                else stones[i] = s;
            }
        }

        [Server]
        void Hit(Villager v, WeaponKind k)
        {
            var result = v.ServerHitBy(transform.position, k);
            string text = result switch
            {
                VillagerHit.Thief => "Thief caught!",
                VillagerHit.Drunk => "Shoo!",
                VillagerHit.Innocent => "He did nothing!",
                _ => k == WeaponKind.Club ? "Bonk!" : "Thwack!",
            };
            TargetHit(v.transform.position + Vector3.up * 2.1f, text);
        }

        [TargetRpc]
        void TargetHit(Vector3 at, string text)
        {
            if (interactor != null) interactor.ShowFloatingText(at, text);
        }

        [ClientRpc(includeOwner = false)]
        void RpcSwing() => worldSwingAt = Time.time;

        [ClientRpc(includeOwner = false)]
        void RpcShot(Vector3 origin, Vector3 vel)
        {
            worldSwingAt = Time.time;
            SlingStone.Launch(origin, vel);
        }

        // ------------------------------------------------------------------ per frame

        void Update()
        {
            if (isServer && stones.Count > 0) FlyStones(Time.deltaTime);
            if (isLocalPlayer) HandleInput();
            else { pulling = false; Pull = 0f; }

            var k = Held;
            if (k != builtKind) Build(k);
            if (k == WeaponKind.None) return;
            AnimateView();
            AnimateWorld();
        }

        void Build(WeaponKind k)
        {
            if (viewPivot) Destroy(viewPivot.gameObject);
            if (worldPivot) Destroy(worldPivot.gameObject);
            viewPivot = worldPivot = null;
            viewModel = worldModel = null;
            viewStone = stoneRest = stonePulled = null;
            bands = new SkinnedMeshRenderer[0];
            bandShapes = new int[0];
            builtKind = k;
            var t = Table;
            if (k == WeaponKind.None || t == null) return;

            bool club = k == WeaponKind.Club;
            float len = club ? t.clubLength : t.slingLength;

            // In the hand others see.
            worldPivot = new GameObject($"{k}_World (runtime)").transform;
            worldPivot.SetParent(transform, false);
            worldPivot.localPosition = club ? new Vector3(0.42f, 0.95f, 0.28f) : new Vector3(0.22f, 1.3f, 0.5f);
            worldModel = t.Attach(k, worldPivot, Vector3.up, Vector3.forward, len * (club ? 1f : 1.3f),
                                  isLocalPlayer ? UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly : UnityEngine.Rendering.ShadowCastingMode.On);

            // First person, under the camera.
            if (isLocalPlayer && player != null && player.playerCamera != null)
            {
                viewPivot = new GameObject($"{k}_View (runtime)").transform;
                viewPivot.SetParent(player.playerCamera.transform, false);
                viewModel = t.Attach(k, viewPivot, Vector3.up, Vector3.forward, len, UnityEngine.Rendering.ShadowCastingMode.Off);
                if (!club) FindBand(viewModel);
            }
        }

        /// <summary>The slingshot's band (a "Pull" blend shape) and the stone markers, if the model has them.</summary>
        void FindBand(GameObject model)
        {
            var list = new List<SkinnedMeshRenderer>();
            var idx = new List<int>();
            foreach (var smr in model.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                var mesh = smr.sharedMesh;
                if (mesh == null) continue;
                for (int i = 0; i < mesh.blendShapeCount; i++)
                    if (mesh.GetBlendShapeName(i).ToLowerInvariant().Contains("pull")) { list.Add(smr); idx.Add(i); break; }
            }
            bands = list.ToArray();
            bandShapes = idx.ToArray();
            foreach (var tr in model.GetComponentsInChildren<Transform>(true))
            {
                if (tr.name.StartsWith("Projectile_Rest")) stoneRest = tr;
                else if (tr.name.StartsWith("Projectile_Pulled")) stonePulled = tr;
            }
            // A stone in the pouch (unless the model has its own there).
            if (stoneRest != null && stoneRest.GetComponentInChildren<Renderer>() == null)
            {
                var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                Destroy(go.GetComponent<Collider>());
                go.name = "PouchStone";
                go.transform.SetParent(viewPivot, false);
                go.transform.localScale = Vector3.one * SlingStone.Radius * 2f;
                var r = go.GetComponent<Renderer>();
                pouchMat ??= Villager.MakeMat(new Color(0.52f, 0.5f, 0.46f), 0.15f);
                r.sharedMaterial = pouchMat;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                viewStone = go.transform;
            }
        }

        static float Smooth(float a, float b, float t) => Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(a, b, t));

        /// <summary>First-person resting pose of the weapon pivot under the camera (also used by the setup tool's preview).</summary>
        public static void ViewRestPose(WeaponKind k, out Vector3 pos, out Quaternion rot)
        {
            if (k == WeaponKind.Club) { ClubPose(-1f, out pos, out rot); return; }
            pos = SlingRestP;
            rot = Quaternion.Euler(8f, 0f, -10f);
        }

        static readonly Vector3 SlingRestP = new Vector3(0.2f, -0.37f, 0.5f), SlingAimP = new Vector3(0.08f, -0.28f, 0.46f);
        static Material pouchMat;

        /// <summary>Club swing (0 = rest) as a position / rotation of the first-person pivot.</summary>
        static void ClubPose(float age, out Vector3 pos, out Quaternion rot)
        {
            var restP = new Vector3(0.34f, -0.42f, 0.55f); var restE = new Vector3(18f, -8f, 22f);
            var upP = new Vector3(0.40f, -0.30f, 0.42f); var upE = new Vector3(-40f, 15f, -15f);
            var hitP = new Vector3(0.02f, -0.45f, 0.62f); var hitE = new Vector3(100f, -25f, 55f);
            if (age < 0f || age > 0.75f) { pos = restP; rot = Quaternion.Euler(restE); return; }
            if (age < 0.12f)
            {
                float k = Smooth(0f, 0.12f, age);
                pos = Vector3.Lerp(restP, upP, k); rot = Quaternion.Slerp(Quaternion.Euler(restE), Quaternion.Euler(upE), k);
            }
            else if (age < 0.28f)
            {
                float k = Smooth(0.12f, 0.28f, age);
                pos = Vector3.Lerp(upP, hitP, k); rot = Quaternion.Slerp(Quaternion.Euler(upE), Quaternion.Euler(hitE), k);
            }
            else
            {
                float k = Smooth(0.28f, 0.75f, age);
                pos = Vector3.Lerp(hitP, restP, k); rot = Quaternion.Slerp(Quaternion.Euler(hitE), Quaternion.Euler(restE), k);
            }
        }

        void AnimateView()
        {
            if (!viewPivot) return;
            bool show = isLocalPlayer && HasWeapon;
            if (viewPivot.gameObject.activeSelf != show) viewPivot.gameObject.SetActive(show);
            if (!show) return;
            float now = Time.time, dt = Time.deltaTime;
            float sway = Mathf.Sin(now * 1.1f) * 1.2f;
            if (Held == WeaponKind.Club)
            {
                ClubPose(now - swingAt, out var p, out var r);
                viewPivot.localPosition = p + new Vector3(0f, Mathf.Sin(now * 1.3f) * 0.004f, 0f);
                viewPivot.localRotation = r * Quaternion.Euler(sway, 0f, 0f);
                return;
            }
            // Slingshot: held out in front, raised to the eye while pulling, a kick when it fires.
            float pull = Pull;
            float kick = Mathf.Clamp01(1f - (now - shotAt) / 0.25f);
            Vector3 pos = Vector3.Lerp(SlingRestP, SlingAimP, Mathf.SmoothStep(0f, 1f, Mathf.Min(1f, pull * 2.5f)));
            pos += Vector3.forward * (0.04f * kick) + new Vector3(0f, Mathf.Sin(now * 1.3f) * 0.004f, 0f);
            Quaternion rot = Quaternion.Euler(Mathf.Lerp(8f, 0f, pull) - kick * 12f + sway, 0f, Mathf.Lerp(-10f, -3f, pull));
            // Trembling when fully drawn.
            if (pull > 0.95f) pos += new Vector3(Mathf.Sin(now * 37f), Mathf.Sin(now * 41f), 0f) * 0.0015f;
            viewPivot.localPosition = Vector3.Lerp(viewPivot.localPosition, pos, 1f - Mathf.Exp(-dt * 18f));
            viewPivot.localRotation = Quaternion.Slerp(viewPivot.localRotation, rot, 1f - Mathf.Exp(-dt * 18f));

            for (int i = 0; i < bands.Length; i++)
                if (bands[i]) bands[i].SetBlendShapeWeight(bandShapes[i], pull * 100f);
            if (viewStone)
            {
                bool loaded = now - shotAt > Table.slingCooldown * 0.8f;
                if (viewStone.gameObject.activeSelf != loaded) viewStone.gameObject.SetActive(loaded);
                Vector3 a = stoneRest ? stoneRest.position : viewPivot.position;
                Vector3 b = stonePulled ? stonePulled.position : a - viewPivot.forward * 0.15f;
                // With a band blend shape the pouch follows it; without, the stone alone shows the pull.
                viewStone.position = Vector3.Lerp(a, b, pull);
            }
        }

        void AnimateWorld()
        {
            if (!worldPivot) return;
            float age = Time.time - (isLocalPlayer ? Mathf.Max(swingAt, shotAt) : worldSwingAt);
            if (Held == WeaponKind.Club)
            {
                // Over the shoulder and down in front.
                float a = age < 0f || age > 0.75f ? 0f : age < 0.12f ? -Smooth(0f, 0.12f, age) * 60f
                        : age < 0.28f ? Mathf.Lerp(-60f, 110f, Smooth(0.12f, 0.28f, age)) : Mathf.Lerp(110f, 0f, Smooth(0.28f, 0.75f, age));
                worldPivot.localRotation = Quaternion.Euler(25f + a, 0f, -8f);
            }
            else
            {
                float kick = Mathf.Clamp01(1f - age / 0.25f);
                worldPivot.localRotation = Quaternion.Euler(-kick * 15f, 0f, -6f);
            }
        }

        void OnDestroy()
        {
            if (viewPivot) Destroy(viewPivot.gameObject);
        }
    }
}
