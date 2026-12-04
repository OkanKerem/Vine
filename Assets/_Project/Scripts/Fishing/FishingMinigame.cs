using System.Text.RegularExpressions;
using UnityEngine;
using UnityEngine.InputSystem;
using Vineyard.Player;
using Vineyard.UI;
using Vineyard.Winery;

namespace Vineyard.Fishing
{
    /// <summary>
    /// Local fishing minigame (added to the local player by <see cref="PlayerFish"/>).
    ///
    /// A marker runs back and forth along a bar at the bottom of the screen. Press [Space] or [LMB] while it is in the
    /// green zone: every hit moves the zone and makes it narrower (and the marker faster); a miss takes one hit back.
    /// After <see cref="FishTable.hitsNeeded"/> hits the host rolls the fish. [Esc] reels in without a catch.
    /// While fishing the player stands still (<see cref="UiFocus.Frozen"/>), holds a rod and watches the bobber.
    /// Also draws the fish bag (what you carry) under the money panel.
    /// </summary>
    public class FishingMinigame : MonoBehaviour
    {
        public bool Active { get; private set; }

        PlayerFish fish;
        NetworkPlayer player;
        FishTable table;

        // game state
        int stage, startFrame;
        float marker, dir = 1f, zoneCenter = 0.5f, zoneWidth = 0.3f;
        float shownCenter = 0.5f, shownWidth = 0.3f;
        bool waiting;
        float waitStart, goodAt = -99f, badAt = -99f;

        // banner ("You caught a Sea Bass!")
        string banner, bannerSub;
        Color bannerColor = Color.white;
        float bannerAt = -99f;

        // visuals
        Transform rodPivot, rodTip;
        bool ownsRod;
        GameObject bobber;
        LineRenderer line;
        Vector3 waterPoint;
        float jerk, dip;
        Transform caught;
        float caughtAt;
        Material lineMat, bobberMat;

        // style (same look as the winery HUD)
        static readonly Color Panel = new Color(0.08f, 0.06f, 0.05f, 0.62f);
        static readonly Color Gold = new Color(1f, 0.86f, 0.55f);
        static readonly Color Light = new Color(0.85f, 0.82f, 0.75f);
        static readonly Color Zone = new Color(0.36f, 0.78f, 0.3f);
        static readonly Color Bad = new Color(1f, 0.42f, 0.35f);
        GUIStyle title, body, small, left, bannerStyle;

        void Awake()
        {
            fish = GetComponent<PlayerFish>();
            player = GetComponent<NetworkPlayer>();
            if (fish != null) { fish.Caught += OnCaught; fish.CatchRefused += OnRefused; }
        }

        void OnDestroy()
        {
            if (fish != null) { fish.Caught -= OnCaught; fish.CatchRefused -= OnRefused; }
            if (Active) UiFocus.Frozen = false;
            DestroyGear();
            if (caught) Destroy(caught.gameObject);
            if (lineMat) Destroy(lineMat);
            if (bobberMat) Destroy(bobberMat);
        }

        void OnDisable()
        {
            if (Active) End();
        }

        Camera Cam => player != null && player.playerCamera != null ? player.playerCamera : Camera.main;

        // ------------------------------------------------------------------ flow

        /// <summary>Cast into <paramref name="target"/> (called on the click that sends the request to the host).</summary>
        public void Begin(WineryInteractable target)
        {
            if (Active) return;
            table = FishTable.Instance;
            if (table == null || fish == null) return;
            Active = true;
            UiFocus.Frozen = true;
            stage = 0;
            waiting = false;
            marker = 0f; dir = 1f;
            startFrame = Time.frameCount;
            banner = null;
            NewZone();
            shownCenter = zoneCenter; shownWidth = zoneWidth;
            waterPoint = FindWaterPoint(target);
            CreateGear();
        }

        void End()
        {
            Active = false;
            waiting = false;
            UiFocus.Frozen = false;
            DestroyGear();
        }

        void Cancel()
        {
            if (fish != null) fish.RequestCancel();
            ShowBanner("Reeled in", null, Light);
            End();
        }

