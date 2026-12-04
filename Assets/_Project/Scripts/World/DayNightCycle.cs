using System;
using Mirror;
using UnityEngine;
using UnityEngine.Rendering;

namespace Vineyard.World
{
    /// <summary>
    /// Day / night cycle. Time of day is derived from Mirror's server-synced clock (NetworkTime.time) measured
    /// from the moment the host started the session (synced once on TeamUpgrades), so every client sees the same
    /// sunset and time only flows while a game is running.
    ///
    /// Time of day t: 0 = midnight, 0.25 = sunrise, 0.5 = noon, 0.75 = sunset.
    /// Real time is not spread evenly: the day, the sunset and the night each get their own duration
    /// (see <see cref="dayDuration"/> etc.), so the sunset can be a slow, visible process.
    ///
    /// Look is driven by <see cref="keys"/> (sun, sky, ambient, fog, grading weights, lamps), interpolated
    /// between neighbouring keys. Built by Tools > Vineyard > Setup Day-Night.
    /// </summary>
    [DefaultExecutionOrder(-50)]
    public class DayNightCycle : MonoBehaviour
    {
        public static DayNightCycle Instance { get; private set; }

        /// <summary>Tests / tools: pins the time of day (0..1). Null = follow the clock.</summary>
        public static float? OverrideTime01;

        [Header("Clock (real seconds)")]
        [Tooltip("Morning -> golden hour end (t 0.29 -> 0.71).")]
        public float dayDuration = 360f;
        [Tooltip("Golden hour end -> sunset -> blue hour -> night (t 0.71 -> 0.81). The slow part.")]
        public float duskDuration = 140f;
        [Tooltip("Night (t 0.81 -> 1.21, i.e. until first light).")]
        public float nightDuration = 200f;
        [Tooltip("First light -> sunrise -> morning (t 0.21 -> 0.29).")]
        public float dawnDuration = 60f;
        [Range(0f, 1f)] [Tooltip("Time of day when the server starts.")]
        public float startTime01 = 0.36f;

        [Header("Preview (Play Mode)")]
        public bool previewOverride;
        [Range(0f, 1f)] public float previewTime01 = 0.75f;
        [Tooltip("Editor / development builds: hold F9 to fast-forward, F10 jumps three hours. Local only.")]
        public bool devKeys = true;

        [Header("Sun / moon")]
        public Light sun;
        [Tooltip("Compass direction of the noon sun (degrees, +Z = 0, clockwise).")]
        public float noonAzimuth = 138f;
        public float sunMaxElevation = 58f;
        public float moonMaxElevation = 48f;
        public Color moonColor = new Color(0.62f, 0.72f, 1f);
        public float moonIntensity = 0.42f;

        [Header("Scene")]
        public Material skyMaterial;
        public Volume goldenVolume;
        public Volume nightVolume;
        public ReflectionProbe reflectionProbe;
        public float dayFogStart = 85f, dayFogEnd = 470f, nightFogStart = 30f, nightFogEnd = 260f;

        [Header("Look over the day")]
        public SkyKey[] keys;

        /// <summary>Current time of day, 0..1.</summary>
        public float Time01 { get; private set; }
        /// <summary>0 = full day, 1 = full night.</summary>
        public float Night { get; private set; }
        /// <summary>How much the village lamps want to be on (0..1).</summary>
        public float Lamps { get; private set; }
        /// <summary>The evaluated key for this frame.</summary>
        public SkyKey Current => cur;
        public Vector3 SunDirection { get; private set; }
        public Vector3 MoonDirection { get; private set; }

        public event Action<DayNightCycle> Changed;

        SkyKey cur = new SkyKey();
        Material skyInstance;
        double devOffset;      // seconds added by the dev keys
        float[] segStart, segEnd, segDur;
        float total;

