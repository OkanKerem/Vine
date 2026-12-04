using UnityEngine;

namespace Vineyard.World
{
    /// <summary>
    /// Everything that lights up when the sun goes down: lantern glass + point lights, house windows,
    /// festoon bulbs over the square, uplights on the giant bottle, fireflies.
    ///
    /// Lamps come on one group at a time while <see cref="DayNightCycle.Lamps"/> rises, so the village
    /// lights up street by street during the sunset. Late at night some houses put their lights out.
    /// Materials are cloned at start (assets are never modified). Wired by Tools > Vineyard > Setup Day-Night.
    /// </summary>
    [DefaultExecutionOrder(-40)]
    public class VillageNightLights : MonoBehaviour
    {
        public DayNightCycle cycle;

        [Header("Lanterns (pack Lantern prefab: glass is sub-mesh 1)")]
        public Renderer[] lanterns;
        public Material lanternGlass;
        [ColorUsage(false, true)] public Color lanternGlow = new Color(4.0f, 2.35f, 0.85f);
        [Tooltip("Ignition group (0..groups-1) per lantern renderer.")]
        public int[] lanternGroup;

        [Header("Point lights")]
        public Light[] lamps;
        public float[] lampIntensity;
        [Tooltip("When in the sunset each lamp comes on (0 = first, 1 = last).")]
        public float[] lampOrder;
        [Tooltip("Candle-like flicker (lanterns). Festoons / uplights stay steady.")]
        public bool[] lampFlicker;

        [Header("House windows (palette cell of the window glass)")]
        public Renderer[] houses;
        public Material houseSource;
        [Tooltip("Palette cell (8 x 8 grid, from the bottom-left) used by the window panes.")]
        public Vector2Int windowCell = new Vector2Int(1, 6);
        [ColorUsage(false, true)] public Color windowGlow = new Color(2.4f, 1.35f, 0.55f);

        [Header("Festoons over the square")]
        public Renderer[] festoons;
        public Material bulbSource;
        [ColorUsage(false, true)] public Color bulbGlow = new Color(5.0f, 3.1f, 1.4f);

        [Header("Fireflies")]
        public ParticleSystem[] fireflies;
        public float fireflyRate = 7f;

        public const int Groups = 6;
        const int WindowGroups = 3;
        static readonly int EmissionId = Shader.PropertyToID("_EmissionColor");
        static readonly int EmissionMapId = Shader.PropertyToID("_EmissionMap");
        // Window groups: when they come on (lamp factor) and go dark again (time of day; 1 = stay on).
        static readonly float[] WindowOn = { 0.15f, 0.45f, 0.75f };
        static readonly float[] WindowOffAt = { 1f, 0.06f, 0.13f };

        Material[] glassGroups, windowGroups;
        Material bulbs;
        Texture2D windowMask;
        float[] groupLevel = new float[Groups];

        /// <summary>Tests: the lamp level of each ignition group (0..1).</summary>
        public float GroupLevel(int g) => groupLevel[Mathf.Clamp(g, 0, Groups - 1)];
        public float WindowLevel(int g) => windowGroups != null && g < windowGroups.Length ? windowLevels[g] : 0f;
        public Material WindowMaterial(int g) => windowGroups != null && g < windowGroups.Length ? windowGroups[g] : null;
        float[] windowLevels = new float[WindowGroups];

        void Awake()
        {
            if (cycle == null) cycle = GetComponent<DayNightCycle>() ?? FindAnyObjectByType<DayNightCycle>();

            if (lanternGlass != null && lanterns != null)
            {
                glassGroups = new Material[Groups];
                for (int g = 0; g < Groups; g++)
                {
                    glassGroups[g] = new Material(lanternGlass) { name = $"LanternGlass_{g} (runtime)" };
                    glassGroups[g].EnableKeyword("_EMISSION");
                }
                for (int i = 0; i < lanterns.Length; i++)
                {
                    var r = lanterns[i];
                    if (r == null) continue;
                    var mats = r.sharedMaterials;
                    for (int m = 0; m < mats.Length; m++)
                        if (mats[m] == lanternGlass) mats[m] = glassGroups[Group(lanternGroup, i)];
                    r.sharedMaterials = mats;
                }
            }

            if (houseSource != null && houses != null && houses.Length > 0)
            {
                windowMask = new Texture2D(8, 8, TextureFormat.RGBA32, false, false)
                {
                    name = "WindowMask (runtime)", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp,
                };
                var px = new Color32[64];
                for (int k = 0; k < 64; k++) px[k] = new Color32(0, 0, 0, 255);
                px[windowCell.y * 8 + windowCell.x] = new Color32(255, 255, 255, 255);
                windowMask.SetPixels32(px);
                windowMask.Apply(false, true);

                windowGroups = new Material[WindowGroups];
                for (int g = 0; g < WindowGroups; g++)
                {
                    windowGroups[g] = new Material(houseSource) { name = $"HouseWindows_{g} (runtime)" };
                    windowGroups[g].SetTexture(EmissionMapId, windowMask);
                    windowGroups[g].EnableKeyword("_EMISSION");
                    windowGroups[g].SetColor(EmissionId, Color.black);
                }
                for (int i = 0; i < houses.Length; i++)
                {
                    var r = houses[i];
                    if (r == null) continue;
                    int g = (int)(Hash(r.transform.position) * WindowGroups) % WindowGroups;
                    var mats = r.sharedMaterials;
                    for (int m = 0; m < mats.Length; m++)
                        if (mats[m] == houseSource) mats[m] = windowGroups[g];
                    r.sharedMaterials = mats;
                }
            }

            if (bulbSource != null && festoons != null && festoons.Length > 0)
            {
                bulbs = new Material(bulbSource) { name = "FestoonBulbs (runtime)" };
                bulbs.EnableKeyword("_EMISSION");
                foreach (var r in festoons)
                {
                    if (r == null) continue;
                    var mats = r.sharedMaterials;
                    for (int m = 0; m < mats.Length; m++) if (mats[m] == bulbSource) mats[m] = bulbs;
                    r.sharedMaterials = mats;
                }
            }

            if (lamps != null)
                foreach (var l in lamps) if (l != null) { l.intensity = 0f; l.enabled = false; }
        }

