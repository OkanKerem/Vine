using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using Mirror;
using Unity.AI.Navigation;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;
using Vineyard.Bar;
using Vineyard.Drinks;
using Vineyard.Recipes;
using Vineyard.Winery;

namespace Vineyard.EditorTools
{
    /// <summary>
    /// Tools > Vineyard > Setup Recipes. Idempotent.
    ///
    ///  * Resources/Drinks: the ten recipes as <see cref="Drink"/> prefabs. Wine.prefab (Donkey Killer) and Raki.prefab
    ///    (Fisherman's Tears) keep their ids, numbers and models: only their recipe fields and names are written.
    ///  * Village/Recipes (rebuilt on every run): the mixer (Assets/AlcoholMixer.fbx) and the market stall (three
    ///    crates with the goods on top), outside the meyhane on either side of its door. Put an empty GameObject named
    ///    "MixerSpot" / "MarketSpot" in the scene to choose the spots yourself (forward = the side players come from).
    ///  * Logs/RecipeSetup: a report (with the mixer model's parts) and screenshots.
    /// </summary>
    public static class RecipeSetup
    {
        const string MixerFbx = "Assets/AlcoholMixer.fbx";
        const string CratePrefab = "Assets/OccaSoftware/Low Poly Fantasy Village/Prefabs/Crate.prefab";
        const string BottleFbx = "Assets/CreamBottle/Rakı.fbx";
        const string JarPrefab = "Assets/Dining Set/Prefabs/GlassJar.prefab";
        /// <summary>Goods_&lt;ResourceType&gt;.fbx, Market_Awning.fbx, Market_Sign.fbx: made by Art/market_goods.py.</summary>
        const string MarketArtDir = "Assets/_Project/Art/Market";
        const string DrinkDir = "Assets/_Project/Resources/Drinks";
        const string MatDir = "Assets/_Project/Generated/Recipes";
        const string RootName = "Recipes";
        const string ShotDir = "Logs/RecipeSetup";

        static readonly StringBuilder report = new StringBuilder();
        static void Log(string s) => report.AppendLine(s);

