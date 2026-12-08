using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Mirror;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using Vineyard.NPC;
using Vineyard.Winery;

namespace Vineyard.EditorTools
{
    /// <summary>Tavern section of the play-mode test: villagers line up at the tap, get served, get drunk.</summary>
    public static partial class WineryLoopTest
    {
        static readonly FieldInfo BottleWineF = typeof(GiantWineBottleController).GetField("wine", BindingFlags.Instance | BindingFlags.NonPublic);
        static readonly FieldInfo BottleMoneyF = typeof(GiantWineBottleController).GetField("money", BindingFlags.Instance | BindingFlags.NonPublic);
        static readonly FieldInfo MoodSinceF = typeof(Villager).GetField("moodSince", BindingFlags.Instance | BindingFlags.NonPublic);

        static IEnumerable<float> TavernChecks()
        {
            Log("\n== Tavern — customers at the wine tap");
            var bottle = Object.FindFirstObjectByType<GiantWineBottleController>();
            var tap = bottle ? bottle.Find(InteractionPart.BottleTap, 0) : null;
            Check("Bottle has a wine tap", tap != null);
            if (tap == null) yield break;

            Villager.CustomersEnabled = false;   // the test sends the customers itself
            Villager.DrunkAntics = false;
            Villager.ServerClearQueue();
            double moneyKeep = bottle.Money;
            BottleWineF.SetValue(bottle, 20);
            BottleMoneyF.SetValue(bottle, 0.0);

            // ---- the line
            var slots = Villager.ServerQueueSlots();
            Vector3 tapPos = tap.FeedbackPoint;
            Check("Line places found on the NavMesh in front of the tap", slots.Length == Villager.MaxQueue,
                  $"tap {tapPos:F1}; places {string.Join(" ", slots.Select(p => p.ToString("F1")))}");
            if (slots.Length == 0) { Restore(bottle, moneyKeep); yield break; }
            Check("First place is close to the tap (≤ 3.5 m)", Flat(slots[0] - tapPos).magnitude <= 3.5f, $"{Flat(slots[0] - tapPos).magnitude:F2} m");
            Check("Line places are spread out (≥ 0.6 m apart)", Enumerable.Range(1, slots.Length - 1).All(i => (slots[i] - slots[i - 1]).magnitude >= 0.6f));

            // Where the serving player stands: straight in front of the tap.
            Vector3 outDir = Flat(tapPos - (bottle.wineLiquid ? bottle.wineLiquid.position : bottle.transform.position)).normalized;
            Vector3 serveSpot = tapPos + outDir * 1.1f;
            serveSpot.y = NavMesh.SamplePosition(serveSpot, out var sh, 2f, NavMesh.AllAreas) ? sh.position.y : Ground(serveSpot);

            foreach (var w in Click("Tap with nobody waiting", serveSpot, tap, false)) yield return w;

            var walkers = Villager.All.Where(v => v && !v.stationary && v.Mood == VillagerMood.Wander).OrderBy(v => Flat(v.transform.position - slots[0]).magnitude).ToList();
            Check("Enough villagers to test with", walkers.Count >= 4, $"{walkers.Count}");
            if (walkers.Count < 4) { Restore(bottle, moneyKeep); yield break; }
            var customer = walkers[0];
            // Start him a few metres away so the walk to the line is tested without a long wait.
            customer.GetComponent<NavMeshAgent>().Warp(NavMesh.SamplePosition(slots[0] + outDir * 4f, out var near, 4f, NavMesh.AllAreas) ? near.position : slots[0]);
            Check("Villager joins the line", customer.ServerJoinQueue() && customer.Mood == VillagerMood.ToTavern, customer.Mood.ToString());
            foreach (var w in Wait(() => bottle.CustomerReady, 40f)) yield return w;
            Check("Customer walks to the tap and waits (bottle reports him ready)", bottle.CustomerReady && customer.Mood == VillagerMood.Waiting && bottle.Customers == 1,
                  $"mood {customer.Mood}, customers {bottle.Customers}, at {Flat(customer.transform.position - slots[0]).magnitude:F2} m from his place");
            yield return 1.2f;   // turn to the tap
            Check("Waiting customer faces the tap", Vector3.Dot(customer.transform.forward, Flat(tapPos - customer.transform.position).normalized) > 0.6f);
            Vector3 cpos = customer.transform.position;
            Stand(serveSpot + Vector3.Cross(Vector3.up, outDir) * -1.2f + outDir * 1.5f);
            yield return 0.2f;
            Aim(customer.transform.position + Vector3.up * 1.7f);
            yield return 0.3f;
            ScreenCapture.CaptureScreenshot(ShotDir + "/tav_a2_bubble_gameview.png");
            yield return 0.4f;
            Shot("tav_a_waiting", cpos + (outDir * 2.6f + Vector3.Cross(Vector3.up, outDir) * 1.8f) + Vector3.up * 1.7f, (cpos + tapPos) * 0.5f + Vector3.up * 0.4f, 55f);

            // ---- serving
            int wine0 = bottle.Wine;
            foreach (var w in Click("Tap: serve the customer", serveSpot, tap, true)) yield return w;
            PlayerShot("tav_b_serve_firstperson");
            bool tipped = feedback.Any(f => f.Contains("tip"));
            double expect = bottle.glassPrice + (tipped ? bottle.tip : 0);
            Check("Serving takes a glass from the bottle", bottle.Wine == wine0 - bottle.litresPerGlass, $"{wine0} -> {bottle.Wine} L");
            Check("Serving pays the glass price (+ tip when quick)", System.Math.Abs(bottle.Money - expect) < 1e-4, $"money {bottle.Money}, expected {expect} ({string.Join(" | ", feedback)})");
            Check("Glasses sold counted", bottle.GlassesSold == 1, $"{bottle.GlassesSold}");
            Check("Served customer starts drinking and leaves the line", customer.Mood == VillagerMood.Drinking && Villager.Queue.Count == 0, customer.Mood.ToString());
            Check("Speech: thanks the bartender", customer.Line == VillagerLine.Thanks || customer.Line == VillagerLine.Tip, customer.Line.ToString());
            yield return 2.6f;
            var glass = customer.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == "WineGlass (runtime)");
            Check("Glass of wine in his hand while drinking", glass && glass.gameObject.activeInHierarchy);
            cpos = customer.transform.position;
            Shot("tav_c_drinking", cpos + customer.transform.forward * 2.2f + customer.transform.right * 0.8f + Vector3.up * 1.6f, cpos + Vector3.up * 1.3f, 45f);
            foreach (var w in Wait(() => customer.Mood == VillagerMood.Wander, Villager.DrinkSeconds + 4f)) yield return w;
            Check("Glass emptied: he is tipsy and wanders again", customer.Mood == VillagerMood.Wander && customer.Drunk > 0.15f, $"mood {customer.Mood}, drunk {customer.Drunk:F2}");
            Check("Glass put away", !glass || !glass.gameObject.activeInHierarchy);

