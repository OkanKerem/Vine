using Mirror;
using UnityEngine;
using Vineyard.Drinks;
using Vineyard.Winery;

namespace Vineyard.Dining
{
    /// <summary>
    /// The table next to the fishing hut: one place setting (DiningSetForGame) per chair.
    ///  * Chair [i]:  sit down / stand up (<see cref="PlayerSeat"/>).
    ///  * Plate [i]:  a grilled fish after rakı-balık was ordered from the fisherman — click to eat it.
    ///  * Glass [i]:  empty → pour a glass from the bottle; full → drink it (<see cref="PlayerDrunk"/>).
    ///  * Bottle:     the drink in the middle (<see cref="drink"/>, Resources/Drinks/Raki), shown while it has some left.
    /// All state is host-owned and synced; the visuals follow it on every client. Pouring (the bottle lifts and tips over
    /// the glass) and drinking (the glass goes up to the drinker's mouth) are animated from synced start times, so
    /// everybody sees them.
    /// </summary>
    public class DinnerTable : WineryStation
    {
        [Header("Per seat (index = seat)")]
        [Tooltip("Floor point where a seated player is; forward looks at the table.")]
        public Transform[] seats;
        [Tooltip("Grilled fish on each plate (shown while served).")]
        public GameObject[] fish;
        [Tooltip("Liquid in each glass: pivot at the bottom, scaled in Y by how full the glass is.")]
        public Transform[] glassLiquid;
        [Tooltip("The glass itself (lifted to the drinker's mouth when drinking). Optional.")]
        public Transform[] glasses;

        [Header("Animation")]
        [Tooltip("Seconds the bottle takes to lift, pour a glass and go back.")]
        public float pourSeconds = 1.8f;
        [Tooltip("Seconds a glass takes to go to the mouth, be emptied and come back.")]
        public float drinkSeconds = 2.1f;

        [Header("Middle of the table")]
        [Tooltip("The bottle model (shown while it has servings left).")]
        public GameObject bottle;
        [Tooltip("What is in the bottle: a Drink prefab (Resources/Drinks/Raki).")]
        public Drink drink;

        [SyncVar] int fishMask;
        [SyncVar] int glassMask;
        [SyncVar] int bottleLeft;
        [SyncVar] bool mealActive;
        /// <summary>netId of the player on each chair (0 = free).</summary>
        readonly SyncList<uint> occupants = new SyncList<uint>();
        // Per glass: when the bottle started pouring into it / when it was last drunk and by whom (NetworkTime).
        readonly SyncList<double> pourAt = new SyncList<double>();
        readonly SyncList<double> drinkAt = new SyncList<double>();
        readonly SyncList<uint> drinker = new SyncList<uint>();

        static readonly int BaseColor = Shader.PropertyToID("_BaseColor");

        public int SeatCount => seats != null ? seats.Length : 0;
        public bool HasSeat(int i) => seats != null && i >= 0 && i < seats.Length && seats[i] != null;
        public Vector3 SeatPosition(int i) => seats[i].position;
        public float SeatYaw(int i) => seats[i].eulerAngles.y;
        public Vector3 StandPosition(int i) => seats[i].position - seats[i].forward * 0.85f + Vector3.up * 0.05f;

        /// <summary>Fish still on the table (a new rakı-balık waits until they are eaten).</summary>
        public bool HasFish => fishMask != 0;
        public int BottleLeft => bottleLeft;
        public bool HasMeal => fishMask != 0 || bottleLeft > 0 || glassMask != 0;
        /// <summary>Rakı-balık was ordered and not finished yet (the clarinet plays while it lasts).</summary>
        public bool MealActive => mealActive;
        bool Fish(int i) => (fishMask & (1 << i)) != 0;
        bool GlassFull(int i) => (glassMask & (1 << i)) != 0;
        string DrinkName => drink ? drink.displayName : "Rakı";

        public override void OnStartServer()
        {
            while (occupants.Count < SeatCount) occupants.Add(0);
            int g = GlassCount;
            while (pourAt.Count < g) pourAt.Add(-999);
            while (drinkAt.Count < g) drinkAt.Add(-999);
            while (drinker.Count < g) drinker.Add(0);
        }