        static readonly int ZenithId = Shader.PropertyToID("_ZenithColor");
        static readonly int HorizonId = Shader.PropertyToID("_HorizonColor");
        static readonly int GroundId = Shader.PropertyToID("_GroundColor");
        static readonly int GlowColorId = Shader.PropertyToID("_GlowColor");
        static readonly int GlowId = Shader.PropertyToID("_GlowStrength");
        static readonly int SunDirId = Shader.PropertyToID("_SunDir");
        static readonly int SunColorId = Shader.PropertyToID("_SunColor");
        static readonly int MoonDirId = Shader.PropertyToID("_MoonDir");
        static readonly int MoonColorId = Shader.PropertyToID("_MoonColor");
        static readonly int StarsId = Shader.PropertyToID("_StarIntensity");

        // ------------------------------------------------------------------ lifecycle

        void Awake()
        {
            Instance = this;
            if (keys == null || keys.Length < 2) keys = DefaultKeys();
            Array.Sort(keys, (a, b) => a.t.CompareTo(b.t));
            BuildSegments();
            if (skyMaterial != null)
            {
                // Never write into the material asset: work on a copy.
                skyInstance = new Material(skyMaterial) { name = skyMaterial.name + " (runtime)" };
                RenderSettings.skybox = skyInstance;
            }
            if (sun != null) RenderSettings.sun = sun;
            RenderSettings.ambientMode = AmbientMode.Trilight;
            Apply(CurrentTime01());
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
            if (skyInstance != null) Destroy(skyInstance);
        }

        void Update()
        {
            if (devKeys && (Application.isEditor || Debug.isDebugBuild)) DevKeys();
            Apply(CurrentTime01());
        }

        void DevKeys()
        {
            var kb = UnityEngine.InputSystem.Keyboard.current;
            if (kb == null) return;
            if (kb.f9Key.isPressed) devOffset += UnityEngine.Time.unscaledDeltaTime * 40.0;
            if (kb.f10Key.wasPressedThisFrame) devOffset += CycleSecondsFor(0.125f);
        }

        // ------------------------------------------------------------------ clock

        void BuildSegments()
        {
            // t ranges, unwrapped (night runs past 1.0).
            segStart = new[] { 0.21f, 0.29f, 0.71f, 0.81f };
            segEnd = new[] { 0.29f, 0.71f, 0.81f, 1.21f };
            segDur = new[] { Mathf.Max(1f, dawnDuration), Mathf.Max(1f, dayDuration), Mathf.Max(1f, duskDuration), Mathf.Max(1f, nightDuration) };
            total = segDur[0] + segDur[1] + segDur[2] + segDur[3];
        }

        /// <summary>
        /// Seconds since the session (host) started, shared by all peers: server time minus the start time the host
        /// synced on TeamUpgrades. 0 before a game is running (menu), so the day starts when the game starts.
        /// </summary>
        static double SessionSeconds()
        {
            if (!NetworkClient.active && !NetworkServer.active) return 0.0;
            double start = Vineyard.Upgrades.TeamUpgrades.SessionStartTime;
            if (start < 0.0) return 0.0;
            return System.Math.Max(0.0, NetworkTime.time - start);
        }

        /// <summary>Seconds into the cycle (measured from first light) for a time of day.</summary>
        float CycleSecondsFor(float t01)
        {
            float tu = t01 < segStart[0] ? t01 + 1f : t01;
            float acc = 0f;
            for (int i = 0; i < 4; i++)
            {
                if (tu <= segEnd[i]) return acc + (tu - segStart[i]) / (segEnd[i] - segStart[i]) * segDur[i];
                acc += segDur[i];
            }
            return 0f;
        }

        float TimeForCycleSeconds(double s)
        {
            float x = (float)(s % total);
            if (x < 0) x += total;
            for (int i = 0; i < 4; i++)
            {
                if (x <= segDur[i]) return Mathf.Repeat(Mathf.Lerp(segStart[i], segEnd[i], x / segDur[i]), 1f);
                x -= segDur[i];
            }
            return startTime01;
        }

