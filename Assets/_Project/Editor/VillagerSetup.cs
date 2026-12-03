using System.Collections.Generic;
using System.Linq;
using Mirror;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using Vineyard.NPC;

namespace Vineyard.EditorTools
{
    /// <summary>
    /// Tools > Vineyard > Setup Villagers (also run by Setup Build System). Idempotent.
    /// Builds Resources/Villager.prefab from Assets/Villager.fbx (made in Art/Villager.blend, scene "NPCStudio"):
    /// NetworkIdentity + NavMeshAgent + NetworkTransformUnreliable + <see cref="Villager"/>, with the limbs, hats and
    /// extras wired by object name and every material slot mapped to a colour region by its Blender material name.
    /// </summary>
    public static class VillagerSetup
    {
        const string FbxPath = "Assets/Villager.fbx";
        const string MatDir = "Assets/_Project/Materials/Villager";
        static string PrefabPath => $"Assets/_Project/Resources/{Villager.ResourcePath}.prefab";

        static readonly Dictionary<string, VillagerRegion> Regions = new Dictionary<string, VillagerRegion>
        {
            { "Skin", VillagerRegion.Skin }, { "Shirt", VillagerRegion.Shirt }, { "Pants", VillagerRegion.Pants },
            { "Hair", VillagerRegion.Hair }, { "Boots", VillagerRegion.Boots }, { "Hat", VillagerRegion.Hat },
            { "Accent", VillagerRegion.Accent }, { "Cloth", VillagerRegion.Cloth },
            { "Eyes", VillagerRegion.Fixed }, { "Grapes", VillagerRegion.Fixed },
        };
        static readonly Dictionary<string, Color> FixedColors = new Dictionary<string, Color>
        {
            { "Eyes", new Color(0.06f, 0.05f, 0.05f) }, { "Grapes", new Color(0.36f, 0.10f, 0.40f) },
        };

        static readonly Dictionary<string, string[]> Groups = new Dictionary<string, string[]>
        {
            { "Head", new[] { "Hair", "HairBack", "Fringe", "EyeL", "EyeR", "Nose", "EarL", "EarR",
                              "Hat_Straw", "Hat_Cap", "Hat_Beanie", "Hat_Scarf", "Acc_Beard", "Acc_Moustache" } },
            { "LegL", new[] { "BootL" } }, { "LegR", new[] { "BootR" } },
            { "ArmL", new[] { "HandL" } }, { "ArmR", new[] { "HandR" } },
        };

        [MenuItem("Tools/Vineyard/Setup Villagers")]
        public static void Menu() => Debug.Log("[NPC] " + Setup());