        int GlassCount => glassLiquid != null ? glassLiquid.Length : 0;
        double PourAge(int i) => i >= 0 && i < pourAt.Count ? Now - pourAt[i] : 999;
        double DrinkAge(int i) => i >= 0 && i < drinkAt.Count ? Now - drinkAt[i] : 999;
        bool Pouring(int i) => PourAge(i) >= 0 && PourAge(i) < pourSeconds;
        bool Drinking(int i) => DrinkAge(i) >= 0 && DrinkAge(i) < drinkSeconds;
        /// <summary>The glass the bottle is pouring into now, or -1.</summary>
        int PouringGlass()
        {
            for (int i = 0; i < pourAt.Count; i++) if (Pouring(i)) return i;
            return -1;
        }

        /// <summary>The player on chair <paramref name="i"/>, 0 if free (a player who left frees the chair).</summary>
        public uint Occupant(int i)
        {
            if (i < 0 || i >= occupants.Count) return 0;
            uint id = occupants[i];
            if (id == 0) return 0;
            var spawned = isServer ? NetworkServer.spawned : NetworkClient.spawned;
            return spawned.ContainsKey(id) ? id : 0;
        }

        // ------------------------------------------------------------------ host

        /// <summary>Rakı-balık: a fish on the first <paramref name="people"/> plates and a full bottle.</summary>
        [Server]
        public void ServerServe(int people)
        {
            int n = Mathf.Clamp(people, 1, Mathf.Min(SeatCount, fish != null ? fish.Length : 0));
            fishMask = (1 << n) - 1;
            glassMask = 0;
            bottleLeft = drink ? drink.amount : 8;
            mealActive = true;
        }

        /// <summary>Ends the evening: the table is cleared and the music stops.</summary>
        [Server]
        public void ServerFinish()
        {
            fishMask = 0;
            glassMask = 0;
            bottleLeft = 0;
            mealActive = false;
        }

        [Server]
        public void ServerFree(int i, uint who)
        {
            if (i >= 0 && i < occupants.Count && (occupants[i] == who || Occupant(i) == 0)) occupants[i] = 0;
        }

        // ------------------------------------------------------------------ prompts

        public override InteractionPrompt GetPrompt(WineryInteractable target, PlayerBucket bucket)
        {
            int i = target.index;
            switch (target.part)
            {
                case InteractionPart.Chair:
                {
                    var me = bucket ? bucket.GetComponent<PlayerSeat>() : null;
                    uint occ = Occupant(i);
                    if (me != null && occ != 0 && occ == me.netId) return Action("Chair", "", "Stand up");
                    if (occ != 0) return Blocked("Chair", "", "Someone is sitting here");
                    if (me == null) return Blocked("Chair", "", "");
                    if (me.IsSeated) return Blocked("Chair", "", "You're already sitting");
                    return Action("Chair", HasMeal ? "Rakı-balık is served!" : "Order rakı-balık from the fisherman", "Sit down");
                }
                case InteractionPart.Glass:
                {
                    string stats = drink ? drink.Stats : "";
                    if (Pouring(i)) return Blocked($"Glass of {DrinkName}", stats, "Pouring...");
                    if (Drinking(i)) return Blocked("Glass", stats, "Şerefe!");
                    if (GlassFull(i)) return Action($"Glass of {DrinkName}", stats, $"Drink the {DrinkName.ToLowerInvariant()}");
                    if (bottleLeft > 0 && PouringGlass() >= 0) return Blocked("Empty glass", "", "Wait — the bottle is pouring");
                    if (bottleLeft > 0) return Action("Empty glass", $"Bottle: {bottleLeft} glass{(bottleLeft == 1 ? "" : "es")} left", $"Pour {DrinkName.ToLowerInvariant()}");
                    return Blocked("Empty glass", "", "Order rakı-balık from the fisherman");
                }
                case InteractionPart.Plate:
                    if (Fish(i)) return Action("Grilled fish", "Goes well with rakı — and sobers you up a bit", "Eat");
                    return Blocked("Plate", "", "Empty plate");
                case InteractionPart.TableBottle:
                {
                    int total = drink ? drink.amount : 8;
                    string status = drink ? $"{bottleLeft}/{total} glasses · {drink.Stats}" : $"{bottleLeft} glasses";
                    return Blocked(DrinkName, status, bottleLeft > 0 ? "Click a glass to pour" : "Empty");
                }
            }
            return Blocked(displayName, "", "");
        }

