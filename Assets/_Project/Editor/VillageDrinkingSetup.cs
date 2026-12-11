using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Vineyard.Drinks;
using Vineyard.Upgrades;
using Vineyard.Winery;

namespace Vineyard.EditorTools
{
    /// <summary>
    /// Tools > Vineyard > Setup Village Drinking: everything the villagers' drinking needs that lives in assets / the scene.
    ///  * Resources/Drinks/Wine: the bottle's wine is "Köpek Öldüren", 2 money a litre, recipe 1 grape → 1 L;
    ///  * the giant bottle sells it at the tap (pouring in no longer pays: the villagers do);
    ///  * every grapevine (village rows + the buildable one) knows Assets/Grapevine_Withered.fbx;
    ///  * the Thirst team upgrade gets the bottle icon;
    ///  * then Setup UI (the villager tag over the head, the 4th upgrade card).
    /// Safe to run again. Writes Logs/VillageDrinking/report.txt.
    /// </summary>
    public static class VillageDrinkingSetup
    {
        const string WinePath = "Assets/_Project/Resources/Drinks/Wine.prefab";
        const string VinePath = "Assets/Grapevine.fbx";
        const string WitheredPath = "Assets/Grapevine_Withered.fbx";
        const string BuildableVinePath = "Assets/_Project/Resources/Buildables/Buildable_Grapevine.prefab";
        const string TeamPath = "Assets/_Project/Resources/TeamUpgrades.prefab";
        const string BottleIconPath = "Assets/_Project/Resources/UI/Wine/IconBottle.png";
        const string ReportDir = "Logs/VillageDrinking";

        [MenuItem("Tools/Vineyard/Setup Village Drinking")]
        public static void Menu()
        {
            string msg = Run();
            Debug.Log("[VillageDrinking] " + msg);
            EditorUtility.DisplayDialog("Setup Village Drinking", msg, "OK");
        }

        public static string Run()
        {
            var log = new List<string> { SetupWine(), SetupBottle(), SetupWithered(), SetupThirst(), SetupVillager(), UISetup.Run() };
            string msg = string.Join("\n", log);
            Directory.CreateDirectory(ReportDir);
            File.WriteAllText(Path.Combine(ReportDir, "report.txt"), msg + "\n");
            return msg;
        }

        static string SetupWine()
        {
            if (AssetDatabase.LoadAssetAtPath<GameObject>(WinePath) == null) return "wine: Resources/Drinks/Wine.prefab NOT FOUND";
            using (var scope = new PrefabUtility.EditPrefabContentsScope(WinePath))
            {
                var d = scope.prefabContentsRoot.GetComponent<Drink>();
                if (d == null) return "wine: no Drink component on Wine.prefab";
                d.displayName = "Donkey Killer";   // Köpek Öldüren; the recipe book name (Tools > Vineyard > Setup Recipes)
                d.pricePerLitre = 2f;
                d.litresPerGrape = 1f;
                d.recipe = "1 grape → 1 L: press the grapes, ferment the juice";
                d.description = "The village's cheap red. They say it could kill a dog — the villagers can't get enough of it.";
            }
            return "wine: Donkey Killer, 2 / L, 1 grape → 1 L";
        }

        static string SetupBottle()
        {
            var wine = AssetDatabase.LoadAssetAtPath<GameObject>(WinePath);
            var drink = wine ? wine.GetComponent<Drink>() : null;
            int n = 0;
            foreach (var b in Object.FindObjectsByType<GiantWineBottleController>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                Undo.RecordObject(b, "Village drinking");
                b.moneyPerLitre = 0f;
                if (drink) b.drink = drink;
                EditorUtility.SetDirty(b);
                PrefabUtility.RecordPrefabInstancePropertyModifications(b);
                n++;
            }
            if (n > 0) EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
            return n > 0 ? $"bottle: sells {(drink ? drink.displayName : "wine")} at the tap, pouring pays nothing" : "bottle: no GiantWineBottleController in the open scene";
        }

