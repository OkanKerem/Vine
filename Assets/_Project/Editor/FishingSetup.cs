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
using Vineyard.Dining;
using Vineyard.Drinks;
using Vineyard.Fishing;
using Vineyard.NPC;
using Vineyard.Winery;

namespace Vineyard.EditorTools
{
    /// <summary>
    /// Tools > Vineyard > Setup Fishing. Idempotent: everything it puts in the scene lives under Village/Fishing and is
    /// rebuilt on every run; fish / drink assets are created once and your edits to them are kept.
    ///
    ///  * Resources/Fishing: one <see cref="FishData"/> per fish (Floreswa fish01..03, 60 / 35 / 5 %) and the
    ///    <see cref="FishTable"/> with the minigame tuning and the rod model.
    ///  * Resources/Drinks: Raki.prefab (Rakı.fbx + <see cref="Drink"/>) and Wine.prefab (wine from the bucket).
    ///  * Resources/WorldRod.prefab (a rod on the ground) and the rod's hand-slot icon (UI/Icons/Icon_FishingRod.png).
    ///  * Player prefab: <see cref="PlayerFish"/>, <see cref="PlayerRod"/>, <see cref="PlayerSeat"/>, <see cref="PlayerDrunk"/>.
    ///  * Scene: trigger boxes over the stream (<see cref="FishingSpot"/>), the fishing hut (at the FishingHutSpot marker)
    ///    with the fisherman villager inside (<see cref="FishermanStation"/>: talk → sell fish / rakı-balık) and a rack
    ///    of rods for sale (<see cref="RodRack"/>), and the dinner table next to it (<see cref="DinnerTable"/>: one
    ///    DiningSetForGame per chair, sittable chairs, a rakı bottle, a fish per plate when served).
    ///    Flowers / grass under them are cleared and the NavMesh is rebaked.
    ///  * Logs/FishingSetup: a report and screenshots of the result.
    /// </summary>
    public static class FishingSetup
    {
        const string Dir = "Assets/_Project/Resources/Fishing";
        const string DrinkDir = "Assets/_Project/Resources/Drinks";
        const string GenDir = "Assets/_Project/Generated/Fishing";
        const string PlayerPrefabPath = "Assets/_Project/Prefabs/NetworkPlayer.prefab";
        const string HutFbx = "Assets/FishingHut.fbx";
        const string RodFbx = "Assets/FishingRod.fbx";
        const string RakiFbx = "Assets/CreamBottle/Rakı.fbx";
        const string RodIconPath = "Assets/_Project/UI/Icons/Icon_FishingRod.png";
        const string DiningDir = "Assets/Dining Set/Prefabs/";
        const string PlaceSettingPrefab = "Assets/Dining Set/DiningSetForGame.prefab";
        const string ClarinetPlayerFbx = "Assets/ClarinetPlayer.fbx";
        const string ClarinetFbx = "Assets/Clarinet.fbx";
        const string SongPath = "Assets/TARKAN feat BÜLENT ERSOY (  BİR BEN BİR ALLAH BİLİYOR ).mp3";
        const string RootName = "Fishing";
        /// <summary>Put an empty GameObject with this name in the scene to choose where the hut goes.</summary>
        const string MarkerName = "FishingHutSpot";
        /// <summary>Colliders of small flowers / rocks: they don't block a spot, they are cleared away instead.</summary>
        static readonly HashSet<Collider> smallDecorColliders = new HashSet<Collider>();
        static readonly HashSet<string> DecorContainers = new HashSet<string> { "Flowers", "Vegetation", "Rocks" };

        static bool InDecor(Transform t)
        {
            for (var a = t.parent; a != null; a = a.parent) if (DecorContainers.Contains(a.name)) return true;
            return false;
        }

        static bool IsSmallDecor(GameObject go)
        {
            var b = WinerySetup.WorldBounds(go.transform);
            return Mathf.Max(b.size.x, b.size.z) < 2.6f && b.size.y < 3f;
        }
        const string ShotDir = "Logs/FishingSetup";

        static readonly (string id, string name, float weight, int price, string model)[] DefaultFish =
        {
            ("Fish_Sardine", "Sardine", 60f, 1, "Assets/Floreswa/Prefabs/fish01.prefab"),
            ("Fish_SeaBass", "Sea Bass", 35f, 3, "Assets/Floreswa/Prefabs/fish02.prefab"),
            ("Fish_GoldenFish", "Golden Fish", 5f, 15, "Assets/Floreswa/Prefabs/fish03.prefab"),
        };

        // Dining Set demo layout (example.unity), relative to the table. A DiningSetForGame goes in front of every chair.
        static readonly (string prefab, Vector3 pos, float yaw)[] TableLayout =
        {
            ("Dining Table", Vector3.zero, 0f),
            ("Dining Chair", new Vector3(-0.440f, -0.004f, -0.528f), 0f),
            ("Dining Chair", new Vector3(0.501f, -0.004f, -0.516f), 0f),
            ("Dining Chair", new Vector3(0.474f, -0.004f, 0.453f), 180f),
            ("Dining Chair", new Vector3(-0.440f, -0.004f, 0.453f), 180f),
            ("FlowerVase", new Vector3(0.982f, 1.175f, -0.038f), -3.5f),
        };

        static readonly StringBuilder report = new StringBuilder();
        static void Log(string s) => report.AppendLine(s);