        public float CurrentTime01()
        {
            if (OverrideTime01.HasValue) return Mathf.Repeat(OverrideTime01.Value, 1f);
            if (previewOverride) return previewTime01;
            if (segDur == null) BuildSegments();
            return TimeForCycleSeconds(SessionSeconds() + devOffset + CycleSecondsFor(startTime01));
        }

        /// <summary>Real seconds of one full day.</summary>
        public float CycleLength => total;

        /// <summary>"18:42" style clock text.</summary>
        public static string ClockText(float t01)
        {
            int m = Mathf.FloorToInt(Mathf.Repeat(t01, 1f) * 24f * 60f);
            return $"{m / 60:00}:{m % 60:00}";
        }

        // ------------------------------------------------------------------ look

        public static Vector3 OrbitDirection(float t01, float noonAzimuth, float maxElevation)
        {
            float th = (t01 - 0.25f) * Mathf.PI * 2f;
            float e = maxElevation * Mathf.Deg2Rad;
            float az = noonAzimuth * Mathf.Deg2Rad, azE = (noonAzimuth - 90f) * Mathf.Deg2Rad;
            var south = new Vector3(Mathf.Sin(az), 0f, Mathf.Cos(az));
            var east = new Vector3(Mathf.Sin(azE), 0f, Mathf.Cos(azE));
            return (east * Mathf.Cos(th) + south * (Mathf.Sin(th) * Mathf.Cos(e)) + Vector3.up * (Mathf.Sin(th) * Mathf.Sin(e))).normalized;
        }

        void Apply(float t)
        {
            Time01 = t;
            Evaluate(t, cur);
            Night = cur.night;
            Lamps = cur.lamps;

            SunDirection = OrbitDirection(t, noonAzimuth, sunMaxElevation);
            MoonDirection = OrbitDirection(t + 0.5f, noonAzimuth + 20f, moonMaxElevation);

            if (sun != null)
            {
                // Sun fades out before it touches the horizon (no light through the terrain); the moon takes over.
                float sunFade = Smooth(-0.005f, 0.07f, SunDirection.y);
                float moonFade = Smooth(0.03f, 0.18f, MoonDirection.y) * Mathf.Clamp01(cur.night * 1.25f);
                bool useSun = SunDirection.y > -0.02f;
                Vector3 dir = useSun ? SunDirection : MoonDirection;
                sun.transform.rotation = Quaternion.LookRotation(-dir, Vector3.up);
                if (useSun) { sun.color = cur.sunColor; sun.intensity = cur.sunIntensity * sunFade; sun.shadowStrength = 0.8f; }
                else { sun.color = moonColor; sun.intensity = moonIntensity * moonFade; sun.shadowStrength = 0.55f; }
                sun.enabled = sun.intensity > 0.001f;
            }

            RenderSettings.ambientSkyColor = cur.ambientSky;
            RenderSettings.ambientEquatorColor = cur.ambientEquator;
            RenderSettings.ambientGroundColor = cur.ambientGround;
            RenderSettings.fogColor = cur.fog;
            RenderSettings.fogStartDistance = Mathf.Lerp(dayFogStart, nightFogStart, cur.night);
            RenderSettings.fogEndDistance = Mathf.Lerp(dayFogEnd, nightFogEnd, cur.night);
            RenderSettings.reflectionIntensity = cur.reflections;
            if (reflectionProbe != null) reflectionProbe.intensity = cur.reflections;

            if (skyInstance != null)
            {
                skyInstance.SetColor(ZenithId, cur.zenith);
                skyInstance.SetColor(HorizonId, cur.horizon);
                skyInstance.SetColor(GroundId, cur.skyGround);
                skyInstance.SetColor(GlowColorId, cur.glowColor);
                skyInstance.SetFloat(GlowId, cur.glow);
                skyInstance.SetVector(SunDirId, SunDirection);
                skyInstance.SetColor(SunColorId, cur.sunColor * Mathf.Max(cur.sunIntensity, 0.6f) * 6f);
                skyInstance.SetVector(MoonDirId, MoonDirection);
                skyInstance.SetColor(MoonColorId, moonColor * 1.6f * Mathf.Clamp01(cur.night * 1.4f + 0.15f));
                skyInstance.SetFloat(StarsId, cur.stars);
            }

            if (goldenVolume != null) goldenVolume.weight = cur.golden;
            if (nightVolume != null) nightVolume.weight = cur.night;

            Changed?.Invoke(this);
        }

