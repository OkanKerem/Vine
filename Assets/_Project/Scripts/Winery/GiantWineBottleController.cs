using Mirror;
using UnityEngine;

namespace Vineyard.Winery
{
    /// <summary>
    /// The giant bottle in the square: final storage for wine. Players pour wine into the funnel; the host
    /// stores it and every client raises the bottle's WineLiquid mesh to the same level.
    /// The tap is the village bar: villagers line up in front of it (Villager.Tavern.cs) and a player clicks the tap
    /// to serve the first one a glass. Each glass takes <see cref="litresPerGlass"/> from the bottle and earns the
    /// team <see cref="glassPrice"/> (+ <see cref="tip"/> when served quickly). Team money is shared and host-authoritative.
    /// </summary>
    public partial class GiantWineBottleController : WineryStation
    {
        [Header("Tuning (upgrade-ready)")]
        [SyncVar] public int capacity = 10000;
        [Tooltip("Money for every litre poured into the bottle. Only paid when Pay On Pour is on: by default wine earns money when it is sold to the villagers at the tap.")]
        [SyncVar] public float moneyPerLitre = 1f;
        [Tooltip("Old economy: pay moneyPerLitre when wine is poured in. Off: the team earns by serving villagers at the tap.")]
        public bool payOnPour = false;

        [Header("Tavern (the tap)")]
        [Tooltip("What a villager pays for one glass.")]
        [SyncVar] public int glassPrice = 4;
        [Tooltip("Extra money when the customer is served in the first half of their patience.")]
        [SyncVar] public int tip = 1;
        [Tooltip("Litres one glass takes out of the bottle.")]
        [Min(1)] public int litresPerGlass = 1;

        [Header("Visuals (from the GiantWineTank model)")]
        public Transform wineLiquid;          // WineLiquid mesh
        [Tooltip("Liquid surface height above the liquid's bottom when the bottle is 100% full (m). Keeps the wine inside the straight part of the glass.")]
        public float fullHeight = 3.9f;
        [Tooltip("Height at the first litre: the bottom of the liquid sits below the wooden deck, so this keeps 1 L visible (m).")]
        public float minHeight = 0.38f;
        public ParticleSystem pourStream;
        [Tooltip("Play the station's own stream above the funnel. Off: the player's bucket pours the wine in.")]
        public bool useStationPourStream = false;
        public float levelSmoothing = 0.6f;
        [Tooltip("Glass body: its shadow would darken the wine inside, so it is rendered without casting shadows.")]
        public Renderer glass;
        public Color liquidColor = new Color(0.58f, 0.05f, 0.13f, 1f);

        [Header("Money")]
        [Tooltip("Team money when the host starts a game.")]
        public double startingMoney = 0;
        [Tooltip("Live team money. In Play Mode (on the host) type a value here to change it for everyone.")]
        [SerializeField] double teamMoney;

        [SyncVar] int wine;
        [SyncVar] double lastPourTime = -999;
        [SyncVar] double money;
        [SyncVar] int customers;
        [SyncVar] bool customerReady;
        [SyncVar] int litresPoured;
        [SyncVar] int glassesSold;

        public override void OnStartServer()
        {
            money = System.Math.Max(0, startingMoney);
            teamMoney = money;
        }

#if UNITY_EDITOR
        /// <summary>Inspector edit of <see cref="teamMoney"/> while playing as host: becomes the real (synced) money.</summary>
        protected override void OnValidate()
        {
            base.OnValidate();
            // OnValidate also runs before the object is spawned (no NetworkIdentity yet): isServer would throw then.
            if (!Application.isPlaying || !NetworkServer.active || double.IsNaN(teamMoney)) return;
            var id = GetComponent<NetworkIdentity>();
            if (id == null || !id.isServer) return;
            if (System.Math.Abs(teamMoney - money) > 1e-6) money = System.Math.Max(0, teamMoney);
        }
#endif

        public int Wine => wine;
        /// <summary>Team money earned from wine poured into the bottle.</summary>
        public double Money => money;
        /// <summary>The bottle in the scene (the HUD reads the team money from it).</summary>
        public static GiantWineBottleController Instance { get; private set; }

