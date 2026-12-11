using Mirror;
using UnityEngine;
using Vineyard.Winery;

namespace Vineyard.Bar
{
    /// <summary>Where one seat of the bar is in its cycle. Synced as a byte: append only.</summary>
    public enum BarSeatState : byte
    {
        Free = 0,
        /// <summary>Promised to a customer who is on his way.</summary>
        Reserved = 1,
        /// <summary>Sitting, his order is in the queue (waits for the bartender and for stock).</summary>
        Waiting = 2,
        /// <summary>The bartender is making his order.</summary>
        Serving = 3,
        /// <summary>Served and paid: drinking it.</summary>
        Drinking = 4,
        /// <summary>Waited too long (no stock): leaves without paying.</summary>
        GaveUp = 5,
    }

    /// <summary>One seat: who sits there (netId), his order and since when the state holds.</summary>
    public struct BarSeat
    {
        public uint customer;
        public byte state;
        public byte litres;
        public double since;

        public BarSeatState State => (BarSeatState)state;
    }

    /// <summary>
    /// The bar (meyhane). Players stock it with wine from a bucket (click the counter or the bartender); customers walk
    /// in, sit on a stool and order a jug (<see cref="orderLitres"/>, bigger than a round at the giant bottle's tap). The
    /// bartender makes the orders one after the other (<see cref="ServeSeconds"/> each) from the stock; each finished
    /// order pays <see cref="PricePerLitre"/> per litre into the team money. A customer who waits longer than
    /// <see cref="patienceSeconds"/> (empty stock) leaves without paying.
    ///
    /// Levels (aim at the bar + hold U, <see cref="IUpgradeable"/>): more customers at once, faster orders, more money
    /// per litre, a bigger stock.
    ///
    /// Cocktails (from the mixer, Vineyard.Recipes): players can stock them too, in a separate stock of one drink at a
    /// time. While there are cocktails, every finished order adds <see cref="cocktailPerOrder"/> L of it on top of the
    /// wine, paid at that drink's own price (<see cref="Vineyard.Drinks.Drink.pricePerLitre"/> × the level multiplier).
    ///
    /// Customers: any networked NPC can sit here through the host API (<see cref="ServerReserveSeat"/>,
    /// <see cref="ServerSitDown"/>, <see cref="ServerLeave"/>; then watch <see cref="Seat"/>). Villagers do it in
    /// Villager.Bar.cs; other kinds of NPC can use the same calls. Built by Tools > Vineyard > Setup Bar (Village/Bar).
    /// </summary>
    public class BarController : WineryStation, IUpgradeable
    {
        public static BarController Instance { get; private set; }

        [Header("Scene (Tools > Vineyard > Setup Bar)")]
        [Tooltip("One per stool: on the floor under it, facing the counter / the table.")]
        public Transform[] seats;
        [Tooltip("Height (world y) of each stool's top, for the sitting pose.")]
        public float[] seatTops;
        [Tooltip("Just outside the door (customers walk here on the NavMesh) and just inside it.")]
        public Transform doorOutside, doorInside;
        public Vineyard.NPC.Villager bartender;
        [Tooltip("Optional: the building's model of each level (level 1 first); only the current one is shown.")]
        public GameObject[] levelModels;

        [Header("Levels (index 0 = level 1)")]
        [Tooltip("Price of level 2, 3, 4 (team money).")]
        public float[] upgradeCost = { 60f, 150f, 300f };
        [Tooltip("Customers inside at once (limited by the stools there are).")]
        public int[] levelSeats = { 4, 6, 8, 10 };
        [Tooltip("Seconds the bartender takes for one order.")]
        public float[] levelServeSeconds = { 14f, 10f, 7f, 5f };
        [Tooltip("Price per litre of an order, times the giant bottle's tap price.")]
        public float[] levelPayMultiplier = { 1.5f, 1.9f, 2.4f, 3f };
        [Tooltip("Litres of wine the bar can hold.")]
        public int[] levelStock = { 40, 60, 80, 120 };