        [MenuItem("Tools/Vineyard/Setup Recipes")]
        public static void Menu()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                EditorUtility.DisplayDialog("Recipes", "Exit Play Mode first.", "OK");
                return;
            }
            Debug.Log("[Recipes] " + SetupAll());
        }

        public static string SetupAll()
        {
            report.Clear();
            string drinks = SetupDrinks();
            string scene = SetupScene(out var mixer, out var stall);
            EditorSceneManager.SaveOpenScenes();
            string shots = Screenshots(mixer, stall);
            Directory.CreateDirectory(ShotDir);
            string s = $"{drinks} | {scene} | {shots}";
            File.WriteAllText(Path.Combine(ShotDir, "report.txt"), $"{s}\n\n{report}");
            return s;
        }

        // ================================================================== drinks

        struct Def
        {
            public string id, name, kind, description;
            public ResourceType[] ing;
            public RecipeStep[] steps;
            public int taste, strength;
            public float pricePerLitre;
            public Color color;
        }

        static Color C(int rgb, float a = 0.92f) => new Color(((rgb >> 16) & 255) / 255f, ((rgb >> 8) & 255) / 255f, (rgb & 255) / 255f, a);

        /// <summary>The recipe list (simplified for play, not real recipes), in book order.</summary>
        static readonly Def[] Defs =
        {
            new Def { id = "Wine", name = "Donkey Killer", kind = "Cheap red wine", ing = new[] { ResourceType.Grapes },
                      steps = new[] { RecipeStep.Press, RecipeStep.Ferment } },
            new Def { id = "GrandmasSecret", name = "Grandma's Secret", kind = "Special red wine", ing = new[] { ResourceType.Grapes, ResourceType.Sugar },
                      steps = new[] { RecipeStep.Press, RecipeStep.Ferment }, taste = 8, strength = 5, pricePerLitre = 4f, color = C(0x6A1424),
                      description = "Grandma never told anyone how much sugar goes in. Sweet, dark and dangerous." },
            new Def { id = "WhiteSunset", name = "White Sunset", kind = "White wine", ing = new[] { ResourceType.WhiteGrapes },
                      steps = new[] { RecipeStep.Press, RecipeStep.Ferment }, taste = 7, strength = 4, pricePerLitre = 3f, color = C(0xE8D98A),
                      description = "Pale gold and crisp, best drunk while the sun goes down over the vineyard." },
            new Def { id = "FirstKiss", name = "First Kiss", kind = "Rosé", ing = new[] { ResourceType.Grapes, ResourceType.WhiteGrapes },
                      steps = new[] { RecipeStep.Press, RecipeStep.Ferment }, taste = 7, strength = 4, pricePerLitre = 3.5f, color = C(0xE79AA4),
                      description = "Red and white grapes pressed together. Light, pink and a little shy." },
            new Def { id = "Raki", name = "Fisherman's Tears", kind = "Rakı", ing = new[] { ResourceType.Grapes, ResourceType.Anise },
                      steps = new[] { RecipeStep.Press, RecipeStep.Ferment, RecipeStep.Distill } },
            new Def { id = "GoldenHarvest", name = "Golden Harvest", kind = "Beer", ing = new[] { ResourceType.Barley, ResourceType.Hops },
                      steps = new[] { RecipeStep.Mill, RecipeStep.Ferment }, taste = 6, strength = 3, pricePerLitre = 2.5f, color = C(0xE0A933),
                      description = "Barley and hops, cold and golden. What the harvest crew drinks at noon." },
            new Def { id = "MidnightChoir", name = "Midnight Choir", kind = "Stout", ing = new[] { ResourceType.Barley, ResourceType.Hops },
                      steps = new[] { RecipeStep.Mill, RecipeStep.Roast, RecipeStep.Ferment }, taste = 7, strength = 4, pricePerLitre = 3.5f, color = C(0x2A1A12),
                      description = "The barley is left in the grain station until it roasts black. Two of these and the tavern sings." },
            new Def { id = "LostBarrel", name = "The Lost Barrel", kind = "Whisky", ing = new[] { ResourceType.Barley },
                      steps = new[] { RecipeStep.Mill, RecipeStep.Ferment, RecipeStep.Distill, RecipeStep.Age }, taste = 9, strength = 9, pricePerLitre = 10f, color = C(0xB5651D),
                      description = "Malted, fermented, distilled, then forgotten in a barrel for years. Worth the wait." },
            new Def { id = "SexOnTheBeach", name = "Sex on the Beach", kind = "Cocktail", ing = new[] { ResourceType.Vodka, ResourceType.PeachLiqueur, ResourceType.FruitJuice },
                      steps = new[] { RecipeStep.Mix }, taste = 8, strength = 6, pricePerLitre = 6f, color = C(0xF27D45),
                      description = "Vodka, peach liqueur and fruit juice, equal parts, cranked in the mixer. Tastes like holidays." },
            new Def { id = "OneLastDance", name = "One Last Dance", kind = "Special wine", ing = new[] { ResourceType.WhiteGrapes, ResourceType.Sugar },
                      steps = new[] { RecipeStep.Press, RecipeStep.Ferment, RecipeStep.Age }, taste = 10, strength = 6, pricePerLitre = 12f, color = C(0xD9B44A),
                      description = "Sweet white wine aged in oak. Saved for the end of the festival." },
        };

        /// <summary>Writes the recipe fields; new prefabs also get their numbers. Wine / Raki keep theirs.</summary>
        static string SetupDrinks()
        {
            if (!AssetDatabase.IsValidFolder(DrinkDir)) AssetDatabase.CreateFolder("Assets/_Project/Resources", "Drinks");
            int made = 0, updated = 0;
            for (int i = 0; i < Defs.Length; i++)
            {
                var def = Defs[i];
                string path = $"{DrinkDir}/{def.id}.prefab";
                bool exists = AssetDatabase.LoadAssetAtPath<GameObject>(path) != null;
                var root = exists ? PrefabUtility.LoadPrefabContents(path) : new GameObject(def.id);
                try
                {
                    var d = root.GetComponent<Drink>() ?? root.AddComponent<Drink>();
                    d.displayName = def.name;
                    d.kind = def.kind;
                    d.ingredients = def.ing;
                    d.steps = def.steps;
                    d.bookOrder = i;
                    d.recipe = $"{string.Join(" + ", def.ing.Select(RecipeBook.IngredientName))}: {string.Join(" → ", def.steps.Select(RecipeBook.StepName))}";
                    if (!exists)
                    {
                        d.taste = def.taste; d.drunkenness = def.strength; d.pricePerLitre = def.pricePerLitre;
                        d.liquidColor = def.color; d.description = def.description;
                        d.amount = 1; d.price = Mathf.Max(1, Mathf.RoundToInt(def.pricePerLitre));
                    }
                    PrefabUtility.SaveAsPrefabAsset(root, path);
                    if (exists) updated++; else made++;
                }
                finally
                {
                    if (exists) PrefabUtility.UnloadPrefabContents(root); else Object.DestroyImmediate(root);
                }
            }
            AssetDatabase.SaveAssets();
            Log($"Drinks: {made} new, {updated} updated");
            return $"drinks: {made} new, {updated} updated";
        }

        // ================================================================== scene

        static string SetupScene(out Transform mixerModel, out Transform stallRoot)
        {
            mixerModel = null; stallRoot = null;
            var scene = EditorSceneManager.GetActiveScene();
            var village = scene.GetRootGameObjects().FirstOrDefault(g => g.name == "Village");
            if (village == null) return "Village root not found — open Village.unity first.";
            var old = village.transform.Find(RootName);
            if (old) Object.DestroyImmediate(old.gameObject);
            Physics.SyncTransforms();

            var all = scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<Transform>(true)).ToList();
            var terrain = Terrain.activeTerrain ? Terrain.activeTerrain : Object.FindFirstObjectByType<Terrain>();
            var bar = Object.FindFirstObjectByType<BarController>(FindObjectsInactive.Include);

            var root = new GameObject(RootName).transform;
            root.SetParent(village.transform, false);
            rootForSpots = root;
            root.gameObject.AddComponent<NavMeshModifier>().ignoreFromBuild = true;

            // Where: markers, else either side of the meyhane's door.
            Vector3 basePos; Vector3 inward;
            if (bar && bar.doorOutside)
            {
                basePos = bar.doorOutside.position;
                inward = bar.doorOutside.forward;
            }
            else
            {
                var bottle = Object.FindFirstObjectByType<GiantWineBottleController>(FindObjectsInactive.Include);
                basePos = bottle ? bottle.transform.position + Vector3.right * 8f : Vector3.zero;
                inward = Vector3.forward;
                Log("No meyhane (Tools > Vineyard > Setup Bar): placed by the giant bottle");
            }
            inward.y = 0f; inward = inward.sqrMagnitude > 1e-4f ? inward.normalized : Vector3.forward;
            Vector3 side = Vector3.Cross(Vector3.up, inward);
            Quaternion faceOut = Quaternion.LookRotation(-inward, Vector3.up);

            var mixerSpot = all.FirstOrDefault(t => t && t.name == "MixerSpot");
            var marketSpot = all.FirstOrDefault(t => t && t.name == "MarketSpot");

            string m = BuildMixer(root, terrain, mixerSpot, basePos, inward, side, faceOut, out mixerModel);
            string s = BuildStall(root, terrain, marketSpot, basePos, inward, side, faceOut, out stallRoot);

            var onValidate = typeof(NetworkIdentity).GetMethod("OnValidate", BindingFlags.Instance | BindingFlags.NonPublic);
            foreach (var id in root.GetComponentsInChildren<NetworkIdentity>(true)) onValidate?.Invoke(id, null);
            EditorSceneManager.MarkSceneDirty(scene);
            return $"{m}; {s}";
        }

        static float Ground(Terrain terrain, Vector3 p) => terrain ? terrain.SampleHeight(p) + terrain.transform.position.y : p.y;

        /// <summary>A free spot near <paramref name="want"/> for a footprint of <paramref name="half"/> (x/z), on the ground.</summary>
        static Vector3 FreeSpot(Terrain terrain, Vector3 want, Vector3 side, Vector3 inward, Vector2 half, List<Bounds> taken)
        {
            var tries = new List<Vector3> { want };
            for (int r = 1; r <= 8; r++)
                foreach (var dir in new[] { side, -inward, -side, inward * 0.5f })
                    tries.Add(want + dir * (0.6f * r));
            foreach (var p0 in tries)
            {
                var p = p0; p.y = Ground(terrain, p);
                var b = new Bounds(p + Vector3.up * 1.1f, new Vector3(half.x * 2f, 1.8f, half.y * 2f));
                if (taken.Any(t => t.Intersects(b))) continue;
                bool hit = Physics.OverlapBox(b.center, b.extents, Quaternion.identity, ~(1 << 2), QueryTriggerInteraction.Ignore)
                                  .Any(c => !(c is TerrainCollider));
                // Lamp posts, benches, trees: things without colliders that stand up from the ground.
                hit |= Object.FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None)
                             .Any(r => r.enabled && r.bounds.Intersects(b) && r.bounds.size.y > 0.6f && r.bounds.size.x < 6f && r.bounds.size.z < 6f
                                       && r.bounds.min.y < p.y + 1.5f && !r.transform.IsChildOf(rootForSpots));
                if (hit) continue;
                taken.Add(b);
                return p;
            }
            Log($"No free spot near {want}: placed there anyway");
            var w = want; w.y = Ground(terrain, w);
            return w;
        }

        static readonly List<Bounds> takenSpots = new List<Bounds>();
        static Transform rootForSpots;

        static GameObject Instance(GameObject asset, Transform parent, string name)
        {
            var go = (GameObject)PrefabUtility.InstantiatePrefab(asset, parent);
            go.name = name;
            go.transform.localPosition = Vector3.zero;
            go.transform.localRotation = Quaternion.identity;
            return go;
        }

        static void FitHeight(GameObject go, Vector2 okRange, float height)
        {
            var b = WinerySetup.WorldBounds(go.transform);
            if (b.size.y < okRange.x || b.size.y > okRange.y) go.transform.localScale *= height / Mathf.Max(0.01f, b.size.y);
        }

        static void StandAt(GameObject go, Vector3 p, Quaternion rot)
        {
            go.transform.rotation = rot;
            Physics.SyncTransforms();
            var b = WinerySetup.WorldBounds(go.transform);
            go.transform.position += new Vector3(p.x - b.center.x, p.y - b.min.y, p.z - b.center.z);
            Physics.SyncTransforms();
        }

        /// <summary>A trigger box around <paramref name="parts"/> (at least <paramref name="minSize"/> per side) that clicks as (part, index).</summary>
        static WineryInteractable ClickZone(Transform parent, string name, WineryStation st, InteractionPart part, int index, Transform[] parts, float minSize, float grow = 0.04f)
        {
            var rs = parts.Where(t => t).SelectMany(t => t.GetComponentsInChildren<Renderer>(true)).ToArray();
            var b = rs.Length > 0 ? rs[0].bounds : new Bounds(parent.position, Vector3.one * minSize);
            foreach (var r in rs) b.Encapsulate(r.bounds);
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.position = b.center;
            go.transform.rotation = Quaternion.identity;
            var box = go.AddComponent<BoxCollider>();
            box.isTrigger = true;
            var ls = go.transform.lossyScale;
            Vector3 size = new Vector3(Mathf.Max(minSize, b.size.x + grow), Mathf.Max(minSize, b.size.y + grow), Mathf.Max(minSize, b.size.z + grow));
            box.size = new Vector3(size.x / ls.x, size.y / ls.y, size.z / ls.z);
            var it = go.AddComponent<WineryInteractable>();
            it.station = st; it.part = part; it.index = index;
            it.highlightRenderers = rs;
            it.colliders = new Collider[] { box };
            return it;
        }

        /// <summary>A solid box (Ignore Raycast layer: it blocks walking, not aiming) and a carving NavMesh obstacle.</summary>
        static void Solid(GameObject go)
        {
            var b = WinerySetup.WorldBounds(go.transform);
            var holder = new GameObject("Solid");
            holder.transform.SetParent(go.transform.parent, false);
            holder.transform.position = b.center;
            holder.layer = 2;
            var box = holder.AddComponent<BoxCollider>();
            box.size = b.size;
            var obs = holder.AddComponent<NavMeshObstacle>();
            obs.shape = NavMeshObstacleShape.Box;
            obs.size = b.size;
            obs.carving = true;
        }

        static Transform Part(Transform root, string name) => root.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == name);

        static string BuildMixer(Transform root, Terrain terrain, Transform marker, Vector3 basePos, Vector3 inward, Vector3 side, Quaternion faceOut, out Transform model)
        {
            model = null;
            takenSpots.Clear();
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>(MixerFbx);
            if (asset == null) return $"mixer: {MixerFbx} missing";

            var station = new GameObject("Station_Mixer");
            station.transform.SetParent(root, false);
            station.AddComponent<NetworkIdentity>();
            var mixer = station.AddComponent<MixerController>();
            mixer.displayName = "Mixer";

            // A holder that takes the yaw; the model inside is stood upright (the FBX comes in Z-up: lying on its side).
            var go = new GameObject("AlcoholMixer");
            go.transform.SetParent(root, false);
            var inner = Instance(asset, go.transform, "Model");
            var baseT = Part(inner.transform, "Mixer_Base");
            var topT = Part(inner.transform, "Mixer_Crank") ?? Part(inner.transform, "Mixer_RolledRim");
            if (baseT && topT)
            {
                Vector3 up = WinerySetup.WorldBounds(topT).center - WinerySetup.WorldBounds(baseT).center;
                // Snap to the model's main axis it lies along.
                Vector3 ax = Mathf.Abs(up.x) > Mathf.Abs(up.y) && Mathf.Abs(up.x) > Mathf.Abs(up.z) ? new Vector3(Mathf.Sign(up.x), 0, 0)
                           : Mathf.Abs(up.z) > Mathf.Abs(up.y) ? new Vector3(0, 0, Mathf.Sign(up.z)) : new Vector3(0, Mathf.Sign(up.y), 0);
                inner.transform.rotation = Quaternion.FromToRotation(ax, Vector3.up) * inner.transform.rotation;
                Log($"  mixer model's up axis was {ax}: stood upright");
            }
            FitHeight(go, new Vector2(1.35f, 1.45f), 1.4f);   // waist-high vessel, the crank at eye level
            var b0 = WinerySetup.WorldBounds(go.transform);
            Vector3 pos; Quaternion rot;
            if (marker) { pos = marker.position; pos.y = Ground(terrain, pos); rot = Quaternion.Euler(0f, marker.eulerAngles.y, 0f); }
            else
            {
                pos = FreeSpot(terrain, basePos - inward * 0.6f + side * 2.8f, side, inward, new Vector2(b0.extents.x, b0.extents.z) + Vector2.one * 0.3f, takenSpots);
                rot = faceOut;
            }
            StandAt(go, pos, rot);
            station.transform.SetPositionAndRotation(go.transform.position, rot);
            model = go.transform;

            // The model's parts, for tuning the animation.
            foreach (var mf in go.GetComponentsInChildren<MeshFilter>(true))
            {
                var r = mf.GetComponent<Renderer>();
                if (r) Log($"  mixer part {mf.name}: centre {r.bounds.center - go.transform.position:F2}, size {r.bounds.size:F2}");
            }

            mixer.crank = Part(go.transform, "Mixer_Crank");
            mixer.agitator = Part(go.transform, "Mixer_Agitator");
            mixer.vessel = null;
            mixer.axle = Part(go.transform, "Mixer_Vessel");   // the vessel carries the liquid and funnel: no wobble, it would drag the click zones
            mixer.liquid = Part(go.transform, "Mixer_Liquid");
            mixer.liquidRenderer = mixer.liquid ? mixer.liquid.GetComponentInChildren<Renderer>(true) : null;
            mixer.liquidMin = Part(go.transform, "LiquidLevel_Min");
            mixer.liquidMax = Part(go.transform, "LiquidLevel_Max");
            mixer.pourTarget = Part(go.transform, "PourTarget");
            var skin = mixer.liquidRenderer as SkinnedMeshRenderer;
            int fill = skin && skin.sharedMesh ? skin.sharedMesh.GetBlendShapeIndex(mixer.fillShape) : -1;
            Log(fill >= 0 ? $"  liquid level: blend shape '{mixer.fillShape}'" : "  liquid level: no blend shape, the surface is lifted between LiquidLevel_Min / Max");

            Solid(go);
            var parts = new List<WineryInteractable>
            {
                ClickZone(go.transform, "Click_Funnel", mixer, InteractionPart.MixerInput, 0,
                          new[] { Part(go.transform, "Mixer_InputFunnel"), Part(go.transform, "Mixer_InputFunnel.001"), Part(go.transform, "Mixer_InputPipe") }, 0.35f, 0.12f),
                ClickZone(go.transform, "Click_Crank", mixer, InteractionPart.MixerCrank, 0, new[] { mixer.crank }, 0.3f, 0.1f),
                ClickZone(go.transform, "Click_Tap", mixer, InteractionPart.MixerOutput, 0,
                          new[] { Part(go.transform, "Mixer_OutputTap"), Part(go.transform, "Mixer_TapHandle") }, 0.3f, 0.1f),
            };
            mixer.interactables = parts.ToArray();
            var missing = new[] { "Mixer_InputFunnel", "Mixer_Crank", "Mixer_OutputTap", "Mixer_Liquid", "Mixer_Agitator" }.Where(n => Part(go.transform, n) == null).ToList();
            if (missing.Count > 0) Log($"  mixer parts missing: {string.Join(", ", missing)}");
            var p = go.transform.position;
            Log($"Mixer at ({p.x:F1}, {p.y:F2}, {p.z:F1}), {WinerySetup.WorldBounds(go.transform).size:F2} m");
            return $"mixer at ({p.x:F1}, {p.z:F1})";
        }

        static Material TintMat(string name, Color c, float smooth = 0.6f)
        {
            if (!AssetDatabase.IsValidFolder("Assets/_Project/Generated")) AssetDatabase.CreateFolder("Assets/_Project", "Generated");
            if (!AssetDatabase.IsValidFolder(MatDir)) AssetDatabase.CreateFolder("Assets/_Project/Generated", "Recipes");
            string path = $"{MatDir}/{name}.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(Shader.Find("Universal Render Pipeline/Lit"));
                AssetDatabase.CreateAsset(mat, path);
            }
            mat.SetColor("_BaseColor", c);
            mat.SetFloat("_Smoothness", smooth);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        static string BuildStall(Transform root, Terrain terrain, Transform marker, Vector3 basePos, Vector3 inward, Vector3 side, Quaternion faceOut, out Transform stallRoot)
        {
            stallRoot = null;
            var crate = AssetDatabase.LoadAssetAtPath<GameObject>(CratePrefab);
            var bottle = AssetDatabase.LoadAssetAtPath<GameObject>(BottleFbx);
            var jar = AssetDatabase.LoadAssetAtPath<GameObject>(JarPrefab);
            if (crate == null) return $"stall: {CratePrefab} missing";

            var station = new GameObject("Station_Market");
            station.transform.SetParent(root, false);
            station.AddComponent<NetworkIdentity>();
            var stall = station.AddComponent<MarketStall>();
            stall.displayName = "Market Stall";

            var holder = new GameObject("MarketStall").transform;
            holder.SetParent(root, false);
            stallRoot = holder;
            Vector3 pos; Quaternion rot;
            const float spacing = 0.95f;
            if (marker) { pos = marker.position; pos.y = Ground(terrain, pos); rot = Quaternion.Euler(0f, marker.eulerAngles.y, 0f); }
            else
            {
                pos = FreeSpot(terrain, basePos - inward * 3.2f - side * 3.4f, -side, inward, new Vector2(1.8f, 0.85f), takenSpots);
                rot = faceOut;
            }
            holder.SetPositionAndRotation(pos, rot);
            station.transform.SetPositionAndRotation(pos, rot);

            var font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            var parts = new List<WineryInteractable>();
            var labels = new[] { "VODKA", "PEACH LIQUEUR", "FRUIT JUICE" };
            var boardArt = AssetDatabase.LoadAssetAtPath<GameObject>($"{MarketArtDir}/Market_Sign.fbx");
            var tints = new[] { new Color(0.74f, 0.84f, 0.93f, 1f), new Color(0.96f, 0.55f, 0.3f, 1f), new Color(0.98f, 0.72f, 0.16f, 1f) };
            for (int i = 0; i < stall.goods.Length; i++)
            {
                var slot = new GameObject($"Goods_{i}_{stall.goods[i]}").transform;
                slot.SetParent(holder, false);
                Vector3 local = new Vector3((i - (stall.goods.Length - 1) / 2f) * spacing, 0f, 0f);
                Vector3 wpos = holder.TransformPoint(local); wpos.y = Ground(terrain, wpos);
                slot.SetPositionAndRotation(wpos, rot);

                var c = Instance(crate, slot, "Crate");
                FitHeight(c, new Vector2(0.55f, 0.9f), 0.7f);
                StandAt(c, wpos, rot);
                foreach (var col in c.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(col);
                float top = WinerySetup.WorldBounds(c.transform).max.y;

                // The goods on top: the stall's own models (Art/market_goods.py); a tinted bottle / jar if they're missing.
                GameObject item = null;
                var art = AssetDatabase.LoadAssetAtPath<GameObject>($"{MarketArtDir}/Goods_{stall.goods[i]}.fbx");
                var src = art ? art : stall.goods[i] == ResourceType.FruitJuice && jar ? jar : bottle;
                if (src)
                {
                    item = Instance(src, slot, "Item");
                    foreach (var col in item.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(col);
                    FitHeight(item, new Vector2(art ? 0.4f : 0.24f, 0.45f), art ? 0.42f : src == jar ? 0.26f : 0.34f);
                    StandAt(item, new Vector3(wpos.x, top, wpos.z), rot);
                    if (!art)
                    {
                        var mat = TintMat($"Market_{stall.goods[i]}", tints[i], 0.85f);
                        foreach (var r in item.GetComponentsInChildren<Renderer>(true))
                            r.sharedMaterials = Enumerable.Repeat(mat, r.sharedMaterials.Length).ToArray();
                    }
                }

                // A painted price board in front.
                Vector3 front = wpos + Vector3.up * (top - wpos.y) * 0.55f + rot * Vector3.forward * (WinerySetup.WorldBounds(c.transform).extents.z + 0.01f);
                if (boardArt)
                {
                    var board = Instance(boardArt, slot, "Board");
                    foreach (var col in board.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(col);
                    board.transform.rotation = rot;
                    Physics.SyncTransforms();
                    var bb = WinerySetup.WorldBounds(board.transform);
                    board.transform.position += front - bb.center + rot * Vector3.forward * (bb.extents.z * 0.5f);
                    front += rot * Vector3.forward * (bb.extents.z * 2f + 0.006f);
                }
                var sign = new GameObject("Label");
                sign.transform.SetParent(slot, false);
                sign.transform.position = front;
                sign.transform.rotation = rot * Quaternion.Euler(0f, 180f, 0f);
                var tm = sign.AddComponent<TextMesh>();
                tm.text = $"{labels[i]}\n{stall.Price(i):0.#} / L";
                tm.font = font;
                tm.fontSize = 48;
                tm.characterSize = 0.012f;
                tm.anchor = TextAnchor.MiddleCenter;
                tm.alignment = TextAlignment.Center;
                tm.color = new Color(0.98f, 0.95f, 0.88f, 1f);
                sign.GetComponent<MeshRenderer>().sharedMaterial = font.material;

                parts.Add(ClickZone(slot, "Click", stall, InteractionPart.MarketBuy, i, item ? new[] { c.transform, item.transform } : new[] { c.transform }, 0.5f, 0.06f));
                Solid(c);
            }
            stall.interactables = parts.ToArray();
            Awning(holder, terrain, rot);
            Log($"Market stall at ({pos.x:F1}, {pos.y:F2}, {pos.z:F1}): {string.Join(", ", stall.goods)}");
            return $"stall at ({pos.x:F1}, {pos.z:F1})";
        }

        /// <summary>The striped awning over the crates (Market_Awning.fbx): its low front edge toward the customers.</summary>
        static void Awning(Transform holder, Terrain terrain, Quaternion rot)
        {
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>($"{MarketArtDir}/Market_Awning.fbx");
            if (asset == null) { Log("  no awning (run Art/market_goods.py)"); return; }
            var go = Instance(asset, holder, "Awning");
            foreach (var col in go.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(col);
            FitHeight(go, new Vector2(2.1f, 2.6f), 2.35f);
            Vector3 at = holder.position; at.y = Ground(terrain, at);
            StandAt(go, at, rot);
            // The front posts must stand on the customers' side (+forward); the FBX axis conversion may have flipped it.
            var frontPost = go.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name.StartsWith("FrontPost"));
            var backPost = go.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name.StartsWith("Post"));
            if (frontPost && backPost)
            {
                float f = Vector3.Dot(WinerySetup.WorldBounds(frontPost).center - WinerySetup.WorldBounds(backPost).center, rot * Vector3.forward);
                if (f < 0f) StandAt(go, at, rot * Quaternion.Euler(0f, 180f, 0f));
            }
            // Leave the crates where they are: the awning's centre a little behind them.
            go.transform.position -= rot * Vector3.forward * 0.1f;
            Physics.SyncTransforms();
            // The posts are solid (players and villagers walk round them, not through); the canopy is overhead.
            foreach (var post in go.GetComponentsInChildren<Transform>(true).Where(t => t.name.StartsWith("Post") || t.name.StartsWith("FrontPost")).ToList())
            {
                var pb = WinerySetup.WorldBounds(post);
                var solid = new GameObject("Solid_" + post.name);
                solid.transform.SetParent(go.transform.parent, false);
                solid.transform.position = pb.center;
                solid.layer = 2;
                var box = solid.AddComponent<BoxCollider>();
                box.size = pb.size + new Vector3(0.04f, 0f, 0.04f);
                var obs = solid.AddComponent<NavMeshObstacle>();
                obs.shape = NavMeshObstacleShape.Box;
                obs.size = box.size;
                obs.carving = true;
            }
            Log($"  awning {WinerySetup.WorldBounds(go.transform).size:F2} m");
        }

        // ================================================================== screenshots

        static string Screenshots(Transform mixer, Transform stall)
        {
            Directory.CreateDirectory(ShotDir);
            var shots = new List<string>();
            if (mixer)
            {
                var b = WinerySetup.WorldBounds(mixer);
                Vector3 f = mixer.forward; f.y = 0f; f.Normalize();
                Vector3 s = Vector3.Cross(Vector3.up, f);
                Shot("1_mixer_front", b.center + f * 2.6f + s * 0.8f + Vector3.up * 0.6f, b.center, 50f, shots);
                Shot("2_mixer_side", b.center + s * 2.6f + Vector3.up * 0.9f, b.center, 50f, shots);
                Shot("3_mixer_back", b.center - f * 2.6f + s * -0.8f + Vector3.up * 0.6f, b.center, 50f, shots);
            }
            if (stall)
            {
                var b = WinerySetup.WorldBounds(stall);
                Vector3 f = stall.forward; f.y = 0f; f.Normalize();
                Shot("4_stall", b.center + f * 3f + Vector3.up * 1.1f, b.center, 50f, shots);
            }
            if (mixer && stall)
            {
                Vector3 c = (mixer.position + stall.position) / 2f;
                Vector3 f = mixer.forward; f.y = 0f; f.Normalize();
                Shot("5_overview", c + f * 9f + Vector3.up * 4.5f, c + Vector3.up * 0.8f, 55f, shots);
                Shot("6_map", c + Vector3.up * 40f + f * 0.01f, c, 0f, shots, 14f);
            }
            return $"screenshots: {shots.Count} in {ShotDir}";
        }

        static void Shot(string name, Vector3 from, Vector3 at, float fov, List<string> list, float ortho = 0f)
        {
            var go = new GameObject("RecipeShotCam") { hideFlags = HideFlags.HideAndDontSave };
            var cam = go.AddComponent<Camera>();
            var rt = new RenderTexture(1280, 720, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            try
            {
                cam.transform.position = from;
                cam.transform.rotation = ortho > 0f ? Quaternion.Euler(90f, 0f, 0f) : Quaternion.LookRotation(at - from, Vector3.up);
                cam.orthographic = ortho > 0f;
                if (ortho > 0f) cam.orthographicSize = ortho; else cam.fieldOfView = fov;
                cam.nearClipPlane = 0.05f; cam.farClipPlane = 600f;
                cam.targetTexture = rt;
                cam.Render();
                var prev = RenderTexture.active;
                RenderTexture.active = rt;
                var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
                tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
                tex.Apply();
                RenderTexture.active = prev;
                File.WriteAllBytes(Path.Combine(ShotDir, name + ".png"), tex.EncodeToPNG());
                Object.DestroyImmediate(tex);
                list.Add(name);
            }
            finally
            {
                cam.targetTexture = null;
                Object.DestroyImmediate(go);
                rt.Release();
                Object.DestroyImmediate(rt);
            }
        }
    }
}
