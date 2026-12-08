using System.Collections.Generic;
using UnityEngine;

namespace Vineyard.NPC
{
    /// <summary>
    /// A wet patch a drunk villager leaves against a wall. Local cosmetic (every client makes its own from the
    /// synced <see cref="VillagerMood.Peeing"/> mood): grows while he goes, dries out after a minute and a half.
    /// </summary>
    public class VillagerPuddle : MonoBehaviour
    {
        public static readonly List<VillagerPuddle> All = new List<VillagerPuddle>();
        const float Lifetime = 90f, MaxRadius = 0.42f, MaxCount = 12;
        static Material puddleMat;
        float size, born;

        public static VillagerPuddle Spawn(Vector3 at, Vector3 normal)
        {
            puddleMat ??= Villager.MakeMat(new Color(0.62f, 0.52f, 0.13f), 0.97f);
            var go = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            go.name = "Puddle (runtime)";
            Destroy(go.GetComponent<Collider>());
            var r = go.GetComponent<MeshRenderer>();
            r.sharedMaterial = puddleMat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            go.transform.SetPositionAndRotation(at, Quaternion.FromToRotation(Vector3.up, normal) * Quaternion.Euler(0f, Random.Range(0f, 360f), 0f));
            var p = go.AddComponent<VillagerPuddle>();
            p.born = Time.time;
            p.Apply();
            // Keep the village tidy-ish.
            if (All.Count > MaxCount && All[0]) Destroy(All[0].gameObject);
            return p;
        }

        public void Grow(float amount) { size = Mathf.Clamp01(size + amount); Apply(); }

        void OnEnable() => All.Add(this);
        void OnDisable() => All.Remove(this);

        void Apply()
        {
            float age = Time.time - born;
            float dry = Mathf.Clamp01((Lifetime - age) / 15f);   // shrinks over the last 15 s
            float r = Mathf.Max(0.05f, Mathf.Sqrt(size)) * MaxRadius * dry;
            transform.localScale = new Vector3(r * 2f, 0.004f, r * 1.6f);
        }

        void Update()
        {
            if (Time.time - born > Lifetime) { Destroy(gameObject); return; }
            if (Time.time - born > Lifetime - 15f) Apply();
        }
    }
}
