using System.Linq;
using System.Text;
using Mirror;
using UnityEngine;
using Vineyard.Drinks;
using Vineyard.Winery;

namespace Vineyard.Recipes
{
    /// <summary>
    /// The mixer (AlcoholMixer.fbx): pour cocktail ingredients into the funnel, turn the crank, draw the cocktail
    /// from the tap into a bucket. The ingredients that are in decide the drink: the first mixed recipe
    /// (<see cref="Drink.IsMixed"/>) whose ingredients are exactly the ones in the vessel. Equal parts: one litre of
    /// each ingredient makes one litre per ingredient (1 vodka + 1 peach liqueur + 1 juice = 3 L Sex on the Beach);
    /// whatever is left over stays in the vessel for the next round.
    ///
    /// Parts: <see cref="InteractionPart.MixerInput"/> (funnel), <see cref="InteractionPart.MixerCrank"/>,
    /// <see cref="InteractionPart.MixerOutput"/> (tap; also drains a mix no recipe uses).
    /// Built by Tools > Vineyard > Setup Recipes (Village/Recipes).
    /// </summary>
    public class MixerController : WineryStation
    {
        public enum MixState : byte { Idle, Mixing, Ready }

        /// <summary>One ingredient in the vessel.</summary>
        public struct Slot
        {
            public ResourceType type;
            public int litres;
        }

        [Header("Tuning")]
        [Tooltip("Litres of ingredients the vessel holds.")]
        [SyncVar] public int capacity = 30;
        [Tooltip("Seconds of cranking per batch.")]
        [SyncVar] public float mixDuration = 4f;

        [Header("Moving parts (from the AlcoholMixer model)")]
        public Transform crank;        // Mixer_Crank
        public Transform agitator;     // Mixer_Agitator
        public Transform vessel;       // Mixer_Vessel (wobbles while mixing)
        public Transform liquid;       // Mixer_Liquid (rises with the contents)
        public Renderer liquidRenderer;
        [Tooltip("The crank and the agitator turn round the vertical line through this part's centre (the vessel).")]
        public Transform axle;
        [Tooltip("Liquid surface when empty / full: the model's LiquidLevel_Min / LiquidLevel_Max empties (found by name when left empty).")]
        public Transform liquidMin, liquidMax;
        [Tooltip("Where poured ingredients land: the model's PourTarget empty (found by name when left empty).")]
        public Transform pourTarget;
        [Tooltip("Blend shape on Mixer_Liquid that raises and widens the surface from the empty mark (0) to the full mark (100).")]
        public string fillShape = "Fill";
        public float crankTurnsPerSecond = 1.2f;

        readonly SyncList<Slot> slots = new SyncList<Slot>();
        [SyncVar] MixState state;
        [SyncVar] double mixStart = -999;
        [SyncVar] string product = "";
        [SyncVar] int productLitres;

        public MixState State => state;
        public int ProductLitres => productLitres;
        public Drink Product => string.IsNullOrEmpty(product) ? null : Drink.Load(product);
        public int Total { get { int n = 0; foreach (var s in slots) n += s.litres; return n; } }
        public int Litres(ResourceType t) { foreach (var s in slots) if (s.type == t) return s.litres; return 0; }
        public float MixProgress => state == MixState.Mixing ? Mathf.Clamp01((float)((Now - mixStart) / Mathf.Max(0.1f, mixDuration))) : state == MixState.Ready ? 1f : 0f;

        // ------------------------------------------------------------------ recipes

        /// <summary>Something some mixed recipe uses.</summary>
        public static bool IsIngredient(ResourceType t) => Drink.All.Any(d => d.IsMixed && d.ingredients != null && d.ingredients.Contains(t));

        /// <summary>The mixed recipe whose ingredients are exactly what is in the vessel, or null.</summary>
        public Drink Match()
        {
            var inside = slots.Where(s => s.litres > 0).Select(s => s.type).Distinct().ToList();
            if (inside.Count == 0) return null;
            foreach (var d in Drink.All)
            {
                if (!d.IsMixed || d.ingredients == null || d.ingredients.Length == 0) continue;
                var need = d.ingredients.Distinct().ToList();
                if (need.Count == inside.Count && need.All(inside.Contains)) return d;
            }
            return null;
        }

        /// <summary>Litres one crank makes of <paramref name="d"/> from what is in: equal parts of each ingredient.</summary>
        public int BatchLitres(Drink d)
        {
            if (d == null) return 0;
            var need = d.ingredients.Distinct().ToList();
            int parts = need.Min(Litres);
            return parts * need.Count;
        }