        // ------------------------------------------------------------------ host interaction

        [Server]
        public override string ServerInteract(WineryInteractable target, PlayerBucket bucket, out bool success, out string floatText)
        {
            success = false; floatText = null;
            if (bucket == null) return null;
            int i = target.index;
            switch (target.part)
            {
                case InteractionPart.Chair:
                {
                    var seat = bucket.GetComponent<PlayerSeat>();
                    if (seat == null || !HasSeat(i)) return null;
                    while (occupants.Count < SeatCount) occupants.Add(0);
                    uint occ = Occupant(i);
                    if (occ == seat.netId) { seat.ServerStand(); success = true; return null; }
                    if (occ != 0) return "Someone is sitting here";
                    if (seat.IsSeated) return "You're already sitting";
                    occupants[i] = seat.netId;
                    seat.ServerSit(this, i);
                    success = true;
                    return null;
                }
                case InteractionPart.Glass:
                {
                    int bit = 1 << i;
                    while (pourAt.Count < GlassCount) pourAt.Add(-999);
                    while (drinkAt.Count < GlassCount) drinkAt.Add(-999);
                    while (drinker.Count < GlassCount) drinker.Add(0);
                    if (i < 0 || i >= GlassCount) return null;
                    if (Pouring(i) || Drinking(i)) return null;   // still animating
                    if ((glassMask & bit) != 0)
                    {
                        var drunk = bucket.GetComponent<PlayerDrunk>();
                        if (drunk == null) return null;
                        glassMask &= ~bit;
                        drinker[i] = bucket.netId;
                        drinkAt[i] = Now;
                        success = true;
                        floatText = "Şerefe!";
                        return drunk.ServerDrink(drink ? drink : Drink.Raki);
                    }
                    if (bottleLeft <= 0) return "The bottle is empty";
                    if (PouringGlass() >= 0) return "Wait — the bottle is pouring";
                    bottleLeft--;
                    glassMask |= bit;
                    pourAt[i] = Now;
                    success = true;
                    return $"Poured a glass of {DrinkName}";
                }
                case InteractionPart.Plate:
                {
                    int bit = 1 << i;
                    if ((fishMask & bit) == 0) return "Empty plate";
                    fishMask &= ~bit;
                    var drunk = bucket.GetComponent<PlayerDrunk>();
                    if (drunk != null) drunk.ServerEat();
                    success = true;
                    floatText = "Afiyet olsun!";
                    return "Ate the grilled fish";
                }
            }
            return null;
        }

        public override Vector3 PourPoint(WineryInteractable target) => target ? target.FeedbackPoint : transform.position;

        // ------------------------------------------------------------------ visuals (everyone)

        // Rest poses (local to their parents) and helpers, made once.
        float[] fill;
        Vector3[] liquidScale, glassPos;
        Quaternion[] glassRot;
        float[] glassHeight;
        Vector3[] glassRim;   // rim centre in the glass's rest frame (world units)
        bool[] glassMoved;
        Vector3 bottlePos, bottleMouth;   // bottlePos: local rest; bottleMouth: top centre in the bottle's rest frame (world units)
        Quaternion bottleRot;
        float bottleHeight;
        bool bottleMoved, built;
        Transform stream;
        MaterialPropertyBlock block;

        void Build()
        {
            if (built) return;
            built = true;
            int n = GlassCount;
            fill = new float[n];
            liquidScale = new Vector3[n];
            glassPos = new Vector3[n];
            glassRot = new Quaternion[n];
            glassHeight = new float[n];
            glassRim = new Vector3[n];
            glassMoved = new bool[n];
            for (int i = 0; i < n; i++)
            {
                var g = Glass(i);
                var l = glassLiquid[i];
                if (g)
                {
                    glassPos[i] = g.localPosition;
                    glassRot[i] = g.localRotation;
                    var b = Bounds(g);
                    glassHeight[i] = b.size.y > 0.01f ? b.size.y : 0.1f;
                    glassRim[i] = Quaternion.Inverse(g.rotation) * (new Vector3(b.center.x, b.min.y + glassHeight[i], b.center.z) - g.position);
                    // The liquid rides along with the glass when it is lifted.
                    if (l && l.parent != g) l.SetParent(g, true);
                }
                if (l) liquidScale[i] = l.localScale;
            }
            if (bottle)
            {
                var t = bottle.transform;
                bottlePos = t.localPosition;
                bottleRot = t.localRotation;
                bool was = bottle.activeSelf;
                if (!was) bottle.SetActive(true);
                var b = Bounds(t);
                if (!was) bottle.SetActive(false);
                bottleHeight = b.size.y > 0.01f ? b.size.y : 0.3f;
                bottleMouth = Quaternion.Inverse(t.rotation) * (new Vector3(b.center.x, b.max.y, b.center.z) - t.position);
            }
        }

