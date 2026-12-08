using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.AI;
using Vineyard.UI;

namespace Vineyard.Winery
{
    /// <summary>
    /// The square dresses up for the Harvest Festival, built locally on every client from the bottle's synced
    /// <see cref="GiantWineBottleController.FestivalStage"/> (added at runtime by the bottle: no scene or prefab changes).
    ///   Stage 1 (25%): bunting from the bottle's top to six poles around the square.
    ///   Stage 2 (50%): six more lines.
    ///   Stage 3 (75%): paper lanterns on the lines, lit at night.
    ///   Stage 4 (goal): a ring of bunting round the bottle itself.
    ///   Festival night: fireworks over the square.
    /// Also shows the festival banners (scene UI, or IMGUI without it).
    /// </summary>
    [DisallowMultipleComponent]
    public class FestivalDecor : MonoBehaviour
    {
        // Palette (Winery UI guide): burgundy, olive, cream, gold, plus a festive red and a sky blue.
        static readonly Color[] FlagColors =
        {
            new Color(0.62f, 0.16f, 0.24f), new Color(0.48f, 0.53f, 0.31f), new Color(0.99f, 0.96f, 0.9f),
            new Color(0.83f, 0.69f, 0.42f), new Color(0.8f, 0.22f, 0.16f), new Color(0.35f, 0.55f, 0.72f),
        };
        static readonly Color[] SparkColors =
        {
            new Color(1f, 0.82f, 0.4f), new Color(1f, 0.35f, 0.45f), new Color(0.55f, 1f, 0.55f),
            new Color(0.5f, 0.75f, 1f), new Color(1f, 1f, 0.95f), new Color(0.95f, 0.5f, 1f),
        };

        const float BannerSeconds = 5.5f;
        const float PoleHeight = 3.4f;

        GiantWineBottleController bottle;
        Transform root;
        int builtStage;
        int shownStage = -1;
        FestivalPhase shownPhase;

        // Geometry (found once, on the first stage).
        bool measured;
        Vector3 centre, top;
        float baseY, bottleRadius, bottleHeight;
        readonly List<Vector3> poleTops = new List<Vector3>();
        readonly List<Vector3[]> ropes = new List<Vector3[]>();

        Material flagMat, ropeMat, lanternMat;
        readonly List<Light> lights = new List<Light>();

        /// <summary>What the decorations measured (tests / debugging).</summary>
        public string Diag { get; private set; } = "";
        int postAnchors;

        /// <summary>Lines of bunting up now (tests).</summary>
        public int RopeCount => ropes.Count;
        /// <summary>Lanterns hanging now (tests).</summary>
        public int LanternCount { get; private set; }
        /// <summary>The bunting ring round the bottle is up (tests).</summary>
        public bool RingUp { get; private set; }
        public int BuiltStage => builtStage;
        public int FireworksLaunched { get; private set; }

        void Awake()
        {
            bottle = GetComponent<GiantWineBottleController>();
        }

        void OnDestroy()
        {
            if (root) Destroy(root.gameObject);
            if (bannerGo) Destroy(bannerGo);
        }

        void Update()
        {
            if (!bottle) return;
            int stage = bottle.FestivalStage;
            if (stage > builtStage) Build(stage);
            Announce(stage);
            Tint();
            Fireworks();
            PushBanner();
        }

        // ------------------------------------------------------------------ geometry