        string ContentsText
        {
            get
            {
                if (slots.Count == 0) return "Empty";
                var sb = new StringBuilder();
                foreach (var s in slots)
                {
                    if (s.litres <= 0) continue;
                    if (sb.Length > 0) sb.Append(" · ");
                    sb.Append(s.type.Amount(s.litres));
                }
                return sb.Length > 0 ? sb.ToString() : "Empty";
            }
        }

        string Status
        {
            get
            {
                string mix = ContentsText;
                if (state == MixState.Ready && Product != null)
                    return $"{productLitres} L {Product.displayName} ready" + (Total > 0 ? $" · {mix}" : "");
                return $"{mix} · {Total} / {capacity} L";
            }
        }

        /// <summary>"Sex on the Beach: Vodka + Peach Liqueur + Fruit Juice" for every mixed recipe.</summary>
        static string RecipesHint => string.Join("  |  ", Drink.All.Where(d => d.IsMixed).Select(d => $"{d.displayName}: {d.IngredientsText}"));

        // ------------------------------------------------------------------ prompts (client)

        public override InteractionPrompt GetPrompt(WineryInteractable target, PlayerBucket bucket)
        {
            const string title = "Mixer";
            float prog = state == MixState.Idle ? -1f : MixProgress;
            if (target == null || bucket == null) return Blocked(title, Status, "", prog);
            switch (target.part)
            {
                case InteractionPart.MixerInput:
                {
                    if (state == MixState.Mixing) return Blocked(title, Status, "Mixing...", prog);
                    var t = bucket.Type;
                    if (t == ResourceType.Empty) return Blocked(title, Status, BringHint(bucket, "cocktail ingredients"), prog);
                    if (!IsIngredient(t)) return Blocked(title, Status, $"No cocktail uses {t.Label()} — {RecipesHint}", prog);
                    int space = capacity - Total;
                    if (space <= 0) return Blocked(title, Status, "The mixer is full — turn the crank", prog);
                    int n = Mathf.Min(space, bucket.Amount);
                    return Action(title, Status, $"Pour in {t.Amount(n)}", prog);
                }
                case InteractionPart.MixerCrank:
                {
                    if (state == MixState.Mixing) return Blocked(title, Status, "Mixing...", prog);
                    if (state == MixState.Ready) return Blocked(title, Status, $"Draw the {Product?.displayName ?? "cocktail"} from the tap first", prog);
                    if (Total <= 0) return Blocked(title, Status, $"Pour the ingredients into the funnel — {RecipesHint}", prog);
                    var d = Match();
                    if (d == null) return Blocked(title, Status, $"No recipe for this mix — drain it at the tap. {RecipesHint}", prog);
                    int out1 = BatchLitres(d);
                    if (out1 <= 0) return Blocked(title, Status, $"{d.displayName} needs {d.IngredientsText}, equal parts", prog);
                    return Action(title, Status, $"Turn the crank — {out1} L {d.displayName}", prog);
                }
                case InteractionPart.MixerOutput:
                {
                    if (state == MixState.Mixing) return Blocked(title, Status, "Mixing...", prog);
                    if (state == MixState.Ready && productLitres > 0)
                    {
                        string why = CannotReceive(bucket, ResourceType.Cocktail);
                        if (why == null && !bucket.CanHold(ResourceType.Cocktail, product)) why = HoldsOther(bucket);
                        if (why != null) return Blocked(title, Status, why, prog);
                        int n = Mathf.Min(bucket.Free, productLitres);
                        return Action(title, Status, $"Draw {n} L {Product?.displayName ?? "Cocktail"}", prog);
                    }
                    if (Total > 0 && Match() == null) return Action(title, Status, "Drain the mixer (the mix is lost)", prog);
                    return Blocked(title, Status, Total > 0 ? "Turn the crank first" : "Nothing to draw", prog);
                }
            }
            return Blocked(title, Status, "", prog);
        }

        // ------------------------------------------------------------------ host