            // ---- impatience
            var grumpy = walkers[1];
            grumpy.GetComponent<NavMeshAgent>().Warp(slots[0]);
            grumpy.ServerJoinQueue();
            foreach (var w in Wait(() => grumpy.Mood == VillagerMood.Waiting, 15f)) yield return w;
            Check("Second customer waits", grumpy.Mood == VillagerMood.Waiting, grumpy.Mood.ToString());
            MoodSinceF.SetValue(grumpy, NetworkTime.time - Villager.Patience - 1);   // he has been waiting for ages
            yield return 0.4f;
            Check("Out of patience: leaves the line without paying", grumpy.Mood == VillagerMood.Wander && Villager.Queue.Count == 0 && grumpy.Line == VillagerLine.Angry,
                  $"mood {grumpy.Mood}, line {grumpy.Line}");

            // ---- the director sends customers by itself
            Villager.CustomersEnabled = true;
            foreach (var w in Wait(() => Villager.Queue.Count > 0, 30f)) yield return w;
            Check("Director sends villagers to the bar on its own", Villager.Queue.Count > 0, $"{Villager.Queue.Count} in line");
            Villager.CustomersEnabled = false;
            BottleWineF.SetValue(bottle, 0);
            foreach (var w in Wait(() => !Villager.Queue.Any(v => v && v.Mood == VillagerMood.Waiting), 1f)) yield return w;
            foreach (var w in Click("Tap with an empty bottle", serveSpot, tap, false)) yield return w;
            Villager.ServerClearQueue();
            yield return 0.3f;