        [Header("Orders")]
        [Tooltip("Litres one customer orders (min, max).")]
        public Vector2Int orderLitres = new Vector2Int(3, 8);
        [Tooltip("Seconds a seated customer waits for his order before he leaves.")]
        public float patienceSeconds = 75f;
        [Tooltip("Seconds a reserved seat is kept for a customer who doesn't show up.")]
        public float reserveSeconds = 60f;
        [Tooltip("Litres of cocktail each finished order adds while the bar has cocktails.")]
        public int cocktailPerOrder = 1;
        [Tooltip("Cocktail stock, as a fraction of the wine stock.")]
        public float cocktailStockFraction = 0.5f;

        [SyncVar(hook = nameof(OnLevelChanged))] int level;
        [SyncVar] int stock;
        [SyncVar] int servingSeat = -1;
        [SyncVar] double serveStart;
        [SyncVar] int ordersDone;
        [SyncVar] double earned;
        [SyncVar] int cocktails;
        [SyncVar] string cocktailDrink = "";

        readonly SyncList<BarSeat> seatList = new SyncList<BarSeat>();

        // ------------------------------------------------------------------ read (everyone)

        public int Level => level;
        public int Stock => stock;
        public int StockCapacity => At(levelStock, level);
        public int Capacity => Mathf.Min(At(levelSeats, level), seats != null ? seats.Length : 0);
        public float ServeSeconds => At(levelServeSeconds, level);
        public float PayMultiplier => At(levelPayMultiplier, level);
        public int OrdersDone => ordersDone;
        public double Earned => earned;
        public int SeatCount => seatList.Count;
        public int ServingSeat => servingSeat;
        public int Cocktails => cocktails;
        public int CocktailCapacity => Mathf.Max(1, Mathf.RoundToInt(StockCapacity * cocktailStockFraction));
        /// <summary>The cocktail in stock (null when there is none).</summary>
        public Vineyard.Drinks.Drink Cocktail => cocktails > 0 && !string.IsNullOrEmpty(cocktailDrink) ? Vineyard.Drinks.Drink.Load(cocktailDrink) : null;
        /// <summary>Money per litre of the stocked cocktail.</summary>
        public float CocktailPricePerLitre => (Cocktail != null ? Cocktail.pricePerLitre : 0f) * PayMultiplier;

        static T At<T>(T[] a, int i) => a == null || a.Length == 0 ? default : a[Mathf.Clamp(i, 0, a.Length - 1)];

        /// <summary>Money per litre of an order right now.</summary>
        public float PricePerLitre
        {
            get
            {
                var bottle = GiantWineBottleController.Instance;
                return (bottle != null ? bottle.PricePerLitre : 2f) * PayMultiplier;
            }
        }

        public BarSeat Seat(int i) => i >= 0 && i < seatList.Count ? seatList[i] : default;

        /// <summary>0..1 through the order being made at seat <paramref name="i"/> (0 when it isn't).</summary>
        public float ServeProgress(int i) => i == servingSeat && servingSeat >= 0 ? Mathf.Clamp01((float)((NetworkTime.time - serveStart) / Mathf.Max(0.1f, ServeSeconds))) : 0f;

        /// <summary>0..1 of the patience left of a waiting customer.</summary>
        public float PatienceLeft(int i)
        {
            var s = Seat(i);
            return s.State == BarSeatState.Waiting ? Mathf.Clamp01(1f - (float)((NetworkTime.time - s.since) / Mathf.Max(1f, patienceSeconds))) : 1f;
        }

        public Vector3 SeatPosition(int i) => seats != null && i >= 0 && i < seats.Length && seats[i] ? seats[i].position : transform.position;
        public Quaternion SeatRotation(int i) => seats != null && i >= 0 && i < seats.Length && seats[i] ? seats[i].rotation : transform.rotation;
        public float SeatTop(int i) => seatTops != null && i >= 0 && i < seatTops.Length ? seatTops[i] : SeatPosition(i).y + 0.75f;