        [Server]
        public override string ServerInteract(WineryInteractable target, PlayerBucket bucket, out bool success, out string floatText)
        {
            success = false; floatText = null;
            if (bucket == null) return null;
            switch (target.part)
            {
                case InteractionPart.MixerInput:
                {
                    if (state == MixState.Mixing) return "Mixing...";
                    var t = bucket.Type;
                    if (t == ResourceType.Empty) return "Your bucket is empty";
                    if (!IsIngredient(t)) return "No cocktail uses that";
                    int space = capacity - Total;
                    if (space <= 0) return "Machine Full";
                    int n = bucket.ServerRemove(t, space);
                    if (n <= 0) return null;
                    Add(t, n);
                    success = true;
                    floatText = $"-{t.Amount(n)}";
                    var d = Match();
                    return d != null && BatchLitres(d) > 0 ? $"Poured {t.Amount(n)} — ready to mix {d.displayName}" : $"Poured {t.Amount(n)}";
                }
                case InteractionPart.MixerCrank:
                {
                    if (state != MixState.Idle) return state == MixState.Mixing ? "Mixing..." : "Draw the cocktail first";
                    var d = Match();
                    if (d == null) return "No recipe for this mix";
                    int litres = BatchLitres(d);
                    if (litres <= 0) return $"{d.displayName} needs equal parts";
                    int parts = litres / d.ingredients.Distinct().Count();
                    foreach (var t in d.ingredients.Distinct()) Add(t, -parts);
                    product = d.Id;
                    productLitres = litres;
                    mixStart = Now;
                    state = MixState.Mixing;
                    success = true;
                    return $"Mixing {litres} L {d.displayName}...";
                }
                case InteractionPart.MixerOutput:
                {
                    if (state == MixState.Mixing) return "Mixing...";
                    if (state == MixState.Ready && productLitres > 0)
                    {
                        if (!bucket.HasBucket) return "No bucket — pick one up";
                        if (!bucket.CanHold(ResourceType.Cocktail, product)) return "Wrong Resource Type";
                        int n = bucket.ServerAdd(ResourceType.Cocktail, productLitres, product);
                        if (n <= 0) return "Bucket Full";
                        productLitres -= n;
                        string name = Product?.displayName ?? "Cocktail";
                        if (productLitres <= 0) { productLitres = 0; product = ""; state = MixState.Idle; }
                        success = true;
                        floatText = $"+{n} L {name}";
                        return productLitres > 0 ? $"Drew {n} L {name} — {productLitres} L left" : $"Drew {n} L {name}";
                    }
                    if (Total > 0 && Match() == null)
                    {
                        int lost = Total;
                        slots.Clear();
                        success = true;
                        return $"Drained {lost} L";
                    }
                    return "Nothing to draw";
                }
            }
            return null;
        }

        [Server]
        void Add(ResourceType t, int litres)
        {
            for (int i = 0; i < slots.Count; i++)
            {
                if (slots[i].type != t) continue;
                int n = slots[i].litres + litres;
                if (n <= 0) slots.RemoveAt(i);
                else slots[i] = new Slot { type = t, litres = n };
                return;
            }
            if (litres > 0) slots.Add(new Slot { type = t, litres = litres });
        }

        public override void OnStartServer()
        {
            slots.Clear();
            state = MixState.Idle;
        }

        // ------------------------------------------------------------------ host clock + visuals (everyone)

        Transform crankPivot, agitatorPivot, liquidPivot;
        Vector3 vesselRestPos, liquidPivotRest;
        float liquidRestTop, levelMinY, levelMaxY;
        SkinnedMeshRenderer liquidSkin;
        int fillIndex = -1;
        float shownFill = -1f;
        MaterialPropertyBlock block;
        static readonly int BaseColor = Shader.PropertyToID("_BaseColor");

        /// <summary>A part of the mixer model by name, searched from the liquid / crank upward (the model is not under this station).</summary>
        Transform ModelPart(string name)
        {
            var from = liquid ? liquid : crank ? crank : agitator;
            for (var p = from ? from.parent : null; p != null; p = p.parent)
            {
                foreach (var t in p.GetComponentsInChildren<Transform>(true))
                    if (t.name == name) return t;
                if (p.name == "AlcoholMixer") break;   // the model's holder (Setup Recipes)
            }
            return null;
        }

        void Start()
        {
            Vector3 OnAxle(Transform t)
            {
                var c = RendererBounds(t).center;
                if (axle) { var a = RendererBounds(axle).center; c.x = a.x; c.z = a.z; }
                return c;
            }
            if (crank) crankPivot = MakePivot(crank, OnAxle(crank), "CrankPivot");
            if (agitator) agitatorPivot = MakePivot(agitator, OnAxle(agitator), "AgitatorPivot");
            if (!liquidMin) liquidMin = ModelPart("LiquidLevel_Min");
            if (!liquidMax) liquidMax = ModelPart("LiquidLevel_Max");
            if (!pourTarget) pourTarget = ModelPart("PourTarget");
            if (liquid)
            {
                if (!liquidRenderer) liquidRenderer = liquid.GetComponentInChildren<Renderer>(true);
                liquidSkin = liquidRenderer as SkinnedMeshRenderer;
                if (liquidSkin && liquidSkin.sharedMesh)
                {
                    fillIndex = liquidSkin.sharedMesh.GetBlendShapeIndex(fillShape);
                    liquidSkin.updateWhenOffscreen = true;   // the bounds follow the blend shape
                }
                if (fillIndex < 0)
                {
                    // No blend shape: lift the whole surface between the level marks instead.
                    var b = RendererBounds(liquid);
                    liquidPivot = MakePivot(liquid, OnAxle(liquid), "LiquidPivot");
                    liquidPivotRest = liquidPivot.position;
                    liquidRestTop = b.max.y;
                    levelMinY = liquidMin ? liquidMin.position.y : b.min.y;
                    levelMaxY = liquidMax ? liquidMax.position.y : b.max.y + b.size.x * 0.4f;
                }
            }
            if (vessel) vesselRestPos = vessel.localPosition;
        }