        Transform Glass(int i) => glasses != null && i >= 0 && i < glasses.Length ? glasses[i] : null;

        static Bounds Bounds(Transform t)
        {
            var rs = t.GetComponentsInChildren<Renderer>(true);
            if (rs.Length == 0) return new Bounds(t.position, Vector3.zero);
            var b = rs[0].bounds;
            for (int i = 1; i < rs.Length; i++) b.Encapsulate(rs[i].bounds);
            return b;
        }

        static float Phase(double age, float seconds) => Mathf.Clamp01((float)(age / Mathf.Max(0.1f, seconds)));
        static float Ease(float a, float b, float t) => Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(a, b, t));

        void Update()
        {
            Build();
            if (fish != null)
                for (int i = 0; i < fish.Length; i++)
                    if (fish[i] && fish[i].activeSelf != Fish(i)) fish[i].SetActive(Fish(i));

            int pouring = PouringGlass();
            AnimateBottle(pouring);

            for (int i = 0; i < GlassCount; i++)
            {
                var l = glassLiquid[i];
                float target;
                if (Drinking(i))
                {
                    float t = Phase(DrinkAge(i), drinkSeconds);
                    target = 1f - Ease(0.34f, 0.74f, t);
                    fill[i] = target;
                    AnimateGlass(i, t);
                }
                else
                {
                    if (glassMoved[i]) RestGlass(i);
                    if (i == pouring)
                    {
                        float t = Phase(PourAge(i), pourSeconds);
                        fill[i] = Ease(0.38f, 0.72f, t);
                    }
                    else fill[i] = Mathf.MoveTowards(fill[i], GlassFull(i) ? 1f : 0f, Time.deltaTime * 1.4f);
                }
                if (!l) continue;
                bool show = fill[i] > 0.01f;
                if (l.gameObject.activeSelf != show) { l.gameObject.SetActive(show); if (show) Tint(l); }
                if (show) l.localScale = Vector3.Scale(liquidScale[i], new Vector3(1f, Mathf.Max(0.02f, fill[i]), 1f));
            }
        }

        // ------------------------------------------------------------------ bottle: lift, tilt over the glass, back

        void AnimateBottle(int glass)
        {
            if (!bottle) return;
            var t = bottle.transform;
            bool show = bottleLeft > 0 || glass >= 0;
            if (bottle.activeSelf != show) bottle.SetActive(show);
            var g = Glass(glass);
            if (glass < 0 || !g)
            {
                if (bottleMoved) { t.localPosition = bottlePos; t.localRotation = bottleRot; bottleMoved = false; }
                Stream(false, default, default);
                return;
            }
            bottleMoved = true;
            float k = Phase(PourAge(glass), pourSeconds);
            // Rest pose in world space.
            var parent = t.parent;
            Vector3 p0 = parent ? parent.TransformPoint(bottlePos) : bottlePos;
            Quaternion r0 = parent ? parent.rotation * bottleRot : bottleRot;

            Vector3 rim = g.position + g.rotation * glassRim[glass];
            Vector3 d = rim - p0; d.y = 0f;
            d = d.sqrMagnitude > 1e-4f ? d.normalized : transform.forward;
            float move = Ease(0f, 0.24f, k) * (1f - Ease(0.8f, 1f, k));
            float tilt = Ease(0.2f, 0.42f, k) * (1f - Ease(0.66f, 0.84f, k));
            Quaternion r = Quaternion.AngleAxis(tilt * 112f, Vector3.Cross(Vector3.up, d)) * r0;
            // The mouth goes just above the rim; standing (no tilt) it waits beside the glass, a little raised.
            Vector3 mouth = rim + Vector3.up * 0.05f + (-d * 0.12f + Vector3.up * (bottleHeight * 0.55f)) * (1f - tilt);
            Vector3 p = mouth - r * bottleMouth;
            t.SetPositionAndRotation(Vector3.Lerp(p0, p, move), Quaternion.Slerp(r0, r, move));

            // A thin stream from the mouth into the glass while it pours.
            bool flowing = k > 0.36f && k < 0.7f;
            Stream(flowing, t.position + t.rotation * bottleMouth, rim - Vector3.up * glassHeight[glass] * (1f - Mathf.Max(0.1f, fill[glass] * 0.8f)));
        }

