using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using Vineyard.Bar;
using Vineyard.Drinks;
using Vineyard.Recipes;
using Vineyard.Winery;

namespace Vineyard.EditorTools
{
    /// <summary>Recipes section of the play-mode test: the recipe data, the market stall, the mixer, cocktails in the bucket and at the bar, the recipe book.</summary>
    public static partial class WineryLoopTest
    {
        static readonly MethodInfo SipM = typeof(PlayerDrunk).GetMethod("CmdSipWine", BindingFlags.Instance | BindingFlags.NonPublic);

        /// <summary>A spot to stand at, <paramref name="dist"/> m in front of a part (towards the side players come from).</summary>
        static Vector3 FrontOf(WineryInteractable it, Vector3 outward, float dist)
        {
            var p = Center(it) + outward * dist;
            p.y = Ground(p);
            return p;
        }

        static IEnumerable<float> RecipeChecks()
        {
            Log("\n== Recipes — the book");
            var all = Drink.All;
            Check("Ten recipes in Resources/Drinks", all.Length == 10, string.Join(", ", all.Select(d => d.displayName)));
            var sotb = Drink.Load("SexOnTheBeach");
            var wine = Drink.Wine;
            Check("Wine.prefab is Donkey Killer (press → ferment, red grapes)", wine && wine.displayName == "Donkey Killer" && wine.ChainText == "Press → Ferment" && wine.IngredientsText == "Red Grapes",
                  wine ? $"{wine.displayName}: {wine.IngredientsText} / {wine.ChainText}" : "missing");
            Check("Raki.prefab is Fisherman's Tears (… → distill)", Drink.Raki && Drink.Raki.displayName == "Fisherman's Tears" && Drink.Raki.steps.Last() == RecipeStep.Distill);
            Check("Sex on the Beach: vodka + peach liqueur + juice, mixed", sotb && sotb.IsMixed && sotb.ingredients.Length == 3);
            var makeable = all.Where(d => d.CanBeMade).Select(d => d.Id).OrderBy(x => x).ToList();
            Check("Makeable today: Donkey Killer and Sex on the Beach only", makeable.SequenceEqual(new[] { "SexOnTheBeach", "Wine" }), string.Join(", ", makeable));
            var choir = Drink.Load("MidnightChoir");
            Check("Midnight Choir differs from Golden Harvest by roasting", choir && choir.steps.Contains(RecipeStep.Roast) && !Drink.Load("GoldenHarvest").steps.Contains(RecipeStep.Roast));

            Log("\n== Recipes — market stall and mixer");
            var stall = Object.FindFirstObjectByType<MarketStall>();
            var mixer = Object.FindFirstObjectByType<MixerController>();
            var bottle = Object.FindFirstObjectByType<GiantWineBottleController>();
            Check("Market stall and mixer spawned", stall && mixer && bottle, $"stall={(bool)stall} mixer={(bool)mixer}");
            if (!stall || !mixer || !bottle) yield break;
            double moneyKeep = bottle.Money;
            BottleMoneyF.SetValue(bottle, 100.0);
            bucket.ServerEmpty();
            yield return 1.3f;

            Vector3 stallOut = stall.transform.forward; stallOut.y = 0f; stallOut.Normalize();
            var funnel = mixer.Find(InteractionPart.MixerInput, 0);
            var crank = mixer.Find(InteractionPart.MixerCrank, 0);
            var tap = mixer.Find(InteractionPart.MixerOutput, 0);
            // The mixer model faces the players' side: its forward (set by Setup Recipes).
            Vector3 mixFwd = funnel ? funnel.transform.parent.forward : Vector3.forward;
            mixFwd.y = 0f; mixFwd.Normalize();

            // Buy and pour the three ingredients.
            for (int i = 0; i < 3; i++)
            {
                var goods = stall.Find(InteractionPart.MarketBuy, i);
                var t = stall.Good(i);
                double m0 = bottle.Money;
                foreach (var w in Click($"Market: buy {t}", FrontOf(goods, stallOut, 1.3f), goods, true)) yield return w;
                Check($"Bucket holds 10 L {t}", bucket.Type == t && bucket.Amount == 10, B());
                Check($"Paid {stall.Price(i) * 10} for it", System.Math.Abs((m0 - bottle.Money) - stall.Price(i) * 10) < 1e-3, $"{m0} -> {bottle.Money}");
                if (i == 1)
                {
                    foreach (var w in Click("Mixer crank with two ingredients: no recipe yet", FrontOf(crank, mixFwd, 1.2f), crank, false)) yield return w;
                }
                foreach (var w in Click($"Mixer funnel: pour {t}", FrontOf(funnel, mixFwd, 1.2f), funnel, true)) yield return w;
                yield return 0.25f;
                if (i == 0) PlayerShot("rec_a0_pouring_vodka");   // the stream should land in the funnel
                yield return 1.15f;   // the pour animation
                Check($"Mixer has 10 L {t}", mixer.Litres(t) == 10, $"{mixer.Litres(t)} L, bucket {B()}");
                yield return 1.2f;    // the level rises
                var lr = mixer.liquidRenderer;
                if (lr && mixer.liquidMin && mixer.liquidMax)
                {
                    float want = (i + 1) / 3f;
                    Check($"Mixer liquid level at the {(i + 1) * 10} L mark", Mathf.Abs(mixer.ShownLevel - want) < 0.02f && lr.gameObject.activeInHierarchy, $"shown {mixer.ShownLevel:F2}, want {want:F2}");
                    if (lr is SkinnedMeshRenderer sk && sk.sharedMesh && sk.sharedMesh.GetBlendShapeIndex(mixer.fillShape) >= 0)
                        Check("Mixer liquid follows the Fill blend shape", Mathf.Abs(sk.GetBlendShapeWeight(sk.sharedMesh.GetBlendShapeIndex(mixer.fillShape)) - want * 100f) < 2f,
                              $"weight {sk.GetBlendShapeWeight(sk.sharedMesh.GetBlendShapeIndex(mixer.fillShape)):F1}");
                    var vc = mixer.axle ? mixer.axle.GetComponent<Renderer>().bounds : lr.bounds;
                    Shot($"rec_a{i + 1}_vessel_{(i + 1) * 10}L", vc.center + mixFwd * 0.55f + Vector3.up * (vc.extents.y + 0.9f), vc.center, 50f);
                }
                else Check("Mixer liquid and its level marks (LiquidLevel_Min / Max)", false, $"renderer {(bool)lr} min {(bool)mixer.liquidMin} max {(bool)mixer.liquidMax}");
            }
            Check("Mixer recognises Sex on the Beach (30 L)", mixer.Match() == sotb && mixer.BatchLitres(sotb) == 30, mixer.Match() ? mixer.Match().displayName : "no match");
            Shot("rec_a_mixer_full", Center(crank) + mixFwd * 2.2f + Vector3.up * 0.7f, Center(crank), 50f);

            foreach (var w in Click("Mixer crank: mix", FrontOf(crank, mixFwd, 1.2f), crank, true)) yield return w;
            Check("Mixing started", mixer.State == MixerController.MixState.Mixing && mixer.Total == 0, $"{mixer.State}, left {mixer.Total} L");
            float crank0 = mixer.crank ? mixer.crank.parent.localEulerAngles.magnitude : 0f;
            yield return 1.2f;
            PlayerShot("rec_b_mixing_player");
            Check("The crank turns while mixing", mixer.crank && Mathf.Abs(mixer.crank.parent.localEulerAngles.magnitude - crank0) > 1f);
            foreach (var w in Wait(() => mixer.State == MixerController.MixState.Ready, mixer.mixDuration + 3f)) yield return w;
            Check("Mixed: 30 L ready", mixer.State == MixerController.MixState.Ready && mixer.ProductLitres == 30 && mixer.Product == sotb, $"{mixer.State} {mixer.ProductLitres} L");

            foreach (var w in Click("Mixer tap: draw the cocktail", FrontOf(tap, mixFwd, 1.2f), tap, true)) yield return w;
            Check("Bucket holds 10 L Sex on the Beach", bucket.Type == ResourceType.Cocktail && bucket.Amount == 10 && bucket.DrinkId == "SexOnTheBeach" && bucket.ContentsLabel == "Sex on the Beach",
                  $"{B()} '{bucket.DrinkId}' '{bucket.ContentsLabel}'");
            Check("20 L left in the mixer", mixer.ProductLitres == 20, $"{mixer.ProductLitres}");
            PlayerShot("rec_c_bucket_cocktail");

            // Drink a sip of it.
            var drunk = player.GetComponent<PlayerDrunk>();
            float d0 = drunk.Drunk;
            yield return 1.2f;
            SipM.Invoke(drunk, null);
            yield return 0.4f;
            Check("[F] sips the cocktail: drunker, 9 L left", drunk.Drunk > d0 && bucket.Amount == 9, $"drunk {d0:F1} -> {drunk.Drunk:F1}, {B()}");

            // Put the bucket down and pick it up: it stays Sex on the Beach.
            Vector3 here = player.transform.position + player.transform.forward * 1f;
            here.y = Ground(here);
            bucket.ServerTakeBucket(out var bt, out int bn, out int bc, out string bd);
            var wb = WorldBucket.ServerSpawn(here, 0f, bt, bn, bc, bd);
            yield return 0.3f;
            var pick = wb ? wb.Find(InteractionPart.BucketPickup, 0) ?? wb.GetComponentInChildren<WineryInteractable>() : null;
            if (pick) foreach (var w in Click("Ground bucket: pick the cocktail up again", here - player.transform.forward * 1.2f, pick, true)) yield return w;
            Check("Picked up: still 9 L Sex on the Beach", bucket.Type == ResourceType.Cocktail && bucket.Amount == 9 && bucket.DrinkId == "SexOnTheBeach", $"{B()} '{bucket.DrinkId}'");

            // Sell it at the meyhane.
            var bar = Object.FindFirstObjectByType<BarController>();
            if (bar)
            {
                var counter = bar.interactables.FirstOrDefault(i => i && i.part == InteractionPart.BarStock);
                Vector3 inward = bar.doorOutside ? bar.doorOutside.forward : Vector3.forward;
                Vector3 feet = counter ? Center(counter) - Vector3.ProjectOnPlane(Center(counter) - bar.doorInside.position, Vector3.up).normalized * 1.3f : bar.doorInside.position;
                feet.y = bar.doorInside ? bar.doorInside.position.y : Ground(feet);
                if (counter) foreach (var w in Click("Meyhane: give the bartender the cocktail", feet, counter, true)) yield return w;
                Check("The bar stocks the cocktail", bar.Cocktails == 9 && bar.Cocktail == sotb && bucket.Amount == 0, $"bar {bar.Cocktails} L, {B()}");
                Check("A cocktail pays its own price", bar.CocktailPricePerLitre > bar.PricePerLitre, $"{bar.CocktailPricePerLitre} vs wine {bar.PricePerLitre}");
            }
            else Check("Meyhane in the scene", false);

            // A mix with no recipe drains at the tap.
            for (int k = 0; k < 2; k++)
            {
                bucket.ServerEmpty();
                yield return 1.3f;
                foreach (var w in Click("Mixer tap: draw the rest", FrontOf(tap, mixFwd, 1.2f), tap, true)) yield return w;
            }
            Check("Mixer emptied", mixer.ProductLitres == 0 && mixer.State == MixerController.MixState.Idle, $"{mixer.State} {mixer.ProductLitres}");
            bucket.ServerEmpty();
            yield return 1.3f;
            var vodka = stall.Find(InteractionPart.MarketBuy, 0);
            foreach (var w in Click("Market: vodka again", FrontOf(vodka, stallOut, 1.3f), vodka, true)) yield return w;
            foreach (var w in Click("Mixer funnel: vodka alone", FrontOf(funnel, mixFwd, 1.2f), funnel, true)) yield return w;
            yield return 1.4f;
            foreach (var w in Click("Mixer tap: drain a mix no recipe uses", FrontOf(tap, mixFwd, 1.2f), tap, true)) yield return w;
            Check("Drained", mixer.Total == 0, $"{mixer.Total} L");

            // Not enough money.
            BottleMoneyF.SetValue(bottle, 0.0);
            yield return 0.2f;
            foreach (var w in Click("Market with no money: blocked", FrontOf(vodka, stallOut, 1.3f), vodka, false)) yield return w;

            // The recipe book.
            var book = player.GetComponent<RecipeBookPanel>();
            Check("Recipe book on the local player", book != null);
            if (book)
            {
                book.SetOpen(true);
                yield return 0.6f;
                ScreenCapture.CaptureScreenshot(ShotDir + "/rec_d_recipe_book_gameview.png");
                yield return 0.5f;
                book.SetOpen(false);
            }
            var post = stall.transform.parent ? stall.transform.parent.GetComponentsInChildren<BoxCollider>().FirstOrDefault(b => b.name.StartsWith("Solid_FrontPost")) : null;
            Check("Awning posts are solid", post != null, post ? post.name : "none");
            if (post) Shot("rec_f_awning_post", post.bounds.center + stallOut * 1.6f + Vector3.Cross(Vector3.up, stallOut) * 1.2f + Vector3.up * 0.3f, post.bounds.center, 55f);
            Shot("rec_e_corner", (stall.transform.position + Center(crank)) / 2f + stallOut * 7f + Vector3.up * 3f, (stall.transform.position + Center(crank)) / 2f + Vector3.up * 0.7f, 55f);
            BottleMoneyF.SetValue(bottle, moneyKeep);
        }
    }
}