        void OnEnable() => Instance = this;
        void OnDisable() { if (Instance == this) Instance = null; }

        public override void OnStartServer()
        {
            seatList.Clear();
            int n = seats != null ? seats.Length : 0;
            for (int i = 0; i < n; i++) seatList.Add(new BarSeat());
            servingSeat = -1;
            ShowLevelModel();
        }

        public override void OnStartClient() => ShowLevelModel();

        void ShowLevelModel()
        {
            if (levelModels == null || levelModels.Length == 0) return;
            // The highest model there is for this level.
            int show = -1;
            for (int i = 0; i < levelModels.Length && i <= level; i++) if (levelModels[i]) show = i;
            for (int i = 0; i < levelModels.Length; i++)
                if (levelModels[i] && levelModels[i].activeSelf != (i == show)) levelModels[i].SetActive(i == show);
        }

        // ------------------------------------------------------------------ host: customers

        /// <summary>Host: keep a free seat for <paramref name="who"/>. Returns the seat, or -1 when the bar is full.</summary>
        [Server]
        public int ServerReserveSeat(NetworkIdentity who)
        {
            if (who == null) return -1;
            int cap = Capacity;
            int free = 0;
            for (int i = 0; i < cap && i < seatList.Count; i++) if (seatList[i].State == BarSeatState.Free) free++;
            if (free == 0) return -1;
            int pick = Random.Range(0, free);
            for (int i = 0; i < cap && i < seatList.Count; i++)
            {
                if (seatList[i].State != BarSeatState.Free) continue;
                if (pick-- > 0) continue;
                seatList[i] = new BarSeat { customer = who.netId, state = (byte)BarSeatState.Reserved, since = NetworkTime.time };
                return i;
            }
            return -1;
        }

        /// <summary>Host: the customer sat down and orders <paramref name="litres"/> (0 = a random size).</summary>
        [Server]
        public void ServerSitDown(int seat, int litres = 0)
        {
            if (seat < 0 || seat >= seatList.Count) return;
            var s = seatList[seat];
            if (s.State != BarSeatState.Reserved) return;
            if (litres <= 0) litres = Random.Range(orderLitres.x, orderLitres.y + 1);
            s.state = (byte)BarSeatState.Waiting;
            s.litres = (byte)Mathf.Clamp(litres, 1, 255);
            s.since = NetworkTime.time;
            seatList[seat] = s;
        }

        /// <summary>Host: the customer left (or never came). An order being made for him is dropped (the wine is kept).</summary>
        [Server]
        public void ServerLeave(int seat)
        {
            if (seat < 0 || seat >= seatList.Count) return;
            if (servingSeat == seat)
            {
                stock = Mathf.Min(StockCapacity, stock + seatList[seat].litres);
                servingSeat = -1;
            }
            seatList[seat] = new BarSeat();
        }