        void Stream(bool on, Vector3 from, Vector3 to)
        {
            if (!on)
            {
                if (stream && stream.gameObject.activeSelf) stream.gameObject.SetActive(false);
                return;
            }
            if (!stream)
            {
                var go = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                go.name = "PourStream (runtime)";
                Destroy(go.GetComponent<Collider>());
                var r = go.GetComponent<MeshRenderer>();
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                var src = glassLiquid != null ? System.Array.Find(glassLiquid, l => l) : null;
                var srcR = src ? src.GetComponentInChildren<Renderer>(true) : null;
                if (srcR) r.sharedMaterial = srcR.sharedMaterial;
                stream = go.transform;
                stream.SetParent(transform, true);
                Tint(stream);
            }
            if (!stream.gameObject.activeSelf) stream.gameObject.SetActive(true);
            Vector3 v = to - from;
            float len = v.magnitude;
            if (len < 0.005f) { stream.gameObject.SetActive(false); return; }
            stream.position = from + v * 0.5f;
            stream.rotation = Quaternion.FromToRotation(Vector3.up, v / len);
            float wob = 0.009f + Mathf.Sin(Time.time * 40f) * 0.0015f;
            stream.localScale = new Vector3(wob, len * 0.5f, wob);
        }

        // ------------------------------------------------------------------ glass: to the drinker's mouth and back

        void AnimateGlass(int i, float k)
        {
            var g = Glass(i);
            if (!g) return;
            var who = Drinker(i);
            if (who == null || who.cameraRoot == null) return;
            glassMoved[i] = true;
            var parent = g.parent;
            Vector3 p0 = parent ? parent.TransformPoint(glassPos[i]) : glassPos[i];
            Quaternion r0 = parent ? parent.rotation * glassRot[i] : glassRot[i];

            var head = who.cameraRoot;
            Vector3 f = head.forward; f.y = 0f;
            f = f.sqrMagnitude > 1e-4f ? f.normalized : who.transform.forward;
            // Just in front of the mouth (a bit lower and further for the drinker's own camera, so it stays in view).
            bool mine = who.isLocalPlayer;
            Vector3 mouth = head.position - Vector3.up * (mine ? 0.16f : 0.12f) + f * (mine ? 0.24f : 0.12f);
            float move = Ease(0f, 0.3f, k) * (1f - Ease(0.78f, 1f, k));
            float tilt = Ease(0.28f, 0.5f, k) * (1f - Ease(0.7f, 0.86f, k));
            // The rim tips towards the face.
            Quaternion r = Quaternion.AngleAxis(tilt * 72f, Vector3.Cross(Vector3.up, -f)) * r0;
            Vector3 p = mouth - r * glassRim[i];
            g.SetPositionAndRotation(Vector3.Lerp(p0, p, move), Quaternion.Slerp(r0, r, move));
        }

        void RestGlass(int i)
        {
            var g = Glass(i);
            glassMoved[i] = false;
            if (!g) return;
            g.localPosition = glassPos[i];
            g.localRotation = glassRot[i];
        }

        Player.NetworkPlayer Drinker(int i)
        {
            if (i < 0 || i >= drinker.Count || drinker[i] == 0) return null;
            var spawned = isServer ? NetworkServer.spawned : NetworkClient.spawned;
            return spawned.TryGetValue(drinker[i], out var id) && id != null ? id.GetComponent<Player.NetworkPlayer>() : null;
        }

        void Tint(Transform liquid)
        {
            if (drink == null) return;
            block ??= new MaterialPropertyBlock();
            foreach (var r in liquid.GetComponentsInChildren<Renderer>(true))
            {
                r.GetPropertyBlock(block);
                block.SetColor(BaseColor, drink.liquidColor);
                r.SetPropertyBlock(block);
            }
        }
    }
}