            // ---- drunk antics
            Log("\n== Tavern — drunk villagers");
            var sleeper = walkers[2];
            sleeper.ServerSetDrunk(0.95f);
            Check("Wasted villager passes out", sleeper.ServerStartAntic(VillagerMood.PassedOut) && sleeper.Mood == VillagerMood.PassedOut);
            yield return 2.5f;
            var model = sleeper.transform.GetChild(0);
            float up = Vector3.Dot(model.up, Vector3.up);
            Check("He lies on the ground (model tipped over)", up < 0.35f, $"model up·world up {up:F2}");
            var sAgent = sleeper.GetComponent<NavMeshAgent>();
            Vector3 sp0 = sleeper.transform.position;
            yield return 1.5f;
            Check("…and stays put", Flat(sleeper.transform.position - sp0).magnitude < 0.2f && sAgent.isStopped,
                  $"moved {Flat(sleeper.transform.position - sp0).magnitude:F2} m, stopped {sAgent.isStopped}, mood {sleeper.Mood}");
            Shot("tav_d_passed_out", sp0 + sleeper.transform.right * 2.4f + Vector3.up * 1.5f, sp0 - sleeper.transform.forward * 0.8f + Vector3.up * 0.2f, 50f);

            var singer = walkers[3];
            singer.ServerSetDrunk(0.6f);
            Check("Merry villager starts singing", singer.ServerStartAntic(VillagerMood.Singing) && singer.Mood == VillagerMood.Singing);
            yield return 1.2f;
            float armUp = Vector3.Dot((singer.armR.GetChild(0).position - singer.armR.position).normalized, Vector3.up);
            Check("Singer throws his arms up", armUp > 0.2f, $"arm direction·up {armUp:F2}");
            Vector3 gp = singer.transform.position;
            Stand(gp + singer.transform.forward * 3.2f);
            yield return 0.2f;
            Aim(gp + Vector3.up * 1.8f);
            yield return 0.3f;
            ScreenCapture.CaptureScreenshot(ShotDir + "/tav_e2_song_gameview.png");
            yield return 0.4f;
            Shot("tav_e_singing", gp + singer.transform.forward * 3f + Vector3.up * 1.6f, gp + Vector3.up * 1.2f, 45f);

            var pee = walkers.Skip(4).FirstOrDefault() ?? walkers[0];
            if (pee.Mood != VillagerMood.Wander) { foreach (var w in Wait(() => pee.Mood == VillagerMood.Wander, 10f)) yield return w; }
            pee.ServerSetDrunk(0.6f);
            int puddles0 = VillagerPuddle.All.Count;
            Check("Drunk villager goes to relieve himself", pee.ServerStartAntic(VillagerMood.Peeing) && pee.Mood == VillagerMood.Peeing);
            LineRenderer stream = null;
            foreach (var w in Wait(() => (stream = pee.GetComponentsInChildren<LineRenderer>().FirstOrDefault(l => l.enabled)) != null, 30f)) yield return w;
            Check("Stands at a wall and the stream shows", stream != null, $"mood {pee.Mood}");
            yield return 2f;
            Check("A puddle appears", VillagerPuddle.All.Count > puddles0, $"{VillagerPuddle.All.Count} puddles");
            Vector3 pp = pee.transform.position;
            Shot("tav_f_peeing", pp + pee.transform.right * 2.2f - pee.transform.forward * 0.6f + Vector3.up * 1.4f, pp + pee.transform.forward * 0.4f + Vector3.up * 0.5f, 50f);
            foreach (var w in Wait(() => pee.Mood == VillagerMood.Wander, 12f)) yield return w;
            Check("Done: back to wandering, relieved", pee.Mood == VillagerMood.Wander && pee.Line == VillagerLine.Relief, $"{pee.Mood} {pee.Line}");

            foreach (var w in AnticChecks()) yield return w;
            Restore(bottle, moneyKeep);
        }

        /// <summary>A wandering, free villager not in <paramref name="skip"/>, nearest to the player's spot.</summary>
        static Villager FreeVillager(ICollection<Villager> skip) =>
            Villager.All.Where(v => v && !v.stationary && v.Mood == VillagerMood.Wander && !skip.Contains(v) && v.GetComponent<NavMeshAgent>().isOnNavMesh)
                        .OrderBy(v => v.Drunk).FirstOrDefault();