        void OnEnable() => Instance = this;
        void OnDisable() { if (Instance == this) Instance = null; }

        /// <summary>Villagers in line at the tap (walking there or waiting).</summary>
        public int Customers => customers;
        /// <summary>The first customer is standing at the tap: a click serves him.</summary>
        public bool CustomerReady => customerReady;
        /// <summary>Litres poured in since the game started (never goes down).</summary>
        public int LitresPoured => litresPoured;
        /// <summary>Glasses served to villagers since the game started.</summary>
        public int GlassesSold => glassesSold;

        /// <summary>Host: the line at the tap (written every frame by the villager director, sent only on change).</summary>
        [Server]
        public void ServerSetCustomers(int count, bool ready)
        {
            if (customers != count) customers = count;
            if (customerReady != ready) customerReady = ready;
        }

        public static string FormatMoney(double m) => System.Math.Round(m).ToString("0", System.Globalization.CultureInfo.InvariantCulture);
        public float Fill => capacity > 0 ? wine / (float)capacity : 0f;

        Transform liquidPivot;
        float originalHeight = 1f;
        Vector3 liquidScale;
        float shownFill;
        bool built, firstFrame = true;

        void Awake() => Build();

        void Build()
        {
            if (built || !wineLiquid) return;
            built = true;
            var b = RendererBounds(wineLiquid);
            originalHeight = Mathf.Max(0.01f, b.size.y);
            liquidPivot = MakePivot(wineLiquid, new Vector3(b.center.x, b.min.y, b.center.z), "LiquidPivot (runtime)");
            liquidScale = liquidPivot.localScale;
            if (glass) glass.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            var lr = wineLiquid.GetComponent<Renderer>();
            if (lr)
            {
                lr.receiveShadows = false;
                lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                var block = new MaterialPropertyBlock();
                block.SetColor("_BaseColor", liquidColor);
                lr.SetPropertyBlock(block);
            }
        }

        void Update()
        {
            teamMoney = money;   // the Inspector shows the live value
            Build();
            FestivalTick();   // the Harvest Festival goal (GiantWineBottleController.Festival.cs)
            // Late joiners snap to the current level; afterwards the level eases toward the target.
            float fill = !firstFrame && VisualsHeld && Fill > shownFill ? shownFill : Fill;   // wine not poured in yet
            shownFill = firstFrame ? fill : Mathf.MoveTowards(shownFill, fill, Time.deltaTime * levelSmoothing * Mathf.Max(0.05f, Mathf.Abs(fill - shownFill) + 0.05f));
            firstFrame = false;
            if (liquidPivot)
            {
                bool any = shownFill > 0.0005f;
                liquidPivot.gameObject.SetActive(any);
                float h = Mathf.Lerp(minHeight, fullHeight, shownFill);
                liquidPivot.localScale = new Vector3(liquidScale.x, liquidScale.y * (h / originalHeight), liquidScale.z);
            }
            if (pourStream)
            {
                bool pouring = useStationPourStream && Now - lastPourTime < 1.2;
                if (pouring && !pourStream.isEmitting) pourStream.Play();
                else if (!pouring && pourStream.isEmitting) pourStream.Stop();
            }
        }

        /// <summary>The bucket pours into the copper funnel (whichever funnel part was clicked).</summary>
        public override Vector3 PourPoint(WineryInteractable target) =>
            target != null && target.part == InteractionPart.BottleFunnel ? PourPointOf("WineInput_Funnel", target) : base.PourPoint(target);

        string Status =>$"{wine} / {capacity} L · {Mathf.RoundToInt(Fill * 100)}% FULL";

        public override InteractionPrompt GetPrompt(WineryInteractable target, PlayerBucket bucket)
        {
            const string title = "Giant Wine Bottle";
            switch (target.part)
            {
                case InteractionPart.BottleFunnel:
                    if (wine >= capacity) return Blocked(title, Status, "Bottle Full", Fill);
                    if (bucket.Type != ResourceType.Wine)
                        return Blocked(title, Status, bucket.Type == ResourceType.Empty ? BringHint(bucket, "wine") : HoldsOther(bucket), Fill);
                    int pour = Mathf.Min(bucket.Amount, capacity - wine);
                    return Action(title, Status, payOnPour ? $"Pour Wine Into Bottle — {pour} L (+{FormatMoney(pour * moneyPerLitre)} money)"
                                                           : $"Pour Wine Into Bottle — {pour} L", Fill);
                case InteractionPart.BottleTap:
                    return TapPrompt();
                default:
                    return Blocked(title, Status, bucket.Type == ResourceType.Wine ? "Pour at the copper funnel" : "Fill me with wine!", Fill);
            }
        }

