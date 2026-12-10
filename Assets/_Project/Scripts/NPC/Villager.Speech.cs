using Mirror;
using UnityEngine;

namespace Vineyard.NPC
{
    /// <summary>What a villager says in his speech bubble (sent as a byte; the text is picked on each client).</summary>
    public enum VillagerLine : byte
    {
        None = 0, Cheers, Hic, Relief, WakeUp, Festival, Oops, Dizzy, ButterflyChase, Hug, Hugged, MustPee, NoWine,
        // Villager.Guard.cs. Append only: sent as a byte.
        Ouch, Caught, Shooed, Sneak,
        // Villager.Bar.cs
        BarOrder,
    }

    /// <summary>
    /// Speech (part of <see cref="Villager"/>): the host makes a villager say a line (<see cref="RpcSay"/>), every client
    /// shows it in a bubble over his head (<see cref="VillagerBubbles"/>) for a few seconds. Plus small shared helpers.
    /// </summary>
    public partial class Villager
    {
        /// <summary>Last thing said: line, variant, local time.</summary>
        public VillagerLine Line { get; private set; }
        public byte LineVariant { get; private set; }
        public float LineTime { get; private set; } = -999f;

        [ClientRpc]
        void RpcSay(VillagerLine line, byte variant)
        {
            Line = line;
            LineVariant = variant;
            LineTime = Time.time;
        }

        /// <summary>Host: say one of the variants of <paramref name="line"/>.</summary>
        [Server]
        void Say(VillagerLine line) => RpcSay(line, (byte)Random.Range(0, 8));

        /// <summary>Statics survive a play-mode restart without a domain reload: reset them.</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            ActivitiesEnabled = true;
            FestivalResetStatics();
            AnticsResetStatics();
        }

        internal static Material MakeMat(Color c, float smooth)
        {
            var sh = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            var m = new Material(sh);
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
            if (m.HasProperty("_Color")) m.SetColor("_Color", c);
            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", smooth);
            if (m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", smooth);
            return m;
        }

        static Vector3 Flat(Vector3 v) { v.y = 0f; return v; }

        static float Ease(float x) => x * x * (3f - 2f * x);
    }
}
