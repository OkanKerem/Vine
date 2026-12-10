using System.Collections.Generic;
using UnityEngine;
using Vineyard.NPC;

namespace Vineyard.Guard
{
    /// <summary>
    /// A slingshot stone. <see cref="Step"/> is the flight both sides run: the host decides what the stone hits
    /// (<see cref="PlayerWeapon"/>), every client flies a visual copy with the same start and speed, so they agree
    /// without per-frame network traffic. Players are flown through (no friendly fire); villagers are upright capsules.
    /// </summary>
    public class SlingStone : MonoBehaviour
    {
        public const float Gravity = 9.81f, MaxLife = 3.5f, Radius = 0.035f;
        static readonly RaycastHit[] hits = new RaycastHit[16];
        const int Mask = ~(1 << 2);

        /// <summary>
        /// One step of flight. True when the stone hit something this step: <paramref name="villager"/> if it was a
        /// villager, else the ground or a wall (<paramref name="point"/>).
        /// </summary>
        public static bool Step(ref Vector3 pos, ref Vector3 vel, float dt, float villagerRadius, out Villager villager, out Vector3 point)
        {
            villager = null;
            Vector3 next = pos + vel * dt + 0.5f * Gravity * dt * dt * Vector3.down;
            vel += Vector3.down * (Gravity * dt);
            Vector3 seg = next - pos;
            float len = seg.magnitude;
            point = next;
            if (len < 1e-5f) { pos = next; return false; }

            // Nearest villager the segment passes through.
            float bestT = float.MaxValue;
            foreach (var v in Villager.All)
            {
                if (v == null || !v.isActiveAndEnabled) continue;
                Vector3 b = v.transform.position;
                if ((b - pos).sqrMagnitude > (len + 3f) * (len + 3f)) continue;
                float t = SegmentVsUpright(pos, next, b + Vector3.up * 0.25f, b + Vector3.up * 1.75f, villagerRadius + Radius);
                if (t >= 0f && t < bestT) { bestT = t; villager = v; }
            }

            // Ground, walls, machines (not players, not triggers). A villager's own collider counts as him.
            int n = Physics.SphereCastNonAlloc(pos, Radius, seg / len, hits, len, Mask, QueryTriggerInteraction.Ignore);
            float wallT = float.MaxValue;
            Vector3 wallPoint = next;
            Villager wallVillager = null;
            for (int i = 0; i < n; i++)
            {
                var h = hits[i];
                if (h.collider == null || h.collider.GetComponentInParent<Vineyard.Player.NetworkPlayer>() != null) continue;
                float t = h.distance / len;
                if (h.distance <= 0f && h.point == Vector3.zero) t = 0f;   // started inside it
                if (t >= wallT) continue;
                wallT = t;
                wallPoint = h.distance > 0f ? h.point : pos;
                wallVillager = h.collider.GetComponentInParent<Villager>();
            }

            if (wallT < bestT)
            {
                villager = wallVillager;
                point = wallPoint;
                pos = Vector3.Lerp(pos, next, wallT);
                return true;
            }
            if (villager != null)
            {
                point = Vector3.Lerp(pos, next, bestT);
                pos = point;
                return true;
            }
            pos = next;
            return false;
        }

        /// <summary>
        /// Where along p0→p1 (0..1) the segment first comes within <paramref name="r"/> of the vertical segment a→b;
        /// -1 if it never does. Sampled finely enough for a stone step of under a metre.
        /// </summary>
        static float SegmentVsUpright(Vector3 p0, Vector3 p1, Vector3 a, Vector3 b, float r)
        {
            float len = Vector3.Distance(p0, p1);
            int steps = Mathf.Clamp(Mathf.CeilToInt(len / (r * 0.5f)), 1, 24);
            float r2 = r * r;
            for (int i = 0; i <= steps; i++)
            {
                float t = i / (float)steps;
                Vector3 p = Vector3.Lerp(p0, p1, t);
                float y = Mathf.Clamp(p.y, a.y, b.y);
                Vector3 q = new Vector3(a.x, y, a.z);
                if ((p - q).sqrMagnitude <= r2) return t;
            }
            return -1f;
        }

        // ------------------------------------------------------------------ visual stone (every client)

        static readonly List<SlingStone> pool = new List<SlingStone>();
        static Material stoneMat;

        Vector3 vel;
        float age, restUntil;
        bool flying;

        /// <summary>Every client: fly a visual stone from <paramref name="origin"/> at <paramref name="velocity"/>.</summary>
        public static void Launch(Vector3 origin, Vector3 velocity)
        {
            SlingStone s = null;
            foreach (var p in pool) if (p != null && !p.gameObject.activeSelf) { s = p; break; }
            if (s == null)
            {
                var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                go.name = "SlingStone (runtime)";
                Destroy(go.GetComponent<Collider>());
                go.transform.localScale = Vector3.one * Radius * 2f;
                stoneMat ??= Villager.MakeMat(new Color(0.52f, 0.5f, 0.46f), 0.15f);
                var r = go.GetComponent<Renderer>();
                r.sharedMaterial = stoneMat;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                s = go.AddComponent<SlingStone>();
                pool.Add(s);
            }
            s.transform.position = origin;
            s.vel = velocity;
            s.age = 0f;
            s.flying = true;
            s.gameObject.SetActive(true);
        }

        void Update()
        {
            float dt = Time.deltaTime;
            if (!flying)
            {
                if (Time.time > restUntil) gameObject.SetActive(false);
                return;
            }
            age += dt;
            Vector3 pos = transform.position;
            // Small steps: the same path as the host's.
            int steps = Mathf.Max(1, Mathf.CeilToInt(dt / 0.02f));
            float h = dt / steps;
            for (int i = 0; i < steps; i++)
            {
                if (Step(ref pos, ref vel, h, 0.42f, out var v, out var point))
                {
                    flying = false;
                    transform.position = v != null ? point : point + Vector3.up * Radius;
                    restUntil = Time.time + (v != null ? 0.05f : 4f);   // stones that hit the ground stay a moment
                    return;
                }
            }
            transform.position = pos;
            if (age > MaxLife) gameObject.SetActive(false);
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => pool.Clear();
    }
}
