using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using Vineyard.NPC;
using Vineyard.Winery;

namespace Vineyard.EditorTools
{
    /// <summary>Tavern section of the play-mode test: villagers buy wine at the tap, get drunk and get up to things.</summary>
    public static partial class WineryLoopTest
    {
        static readonly FieldInfo BottleWineF = typeof(GiantWineBottleController).GetField("wine", BindingFlags.Instance | BindingFlags.NonPublic);
        static readonly FieldInfo BottleMoneyF = typeof(GiantWineBottleController).GetField("money", BindingFlags.Instance | BindingFlags.NonPublic);

        static IEnumerable<float> TavernChecks()
        {
            Log("\n== Tavern — villagers buy wine at the tap");
            var bottle = Object.FindFirstObjectByType<GiantWineBottleController>();
            var tap = bottle ? bottle.Find(InteractionPart.BottleTap, 0) : null;
            Check("Bottle has a wine tap", tap != null);
            if (tap == null) yield break;

            Villager.ActivitiesEnabled = false;   // the test sends the drinkers itself
            double moneyKeep = bottle.Money;
            BottleWineF.SetValue(bottle, 20);
            BottleMoneyF.SetValue(bottle, 0.0);

            Vector3 tapPos = bottle.TapPoint;
            Vector3 outDir = Flat(tapPos - bottle.BodyCentre).normalized;
            Vector3 serveSpot = tapPos + outDir * 1.1f;
            serveSpot.y = NavMesh.SamplePosition(serveSpot, out var sh, 2f, NavMesh.AllAreas) ? sh.position.y : Ground(serveSpot);
            foreach (var w in Click("Tap: villagers buy here (not a player action)", serveSpot, tap, false)) yield return w;

            var walkers = Villager.All.Where(v => v && !v.stationary && v.Act == VillagerAct.Wander && v.GetComponent<NavMeshAgent>().isOnNavMesh)
                                      .OrderBy(v => Flat(v.transform.position - tapPos).magnitude).ToList();
            Check("Enough villagers to test with", walkers.Count >= 4, $"{walkers.Count}");
            if (walkers.Count < 4) { Restore(bottle, moneyKeep); yield break; }

            // ---- a villager buys wine
            var drinker = walkers[0];
            drinker.ServerSetDrunk(0f);
            float sipKeep = drinker.secondsPerLitre;
            drinker.secondsPerLitre = 1.2f;
            drinker.GetComponent<NavMeshAgent>().Warp(NavMesh.SamplePosition(tapPos + outDir * 5f, out var near, 4f, NavMesh.AllAreas) ? near.position : drinker.transform.position);
            int wine0 = bottle.Wine;
            Check("Thirsty villager heads for the tap", drinker.ServerGoForDrink() && drinker.Act == VillagerAct.ToTap, drinker.Act.ToString());
            foreach (var w in Wait(() => drinker.Act == VillagerAct.Drinking, 30f)) yield return w;
            Check("Reaches the tap and drinks", drinker.Act == VillagerAct.Drinking && Flat(drinker.transform.position - tapPos).magnitude < 4f,
                  $"act {drinker.Act}, {Flat(drinker.transform.position - tapPos).magnitude:F1} m from the tap");
            yield return 0.8f;
            var cup = drinker.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == "Cup (runtime)");
            Check("Cup in his hand while drinking", cup && cup.gameObject.activeInHierarchy);
            Vector3 cpos = drinker.transform.position;
            Shot("tav_c_drinking", cpos + drinker.transform.forward * 2.2f + drinker.transform.right * 0.8f + Vector3.up * 1.6f, cpos + Vector3.up * 1.3f, 45f);
            foreach (var w in Wait(() => drinker.Act == VillagerAct.Wander, 20f)) yield return w;
            int sold = wine0 - bottle.Wine;
            Check("Done drinking: back to wandering", drinker.Act == VillagerAct.Wander, drinker.Act.ToString());
            Check("He bought wine from the bottle", sold >= 1 && bottle.LitresSold >= sold, $"{wine0} -> {bottle.Wine} L, sold {bottle.LitresSold}");
            Check("The team is paid per litre", System.Math.Abs(bottle.Money - sold * (double)bottle.PricePerLitre) < 1e-4,
                  $"money {bottle.Money}, expected {sold * bottle.PricePerLitre}");
            Check("Wine in his blood", drinker.Litres > 0.5f, $"{drinker.Litres:F2} L");
            Check("Speech: şerefe (or hic)", drinker.Line == VillagerLine.Cheers || drinker.Line == VillagerLine.Hic, drinker.Line.ToString());
            Check("Cup put away", !cup || !cup.gameObject.activeInHierarchy);

