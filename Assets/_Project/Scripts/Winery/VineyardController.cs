using Mirror;
using UnityEngine;

namespace Vineyard.Winery
{
    /// <summary>
    /// Host-authoritative grape counts for every grapevine (one synced list instead of one network object
    /// per vine). Regrowth runs only on the host; clients just display the replicated counts.
    /// A vine a drunk villager peed on is withered (count = <see cref="WitheredMark"/>): no grapes, no regrowth,
    /// until a player waters it (<see cref="waterToHeal"/> litres from the stream). Villagers can also eat grapes.
    /// </summary>
    public class VineyardController : WineryStation
    {
        public GrapevineController[] vines;
        [Tooltip("Litres of water that bring a withered vine back (it then regrows from zero).")]
        [Min(1)] public int waterToHeal = 3;

        /// <summary>Grape count that marks a withered vine.</summary>
        public const byte WitheredMark = 255;

        /// <summary>Every vineyard in the scene (the village rows and each planted grapevine), for the villagers.</summary>
        public static readonly System.Collections.Generic.List<VineyardController> All = new System.Collections.Generic.List<VineyardController>();
        void OnEnable() => All.Add(this);
        void OnDisable() => All.Remove(this);

        readonly SyncList<byte> grapes = new SyncList<byte>();
        float[] regrowTimers;
        double[] lastHarvest;
        // Client: vine -> time of the last locally predicted harvest (its RPC must not replay the animation).
        readonly System.Collections.Generic.Dictionary<int, float> predicted = new System.Collections.Generic.Dictionary<int, float>();

        public int Available(int i) => i >= 0 && i < grapes.Count ? (grapes[i] == WitheredMark ? 0 : grapes[i]) : (vines != null && i < vines.Length && vines[i] ? vines[i].maxGrapes : 0);
        public bool IsWithered(int i) => i >= 0 && i < grapes.Count && grapes[i] == WitheredMark;
        public int Count => vines != null ? vines.Length : 0;

        public override void OnStartServer()
        {
            grapes.Clear();
            foreach (var v in vines) grapes.Add((byte)Mathf.Clamp(v ? v.maxGrapes : 0, 0, 255));
            regrowTimers = new float[vines.Length];
            lastHarvest = new double[vines.Length];
        }

        void Update()
        {
            if (isServer && regrowTimers != null)
            {
                for (int i = 0; i < grapes.Count; i++)
                {
                    var v = vines[i];
                    if (!v || grapes[i] >= v.maxGrapes) { regrowTimers[i] = 0f; continue; }
                    regrowTimers[i] += Time.deltaTime;
                    if (regrowTimers[i] >= v.regrowSeconds)
                    {
                        regrowTimers[i] -= v.regrowSeconds;
                        grapes[i] = (byte)(grapes[i] + 1);      // one unit at a time, never all at once
                    }
                }
            }
            for (int i = 0; i < vines.Length; i++)
                if (vines[i])
                {
                    vines[i].SetWithered(IsWithered(i));
                    vines[i].ShowGrapes(Available(i));
                }
        }

        public override InteractionPrompt GetPrompt(WineryInteractable target, PlayerBucket bucket)
        {
            int i = target.index;
            var v = vines[i];
            int avail = v ? v.Shown(Available(i)) : Available(i);
            string title = "Grapevine";
            if (IsWithered(i))
            {
                const string dead = "Withered — a drunk villager peed on it";
                if (bucket != null && bucket.Type == ResourceType.Water)
                    return bucket.Amount >= waterToHeal ? Action(title, dead, $"Water the Vine — {waterToHeal} L", 0f)
                                                        : Blocked(title, dead, $"Needs {waterToHeal} L of water", 0f);
                return Blocked(title, dead, "Bring water from the stream in a bucket", 0f);
            }
            string status = avail >= v.maxGrapes ? $"{avail} / {v.maxGrapes} grapes" : $"{avail} / {v.maxGrapes} grapes · regrowing";
            float progress = avail / (float)v.maxGrapes;
            if (avail <= 0) return Blocked(title, status, "No Grapes — Regrowing", progress);
            string why = CannotReceive(bucket, ResourceType.Grapes);
            if (why != null) return Blocked(title, status, why, progress);
            return Action(title, status, $"Harvest Grapes — {avail} Available", progress);
        }