        public static string Setup()
        {
            var importer = AssetImporter.GetAtPath(FbxPath) as ModelImporter;
            if (importer == null) return $"{FbxPath} missing — export it from Art/Villager.blend (scene NPCStudio).";
            // Embedded materials keep the Blender slot names (NPC_Skin, NPC_Shirt, ...), which map slots to colour regions.
            if (importer.importAnimation || importer.materialImportMode != ModelImporterMaterialImportMode.ImportStandard
                || importer.materialLocation != ModelImporterMaterialLocation.InPrefab)
            {
                importer.importAnimation = false;
                importer.animationType = ModelImporterAnimationType.None;
                importer.materialImportMode = ModelImporterMaterialImportMode.ImportStandard;
                importer.materialLocation = ModelImporterMaterialLocation.InPrefab;
                importer.SaveAndReimport();
            }
            var fbx = AssetDatabase.LoadAssetAtPath<GameObject>(FbxPath);

            var root = new GameObject(Villager.ResourcePath);
            try
            {
                root.AddComponent<NetworkIdentity>();
                var agent = root.AddComponent<NavMeshAgent>();
                agent.agentTypeID = 0;
                agent.radius = 0.3f;
                agent.height = 1.85f;
                agent.speed = 1.15f;
                agent.acceleration = 5f;
                agent.angularSpeed = 300f;
                agent.stoppingDistance = 0.2f;
                agent.autoBraking = true;
                agent.obstacleAvoidanceType = ObstacleAvoidanceType.MedQualityObstacleAvoidance;
                agent.enabled = false;

                var nt = root.AddComponent<NetworkTransformUnreliable>();
                nt.syncPosition = true; nt.syncRotation = true; nt.syncScale = false;
                nt.coordinateSpace = CoordinateSpace.World;

                var v = root.AddComponent<Villager>();

                var model = (GameObject)PrefabUtility.InstantiatePrefab(fbx, root.transform);
                PrefabUtility.UnpackPrefabInstance(model, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
                model.name = "Model";
                model.transform.localPosition = Vector3.zero;
                model.transform.localRotation = Quaternion.identity;
                model.transform.localScale = Vector3.one;

                Transform Find(string n) => model.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == n);

                // The FBX is flat (every part at its pivot, no parenting, so nothing gets mangled by axis conversion).
                // Rebuild the moving groups here: what follows the head, each leg and each arm.
                foreach (var g in Groups)
                {
                    var parent = Find(g.Key);
                    if (!parent) continue;
                    foreach (var childName in g.Value)
                    {
                        var c = Find(childName);
                        if (c) c.SetParent(parent, true);
                    }
                }

                // Face +Z (the agent's forward): the nose must be in front of the head.
                var head = Find("Head"); var nose = Find("Nose");
                if (head && nose && root.transform.InverseTransformPoint(nose.position).z < root.transform.InverseTransformPoint(head.position).z)
                    model.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
                // Feet on the root.
                var b = WinerySetup.WorldBounds(model.transform);
                model.transform.position -= new Vector3(b.center.x, b.min.y, b.center.z);

                v.legL = Find("LegL"); v.legR = Find("LegR");
                v.armL = Find("ArmL"); v.armR = Find("ArmR");
                v.head = head;
                v.hats = new[] { "Hat_Straw", "Hat_Cap", "Hat_Beanie", "Hat_Scarf" }.Select(Find).Where(t => t).Select(t => t.gameObject).ToArray();
                v.beard = Find("Acc_Beard")?.gameObject;
                v.moustache = Find("Acc_Moustache")?.gameObject;
                v.apron = Find("Acc_Apron")?.gameObject;
                v.bag = Find("Acc_Bag")?.gameObject;
                v.basket = Find("Acc_Basket")?.gameObject;

                // Materials: one template per region (white; tinted at runtime), fixed colours for eyes/grapes.
                var tints = new List<VillagerTint>();
                int unmapped = 0;
                foreach (var r in model.GetComponentsInChildren<MeshRenderer>(true))
                {
                    var mesh = r.GetComponent<MeshFilter>().sharedMesh;
                    int count = mesh ? mesh.subMeshCount : 1;
                    var names = r.sharedMaterials.Select(m => m ? m.name : "").ToList();
                    var mats = new Material[count];
                    for (int i = 0; i < count; i++)
                    {
                        string key = i < names.Count ? names[i].Replace("NPC_", "") : "Skin";
                        if (!Regions.TryGetValue(key, out var region)) { region = VillagerRegion.Fixed; unmapped++; }
                        mats[i] = region == VillagerRegion.Fixed
                            ? Mat(key, FixedColors.TryGetValue(key, out var fc) ? fc : Color.gray)
                            : Mat("Base", Color.white);
                        if (region != VillagerRegion.Fixed) tints.Add(new VillagerTint { renderer = r, slot = i, region = region });
                    }
                    r.sharedMaterials = mats;
                    r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
                }
                v.tints = tints.ToArray();

                foreach (var c in root.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(c);

                var saved = PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
                return saved
                    ? $"Villager prefab: {v.tints.Length} tinted slots, {v.hats.Length} hats, rig {(v.legL && v.legR && v.armL && v.armR && v.head ? "ok" : "INCOMPLETE")}{(unmapped > 0 ? $", {unmapped} unmapped slots" : "")}, model {(model.transform.localRotation == Quaternion.identity ? "0°" : "180°")}"
                    : "Villager prefab: SAVE FAILED";
            }
            finally { Object.DestroyImmediate(root); }
        }

        static Material Mat(string name, Color c)
        {
            if (!AssetDatabase.IsValidFolder(MatDir)) AssetDatabase.CreateFolder("Assets/_Project/Materials", "Villager");
            string path = $"{MatDir}/Villager_{name}.mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null) { m = new Material(Shader.Find("Universal Render Pipeline/Lit")); AssetDatabase.CreateAsset(m, path); }
            m.SetColor("_BaseColor", c);
            m.SetFloat("_Smoothness", 0.12f);
            m.enableInstancing = true;
            EditorUtility.SetDirty(m);
            return m;
        }
    }
}
