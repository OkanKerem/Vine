using UnityEngine;

namespace Vineyard.Guard
{
    /// <summary>What a player can chase villagers off with. Synced as a byte: append only.</summary>
    public enum WeaponKind : byte { None = 0, Club = 1, Slingshot = 2 }

    /// <summary>
    /// The two guard weapons: their models (Assets/WoodenClub.fbx, Assets/Slingshot.fbx), where the grip and tip are
    /// in each model (measured by Tools > Vineyard > Setup Vineyard Guard) and the tuning.
    /// Lives at Resources/Guard/WeaponTable.asset.
    /// </summary>
    [CreateAssetMenu(menuName = "Vineyard/Weapon Table")]
    public class WeaponTable : ScriptableObject
    {
        public const string ResourcePath = "Guard/WeaponTable";

        static WeaponTable instance;
        public static WeaponTable Instance => instance != null ? instance : instance = Resources.Load<WeaponTable>(ResourcePath);

        [Header("Models")]
        public GameObject clubModel;
        public GameObject slingshotModel;

        [Header("Model axes (model root space, measured by the setup tool)")]
        [Tooltip("Where the hand holds the club / the far end of its head.")]
        public Vector3 clubGrip, clubTip = Vector3.up;
        [Tooltip("Where the hand holds the slingshot / the top of its fork.")]
        public Vector3 slingGrip, slingTop = Vector3.up;
        [Tooltip("The way a stone flies out of the slingshot (model root space).")]
        public Vector3 slingForward = Vector3.forward;

        [Header("Club")]
        [Tooltip("Club length in the hand (m).")]
        public float clubLength = 0.8f;
        [Tooltip("How far a swing reaches from the eye (m, flat).")]
        public float clubReach = 2.4f;
        [Tooltip("Half-angle of the swing in front of the player (degrees).")]
        public float clubAngle = 55f;
        public float clubCooldown = 0.7f;

        [Header("Slingshot")]
        [Tooltip("Slingshot height in the hand (m).")]
        public float slingLength = 0.24f;
        [Tooltip("Seconds to pull the band all the way back.")]
        public float slingPullSeconds = 0.8f;
        [Tooltip("Stone speed at the lightest / the full pull (m/s).")]
        public float stoneMinSpeed = 7f, stoneMaxSpeed = 17f;
        public float slingCooldown = 0.6f;
        [Tooltip("Radius of a villager for stone hits (m).")]
        public float villagerRadius = 0.42f;

        [Header("Rack prices (team money)")]
        public int clubPrice = 8;
        public int slingshotPrice = 15;

        public GameObject Model(WeaponKind k) => k == WeaponKind.Club ? clubModel : k == WeaponKind.Slingshot ? slingshotModel : null;
        public int Price(WeaponKind k) => k == WeaponKind.Club ? clubPrice : slingshotPrice;

        public static string Name(WeaponKind k) => k == WeaponKind.Club ? "Wooden Club" : k == WeaponKind.Slingshot ? "Slingshot" : "";

        /// <summary>
        /// A copy of the weapon's model under <paramref name="holder"/>: the grip at the holder's origin, the weapon
        /// pointing along <paramref name="up"/> (holder space), <paramref name="length"/> m from grip to tip, its front
        /// (where a stone flies) turned to <paramref name="forward"/>. Colliders are removed.
        /// </summary>
        public GameObject Attach(WeaponKind k, Transform holder, Vector3 up, Vector3 forward, float length, UnityEngine.Rendering.ShadowCastingMode shadows)
        {
            var model = Model(k);
            GameObject go;
            if (model != null) go = Instantiate(model, holder);
            else
            {
                // No model: a stick, so the weapon still shows.
                go = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                go.transform.SetParent(holder, false);
                var stick = go.transform;
                stick.localScale = new Vector3(0.05f, 0.5f, 0.05f);
                stick.localRotation = Quaternion.FromToRotation(Vector3.up, up);
                stick.localPosition = up.normalized * 0.5f * length;
            }
            foreach (var c in go.GetComponentsInChildren<Collider>(true)) Destroy(c);
            foreach (var r in go.GetComponentsInChildren<Renderer>(true)) r.shadowCastingMode = shadows;
            if (model == null) return go;

            Vector3 grip = k == WeaponKind.Club ? clubGrip : slingGrip;
            Vector3 tip = k == WeaponKind.Club ? clubTip : slingTop;
            Vector3 fwd = k == WeaponKind.Slingshot ? slingForward : Vector3.forward;
            Place(go.transform, grip, tip, fwd, up, forward, length);
            return go;
        }

        /// <summary>Turns, scales and moves a model root (child of its holder) so grip→tip lies along <paramref name="up"/>.</summary>
        public static void Place(Transform root, Vector3 grip, Vector3 tip, Vector3 modelForward, Vector3 up, Vector3 forward, float length)
        {
            Vector3 axis = tip - grip;
            if (axis.sqrMagnitude < 1e-6f) axis = Vector3.up;
            Quaternion modelFrame = Frame(axis, modelForward);
            Quaternion holderFrame = Frame(up, forward);
            Quaternion q = holderFrame * Quaternion.Inverse(modelFrame);
            float s = length / axis.magnitude;
            root.localRotation = q;
            root.localScale = Vector3.one * s;
            root.localPosition = -(q * (grip * s));
        }

        /// <summary>A rotation whose up is <paramref name="up"/> and whose forward is as close to <paramref name="fwd"/> as allowed.</summary>
        static Quaternion Frame(Vector3 up, Vector3 fwd)
        {
            up.Normalize();
            Vector3 f = Vector3.ProjectOnPlane(fwd, up);
            if (f.sqrMagnitude < 1e-6f) f = Vector3.ProjectOnPlane(Mathf.Abs(up.z) < 0.9f ? Vector3.forward : Vector3.right, up);
            return Quaternion.LookRotation(f.normalized, up);
        }
    }
}