        void OnDestroy()
        {
            if (glassGroups != null) foreach (var m in glassGroups) if (m) Destroy(m);
            if (windowGroups != null) foreach (var m in windowGroups) if (m) Destroy(m);
            if (bulbs) Destroy(bulbs);
            if (windowMask) Destroy(windowMask);
        }

        static int Group(int[] groups, int i) => groups != null && i < groups.Length ? Mathf.Clamp(groups[i], 0, Groups - 1) : i % Groups;

        static float Hash(Vector3 p)
        {
            float h = Mathf.Sin(p.x * 12.9898f + p.z * 78.233f) * 43758.5453f;
            return h - Mathf.Floor(h);
        }

        static float Smooth(float a, float b, float x) { float u = Mathf.Clamp01((x - a) / (b - a)); return u * u * (3f - 2f * u); }

        /// <summary>Level (0..1) of a lamp that comes on at 'order' while the lamp factor rises.</summary>
        static float Ignite(float lamps, float order)
        {
            float start = order * 0.75f;
            return Smooth(start, start + 0.18f, lamps);
        }

        void LateUpdate()
        {
            if (cycle == null) return;
            float L = cycle.Lamps;
            float t = cycle.Time01;
            float time = Time.time;

            for (int g = 0; g < Groups; g++) groupLevel[g] = Ignite(L, (g + 0.5f) / Groups);

            if (glassGroups != null)
                for (int g = 0; g < Groups; g++)
                    glassGroups[g].SetColor(EmissionId, lanternGlow * groupLevel[g]);

            if (windowGroups != null)
                for (int g = 0; g < WindowGroups; g++)
                {
                    float on = Smooth(WindowOn[g], WindowOn[g] + 0.2f, L);
                    // lights out late at night: between the off time and dawn
                    float off = WindowOffAt[g] < 1f && t > WindowOffAt[g] - 0.01f && t < 0.3f ? Smooth(WindowOffAt[g], WindowOffAt[g] + 0.015f, t) : 0f;
                    windowLevels[g] = on * (1f - off);
                    windowGroups[g].SetColor(EmissionId, windowGlow * windowLevels[g]);
                }

            if (bulbs != null)
            {
                float b = Ignite(L, 0.35f);
                bulbs.SetColor(EmissionId, bulbGlow * b);
            }

            if (lamps != null)
                for (int i = 0; i < lamps.Length; i++)
                {
                    var l = lamps[i];
                    if (l == null) continue;
                    float level = Ignite(L, lampOrder != null && i < lampOrder.Length ? lampOrder[i] : 0.5f);
                    float flick = 1f;
                    if (lampFlicker != null && i < lampFlicker.Length && lampFlicker[i])
                    {
                        float seed = i * 7.31f;
                        flick = 0.93f + 0.07f * Mathf.PerlinNoise(time * 2.1f + seed, seed) + 0.025f * Mathf.Sin(time * 13f + seed * 3f);
                    }
                    float target = (lampIntensity != null && i < lampIntensity.Length ? lampIntensity[i] : 1f) * level * flick;
                    l.intensity = target;
                    l.enabled = target > 0.001f;
                }

            if (fireflies != null)
            {
                float f = Smooth(0.55f, 1f, cycle.Night);
                foreach (var ps in fireflies)
                {
                    if (ps == null) continue;
                    var em = ps.emission;
                    em.rateOverTimeMultiplier = fireflyRate * f;
                    if (f > 0.01f && !ps.isPlaying) ps.Play();
                }
            }
        }
    }
}
