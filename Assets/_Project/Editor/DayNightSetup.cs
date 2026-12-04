using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using Vineyard.Winery;
using Vineyard.World;

namespace Vineyard.EditorTools
{
    /// <summary>
    /// Tools > Vineyard > Setup Day-Night
    ///
    /// Adds the day / night cycle to Village.unity (idempotent: a previous setup is removed first):
    /// - DayNight object: DayNightCycle (sun + moon orbit, sky, ambient, fog, grading) + VillageNightLights
    /// - custom sky material (stars, moon, sunset glow), golden-hour and night Volumes (weights animated)
    /// - a warm point light in every lantern (they come on from the square outwards)
    /// - house windows glow (runtime material copy with an emission mask on the window-glass palette cell)
    /// - festoon bulb strings over the village square, uplights on the giant wine bottle, fireflies
    /// Also run by the Village builder after every rebuild.
    /// </summary>
    public static class DayNightSetup
    {
        const string Dir = "Assets/_Project/Generated/Village/DayNight";
        const string ShaderPath = "Assets/_Project/Shaders/VineyardSky.shader";
        const string PackLightMat = "Assets/OccaSoftware/Low Poly Fantasy Village/Materials/Light.mat";
        const string PackColorMat = "Assets/OccaSoftware/Low Poly Fantasy Village/Materials/Color.mat";
        const string RootName = "DayNight";

        static readonly Color LanternColor = new Color(1f, 0.62f, 0.30f);     // ~2300 K, oil-lamp warm
        static readonly Color BulbColor = new Color(1f, 0.70f, 0.40f);
        static readonly Color UplightColor = new Color(1f, 0.56f, 0.34f);

