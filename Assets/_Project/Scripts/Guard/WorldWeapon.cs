using Mirror;
using UnityEngine;
using Vineyard.Winery;

namespace Vineyard.Guard
{
    /// <summary>
    /// A club or slingshot lying on the ground (put down with [Q]). Click it to pick it up; whatever is in your hands
    /// is put down where it was. One prefab for both: the synced <see cref="Kind"/> picks the model, built at runtime.
    /// Spawned by the host from Resources/WorldWeapon (registered in <see cref="Vineyard.Networking.GameNetworkManager"/>).
    /// </summary>
    public class WorldWeapon : WineryStation
    {
        public const string ResourcePath = "WorldWeapon";

        static GameObject prefab;
        public static GameObject Prefab => prefab != null ? prefab : prefab = Resources.Load<GameObject>(ResourcePath);

        [SyncVar(hook = nameof(OnKindChanged))] byte kind;
        public WeaponKind Kind => (WeaponKind)kind;

        Transform visual;
        WeaponKind shown;

        public override void OnStartClient() => BuildVisual();
        public override void OnStartServer() => BuildVisual();
        void OnKindChanged(byte _, byte __) => BuildVisual();

        void BuildVisual()
        {
            if (shown == Kind && visual != null) return;
            shown = Kind;
            if (visual) Destroy(visual.gameObject);
            var t = WeaponTable.Instance;
            if (t == null || Kind == WeaponKind.None) return;
            visual = new GameObject("Visual (runtime)").transform;
            visual.SetParent(transform, false);
            bool club = Kind == WeaponKind.Club;
            // Measured unturned (world bounds = local bounds), turned back afterwards.
            Quaternion keep = transform.rotation;
            transform.rotation = Quaternion.identity;
            // Lying flat: along the ground, the slingshot's front to the sky.
            t.Attach(Kind, visual, Vector3.right, Vector3.up, club ? t.clubLength : t.slingLength * 1.3f, UnityEngine.Rendering.ShadowCastingMode.On);
            var rs = visual.GetComponentsInChildren<Renderer>(true);
            if (rs.Length == 0) { transform.rotation = keep; return; }
            var b = rs[0].bounds;
            foreach (var r in rs) b.Encapsulate(r.bounds);
            // Centred on the spot, resting on the ground.
            Vector3 shift = new Vector3(transform.position.x - b.center.x, transform.position.y + 0.01f - b.min.y, transform.position.z - b.center.z);
            visual.position += shift;
            b.center += shift;
            var box = GetComponent<BoxCollider>();
            if (box != null)
            {
                box.center = transform.InverseTransformPoint(b.center) + Vector3.up * 0.03f;
                box.size = new Vector3(Mathf.Max(b.size.x, 0.15f) + 0.12f, Mathf.Max(b.size.y, 0.1f) + 0.08f, Mathf.Max(b.size.z, 0.15f) + 0.12f);
            }
            transform.rotation = keep;
            if (interactables != null)
                foreach (var it in interactables) if (it) it.highlightRenderers = rs;
        }

        public override InteractionPrompt GetPrompt(WineryInteractable target, PlayerBucket bucket)
        {
            string title = WeaponTable.Name(Kind);
            string status = Kind == WeaponKind.Club ? "Chase thieves off the vines" : "Hit thieves from afar";
            if (bucket == null) return Blocked(title, "", "");
            if (bucket.IsBusy) return Blocked(title, status, "Hands busy");
            var pw = bucket.GetComponent<PlayerWeapon>();
            if (pw != null && pw.Held == Kind) return Blocked(title, status, $"You already have a {title.ToLowerInvariant()}");
            string held = PlayerHands.Held(bucket);
            return Action(title, status, held != null ? $"Swap {held.ToLowerInvariant()} for the {title.ToLowerInvariant()}" : "Pick up");
        }

        [Server]
        public override string ServerInteract(WineryInteractable target, PlayerBucket bucket, out bool success, out string floatText)
        {
            success = false; floatText = null;
            if (target.part != InteractionPart.WeaponPickup || bucket == null || bucket.IsBusy || Kind == WeaponKind.None) return null;
            var pw = bucket.GetComponent<PlayerWeapon>();
            if (pw == null || pw.Held == Kind) return null;
            if (!PlayerHands.ServerDropHeld(bucket, transform.position, transform.eulerAngles.y)) return null;
            pw.ServerGive(Kind);
            NetworkServer.Destroy(gameObject);
            success = true;
            return $"Picked up the {WeaponTable.Name(Kind).ToLowerInvariant()}";
        }

        /// <summary>Host: lay a weapon on the ground.</summary>
        [Server]
        public static WorldWeapon ServerSpawn(Vector3 position, float yaw, WeaponKind k)
        {
            if (Prefab == null) { Debug.LogError($"[Guard] Resources/{ResourcePath} prefab missing — run Tools > Vineyard > Setup Vineyard Guard."); return null; }
            var go = Instantiate(Prefab, position, Quaternion.Euler(0f, yaw, 0f));
            var w = go.GetComponent<WorldWeapon>();
            w.kind = (byte)k;
            NetworkServer.Spawn(go);
            return w;
        }
    }
}
