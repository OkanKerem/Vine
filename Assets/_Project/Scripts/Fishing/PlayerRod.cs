using Mirror;
using UnityEngine;
using Vineyard.Player;
using Vineyard.Winery;

namespace Vineyard.Fishing
{
    /// <summary>
    /// The fishing rod as a hand item (like the hammer: hands hold one thing). Bought at the <see cref="RodRack"/>
    /// in the fishing hut, put down with [Q] (<see cref="WorldRod"/>), needed to fish.
    /// The models are built at runtime from <see cref="FishTable.rodModel"/>: a first-person rod under the camera for
    /// the owner (the <see cref="FishingMinigame"/> casts with it) and one in the character's hand for everyone else.
    /// </summary>
    public class PlayerRod : NetworkBehaviour
    {
        [Tooltip("Minimum time between two requests from one player (host side, s).")]
        public float serverMinInterval = 0.3f;

        [SyncVar] bool hasRod;
        public bool HasRod => hasRod;

        /// <summary>First-person rod pivot (local player only, null until built). The minigame animates it.</summary>
        public Transform ViewPivot { get; private set; }
        /// <summary>Tip of the first-person rod, where the line starts.</summary>
        public Transform ViewTip { get; private set; }

        public static readonly Vector3 ViewPosition = new Vector3(0.26f, -0.34f, 0.48f);
        public static readonly Vector3 ViewDirection = new Vector3(-0.12f, 0.62f, 1f);

        NetworkPlayer player;
        FishingMinigame game;
        Transform worldRod;
        bool built;
        double lastRequest;

        void Awake() => player = GetComponent<NetworkPlayer>();

        // ------------------------------------------------------------------ host

        [Server] public void ServerGiveRod() => hasRod = true;

        [Server]
        public bool ServerTakeRod()
        {
            if (!hasRod) return false;
            hasRod = false;
            return true;
        }

        /// <summary>Q while holding the rod: put it on the ground in front of the player.</summary>
        public void RequestDropRod()
        {
            if (hasRod && (game == null || !game.Active)) CmdDropRod();
        }

        [Command]
        void CmdDropRod()
        {
            if (NetworkTime.time - lastRequest < serverMinInterval) return;
            lastRequest = NetworkTime.time;
            if (!hasRod || WorldRod.Prefab == null) return;
            Vector3 spot = WorldBucket.FindGroundSpot(transform.position, transform.forward, 0.9f);
            hasRod = false;
            WorldRod.ServerSpawn(spot, transform.eulerAngles.y + 90f);
        }

        // ------------------------------------------------------------------ models (everyone)

        void Update()
        {
            bool held = hasRod;
            if (held && !built) Build();
            if (worldRod && worldRod.gameObject.activeSelf != held) worldRod.gameObject.SetActive(held);
            if (ViewPivot)
            {
                bool show = held && isLocalPlayer;
                if (ViewPivot.gameObject.activeSelf != show) ViewPivot.gameObject.SetActive(show);
                if (game == null) game = GetComponent<FishingMinigame>();
                // Resting pose with a slow sway; while fishing the minigame drives the pivot.
                if (show && (game == null || !game.Active))
                {
                    float t = Time.time;
                    ViewPivot.localRotation = Quaternion.Slerp(ViewPivot.localRotation,
                        Quaternion.Euler(14f + Mathf.Sin(t * 1.1f) * 1.2f, 6f + Mathf.Sin(t * 0.7f) * 1f, 0f), 1f - Mathf.Exp(-Time.deltaTime * 8f));
                }
            }
        }

        void Build()
        {
            built = true;
            var table = FishTable.Instance;
            var model = table != null ? table.rodModel : null;
            if (model == null) return;

            // In the hand others see: grip at the right hand, tip up and forward.
            worldRod = new GameObject("FishingRod_World (runtime)").transform;
            worldRod.SetParent(transform, false);
            worldRod.localPosition = new Vector3(0.45f, 0.9f, 0.3f);
            Attach(model, worldRod, new Vector3(0.05f, 0.75f, 1f), 1.6f, out _, isLocalPlayer ? UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly : UnityEngine.Rendering.ShadowCastingMode.On);

            if (isLocalPlayer && player != null && player.playerCamera != null)
            {
                ViewPivot = new GameObject("FishingRod_View (runtime)").transform;
                ViewPivot.SetParent(player.playerCamera.transform, false);
                ViewPivot.localPosition = ViewPosition;
                Attach(model, ViewPivot, ViewDirection, 1.35f, out var tip, UnityEngine.Rendering.ShadowCastingMode.Off);
                ViewTip = tip;
            }
        }

        /// <summary>
        /// Puts a copy of the rod model under <paramref name="holder"/>: the reel handle at the holder's origin, the
        /// rod pointing along <paramref name="dir"/> (holder space), <paramref name="length"/> m from grip to tip.
        /// </summary>
        public static GameObject Attach(GameObject model, Transform holder, Vector3 dir, float length, out Transform tip, UnityEngine.Rendering.ShadowCastingMode shadows)
        {
            var rod = Instantiate(model, holder);
            foreach (var c in rod.GetComponentsInChildren<Collider>(true)) Destroy(c);
            foreach (var r in rod.GetComponentsInChildren<Renderer>(true)) r.shadowCastingMode = shadows;
            Transform Find(string n) { foreach (var t in rod.GetComponentsInChildren<Transform>(true)) if (t.name == n) return t; return null; }
            var tipT = Find("Rod_LineTip");
            var grip = Find("Rod_ReelHandle");
            rod.transform.localPosition = Vector3.zero;
            rod.transform.localRotation = Quaternion.identity;
            rod.transform.localScale = Vector3.one;
            Vector3 a = grip ? holder.InverseTransformPoint(grip.position) : Vector3.zero;
            Vector3 b = tipT ? holder.InverseTransformPoint(tipT.position) : a + Vector3.up;
            float s = length / Mathf.Max(0.01f, (b - a).magnitude);
            var q = Quaternion.FromToRotation((b - a).normalized, dir.normalized);
            rod.transform.localRotation = q;
            rod.transform.localScale = Vector3.one * s;
            rod.transform.localPosition = -(q * (a * s));
            tip = tipT ? tipT : rod.transform;
            return rod;
        }

        void OnDestroy()
        {
            if (ViewPivot) Destroy(ViewPivot.gameObject);
        }
    }
}
