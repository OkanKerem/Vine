using UnityEngine;
using Vineyard.UI;
using Vineyard.Winery;

namespace Vineyard.NPC
{
    /// <summary>
    /// Look at a villager (up to <see cref="Range"/> m) and a tag appears over its head: name, litres in the blood
    /// against its maximum, how drunk it is and what it is up to (sabotage in red). Drawn into GameUI.villagerTag.
    /// No colliders and one raycast per frame: villagers are tested as vertical segments against the view ray.
    /// </summary>
    public static class VillagerTag
    {
        const float Range = 14f;

        /// <summary>The villager under the crosshair, or null.</summary>
        public static Villager Aimed(Camera cam)
        {
            if (cam == null) return null;
            Vector3 o = cam.transform.position, dir = cam.transform.forward;
            Villager best = null;
            float bestT = Range;
            foreach (var v in Villager.All)
            {
                if (v == null || v.stationary) continue;
                Vector3 feet = v.transform.position;
                float t = Vector3.Dot(feet + Vector3.up * 1f - o, dir);
                if (t < 0.5f || t > bestT) continue;
                Vector3 onRay = o + dir * t;
                // Closest point of the body (feet + 0.2 .. feet + 1.8) to the ray at that distance.
                float y = Mathf.Clamp(onRay.y, feet.y + 0.2f, feet.y + 1.8f);
                Vector3 body = new Vector3(feet.x, y, feet.z);
                if ((body - onRay).sqrMagnitude > 0.42f * 0.42f) continue;
                best = v; bestT = t;
            }
            if (best == null) return null;
            // Not through walls.
            Vector3 target = best.transform.position + Vector3.up * 1.2f;
            Vector3 d = target - o;
            if (Physics.Raycast(o, d.normalized, out var hit, d.magnitude - 0.4f, ~(1 << 2), QueryTriggerInteraction.Ignore)
                && hit.collider.GetComponentInParent<Villager>() == null)
                return null;
            return best;
        }

        public static void Push(GameUI ui, Camera cam, bool allowed)
        {
            var tag = ui.villagerTag;
            if (tag == null || tag.root == null) return;
            var v = allowed ? Aimed(cam) : null;
            GameUI.Show(tag.root.gameObject, v != null);
            if (v == null) return;

            Vector3 over = (v.head ? v.head.position : v.transform.position + Vector3.up * 1.7f) + Vector3.up * 0.55f;
            if (!ui.WorldToCanvas(cam, over, out var local)) { GameUI.Show(tag.root.gameObject, false); return; }
            tag.root.anchoredPosition = local;

            float lvl = v.DrunkLevel;
            var bottle = GiantWineBottleController.Instance;
            string drink = bottle != null ? bottle.ContentsName : "Wine";
            GameUI.Set(tag.name, v.VillagerName);
            GameUI.Set(tag.info, v.Litres > 0.05f || v.DrankTonight > 0f
                ? $"<b>{v.Litres:0.#}</b> / {v.MaxLitres} L {drink}  ·  {Vineyard.Drinks.PlayerDrunk.LevelName(lvl)}"
                : $"Sober  ·  drinks up to {v.MaxLitres} L");
            string act = v.ActText;
            if (act == null && v.DrankTonight >= 1f) act = $"{v.DrankTonight:0} L tonight";
            GameUI.Set(tag.act, act, v.ActIsMischief ? new Color(1f, 0.5f, 0.42f) : new Color(1f, 0.86f, 0.55f));
            tag.bar.Set(lvl);
        }
    }
}