        static float Smooth(float a, float b, float x) { float u = Mathf.Clamp01((x - a) / (b - a)); return u * u * (3f - 2f * u); }

        void Evaluate(float t, SkyKey into)
        {
            // keys are sorted by t; between the last key and the first one the day wraps around.
            int n = keys.Length;
            int ia = n - 1;
            for (int i = 0; i < n; i++) if (keys[i].t <= t) ia = i;
            int ib = (ia + 1) % n;
            float ta = keys[ia].t, tb = keys[ib].t;
            float tt = t;
            if (tb <= ta) { tb += 1f; if (tt < ta) tt += 1f; }
            float u = tb - ta < 1e-5f ? 0f : Mathf.Clamp01((tt - ta) / (tb - ta));
            SkyKey a = keys[ia], b = keys[ib];
            SkyKey.Lerp(a, b, u, into);
        }

        // ------------------------------------------------------------------ keys

        [Serializable]
        public class SkyKey
        {
            [Range(0f, 1f)] public float t;
            public Color sunColor = Color.white;
            public float sunIntensity = 1f;
            [Header("Sky")]
            public Color zenith, horizon, skyGround, glowColor;
            public float glow;
            public float stars;
            [Header("Ambient / fog")]
            public Color ambientSky, ambientEquator, ambientGround, fog;
            public float reflections = 1f;
            [Header("Mood")]
            [Range(0f, 1f)] public float golden;
            [Range(0f, 1f)] public float night;
            [Range(0f, 1f)] public float lamps;

            public static void Lerp(SkyKey a, SkyKey b, float u, SkyKey o)
            {
                o.t = Mathf.Lerp(a.t, b.t, u);
                o.sunColor = Color.Lerp(a.sunColor, b.sunColor, u);
                o.sunIntensity = Mathf.Lerp(a.sunIntensity, b.sunIntensity, u);
                o.zenith = Color.Lerp(a.zenith, b.zenith, u);
                o.horizon = Color.Lerp(a.horizon, b.horizon, u);
                o.skyGround = Color.Lerp(a.skyGround, b.skyGround, u);
                o.glowColor = Color.Lerp(a.glowColor, b.glowColor, u);
                o.glow = Mathf.Lerp(a.glow, b.glow, u);
                o.stars = Mathf.Lerp(a.stars, b.stars, u);
                o.ambientSky = Color.Lerp(a.ambientSky, b.ambientSky, u);
                o.ambientEquator = Color.Lerp(a.ambientEquator, b.ambientEquator, u);
                o.ambientGround = Color.Lerp(a.ambientGround, b.ambientGround, u);
                o.fog = Color.Lerp(a.fog, b.fog, u);
                o.reflections = Mathf.Lerp(a.reflections, b.reflections, u);
                o.golden = Mathf.Lerp(a.golden, b.golden, u);
                o.night = Mathf.Lerp(a.night, b.night, u);
                o.lamps = Mathf.Lerp(a.lamps, b.lamps, u);
            }
        }

        static Color C(float r, float g, float b) => new Color(r, g, b, 1f);