        void Measure()
        {
            if (measured) return;
            measured = true;
            root = new GameObject("FestivalDecor (runtime)").transform;
            // The bottle model is not under the controller: measure its glass body and the wine inside it.
            var rs = new List<Renderer>();
            if (bottle.glass) rs.Add(bottle.glass);
            if (bottle.wineLiquid && bottle.wineLiquid.TryGetComponent<Renderer>(out var lr)) rs.Add(lr);
            if (rs.Count == 0) rs.AddRange(GetComponentsInChildren<Renderer>(true).Where(r => !(r is ParticleSystemRenderer)));
            Bounds b = rs.Count > 0 ? rs[0].bounds : new Bounds(transform.position, Vector3.one * 2f);
            foreach (var r in rs) b.Encapsulate(r.bounds);
            centre = bottle.wineLiquid ? bottle.wineLiquid.position : b.center;
            centre.y = b.min.y;
            baseY = b.min.y;
            bottleHeight = Mathf.Max(2f, b.size.y);
            bottleRadius = Mathf.Max(0.6f, Mathf.Min(b.extents.x, b.extents.z));
            top = new Vector3(centre.x, b.max.y - 0.05f, centre.z);

            // The square's lantern posts (built by the day/night setup) carry the bunting, in order round the square.
            var posts = new List<Transform>();
            foreach (var t in FindObjectsByType<Transform>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
                if (t.name == "SquareLantern" && Flat(t.position - centre).magnitude < 20f) posts.Add(t);
            posts.Sort((a, b) => Angle(a.position).CompareTo(Angle(b.position)));
            foreach (var t in posts)
            {
                var pb = BoundsOf(t);
                poleTops.Add(new Vector3(t.position.x, pb.max.y - 0.35f, t.position.z));
                postAnchors++;
            }
            Diag = $"renderers {rs.Count}, centre {centre:F1}, top {top:F1}, height {bottleHeight:F1}, radius {bottleRadius:F1}, lantern posts {posts.Count}";
            if (poleTops.Count >= 4) return;
            poleTops.Clear();
            postAnchors = 0;

            // No posts: twelve poles of our own around the square, each as far out as the open ground (NavMesh) and a clear line allow.
            for (int i = 0; i < 12; i++)
            {
                float ang = i * 30f + 15f;
                Vector3 dir = Quaternion.Euler(0f, ang, 0f) * Vector3.forward;
                foreach (float rad in new[] { 10.5f, 9f, 7.5f, 6f })
                {
                    Vector3 p = centre + dir * rad;
                    if (!NavMesh.SamplePosition(p, out var hit, 0.8f, NavMesh.AllAreas)) continue;
                    if (Mathf.Abs(hit.position.y - baseY) > 2.5f) continue;
                    Vector3 pt = hit.position + Vector3.up * PoleHeight;
                    if (Blocked(top, pt)) continue;
                    poleTops.Add(pt);
                    break;
                }
                if (poleTops.Count <= i) poleTops.Add(Vector3.positiveInfinity);   // keeps the order: index i = angle i
            }
            Diag += $", own poles {poleTops.Count(p => !float.IsInfinity(p.x))}";
        }

        float Angle(Vector3 p) => Mathf.Atan2(p.z - centre.z, p.x - centre.x);
        static Vector3 Flat(Vector3 v) { v.y = 0f; return v; }

        static Bounds BoundsOf(Transform t)
        {
            var rs = t.GetComponentsInChildren<Renderer>();
            if (rs.Length == 0) return new Bounds(t.position, Vector3.zero);
            var b = rs[0].bounds;
            foreach (var r in rs) b.Encapsulate(r.bounds);
            return b;
        }

        /// <summary>Something other than the bottle itself is between the two points.</summary>
        bool Blocked(Vector3 a, Vector3 b)
        {
            Vector3 d = b - a;
            foreach (var h in Physics.RaycastAll(a, d.normalized, d.magnitude, ~(1 << 2), QueryTriggerInteraction.Ignore))
                if (!h.collider.transform.IsChildOf(transform) && Flat(h.point - centre).magnitude > bottleRadius + 1.5f) return true;
            return false;
        }

        // ------------------------------------------------------------------ building

        void Build(int stage)
        {
            Measure();
            for (int s = builtStage + 1; s <= stage; s++)
            {
                switch (s)
                {
                    case 1: Lines(0); break;   // even poles
                    case 2: Lines(1); break;   // odd poles
                    case 3: Lanterns(); break;
                    case 4: Ring(); break;
                }
            }
            builtStage = stage;
        }

        void Mats()
        {
            if (flagMat) return;
            var sprite = Shader.Find("Sprites/Default");   // unlit, vertex colours, both faces
            flagMat = new Material(sprite) { name = "FestivalFlags (runtime)" };
            lanternMat = new Material(sprite) { name = "FestivalLanterns (runtime)" };
            ropeMat = Vineyard.NPC.Villager.MakeMat(new Color(0.29f, 0.21f, 0.15f), 0.2f);
        }

        void Lines(int parity)
        {
            Mats();
            var flags = new MeshBuilder();
            if (postAnchors > 0)
            {
                // Lantern posts: stage 1 runs a line from the bottle to every post, stage 2 swags post to post round the square.
                for (int i = 0; i < poleTops.Count; i++)
                {
                    Vector3[] pts;
                    if (parity == 0)
                    {
                        Vector3 d = poleTops[i] - top; d.y = 0f; d.Normalize();
                        pts = Sag(top + d * 0.15f, poleTops[i], 18, 0.05f);
                    }
                    else
                    {
                        if (poleTops.Count < 3 && i > 0) break;
                        pts = Sag(poleTops[i], poleTops[(i + 1) % poleTops.Count], 18, 0.06f);
                    }
                    ropes.Add(pts);
                    Rope(pts);
                    Flags(flags, pts, i + parity * poleTops.Count);
                }
                flags.Make("Bunting", root, flagMat);
                return;
            }
            for (int i = parity; i < poleTops.Count; i += 2)
            {
                Vector3 end = poleTops[i];
                if (float.IsInfinity(end.x)) continue;
                if (postAnchors == 0) Pole(end);
                // Each line starts on the bottle's shoulder, a little out from the centre, so it does not cut the glass.
                Vector3 dir = end - top; dir.y = 0f; dir.Normalize();
                Vector3 start = top + dir * 0.15f;
                var pts = Sag(start, end, 18, 0.05f);
                ropes.Add(pts);
                Rope(pts);
                Flags(flags, pts, i);
            }
            flags.Make("Bunting", root, flagMat);
        }

        static Vector3[] Sag(Vector3 a, Vector3 b, int n, float sagPerMetre)
        {
            var pts = new Vector3[n];
            float sag = (b - a).magnitude * sagPerMetre;
            for (int i = 0; i < n; i++)
            {
                float k = i / (float)(n - 1);
                pts[i] = Vector3.Lerp(a, b, k) - Vector3.up * (4f * sag * k * (1f - k));
            }
            return pts;
        }

        static Vector3 Along(Vector3[] pts, float k)
        {
            float f = Mathf.Clamp01(k) * (pts.Length - 1);
            int i = Mathf.Min(pts.Length - 2, Mathf.FloorToInt(f));
            return Vector3.Lerp(pts[i], pts[i + 1], f - i);
        }

        static float Length(Vector3[] pts)
        {
            float l = 0f;
            for (int i = 1; i < pts.Length; i++) l += (pts[i] - pts[i - 1]).magnitude;
            return l;
        }

        void Rope(Vector3[] pts)
        {
            var go = new GameObject("Rope");
            go.transform.SetParent(root, false);
            var lr = go.AddComponent<LineRenderer>();
            lr.sharedMaterial = ropeMat;
            lr.useWorldSpace = true;
            lr.positionCount = pts.Length;
            lr.SetPositions(pts);
            lr.widthMultiplier = 0.03f;
            lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        void Pole(Vector3 topPoint)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            go.name = "Pole";
            Destroy(go.GetComponent<Collider>());
            go.transform.SetParent(root, false);
            go.transform.position = topPoint - Vector3.up * (PoleHeight * 0.5f - 0.1f);
            go.transform.localScale = new Vector3(0.1f, PoleHeight * 0.5f + 0.1f, 0.1f);
            go.GetComponent<MeshRenderer>().sharedMaterial = ropeMat;
        }

        /// <summary>Triangle pennants hanging from a line, colours in turn.</summary>
        static void Flags(MeshBuilder mb, Vector3[] pts, int seed)
        {
            float len = Length(pts);
            int n = Mathf.Max(3, Mathf.FloorToInt(len / 0.55f));
            for (int f = 1; f < n; f++)
            {
                float k = f / (float)n;
                Vector3 a = Along(pts, k - 0.17f / len), b = Along(pts, k + 0.17f / len);
                Vector3 tip = (a + b) * 0.5f - Vector3.up * 0.4f;
                mb.Tri(a, b, tip, FlagColors[(f + seed) % FlagColors.Length]);
            }
        }

        void Lanterns()
        {
            Mats();
            var mb = new MeshBuilder();
            int n = 0;
            for (int r = 0; r < ropes.Count; r++)
            {
                foreach (float k in new[] { 0.42f, 0.74f })
                {
                    Vector3 p = Along(ropes[r], k) - Vector3.up * 0.32f;
                    mb.Lantern(p, 0.15f, 0.22f);
                    n++;
                    // A few real lights (cheap: no shadows) so the square glows at night.
                    if (k > 0.5f && r % 3 == 0 && lights.Count < 4)
                    {
                        var lg = new GameObject("FestivalLight").AddComponent<Light>();
                        lg.transform.SetParent(root, false);
                        lg.transform.position = p;
                        lg.type = LightType.Point;
                        lg.range = 9f;
                        lg.color = new Color(1f, 0.72f, 0.42f);
                        lg.shadows = LightShadows.None;
                        lg.intensity = 0f;
                        lights.Add(lg);
                    }
                }
            }
            mb.Make("Lanterns", root, lanternMat);
            LanternCount = n;
        }

        void Ring()
        {
            Mats();
            var mb = new MeshBuilder();
            float y = baseY + bottleHeight * 0.42f;
            float r = bottleRadius + 0.08f;
            const int n = 28;
            var pts = new Vector3[n + 1];
            for (int i = 0; i <= n; i++)
            {
                float a = i / (float)n * Mathf.PI * 2f;
                pts[i] = new Vector3(centre.x + Mathf.Cos(a) * r, y - Mathf.Abs(Mathf.Sin(a * 3f)) * 0.18f, centre.z + Mathf.Sin(a) * r);
            }
            Rope(pts);
            for (int i = 0; i < n; i++)
            {
                Vector3 a = Vector3.Lerp(pts[i], pts[i + 1], 0.12f), b = Vector3.Lerp(pts[i], pts[i + 1], 0.88f);
                Vector3 outward = ((a + b) * 0.5f - new Vector3(centre.x, y, centre.z)); outward.y = 0f;
                Vector3 tip = (a + b) * 0.5f - Vector3.up * 0.45f + outward.normalized * 0.05f;
                mb.Tri(a, b, tip, FlagColors[i % FlagColors.Length]);
            }
            mb.Make("BottleBunting", root, flagMat);
            RingUp = true;
        }

        /// <summary>Unlit flags darken with the night; lanterns glow with the street lamps.</summary>
        void Tint()
        {
            if (!flagMat) return;
            var cycle = Vineyard.World.DayNightCycle.Instance;
            float night = cycle ? cycle.Night : 0f;
            float lamps = cycle ? cycle.Lamps : 0f;
            float glow = Mathf.Clamp01(Mathf.Max(lamps, bottle.FestivalLive ? 1f : 0f) * night + lamps * 0.5f);
            float k = Mathf.Lerp(1f, 0.38f, night) + glow * 0.18f;
            flagMat.color = new Color(k, k, k * 1.05f, 1f);
            lanternMat.color = Color.Lerp(new Color(0.85f, 0.8f, 0.72f), new Color(1.6f, 1.15f, 0.6f), glow);
            foreach (var l in lights) if (l) l.intensity = 2.2f * glow;
        }

        // ------------------------------------------------------------------ fireworks

        readonly List<ParticleSystem> bursts = new List<ParticleSystem>();
        int nextBurst;
        float nextLaunchAt;
        readonly List<Rocket> rockets = new List<Rocket>();
        static Texture2D spark;

        class Rocket { public Transform t; public TrailRenderer trail; public Vector3 from, to; public float at, dur; public bool done; }

        void Fireworks()
        {
            for (int i = rockets.Count - 1; i >= 0; i--)
            {
                var r = rockets[i];
                float k = (Time.time - r.at) / r.dur;
                if (!r.done)
                {
                    r.t.position = Vector3.Lerp(r.from, r.to, 1f - (1f - Mathf.Clamp01(k)) * (1f - Mathf.Clamp01(k)));
                    if (k >= 1f) { r.done = true; Burst(r.to); }
                }
                if (k >= 1f + r.trail.time + 0.1f) { Destroy(r.t.gameObject); rockets.RemoveAt(i); }
            }

            var cycle = Vineyard.World.DayNightCycle.Instance;
            float night = cycle ? cycle.Night : 1f;
            if (!bottle.FestivalLive || night < 0.3f || !measured) return;
            if (Time.time < nextLaunchAt) return;
            nextLaunchAt = Time.time + Random.Range(0.6f, 1.5f);
            Launch();
        }

        void Launch()
        {
            Mats();
            Vector2 off = Random.insideUnitCircle * 14f;
            Vector3 from = centre + new Vector3(off.x * 0.4f, 0.5f, off.y * 0.4f);
            Vector3 to = centre + new Vector3(off.x, bottleHeight + Random.Range(18f, 30f), off.y);
            var go = new GameObject("Rocket");
            go.transform.SetParent(root, false);
            go.transform.position = from;
            var tr = go.AddComponent<TrailRenderer>();
            tr.sharedMaterial = lanternMat;
            tr.time = 0.5f;
            tr.widthMultiplier = 0.12f;
            tr.widthCurve = AnimationCurve.Linear(0f, 1f, 1f, 0f);
            tr.colorGradient = Fade(new Color(1f, 0.85f, 0.55f));
            tr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            rockets.Add(new Rocket { t = go.transform, trail = tr, from = from, to = to, at = Time.time, dur = Random.Range(1.1f, 1.6f) });
            FireworksLaunched++;
        }

        static Gradient Fade(Color c)
        {
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(c, 0f), new GradientColorKey(c, 1f) },
                      new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0f, 1f) });
            return g;
        }

        void Burst(Vector3 at)
        {
            if (bursts.Count < 6) bursts.Add(MakeBurst());
            var ps = bursts[nextBurst++ % bursts.Count];
            ps.transform.position = at;
            var main = ps.main;
            Color a = SparkColors[Random.Range(0, SparkColors.Length)], b = SparkColors[Random.Range(0, SparkColors.Length)];
            main.startColor = new ParticleSystem.MinMaxGradient(a, b);
            ps.Emit(Random.Range(90, 140));
        }

        ParticleSystem MakeBurst()
        {
            var go = new GameObject("FireworkBurst");
            go.transform.SetParent(root, false);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.playOnAwake = false;
            main.loop = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startLifetime = new ParticleSystem.MinMaxCurve(1.3f, 2.1f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(7f, 11f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.35f, 0.6f);
            main.gravityModifier = 0.35f;
            main.maxParticles = 600;
            var em = ps.emission; em.enabled = false;
            var sh = ps.shape; sh.shapeType = ParticleSystemShapeType.Sphere; sh.radius = 0.2f;
            var drag = ps.limitVelocityOverLifetime; drag.enabled = true; drag.drag = 1.2f; drag.limit = 100f;
            var col = ps.colorOverLifetime; col.enabled = true;
            col.color = new ParticleSystem.MinMaxGradient(Fade(Color.white));
            var size = ps.sizeOverLifetime; size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 1f, 1f, 0.3f));
            var pr = go.GetComponent<ParticleSystemRenderer>();
            pr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            var mat = new Material(Shader.Find("Sprites/Default")) { name = "FireworkSpark (runtime)", mainTexture = Spark() };
            pr.sharedMaterial = mat;
            return ps;
        }

        /// <summary>A soft round dot (made once).</summary>
        static Texture2D Spark()
        {
            if (spark) return spark;
            const int n = 32;
            spark = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "Spark (runtime)" };
            var px = new Color[n * n];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float d = new Vector2(x - n / 2f + 0.5f, y - n / 2f + 0.5f).magnitude / (n / 2f);
                    float a = Mathf.Clamp01(1f - d);
                    px[y * n + x] = new Color(1f, 1f, 1f, a * a);
                }
            spark.SetPixels(px);
            spark.Apply();
            return spark;
        }

        // ------------------------------------------------------------------ banners

        string bannerTitle, bannerSub;
        float bannerAt = -99f;
        GameObject bannerGo;
        CanvasGroup bannerGroup;
        UnityEngine.UI.Text bannerTitleText, bannerSubText;

        /// <summary>Last festival banner shown (tests).</summary>
        public string LastBanner => bannerTitle;

        void Announce(int stage)
        {
            var phase = bottle.Festival;
            // The first look is silent: a late joiner (or the game start) should not get a pile of old news.
            if (shownStage < 0) { shownStage = stage; shownPhase = phase; return; }
            if (phase != shownPhase)
            {
                shownPhase = phase;
                shownStage = stage;
                switch (phase)
                {
                    case FestivalPhase.Ready:
                        Show($"{bottle.festivalGoal:N0} L! The Harvest Festival starts at nightfall", "Keep the bottle full — the whole village will want a glass");
                        break;
                    case FestivalPhase.Live:
                        Show("The Harvest Festival begins!", bottle.FestivalSummary);
                        break;
                    case FestivalPhase.Over:
                        Show("What a festival!", bottle.FestivalSummary + " · the vineyard goes on");
                        break;
                }
                return;
            }
            if (stage > shownStage)
            {
                shownStage = stage;
                string progress = $"{bottle.LitresPoured:N0} / {bottle.festivalGoal:N0} L for the Harvest Festival";
                switch (stage)
                {
                    case 1: Show("The village starts decorating", progress); break;
                    case 2: Show("Bunting all over the square", progress); break;
                    case 3: Show("Lanterns are up — almost there!", progress); break;
                }
            }
        }

        void Show(string title, string sub)
        {
            bannerTitle = title;
            bannerSub = sub;
            bannerAt = Time.unscaledTime;
        }

        float BannerAlpha
        {
            get
            {
                float age = Time.unscaledTime - bannerAt;
                if (bannerTitle == null || age >= BannerSeconds) return 0f;
                return Mathf.Clamp01(age / 0.25f) * Mathf.Clamp01((BannerSeconds - age) / 0.6f);
            }
        }

        /// <summary>Scene UI: a copy of the catch banner, a little higher up.</summary>
        void PushBanner()
        {
            var ui = GameUI.Instance;
            if (ui == null || ui.fishBanner == null || !ui.fishBanner.root) return;
            float a = BannerAlpha;
            if (!bannerGo)
            {
                if (a <= 0f) return;
                var src = ui.fishBanner.root.gameObject;
                bannerGo = Instantiate(src, src.transform.parent);
                bannerGo.name = "FestivalBanner (runtime)";
                var rt = (RectTransform)bannerGo.transform;
                rt.anchoredPosition = new Vector2(rt.anchoredPosition.x, -180f);
                bannerGroup = bannerGo.GetComponent<CanvasGroup>();
                var t = bannerGo.transform.Find("Title");
                var s = bannerGo.transform.Find("Sub");
                bannerTitleText = t ? t.GetComponent<UnityEngine.UI.Text>() : null;
                bannerSubText = s ? s.GetComponent<UnityEngine.UI.Text>() : null;
            }
            GameUI.Show(bannerGo, a > 0f);
            if (a <= 0f) return;
            if (bannerGroup) bannerGroup.alpha = a;
            GameUI.Set(bannerTitleText, bannerTitle, new Color(1f, 0.86f, 0.55f));
            GameUI.Set(bannerSubText, bannerSub);
        }

        /// <summary>Without the scene UI: the same banner drawn with IMGUI.</summary>
        void OnGUI()
        {
            if (GameUI.Instance != null) return;
            float a = BannerAlpha;
            if (a <= 0f) return;
            var old = GUI.color;
            float w = Screen.width;
            Rect title = new Rect(0, 150 * WineUI.Scale, w, 44 * WineUI.Scale);
            Rect sub = new Rect(0, title.yMax, w, 28 * WineUI.Scale);
            GUI.color = new Color(0f, 0f, 0f, 0.7f * a);
            WineUI.Text(new Rect(title.x + 2, title.y + 2, w, title.height), bannerTitle, Color.black, WineUI.Font(34), FontStyle.Bold, TextAnchor.MiddleCenter);
            WineUI.Text(new Rect(sub.x + 1, sub.y + 1, w, sub.height), bannerSub, Color.black, WineUI.Font(19), FontStyle.Normal, TextAnchor.MiddleCenter);
            GUI.color = new Color(1f, 1f, 1f, a);
            WineUI.Text(title, bannerTitle, new Color(1f, 0.86f, 0.55f), WineUI.Font(34), FontStyle.Bold, TextAnchor.MiddleCenter);
            WineUI.Text(sub, bannerSub, new Color(0.95f, 0.93f, 0.88f), WineUI.Font(19), FontStyle.Normal, TextAnchor.MiddleCenter);
            GUI.color = old;
        }

        // ------------------------------------------------------------------ mesh helper

        /// <summary>Collects coloured triangles (world space) into one mesh.</summary>
        class MeshBuilder
        {
            readonly List<Vector3> v = new List<Vector3>();
            readonly List<Color> c = new List<Color>();
            readonly List<int> t = new List<int>();

            public void Tri(Vector3 a, Vector3 b, Vector3 tip, Color col)
            {
                int i = v.Count;
                v.Add(a); v.Add(b); v.Add(tip);
                c.Add(col); c.Add(col); c.Add(col * 0.85f);
                t.Add(i); t.Add(i + 1); t.Add(i + 2);
            }

            /// <summary>A paper lantern: an eight-sided double cone, warm at the waist.</summary>
            public void Lantern(Vector3 p, float r, float h)
            {
                const int n = 8;
                Color waist = new Color(1f, 0.62f, 0.3f), end = new Color(0.62f, 0.16f, 0.2f);
                int top = v.Count; v.Add(p + Vector3.up * h * 0.5f); c.Add(end);
                int bottom = v.Count; v.Add(p - Vector3.up * h * 0.5f); c.Add(end);
                int ring = v.Count;
                for (int i = 0; i < n; i++)
                {
                    float a = i / (float)n * Mathf.PI * 2f;
                    v.Add(p + new Vector3(Mathf.Cos(a) * r, 0f, Mathf.Sin(a) * r));
                    c.Add(waist);
                }
                for (int i = 0; i < n; i++)
                {
                    int a = ring + i, b = ring + (i + 1) % n;
                    t.Add(top); t.Add(b); t.Add(a);
                    t.Add(bottom); t.Add(a); t.Add(b);
                }
            }

            public void Make(string name, Transform parent, Material mat)
            {
                if (v.Count == 0) return;
                var go = new GameObject(name);
                go.transform.SetParent(parent, false);
                var mesh = new Mesh { name = name + " (runtime)" };
                mesh.SetVertices(v);
                mesh.SetColors(c);
                mesh.SetTriangles(t, 0);
                mesh.RecalculateBounds();
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var r = go.AddComponent<MeshRenderer>();
                r.sharedMaterial = mat;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }
        }
    }
}