        /// <summary>0..1: how full the vessel looks (what is in plus the mixed batch).</summary>
        float FillTarget => capacity > 0 ? Mathf.Clamp01((Total + productLitres) / (float)capacity) : 0f;

        /// <summary>0 = the empty mark, 1 = the full mark (what the liquid shows now).</summary>
        public float ShownLevel => Mathf.Max(0f, shownFill);

        void Update()
        {
            if (isServer && state == MixState.Mixing && Now - mixStart >= mixDuration) state = MixState.Ready;

            bool mixing = state == MixState.Mixing;
            float dt = Time.deltaTime;
            if (mixing)
            {
                float spin = 360f * crankTurnsPerSecond * dt;
                if (crankPivot) crankPivot.Rotate(Vector3.up, spin, Space.World);
                if (agitatorPivot) agitatorPivot.Rotate(Vector3.up, spin, Space.World);   // geared to the crank
            }
            if (vessel)
            {
                float t = Time.time * 23f;
                vessel.localPosition = vesselRestPos + (mixing ? new Vector3(Mathf.Sin(t), 0f, Mathf.Cos(t * 1.3f)) * 0.004f : Vector3.zero);
            }

            if (liquid)
            {
                float target = FillTarget;
                if (shownFill < 0f) shownFill = target;                // joining players see the level at once
                else if (!VisualsHeld) shownFill = Mathf.MoveTowards(shownFill, target, dt * 0.6f);
                bool show = shownFill > 0.005f;
                if (liquid.gameObject.activeSelf != show) liquid.gameObject.SetActive(show);
                if (show)
                {
                    float slosh = mixing ? Mathf.Sin(Time.time * 9f) * 0.008f : 0f;   // the agitator stirs it
                    if (fillIndex >= 0)
                        liquidSkin.SetBlendShapeWeight(fillIndex, Mathf.Clamp01(shownFill + slosh) * 100f);
                    else if (liquidPivot)
                        liquidPivot.position = liquidPivotRest + Vector3.up * (Mathf.Lerp(levelMinY, levelMaxY, shownFill + slosh) - liquidRestTop);
                }
                if (liquidRenderer)
                {
                    block ??= new MaterialPropertyBlock();
                    block.SetColor(BaseColor, LiquidColor());
                    liquidRenderer.SetPropertyBlock(block);
                }
            }
        }

        Color LiquidColor()
        {
            var p = Product;
            if (p != null && state != MixState.Idle) { var c = p.liquidColor; c.a = 1f; return c; }
            // Unmixed: the litre-weighted average of what is in.
            Color sum = Color.clear; int n = 0;
            foreach (var s in slots)
            {
                sum += IngredientColor(s.type) * s.litres;
                n += s.litres;
            }
            return n > 0 ? sum / n : new Color(0.9f, 0.9f, 0.9f, 1f);
        }

        static Color IngredientColor(ResourceType t)
        {
            switch (t)
            {
                case ResourceType.Vodka: return new Color(0.74f, 0.84f, 0.93f, 1f);   // clear spirit: a cool tint so it reads against copper
                case ResourceType.PeachLiqueur: return new Color(0.96f, 0.62f, 0.36f, 1f);
                case ResourceType.FruitJuice: return new Color(0.98f, 0.72f, 0.16f, 1f);
                default: return new Color(0.8f, 0.6f, 0.5f, 1f);
            }
        }

        /// <summary>Ingredients pour into the funnel.</summary>
        public override Vector3 PourPoint(WineryInteractable target)
        {
            if (target == null || target.part != InteractionPart.MixerInput) return base.PourPoint(target);
            if (!pourTarget) pourTarget = ModelPart("PourTarget");
            return pourTarget ? pourTarget.position : PourPointOf("Click_Funnel", target);
        }
    }
}