        static SkyKey K(float t, Color sun, float sunI, Color zen, Color hor, Color gnd, Color glowC, float glow, float stars,
                        Color aSky, Color aEq, Color aGnd, Color fog, float refl, float golden, float night, float lamps)
            => new SkyKey
            {
                t = t, sunColor = sun, sunIntensity = sunI, zenith = zen, horizon = hor, skyGround = gnd, glowColor = glowC, glow = glow,
                stars = stars, ambientSky = aSky, ambientEquator = aEq, ambientGround = aGnd, fog = fog, reflections = refl,
                golden = golden, night = night, lamps = lamps,
            };

        /// <summary>
        /// The art direction: clear Mediterranean day, a long amber golden hour, a rose / violet sunset, a deep blue
        /// moonlit night that stays readable, warm lamps against cool shadows.
        /// </summary>
        public static SkyKey[] DefaultKeys()
        {
            var nightSun = C(0.62f, 0.72f, 1f);
            var nightAmbSky = C(0.17f, 0.21f, 0.38f);
            var nightAmbEq = C(0.12f, 0.13f, 0.24f);
            var nightAmbGnd = C(0.05f, 0.05f, 0.08f);
            return new[]
            {
                // midnight
                K(0.00f, nightSun, 0f, C(0.010f, 0.016f, 0.050f), C(0.050f, 0.070f, 0.150f), C(0.030f, 0.035f, 0.060f), C(0.10f, 0.12f, 0.25f), 0.00f, 1.00f,
                  nightAmbSky, nightAmbEq, nightAmbGnd, C(0.045f, 0.060f, 0.120f), 0.18f, 0f, 1f, 1f),
                // late night (some windows go dark, sky starts to lift)
                K(0.19f, nightSun, 0f, C(0.012f, 0.020f, 0.060f), C(0.060f, 0.080f, 0.170f), C(0.035f, 0.040f, 0.070f), C(0.12f, 0.14f, 0.28f), 0.05f, 0.95f,
                  nightAmbSky, nightAmbEq, nightAmbGnd, C(0.050f, 0.065f, 0.130f), 0.18f, 0f, 1f, 1f),
                // first light: indigo above, peach line on the horizon
                K(0.225f, C(1.00f, 0.55f, 0.40f), 0f, C(0.10f, 0.13f, 0.30f), C(0.78f, 0.52f, 0.48f), C(0.20f, 0.17f, 0.22f), C(1.00f, 0.55f, 0.42f), 0.45f, 0.35f,
                  C(0.32f, 0.33f, 0.50f), C(0.42f, 0.33f, 0.36f), C(0.10f, 0.09f, 0.10f), C(0.48f, 0.40f, 0.45f), 0.35f, 0.35f, 0.65f, 0.8f),
                // sunrise
                K(0.265f, C(1.00f, 0.62f, 0.38f), 0.75f, C(0.26f, 0.38f, 0.62f), C(1.00f, 0.72f, 0.52f), C(0.45f, 0.40f, 0.40f), C(1.00f, 0.62f, 0.40f), 0.55f, 0f,
                  C(0.50f, 0.52f, 0.66f), C(0.68f, 0.55f, 0.48f), C(0.22f, 0.19f, 0.16f), C(0.80f, 0.68f, 0.62f), 0.6f, 0.7f, 0.1f, 0.25f),
                // morning
                K(0.33f, C(1.00f, 0.86f, 0.70f), 1.30f, C(0.28f, 0.50f, 0.84f), C(0.72f, 0.82f, 0.92f), C(0.62f, 0.68f, 0.70f), C(1.00f, 0.88f, 0.70f), 0.12f, 0f,
                  C(0.62f, 0.71f, 0.85f), C(0.66f, 0.64f, 0.58f), C(0.33f, 0.30f, 0.24f), C(0.76f, 0.82f, 0.88f), 1f, 0.1f, 0f, 0f),
                // noon (matches the original daylight setup)
                K(0.50f, C(1.00f, 0.89f, 0.74f), 1.45f, C(0.26f, 0.50f, 0.86f), C(0.70f, 0.81f, 0.92f), C(0.62f, 0.68f, 0.70f), C(1.00f, 0.92f, 0.78f), 0.08f, 0f,
                  C(0.66f, 0.74f, 0.86f), C(0.66f, 0.63f, 0.55f), C(0.33f, 0.30f, 0.24f), C(0.76f, 0.82f, 0.88f), 1f, 0f, 0f, 0f),
                // afternoon, warming up
                K(0.64f, C(1.00f, 0.82f, 0.60f), 1.40f, C(0.28f, 0.48f, 0.80f), C(0.82f, 0.80f, 0.78f), C(0.62f, 0.62f, 0.62f), C(1.00f, 0.80f, 0.55f), 0.22f, 0f,
                  C(0.64f, 0.68f, 0.80f), C(0.72f, 0.64f, 0.52f), C(0.34f, 0.29f, 0.22f), C(0.82f, 0.80f, 0.80f), 0.95f, 0.35f, 0f, 0f),
                // golden hour: amber light, long shadows
                K(0.700f, C(1.00f, 0.74f, 0.48f), 1.30f, C(0.30f, 0.42f, 0.70f), C(1.00f, 0.74f, 0.50f), C(0.58f, 0.46f, 0.40f), C(1.00f, 0.60f, 0.30f), 0.65f, 0f,
                  C(0.60f, 0.62f, 0.74f), C(0.80f, 0.64f, 0.50f), C(0.32f, 0.26f, 0.19f), C(0.94f, 0.78f, 0.64f), 0.8f, 0.8f, 0f, 0f),
                // sunset: sun on the horizon, rose sky, first lamps
                K(0.738f, C(1.00f, 0.50f, 0.28f), 0.80f, C(0.24f, 0.26f, 0.50f), C(1.00f, 0.48f, 0.30f), C(0.40f, 0.26f, 0.26f), C(1.00f, 0.42f, 0.22f), 1.00f, 0f,
                  C(0.50f, 0.46f, 0.62f), C(0.74f, 0.48f, 0.42f), C(0.22f, 0.16f, 0.15f), C(0.82f, 0.54f, 0.46f), 0.6f, 0.9f, 0.15f, 0.15f),
                // dusk: afterglow, magenta horizon under a violet sky
                K(0.765f, C(1.00f, 0.40f, 0.25f), 0f, C(0.10f, 0.11f, 0.30f), C(0.72f, 0.32f, 0.38f), C(0.22f, 0.14f, 0.20f), C(0.95f, 0.35f, 0.30f), 0.70f, 0.08f,
                  C(0.34f, 0.30f, 0.50f), C(0.50f, 0.30f, 0.38f), C(0.12f, 0.09f, 0.11f), C(0.48f, 0.28f, 0.36f), 0.4f, 0.6f, 0.5f, 0.6f),
                // blue hour: deep blue, lamps fully on
                K(0.795f, nightSun, 0f, C(0.035f, 0.050f, 0.150f), C(0.200f, 0.170f, 0.330f), C(0.080f, 0.070f, 0.120f), C(0.45f, 0.22f, 0.35f), 0.25f, 0.45f,
                  C(0.22f, 0.24f, 0.44f), C(0.20f, 0.17f, 0.30f), C(0.07f, 0.06f, 0.09f), C(0.16f, 0.14f, 0.26f), 0.25f, 0.2f, 0.85f, 1f),
                // night
                K(0.84f, nightSun, 0f, C(0.012f, 0.020f, 0.060f), C(0.060f, 0.075f, 0.160f), C(0.035f, 0.040f, 0.070f), C(0.12f, 0.12f, 0.26f), 0.05f, 1f,
                  nightAmbSky, nightAmbEq, nightAmbGnd, C(0.050f, 0.062f, 0.125f), 0.18f, 0f, 1f, 1f),
            };
        }
    }
}