        [MenuItem("Tools/Vineyard/Setup Day-Night")]
        public static void SetupMenu()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) { EditorUtility.DisplayDialog("Day-Night", "Exit Play Mode first.", "OK"); return; }
            string s = SetupScene();
            EditorSceneManager.SaveOpenScenes();
            Debug.Log("[DayNight] " + s);
        }

        public static string SetupScene()
        {
            var scene = EditorSceneManager.GetActiveScene();
            var village = scene.GetRootGameObjects().FirstOrDefault(g => g.name == "Village");
            if (village == null) return "Village root not found — open Village.unity first.";
            var lighting = village.transform.Find("Lighting") ?? village.transform;

            // ---- remove a previous setup
            foreach (var t in village.GetComponentsInChildren<Transform>(true).Where(t => t && (t.name == RootName || t.name == "LanternLight")).ToList())
                if (t) Object.DestroyImmediate(t.gameObject);
            EnsureFolder(Dir);

            var sun = lighting.GetComponentsInChildren<Light>(true).FirstOrDefault(l => l.type == LightType.Directional);
            if (sun == null) return "No directional sun under Village/Lighting.";
            sun.lightmapBakeType = LightmapBakeType.Realtime;

            var root = new GameObject(RootName).transform;
            root.SetParent(lighting, false);
            var log = new List<string>();

            // ---- sky
            var shader = AssetDatabase.LoadAssetAtPath<Shader>(ShaderPath);
            Material sky = null;
            if (shader != null)
            {
                string skyPath = Dir + "/SkyDayNight.mat";
                sky = AssetDatabase.LoadAssetAtPath<Material>(skyPath);
                if (sky == null) { sky = new Material(shader); AssetDatabase.CreateAsset(sky, skyPath); }
                sky.shader = shader;
                EditorUtility.SetDirty(sky);
                RenderSettings.skybox = sky;
            }
            else log.Add("WARNING: sky shader missing");

            // ---- grading volumes (weights animated by the cycle)
            var golden = MakeVolume(root, "GoldenHourVolume", Dir + "/GoldenHourProfile.asset", 1, p =>
            {
                var smh = p.Add<ShadowsMidtonesHighlights>(true);
                smh.shadows.Override(new Vector4(0.96f, 0.92f, 1.06f, 0f));
                smh.highlights.Override(new Vector4(1.08f, 1.0f, 0.88f, 0.02f));
                var ca = p.Add<ColorAdjustments>(true); ca.saturation.Override(6f); ca.contrast.Override(8f); ca.postExposure.Override(0.05f);
                var wb = p.Add<WhiteBalance>(true); wb.temperature.Override(8f); wb.tint.Override(2f);
                var bloom = p.Add<Bloom>(true); bloom.intensity.Override(0.4f); bloom.threshold.Override(1.0f); bloom.scatter.Override(0.72f);
                bloom.tint.Override(new Color(1f, 0.85f, 0.7f));
                var vig = p.Add<Vignette>(true); vig.intensity.Override(0.22f); vig.color.Override(new Color(0.18f, 0.06f, 0.04f));
            });
            var night = MakeVolume(root, "NightVolume", Dir + "/NightProfile.asset", 2, p =>
            {
                // Cool shadows, warm highlights: lamps read as warm pools against a blue night.
                var smh = p.Add<ShadowsMidtonesHighlights>(true);
                smh.shadows.Override(new Vector4(0.88f, 0.94f, 1.18f, 0.02f));
                smh.midtones.Override(new Vector4(0.96f, 0.97f, 1.06f, 0f));
                smh.highlights.Override(new Vector4(1.12f, 1.0f, 0.86f, 0.03f));
                var ca = p.Add<ColorAdjustments>(true); ca.saturation.Override(8f); ca.contrast.Override(14f); ca.postExposure.Override(0.35f);
                var wb = p.Add<WhiteBalance>(true); wb.temperature.Override(-4f); wb.tint.Override(3f);
                var bloom = p.Add<Bloom>(true); bloom.intensity.Override(1.1f); bloom.threshold.Override(0.85f); bloom.scatter.Override(0.78f);
                bloom.tint.Override(new Color(1f, 0.8f, 0.6f));
                var vig = p.Add<Vignette>(true); vig.intensity.Override(0.3f); vig.smoothness.Override(0.45f); vig.color.Override(new Color(0.02f, 0.02f, 0.06f));
            });

            // ---- cycle
            var cycle = root.gameObject.AddComponent<DayNightCycle>();
            cycle.sun = sun;
            cycle.skyMaterial = sky;
            cycle.goldenVolume = golden;
            cycle.nightVolume = night;
            cycle.reflectionProbe = lighting.GetComponentInChildren<ReflectionProbe>(true);
            cycle.keys = DayNightCycle.DefaultKeys();

            var lights = root.gameObject.AddComponent<VillageNightLights>();
            lights.cycle = cycle;
            var lampList = new List<Light>();
            var lampI = new List<float>();
            var lampOrder = new List<float>();
            var lampFlicker = new List<bool>();
            void AddLamp(Light l, float intensity, float order, bool flicker)
            {
                lampList.Add(l); lampI.Add(intensity); lampOrder.Add(Mathf.Clamp01(order)); lampFlicker.Add(flicker);
            }

            var renderers = village.GetComponentsInChildren<MeshRenderer>(true);
            Vector3 squareC = SquareCenter(village);

            // ---- lanterns: glass emission groups + a point light each, lit from the square outwards
            var glass = AssetDatabase.LoadAssetAtPath<Material>(PackLightMat);
            var lanternR = renderers.Where(r => glass != null && r.sharedMaterials.Contains(glass)).ToList();
            float maxD = lanternR.Count == 0 ? 1f : lanternR.Max(r => Flat(r.bounds.center - squareC).magnitude);
            var groups = new List<int>();
            foreach (var r in lanternR)
            {
                var mf = r.GetComponent<MeshFilter>();
                int glassIndex = System.Array.IndexOf(r.sharedMaterials, glass);
                Vector3 pos = r.bounds.center;
                if (mf && mf.sharedMesh && glassIndex >= 0 && glassIndex < mf.sharedMesh.subMeshCount)
                    pos = r.transform.TransformPoint(mf.sharedMesh.GetSubMesh(glassIndex).bounds.center);
                float d = Flat(pos - squareC).magnitude / Mathf.Max(1f, maxD);
                float jitter = (Hash(pos) - 0.5f) * 0.25f;
                int g = Mathf.Clamp(Mathf.FloorToInt((Mathf.Sqrt(d) + jitter) * VillageNightLights.Groups), 0, VillageNightLights.Groups - 1);
                groups.Add(g);

                var lgo = new GameObject("LanternLight");
                lgo.transform.SetParent(r.transform, false);
                lgo.transform.position = pos;
                var l = lgo.AddComponent<Light>();
                l.type = LightType.Point;
                l.color = LanternColor;
                l.range = 10f;
                l.shadows = LightShadows.None;
                l.lightmapBakeType = LightmapBakeType.Realtime;
                l.renderMode = LightRenderMode.ForcePixel;
                l.intensity = 0f;
                AddLamp(l, 4.4f, (g + 0.5f) / VillageNightLights.Groups, true);
            }
            lights.lanterns = lanternR.ToArray();
            lights.lanternGlass = glass;
            lights.lanternGroup = groups.ToArray();
            log.Add($"{lanternR.Count} lanterns lit");

            // ---- house windows
            var colorMat = AssetDatabase.LoadAssetAtPath<Material>(PackColorMat);
            var houses = renderers.Where(r => colorMat != null && r.sharedMaterials.Contains(colorMat))
                                  .Where(r => { var mf = r.GetComponent<MeshFilter>(); return mf && mf.sharedMesh && System.IO.Path.GetFileName(AssetDatabase.GetAssetPath(mf.sharedMesh)).StartsWith("House"); })
                                  .ToArray();
            lights.houses = houses;
            lights.houseSource = colorMat;
            log.Add($"{houses.Length} houses with glowing windows");

            // ---- festoons over the square
            var bulbMat = MakeLit(Dir + "/FestoonBulb.mat", new Color(1f, 0.93f, 0.8f), 0.6f, emissive: true);
            var wireMat = MakeLit(Dir + "/FestoonWire.mat", new Color(0.09f, 0.07f, 0.06f), 0.2f, emissive: false);
            var festoons = BuildFestoons(village, root, squareC, bulbMat, wireMat, out var festoonLights);
            foreach (var l in festoonLights) AddLamp(l, 1.4f, 0.3f, false);
            lights.festoons = festoons.ToArray();
            lights.bulbSource = bulbMat;
            log.Add($"{festoons.Count} festoon strings, {festoonLights.Count} bulb lights");

            // ---- giant bottle uplights
            var bottle = village.GetComponentInChildren<GiantWineBottleController>(true);
            if (bottle != null)
            {
                Bounds b = bottle.glass != null ? bottle.glass.bounds : BoundsOf(bottle.gameObject);
                float radius = Mathf.Max(b.extents.x, b.extents.z);
                float baseY = b.min.y;
                for (int k = 0; k < 3; k++)
                {
                    float a = (k / 3f) * Mathf.PI * 2f + 0.5f;
                    var p = new Vector3(b.center.x + Mathf.Cos(a) * (radius + 0.9f), baseY + 0.15f, b.center.z + Mathf.Sin(a) * (radius + 0.9f));
                    var go = new GameObject($"BottleUplight_{k + 1}");
                    go.transform.SetParent(root, false);
                    go.transform.position = p;
                    go.transform.rotation = Quaternion.LookRotation(new Vector3(b.center.x, b.center.y + b.extents.y * 0.35f, b.center.z) - p);
                    var l = go.AddComponent<Light>();
                    l.type = LightType.Spot;
                    l.color = UplightColor;
                    l.range = b.size.y * 1.6f + 4f;
                    l.spotAngle = 62f; l.innerSpotAngle = 30f;
                    l.shadows = LightShadows.None;
                    l.lightmapBakeType = LightmapBakeType.Realtime;
                    l.renderMode = LightRenderMode.ForcePixel;
                    l.intensity = 0f;
                    AddLamp(l, 6f, 0f, false);
                }
                log.Add("bottle uplights x3");
            }

            // ---- fireflies over the vineyard and the meadows by the stream
            var ffMat = FireflyMaterial();
            var ff = new List<ParticleSystem>();
            var vineyard = village.GetComponentInChildren<VineyardController>(true);
            if (vineyard != null) ff.Add(Fireflies(root, "Fireflies_Vineyard", BoundsOf(vineyard.gameObject, vineyard.vines?.Select(v => v ? v.gameObject : null)), ffMat, 60));
            var water = village.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == "Water");
            if (water != null && water.GetComponentsInChildren<Renderer>().Length > 0)
            {
                var wb = BoundsOf(water.gameObject);
                wb.Expand(new Vector3(6f, 0f, 6f));
                ff.Add(Fireflies(root, "Fireflies_Stream", wb, ffMat, 70));
            }
            ff.Add(Fireflies(root, "Fireflies_Square", new Bounds(squareC + Vector3.up * 1.2f, new Vector3(34f, 2.4f, 34f)), ffMat, 40));
            lights.fireflies = ff.Where(p => p).ToArray();
            log.Add($"{lights.fireflies.Length} firefly swarms");

            lights.lamps = lampList.ToArray();
            lights.lampIntensity = lampI.ToArray();
            lights.lampOrder = lampOrder.ToArray();
            lights.lampFlicker = lampFlicker.ToArray();

            EditorUtility.SetDirty(cycle); EditorUtility.SetDirty(lights);
            EditorSceneManager.MarkSceneDirty(scene);
            AssetDatabase.SaveAssets();
            return $"day/night ready: {lampList.Count} realtime lights, " + string.Join(", ", log);
        }

        // ================================================================== festoons

        static List<Renderer> BuildFestoons(GameObject village, Transform root, Vector3 squareC, Material bulb, Material wire, out List<Light> lights)
        {
            lights = new List<Light>();
            var result = new List<Renderer>();
            var parent = new GameObject("Festoons").transform;
            parent.SetParent(root, false);

            Vector3 Top(Transform t)
            {
                var b = BoundsOf(t.gameObject);
                // Attach just under the top of the post, on the post side (not the hanging lamp).
                return new Vector3(t.position.x, b.max.y - 0.12f, t.position.z);
            }
            var square = village.GetComponentsInChildren<Transform>(true).Where(t => t.name == "SquareLantern").ToList();
            var bottleL = village.GetComponentsInChildren<Transform>(true).Where(t => t.name == "BottleLantern").ToList();
            if (square.Count < 2) return result;

            var spans = new List<(Vector3 a, Vector3 b)>();
            // Ring around the square between neighbouring lanterns.
            var ring = square.OrderBy(t => Mathf.Atan2(t.position.z - squareC.z, t.position.x - squareC.x)).ToList();
            for (int i = 0; i < ring.Count; i++)
            {
                var a = ring[i]; var b = ring[(i + 1) % ring.Count];
                float d = Flat(a.position - b.position).magnitude;
                if (d > 3f && d < 17f) spans.Add((Top(a), Top(b)));
            }
            // Spokes: each square lantern to the nearest lantern on the bottle foundation (a canopy over the square).
            if (bottleL.Count > 0)
                foreach (var s in square)
                {
                    var n = bottleL.OrderBy(b => Flat(b.position - s.position).sqrMagnitude).First();
                    float d = Flat(n.position - s.position).magnitude;
                    if (d < 14f) spans.Add((Top(s), Top(n)));
                }

            int k = 0;
            foreach (var (a, b) in spans)
            {
                var mesh = FestoonMesh(a, b, out var lightPoints);
                mesh.name = $"Festoon_{++k:00}";
                string path = $"{Dir}/{mesh.name}.asset";
                AssetDatabase.DeleteAsset(path);
                AssetDatabase.CreateAsset(mesh, path);
                var go = new GameObject(mesh.name);
                go.transform.SetParent(parent, false);
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var r = go.AddComponent<MeshRenderer>();
                r.sharedMaterials = new[] { wire, bulb };
                r.shadowCastingMode = ShadowCastingMode.Off;
                r.receiveShadows = false;
                result.Add(r);
                foreach (var p in lightPoints)
                {
                    var lgo = new GameObject("BulbLight");
                    lgo.transform.SetParent(go.transform, false);
                    lgo.transform.position = p + Vector3.down * 0.25f;
                    var l = lgo.AddComponent<Light>();
                    l.type = LightType.Point; l.color = BulbColor; l.range = 6.5f;
                    l.shadows = LightShadows.None; l.lightmapBakeType = LightmapBakeType.Realtime; l.renderMode = LightRenderMode.ForcePixel;
                    l.intensity = 0f;
                    lights.Add(l);
                }
            }
            return result;
        }

        /// <summary>Wire (thin square tube along a catenary-like sag) + bulbs (small octahedra). World-space positions.</summary>
        static Mesh FestoonMesh(Vector3 a, Vector3 b, out List<Vector3> lightPoints)
        {
            float span = Vector3.Distance(a, b);
            float sag = 0.35f + span * 0.07f;
            int segs = Mathf.Max(8, Mathf.CeilToInt(span / 0.25f));
            Vector3 P(float u) => Vector3.Lerp(a, b, u) + Vector3.down * (sag * 4f * u * (1f - u));

            var v = new List<Vector3>(); var n = new List<Vector3>();
            var wireT = new List<int>(); var bulbT = new List<int>();
            const float wr = 0.012f;
            for (int i = 0; i <= segs; i++)
            {
                float u = i / (float)segs;
                Vector3 p = P(u), fwd = (P(Mathf.Min(1f, u + 0.01f)) - P(Mathf.Max(0f, u - 0.01f))).normalized;
                Vector3 side = Vector3.Cross(fwd, Vector3.up).normalized, upv = Vector3.Cross(side, fwd);
                for (int s = 0; s < 4; s++)
                {
                    float ang = s * Mathf.PI * 0.5f;
                    Vector3 off = side * Mathf.Cos(ang) + upv * Mathf.Sin(ang);
                    v.Add(p + off * wr); n.Add(off);
                }
                if (i < segs)
                    for (int s = 0; s < 4; s++)
                    {
                        int i0 = i * 4 + s, i1 = i * 4 + (s + 1) % 4, j0 = i0 + 4, j1 = i1 + 4;
                        wireT.AddRange(new[] { i0, j0, i1, i1, j0, j1 });
                    }
            }

            // Bulbs every ~0.6 m, hanging just under the wire.
            int bulbs = Mathf.Max(3, Mathf.RoundToInt(span / 0.6f));
            lightPoints = new List<Vector3>();
            int lightEvery = Mathf.Max(3, Mathf.RoundToInt(5.5f / (span / bulbs)));
            Vector3[] oct = { Vector3.up, Vector3.down, Vector3.left, Vector3.right, Vector3.forward, Vector3.back };
            int[,] faces = { { 0, 4, 3 }, { 0, 3, 5 }, { 0, 5, 2 }, { 0, 2, 4 }, { 1, 3, 4 }, { 1, 5, 3 }, { 1, 2, 5 }, { 1, 4, 2 } };
            for (int k = 1; k < bulbs; k++)
            {
                float u = k / (float)bulbs;
                Vector3 c = P(u) + Vector3.down * 0.07f;
                if (k % lightEvery == lightEvery / 2) lightPoints.Add(c);
                for (int f = 0; f < 8; f++)
                {
                    Vector3 p0 = oct[faces[f, 0]], p1 = oct[faces[f, 1]], p2 = oct[faces[f, 2]];
                    Vector3 fn = Vector3.Cross(p1 - p0, p2 - p0).normalized;
                    int bi = v.Count;
                    var sc = new Vector3(0.045f, 0.065f, 0.045f);
                    v.Add(c + Vector3.Scale(p0, sc)); v.Add(c + Vector3.Scale(p1, sc)); v.Add(c + Vector3.Scale(p2, sc));
                    n.Add(fn); n.Add(fn); n.Add(fn);
                    bulbT.AddRange(new[] { bi, bi + 1, bi + 2 });
                }
            }
            if (lightPoints.Count == 0) lightPoints.Add(P(0.5f));

            var mesh = new Mesh { indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            mesh.SetVertices(v); mesh.SetNormals(n);
            mesh.subMeshCount = 2;
            mesh.SetTriangles(wireT, 0); mesh.SetTriangles(bulbT, 1);
            mesh.RecalculateBounds();
            return mesh;
        }

        // ================================================================== fireflies

        static Material FireflyMaterial()
        {
            string texPath = Dir + "/FireflyDot.png";
            if (!System.IO.File.Exists(texPath))
            {
                var tex = new Texture2D(32, 32, TextureFormat.RGBA32, false);
                for (int y = 0; y < 32; y++)
                    for (int x = 0; x < 32; x++)
                    {
                        float d = new Vector2(x - 15.5f, y - 15.5f).magnitude / 15.5f;
                        float a = Mathf.Clamp01(1f - d);
                        a = a * a * a;
                        tex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
                    }
                System.IO.File.WriteAllBytes(texPath, tex.EncodeToPNG());
                Object.DestroyImmediate(tex);
                AssetDatabase.ImportAsset(texPath);
            }
            var dot = AssetDatabase.LoadAssetAtPath<Texture2D>(texPath);
            string path = Dir + "/Firefly.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            var sh = Shader.Find("Universal Render Pipeline/Particles/Unlit");
            if (mat == null) { mat = new Material(sh); AssetDatabase.CreateAsset(mat, path); }
            mat.shader = sh;
            mat.SetTexture("_BaseMap", dot);
            mat.SetColor("_BaseColor", new Color(1f, 1f, 1f, 1f));
            // Additive transparent (URP's own GUI helpers set the matching keywords / blend state).
            mat.SetFloat("_Surface", 1f);
            mat.SetFloat("_Blend", 2f);
            mat.SetFloat("_ZWrite", 0f);
            BaseShaderGUI.SetMaterialKeywords(mat, UnityEditor.Rendering.Universal.ShaderGUI.ParticleGUI.SetMaterialKeywords);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        static ParticleSystem Fireflies(Transform root, string name, Bounds area, Material mat, int max)
        {
            var go = new GameObject(name);
            go.transform.SetParent(root, false);
            go.transform.position = new Vector3(area.center.x, area.min.y + 0.4f, area.center.z);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.loop = true; main.playOnAwake = true;
            main.startLifetime = new ParticleSystem.MinMaxCurve(4f, 8f);
            main.startSpeed = 0f;
            main.startSize = new ParticleSystem.MinMaxCurve(0.05f, 0.09f);
            main.startColor = new ParticleSystem.MinMaxGradient(new Color(1.6f, 2.2f, 0.6f, 1f), new Color(2.2f, 1.8f, 0.5f, 1f));
            main.maxParticles = max;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.scalingMode = ParticleSystemScalingMode.Hierarchy;
            var em = ps.emission; em.rateOverTime = 0f;
            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Box;
            shape.scale = new Vector3(Mathf.Max(4f, area.size.x), 1.6f, Mathf.Max(4f, area.size.z));
            shape.position = new Vector3(0f, 0.8f, 0f);
            var noise = ps.noise; noise.enabled = true; noise.strength = 0.6f; noise.frequency = 0.35f; noise.scrollSpeed = 0.2f;
            // Blink: fade in, pulse, fade out.
            var col = ps.colorOverLifetime; col.enabled = true;
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                      new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.15f), new GradientAlphaKey(0.2f, 0.35f), new GradientAlphaKey(1f, 0.55f), new GradientAlphaKey(0.9f, 0.8f), new GradientAlphaKey(0f, 1f) });
            col.color = g;
            var r = go.GetComponent<ParticleSystemRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = ShadowCastingMode.Off; r.receiveShadows = false;
            r.renderMode = ParticleSystemRenderMode.Billboard;
            return ps;
        }

        // ================================================================== helpers

        static Volume MakeVolume(Transform parent, string name, string profilePath, int priority, System.Action<VolumeProfile> fill)
        {
            AssetDatabase.DeleteAsset(profilePath);
            var profile = ScriptableObject.CreateInstance<VolumeProfile>();
            AssetDatabase.CreateAsset(profile, profilePath);
            fill(profile);
            foreach (var c in profile.components) { c.name = c.GetType().Name; AssetDatabase.AddObjectToAsset(c, profile); }
            EditorUtility.SetDirty(profile);
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var vol = go.AddComponent<Volume>();
            vol.isGlobal = true; vol.priority = priority; vol.weight = 0f;
            vol.sharedProfile = profile;
            return vol;
        }

        static Material MakeLit(string path, Color baseColor, float smooth, bool emissive)
        {
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            var sh = Shader.Find("Universal Render Pipeline/Lit");
            if (mat == null) { mat = new Material(sh); AssetDatabase.CreateAsset(mat, path); }
            mat.shader = sh;
            mat.SetColor("_BaseColor", baseColor);
            mat.SetFloat("_Smoothness", smooth);
            if (emissive) { mat.SetColor("_EmissionColor", Color.black); mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None; }
            BaseShaderGUI.SetMaterialKeywords(mat);
            if (emissive) mat.EnableKeyword("_EMISSION");
            EditorUtility.SetDirty(mat);
            return mat;
        }

        static Vector3 SquareCenter(GameObject village)
        {
            var bottle = village.GetComponentInChildren<GiantWineBottleController>(true);
            if (bottle != null) return bottle.transform.position;
            var sq = village.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == "VillageSquare");
            return sq ? sq.position : Vector3.zero;
        }

        static Bounds BoundsOf(GameObject go, IEnumerable<GameObject> extra = null)
        {
            var rs = go.GetComponentsInChildren<Renderer>(true).AsEnumerable();
            if (extra != null) rs = rs.Concat(extra.Where(e => e).SelectMany(e => e.GetComponentsInChildren<Renderer>(true)));
            var list = rs.Where(r => r is MeshRenderer || r is SkinnedMeshRenderer).ToList();
            if (list.Count == 0) return new Bounds(go.transform.position, Vector3.one);
            var b = list[0].bounds;
            foreach (var r in list) b.Encapsulate(r.bounds);
            return b;
        }

        static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0f, v.z);

        static float Hash(Vector3 p)
        {
            float h = Mathf.Sin(p.x * 12.9898f + p.z * 78.233f) * 43758.5453f;
            return h - Mathf.Floor(h);
        }

        static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            string parent = System.IO.Path.GetDirectoryName(path).Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, System.IO.Path.GetFileName(path));
        }
    }
}