        [MenuItem("Tools/Vineyard/Setup Fishing")]
        public static void Menu()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                EditorUtility.DisplayDialog("Fishing", "Exit Play Mode first.", "OK");
                return;
            }
            Debug.Log("[Fishing] " + SetupAll());
        }

        public static string SetupAll()
        {
            report.Clear();
            string a = SetupAssets();
            string p = SetupPlayerPrefab();
            string s = SetupScene();
            EditorSceneManager.SaveOpenScenes();
            string shots = Screenshots();
            Directory.CreateDirectory(ShotDir);
            File.WriteAllText(Path.Combine(ShotDir, "report.txt"), $"{a}\n{p}\n{s}\n{shots}\n\n{report}");
            return $"{a} | {p} | {s} | {shots}";
        }

        /// <summary>True for everything this tool owns (Village/Fishing), so other setup tools leave it alone.</summary>
        public static bool IsFishingObject(Transform t)
        {
            for (var p = t; p != null; p = p.parent)
                if (p.name == RootName && p.parent != null && p.parent.name == "Village") return true;
            return false;
        }

        // ================================================================== assets

        public static string SetupAssets()
        {
            if (!AssetDatabase.IsValidFolder(Dir)) AssetDatabase.CreateFolder("Assets/_Project/Resources", "Fishing");
            string tablePath = $"{Dir}/FishTable.asset";
            var table = AssetDatabase.LoadAssetAtPath<FishTable>(tablePath);
            bool newTable = table == null;
            if (newTable) { table = ScriptableObject.CreateInstance<FishTable>(); AssetDatabase.CreateAsset(table, tablePath); }

            int created = 0;
            foreach (var d in DefaultFish)
            {
                string path = $"{Dir}/{d.id}.asset";
                var f = AssetDatabase.LoadAssetAtPath<FishData>(path);
                if (f == null)
                {
                    f = ScriptableObject.CreateInstance<FishData>();
                    f.displayName = d.name; f.weight = d.weight; f.sellPrice = d.price;
                    AssetDatabase.CreateAsset(f, path);
                    created++;
                }
                if (f.model == null) { f.model = AssetDatabase.LoadAssetAtPath<GameObject>(d.model); EditorUtility.SetDirty(f); }
                // Default fish join the table only when it is new / empty: removing one from the table sticks.
                if ((newTable || table.fish.Count < DefaultFish.Length) && !table.fish.Contains(f)) table.fish.Add(f);
            }
            if (table.rodModel == null) table.rodModel = AssetDatabase.LoadAssetAtPath<GameObject>(RodFbx);
            EditorUtility.SetDirty(table);
            AssetDatabase.SaveAssets();
            var chances = string.Join(", ", table.fish.Select((f, i) => f ? $"{f.displayName} {table.Chance(i) * 100f:0.#}% ({f.sellPrice})" : "?"));
            string drinks = SetupDrinks();
            string worldRod = BuildWorldRod(table.rodModel);
            string icon = RodIcon(table.rodModel);
            return $"Fish table: {chances}{(created > 0 ? $" ({created} fish assets created)" : "")}, rod {(table.rodModel ? "ok" : "MISSING")}; {drinks}; {worldRod}; {icon}";
        }

        // ------------------------------------------------------------------ drinks

        static string RakiPrefabPath => $"{DrinkDir}/Raki.prefab";

        /// <summary>Resources/Drinks/Raki.prefab (Rakı.fbx + Drink) and Wine.prefab. Existing prefabs are kept (your numbers stay).</summary>
        static string SetupDrinks()
        {
            if (!AssetDatabase.IsValidFolder(DrinkDir)) AssetDatabase.CreateFolder("Assets/_Project/Resources", "Drinks");
            var made = new List<string>();
            if (AssetDatabase.LoadAssetAtPath<GameObject>(RakiPrefabPath) == null)
            {
                var root = new GameObject("Raki");
                try
                {
                    var d = root.AddComponent<Drink>();
                    d.displayName = "Rakı"; d.amount = 8; d.price = 15; d.drunkenness = 7; d.taste = 8;
                    d.liquidColor = new Color(0.94f, 0.94f, 0.9f, 0.92f);
                    d.description = "Aniseed spirit. Add water and it turns milky white: lion's milk.";
                    var fbx = AssetDatabase.LoadAssetAtPath<GameObject>(RakiFbx);
                    if (fbx != null)
                    {
                        var model = (GameObject)PrefabUtility.InstantiatePrefab(fbx, root.transform);
                        model.name = "Model";
                        // A 70 cl bottle: ~30 cm tall, standing on the prefab's origin.
                        var b = WinerySetup.WorldBounds(model.transform);
                        if (b.size.y > 1e-4f) model.transform.localScale *= 0.3f / b.size.y;
                        b = WinerySetup.WorldBounds(model.transform);
                        model.transform.position -= new Vector3(b.center.x, b.min.y, b.center.z);
                    }
                    else Log($"{RakiFbx} missing: the rakı bottle has no model");
                    PrefabUtility.SaveAsPrefabAsset(root, RakiPrefabPath);
                    made.Add("Raki");
                }
                finally { Object.DestroyImmediate(root); }
            }
            string winePath = $"{DrinkDir}/Wine.prefab";
            if (AssetDatabase.LoadAssetAtPath<GameObject>(winePath) == null)
            {
                var root = new GameObject("Wine");
                try
                {
                    var d = root.AddComponent<Drink>();
                    d.displayName = "Wine"; d.amount = 1; d.price = 1; d.drunkenness = 4; d.taste = 7;
                    d.liquidColor = new Color(0.55f, 0.06f, 0.14f, 0.95f);
                    d.description = "Our own wine, straight from the bucket ([F]). One litre per sip.";
                    PrefabUtility.SaveAsPrefabAsset(root, winePath);
                    made.Add("Wine");
                }
                finally { Object.DestroyImmediate(root); }
            }
            return made.Count > 0 ? $"drinks created: {string.Join(", ", made)}" : "drinks kept";
        }

        // ------------------------------------------------------------------ rod on the ground + icon

        /// <summary>Copy of the rod model: reel handle at <paramref name="grip"/>, pointing along <paramref name="dir"/>, <paramref name="length"/> m long.</summary>
        static GameObject RodCopy(GameObject model, Transform parent, Vector3 grip, Vector3 dir, float length)
        {
            var rod = (GameObject)PrefabUtility.InstantiatePrefab(model);
            if (PrefabUtility.IsPartOfPrefabInstance(rod)) PrefabUtility.UnpackPrefabInstance(rod, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
            rod.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            rod.transform.localScale = Vector3.one;
            Transform Find(string n) => rod.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == n);
            var tipT = Find("Rod_LineTip");
            var gripT = Find("Rod_ReelHandle");
            Vector3 a = gripT ? gripT.position : Vector3.zero;
            Vector3 b = tipT ? tipT.position : a + Vector3.up;
            float s = length / Mathf.Max(0.01f, (b - a).magnitude);
            var q = Quaternion.FromToRotation((b - a).normalized, dir.normalized);
            rod.transform.rotation = q;
            rod.transform.localScale = Vector3.one * s;
            rod.transform.position = grip - q * (a * s);
            if (parent) rod.transform.SetParent(parent, true);
            foreach (var c in rod.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(c);
            return rod;
        }

        /// <summary>Resources/WorldRod.prefab: the rod lying on the ground, clickable (pick up / swap). Rebuilt every run.</summary>
        static string BuildWorldRod(GameObject model)
        {
            var root = new GameObject(WorldRod.ResourcePath);
            try
            {
                root.AddComponent<NetworkIdentity>();
                var wr = root.AddComponent<WorldRod>();
                wr.displayName = "Fishing Rod";
                var visual = new GameObject("Visual").transform;
                visual.SetParent(root.transform, false);
                if (model != null) RodCopy(model, visual, Vector3.zero, new Vector3(1f, 0.02f, 0f), 1.3f);
                else
                {
                    var stick = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                    Object.DestroyImmediate(stick.GetComponent<Collider>());
                    stick.transform.SetParent(visual, false);
                    stick.transform.localRotation = Quaternion.Euler(0f, 0f, 90f);
                    stick.transform.localScale = new Vector3(0.03f, 0.8f, 0.03f);
                }
                var b = WinerySetup.WorldBounds(visual);
                visual.position -= new Vector3(b.center.x, b.min.y, b.center.z);
                b = WinerySetup.WorldBounds(visual);
                var box = root.AddComponent<BoxCollider>();
                box.center = root.transform.InverseTransformPoint(b.center) + Vector3.up * 0.03f;
                box.size = new Vector3(b.size.x + 0.1f, Mathf.Max(b.size.y, 0.12f) + 0.06f, Mathf.Max(b.size.z, 0.1f) + 0.12f);
                var it = root.AddComponent<WineryInteractable>();
                it.station = wr; it.part = InteractionPart.RodPickup; it.index = 0;
                it.highlightRenderers = visual.GetComponentsInChildren<Renderer>(true);
                it.colliders = new Collider[] { box };
                wr.interactables = new[] { it };
                var prefab = PrefabUtility.SaveAsPrefabAsset(root, $"Assets/_Project/Resources/{WorldRod.ResourcePath}.prefab");
                return prefab ? "ground rod prefab" : "ground rod prefab: SAVE FAILED";
            }
            finally { Object.DestroyImmediate(root); }
        }

        /// <summary>
        /// Renders the rod diagonally into a 256×256 transparent PNG for the hand slot (same look as the hammer icon).
        /// Made once: replace the file with your own picture and it is kept.
        /// </summary>
        static string RodIcon(GameObject model)
        {
            if (AssetDatabase.LoadAssetAtPath<Texture2D>(RodIconPath) != null) return "rod icon kept";
            if (model == null) return "rod icon: no rod model";
            const int size = 256, layer = 31;
            var holder = new GameObject("RodIconRig") { hideFlags = HideFlags.HideAndDontSave };
            Texture2D black = null, white = null, result = null;
            try
            {
                holder.transform.position = new Vector3(0f, -500f, 0f);
                var rod = RodCopy(model, holder.transform, holder.transform.position, new Vector3(0.75f, 1f, 0f), 1f);
                foreach (var t in holder.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = layer;
                var b = WinerySetup.WorldBounds(holder.transform);

                var lightGo = new GameObject("IconLight") { hideFlags = HideFlags.HideAndDontSave };
                lightGo.transform.SetParent(holder.transform, false);
                lightGo.transform.rotation = Quaternion.Euler(35f, -30f, 0f);
                var light = lightGo.AddComponent<Light>();
                light.type = LightType.Directional; light.intensity = 1.3f; light.cullingMask = 1 << layer;

                var camGo = new GameObject("IconCam") { hideFlags = HideFlags.HideAndDontSave };
                camGo.transform.SetParent(holder.transform, false);
                var cam = camGo.AddComponent<Camera>();
                cam.cullingMask = 1 << layer;
                cam.orthographic = true;
                cam.orthographicSize = Mathf.Max(b.extents.x, b.extents.y) * 1.08f;
                cam.transform.position = b.center - Vector3.forward * 5f;
                cam.transform.rotation = Quaternion.identity;
                cam.nearClipPlane = 0.1f; cam.farClipPlane = 20f;
                cam.clearFlags = CameraClearFlags.SolidColor;

                // Rendered on black and on white: the difference gives the alpha (works with any pipeline settings).
                black = RenderIcon(cam, Color.black, size);
                white = RenderIcon(cam, Color.white, size);
                result = new Texture2D(size, size, TextureFormat.RGBA32, false);
                var pb = black.GetPixels(); var pw = white.GetPixels(); var px = new Color[pb.Length];
                for (int i = 0; i < px.Length; i++)
                {
                    float a = Mathf.Clamp01(1f - ((pw[i].r - pb[i].r) + (pw[i].g - pb[i].g) + (pw[i].b - pb[i].b)) / 3f);
                    px[i] = a > 0.004f ? new Color(pb[i].r / a, pb[i].g / a, pb[i].b / a, a) : new Color(0f, 0f, 0f, 0f);
                }
                result.SetPixels(px);
                result.Apply();
                Directory.CreateDirectory(Path.GetDirectoryName(RodIconPath));
                File.WriteAllBytes(RodIconPath, result.EncodeToPNG());
            }
            finally
            {
                Object.DestroyImmediate(holder);
                if (black) Object.DestroyImmediate(black);
                if (white) Object.DestroyImmediate(white);
                if (result) Object.DestroyImmediate(result);
            }
            AssetDatabase.ImportAsset(RodIconPath);
            if (AssetImporter.GetAtPath(RodIconPath) is TextureImporter ti)
            {
                ti.alphaIsTransparency = true;
                ti.mipmapEnabled = false;
                ti.maxTextureSize = 256;
                ti.SaveAndReimport();
            }
            return "rod icon rendered";
        }

        static Texture2D RenderIcon(Camera cam, Color bg, int size)
        {
            var rt = RenderTexture.GetTemporary(size, size, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB, 4);
            var prev = RenderTexture.active;
            try
            {
                cam.backgroundColor = bg;
                cam.targetTexture = rt;
                cam.Render();
                RenderTexture.active = rt;
                var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
                tex.ReadPixels(new Rect(0, 0, size, size), 0, 0);
                tex.Apply();
                return tex;
            }
            finally
            {
                cam.targetTexture = null;
                RenderTexture.active = prev;
                RenderTexture.ReleaseTemporary(rt);
            }
        }

        public static string SetupPlayerPrefab()
        {
            using (var scope = new PrefabUtility.EditPrefabContentsScope(PlayerPrefabPath))
            {
                var root = scope.prefabContentsRoot;
                if (!root.GetComponent<PlayerFish>()) root.AddComponent<PlayerFish>();
                if (!root.GetComponent<PlayerRod>()) root.AddComponent<PlayerRod>();
                if (!root.GetComponent<PlayerSeat>()) root.AddComponent<PlayerSeat>();
                if (!root.GetComponent<PlayerDrunk>()) root.AddComponent<PlayerDrunk>();
                var hud = root.GetComponent<WineryHUD>();
                var icon = AssetDatabase.LoadAssetAtPath<Texture2D>(RodIconPath);
                if (hud && icon && hud.rodIcon != icon) { hud.rodIcon = icon; EditorUtility.SetDirty(hud); }
            }
            return "Player prefab: PlayerFish, PlayerRod, PlayerSeat, PlayerDrunk, rod icon";
        }

        // ================================================================== scene

        class StreamPoint { public Vector3 centre, left, right; }

        public static string SetupScene()
        {
            var scene = EditorSceneManager.GetActiveScene();
            var village = scene.GetRootGameObjects().FirstOrDefault(g => g.name == "Village");
            if (village == null) return "Village root not found — open Village.unity first.";

            var old = village.transform.Find(RootName);
            if (old) Object.DestroyImmediate(old.gameObject);
            Physics.SyncTransforms();

            var all = scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<Transform>(true)).ToList();
            var streamGo = all.FirstOrDefault(t => t.name == "Stream" && t.GetComponent<MeshFilter>());
            if (streamGo == null) return "Stream mesh (Environment/Water/Stream) not found.";
            var terrain = Terrain.activeTerrain ? Terrain.activeTerrain : Object.FindFirstObjectByType<Terrain>();
            if (terrain == null) return "Terrain not found.";

            smallDecorColliders.Clear();
            foreach (var c in all.Where(t => t && InDecor(t)).SelectMany(t => t.GetComponents<Collider>()))
            {
                var go = PrefabUtility.GetOutermostPrefabInstanceRoot(c.gameObject) ?? c.gameObject;
                if (IsSmallDecor(go)) smallDecorColliders.Add(c);
            }

            var root = new GameObject(RootName).transform;
            root.SetParent(village.transform, false);

            var stream = ReadStream(streamGo);
            var log = new List<string>();
            log.Add(BuildWater(root, stream, all));
            log.Add(BuildHutAndTable(root, stream, terrain, all));

            var onValidate = typeof(NetworkIdentity).GetMethod("OnValidate", BindingFlags.Instance | BindingFlags.NonPublic);
            foreach (var id in root.GetComponentsInChildren<NetworkIdentity>(true)) onValidate?.Invoke(id, null);
            EditorSceneManager.MarkSceneDirty(scene);
            log.Add(RebakeNavMesh());
            return "Scene: " + string.Join("; ", log);
        }

        /// <summary>Centre line and banks of the stream ribbon (vertex pairs left / right, see VillageSceneBuilder.BuildWater).</summary>
        static List<StreamPoint> ReadStream(Transform streamGo)
        {
            var mesh = streamGo.GetComponent<MeshFilter>().sharedMesh;
            var v = mesh.vertices;
            var pts = new List<StreamPoint>();
            for (int i = 0; i + 1 < v.Length; i += 2)
            {
                Vector3 l = streamGo.TransformPoint(v[i]), r = streamGo.TransformPoint(v[i + 1]);
                pts.Add(new StreamPoint { left = l, right = r, centre = (l + r) * 0.5f });
            }
            return pts;
        }

        static Vector2 XZ(Vector3 v) => new Vector2(v.x, v.z);
        static Vector3 X0Z(Vector2 v, float y = 0f) => new Vector3(v.x, y, v.y);

        static bool InPlay(Vector2 p) => p.x > -53f && p.x < 53f && p.y > -47f && p.y < 49f;

        static Vector2 BridgeCentre(List<Transform> all)
        {
            var b = all.FirstOrDefault(t => t.name.StartsWith("StoneBridge"));
            return b ? XZ(WinerySetup.WorldBounds(b).center) : new Vector2(29.4f, 6.5f);
        }

        // ------------------------------------------------------------------ fishable water

        static string BuildWater(Transform root, List<StreamPoint> stream, List<Transform> all)
        {
            var spot = Station<FishingSpot>(root, "Station_Fishing", "Stream");
            var zone = new GameObject("FishingWater").transform;
            zone.SetParent(root, false);
            // Trigger boxes must not become walkable NavMesh (villagers on the water).
            var mod = zone.gameObject.AddComponent<NavMeshModifier>();
            mod.ignoreFromBuild = true;

            Vector2 bridge = BridgeCentre(all);
            var list = new List<WineryInteractable>();
            int k = 0;
            const float segLen = 3f;
            int start = 0;
            for (int i = 1; i < stream.Count; i++)
            {
                float len = Vector3.Distance(stream[start].centre, stream[i].centre);
                if (len < segLen && i < stream.Count - 1) continue;
                var a = stream[start]; var b = stream[i];
                start = i;
                Vector3 mid = (a.centre + b.centre) * 0.5f;
                if (!InPlay(XZ(mid)) || Vector2.Distance(XZ(mid), bridge) < 6.5f) continue;
                Vector3 dir = b.centre - a.centre; dir.y = 0f;
                if (dir.sqrMagnitude < 1e-4f) continue;
                float width = Vector3.Distance(a.left, a.right);
                var go = new GameObject($"Water_{++k:000}");
                go.transform.SetParent(zone, false);
                go.transform.position = mid - Vector3.up * 0.15f;
                go.transform.rotation = Quaternion.LookRotation(dir.normalized, Vector3.up);
                var box = go.AddComponent<BoxCollider>();
                box.isTrigger = true;
                box.size = new Vector3(width, 0.4f, len + 0.3f);
                var it = go.AddComponent<WineryInteractable>();
                it.station = spot; it.part = InteractionPart.FishingWater; it.index = 0;
                it.highlightRenderers = new Renderer[0];
                it.colliders = new Collider[] { box };
                list.Add(it);
            }
            spot.interactables = list.ToArray();
            return $"water: {list.Count} fishing zones along the stream";
        }

        // ------------------------------------------------------------------ hut + table

        static string BuildHutAndTable(Transform root, List<StreamPoint> stream, Terrain terrain, List<Transform> all)
        {
            var hutAsset = AssetDatabase.LoadAssetAtPath<GameObject>(HutFbx);
            if (hutAsset == null) return $"hut: {HutFbx} missing";
            var hut = (GameObject)PrefabUtility.InstantiatePrefab(hutAsset, root);
            hut.name = "FishingHut";
            hut.transform.localPosition = Vector3.zero;
            hut.transform.localRotation = Quaternion.identity;
            hut.transform.localScale = Vector3.one;

            var hb = WinerySetup.WorldBounds(hut.transform);
            float scale = 1f;
            if (hb.size.y < 2.2f || hb.size.y > 7f) { scale = 3.6f / Mathf.Max(0.01f, hb.size.y); hut.transform.localScale = Vector3.one * scale; hb = WinerySetup.WorldBounds(hut.transform); }
            Vector3 centreOffset = hb.center - hut.transform.position;
            float bottomOffset = hb.min.y - hut.transform.position.y;
            Vector2 half = new Vector2(hb.size.x, hb.size.z) * 0.5f;
            Transform HutPart(string n) => hut.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == n);
            var door = HutPart("Hut_Door");
            Vector3 hut0 = hut.transform.position;
            Vector3 doorRaw = door ? WinerySetup.WorldBounds(door).center - hb.center : Vector3.forward;
            doorRaw.y = 0f;
            if (doorRaw.sqrMagnitude < 1e-4f) doorRaw = Vector3.forward;
            // The door side of the hut: the model axis closest to the door (the door itself sits off-centre).
            Vector3 doorLocal = Mathf.Abs(doorRaw.x) > Mathf.Abs(doorRaw.z) ? new Vector3(Mathf.Sign(doorRaw.x), 0f, 0f) : new Vector3(0f, 0f, Mathf.Sign(doorRaw.z));
            Vector3 sideLocal = Vector3.Cross(Vector3.up, doorLocal);
            // Inside of the hut (model space, before it is turned): the walls' box.
            var wallsT = HutPart("Hut_Walls");
            var wb = wallsT ? WinerySetup.WorldBounds(wallsT) : hb;
            Vector3 inCentre = wb.center - hut0;
            float inDepth = Mathf.Abs(Vector3.Dot(wb.extents, new Vector3(Mathf.Abs(doorLocal.x), 0f, Mathf.Abs(doorLocal.z))));
            float inWidth = Mathf.Abs(Vector3.Dot(wb.extents, new Vector3(Mathf.Abs(sideLocal.x), 0f, Mathf.Abs(sideLocal.z))));
            float doorLateral = Vector3.Dot(doorRaw, sideLocal);
            Log($"Hut model: size {hb.size.x:F2} x {hb.size.y:F2} x {hb.size.z:F2} m (scale {scale:F2}), door side {doorLocal} (door at {doorRaw.normalized}), inside {inWidth * 2f:F2} x {inDepth * 2f:F2} m");

            // Colliders so players and the NavMesh treat it as solid.
            int cols = 0;
            foreach (var mf in hut.GetComponentsInChildren<MeshFilter>(true))
            {
                if (!mf.sharedMesh || mf.GetComponent<Collider>()) continue;
                mf.gameObject.AddComponent<MeshCollider>().sharedMesh = mf.sharedMesh;
                cols++;
            }

            // ---------------- the spot: a "FishingHutSpot" object in the scene wins; otherwise search the east bank
            Vector2 bridge = BridgeCentre(all);
            var hutCols = new HashSet<Collider>(hut.GetComponentsInChildren<Collider>(true));
            hutCols.UnionWith(smallDecorColliders);
            float bestScore = float.MaxValue;
            Vector2 bestP = default, bestFace = Vector2.right;
            float bestGround = 0f;
            var marker = all.FirstOrDefault(t => t && t.name == MarkerName);
            if (marker)
            {
                bestP = XZ(marker.position);
                var s = Nearest(stream, bestP, out float d, out _);
                // Door: the marker's forward if it was turned, else away from the water.
                bestFace = Quaternion.Angle(marker.rotation, Quaternion.identity) > 1f
                    ? XZ(marker.forward).normalized : (bestP - XZ(s.centre)).normalized;
                var rot = Quaternion.Euler(0f, Vector3.SignedAngle(doorLocal, X0Z(bestFace), Vector3.up), 0f);
                Ground(bestP, half, rot, terrain, out bestGround, out float range);
                bestScore = 0f;
                Log($"Hut at the {MarkerName} marker ({bestP.x:F1}, {bestP.y:F1}): {d:F1} m from the stream centre, ground uneven by {range:F2} m");
            }
            else
            {
                int nWater = 0, nRoad = 0, nBlocked = 0, nSlope = 0, nOk = 0;
                for (float x = bridge.x - 40f; x <= bridge.x + 40f; x += 0.5f)
                    for (float z = bridge.y - 40f; z <= bridge.y + 40f; z += 0.5f)
                    {
                        var p = new Vector2(x, z);
                        if (!InPlay(p)) continue;
                        float db = Vector2.Distance(p, bridge);
                        if (db < 8f || db > 40f) continue;
                        var s = Nearest(stream, p, out float d, out _);
                        if (p.x < s.centre.x) continue;   // across the bridge: the east bank
                        Vector2 face = (p - XZ(s.centre)).normalized;   // door away from the water
                        var rot = Quaternion.Euler(0f, Vector3.SignedAngle(doorLocal, X0Z(face), Vector3.up), 0f);
                        float radius = Mathf.Max(half.x, half.y);
                        float gap = d - radius;
                        if (gap < 3.3f || gap > 12f) { nWater++; continue; }
                        if (RoadDistance(p) < radius * 0.75f) { nRoad++; continue; }
                        if (!Clear(p, half + Vector2.one * 0.2f, rot, terrain, s.centre.y, hutCols, false, out float ground, out float range)) { nBlocked++; continue; }
                        if (range > 1.1f) { nSlope++; continue; }
                        nOk++;
                        float score = Mathf.Abs(db - 15f) + range * 4f + Mathf.Abs(gap - 4.5f) * 0.6f;
                        if (score < bestScore) { bestScore = score; bestP = p; bestFace = face; bestGround = ground; }
                    }
                Log($"Spot search: {nOk} ok, rejected {nWater} (too close / far from water), {nRoad} (road), {nBlocked} (something in the way / in the water), {nSlope} (slope)");
            }
            if (bestScore == float.MaxValue)
            {
                Object.DestroyImmediate(hut);
                return $"hut: NO FREE SPOT FOUND on the east bank near the bridge — put an empty GameObject named {MarkerName} where it should go and run again";
            }

            float hutYaw = Vector3.SignedAngle(doorLocal, X0Z(bestFace), Vector3.up);
            var hutRot = Quaternion.Euler(0f, hutYaw, 0f);
            hut.transform.rotation = hutRot;
            Vector3 c3 = X0Z(bestP, bestGround);
            hut.transform.position = c3 - hutRot * new Vector3(centreOffset.x, 0f, centreOffset.z) + Vector3.up * (-bottomOffset - 0.06f);
            var nearest = Nearest(stream, bestP, out float dWater, out _);
            Log($"Hut at ({bestP.x:F1}, {bestP.y:F1}), ground {bestGround:F2}, {Vector2.Distance(bestP, bridge):F1} m from the bridge, {dWater:F1} m from the stream centre, door facing {bestFace}");

            // Hut model space -> world (the hut is only turned about Y; its scale is already in the model-space numbers).
            Vector3 hutPos = hut.transform.position;
            Vector3 W(Vector3 local) => hutPos + hutRot * local;
            var floor = HutPart("Hut_Floor");
            float floorY = floor ? WinerySetup.WorldBounds(floor).max.y : bestGround;
            Vector3 faceW = hutRot * doorLocal;

            // ---------------- table group next to the hut (built first: the fisherman serves at it)
            string tableMsg = BuildTable(root, hut, bestP, bestFace, half, stream, terrain, bridge, out Vector2 tableP, out Vector2 tableHalf, out Quaternion tableRot, out DinnerTable dinner);

            // ---------------- the fisherman: a villager standing inside, a little in from the door, looking out
            Vector3 fisherLocal = inCentre + doorLocal * (inDepth * 0.15f);
            Vector3 fisherPos = W(fisherLocal); fisherPos.y = floorY;
            var st = Station<FishermanStation>(root, "Station_Fisherman", "Fisherman");
            st.table = dinner;
            st.interactables = new WineryInteractable[0];
            var villagerPrefab = Villager.Prefab;
            if (villagerPrefab != null)
            {
                var vgo = (GameObject)PrefabUtility.InstantiatePrefab(villagerPrefab, root);
                vgo.name = "Fisherman";
                vgo.transform.SetPositionAndRotation(fisherPos, Quaternion.LookRotation(faceW, Vector3.up));
                var v = vgo.GetComponent<Villager>();
                v.stationary = true;
                var agent = vgo.GetComponent<UnityEngine.AI.NavMeshAgent>();
                if (agent) agent.enabled = false;   // inside the hut, off the NavMesh: never used (stationary)
                st.fisherman = v;

                // The clickable part is the man himself: a trigger capsule around him.
                var talk = new GameObject("TalkZone");
                talk.transform.SetParent(vgo.transform, false);
                var cap = talk.AddComponent<CapsuleCollider>();
                cap.isTrigger = true; cap.center = new Vector3(0f, 0.95f, 0f); cap.radius = 0.42f; cap.height = 1.9f;
                vgo.AddComponent<NavMeshModifier>().ignoreFromBuild = true;   // the talk trigger is not ground
                var renderers = vgo.GetComponentsInChildren<Renderer>(true);
                WineryInteractable Part(GameObject go, InteractionPart p, Renderer[] hl)
                {
                    var wi = go.AddComponent<WineryInteractable>();
                    wi.station = st; wi.part = p; wi.index = 0;
                    wi.highlightRenderers = hl; wi.colliders = new Collider[] { cap };
                    return wi;
                }
                var talkIt = Part(talk, InteractionPart.FishermanTalk, renderers);
                // The two answers of the speech bubble: own parts (no collider of their own), range-checked against him.
                var sell = new GameObject("Option_SellFish"); sell.transform.SetParent(talk.transform, false);
                var raki = new GameObject("Option_RakiBalik"); raki.transform.SetParent(talk.transform, false);
                var finish = new GameObject("Option_FinishRakiBalik"); finish.transform.SetParent(talk.transform, false);
                st.interactables = new[] { talkIt, Part(sell, InteractionPart.FishermanSell, new Renderer[0]), Part(raki, InteractionPart.FishermanRakiBalik, new Renderer[0]),
                                           Part(finish, InteractionPart.FishermanFinish, new Renderer[0]) };
                Log($"Fisherman inside at ({fisherPos.x:F1}, {fisherPos.y:F2}, {fisherPos.z:F1}), floor {floorY:F2}, looking {faceW}");
            }
            else Log("Villager prefab missing (Resources/Villager): no fisherman — run Tools > Vineyard > Setup Villagers");

            // ---------------- rods for sale: leaning on the side wall away from the door
            string rackMsg = "rods: no rod model";
            var rodModel = FishTable.Instance ? FishTable.Instance.rodModel : AssetDatabase.LoadAssetAtPath<GameObject>(RodFbx);
            if (rodModel != null)
            {
                Vector3 rackSide = (doorLateral >= 0f ? -1f : 1f) * sideLocal;
                Vector3 wallOut = hutRot * rackSide;
                var rack = new GameObject("RodRack").transform;
                rack.SetParent(root, false);
                var rr = Station<RodRack>(root, "Station_RodRack", "Fishing Rods");
                rack.gameObject.AddComponent<NavMeshModifier>().ignoreFromBuild = true;
                var rods = new List<GameObject>();
                for (int k = -1; k <= 1; k++)
                {
                    Vector3 local = inCentre + rackSide * (inWidth - 0.3f) + doorLocal * (inDepth * 0.05f + k * 0.26f);
                    Vector3 grip = W(local); grip.y = floorY + 0.55f;
                    var rod = RodCopy(rodModel, rack, grip, Vector3.up + wallOut * 0.2f + faceW * 0.03f * k, 1.5f);
                    rod.name = $"RodForSale_{k + 2}";
                    var rb = WinerySetup.WorldBounds(rod.transform);
                    rod.transform.position += Vector3.up * (floorY + 0.02f - rb.min.y);
                    rods.Add(rod);
                }
                var allB = WinerySetup.WorldBounds(rack);
                var box = rack.gameObject.AddComponent<BoxCollider>();
                box.isTrigger = true;
                box.center = rack.InverseTransformPoint(allB.center);
                box.size = allB.size + new Vector3(0.12f, 0.05f, 0.12f);
                var ri = rack.gameObject.AddComponent<WineryInteractable>();
                ri.station = rr; ri.part = InteractionPart.RodRack; ri.index = 0;
                ri.highlightRenderers = rack.GetComponentsInChildren<Renderer>(true);
                ri.colliders = new Collider[] { box };
                rr.interactables = new[] { ri };
                rackMsg = $"rods: 3 for sale on the {(doorLateral >= 0f ? "left" : "right")} wall ({rr.price} each)";
                Log($"Rod rack at ({allB.center.x:F1}, {allB.center.y:F1}, {allB.center.z:F1})");
            }
            Physics.SyncTransforms();

            // ---------------- clear flowers / grass under both
            int removed = ClearDecor(all, bestP, half + Vector2.one * 0.8f, hutRot);
            int cells = ClearDetails(terrain, bestP, Mathf.Max(half.x, half.y) + 1.2f);
            if (tableHalf != Vector2.zero)
            {
                removed += ClearDecor(all, tableP, tableHalf + Vector2.one * 0.6f, tableRot);
                cells += ClearDetails(terrain, tableP, Mathf.Max(tableHalf.x, tableHalf.y) + 0.8f);
            }
            Log($"Cleared {removed} decor objects and {cells} grass cells");
            tableMsg += "; " + BuildClarinetist(root, hut.transform, dinner, terrain);
            return $"hut: placed {Vector2.Distance(bestP, bridge):F0} m from the bridge on the east bank ({cols} colliders), fisherman inside; {rackMsg}; {tableMsg}";
        }

        static string BuildTable(Transform root, GameObject hut, Vector2 hutP, Vector2 face, Vector2 hutHalf, List<StreamPoint> stream,
                                 Terrain terrain, Vector2 bridge, out Vector2 tableP, out Vector2 tableHalf, out Quaternion tableRot, out DinnerTable dinner)
        {
            tableP = default; tableHalf = Vector2.zero; tableRot = Quaternion.identity; dinner = null;
            var group = new GameObject("FishermanTable").transform;
            group.SetParent(root, false);
            int placed = 0;
            foreach (var (name, pos, yaw) in TableLayout)
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(DiningDir + name + ".prefab");
                if (prefab == null) { Log($"Dining Set prefab missing: {name}"); continue; }
                var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, group);
                go.transform.localPosition = pos;
                go.transform.localRotation = Quaternion.Euler(0f, yaw, 0f);
                placed++;
            }
            if (placed == 0) { Object.DestroyImmediate(group.gameObject); return "table: Dining Set prefabs missing"; }
            int converted = ConvertToUrp(group.gameObject);

            // Real-world size: table top at ~0.8 m.
            var table = group.Cast<Transform>().FirstOrDefault(t => t.name.StartsWith("Dining Table"));
            var tb = WinerySetup.WorldBounds(table ? table : group);
            float tableH = tb.max.y - group.position.y;
            float s = tableH > 0.2f ? 0.8f / tableH : 1f;
            group.localScale = Vector3.one * s;
            var gb = WinerySetup.WorldBounds(group);
            Vector3 gCentre = gb.center - group.position;
            float gBottom = gb.min.y - group.position.y;
            var half = new Vector2(gb.size.x, gb.size.z) * 0.5f;
            Log($"Table group: {placed} pieces, scale {s:F2}, footprint {gb.size.x:F2} x {gb.size.z:F2} m, {converted} materials converted to URP Lit");

            // Candidates: beside the hut (both directions along the bank) and diagonally in front of the door.
            Vector2 along = new Vector2(-face.y, face.x);
            float hr = Mathf.Max(hutHalf.x, hutHalf.y), tr = Mathf.Max(half.x, half.y);
            var cands = new List<Vector2>();
            foreach (float sgn in new[] { 1f, -1f })
            {
                cands.Add(hutP + along * sgn * (hr + tr + 0.9f));
                cands.Add(hutP + along * sgn * (hr + tr + 0.9f) + face * 0.8f);
                cands.Add(hutP + face * (hr + tr + 0.6f) + along * sgn * (hr * 0.7f));
                cands.Add(hutP + along * sgn * (hr + tr + 2f));
            }
            float yawT = Vector2.SignedAngle(along, Vector2.up);   // long side along the bank
            var rot = Quaternion.Euler(0f, yawT, 0f);
            var groupCols = new HashSet<Collider>(group.GetComponentsInChildren<Collider>(true));
            float best = float.MaxValue; Vector2 bestP = default; float bestGround = 0f;
            // Strict pass (off the roads, flat), then a relaxed one; last resort: beside the hut, out of the water.
            for (int pass = 0; pass < 2 && best == float.MaxValue; pass++)
                foreach (var c in cands)
                {
                    var sp = Nearest(stream, c, out float d, out _);
                    if (d - tr < (pass == 0 ? 4f : 3.4f)) continue;
                    if (!Clear(c, RotHalf(half, rot) + Vector2.one * 0.2f, Quaternion.identity, terrain, sp.centre.y, groupCols, pass == 0, out float ground, out float range)) continue;
                    if (range > (pass == 0 ? 0.5f : 1f)) continue;
                    float score = Vector2.Distance(c, bridge) * 0.3f + range * 5f;
                    if (score < best) { best = score; bestP = c; bestGround = ground; }
                }
            if (best == float.MaxValue)
            {
                foreach (var c in cands)
                {
                    Nearest(stream, c, out float d, out _);
                    if (d - tr < 3.4f) continue;
                    bestP = c;
                    Ground(c, half, rot, terrain, out bestGround, out _);
                    best = 0f;
                    Log("Table: no fully free spot next to the hut, placed anyway — check the screenshots");
                    break;
                }
            }
            if (best == float.MaxValue)
            {
                Object.DestroyImmediate(group.gameObject);
                return "table: no spot next to the hut (all in the water)";
            }
            group.rotation = rot;
            group.position = X0Z(bestP, bestGround) - rot * new Vector3(gCentre.x, 0f, gCentre.z) + Vector3.up * (-gBottom - 0.02f);
            tableP = bestP; tableHalf = half; tableRot = rot;
            Log($"Table at ({bestP.x:F1}, {bestP.y:F1}), ground {bestGround:F2}");
            // The furniture ships with dynamic rigidbodies: players would knock the chairs around.
            foreach (var body in group.GetComponentsInChildren<Rigidbody>(true)) { body.isKinematic = true; body.useGravity = false; }
            Physics.SyncTransforms();
            string dress = DressTable(root, group, s, out dinner);
            return $"table: {placed} Dining Set pieces next to the hut, {dress}";
        }

        // ------------------------------------------------------------------ the dinner table: place settings, seats, rakı

        static Material GenMat(string name, Color c, float smooth, bool transparent)
        {
            if (!AssetDatabase.IsValidFolder(GenDir)) AssetDatabase.CreateFolder("Assets/_Project/Generated", "Fishing");
            string path = $"{GenDir}/{name}.mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null) { m = new Material(Shader.Find("Universal Render Pipeline/Lit")); AssetDatabase.CreateAsset(m, path); }
            m.SetColor("_BaseColor", c);
            m.SetFloat("_Smoothness", smooth);
            if (transparent)
            {
                m.SetFloat("_Surface", 1f); m.SetFloat("_Blend", 0f);
                m.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
                m.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                m.SetFloat("_ZWrite", 0f);
                m.SetOverrideTag("RenderType", "Transparent");
                m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                m.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            }
            EditorUtility.SetDirty(m);
            return m;
        }

        static T Deep<T>(Transform root, string name) where T : Component =>
            root.GetComponentsInChildren<T>(true).FirstOrDefault(c => c.name == name);

        /// <summary>
        /// One DiningSetForGame in front of every chair (plate, cutlery, napkin, rakı glass), a seat point per chair,
        /// a grilled fish per plate and liquid per glass (hidden until served), the rakı bottle in the middle and the
        /// <see cref="DinnerTable"/> station that runs it all.
        /// </summary>
        static string DressTable(Transform root, Transform group, float scale, out DinnerTable dinner)
        {
            dinner = null;
            var setPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(PlaceSettingPrefab);
            var table = group.Cast<Transform>().FirstOrDefault(t => t.name.StartsWith("Dining Table"));
            var chairs = group.Cast<Transform>().Where(t => t.name.StartsWith("Dining Chair")).ToList();
            if (setPrefab == null || table == null || chairs.Count == 0) return $"no place settings ({PlaceSettingPrefab} / table / chairs missing)";

            var st = Station<DinnerTable>(root, "Station_DinnerTable", "Table");
            dinner = st;
            var rakiPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(RakiPrefabPath);
            st.drink = rakiPrefab ? rakiPrefab.GetComponent<Drink>() : null;

            var tb = WinerySetup.WorldBounds(table);
            float top = tb.max.y;
            Vector3 centre = tb.center;
            var glassMat = GenMat("RakiGlass_Glass", new Color(0.88f, 0.94f, 1f, 0.28f), 0.95f, true);
            var liquidMat = GenMat("RakiGlass_Liquid", new Color(0.94f, 0.94f, 0.9f, 1f), 0.75f, false);
            var fishTable = FishTable.Instance;
            var fishModel = fishTable != null ? (fishTable.Get(1) ?? fishTable.Get(0)) : null;

            var seats = new List<Transform>(); var fish = new List<GameObject>(); var liquids = new List<Transform>(); var glassList = new List<Transform>();
            var parts = new List<WineryInteractable>();
            WineryInteractable Part(GameObject go, InteractionPart p, int index, Collider[] cols)
            {
                var wi = go.AddComponent<WineryInteractable>();
                wi.station = st; wi.part = p; wi.index = index;
                wi.highlightRenderers = go.GetComponentsInChildren<Renderer>(true);
                wi.colliders = cols;
                parts.Add(wi);
                return wi;
            }

            for (int i = 0; i < chairs.Count; i++)
            {
                var chair = chairs[i];
                chair.name = $"Dining Chair {i + 1}";
                // The chair's side of the table: towards the table along the table's short axis.
                float side = Mathf.Sign(chair.localPosition.z);
                Vector3 facing = group.rotation * new Vector3(0f, 0f, -side);
                var cb = WinerySetup.WorldBounds(chair);

                // Seat point: on the ground in the chair, looking at the table.
                var seat = new GameObject($"Seat_{i + 1}").transform;
                seat.SetParent(group, false);
                seat.SetPositionAndRotation(new Vector3(cb.center.x, cb.min.y, cb.center.z) + facing * 0.05f, Quaternion.LookRotation(facing, Vector3.up));
                seats.Add(seat);

                // Chair: sit down / stand up.
                var chairCols = chair.GetComponentsInChildren<Collider>(true);
                if (chairCols.Length == 0)
                {
                    var bc = chair.gameObject.AddComponent<BoxCollider>();
                    bc.center = chair.InverseTransformPoint(cb.center);
                    bc.size = new Vector3(cb.size.x / chair.lossyScale.x, cb.size.y / chair.lossyScale.y, cb.size.z / chair.lossyScale.z);
                    chairCols = new Collider[] { bc };
                }
                Part(chair.gameObject, InteractionPart.Chair, i, chairCols);

                // Place setting: its plate where the demo's big plate was (in front of the chair, 0.16 in from it).
                var set = (GameObject)PrefabUtility.InstantiatePrefab(setPrefab, group);
                PrefabUtility.UnpackPrefabInstance(set, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);   // parts get removed / added below
                set.name = $"PlaceSetting_{i + 1}";
                set.transform.localRotation = chair.localRotation;
                set.transform.localScale = Vector3.one;
                set.transform.localPosition = Vector3.zero;
                foreach (var body in set.GetComponentsInChildren<Rigidbody>(true)) Object.DestroyImmediate(body);
                ConvertToUrp(set);
                var plate = Deep<Transform>(set.transform, "plate_small");
                Vector3 target = group.TransformPoint(new Vector3(chair.localPosition.x, 0f, chair.localPosition.z - side * 0.16f));
                if (plate)
                {
                    var pb = WinerySetup.WorldBounds(plate);
                    set.transform.position += new Vector3(target.x - pb.center.x, top + 0.003f - pb.min.y, target.z - pb.center.z);
                }
                else set.transform.position = new Vector3(target.x, top, target.z);
                Physics.SyncTransforms();
                // Small props don't need colliders (they would only catch the aim); the plate and glass get their own.
                foreach (var c in set.GetComponentsInChildren<Collider>(true))
                    if (!plate || c.transform != plate) Object.DestroyImmediate(c);

                // Plate: a tall trigger box so aiming at the fish on it works; click = eat.
                if (plate)
                {
                    var pb = WinerySetup.WorldBounds(plate);
                    var box = plate.GetComponent<BoxCollider>() ?? plate.gameObject.AddComponent<BoxCollider>();
                    box.isTrigger = true;
                    Vector3 ls = plate.lossyScale;
                    box.size = new Vector3(pb.size.x / ls.x, 0.12f / ls.y, pb.size.z / ls.z);
                    box.center = plate.InverseTransformPoint(new Vector3(pb.center.x, pb.min.y + 0.06f, pb.center.z));
                    var plateIt = Part(plate.gameObject, InteractionPart.Plate, i, new Collider[] { box });

                    // Grilled fish on the plate (hidden until rakı-balık is served).
                    GameObject f = fishModel != null && fishModel.model != null
                        ? FishOnPlate(fishModel.model, group, new Vector3(pb.center.x, pb.max.y, pb.center.z), group.rotation * Vector3.right, Mathf.Min(pb.size.x, pb.size.z) * 0.95f)
                        : null;
                    if (f)
                    {
                        f.name = $"GrilledFish_{i + 1}";
                        f.SetActive(false);
                        plateIt.highlightRenderers = plateIt.highlightRenderers.Concat(f.GetComponentsInChildren<Renderer>(true)).ToArray();
                    }
                    fish.Add(f);
                }
                else fish.Add(null);

                // Rakı glass: real glass material, a liquid column inside (hidden until poured), click = pour / drink.
                var glass = Deep<Transform>(set.transform, "RakiGlass");
                Transform liquid = null;
                if (glass)
                {
                    foreach (var r in glass.GetComponentsInChildren<Renderer>(true))
                    {
                        var mats = r.sharedMaterials;
                        for (int m = 0; m < mats.Length; m++) mats[m] = glassMat;
                        r.sharedMaterials = mats;
                        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    }
                    var gb = WinerySetup.WorldBounds(glass);
                    float d = Mathf.Min(gb.size.x, gb.size.z) * 0.78f, hgt = gb.size.y * 0.78f;
                    liquid = new GameObject($"Liquid_{i + 1}").transform;
                    liquid.position = new Vector3(gb.center.x, gb.min.y + gb.size.y * 0.06f, gb.center.z);
                    var col = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                    col.name = "Column";
                    Object.DestroyImmediate(col.GetComponent<Collider>());
                    col.transform.SetParent(liquid, false);
                    col.transform.localScale = new Vector3(d, hgt * 0.5f, d);
                    col.transform.localPosition = new Vector3(0f, hgt * 0.5f, 0f);
                    var cr = col.GetComponent<MeshRenderer>();
                    cr.sharedMaterial = liquidMat;
                    cr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    liquid.SetParent(group, true);
                    liquid.gameObject.SetActive(false);

                    var gbox = glass.gameObject.AddComponent<BoxCollider>();
                    gbox.isTrigger = true;
                    Vector3 ls = glass.lossyScale;
                    gbox.center = glass.InverseTransformPoint(gb.center);
                    gbox.size = new Vector3(Mathf.Max(gb.size.x, 0.08f) / ls.x, (gb.size.y + 0.03f) / ls.y, Mathf.Max(gb.size.z, 0.08f) / ls.z);
                    Part(glass.gameObject, InteractionPart.Glass, i, new Collider[] { gbox });
                }
                liquids.Add(liquid);
                glassList.Add(glass);
            }

            // The rakı bottle in the middle of the table (hidden until served).
            GameObject bottle = null;
            if (rakiPrefab != null)
            {
                bottle = (GameObject)PrefabUtility.InstantiatePrefab(rakiPrefab, group);
                bottle.name = "RakiBottle";
                bottle.transform.localScale = Vector3.one / Mathf.Max(0.01f, scale);   // real size inside the scaled group
                bottle.transform.rotation = group.rotation * Quaternion.Euler(0f, 25f, 0f);
                var bb = WinerySetup.WorldBounds(bottle.transform);
                bottle.transform.position += new Vector3(centre.x - bb.center.x, top + 0.002f - bb.min.y, centre.z - bb.center.z);
                bb = WinerySetup.WorldBounds(bottle.transform);
                var bbox = bottle.AddComponent<BoxCollider>();
                bbox.isTrigger = true;
                Vector3 ls = bottle.transform.lossyScale;
                bbox.center = bottle.transform.InverseTransformPoint(bb.center);
                bbox.size = new Vector3((bb.size.x + 0.04f) / ls.x, (bb.size.y + 0.02f) / ls.y, (bb.size.z + 0.04f) / ls.z);
                Part(bottle, InteractionPart.TableBottle, 0, new Collider[] { bbox });
                bottle.SetActive(false);
            }

            st.seats = seats.ToArray();
            st.fish = fish.ToArray();
            st.glassLiquid = liquids.ToArray();
            st.glasses = glassList.ToArray();
            st.bottle = bottle;
            st.interactables = parts.ToArray();
            int glasses = liquids.Count(l => l);
            return $"{chairs.Count} sittable chairs, {chairs.Count} place settings ({glasses} rakı glasses), rakı bottle {(bottle ? "ok" : "MISSING")}, fish on plates {(fish.Any(f => f) ? "ok" : "MISSING")}";
        }

        /// <summary>The fish model lying flat on a plate, across the table, <paramref name="length"/> m long.</summary>
        static GameObject FishOnPlate(GameObject model, Transform parent, Vector3 plateTop, Vector3 across, float length)
        {
            var f = (GameObject)PrefabUtility.InstantiatePrefab(model);
            PrefabUtility.UnpackPrefabInstance(f, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
            foreach (var c in f.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(c);
            foreach (var body in f.GetComponentsInChildren<Rigidbody>(true)) Object.DestroyImmediate(body);
            f.transform.localScale = Vector3.one;
            // Lying on its side: whichever turn leaves it flattest.
            Quaternion best = Quaternion.identity;
            float bestRatio = float.MaxValue;
            foreach (var q in new[] { Quaternion.identity, Quaternion.Euler(0f, 0f, 90f), Quaternion.Euler(90f, 0f, 0f) })
            {
                f.transform.rotation = q;
                var b = WinerySetup.WorldBounds(f.transform);
                float ratio = b.size.y / Mathf.Max(1e-4f, Mathf.Max(b.size.x, b.size.z));
                if (ratio < bestRatio) { bestRatio = ratio; best = q; }
            }
            f.transform.rotation = best;
            var fb = WinerySetup.WorldBounds(f.transform);
            Vector3 longAxis = fb.size.x >= fb.size.z ? Vector3.right : Vector3.forward;
            f.transform.rotation = Quaternion.Euler(0f, Vector3.SignedAngle(longAxis, new Vector3(across.x, 0f, across.z), Vector3.up), 0f) * best;
            fb = WinerySetup.WorldBounds(f.transform);
            float ext = Mathf.Max(fb.size.x, fb.size.z);
            if (ext > 1e-4f) f.transform.localScale = Vector3.one * (length / ext);
            fb = WinerySetup.WorldBounds(f.transform);
            f.transform.position += new Vector3(plateTop.x - fb.center.x, plateTop.y + 0.002f - fb.min.y, plateTop.z - fb.center.z);
            f.transform.SetParent(parent, true);
            foreach (var r in f.GetComponentsInChildren<Renderer>(true)) r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return f;
        }

        static Vector2 RotHalf(Vector2 half, Quaternion rot)
        {
            Vector3 a = rot * new Vector3(half.x, 0f, half.y), b = rot * new Vector3(half.x, 0f, -half.y);
            return new Vector2(Mathf.Max(Mathf.Abs(a.x), Mathf.Abs(b.x)), Mathf.Max(Mathf.Abs(a.z), Mathf.Abs(b.z)));
        }

        static StreamPoint Nearest(List<StreamPoint> stream, Vector2 p, out float dist, out int index)
        {
            dist = float.MaxValue; index = 0;
            for (int i = 0; i < stream.Count; i++)
            {
                float d = Vector2.Distance(XZ(stream[i].centre), p);
                if (d < dist) { dist = d; index = i; }
            }
            return stream[index];
        }

        /// <summary>
        /// Footprint (centre <paramref name="p"/>, half size, rotation) is above the water line, off the roads and
        /// overlaps no collider except the terrain and <paramref name="ignore"/>. Also returns the highest ground
        /// under it and how uneven it is.
        /// </summary>
        static bool Clear(Vector2 p, Vector2 half, Quaternion rot, Terrain terrain, float waterY, HashSet<Collider> ignore, bool roads, out float ground, out float range)
        {
            Ground(p, half, rot, terrain, out ground, out range, out float lo, out float hi);
            if (lo < waterY + 0.25f) return false;
            if (roads)
                for (int ix = -1; ix <= 1; ix++)
                    for (int iz = -1; iz <= 1; iz++)
                    {
                        Vector3 o = rot * new Vector3(half.x * ix, 0f, half.y * iz);
                        if (RoadDistance(new Vector2(p.x + o.x, p.y + o.z)) < 0f) return false;
                    }
            var hits = Physics.OverlapBox(new Vector3(p.x, hi + 1.6f, p.y), new Vector3(half.x, 1.5f, half.y), rot, ~0, QueryTriggerInteraction.Ignore);
            foreach (var c in hits)
            {
                if (c is TerrainCollider || ignore.Contains(c) || smallDecorColliders.Contains(c)) continue;
                if (c.bounds.size.x > 40f || c.bounds.size.z > 40f) continue;   // map boundary walls / volumes
                return false;
            }
            return true;
        }

        static void Ground(Vector2 p, Vector2 half, Quaternion rot, Terrain terrain, out float ground, out float range) =>
            Ground(p, half, rot, terrain, out ground, out range, out _, out _);

        /// <summary>Terrain under a footprint: a base height that sinks the low side a little, and how uneven it is.</summary>
        static void Ground(Vector2 p, Vector2 half, Quaternion rot, Terrain terrain, out float ground, out float range, out float lo, out float hi)
        {
            lo = float.MaxValue; hi = float.MinValue;
            for (int ix = -2; ix <= 2; ix++)
                for (int iz = -2; iz <= 2; iz++)
                {
                    Vector3 o = rot * new Vector3(half.x * ix / 2f, 0f, half.y * iz / 2f);
                    float h = terrain.SampleHeight(new Vector3(p.x + o.x, 0f, p.y + o.z)) + terrain.transform.position.y;
                    lo = Mathf.Min(lo, h); hi = Mathf.Max(hi, h);
                }
            range = hi - lo;
            ground = hi - Mathf.Min(0.3f, range * 0.5f);
        }

        /// <summary>Distance to the nearest road edge (negative = on the road), from the village builder's road lines.</summary>
        static float RoadDistance(Vector2 p)
        {
            float best = float.MaxValue;
            foreach (var (pts, width) in VillageSceneBuilder.RoadLines)
                for (int i = 0; i + 1 < pts.Length; i++)
                {
                    Vector2 a = pts[i], b = pts[i + 1], ab = b - a;
                    float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / Mathf.Max(1e-4f, ab.sqrMagnitude));
                    best = Mathf.Min(best, Vector2.Distance(p, a + ab * t) - width * 0.5f - 0.6f);   // control polygon: 0.6 m slack for the curve
                }
            return best;
        }

        // ------------------------------------------------------------------ clean-up under the new things

        static int ClearDecor(List<Transform> all, Vector2 p, Vector2 half, Quaternion rot)
        {
            var inv = Quaternion.Inverse(rot);
            var doomed = new HashSet<GameObject>();
            foreach (var t in all)
            {
                if (!t || !t.GetComponent<Renderer>() || !InDecor(t)) continue;
                var go = PrefabUtility.GetOutermostPrefabInstanceRoot(t.gameObject) ?? t.gameObject;
                if (!IsSmallDecor(go)) continue;   // big rocks / cliffs stay (they block the spot search instead)
                Vector3 c = WinerySetup.WorldBounds(go.transform).center;
                Vector3 local = inv * new Vector3(c.x - p.x, 0f, c.z - p.y);
                if (Mathf.Abs(local.x) <= half.x && Mathf.Abs(local.z) <= half.y) doomed.Add(go);
            }
            foreach (var go in doomed) Object.DestroyImmediate(go);
            return doomed.Count;
        }

        static int ClearDetails(Terrain t, Vector2 c, float r)
        {
            var td = t.terrainData;
            int res = td.detailResolution;
            if (res <= 0 || td.detailPrototypes.Length == 0) return 0;
            Vector3 tp = t.transform.position;
            int x0 = Mathf.Clamp(Mathf.FloorToInt((c.x - r - tp.x) / td.size.x * res), 0, res - 1);
            int x1 = Mathf.Clamp(Mathf.CeilToInt((c.x + r - tp.x) / td.size.x * res), 0, res - 1);
            int y0 = Mathf.Clamp(Mathf.FloorToInt((c.y - r - tp.z) / td.size.z * res), 0, res - 1);
            int y1 = Mathf.Clamp(Mathf.CeilToInt((c.y + r - tp.z) / td.size.z * res), 0, res - 1);
            int w = x1 - x0 + 1, h = y1 - y0 + 1, cleared = 0;
            for (int layer = 0; layer < td.detailPrototypes.Length; layer++)
            {
                var d = td.GetDetailLayer(x0, y0, w, h, layer);
                for (int y = 0; y < h; y++)
                    for (int x = 0; x < w; x++)
                    {
                        if (d[y, x] == 0) continue;
                        float wx = tp.x + (x0 + x + 0.5f) / res * td.size.x, wz = tp.z + (y0 + y + 0.5f) / res * td.size.z;
                        if (Vector2.Distance(new Vector2(wx, wz), c) > r) continue;
                        d[y, x] = 0; cleared++;
                    }
                td.SetDetailLayer(x0, y0, layer, d);
            }
            if (cleared > 0) EditorUtility.SetDirty(td);
            return cleared;
        }

        // ------------------------------------------------------------------ materials

        /// <summary>The Dining Set ships Built-in "Standard" materials (pink in URP): switch them to URP Lit in place.</summary>
        static int ConvertToUrp(GameObject go)
        {
            var lit = Shader.Find("Universal Render Pipeline/Lit");
            if (lit == null) return 0;
            var done = new HashSet<Material>();
            foreach (var r in go.GetComponentsInChildren<Renderer>(true))
                foreach (var m in r.sharedMaterials)
                {
                    if (!m || done.Contains(m) || m.shader == null) continue;
                    string sn = m.shader.name;
                    if (sn != "Standard" && sn != "Standard (Specular setup)" && !sn.StartsWith("Legacy Shaders/")) continue;
                    if (!AssetDatabase.GetAssetPath(m).EndsWith(".mat")) continue;   // embedded in a model: read-only
                    done.Add(m);
                    Texture Tex(string p) => m.HasProperty(p) ? m.GetTexture(p) : null;
                    float F(string p, float d) => m.HasProperty(p) ? m.GetFloat(p) : d;
                    var main = Tex("_MainTex"); var bump = Tex("_BumpMap"); var metalMap = Tex("_MetallicGlossMap");
                    Vector2 ts = m.HasProperty("_MainTex") ? m.GetTextureScale("_MainTex") : Vector2.one;
                    Vector2 to = m.HasProperty("_MainTex") ? m.GetTextureOffset("_MainTex") : Vector2.zero;
                    Color col = m.HasProperty("_Color") ? m.GetColor("_Color") : Color.white;
                    float gloss = F("_Glossiness", 0.3f), metal = F("_Metallic", 0f), bumpScale = F("_BumpScale", 1f);
                    float mode = F("_Mode", 0f), cutoff = F("_Cutoff", 0.5f);

                    m.shader = lit;
                    m.SetTexture("_BaseMap", main); m.SetTextureScale("_BaseMap", ts); m.SetTextureOffset("_BaseMap", to);
                    m.SetColor("_BaseColor", col);
                    if (bump) { m.SetTexture("_BumpMap", bump); m.SetFloat("_BumpScale", bumpScale); m.EnableKeyword("_NORMALMAP"); }
                    if (metalMap) { m.SetTexture("_MetallicGlossMap", metalMap); m.EnableKeyword("_METALLICSPECGLOSSMAP"); }
                    m.SetFloat("_Smoothness", gloss);
                    m.SetFloat("_Metallic", metal);
                    if (mode >= 2f)   // fade / transparent (glasses)
                    {
                        m.SetFloat("_Surface", 1f); m.SetFloat("_Blend", 0f);
                        m.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
                        m.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                        m.SetFloat("_ZWrite", 0f);
                        m.SetOverrideTag("RenderType", "Transparent");
                        m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                        m.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
                    }
                    else if (mode >= 1f)   // cutout
                    {
                        m.SetFloat("_AlphaClip", 1f); m.SetFloat("_Cutoff", cutoff); m.EnableKeyword("_ALPHATEST_ON");
                        m.renderQueue = (int)UnityEngine.Rendering.RenderQueue.AlphaTest;
                    }
                    EditorUtility.SetDirty(m);
                }
            if (done.Count > 0) AssetDatabase.SaveAssets();
            return done.Count;
        }

        // ------------------------------------------------------------------ helpers

        // ------------------------------------------------------------------ the clarinet player by the table

        static AudioClip Song()
        {
            string path = SongPath;
            if (AssetDatabase.LoadAssetAtPath<AudioClip>(path) == null)
            {
                var guid = AssetDatabase.FindAssets("TARKAN t:AudioClip").FirstOrDefault() ?? AssetDatabase.FindAssets("ALLAH t:AudioClip").FirstOrDefault();
                path = guid != null ? AssetDatabase.GUIDToAssetPath(guid) : null;
            }
            if (path == null) return null;
            // A whole song: streamed from disk instead of decompressed into memory.
            if (AssetImporter.GetAtPath(path) is AudioImporter ai)
            {
                var ss = ai.defaultSampleSettings;
                if (ss.loadType != AudioClipLoadType.Streaming)
                {
                    ss.loadType = AudioClipLoadType.Streaming;
                    ai.defaultSampleSettings = ss;
                    ai.SaveAndReimport();
                }
            }
            return AssetDatabase.LoadAssetAtPath<AudioClip>(path);
        }

        static string BuildClarinetist(Transform root, Transform hut, DinnerTable dinner, Terrain terrain)
        {
            var bodyModel = AssetDatabase.LoadAssetAtPath<GameObject>(ClarinetPlayerFbx);
            var group = root.Find("FishermanTable");
            if (bodyModel == null) return $"clarinetist: {ClarinetPlayerFbx} missing";
            if (group == null || dinner == null) return "clarinetist: no table";

            var go = new GameObject("Clarinetist");
            go.transform.SetParent(root, false);
            go.AddComponent<NetworkIdentity>();
            go.AddComponent<NavMeshModifier>().ignoreFromBuild = true;

            var model = (GameObject)PrefabUtility.InstantiatePrefab(bodyModel, go.transform);
            PrefabUtility.UnpackPrefabInstance(model, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
            model.name = "Model";
            model.transform.localPosition = Vector3.zero;
            ConvertToUrp(model);
            foreach (var an in model.GetComponentsInChildren<Animator>(true)) Object.DestroyImmediate(an);
            foreach (var smr in model.GetComponentsInChildren<SkinnedMeshRenderer>(true)) smr.updateWhenOffscreen = true;

            // Face +Z (the mouth socket is in front of the head).
            var head = Deep<Transform>(model.transform, "Head");
            var socket = Deep<Transform>(model.transform, "Clarinet_MouthSocket");
            if (head && socket)
            {
                Vector3 f = socket.position - head.position; f.y = 0f;
                if (f.sqrMagnitude > 1e-8f)
                {
                    float yaw = -Vector3.SignedAngle(Vector3.forward, f, Vector3.up);
                    model.transform.rotation = Quaternion.Euler(0f, yaw, 0f) * model.transform.rotation;
                    Log($"Clarinetist: turned {yaw:F0}° so he faces forward");
                }
            }
            else Log($"Clarinetist: Head {(head ? "ok" : "MISSING")}, Clarinet_MouthSocket {(socket ? "ok" : "MISSING")}");

            // Real size (1.78 m), feet on the ground.
            var b = WinerySetup.WorldBounds(model.transform);
            float scale = b.size.y > 0.01f ? 1.78f / b.size.y : 1f;
            model.transform.localScale *= scale;
            b = WinerySetup.WorldBounds(model.transform);
            model.transform.position += Vector3.up * (go.transform.position.y - b.min.y);
            Log($"Clarinetist: model {b.size.y / scale:F2} high in the file, scaled ×{scale:F3}");

            // The clarinet at the mouth socket (same file units as the body).
            string clarinetMsg = "no clarinet";
            var clModel = AssetDatabase.LoadAssetAtPath<GameObject>(ClarinetFbx);
            if (clModel != null)
            {
                var cl = (GameObject)PrefabUtility.InstantiatePrefab(clModel, model.transform);
                PrefabUtility.UnpackPrefabInstance(cl, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
                cl.name = "Clarinet";
                ConvertToUrp(cl);
                cl.transform.localScale = Vector3.one;
                if (socket) { cl.transform.SetPositionAndRotation(socket.position, socket.rotation); cl.transform.SetParent(socket, true); }
                var cb = WinerySetup.WorldBounds(cl.transform);
                float len = Mathf.Max(cb.size.x, Mathf.Max(cb.size.y, cb.size.z));
                if (len < 0.3f || len > 1.2f)
                {
                    // Different units in the two files: make it a 66 cm clarinet, keeping its pivot at the socket.
                    cl.transform.localScale *= 0.66f / Mathf.Max(0.001f, len);
                    cb = WinerySetup.WorldBounds(cl.transform);
                    Log($"Clarinetist: clarinet was {len:F2} m long, rescaled to 0.66 m");
                    len = 0.66f;
                }
                float fromMouth = socket ? Vector3.Distance(cb.ClosestPoint(socket.position), socket.position) : -1f;
                clarinetMsg = $"clarinet {len:F2} m at the {(socket ? "mouth socket" : "model root")}";
                Log($"Clarinetist: clarinet bounds {cb.center} size {cb.size}, {fromMouth:F2} m from the mouth");
            }

            // Station: where he strolls, the song, the click zone.
            var tb = WinerySetup.WorldBounds(group);
            var cn = go.AddComponent<Clarinetist>();
            cn.displayName = "Clarinet Player";
            cn.table = dinner;
            cn.tableCentre = tb.center;
            cn.ringRadius = Mathf.Max(tb.extents.x, tb.extents.z) + 0.7f;

            Vector3 away = tb.center - (hut ? WinerySetup.WorldBounds(hut).center : tb.center - Vector3.forward);
            away.y = 0f; away = away.sqrMagnitude > 1e-4f ? away.normalized : Vector3.forward;
            Vector3 start = tb.center + away * cn.ringRadius;
            start.y = terrain ? terrain.SampleHeight(start) + terrain.transform.position.y : tb.min.y;
            go.transform.SetPositionAndRotation(start, Quaternion.LookRotation(-away, Vector3.up));
            // He walks in from the hut side when rakı-balık is ordered (and back there when it ends).
            Vector3 entry = tb.center - away * (cn.ringRadius + 2.2f);
            entry.y = terrain ? terrain.SampleHeight(entry) + terrain.transform.position.y : tb.min.y;
            cn.entryPoint = entry;

            var src = go.AddComponent<AudioSource>();
            src.clip = Song();
            src.playOnAwake = false;
            src.loop = true;
            src.volume = 0f;
            src.spatialBlend = 1f;
            src.rolloffMode = AudioRolloffMode.Logarithmic;
            src.minDistance = 3f;
            src.maxDistance = 35f;
            src.dopplerLevel = 0f;
            cn.music = src;

            var zone = new GameObject("PlayZone");
            zone.transform.SetParent(go.transform, false);
            var cap = zone.AddComponent<CapsuleCollider>();
            cap.isTrigger = true; cap.center = new Vector3(0f, 0.9f, 0f); cap.radius = 0.4f; cap.height = 1.8f;
            var wi = zone.AddComponent<WineryInteractable>();
            wi.station = cn; wi.part = InteractionPart.ClarinetEar; wi.index = 0;
            wi.highlightRenderers = model.GetComponentsInChildren<Renderer>(true);
            wi.colliders = new Collider[] { cap };
            cn.interactables = new[] { wi };

            Log($"Clarinetist at ({start.x:F1}, {start.y:F2}, {start.z:F1}), strolls {cn.ringRadius:F1} m around the table; song {(src.clip ? src.clip.name : "MISSING")}");
            return $"clarinetist: {clarinetMsg}, song {(src.clip ? "ok" : "MISSING")}";
        }

        static T Station<T>(Transform parent, string name, string display) where T : WineryStation
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.AddComponent<NetworkIdentity>();
            var st = go.AddComponent<T>();
            st.displayName = display;
            return st;
        }

        static string RebakeNavMesh()
        {
            var surface = Object.FindFirstObjectByType<NavMeshSurface>();
            if (surface == null) return "navmesh: no NavMeshSurface";
            string path = surface.navMeshData ? AssetDatabase.GetAssetPath(surface.navMeshData) : null;
            surface.BuildNavMesh();
            if (!string.IsNullOrEmpty(path) && surface.navMeshData != null)
            {
                AssetDatabase.DeleteAsset(path);
                AssetDatabase.CreateAsset(surface.navMeshData, path);
            }
            EditorUtility.SetDirty(surface);
            return "navmesh: rebaked";
        }

        // ------------------------------------------------------------------ screenshots for review

        static string Screenshots()
        {
            var scene = EditorSceneManager.GetActiveScene();
            var village = scene.GetRootGameObjects().FirstOrDefault(g => g.name == "Village");
            var root = village ? village.transform.Find(RootName) : null;
            var hut = root ? root.Find("FishingHut") : null;
            var table = root ? root.Find("FishermanTable") : null;
            var fisher = root ? root.Find("Fisherman") : null;
            var rack = root ? root.Find("RodRack") : null;
            var clar = root ? root.Find("Clarinetist") : null;
            if (!hut) return "screenshots: skipped (no hut)";
            Directory.CreateDirectory(ShotDir);

            var hb = WinerySetup.WorldBounds(hut);
            Vector3 face = fisher ? fisher.forward : hut.forward;
            Vector3 c = hb.center;
            var shots = new List<string>();

            // The meal shot shows everything that is hidden until served: the fish, the bottle, full glasses.
            var dinner = root.GetComponentInChildren<DinnerTable>(true);
            var hidden = new List<GameObject>();
            if (dinner)
            {
                if (dinner.fish != null) hidden.AddRange(dinner.fish.Where(f => f));
                if (dinner.glassLiquid != null) hidden.AddRange(dinner.glassLiquid.Where(l => l).Select(l => l.gameObject));
                if (dinner.bottle) hidden.Add(dinner.bottle);
            }
            try
            {
                Shot("1_overview", c + face * 13f + Vector3.up * 9f + Vector3.Cross(Vector3.up, face) * 6f, c, 50f, shots);
                Shot("2_front", c + face * 6.5f + Vector3.up * 1.2f, new Vector3(c.x, hb.min.y + 1.3f, c.z), 60f, shots);
                if (fisher)
                {
                    // From the doorway / porch into the hut: the fisherman and the rods.
                    Vector3 eye = fisher.position + face * 2.6f + Vector3.up * 1.6f;
                    Vector3 look = rack ? Vector3.Lerp(fisher.position + Vector3.up * 1.1f, WinerySetup.WorldBounds(rack).center, 0.35f) : fisher.position + Vector3.up * 1.1f;
                    Shot("6_inside", eye, look, 70f, shots);
                }
                if (table)
                {
                    var tb = WinerySetup.WorldBounds(table);
                    Vector3 dir = (tb.center - c); dir.y = 0f; dir.Normalize();
                    Shot("3_table", tb.center + dir * 3.5f + face * 2f + Vector3.up * 1.6f, tb.center, 60f, shots);
                    foreach (var go in hidden) go.SetActive(true);
                    Shot("7_meal", tb.center + dir * 1.2f + face * 0.9f + Vector3.up * 1.35f, tb.center, 55f, shots);
                    if (dinner && dinner.seats != null && dinner.seats.Length > 0 && dinner.seats[0])
                    {
                        var s0 = dinner.seats[0];
                        Shot("8_seated_view", s0.position + Vector3.up * 1.2f, s0.position + s0.forward * 1.2f + Vector3.up * 0.75f, 75f, shots);
                    }
                }
                if (clar)
                {
                    // Close up from the front and from the side (to check the clarinet sits at his mouth).
                    Vector3 cp = clar.position + Vector3.up * 1.1f;
                    Shot("9_clarinetist", cp + clar.forward * 2.2f + Vector3.up * 0.3f, cp + Vector3.up * 0.25f, 50f, shots);
                    Shot("10_clarinetist_side", cp + clar.right * 1.8f + clar.forward * 0.5f + Vector3.up * 0.4f, cp + Vector3.up * 0.4f, 45f, shots);
                }
                Shot("4_from_water", c - face * 12f + Vector3.up * 3f, c, 55f, shots);
                Shot("5_map", c + Vector3.up * 45f + face * 0.01f, c, 0f, shots, ortho: 26f);
            }
            finally { foreach (var go in hidden) if (go) go.SetActive(false); }
            return $"screenshots: {shots.Count} in {ShotDir}";
        }

        static void Shot(string name, Vector3 from, Vector3 at, float fov, List<string> list, float ortho = 0f)
        {
            var go = new GameObject("FishingShotCam") { hideFlags = HideFlags.HideAndDontSave };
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
                string path = Path.Combine(ShotDir, name + ".png");
                File.WriteAllBytes(path, tex.EncodeToPNG());
                Object.DestroyImmediate(tex);
                list.Add(path);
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

    public static partial class VillageSceneBuilder
    {
        /// <summary>Road control polylines and widths (for tools that must keep off the roads).</summary>
        internal static IEnumerable<(Vector2[] pts, float width)> RoadLines => Roads.Select(r => (r.ctrl, r.width));
    }
}