        [Server]
        public override string ServerInteract(WineryInteractable target, PlayerBucket bucket, out bool success, out string floatText)
        {
            success = false; floatText = null;
            int i = target.index;
            if (i < 0 || i >= grapes.Count || target.part != InteractionPart.Harvest) return null;
            var v = vines[i];
            if (IsWithered(i))
            {
                if (bucket.Type != ResourceType.Water) return "Bring water from the stream";
                if (bucket.Amount < waterToHeal) return $"Needs {waterToHeal} L of water";
                bucket.ServerRemove(ResourceType.Water, waterToHeal);
                grapes[i] = 0;                       // alive again: regrows from nothing
                regrowTimers[i] = 0f;
                success = true; floatText = "Watered!";
                return "The grapevine is alive again";
            }
            if (Now - lastHarvest[i] < v.harvestCooldown) return null;            // duplicate request
            int avail = grapes[i];
            if (avail <= 0) return "No Grapes — Regrowing";
            if (!bucket.CanHold(ResourceType.Grapes)) return bucket.HasBucket ? "Wrong Resource Type" : "No bucket";
            if (bucket.Free <= 0) return "Bucket Full";

            int n = bucket.ServerAdd(ResourceType.Grapes, avail);                  // MIN(available, free space)
            if (n <= 0) return "Bucket Full";
            grapes[i] = (byte)(avail - n);
            lastHarvest[i] = Now;
            RpcHarvested(i, avail, avail - n, bucket.netIdentity);
            success = true;
            floatText = $"+{n} Grapes";
            return bucket.Free == 0 ? $"Harvested {n} grapes — Bucket Full" : $"Harvested {n} grapes";
        }

        // ------------------------------------------------------------------ villagers (host)

        /// <summary>Host: a villager takes one grape. False if there is none.</summary>
        [Server]
        public bool ServerSteal(int i)
        {
            if (i < 0 || i >= grapes.Count || IsWithered(i) || grapes[i] == 0) return false;
            grapes[i] = (byte)(grapes[i] - 1);
            RpcVineEvent(i, false);
            return true;
        }

        /// <summary>Host: a thief caught in the act puts his grape back.</summary>
        [Server]
        public void ServerReturnGrape(int i)
        {
            if (i < 0 || i >= grapes.Count || IsWithered(i)) return;
            var v = vines[i];
            int max = v ? v.maxGrapes : 255;
            if (grapes[i] < max) grapes[i] = (byte)(grapes[i] + 1);
        }

        /// <summary>Host: a villager peed on the vine. It withers until watered.</summary>
        [Server]
        public void ServerWither(int i)
        {
            if (i < 0 || i >= grapes.Count || IsWithered(i)) return;
            grapes[i] = WitheredMark;
            if (regrowTimers != null) regrowTimers[i] = 0f;
            RpcVineEvent(i, true);
        }

        /// <summary>Everyone: the vine shakes; the local player, if close, sees what happened.</summary>
        [ClientRpc]
        void RpcVineEvent(int i, bool withered)
        {
            if (i < 0 || i >= vines.Length || !vines[i]) return;
            vines[i].PlayHarvestFeedback();
            var local = PlayerInteractor.Local;
            if (local != null && (local.transform.position - vines[i].transform.position).sqrMagnitude < 40f * 40f)
                local.ShowFloatingText(vines[i].transform.position + Vector3.up * 1.6f, withered ? "-Withered!" : "-1 Grape");
        }

        /// <summary>
        /// Local player clicked a vine: start the harvest animation on the click frame instead of waiting for the
        /// host's answer, so picking feels in step with the mouse. The host's RPC then skips this player's replay.
        /// </summary>
        public override void ClientPredict(WineryInteractable target, PlayerBucket bucket)
        {
            int i = target.index;
            if (target.part != InteractionPart.Harvest || i < 0 || i >= vines.Length || !vines[i] || bucket == null) return;
            int avail = vines[i].Shown(Available(i));
            int n = Mathf.Min(avail, bucket.Free);
            if (n <= 0) return;
            predicted[i] = Time.time;
            vines[i].PlayHarvest(avail, avail - n, bucket);
        }

        /// <summary>Every client: the picked bunches fly from vine <paramref name="i"/> into the harvester's bucket.</summary>
        [ClientRpc]
        void RpcHarvested(int i, int before, int after, NetworkIdentity harvester)
        {
            if (i < 0 || i >= vines.Length || !vines[i]) return;
            var into = harvester ? harvester.GetComponent<PlayerBucket>() : null;
            // Already played on the click by this client (see ClientPredict).
            if (into != null && into.isLocalPlayer && predicted.TryGetValue(i, out float at) && Time.time - at < 1.5f)
            {
                predicted.Remove(i);
                return;
            }
            vines[i].PlayHarvest(before, after, into);
        }
    }
}