            // ---- the bottle runs dry while he drinks
            var dry = walkers[1];
            dry.secondsPerLitre = 1.2f;
            dry.GetComponent<NavMeshAgent>().Warp(NavMesh.SamplePosition(tapPos + outDir * 3f, out near, 4f, NavMesh.AllAreas) ? near.position : dry.transform.position);
            Check("Second villager heads for the tap", dry.ServerGoForDrink(), dry.Act.ToString());
            foreach (var w in Wait(() => dry.Act == VillagerAct.Drinking, 30f)) yield return w;
            BottleWineF.SetValue(bottle, 0);
            foreach (var w in Wait(() => dry.Act == VillagerAct.Wander, 5f)) yield return w;
            Check("Empty bottle: he leaves complaining", dry.Act == VillagerAct.Wander && dry.Line == VillagerLine.NoWine, $"{dry.Act} {dry.Line}");
            drinker.secondsPerLitre = sipKeep;
            dry.secondsPerLitre = sipKeep;
            BottleWineF.SetValue(bottle, 20);

            // ---- drunk villagers
            Log("\n== Tavern — drunk villagers");
            var sleeper = walkers[2];
            sleeper.ServerSetDrunk(0.95f);
            Check("Wasted villager passes out", sleeper.ServerStartAntic(VillagerAct.PassedOut) && sleeper.Act == VillagerAct.PassedOut);
            Stand(sleeper.transform.position + sleeper.transform.right * 3f);
            yield return 2.5f;
            var model = sleeper.transform.GetChild(0);
            float up = Vector3.Dot(model.up, Vector3.up);
            Check("He lies on the ground (model tipped over)", up < 0.35f, $"model up·world up {up:F2}");
            Vector3 sp0 = sleeper.transform.position;
            yield return 1.5f;
            Check("…and stays put", Flat(sleeper.transform.position - sp0).magnitude < 0.2f, $"moved {Flat(sleeper.transform.position - sp0).magnitude:F2} m, act {sleeper.Act}");
            Shot("tav_d_passed_out", sp0 + sleeper.transform.right * 2.4f + Vector3.up * 1.5f, sp0 - sleeper.transform.forward * 0.8f + Vector3.up * 0.2f, 50f);

            var dancer = walkers[3];
            dancer.ServerSetDrunk(0.6f);
            Check("Merry villager starts dancing", dancer.ServerStartAntic(VillagerAct.Dance) && dancer.Act == VillagerAct.Dance);
            yield return 1.2f;
            float armUp = Vector3.Dot((dancer.armR.GetChild(0).position - dancer.armR.position).normalized, Vector3.up);
            Check("Dancer throws his arms up", armUp > 0.2f, $"arm direction·up {armUp:F2}");
            Vector3 gp = dancer.transform.position;
            Stand(gp + dancer.transform.forward * 3.2f);
            yield return 0.2f;
            Aim(gp + Vector3.up * 1.8f);
            yield return 0.3f;
            ScreenCapture.CaptureScreenshot(ShotDir + "/tav_e2_song_gameview.png");
            yield return 0.4f;
            Shot("tav_e_dancing", gp + dancer.transform.forward * 3f + Vector3.up * 1.6f, gp + Vector3.up * 1.2f, 45f);

