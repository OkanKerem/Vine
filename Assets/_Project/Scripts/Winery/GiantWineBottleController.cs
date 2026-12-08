using Mirror;
using UnityEngine;

namespace Vineyard.Winery
{
    /// <summary>
    /// The giant bottle in the square: final storage for wine. Players pour wine into the funnel; the host
    /// stores it and every client raises the bottle's WineLiquid mesh to the same level.
    /// Villagers come to the tap (mostly in the evening) and buy the wine litre by litre: that is the team's income,
    /// at the drink's <see cref="Vineyard.Drinks.Drink.pricePerLitre"/> (<see cref="ServerSell"/>).
    /// Pouring in pays <see cref="moneyPerLitre"/> (0: only the villagers pay).
    /// </summary>
    public partial class GiantWineBottleController : WineryStation
    {
        [Header("Tuning (upgrade-ready)")]
        [SyncVar] public int capacity = 10000;
        [Tooltip("Money the team earns for every litre of wine poured into the bottle (0: the villagers pay when they drink it).")]
        [SyncVar] public float moneyPerLitre = 0f;
        [Tooltip("What the bottle holds and sells at the tap (a Drink prefab). Empty: Resources/Drinks/Wine (Köpek Öldüren).")]
        public Vineyard.Drinks.Drink drink;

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
        [SyncVar] int litresPoured;
        [SyncVar] int litresSold;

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

        /// <summary>Litres poured in since the game started (never goes down; the Harvest Festival goal counts these).</summary>
        public int LitresPoured => litresPoured;
        /// <summary>Litres the villagers bought at the tap since the game started.</summary>
        public int LitresSold => litresSold;

        /// <summary>The drink in the bottle.</summary>
        public Vineyard.Drinks.Drink Contents => drink ? drink : Vineyard.Drinks.Drink.Wine;
        public string ContentsName => Contents ? Contents.displayName : "Wine";
        public float PricePerLitre => Contents ? Contents.pricePerLitre : 2f;

        Vector3 tapPoint, bodyCentre;
        bool tapKnown;

        /// <summary>World position of the tap (where villagers fill their cups).</summary>
        public Vector3 TapPoint { get { FindTap(); return tapPoint; } }
        /// <summary>Middle of the bottle's body (the tap points away from it).</summary>
        public Vector3 BodyCentre { get { FindTap(); return bodyCentre; } }

        void FindTap()
        {
            if (tapKnown) return;
            tapKnown = true;
            Vector3 tap = Vector3.zero, body = Vector3.zero;
            int nt = 0, nb = 0;
            if (interactables != null)
                foreach (var i in interactables)
                {
                    if (!i) continue;
                    if (i.part == InteractionPart.BottleTap) { tap += i.FeedbackPoint; nt++; }
                    else if (i.part == InteractionPart.BottleBody) { body += RendererBounds(i.transform).center; nb++; }
                }
            bodyCentre = nb > 0 ? body / nb : (wineLiquid ? wineLiquid.position : transform.position);
            tapPoint = nt > 0 ? tap / nt : bodyCentre;
        }

        /// <summary>
        /// Host: a villager buys <paramref name="litres"/> from the tap. False when the bottle is dry.
        /// The team gets the drink's price per litre; players nearby see the money float up from the tap.
        /// </summary>
        [Server]
        public bool ServerSell(int litres, out double earned)
        {
            earned = 0;
            int n = Mathf.Min(litres, wine);
            if (n <= 0) return false;
            wine -= n;
            litresSold += n;
            earned = n * (double)PricePerLitre;
            money += earned;
            RpcSold(earned);
            return true;
        }

        [ClientRpc]
        void RpcSold(double earned)
        {
            var local = PlayerInteractor.Local;
            if (local == null || earned <= 0) return;
            Vector3 at = TapPoint + Vector3.up * 0.4f;
            if ((local.transform.position - at).sqrMagnitude < 45f * 45f) local.ShowFloatingText(at, $"+{FormatMoney(earned)} Money");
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

        string Status => $"{ContentsName} {wine} / {capacity} L · {Mathf.RoundToInt(Fill * 100)}% FULL";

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
                    return Action(title, Status, moneyPerLitre > 0f ? $"Pour Wine Into Bottle — {pour} L (+{FormatMoney(pour * moneyPerLitre)} money)"
                                                                     : $"Pour Wine Into Bottle — {pour} L", Fill);
                case InteractionPart.BottleTap:
                    return Blocked("Wine Tap", Status, $"Villagers buy {ContentsName} here — {FormatPrice(PricePerLitre)} / L, mostly in the evening", Fill);
                default:
                    return Blocked(title, Status, bucket.Type == ResourceType.Wine ? "Pour at the copper funnel" : "Fill me with wine!", Fill);
            }
        }

        [Server]
        public override string ServerInteract(WineryInteractable target, PlayerBucket bucket, out bool success, out string floatText)
        {
            success = false; floatText = null;
            if (target.part != InteractionPart.BottleFunnel) return null;
            if (wine >= capacity) return "Bottle Full";
            if (bucket.Type != ResourceType.Wine) return bucket.Type == ResourceType.Empty ? "Your bucket is empty" : "Wrong Resource Type";
            int n = bucket.ServerRemove(ResourceType.Wine, capacity - wine);
            if (n <= 0) return "Bottle Full";
            wine += n;
            litresPoured += n;
            lastPourTime = Now;
            double earned = n * (double)moneyPerLitre;
            money += earned;
            success = true;
            if (earned > 0)
            {
                floatText = $"+{FormatMoney(earned)} Money";
                return wine >= capacity ? $"Poured {n} L (+{FormatMoney(earned)} money) — the bottle is FULL!"
                                        : $"Poured {n} L (+{FormatMoney(earned)} money) — bottle {Mathf.RoundToInt(Fill * 100)}% full";
            }
            floatText = $"+{n} L {ContentsName}";
            return wine >= capacity ? $"Poured {n} L — the bottle is FULL!" : $"Poured {n} L — bottle {Mathf.RoundToInt(Fill * 100)}% full";
        }

        static string FormatPrice(float p) => p.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);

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