        [ServerCallback]
        void Update()
        {
            if (seatList.Count == 0) return;
            double now = NetworkTime.time;
            for (int i = 0; i < seatList.Count; i++)
            {
                var s = seatList[i];
                if (s.State == BarSeatState.Free) continue;
                // The customer is gone (despawned).
                if (!NetworkServer.spawned.ContainsKey(s.customer)) { ServerLeave(i); continue; }
                if (s.State == BarSeatState.Reserved && now - s.since > reserveSeconds) { ServerLeave(i); continue; }
                if (s.State == BarSeatState.Waiting && now - s.since > patienceSeconds)
                {
                    s.state = (byte)BarSeatState.GaveUp;
                    s.since = now;
                    seatList[i] = s;
                }
            }

            // The order being made.
            if (servingSeat >= 0)
            {
                if (now - serveStart < ServeSeconds) return;
                var s = seatList[servingSeat];
                double pay = s.litres * (double)PricePerLitre;
                // A cocktail on top, while there is one.
                if (cocktails > 0 && Cocktail != null)
                {
                    int c = Mathf.Min(cocktailPerOrder, cocktails);
                    pay += c * (double)CocktailPricePerLitre;
                    cocktails -= c;
                    if (cocktails <= 0) { cocktails = 0; cocktailDrink = ""; }
                }
                var bank = GiantWineBottleController.Instance;
                if (bank != null) bank.ServerAddMoney(pay);
                earned += pay;
                ordersDone++;
                s.state = (byte)BarSeatState.Drinking;
                s.since = now;
                seatList[servingSeat] = s;
                RpcPaid(SeatPosition(servingSeat) + Vector3.up * 1.9f, pay);
                servingSeat = -1;
            }

            // Next: the customer who has waited longest and whose order the stock covers.
            int next = -1;
            double oldest = double.MaxValue;
            for (int i = 0; i < seatList.Count; i++)
            {
                var s = seatList[i];
                if (s.State != BarSeatState.Waiting || s.litres > stock || s.since >= oldest) continue;
                oldest = s.since;
                next = i;
            }
            if (next < 0) return;
            var o = seatList[next];
            stock -= o.litres;
            o.state = (byte)BarSeatState.Serving;
            seatList[next] = o;
            servingSeat = next;
            serveStart = now;
        }

        [ClientRpc]
        void RpcPaid(Vector3 at, double pay)
        {
            var local = PlayerInteractor.Local;
            if (local != null && (local.transform.position - at).sqrMagnitude < 40f * 40f)
                local.ShowFloatingText(at, $"+{GiantWineBottleController.FormatMoney(pay)} Money");
        }

        // ------------------------------------------------------------------ players: stocking the bar

        int Waiting(out int litres)
        {
            int n = 0; litres = 0;
            foreach (var s in seatList)
                if (s.State == BarSeatState.Waiting || s.State == BarSeatState.Serving) { n++; litres += s.litres; }
            return n;
        }

        int Customers()
        {
            int n = 0;
            foreach (var s in seatList) if (s.State != BarSeatState.Free) n++;
            return n;
        }

        string Title => $"Meyhane · Level {level + 1}";

        string Status
        {
            get
            {
                int w = Waiting(out int l);
                string c = cocktails > 0 && Cocktail != null ? $" · {Cocktail.displayName} {cocktails} L" : "";
                return $"Wine {stock} / {StockCapacity} L{c} · {Customers()} / {Capacity} customers · {w} order{(w == 1 ? "" : "s")} ({l} L)";
            }
        }

        public override InteractionPrompt GetPrompt(WineryInteractable target, PlayerBucket bucket)
        {
            float fill = StockCapacity > 0 ? stock / (float)StockCapacity : 0f;
            int space = StockCapacity - stock;
            if (bucket == null) return Blocked(Title, Status, "", fill);
            if (bucket.Type == ResourceType.Cocktail)
            {
                var d = bucket.Drink;
                if (d == null) return Blocked(Title, Status, "The bartender doesn't know this drink", fill);
                if (cocktails > 0 && cocktailDrink != bucket.DrinkId) return Blocked(Title, Status, $"The bar still has {Cocktail?.displayName} — sell that first", fill);
                int cs = CocktailCapacity - cocktails;
                if (cs <= 0) return Blocked(Title, Status, "The bar has all the cocktails it can keep", fill);
                return Action(Title, Status, $"Give the bartender {Mathf.Min(cs, bucket.Amount)} L of {d.displayName}", fill);
            }
            if (bucket.Type != ResourceType.Wine)
                return Blocked(Title, Status, $"Bring wine in a bucket — orders pay {GiantWineBottleController.FormatMoney(PricePerLitre * 10)} per 10 L", fill);
            if (space <= 0) return Blocked(Title, Status, "The bar's barrels are full", fill);
            int n = Mathf.Min(space, bucket.Amount);
            return Action(Title, Status, $"Give the bartender {n} L of wine", fill);
        }