            var pee = FreeVillager(new[] { drinker, dry, sleeper, dancer });
            if (pee == null) { Check("Villager for peeing", false); Restore(bottle, moneyKeep); yield break; }
            pee.ServerSetDrunk(0.6f);
            int puddles0 = VillagerPuddle.All.Count;
            Stand(pee.transform.position + pee.transform.right * 3f);
            Check("Drunk villager relieves himself", pee.ServerStartAntic(VillagerAct.Pee) && pee.Act == VillagerAct.Pee);
            LineRenderer stream = null;
            foreach (var w in Wait(() => (stream = pee.GetComponentsInChildren<LineRenderer>().FirstOrDefault(l => l.enabled)) != null, 3f)) yield return w;
            Check("The stream shows", stream != null, $"act {pee.Act}");
            yield return 1.5f;
            Check("A puddle appears", VillagerPuddle.All.Count > puddles0, $"{VillagerPuddle.All.Count} puddles");
            Vector3 pp = pee.transform.position;
            Shot("tav_f_peeing", pp + pee.transform.right * 2.2f - pee.transform.forward * 0.6f + Vector3.up * 1.4f, pp + pee.transform.forward * 0.4f + Vector3.up * 0.5f, 50f);
            foreach (var w in Wait(() => pee.Act == VillagerAct.Wander, 8f)) yield return w;
            Check("Done: back to wandering, relieved", pee.Act == VillagerAct.Wander && pee.Line == VillagerLine.Relief, $"{pee.Act} {pee.Line}");

            foreach (var w in AnticChecks(new List<Villager> { drinker, dry, sleeper, dancer, pee })) yield return w;
            Restore(bottle, moneyKeep);
        }

        /// <summary>A wandering, free, soberest villager not in <paramref name="skip"/>.</summary>
        static Villager FreeVillager(ICollection<Villager> skip) =>
            Villager.All.Where(v => v && !v.stationary && v.Act == VillagerAct.Wander && !skip.Contains(v) && v.GetComponent<NavMeshAgent>().isOnNavMesh)
                        .OrderBy(v => v.DrunkLevel).FirstOrDefault();

