using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Mirror;
using UnityEngine;
using Vineyard.NPC;
using Vineyard.Winery;

namespace Vineyard.EditorTools
{
    /// <summary>Harvest Festival section of the play-mode test: goal progress, decorations, festival night, the end.</summary>
    public static partial class WineryLoopTest
    {
        static readonly FieldInfo BottlePouredF = typeof(GiantWineBottleController).GetField("litresPoured", BindingFlags.Instance | BindingFlags.NonPublic);
        static readonly FieldInfo FestivalStartF = typeof(GiantWineBottleController).GetField("festivalStartedAt", BindingFlags.Instance | BindingFlags.NonPublic);

        static IEnumerable<float> FestivalChecks()
        {
            Log("\n== Harvest Festival — the goal");
            var errors = new List<string>();
            Application.LogCallback onLog = (msg, stack, type) =>
            {
                if (type == LogType.Exception || type == LogType.Error) errors.Add(msg.Split('\n')[0]);
            };
            Application.logMessageReceived += onLog;

            var fisher = Object.FindFirstObjectByType<Vineyard.Fishing.FishermanStation>();
            if (fisher != null)
                Check("Fisherman dialog: \"Finish the rakı-balık\" has a part to click (added at runtime if the scene lacks it)",
                      fisher.Find(InteractionPart.FishermanFinish, 0) != null);

            var bottle = Object.FindFirstObjectByType<GiantWineBottleController>();
            Check("Giant Wine Bottle present", bottle != null);
            if (bottle == null) { Application.logMessageReceived -= onLog; yield break; }
            yield return 0.2f;
            var decor = bottle.GetComponent<FestivalDecor>();
            Check("Bottle added its festival decorations (runtime, no scene change)", decor != null);
            if (decor == null) { Application.logMessageReceived -= onLog; yield break; }

            int pouredKeep = bottle.LitresPoured;
            Villager.DrunkAntics = false;
            Vineyard.World.DayNightCycle.OverrideTime01 = 0.5f;   // midday
            bottle.ServerSetFestival(FestivalPhase.Preparing);
            BottlePouredF.SetValue(bottle, 0);
            yield return 0.3f;

            bottle.GoalCard(out string title, out string value, out float fill);
            Check("Goal card shows the festival goal", title == "Festival" && value == $"0 / {bottle.festivalGoal:N0} L" && fill == 0f, $"\"{title}\" \"{value}\" {fill:F2}");
            Check("Goal is 1,000 L by default", bottle.festivalGoal == 1000, $"{bottle.festivalGoal}");
            Check("No decorations at 0 L", decor.RopeCount == 0 && bottle.FestivalStage == 0, $"stage {bottle.FestivalStage}, ropes {decor.RopeCount}");

            // Selling at the tap must not push the festival back.
            BottlePouredF.SetValue(bottle, 240);
            int wineKeep = bottle.Wine;
            BottleWineF.SetValue(bottle, 5);
            yield return 0.2f;
            bottle.GoalCard(out _, out value, out fill);
            Check("Progress counts litres poured in, not the bottle level", value == $"240 / {bottle.festivalGoal:N0} L" && Mathf.Abs(fill - 0.24f) < 0.001f, $"\"{value}\" {fill:F2}");
            BottleWineF.SetValue(bottle, wineKeep);

            Vector3 c = bottle.wineLiquid ? bottle.wineLiquid.position : bottle.transform.position;
            Vector3 overview = c + new Vector3(-15f, 9f, -13f);

            // ---- stages
            BottlePouredF.SetValue(bottle, 260);
            yield return 0.5f;
            Check("25 %: stage 1, bunting lines up", bottle.FestivalStage == 1 && decor.RopeCount >= 3, $"stage {bottle.FestivalStage}, ropes {decor.RopeCount}");
            Check("25 %: banner announces it", decor.LastBanner == "The village starts decorating", decor.LastBanner ?? "(none)");
            Log("      decor: " + decor.Diag);
            int ropes1 = decor.RopeCount;
            Shot("fest_a_stage1", overview, c + Vector3.up * 3f, 60f);

            BottlePouredF.SetValue(bottle, 520);
            yield return 0.5f;
            Check("50 %: stage 2, more lines", bottle.FestivalStage == 2 && decor.RopeCount > ropes1, $"stage {bottle.FestivalStage}, ropes {ropes1} -> {decor.RopeCount}");

            BottlePouredF.SetValue(bottle, 780);
            yield return 0.5f;
            Check("75 %: stage 3, lanterns", bottle.FestivalStage == 3 && decor.LanternCount > 0, $"stage {bottle.FestivalStage}, lanterns {decor.LanternCount}");
            Check("75 %: banner announces it", decor.LastBanner == "Lanterns are up — almost there!", decor.LastBanner ?? "(none)");
            Shot("fest_b_stage3", overview, c + Vector3.up * 3f, 60f);

            // ---- goal reached by day: waits for the night
            BottlePouredF.SetValue(bottle, bottle.festivalGoal + 4);
            yield return 0.5f;
            Check("Goal reached: festival is ready, waits for nightfall (it is midday)", bottle.Festival == FestivalPhase.Ready, bottle.Festival.ToString());
            Check("Goal reached: ring of bunting round the bottle", decor.RingUp && bottle.FestivalStage == 4);
            bottle.GoalCard(out title, out value, out fill);
            Check("Goal card: festival at nightfall", title == "Festival" && value == "at nightfall" && fill == 1f, $"\"{title}\" \"{value}\"");
            Check("Banner: starts at nightfall", decor.LastBanner != null && decor.LastBanner.Contains("starts at nightfall"), decor.LastBanner ?? "(none)");
            Shot("fest_c_ready_day", c + new Vector3(-9f, 3f, -8f), c + Vector3.up * 4f, 60f);
            yield return 0.4f;
            ScreenCapture.CaptureScreenshot(ShotDir + "/fest_c2_ready_gameview.png");
            yield return 0.4f;

            // ---- festival night
            Vineyard.World.DayNightCycle.OverrideTime01 = 0.95f;
            foreach (var w in Wait(() => bottle.Festival == FestivalPhase.Live, 10f)) yield return w;
            Check("Night falls: the festival begins", bottle.Festival == FestivalPhase.Live && bottle.FestivalStartedAt > 0, bottle.Festival.ToString());
            Check("Banner: the Harvest Festival begins", decor.LastBanner == "The Harvest Festival begins!", decor.LastBanner ?? "(none)");
            foreach (var w in Wait(() => Villager.All.Count(v => v && v.Mood == VillagerMood.Dancing) >= 3, 15f)) yield return w;
            int dancers = Villager.All.Count(v => v && v.Mood == VillagerMood.Dancing);
            Check("Villagers come to dance", dancers >= 3, $"{dancers} dancing");
            var dancer = Villager.All.FirstOrDefault(v => v && v.Mood == VillagerMood.Dancing);
            foreach (var w in Wait(() => dancer == null || dancer.Mood != VillagerMood.Dancing || Flat(dancer.transform.position - c).magnitude < 8f && dancer.GetComponent<UnityEngine.AI.NavMeshAgent>().velocity.magnitude < 0.1f, 40f)) yield return w;
            Check("A dancer reaches the ring around the bottle", dancer != null && Flat(dancer.transform.position - c).magnitude < 8f,
                  dancer ? $"{Flat(dancer.transform.position - c).magnitude:F1} m, mood {dancer.Mood}" : "none");
            foreach (var w in Wait(() => decor.FireworksLaunched >= 3, 10f)) yield return w;
            Check("Fireworks over the square", decor.FireworksLaunched >= 3, $"{decor.FireworksLaunched} launched");
            yield return 1.2f;
            Shot("fest_d_night_square", overview + Vector3.up * 2f, c + Vector3.up * 8f, 70f);
            if (dancer)
            {
                Vector3 dp = dancer.transform.position;
                Vector3 back = Flat(dp - c).normalized;
                Shot("fest_e_dancer", dp + back * 3.2f + Vector3.up * 1.5f, dp + Vector3.up * 1f, 55f);
            }
            ScreenCapture.CaptureScreenshot(ShotDir + "/fest_f_night_gameview.png");
            yield return 0.4f;

            // ---- dawn: the festival is over, play goes on
            FestivalStartF.SetValue(bottle, NetworkTime.time - 120.0);   // as if it had been going for a while
            Vineyard.World.DayNightCycle.OverrideTime01 = 0.4f;
            foreach (var w in Wait(() => bottle.Festival == FestivalPhase.Over, 10f)) yield return w;
            Check("Dawn: the festival is over", bottle.Festival == FestivalPhase.Over, bottle.Festival.ToString());
            Check("Banner: what a festival (with the team's numbers)", decor.LastBanner == "What a festival!");
            foreach (var w in Wait(() => !Villager.All.Any(v => v && v.Mood == VillagerMood.Dancing), 5f)) yield return w;
            Check("Dancers go home", !Villager.All.Any(v => v && v.Mood == VillagerMood.Dancing));
            bottle.GoalCard(out title, out value, out _);
            Check("Goal card goes back to the bottle level", title == "Grand Bottle" && value.EndsWith($"/ {bottle.capacity:N0} L"), $"\"{title}\" \"{value}\"");
            yield return 2f;
            Check("Festival stays over (held once)", bottle.Festival == FestivalPhase.Over);

            // ---- console
            Check("No errors or exceptions in the console during the festival", errors.Count == 0, string.Join(" | ", errors.Distinct().Take(5)));
            Check("No IndexOutOfRange spam (DinnerTable.Glass(-1) fix)", !errors.Any(e => e.Contains("IndexOutOfRange")));
            Application.logMessageReceived -= onLog;

            // Restore.
            BottlePouredF.SetValue(bottle, pouredKeep);
            bottle.ServerSetFestival(FestivalPhase.Preparing);
            Vineyard.World.DayNightCycle.OverrideTime01 = 0.5f;
            Villager.DrunkAntics = true;
        }
    }
}