        [Server]
        public override string ServerInteract(WineryInteractable target, PlayerBucket bucket, out bool success, out string floatText)
        {
            success = false; floatText = null;
            if (target.part != InteractionPart.BarStock || bucket == null) return null;
            if (bucket.Type == ResourceType.Cocktail)
            {
                var d = bucket.Drink;
                if (d == null) return "The bartender doesn't know this drink";
                if (cocktails > 0 && cocktailDrink != bucket.DrinkId) return "Sell the other cocktail first";
                int cs = CocktailCapacity - cocktails;
                if (cs <= 0) return "The bar has all the cocktails it can keep";
                string id = bucket.DrinkId;
                int m = bucket.ServerRemove(ResourceType.Cocktail, cs);
                if (m <= 0) return null;
                cocktails += m;
                cocktailDrink = id;
                success = true;
                floatText = $"+{m} L {d.displayName}";
                return $"Stocked {m} L of {d.displayName} — customers add a glass to every order";
            }
            if (bucket.Type != ResourceType.Wine) return "Bring wine in a bucket";
            int space = StockCapacity - stock;
            if (space <= 0) return "The bar's barrels are full";
            int n = bucket.ServerRemove(ResourceType.Wine, space);
            if (n <= 0) return null;
            stock += n;
            success = true;
            floatText = $"+{n} L to the bar";
            int w = Waiting(out int l);
            return w > 0 ? $"Stocked {n} L — {w} order{(w == 1 ? "" : "s")} waiting ({l} L)" : $"Stocked {n} L — the bar has {stock} L";
        }

        public override Vector3 PourPoint(WineryInteractable target) => target ? target.FeedbackPoint : transform.position;

        // ------------------------------------------------------------------ levels

        public int UpgradeLevel => level;
        public int MaxUpgradeLevel => upgradeCost != null ? upgradeCost.Length : 0;
        public float NextUpgradeCost => level < MaxUpgradeLevel ? upgradeCost[level] : 0f;
        public string UpgradeTitle => "Meyhane";
        public string UpgradeDescription => "More customers at once, the bartender makes orders faster, and every order pays more.";
        public string UpgradeStatus => Status + $"   ·   {ordersDone} orders served";

        public UpgradeStat[] UpgradeStats
        {
            get
            {
                bool max = level >= MaxUpgradeLevel;
                int n = level + 1;
                int CapAt(int lv) => Mathf.Min(At(levelSeats, lv), seats != null ? seats.Length : 0);
                float basePrice = (GiantWineBottleController.Instance != null ? GiantWineBottleController.Instance.PricePerLitre : 2f);
                string Price(int lv) => $"{basePrice * At(levelPayMultiplier, lv):0.#} / L";
                return new[]
                {
                    new UpgradeStat("Customers", $"{CapAt(level)}", max ? null : $"{CapAt(n)}"),
                    new UpgradeStat("Order time", $"{At(levelServeSeconds, level):0.#} s", max ? null : $"{At(levelServeSeconds, n):0.#} s"),
                    new UpgradeStat("Order price", Price(level), max ? null : Price(n)),
                    new UpgradeStat("Wine stock", $"{At(levelStock, level)} L", max ? null : $"{At(levelStock, n)} L"),
                };
            }
        }

        [Server]
        public string ServerUpgrade(out bool success, out float paid)
        {
            success = false; paid = 0f;
            if (level >= MaxUpgradeLevel) return "Max level";
            float cost = NextUpgradeCost;
            var bank = GiantWineBottleController.Instance;
            if (bank == null || !bank.ServerTrySpend(cost)) return "Not enough money";
            // An order being made keeps its progress and finishes at the new speed.
            float progress = servingSeat >= 0 ? ServeProgress(servingSeat) : 0f;
            level++;
            if (servingSeat >= 0) serveStart = NetworkTime.time - progress * ServeSeconds;
            ShowLevelModel();
            success = true; paid = cost;
            return $"Meyhane level {level + 1} — {Capacity} customers, {ServeSeconds:0.#} s per order";
        }

        void OnLevelChanged(int _, int __) => ShowLevelModel();
    }
}