        static string SetupWithered()
        {
            var vineFbx = AssetDatabase.LoadAssetAtPath<GameObject>(VinePath);
            var witheredFbx = AssetDatabase.LoadAssetAtPath<GameObject>(WitheredPath);
            if (vineFbx == null || witheredFbx == null) return $"withered: {(witheredFbx == null ? WitheredPath : VinePath)} NOT FOUND";
            // The withered model goes where the living one is: under the vine, undoing the living FBX root's transform.
            Quaternion rot = Quaternion.Inverse(vineFbx.transform.localRotation) * witheredFbx.transform.localRotation;
            Vector3 vs = vineFbx.transform.localScale, ws = witheredFbx.transform.localScale;
            Vector3 scale = new Vector3(ws.x / Mathf.Max(1e-4f, vs.x), ws.y / Mathf.Max(1e-4f, vs.y), ws.z / Mathf.Max(1e-4f, vs.z));

            void Apply(GrapevineController g)
            {
                g.witheredModel = witheredFbx;
                g.witheredRotation = rot;
                g.witheredScale = scale;
            }

            int scene = 0;
            foreach (var g in Object.FindObjectsByType<GrapevineController>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                Undo.RecordObject(g, "Village drinking");
                Apply(g);
                EditorUtility.SetDirty(g);
                PrefabUtility.RecordPrefabInstancePropertyModifications(g);
                scene++;
            }
            if (scene > 0) EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());

            int prefab = 0;
            if (AssetDatabase.LoadAssetAtPath<GameObject>(BuildableVinePath) != null)
                using (var scope = new PrefabUtility.EditPrefabContentsScope(BuildableVinePath))
                    foreach (var g in scope.prefabContentsRoot.GetComponentsInChildren<GrapevineController>(true)) { Apply(g); prefab++; }
            return $"withered: {scene} vines in the scene + {prefab} in the buildable grapevine use Grapevine_Withered.fbx";
        }

        const string BunchPath = "Assets/GrapeBunch.fbx";
        const string VillagerPath = "Assets/_Project/Resources/Villager.prefab";

        /// <summary>The villagers eat the same grape bunch that grows on the vines.</summary>
        static string SetupVillager()
        {
            var bunch = AssetDatabase.LoadAssetAtPath<GameObject>(BunchPath);
            if (bunch == null) return $"villager: {BunchPath} NOT FOUND";
            if (AssetDatabase.LoadAssetAtPath<GameObject>(VillagerPath) == null) return "villager: Resources/Villager.prefab NOT FOUND";
            using (var scope = new PrefabUtility.EditPrefabContentsScope(VillagerPath))
            {
                var v = scope.prefabContentsRoot.GetComponent<Vineyard.NPC.Villager>();
                if (v == null) return "villager: no Villager component";
                v.grapeBunch = bunch;
            }
            return "villager: eats GrapeBunch.fbx";
        }

        static string SetupThirst()
        {
            if (AssetDatabase.LoadAssetAtPath<GameObject>(TeamPath) == null) return "thirst: Resources/TeamUpgrades.prefab NOT FOUND";
            using (var scope = new PrefabUtility.EditPrefabContentsScope(TeamPath))
            {
                var team = scope.prefabContentsRoot.GetComponent<TeamUpgrades>();
                if (team == null) return "thirst: no TeamUpgrades component";
                if (team.thirst == null || team.thirst.cost == null || team.thirst.cost.Length < TeamUpgrades.MaxLevel)
                    team.thirst = new TeamUpgrades.Track { label = "Thirst", cost = new[] { 20f, 45f, 90f }, value = new[] { 4f, 6f, 9f, 13f } };
                if (string.IsNullOrEmpty(team.thirst.label)) team.thirst.label = "Thirst";
                if (team.thirst.icon == null) team.thirst.icon = AssetDatabase.LoadAssetAtPath<Texture2D>(BottleIconPath);
            }
            return "thirst: team upgrade (4 → 6 → 9 → 13 L per villager)";
        }
    }
}
