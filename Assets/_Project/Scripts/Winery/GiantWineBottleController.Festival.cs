using Mirror;
using UnityEngine;

namespace Vineyard.Winery
{
    /// <summary>Where the village is on the way to its Harvest Festival.</summary>
    public enum FestivalPhase : byte
    {
        /// <summary>Making wine: every litre poured into the bottle counts toward the goal.</summary>
        Preparing = 0,
        /// <summary>Goal reached: the festival starts when night falls.</summary>
        Ready = 1,
        /// <summary>Festival night: fireworks, dancing villagers, thirstier villagers at the tap.</summary>
        Live = 2,
        /// <summary>The festival was held (dawn after the festival night). Play goes on.</summary>
        Over = 3,
    }

    /// <summary>
    /// The game's big goal (part of <see cref="GiantWineBottleController"/>, so the scene and prefab stay untouched):
    /// make <see cref="festivalGoal"/> litres of wine for the village's Harvest Festival.
    ///
    /// Progress is <see cref="LitresPoured"/> (litres ever poured in), not the bottle level: the tap sells wine out
    /// of the bottle, and the villagers buying it must not push the festival back.
    /// Host: moves the phase forward (goal reached → first night → dawn). Everyone: <see cref="FestivalDecor"/>
    /// decorates the square from the synced stage, the HUD shows the goal card and the banners.
    /// </summary>
    public partial class GiantWineBottleController
    {
        [Header("Harvest Festival (the goal)")]
        [Tooltip("Litres of wine the village needs for its Harvest Festival (litres poured in; selling at the tap does not count against it).")]
        [SyncVar] public int festivalGoal = 1000;
        [Tooltip("How long the festival lasts when there is no day/night cycle in the scene (s).")]
        public float festivalSecondsWithoutNight = 180f;

        [SyncVar] byte festivalPhase;
        [SyncVar] double festivalStartedAt = -1;

        /// <summary>Night level (0..1) at which the festival starts, and below which it ends at dawn.</summary>
        const float FestivalNightOn = 0.5f, FestivalNightOff = 0.15f;
        /// <summary>The festival lasts at least this long, even if it started just before dawn (s).</summary>
        const float FestivalMinSeconds = 60f;

        public FestivalPhase Festival => (FestivalPhase)festivalPhase;
        public bool FestivalLive => Festival == FestivalPhase.Live;
        /// <summary>0..1 toward the goal.</summary>
        public float FestivalProgress => festivalGoal > 0 ? Mathf.Clamp01(litresPoured / (float)festivalGoal) : 1f;
        /// <summary>Decoration stage: 0 = nothing, 1..3 = every quarter of the goal, 4 = goal reached.</summary>
        public int FestivalStage => Festival != FestivalPhase.Preparing ? 4 : Mathf.Min(3, Mathf.FloorToInt(FestivalProgress * 4f + 1e-4f));
        /// <summary>NetworkTime when the festival night started, -1 before.</summary>
        public double FestivalStartedAt => festivalStartedAt;

        FestivalDecor decor;

        /// <summary>Everyone, every frame (from Update).</summary>
        void FestivalTick()
        {
            if (!decor && Application.isPlaying)
            {
                decor = GetComponent<FestivalDecor>();
                if (!decor) decor = gameObject.AddComponent<FestivalDecor>();
            }
            if (!isServer) return;
            if (FestivalLive) Vineyard.NPC.Villager.ServerFestivalDirector(this);   // dancers in the square (Villager.Festival.cs)

            var cycle = Vineyard.World.DayNightCycle.Instance;
            float night = cycle != null ? cycle.Night : 1f;
            switch (Festival)
            {
                case FestivalPhase.Preparing:
                    if (festivalGoal > 0 && litresPoured >= festivalGoal) festivalPhase = (byte)FestivalPhase.Ready;
                    break;
                case FestivalPhase.Ready:
                    if (night >= FestivalNightOn) StartFestival();
                    break;
                case FestivalPhase.Live:
                    double age = Now - festivalStartedAt;
                    bool over = cycle != null ? age >= FestivalMinSeconds && night <= FestivalNightOff
                                              : age >= festivalSecondsWithoutNight;
                    if (over) festivalPhase = (byte)FestivalPhase.Over;
                    break;
            }
        }

        [Server]
        void StartFestival()
        {
            festivalStartedAt = Now;
            festivalPhase = (byte)FestivalPhase.Live;
        }

        /// <summary>Host: jump to a phase (tests, dev). Live also stamps the start time.</summary>
        [Server]
        public void ServerSetFestival(FestivalPhase p)
        {
            if (p == FestivalPhase.Live) StartFestival();
            else festivalPhase = (byte)p;
            if (p == FestivalPhase.Preparing) festivalStartedAt = -1;
        }

        /// <summary>Host: a new goal (upgrade / balancing hook). Never below 1 L.</summary>
        [Server] public void ServerSetFestivalGoal(int litres) => festivalGoal = Mathf.Max(1, litres);

        /// <summary>The top-right goal card: festival progress until the festival is held, then the bottle level again.
        /// Title and value share one row of the card, so both stay short.</summary>
        public void GoalCard(out string title, out string value, out float fill)
        {
            switch (Festival)
            {
                case FestivalPhase.Preparing:
                    title = "Festival";
                    value = $"{Mathf.Min(litresPoured, festivalGoal):N0} / {festivalGoal:N0} L";
                    fill = FestivalProgress;
                    return;
                case FestivalPhase.Ready:
                    title = "Festival";
                    value = "at nightfall";
                    fill = 1f;
                    return;
                case FestivalPhase.Live:
                    title = "Festival!";
                    value = $"{wine:N0} L left";
                    fill = Fill;
                    return;
                default:
                    title = "Grand Bottle";
                    value = $"{wine:N0} / {capacity:N0} L";
                    fill = Fill;
                    return;
            }
        }

        /// <summary>One line with what the team did (festival banners).</summary>
        public string FestivalSummary =>
            $"{litresPoured:N0} L made · {litresSold:N0} L sold at the tap · {FormatMoney(money)} money";
    }
}