        void OnCaught(int index)
        {
            var f = table != null ? table.Get(index) : FishTable.Instance?.Get(index);
            string name = f ? f.displayName : "fish";
            bool rare = table != null && table.Chance(index) < 0.1f;
            ShowBanner(rare ? $"RARE! You caught a {name}!" : $"You caught a {name}!",
                       f ? $"Sell it to the fisherman for {f.sellPrice}" : null, rare ? Gold : Color.white);
            if (f && f.model) ShowCaughtModel(f.model);
            End();
        }

        void OnRefused(string reason)
        {
            ShowBanner(reason, null, Bad);
            End();
        }

        void ShowBanner(string text, string sub, Color c)
        {
            banner = text; bannerSub = sub; bannerColor = c; bannerAt = Time.unscaledTime;
        }

        void NewZone()
        {
            zoneWidth = Mathf.Clamp(table.startZone * Mathf.Pow(table.shrinkPerHit, stage), 0.03f, 0.9f);
            float half = zoneWidth * 0.5f;
            float c = 0.5f;
            for (int i = 0; i < 8; i++)
            {
                c = Random.Range(half, 1f - half);
                if (Mathf.Abs(c - marker) > half + 0.15f) break;   // not right under the marker
            }
            zoneCenter = c;
        }

        void Hit()
        {
            bool inside = Mathf.Abs(marker - zoneCenter) <= zoneWidth * 0.5f + 0.004f;
            if (inside)
            {
                stage++;
                goodAt = Time.unscaledTime;
                jerk = 1f;
                if (stage >= table.hitsNeeded)
                {
                    waiting = true;
                    waitStart = Time.unscaledTime;
                    fish.RequestCatch();
                    return;
                }
            }
            else
            {
                badAt = Time.unscaledTime;
                dip = 1f;
                stage = Mathf.Max(0, stage - 1);
            }
            NewZone();
        }

        void LateUpdate()
        {
            if (player != null && player.isLocalPlayer && GameUI.Instance != null) PushUI(GameUI.Instance);
        }

        /// <summary>The scene UI (GameUI canvas): the bag, the minigame bar, the catch banner.</summary>
        void PushUI(GameUI ui)
        {
            float now = Time.unscaledTime;
            // Bag.
            var tbl = FishTable.Instance;
            bool bag = fish != null && fish.Total > 0 && tbl != null;
            GameUI.Show(ui.fishBag.root, bag);
            if (bag)
            {
                var sb = new System.Text.StringBuilder();
                for (int i = 0; i < fish.counts.Count; i++)
                {
                    if (fish.counts[i] <= 0) continue;
                    var f = tbl.Get(i);
                    if (sb.Length > 0) sb.Append('\n');
                    sb.Append(fish.counts[i]).Append("× ").Append(f ? f.displayName : "?");
                }
                GameUI.Set(ui.fishBag.value, $"worth {fish.Value}");
                GameUI.Set(ui.fishBag.list, sb.ToString());
            }

            // Minigame.
            var g = ui.fishing;
            GameUI.Show(g.root, Active);
            if (Active && table != null)
            {
                float bad = Mathf.Clamp01(1f - (now - badAt) / 0.4f);
                float good = Mathf.Clamp01(1f - (now - goodAt) / 0.35f);
                if (g.shake) g.shake.anchoredPosition = new Vector2(Mathf.Sin(now * 70f) * 7f * bad, 0f);
                GameUI.Set(g.title, waiting ? "Reeling in..." : "Fishing", waiting ? WineUI.Wine : WineUI.Ink);
                int need = table.hitsNeeded;
                for (int i = 0; i < g.pips.Length; i++)
                {
                    if (!g.pips[i]) continue;
                    GameUI.Show(g.pips[i].gameObject, i < need);
                    g.pips[i].color = i < stage ? (i == stage - 1 && good > 0f ? Color.Lerp(WineUI.Leaf, Color.white, good) : WineUI.Leaf) : new Color(0.36f, 0.22f, 0.1f, 0.3f);
                }
                if (g.trackEdge) g.trackEdge.color = bad > 0f ? Color.Lerp(new Color(0.29f, 0.2f, 0.13f, 0.9f), WineUI.Bad, bad) : new Color(0.29f, 0.2f, 0.13f, 0.9f);
                if (g.zone)
                {
                    g.zone.anchorMin = new Vector2(Mathf.Clamp01(shownCenter - shownWidth * 0.5f), 0f);
                    g.zone.anchorMax = new Vector2(Mathf.Clamp01(shownCenter + shownWidth * 0.5f), 1f);
                    g.zone.offsetMin = g.zone.offsetMax = Vector2.zero;
                }
                if (g.zoneImage) g.zoneImage.color = Color.Lerp(new Color(0.48f, 0.53f, 0.31f), new Color(0.75f, 0.85f, 0.5f), good);
                if (g.marker)
                {
                    g.marker.anchorMin = new Vector2(marker, 0f);
                    g.marker.anchorMax = new Vector2(marker, 1f);
                    g.marker.anchoredPosition = Vector2.zero;
                }
            }

            // Banner.
            float age = now - bannerAt;
            bool on = banner != null && age < 2.6f;
            GameUI.Show(ui.fishBanner.root.gameObject, on);
            if (on)
            {
                ui.fishBanner.root.alpha = Mathf.Clamp01(age / 0.15f) * Mathf.Clamp01((2.6f - age) / 0.5f);
                GameUI.Set(ui.fishBanner.title, banner, bannerColor);
                GameUI.Set(ui.fishBanner.sub, bannerSub);
            }
        }