        static IEnumerable<float> AnticChecks()
        {
            Log("\n== Tavern — silly drunk antics");
            var used = new List<Villager>();

            // ---- the pee roll: only some glasses make you go
            var pv = FreeVillager(used); used.Add(pv);
            Check("Villager for the pee roll", pv != null);
            if (pv == null) yield break;
            Villager.PeeChance = 0f;
            pv.ServerSetDrunk(0f);
            pv.ServerDrinkUp();
            Check("PeeChance 0: a glass does not make him need to pee", !pv.ServerMustPee);
            Villager.PeeChance = 1f;
            pv.ServerDrinkUp();
            Check("PeeChance 1: a glass makes him need to pee", pv.ServerMustPee);
            Villager.PeeChance = 0.2f;
            pv.ServerSetDrunk(0f);   // sober again: only the pending pee can start an antic
            Villager.DrunkAntics = true;
            foreach (var w in Wait(() => pv.Mood == VillagerMood.Peeing, 25f)) yield return w;
            Check("…and a few seconds later hurries off to pee on his own", pv.Mood == VillagerMood.Peeing && pv.Line == VillagerLine.MustPee, $"{pv.Mood} {pv.Line}");
            Villager.DrunkAntics = false;

            // ---- trip and faceplant
            var st = FreeVillager(used); used.Add(st);
            if (st == null) { Check("Villager for the trip", false); yield break; }
            st.ServerSetDrunk(0.6f);
            Check("Drunk villager trips", st.ServerStartAntic(VillagerMood.Stumble) && st.Mood == VillagerMood.Stumble);
            yield return 1.2f;
            var sm = st.transform.GetChild(0);
            float faceDown = Vector3.Dot(sm.up, st.transform.forward);
            Check("…and lands flat on his face (model tipped forward)", faceDown > 0.7f, $"model up·forward {faceDown:F2}");
            Vector3 stp = st.transform.position;
            Shot("tav_g_faceplant", stp + st.transform.right * 2.4f + st.transform.forward * 0.6f + Vector3.up * 1.4f, stp + st.transform.forward * 0.8f + Vector3.up * 0.2f, 50f);
            foreach (var w in Wait(() => st.Mood == VillagerMood.Wander, 5f)) yield return w;
            Check("Gets back up: \"I'm fine!\"", st.Mood == VillagerMood.Wander && st.Line == VillagerLine.Oops, $"{st.Mood} {st.Line}");

            // ---- helicopter spin
            var sp = FreeVillager(used); used.Add(sp);
            if (sp == null) { Check("Villager for the spin", false); yield break; }
            sp.ServerSetDrunk(0.6f);
            Check("Drunk villager starts spinning", sp.ServerStartAntic(VillagerMood.Spinning) && sp.Mood == VillagerMood.Spinning);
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
            foreach (var w in Wait(() => sp.Mood != VillagerMood.Spinning, 5f)) yield return w;
            Check("Ends dizzy (maybe on his face)", (sp.Mood == VillagerMood.Wander || sp.Mood == VillagerMood.Stumble) && sp.Line == VillagerLine.Dizzy, $"{sp.Mood} {sp.Line}");

            // ---- imaginary butterfly
            var bf = FreeVillager(used); used.Add(bf);
            if (bf == null) { Check("Villager for the butterfly", false); yield break; }
            bf.ServerSetDrunk(0.6f);
            Vector3 b0 = bf.transform.position;
            Check("Drunk villager chases a butterfly", bf.ServerStartAntic(VillagerMood.Butterfly) && bf.Mood == VillagerMood.Butterfly);
            yield return 2.5f;
            var fly = GameObject.Find("Butterfly (runtime)");
            Check("The butterfly flutters in front of him", fly != null && fly.activeInHierarchy);
            Check("He darts after it", Flat(bf.transform.position - b0).magnitude > 1.5f, $"{Flat(bf.transform.position - b0).magnitude:F1} m");
            Vector3 bp = bf.transform.position;
            Shot("tav_i_butterfly", bp + bf.transform.forward * 3.2f + bf.transform.right * 1f + Vector3.up * 1.7f, bp + Vector3.up * 1.4f, 50f);

            // ---- hug
            var hg = FreeVillager(used); used.Add(hg);
            if (hg == null) { Check("Villager for the hug", false); yield break; }
            hg.ServerSetDrunk(0.6f);
            Check("Drunk villager goes for a hug", hg.ServerStartAntic(VillagerMood.Hugging) && hg.Mood == VillagerMood.Hugging, hg.Mood.ToString());
            foreach (var w in Wait(() => hg.MoodThere || hg.Mood != VillagerMood.Hugging, 16f)) yield return w;
            Check("…reaches someone and hugs them", hg.Mood == VillagerMood.Hugging && hg.MoodThere, $"{hg.Mood} there {hg.MoodThere}");
            yield return 0.8f;
            Vector3 hp = hg.transform.position;
            Shot("tav_j_hug", hp + hg.transform.right * 2.8f + Vector3.up * 1.6f, hp + hg.transform.forward * 0.5f + Vector3.up * 1.1f, 50f);
        }

        static void Restore(GiantWineBottleController bottle, double money)
        {
            Villager.PeeChance = 0.2f;
            BottleMoneyF.SetValue(bottle, money);
            Villager.CustomersEnabled = true;
            Villager.DrunkAntics = true;
        }
    }
}
