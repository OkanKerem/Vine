using System;
using Mirror;
using UnityEngine;
using Vineyard.Winery;

namespace Vineyard.Fishing
{
    /// <summary>
    /// The fish a player carries (counts per <see cref="FishTable"/> index, synced to everyone) and the host side of
    /// a catch. Flow: click the stream -> <see cref="FishingSpot"/> opens a session on the host and the local
    /// <see cref="FishingMinigame"/> starts -> 3 green hits -> <see cref="RequestCatch"/> -> the host checks the
    /// session (time, distance), rolls the fish by weight and adds it -> <see cref="Caught"/> on the owner.
    /// The fisherman (<see cref="FishermanStation"/>) buys them all for team money.
    /// </summary>
    public class PlayerFish : NetworkBehaviour
    {
        /// <summary>How many of each fish (index = position in the fish table).</summary>
        public readonly SyncList<int> counts = new SyncList<int>();

        /// <summary>Owner: a fish was landed (table index).</summary>
        public event Action<int> Caught;
        /// <summary>Owner: the host refused the catch (reason).</summary>
        public event Action<string> CatchRefused;

        // host: the open fishing session
        WineryStation sessionSpot;
        double sessionStart = -1;
        double lastRequest;

        public int Count(int i) => i >= 0 && i < counts.Count ? counts[i] : 0;

        public int Total
        {
            get { int n = 0; foreach (int c in counts) n += c; return n; }
        }

        /// <summary>What the fisherman would pay for everything carried.</summary>
        public int Value
        {
            get
            {
                var table = FishTable.Instance;
                int v = 0;
                if (table != null)
                    for (int i = 0; i < counts.Count; i++)
                    {
                        var f = table.Get(i);
                        if (f) v += counts[i] * f.sellPrice;
                    }
                return v;
            }
        }

        public override void OnStartLocalPlayer()
        {
            // The minigame and its HUD are local-only: added here so the player prefab needs no extra setup.
            if (!GetComponent<FishingMinigame>()) gameObject.AddComponent<FishingMinigame>();
            if (!GetComponent<FishermanDialog>()) gameObject.AddComponent<FishermanDialog>();
        }

        // ------------------------------------------------------------------ host

        /// <summary>Host: the player cast into <paramref name="spot"/> (called by <see cref="FishingSpot"/>).</summary>
        [Server]
        public void ServerBeginSession(WineryStation spot)
        {
            sessionSpot = spot;
            sessionStart = NetworkTime.time;
        }

        /// <summary>Owner: the minigame was won.</summary>
        public void RequestCatch() => CmdCatch();

        /// <summary>Owner: the minigame was closed without a fish.</summary>
        public void RequestCancel() => CmdCancel();

        [Command]
        void CmdCatch()
        {
            if (NetworkTime.time - lastRequest < 0.2) return;
            lastRequest = NetworkTime.time;
            var table = FishTable.Instance;
            if (table == null || sessionSpot == null || sessionStart < 0) { TargetRefused("Cast into the water first"); return; }
            double took = NetworkTime.time - sessionStart;
            var spot = sessionSpot;
            sessionSpot = null; sessionStart = -1;
            if (took < table.minSeconds) { TargetRefused("The fish got away"); return; }

            var interactor = GetComponent<PlayerInteractor>();
            float reach = (interactor ? interactor.maxDistance + interactor.serverTolerance : 4.5f) + 1.5f;
            if (spot.DistanceTo(InteractionPart.FishingWater, 0, transform.position + Vector3.up * 1.65f) > reach)
            {
                TargetRefused("Too far from the water");
                return;
            }

            int i = table.Roll();
            if (i < 0) { TargetRefused("No fish in the table"); return; }
            while (counts.Count <= i) counts.Add(0);
            counts[i] = counts[i] + 1;
            TargetCaught(i);
        }

        [Command]
        void CmdCancel()
        {
            sessionSpot = null;
            sessionStart = -1;
        }

        /// <summary>Host: hands every fish to the fisherman. Returns the money they are worth.</summary>
        [Server]
        public int ServerSellAll(out int sold)
        {
            sold = Total;
            int value = Value;
            for (int i = 0; i < counts.Count; i++) if (counts[i] != 0) counts[i] = 0;
            return value;
        }

        [TargetRpc]
        void TargetCaught(int index) => Caught?.Invoke(index);

        [TargetRpc]
        void TargetRefused(string reason) => CatchRefused?.Invoke(reason);
    }
}