        void Update()
        {
            AnimateCaughtModel();
            if (!Active) return;
            float dt = Time.unscaledDeltaTime;

            var kb = Keyboard.current;
            var mouse = Mouse.current;
            if (kb != null && kb.escapeKey.wasPressedThisFrame) { Cancel(); return; }

            if (waiting)
            {
                if (Time.unscaledTime - waitStart > 5f) { ShowBanner("The fish got away", null, Bad); End(); return; }   // no answer
            }
            else
            {
                float speed = table.markerSpeed * (1f + table.speedUpPerHit * stage);
                marker += dir * speed * dt;
                if (marker > 1f) { marker = 2f - marker; dir = -1f; }
                if (marker < 0f) { marker = -marker; dir = 1f; }

                bool press = Time.frameCount != startFrame &&
                             ((kb != null && kb.spaceKey.wasPressedThisFrame) || (mouse != null && mouse.leftButton.wasPressedThisFrame));
                if (press) Hit();
            }

            float k = 1f - Mathf.Exp(-dt * 12f);
            shownCenter = Mathf.Lerp(shownCenter, zoneCenter, k);
            shownWidth = Mathf.Lerp(shownWidth, zoneWidth, k);
            AnimateGear(dt);
        }

        // ------------------------------------------------------------------ rod, line, bobber