        static IEnumerable<float> AnticChecks(List<Villager> used)
        {
            Log("\n== Tavern — silly drunk antics");

            // ---- the pee roll: only some rounds make you go
            var pv = FreeVillager(used); used.Add(pv);
            Check("Villager for the pee roll", pv != null);
            if (pv == null) yield break;
            Villager.PeeChance = 0f;
            pv.ServerSetDrunk(0f);
            pv.ServerDrinkUp();
            Check("PeeChance 0: a round does not make him need to pee", !pv.ServerMustPee);
            Villager.PeeChance = 1f;
            pv.ServerDrinkUp();
            Check("PeeChance 1: a round makes him need to pee", pv.ServerMustPee);
            Villager.PeeChance = 0.2f;
            pv.ServerSetDrunk(0f);   // sober again: only the pending pee can start something
            Villager.ActivitiesEnabled = true;
            foreach (var w in Wait(() => pv.Act == VillagerAct.Pee, 25f)) yield return w;
            Check("…and a few seconds later he has to go, on his own", pv.Act == VillagerAct.Pee && pv.Line == VillagerLine.MustPee, $"{pv.Act} {pv.Line}");
            Villager.ActivitiesEnabled = false;

            // ---- trip and faceplant
            var st = FreeVillager(used); used.Add(st);
            if (st == null) { Check("Villager for the trip", false); yield break; }
            st.ServerSetDrunk(0.6f);
            Stand(st.transform.position + st.transform.right * 3f);
            Check("Drunk villager trips", st.ServerStartAntic(VillagerAct.Stumble) && st.Act == VillagerAct.Stumble);
            yield return 1.2f;
            var sm = st.transform.GetChild(0);
            float faceDown = Vector3.Dot(sm.up, st.transform.forward);
            Check("…and lands flat on his face (model tipped forward)", faceDown > 0.7f, $"model up·forward {faceDown:F2}");
            Vector3 stp = st.transform.position;
            Shot("tav_g_faceplant", stp + st.transform.right * 2.4f + st.transform.forward * 0.6f + Vector3.up * 1.4f, stp + st.transform.forward * 0.8f + Vector3.up * 0.2f, 50f);
            foreach (var w in Wait(() => st.Act == VillagerAct.Wander, 5f)) yield return w;
            Check("Gets back up: \"I'm fine!\"", st.Act == VillagerAct.Wander && st.Line == VillagerLine.Oops, $"{st.Act} {st.Line}");

            // ---- helicopter spin
            var sp = FreeVillager(used); used.Add(sp);
            if (sp == null) { Check("Villager for the spin", false); yield break; }
            sp.ServerSetDrunk(0.6f);
            Stand(sp.transform.position + sp.transform.forward * 3f);
            Check("Drunk villager starts spinning", sp.ServerStartAntic(VillagerAct.Spin) && sp.Act == VillagerAct.Spin);
            yield return 1.5f;
            var spm = sp.transform.GetChild(0);
            Vector3 f0 = spm.forward;
            yield return 0.08f;
            float turned = Vector3.Angle(f0, spm.forward);
            Check("Whirls round (model turning fast)", turned > 20f, $"{turned:F0}° in 0.08 s");
            float armSide = Mathf.Abs(Vector3.Dot((sp.armR.GetChild(0).position - sp.armR.position).normalized, Vector3.up));
            Check("Arms out like a helicopter", armSide < 0.45f, $"|arm·up| {armSide:F2}");
            Vector3 spp = sp.transform.position;
            Shot("tav_h_spin", spp + sp.transform.forward * 3f + Vector3.up * 1.6f, spp + Vector3.up * 1.1f, 45f);
            foreach (var w in Wait(() => sp.Act != VillagerAct.Spin, 5f)) yield return w;
            Check("Ends dizzy (maybe on his face)", (sp.Act == VillagerAct.Wander || sp.Act == VillagerAct.Stumble) && sp.Line == VillagerLine.Dizzy, $"{sp.Act} {sp.Line}");

            // ---- imaginary butterfly
            var bf = FreeVillager(used); used.Add(bf);
            if (bf == null) { Check("Villager for the butterfly", false); yield break; }
            bf.ServerSetDrunk(0.6f);
            Vector3 b0 = bf.transform.position;
            Check("Drunk villager chases a butterfly", bf.ServerStartAntic(VillagerAct.Butterfly) && bf.Act == VillagerAct.Butterfly);
            yield return 2.5f;
            var fly = GameObject.Find("Butterfly (runtime)");
            Check("The butterfly flutters in front of him", fly != null && fly.activeInHierarchy);
            Check("He darts after it", Flat(bf.transform.position - b0).magnitude > 1.5f, $"{Flat(bf.transform.position - b0).magnitude:F1} m");
            Vector3 bp = bf.transform.position;
            Shot("tav_i_butterfly", bp + bf.transform.forward * 3.2f + bf.transform.right * 1f + Vector3.up * 1.7f, bp + Vector3.up * 1.4f, 50f);

            // ---- hug
            // StartHug only looks 15 m around: pick someone with a wandering villager well inside that, not a loner.
            var hg = Villager.All.Where(v => v && !v.stationary && v.Act == VillagerAct.Wander && !used.Contains(v) && v.GetComponent<NavMeshAgent>().isOnNavMesh)
                         .Where(v => Villager.All.Any(o => o && o != v && !o.stationary && o.Act == VillagerAct.Wander && (o.transform.position - v.transform.position).sqrMagnitude < 10f * 10f))
                         .OrderBy(v => v.DrunkLevel).FirstOrDefault() ?? FreeVillager(used);
            used.Add(hg);
            if (hg == null) { Check("Villager for the hug", false); yield break; }
            hg.ServerSetDrunk(0.6f);
            Check("Drunk villager goes for a hug", hg.ServerStartAntic(VillagerAct.Hug) && hg.Act == VillagerAct.Hug, hg.Act.ToString());
            foreach (var w in Wait(() => hg.ActThere || hg.Act != VillagerAct.Hug, 16f)) yield return w;
            Check("…reaches someone and hugs them", hg.Act == VillagerAct.Hug && hg.ActThere, $"{hg.Act} there {hg.ActThere}");
            yield return 0.8f;
            Vector3 hp = hg.transform.position;
            Shot("tav_j_hug", hp + hg.transform.right * 2.8f + Vector3.up * 1.6f, hp + hg.transform.forward * 0.5f + Vector3.up * 1.1f, 50f);
        }

        static void Restore(GiantWineBottleController bottle, double money)
        {
            Villager.PeeChance = 0.2f;
            BottleMoneyF.SetValue(bottle, money);
            Villager.ActivitiesEnabled = true;
        }
    }
}