        string TapStatus => customers == 0 ? $"{wine} L in the bottle"
                          : $"{customers} {(customers == 1 ? "customer" : "customers")} in line · {wine} L in the bottle";

        InteractionPrompt TapPrompt()
        {
            const string title = "Wine Tap";
            if (wine < litresPerGlass)
                return Blocked(title, TapStatus, customers > 0 ? "The bottle is empty! Pour wine in at the funnel" : "Fill the bottle: villagers come for a glass", Fill);
            if (customers == 0) return Blocked(title, TapStatus, "No customers yet — they'll come", Fill);
            if (!customerReady) return Blocked(title, TapStatus, "A customer is on the way…", Fill);
            return Action(title, TapStatus, $"Serve a glass of wine (+{glassPrice} money)", Fill);
        }

        /// <summary>Host: serve the first villager in line. Returns the message for the player.</summary>
        [Server]
        public string ServerServeCustomer(out bool success, out string floatText)
        {
            success = false; floatText = null;
            if (wine < litresPerGlass) return "The bottle is empty";
            var customer = Vineyard.NPC.Villager.ServerFrontCustomer();
            if (customer == null) return customers > 0 ? "Wait for the customer to reach the tap" : "No one is waiting";
            if (!customer.ServerServe(out bool tipped)) return "No one is waiting";
            wine -= litresPerGlass;
            glassesSold++;
            double earned = glassPrice + (tipped ? tip : 0);
            money += earned;
            success = true;
            floatText = $"+{FormatMoney(earned)} Money";
            return tipped ? $"Served a glass (+{FormatMoney(earned)} money, with a tip!)" : $"Served a glass (+{FormatMoney(earned)} money)";
        }

        [Server]
        public override string ServerInteract(WineryInteractable target, PlayerBucket bucket, out bool success, out string floatText)
        {
            success = false; floatText = null;
            if (target.part == InteractionPart.BottleTap) return ServerServeCustomer(out success, out floatText);
            if (target.part != InteractionPart.BottleFunnel) return null;
            if (wine >= capacity) return "Bottle Full";
            if (bucket.Type != ResourceType.Wine) return bucket.Type == ResourceType.Empty ? "Your bucket is empty" : "Wrong Resource Type";
            int n = bucket.ServerRemove(ResourceType.Wine, capacity - wine);
            if (n <= 0) return "Bottle Full";
            wine += n;
            litresPoured += n;
            lastPourTime = Now;
            success = true;
            string paid = "";
            if (payOnPour)
            {
                double earned = n * (double)moneyPerLitre;
                money += earned;
                floatText = $"+{FormatMoney(earned)} Money";
                paid = $" (+{FormatMoney(earned)} money)";
            }
            else floatText = $"+{n} L";
            return wine >= capacity ? $"Poured {n} L{paid} — the bottle is FULL!"
                                    : $"Poured {n} L{paid} — bottle {Mathf.RoundToInt(Fill * 100)}% full";
        }

        /// <summary>Takes <paramref name="amount"/> from the team money (build system). False if there is not enough.</summary>
        [Server]
        public bool ServerTrySpend(double amount)
        {
            if (amount < 0 || double.IsNaN(amount) || money + 1e-6 < amount) return false;
            money = System.Math.Max(0, money - amount);
            return true;
        }

        /// <summary>Adds team money from other sources (selling fish).</summary>
        [Server]
        public void ServerAddMoney(double amount)
        {
            if (amount > 0 && !double.IsNaN(amount) && !double.IsInfinity(amount)) money += amount;
        }

        /// <summary>Upgrade hook: bigger bottle.</summary>
        [Server] public void ServerSetCapacity(int c) => capacity = Mathf.Max(wine, Mathf.Max(1, c));
    }
}