        Vector3 FindWaterPoint(WineryInteractable target)
        {
            var cam = Cam;
            if (cam != null)
            {
                var hits = Physics.RaycastAll(cam.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f)), 8f, ~(1 << 2), QueryTriggerInteraction.Collide);
                float best = float.MaxValue;
                Vector3 p = Vector3.zero;
                foreach (var h in hits)
                {
                    var it = h.collider.GetComponentInParent<WineryInteractable>();
                    if (it == null || it.part != InteractionPart.FishingWater || h.distance >= best) continue;
                    best = h.distance; p = h.point;
                }
                if (best < float.MaxValue) return p;
            }
            return target != null ? target.FeedbackPoint - Vector3.up * 0.4f : transform.position + transform.forward * 3f;
        }

        void CreateGear()
        {
            var cam = Cam;
            if (cam == null) return;

            // Rod: the one in hand (PlayerRod); a temporary copy only if it isn't built.
            var held = GetComponent<PlayerRod>();
            ownsRod = held == null || held.ViewPivot == null;
            if (!ownsRod)
            {
                rodPivot = held.ViewPivot;
                rodTip = held.ViewTip ? held.ViewTip : held.ViewPivot;
            }
            else
            {
                // Handle low on the right, tip up and forward.
                rodPivot = new GameObject("FishingRod (local)").transform;
                rodPivot.SetParent(cam.transform, false);
                rodPivot.localPosition = PlayerRod.ViewPosition;
            }
            if (ownsRod && table.rodModel != null)
            {
                PlayerRod.Attach(table.rodModel, rodPivot, PlayerRod.ViewDirection, 1.35f, out var tip, UnityEngine.Rendering.ShadowCastingMode.Off);
                rodTip = tip;
            }
            else if (ownsRod)
            {
                rodTip = new GameObject("RodTip").transform;
                rodTip.SetParent(rodPivot, false);
                rodTip.localPosition = new Vector3(-0.15f, 0.8f, 1.2f);
            }

            // Bobber and line (unlit, always available shader).
            var shader = Shader.Find("Sprites/Default");
            if (bobberMat == null && shader) bobberMat = new Material(shader) { color = new Color(0.9f, 0.18f, 0.12f) };
            if (lineMat == null && shader) lineMat = new Material(shader) { color = new Color(0.92f, 0.92f, 0.86f, 0.85f) };
            bobber = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            bobber.name = "Bobber (local)";
            Destroy(bobber.GetComponent<Collider>());
            bobber.transform.localScale = Vector3.one * 0.08f;
            var br = bobber.GetComponent<Renderer>();
            br.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            if (bobberMat) br.sharedMaterial = bobberMat;
            bobber.transform.position = waterPoint;

            var lg = new GameObject("FishingLine (local)");
            line = lg.AddComponent<LineRenderer>();
            line.useWorldSpace = true;
            line.positionCount = 14;
            line.startWidth = 0.006f; line.endWidth = 0.004f;
            line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            line.receiveShadows = false;
            if (lineMat) line.sharedMaterial = lineMat;
            AnimateGear(0f);
        }

        static void Strip(GameObject go)
        {
            foreach (var c in go.GetComponentsInChildren<Collider>(true)) Destroy(c);
            foreach (var r in go.GetComponentsInChildren<Renderer>(true)) r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        void AnimateGear(float dt)
        {
            jerk = Mathf.MoveTowards(jerk, 0f, dt * 4f);
            dip = Mathf.MoveTowards(dip, 0f, dt * 3f);
            float t = Time.unscaledTime;
            if (rodPivot) rodPivot.localRotation = Quaternion.Euler(-14f * jerk + Mathf.Sin(t * 1.3f) * 1.2f, Mathf.Sin(t * 0.9f) * 0.8f, 0f);
            Vector3 bob = waterPoint + Vector3.up * (Mathf.Sin(t * 3f) * 0.015f - 0.06f * Mathf.Max(jerk, dip) - (waiting ? 0.05f : 0f));
            if (bobber) bobber.transform.position = bob;
            if (line && rodTip)
            {
                Vector3 a = rodTip.position, b = bob;
                float sag = Vector3.Distance(a, b) * 0.08f * (1f - jerk * 0.8f);
                for (int i = 0; i < line.positionCount; i++)
                {
                    float k = i / (float)(line.positionCount - 1);
                    line.SetPosition(i, Vector3.Lerp(a, b, k) - Vector3.up * sag * 4f * k * (1f - k));
                }
            }
        }

        void DestroyGear()
        {
            if (rodPivot && ownsRod) Destroy(rodPivot.gameObject);
            if (bobber) Destroy(bobber);
            if (line) Destroy(line.gameObject);
            rodPivot = null; rodTip = null; bobber = null; line = null;
        }

        // ------------------------------------------------------------------ caught fish pop

        void ShowCaughtModel(GameObject model)
        {
            var cam = Cam;
            if (cam == null) return;
            if (caught) Destroy(caught.gameObject);
            caught = new GameObject("CaughtFish (local)").transform;
            caught.SetParent(cam.transform, false);
            caught.localPosition = new Vector3(0f, -0.05f, 0.75f);
            var m = Instantiate(model, caught);
            Strip(m);
            m.transform.localPosition = Vector3.zero;
            m.transform.localRotation = Quaternion.Euler(0f, 90f, 0f);
            var rs = m.GetComponentsInChildren<Renderer>(true);
            if (rs.Length > 0)
            {
                var b = rs[0].bounds;
                foreach (var r in rs) b.Encapsulate(r.bounds);
                float size = Mathf.Max(b.size.x, Mathf.Max(b.size.y, b.size.z));
                if (size > 1e-4f) m.transform.localScale *= 0.42f / size;
                b = rs[0].bounds;
                foreach (var r in rs) b.Encapsulate(r.bounds);
                m.transform.position += caught.position - b.center;   // centred on the holder
            }
            caughtAt = Time.unscaledTime;
            caught.localScale = Vector3.one * 0.01f;
        }

        void AnimateCaughtModel()
        {
            if (!caught) return;
            float age = Time.unscaledTime - caughtAt;
            const float life = 2.2f;
            if (age > life) { Destroy(caught.gameObject); caught = null; return; }
            float pop = age < 0.25f ? Mathf.SmoothStep(0f, 1.12f, age / 0.25f) : age < 0.4f ? Mathf.Lerp(1.12f, 1f, (age - 0.25f) / 0.15f) : 1f;
            float shrink = age > life - 0.3f ? Mathf.Clamp01((life - age) / 0.3f) : 1f;
            caught.localScale = Vector3.one * Mathf.Max(0.01f, pop * shrink);
            caught.localRotation = Quaternion.Euler(Mathf.Sin(age * 9f) * 10f * Mathf.Clamp01(1.2f - age), age * 140f, Mathf.Sin(age * 14f) * 6f);
            caught.localPosition = new Vector3(0f, -0.05f + Mathf.Sin(age * 3f) * 0.01f, 0.75f);
        }

        // ------------------------------------------------------------------ HUD

        void Styles()
        {
            if (title != null) return;
            title = new GUIStyle(GUI.skin.label) { fontSize = 17, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleLeft, richText = true };
            body = new GUIStyle(GUI.skin.label) { fontSize = 14, alignment = TextAnchor.MiddleCenter, richText = true };
            small = new GUIStyle(GUI.skin.label) { fontSize = 13, alignment = TextAnchor.MiddleCenter, richText = true };
            left = new GUIStyle(GUI.skin.label) { fontSize = 14, alignment = TextAnchor.MiddleLeft, richText = true };
            bannerStyle = new GUIStyle(GUI.skin.label) { fontSize = 30, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter, richText = true };
        }

        static void Box(Rect r, Color c) { var old = GUI.color; GUI.color = GuiGamma.C(c) * old; GUI.DrawTexture(r, Texture2D.whiteTexture); GUI.color = old; }

        static readonly Regex ColorTags = new Regex("</?color[^>]*>", RegexOptions.Compiled);
        static Rect Snap(Rect r) => new Rect(Mathf.Round(r.x), Mathf.Round(r.y), Mathf.Round(r.width), Mathf.Round(r.height));

        static void Shadowed(Rect r, string text, GUIStyle style, Color color)
        {
            var old = GUI.color;
            r = Snap(r);
            GUI.color = new Color(0f, 0f, 0f, color.a * 0.6f);
            GUI.Label(new Rect(r.x + 1f, r.y + 1f, r.width, r.height), style.richText ? ColorTags.Replace(text, "") : text, style);
            GUI.color = GuiGamma.C(color);
            GUI.Label(r, style.richText ? GuiGamma.Rich(text) : text, style);
            GUI.color = old;
        }

        void OnGUI()
        {
            if (player == null || !player.isLocalPlayer || GameUI.Instance != null) return;
            Styles();
            float w = Screen.width, h = Screen.height, now = Time.unscaledTime;

            DrawBag(w);
            if (Active) DrawGame(w, h, now);

            // Result banner (upper third), fades out.
            float age = now - bannerAt;
            if (banner != null && age < 2.6f)
            {
                float a = Mathf.Clamp01(age / 0.15f) * Mathf.Clamp01((2.6f - age) / 0.5f);
                float rise = (1f - Mathf.Clamp01(age / 0.2f)) * 12f;
                var c = bannerColor; c.a = a;
                Shadowed(new Rect(0, h * 0.24f + rise, w, 40), banner, bannerStyle, c);
                if (bannerSub != null) Shadowed(new Rect(0, h * 0.24f + 40 + rise, w, 22), bannerSub, body, new Color(Light.r, Light.g, Light.b, a));
            }
        }

        /// <summary>What the player carries, under the money panel (top-right).</summary>
        void DrawBag(float w)
        {
            if (fish == null || fish.Total <= 0) return;
            var tbl = FishTable.Instance;
            if (tbl == null) return;
            int lines = 0;
            for (int i = 0; i < fish.counts.Count; i++) if (fish.counts[i] > 0) lines++;
            float k = WineUI.Scale, cw = WineryHUD.GoalWidth, lh = 22f * k;
            Rect r = new Rect(w - 20 - cw, WineryHUD.RightColumnTop + Vineyard.Drinks.DrunkEffect.HudHeight, cw, 40 * k + lines * lh);
            WineUI.Shadow(r);
            WineUI.Card(r);
            WineUI.Text(new Rect(r.x + 18, r.y + 8 * k, r.width - 36, 22 * k), "Fish", WineUI.Ink, WineUI.Font(18), FontStyle.Bold);
            WineUI.Text(new Rect(r.x + 18, r.y + 8 * k, r.width - 36, 22 * k), $"worth {fish.Value}", WineUI.Wine, WineUI.Font(17), FontStyle.Bold, TextAnchor.MiddleRight);
            float y = r.y + 32 * k;
            for (int i = 0; i < fish.counts.Count; i++)
            {
                if (fish.counts[i] <= 0) continue;
                var f = tbl.Get(i);
                WineUI.Text(new Rect(r.x + 18, y, r.width - 36, lh), $"{fish.counts[i]}× {(f ? f.displayName : "?")}", WineUI.InkSoft, WineUI.Font(16));
                y += lh;
            }
        }

        void DrawGame(float w, float h, float now)
        {
            float pw = Mathf.Min(560f, w - 40f), ph = 122f;
            float bad = Mathf.Clamp01(1f - (now - badAt) / 0.4f);
            float good = Mathf.Clamp01(1f - (now - goodAt) / 0.35f);
            float shake = Mathf.Sin(now * 70f) * 7f * bad;
            Rect p = new Rect(w / 2 - pw / 2 + shake, h - 24 - 76 - 18 - ph, pw, ph);
            WineUI.Shadow(p);
            WineUI.Panel(p);

            // Title + hit pips.
            WineUI.Text(new Rect(p.x + 56, p.y + 10, 300, 26), waiting ? "Reeling in..." : "Fishing", waiting ? WineUI.Wine : WineUI.Ink, 18, FontStyle.Bold);
            int need = table.hitsNeeded;
            float dot = 13f, gap = 7f, dx = p.xMax - 24 - need * dot - (need - 1) * gap;
            for (int i = 0; i < need; i++)
            {
                Rect dr = new Rect(dx + i * (dot + gap), p.y + 17, dot, dot);
                WineUI.Box(dr, new Color(0.36f, 0.22f, 0.1f, 0.45f));
                if (i < stage) WineUI.Box(new Rect(dr.x + 2, dr.y + 2, dr.width - 4, dr.height - 4), i == stage - 1 && good > 0f ? Color.Lerp(WineUI.Leaf, Color.white, good) : WineUI.Leaf);
            }

            // The bar: green zone, marker.
            Rect bar = new Rect(p.x + 24, p.y + 46, p.width - 48, 30);
            Box(new Rect(bar.x - 2, bar.y - 2, bar.width + 4, bar.height + 4), bad > 0f ? new Color(Bad.r, Bad.g, Bad.b, 0.9f * bad) : new Color(0f, 0f, 0f, 0.35f));
            Box(bar, new Color(0.03f, 0.08f, 0.1f, 0.85f));
            float zx = bar.x + (shownCenter - shownWidth * 0.5f) * bar.width, zw = shownWidth * bar.width;
            Box(new Rect(zx, bar.y, zw, bar.height), Color.Lerp(Zone, new Color(0.75f, 1f, 0.6f), good));
            Box(new Rect(zx, bar.y, zw, 3), new Color(1f, 1f, 1f, 0.25f));
            Box(new Rect(zx, bar.y, 2, bar.height), new Color(0.15f, 0.35f, 0.12f, 0.9f));
            Box(new Rect(zx + zw - 2, bar.y, 2, bar.height), new Color(0.15f, 0.35f, 0.12f, 0.9f));
            float mx = bar.x + marker * bar.width;
            Box(new Rect(mx - 3, bar.y - 6, 6, bar.height + 12), new Color(0f, 0f, 0f, 0.7f));
            Box(new Rect(mx - 1.5f, bar.y - 5, 3, bar.height + 10), Color.white);

            WineUI.Text(new Rect(p.x, p.y + 84, p.width, 22),
                     "<b>[Space]</b> / <b>[LMB]</b> in the green      <b>[Esc]</b> reel in", WineUI.InkSoft, 14, FontStyle.Normal, TextAnchor.MiddleCenter);
        }
    }
}
