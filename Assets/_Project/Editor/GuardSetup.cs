using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using Mirror;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;
using Vineyard.Guard;
using Vineyard.Winery;

namespace Vineyard.EditorTools
{
    /// <summary>
    /// Tools > Vineyard > Setup Vineyard Guard. Idempotent: the scene part lives under Village/Guard and is rebuilt on
    /// every run; the weapon table keeps your tuning (only the model axes are measured again).
    ///
    ///  * Resources/Guard/WeaponTable.asset: the club (Assets/WoodenClub.fbx) and slingshot (Assets/Slingshot.fbx), where
    ///    their grip / tip / front are (measured from the meshes), the tuning and the prices.
    ///  * Resources/WorldWeapon.prefab: a weapon lying on the ground (put down with Q), and the hand-slot icons
    ///    (UI/Icons/Icon_Club.png, Icon_Slingshot.png; replace them with your own and they are kept).
    ///  * Player prefab: <see cref="PlayerWeapon"/>, the icons on the HUD.
    ///  * Scene: the guard's rack (<see cref="WeaponRack"/>) next to the vineyard, on the side towards the giant bottle,
    ///    or at an empty GameObject named "GuardRackSpot" if there is one (its forward = the rack's front).
    ///  * Logs/GuardSetup: a report and screenshots (the rack, first-person views of both weapons, both on the ground).
    /// </summary>
    public static class GuardSetup
    {
        const string Dir = "Assets/_Project/Resources/Guard";
        const string GenDir = "Assets/_Project/Generated/Guard";
        const string TablePath = Dir + "/WeaponTable.asset";
        const string PlayerPrefabPath = "Assets/_Project/Prefabs/NetworkPlayer.prefab";
        const string ClubFbx = "Assets/WoodenClub.fbx";
        const string SlingFbx = "Assets/Slingshot.fbx";
        const string ClubIconPath = "Assets/_Project/UI/Icons/Icon_Club.png";
        const string SlingIconPath = "Assets/_Project/UI/Icons/Icon_Slingshot.png";
        const string RootName = "Guard";
        const string MarkerName = "GuardRackSpot";
        const string ShotDir = "Logs/GuardSetup";

        static readonly StringBuilder report = new StringBuilder();
        static void Log(string s) => report.AppendLine(s);

        [MenuItem("Tools/Vineyard/Setup Vineyard Guard")]
        public static void Menu()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                EditorUtility.DisplayDialog("Vineyard Guard", "Exit Play Mode first.", "OK");
                return;
            }
            Debug.Log("[Guard] " + SetupAll());
        }

        public static string SetupAll()
        {
            report.Clear();
            string a = SetupAssets(out var table);
            string p = SetupPlayerPrefab();
            string s = SetupScene(table);
            EditorSceneManager.SaveOpenScenes();
            string shots = Screenshots(table);
            Directory.CreateDirectory(ShotDir);
            File.WriteAllText(Path.Combine(ShotDir, "report.txt"), $"{a}\n{p}\n{s}\n{shots}\n\n{report}");
            return $"{a} | {p} | {s} | {shots}";
        }

        /// <summary>True for everything this tool owns (Village/Guard), so other setup tools leave it alone.</summary>
        public static bool IsGuardObject(Transform t)
        {
            for (var p = t; p != null; p = p.parent)
                if (p.name == RootName && p.parent != null && p.parent.name == "Village") return true;
            return false;
        }

        // ================================================================== assets

        public static string SetupAssets(out WeaponTable table)
        {
            if (!AssetDatabase.IsValidFolder(Dir)) AssetDatabase.CreateFolder("Assets/_Project/Resources", "Guard");
            table = AssetDatabase.LoadAssetAtPath<WeaponTable>(TablePath);
            bool created = table == null;
            if (created) { table = ScriptableObject.CreateInstance<WeaponTable>(); AssetDatabase.CreateAsset(table, TablePath); }
            if (table.clubModel == null) table.clubModel = AssetDatabase.LoadAssetAtPath<GameObject>(ClubFbx);
            if (table.slingshotModel == null) table.slingshotModel = AssetDatabase.LoadAssetAtPath<GameObject>(SlingFbx);
            string club = MeasureClub(table);
            string sling = MeasureSlingshot(table);
            EditorUtility.SetDirty(table);
            AssetDatabase.SaveAssets();
            string world = BuildWorldWeapon();
            string icons = Icon(table, WeaponKind.Club, ClubIconPath) + ", " + Icon(table, WeaponKind.Slingshot, SlingIconPath);
            return $"Weapon table {(created ? "created" : "kept")}: {club}; {sling}; {world}; {icons}";
        }

        /// <summary>Every vertex of the model (in its root's space), optionally only of the renderers <paramref name="only"/> accepts.</summary>
        static List<Vector3> Vertices(GameObject model, System.Func<Renderer, bool> only, out GameObject instance)
        {
            instance = (GameObject)PrefabUtility.InstantiatePrefab(model);
            instance.hideFlags = HideFlags.HideAndDontSave;
            var root = instance.transform;
            var pts = new List<Vector3>();
            foreach (var r in instance.GetComponentsInChildren<Renderer>(true))
            {
                if (only != null && !only(r)) continue;
                Mesh mesh = r is SkinnedMeshRenderer smr ? smr.sharedMesh : r.GetComponent<MeshFilter>() ? r.GetComponent<MeshFilter>().sharedMesh : null;
                if (mesh == null) continue;
                foreach (var v in mesh.vertices) pts.Add(root.InverseTransformPoint(r.transform.TransformPoint(v)));
            }
            return pts;
        }

        /// <summary>
        /// Long axis of a stick-like set of points and its two ends; <paramref name="thin"/> is the end with the
        /// smaller cross-section (a club's handle, a slingshot's grip). Points are on the centre line of each end.
        /// </summary>
        static bool Axis(List<Vector3> pts, out int axis, out Vector3 thin, out Vector3 thick, out float length, out float thinR, out float thickR)
        {
            axis = 1; thin = thick = Vector3.zero; length = 0f; thinR = thickR = 0f;
            if (pts.Count < 4) return false;
            Vector3 min = pts[0], max = pts[0];
            foreach (var p in pts) { min = Vector3.Min(min, p); max = Vector3.Max(max, p); }
            Vector3 size = max - min;
            int ax = size.x >= size.y && size.x >= size.z ? 0 : size.y >= size.z ? 1 : 2;
            axis = ax;
            float lo = min[ax], hi = max[ax];
            length = hi - lo;
            float slice = length * 0.2f;
            Vector3 End(bool low, out float radius)
            {
                var sel = pts.Where(p => low ? p[ax] <= lo + slice : p[ax] >= hi - slice).ToList();
                Vector3 c = Vector3.zero;
                foreach (var p in sel) c += p;
                c /= Mathf.Max(1f, sel.Count);
                float r = 0f;
                foreach (var p in sel) { var d = p - c; d[ax] = 0f; r = Mathf.Max(r, d.magnitude); }
                radius = r;
                c[ax] = low ? lo : hi;
                return c;
            }
            Vector3 a = End(true, out float ra), b = End(false, out float rb);
            if (ra <= rb) { thin = a; thick = b; thinR = ra; thickR = rb; }
            else { thin = b; thick = a; thinR = rb; thickR = ra; }
            return true;
        }

        static string MeasureClub(WeaponTable t)
        {
            if (t.clubModel == null) return $"club: {ClubFbx} MISSING";
            var pts = Vertices(t.clubModel, null, out var inst);
            try
            {
                if (!Axis(pts, out int axis, out var thin, out var thick, out float len, out float rThin, out float rThick)) return "club: no mesh";
                // The hand holds the handle a little in from its end.
                t.clubGrip = Vector3.Lerp(thin, thick, 0.1f);
                t.clubTip = thick;
                Log($"Club: {pts.Count} vertices, long axis {"XYZ"[axis]}, {len:F3} model units long; handle end {thin} (r {rThin:F3}), head end {thick} (r {rThick:F3}); grip {t.clubGrip}");
                return $"club measured ({"XYZ"[axis]} axis, head {rThick / Mathf.Max(1e-4f, rThin):F1}× the handle)";
            }
            finally { Object.DestroyImmediate(inst); }
        }

        static string MeasureSlingshot(WeaponTable t)
        {
            if (t.slingshotModel == null) return $"slingshot: {SlingFbx} MISSING";
            // The frame only (handle + fork): the band hangs off it and would skew the axis.
            var pts = Vertices(t.slingshotModel, r => !r.name.ToLowerInvariant().Contains("elastic") && !r.name.ToLowerInvariant().Contains("pouch"), out var inst);
            if (pts.Count < 4) { Object.DestroyImmediate(inst); pts = Vertices(t.slingshotModel, null, out inst); }
            try
            {
                if (!Axis(pts, out int axis, out var thin, out var thick, out float len, out float rThin, out float rThick)) return "slingshot: no mesh";
                t.slingGrip = Vector3.Lerp(thin, thick, 0.3f);
                t.slingTop = thick;
                var root = inst.transform;
                Transform Find(string n) => inst.GetComponentsInChildren<Transform>(true).FirstOrDefault(x => x.name.StartsWith(n));
                var rest = Find("Projectile_Rest");
                var pulled = Find("Projectile_Pulled");
                Vector3 axisDir = (thick - thin).normalized;
                Vector3 fwd;
                string how;
                if (rest && pulled && (rest.position - pulled.position).sqrMagnitude > 1e-8f)
                {
                    fwd = root.InverseTransformPoint(rest.position) - root.InverseTransformPoint(pulled.position);
                    how = "pull markers";
                }
                else
                {
                    // The fork lies in a plane: its thinnest extent is the way it shoots.
                    Vector3 min = pts[0], max = pts[0];
                    foreach (var p in pts) { min = Vector3.Min(min, p); max = Vector3.Max(max, p); }
                    Vector3 s = max - min; s[axis] = float.MaxValue;
                    int f = s.x <= s.y && s.x <= s.z ? 0 : s.y <= s.z ? 1 : 2;
                    fwd = Vector3.zero; fwd[f] = 1f;
                    how = "thinnest extent (no pull markers)";
                }
                fwd = Vector3.ProjectOnPlane(fwd, axisDir);
                t.slingForward = fwd.sqrMagnitude > 1e-8f ? fwd.normalized : Vector3.forward;
                var shapes = new List<string>();
                foreach (var smr in inst.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                    if (smr.sharedMesh)
                        for (int i = 0; i < smr.sharedMesh.blendShapeCount; i++) shapes.Add($"{smr.name}:{smr.sharedMesh.GetBlendShapeName(i)}");
                Log($"Slingshot: {pts.Count} frame vertices, long axis {"XYZ"[axis]}, {len:F3} units; grip end {thin} (r {rThin:F3}), fork end {thick} (r {rThick:F3}); "
                    + $"front {t.slingForward} from {how}; markers rest {(rest ? "ok" : "missing")}, pulled {(pulled ? "ok" : "missing")}; blend shapes: {(shapes.Count > 0 ? string.Join(", ", shapes) : "none")}");
                return $"slingshot measured (front from {how}, {(shapes.Count > 0 ? "band pull shape found" : "no band blend shape")})";
            }
            finally { Object.DestroyImmediate(inst); }
        }

        /// <summary>A copy of a weapon model placed like <see cref="WeaponTable.Attach"/> does at runtime (edit mode safe).</summary>
        static GameObject Copy(WeaponTable t, WeaponKind k, Transform holder, Vector3 up, Vector3 forward, float length)
        {
            var model = t.Model(k);
            if (model == null) return null;
            var go = (GameObject)PrefabUtility.InstantiatePrefab(model, holder);
            if (PrefabUtility.IsPartOfPrefabInstance(go)) PrefabUtility.UnpackPrefabInstance(go, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
            foreach (var c in go.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(c);
            bool club = k == WeaponKind.Club;
            WeaponTable.Place(go.transform, club ? t.clubGrip : t.slingGrip, club ? t.clubTip : t.slingTop,
                              club ? Vector3.forward : t.slingForward, up, forward, length);
            return go;
        }

        /// <summary>Resources/WorldWeapon.prefab: a club or slingshot on the ground (the model is built at runtime). Rebuilt every run.</summary>
        static string BuildWorldWeapon()
        {
            var root = new GameObject(WorldWeapon.ResourcePath);
            try
            {
                root.AddComponent<NetworkIdentity>();
                var ww = root.AddComponent<WorldWeapon>();
                ww.displayName = "Weapon";
                var box = root.AddComponent<BoxCollider>();
                box.center = new Vector3(0f, 0.06f, 0f);
                box.size = new Vector3(0.8f, 0.14f, 0.25f);
                var it = root.AddComponent<WineryInteractable>();
                it.station = ww; it.part = InteractionPart.WeaponPickup; it.index = 0;
                it.highlightRenderers = new Renderer[0];
                it.colliders = new Collider[] { box };
                ww.interactables = new[] { it };
                var prefab = PrefabUtility.SaveAsPrefabAsset(root, $"Assets/_Project/Resources/{WorldWeapon.ResourcePath}.prefab");
                return prefab ? "ground weapon prefab" : "ground weapon prefab: SAVE FAILED";
            }
            finally { Object.DestroyImmediate(root); }
        }

        // ------------------------------------------------------------------ icons

        /// <summary>Renders the weapon diagonally into a 256×256 transparent PNG for the hand slot. Made once: your own file is kept.</summary>
        static string Icon(WeaponTable t, WeaponKind k, string path)
        {
            string name = k == WeaponKind.Club ? "club" : "slingshot";
            if (AssetDatabase.LoadAssetAtPath<Texture2D>(path) != null) return $"{name} icon kept";
            if (t.Model(k) == null) return $"{name} icon: no model";
            const int size = 256, layer = 31;
            var holder = new GameObject("GuardIconRig") { hideFlags = HideFlags.HideAndDontSave };
            Texture2D black = null, white = null, result = null;
            try
            {
                holder.transform.position = new Vector3(0f, -500f, 0f);
                Vector3 up = k == WeaponKind.Club ? new Vector3(0.75f, 1f, 0f) : new Vector3(0.35f, 1f, 0f);
                Copy(t, k, holder.transform, up, -Vector3.forward, 1f);
                foreach (var tr in holder.GetComponentsInChildren<Transform>(true)) tr.gameObject.layer = layer;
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

                // Rendered on black and on white: the difference gives the alpha.
                black = Render(cam, Color.black, size);
                white = Render(cam, Color.white, size);
                result = new Texture2D(size, size, TextureFormat.RGBA32, false);
                var pb = black.GetPixels(); var pw = white.GetPixels(); var px = new Color[pb.Length];
                for (int i = 0; i < px.Length; i++)
                {
                    float a = Mathf.Clamp01(1f - ((pw[i].r - pb[i].r) + (pw[i].g - pb[i].g) + (pw[i].b - pb[i].b)) / 3f);
                    px[i] = a > 0.004f ? new Color(pb[i].r / a, pb[i].g / a, pb[i].b / a, a) : new Color(0f, 0f, 0f, 0f);
                }
                result.SetPixels(px);
                result.Apply();
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllBytes(path, result.EncodeToPNG());
            }
            finally
            {
                Object.DestroyImmediate(holder);
                if (black) Object.DestroyImmediate(black);
                if (white) Object.DestroyImmediate(white);
                if (result) Object.DestroyImmediate(result);
            }
            AssetDatabase.ImportAsset(path);
            if (AssetImporter.GetAtPath(path) is TextureImporter ti)
            {
                ti.alphaIsTransparency = true;
                ti.mipmapEnabled = false;
                ti.maxTextureSize = 256;
                ti.SaveAndReimport();
            }
            return $"{name} icon rendered";
        }

        static Texture2D Render(Camera cam, Color bg, int size)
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
                if (!root.GetComponent<PlayerWeapon>()) root.AddComponent<PlayerWeapon>();
                var hud = root.GetComponent<WineryHUD>();
                if (hud)
                {
                    var club = AssetDatabase.LoadAssetAtPath<Texture2D>(ClubIconPath);
                    var sling = AssetDatabase.LoadAssetAtPath<Texture2D>(SlingIconPath);
                    if (club && hud.clubIcon != club) hud.clubIcon = club;
                    if (sling && hud.slingshotIcon != sling) hud.slingshotIcon = sling;
                    EditorUtility.SetDirty(hud);
                }
            }
            return "Player prefab: PlayerWeapon, weapon icons";
        }

        // ================================================================== scene

        static Vector2 XZ(Vector3 v) => new Vector2(v.x, v.z);
        static Vector3 X0Z(Vector2 v, float y = 0f) => new Vector3(v.x, y, v.y);

        static float RoadDistance(Vector2 p)
        {
            float best = float.MaxValue;
            foreach (var (pts, width) in VillageSceneBuilder.RoadLines)
                for (int i = 0; i + 1 < pts.Length; i++)
                {
                    Vector2 a = pts[i], b = pts[i + 1], ab = b - a;
                    float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / Mathf.Max(1e-4f, ab.sqrMagnitude));
                    best = Mathf.Min(best, Vector2.Distance(p, a + ab * t) - width * 0.5f - 0.6f);
                }
            return best;
        }

        public static string SetupScene(WeaponTable table)
        {
            var scene = EditorSceneManager.GetActiveScene();
            var village = scene.GetRootGameObjects().FirstOrDefault(g => g.name == "Village");
            if (village == null) return "Village root not found — open Village.unity first.";
            var old = village.transform.Find(RootName);
            if (old) Object.DestroyImmediate(old.gameObject);
            Physics.SyncTransforms();

            var all = scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<Transform>(true)).ToList();
            var terrain = Terrain.activeTerrain ? Terrain.activeTerrain : Object.FindFirstObjectByType<Terrain>();
            if (terrain == null) return "Terrain not found.";

            // The village vineyard (the rows, not a planted single vine): the one with the most vines.
            var vineyard = Object.FindObjectsByType<VineyardController>(FindObjectsInactive.Include, FindObjectsSortMode.None)
                                 .Where(v => v.vines != null && v.vines.Length > 0).OrderByDescending(v => v.vines.Length).FirstOrDefault();
            if (vineyard == null) return "No vineyard in the scene — run Tools > Vineyard > Setup Winery Gameplay first.";
            var vinePts = vineyard.vines.Where(v => v).Select(v => XZ(v.transform.position)).ToList();
            Vector2 vMin = vinePts[0], vMax = vinePts[0];
            foreach (var p in vinePts) { vMin = Vector2.Min(vMin, p); vMax = Vector2.Max(vMax, p); }
            Vector2 vCentre = (vMin + vMax) * 0.5f;
            var bottle = Object.FindFirstObjectByType<GiantWineBottleController>();
            Vector2 towards = bottle ? XZ(bottle.transform.position) : Vector2.zero;
            Log($"Vineyard '{vineyard.name}': {vinePts.Count} vines, from ({vMin.x:F1}, {vMin.y:F1}) to ({vMax.x:F1}, {vMax.y:F1}); the rack goes on the side towards ({towards.x:F1}, {towards.y:F1})");

            // ---------------- the spot
            Vector2 half = new Vector2(0.9f, 0.45f);
            Vector2 bestP = default, bestFace = Vector2.up;
            float bestGround = 0f, bestScore = float.MaxValue;
            var marker = all.FirstOrDefault(t => t && t.name == MarkerName);
            if (marker)
            {
                bestP = XZ(marker.position);
                bestFace = Quaternion.Angle(marker.rotation, Quaternion.identity) > 1f ? XZ(marker.forward).normalized : (towards - bestP).normalized;
                bestGround = terrain.SampleHeight(marker.position) + terrain.transform.position.y;
                bestScore = 0f;
                Log($"Rack at the {MarkerName} marker ({bestP.x:F1}, {bestP.y:F1})");
            }
            else
            {
                int nRoad = 0, nBlocked = 0, nSlope = 0, nOk = 0;
                for (float off = 2.2f; off <= 6.2f && bestScore == float.MaxValue; off += 1f)
                {
                    // Around the vineyard's rectangle, off metres out.
                    Vector2 lo = vMin - Vector2.one * off, hi = vMax + Vector2.one * off;
                    var ring = new List<(Vector2 p, Vector2 outward)>();
                    for (float x = lo.x; x <= hi.x; x += 0.75f) { ring.Add((new Vector2(x, lo.y), Vector2.down)); ring.Add((new Vector2(x, hi.y), Vector2.up)); }
                    for (float z = lo.y; z <= hi.y; z += 0.75f) { ring.Add((new Vector2(lo.x, z), Vector2.left)); ring.Add((new Vector2(hi.x, z), Vector2.right)); }
                    foreach (var (p, outward) in ring)
                    {
                        if (RoadDistance(p) < 1.2f) { nRoad++; continue; }
                        var rot = Quaternion.LookRotation(X0Z(outward), Vector3.up);
                        if (!Free(p, half, rot, terrain, out float ground, out float range)) { nBlocked++; continue; }
                        if (range > 0.35f) { nSlope++; continue; }
                        nOk++;
                        float score = Vector2.Distance(p, towards) + range * 10f + off * 0.5f;
                        if (score < bestScore) { bestScore = score; bestP = p; bestFace = outward; bestGround = ground; }
                    }
                }
                Log($"Spot search: {nOk} ok, rejected {nRoad} (road), {nBlocked} (something in the way), {nSlope} (slope)");
            }
            if (bestScore == float.MaxValue)
                return $"rack: NO FREE SPOT next to the vineyard — put an empty GameObject named {MarkerName} where it should go and run again";

            var root = new GameObject(RootName).transform;
            root.SetParent(village.transform, false);
            string rackMsg = BuildRack(root, table, X0Z(bestP, bestGround), Quaternion.LookRotation(X0Z(bestFace), Vector3.up));
            Log($"Rack at ({bestP.x:F1}, {bestGround:F2}, {bestP.y:F1}), front facing {bestFace}, {Vector2.Distance(bestP, vCentre):F1} m from the vineyard centre");

            var onValidate = typeof(NetworkIdentity).GetMethod("OnValidate", BindingFlags.Instance | BindingFlags.NonPublic);
            foreach (var id in root.GetComponentsInChildren<NetworkIdentity>(true)) onValidate?.Invoke(id, null);
            EditorSceneManager.MarkSceneDirty(scene);
            return $"Scene: {rackMsg} at ({bestP.x:F1}, {bestP.y:F1}) by the vineyard";
        }

        /// <summary>Flat enough and nothing solid (other than the terrain) in the box.</summary>
        static bool Free(Vector2 p, Vector2 half, Quaternion rot, Terrain terrain, out float ground, out float range)
        {
            float lo = float.MaxValue, hi = float.MinValue;
            for (int i = -1; i <= 1; i++)
                for (int j = -1; j <= 1; j++)
                {
                    Vector3 c = X0Z(p) + rot * new Vector3(i * half.x, 0f, j * half.y);
                    float h = terrain.SampleHeight(c) + terrain.transform.position.y;
                    lo = Mathf.Min(lo, h); hi = Mathf.Max(hi, h);
                }
            ground = lo; range = hi - lo;
            var cols = Physics.OverlapBox(X0Z(p, lo + 1.1f), new Vector3(half.x + 0.3f, 1f, half.y + 0.3f), rot, ~0, QueryTriggerInteraction.Ignore);
            foreach (var c in cols)
                if (!(c is TerrainCollider)) return false;
            return true;
        }

        static Material GenMat(string name, Color c, float smooth)
        {
            if (!AssetDatabase.IsValidFolder(GenDir)) AssetDatabase.CreateFolder("Assets/_Project/Generated", "Guard");
            string path = $"{GenDir}/{name}.mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null) { m = new Material(Shader.Find("Universal Render Pipeline/Lit")); AssetDatabase.CreateAsset(m, path); }
            m.SetColor("_BaseColor", c);
            m.SetFloat("_Smoothness", smooth);
            EditorUtility.SetDirty(m);
            return m;
        }

        static GameObject Plank(Transform parent, string name, Material mat, Vector3 localPos, Vector3 size, Vector3 euler, bool solid)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localRotation = Quaternion.Euler(euler);
            go.transform.localScale = size;
            go.GetComponent<Renderer>().sharedMaterial = mat;
            if (!solid) Object.DestroyImmediate(go.GetComponent<Collider>());
            return go;
        }

        /// <summary>
        /// A small wooden rack: two posts, a crossbar with pegs and a little roof; the club leans on the left, the
        /// slingshot hangs from a peg on the right. Each weapon is a clickable part of the <see cref="WeaponRack"/>.
        /// </summary>
        static string BuildRack(Transform root, WeaponTable table, Vector3 pos, Quaternion rot)
        {
            var st = new GameObject("Station_WeaponRack");
            st.transform.SetParent(root, false);
            st.AddComponent<NetworkIdentity>();
            var rack = st.AddComponent<WeaponRack>();
            rack.displayName = "Guard Rack";
            rack.clubPrice = table.clubPrice;
            rack.slingshotPrice = table.slingshotPrice;

            var frame = new GameObject("WeaponRack").transform;
            frame.SetParent(root, false);
            frame.SetPositionAndRotation(pos, rot);
            var wood = GenMat("Rack_Wood", new Color(0.45f, 0.30f, 0.18f), 0.2f);
            var dark = GenMat("Rack_WoodDark", new Color(0.30f, 0.19f, 0.11f), 0.15f);
            var roofMat = GenMat("Rack_Roof", new Color(0.55f, 0.22f, 0.16f), 0.25f);
            // Posts sunk a little into the ground (uneven terrain).
            Plank(frame, "Post_L", dark, new Vector3(-0.75f, 0.75f, 0f), new Vector3(0.1f, 1.7f, 0.1f), Vector3.zero, true);
            Plank(frame, "Post_R", dark, new Vector3(0.75f, 0.75f, 0f), new Vector3(0.1f, 1.7f, 0.1f), Vector3.zero, true);
            Plank(frame, "Crossbar", wood, new Vector3(0f, 1.3f, 0f), new Vector3(1.62f, 0.08f, 0.08f), Vector3.zero, false);
            Plank(frame, "Backboard", wood, new Vector3(0f, 0.9f, -0.06f), new Vector3(1.4f, 0.65f, 0.03f), Vector3.zero, false);
            Plank(frame, "Shelf", wood, new Vector3(0f, 0.22f, 0.08f), new Vector3(1.4f, 0.04f, 0.26f), Vector3.zero, false);
            Plank(frame, "Roof_F", roofMat, new Vector3(0f, 1.7f, 0.17f), new Vector3(1.85f, 0.04f, 0.42f), new Vector3(28f, 0f, 0f), false);
            Plank(frame, "Roof_B", roofMat, new Vector3(0f, 1.7f, -0.17f), new Vector3(1.85f, 0.04f, 0.42f), new Vector3(-28f, 0f, 0f), false);
            Plank(frame, "Peg_Sling", dark, new Vector3(0.38f, 1.3f, 0.07f), new Vector3(0.025f, 0.025f, 0.14f), Vector3.zero, false);

            var parts = new List<WineryInteractable>();
            WineryInteractable Part(WeaponKind k, Vector3 grip, Vector3 up, Vector3 front, float length)
            {
                var holder = new GameObject(k == WeaponKind.Club ? "Club_ForSale" : "Slingshot_ForSale").transform;
                holder.SetParent(frame, false);
                holder.localPosition = grip;
                var model = Copy(table, k, holder, up, front, length);
                if (model == null)
                {
                    Plank(holder, "Placeholder", wood, up.normalized * length * 0.5f, new Vector3(0.06f, length, 0.06f), Quaternion.FromToRotation(Vector3.up, up).eulerAngles, false);
                    Log($"{k}: model missing, a plank stands in");
                }
                Physics.SyncTransforms();
                var b = WinerySetup.WorldBounds(holder);
                var zone = new GameObject("Click").transform;
                zone.SetParent(holder, false);
                zone.rotation = frame.rotation;
                zone.position = b.center;
                var box = zone.gameObject.AddComponent<BoxCollider>();
                box.isTrigger = true;
                Vector3 local = Quaternion.Inverse(frame.rotation) * b.size;
                box.size = new Vector3(Mathf.Abs(local.x) + 0.1f, Mathf.Abs(local.y) + 0.1f, Mathf.Max(Mathf.Abs(local.z), 0.2f) + 0.15f);
                var it = zone.gameObject.AddComponent<WineryInteractable>();
                it.station = rack; it.part = InteractionPart.WeaponRack; it.index = k == WeaponKind.Club ? 0 : 1;
                it.highlightRenderers = holder.GetComponentsInChildren<Renderer>(true);
                it.colliders = new Collider[] { box };
                parts.Add(it);
                return it;
            }
            // The club stands on the shelf, head up, leaning back against the crossbar; the slingshot hangs from its peg.
            Part(WeaponKind.Club, new Vector3(-0.36f, 0.25f, 0.1f), new Vector3(0.12f, 1f, -0.12f), Vector3.forward, table.clubLength);
            Part(WeaponKind.Slingshot, new Vector3(0.38f, 1.02f, 0.11f), Vector3.up, Vector3.forward, table.slingLength * 1.3f);
            rack.interactables = parts.ToArray();

            // Villagers walk round it; it isn't ground for the NavMesh.
            var obstacle = frame.gameObject.AddComponent<NavMeshObstacle>();
            obstacle.shape = NavMeshObstacleShape.Box;
            obstacle.center = new Vector3(0f, 0.8f, 0f);
            obstacle.size = new Vector3(1.7f, 1.6f, 0.5f);
            obstacle.carving = true;
            frame.gameObject.AddComponent<Unity.AI.Navigation.NavMeshModifier>().ignoreFromBuild = true;
            return $"guard rack (club {rack.clubPrice}, slingshot {rack.slingshotPrice})";
        }

        // ------------------------------------------------------------------ screenshots for review

        static string Screenshots(WeaponTable table)
        {
            var scene = EditorSceneManager.GetActiveScene();
            var village = scene.GetRootGameObjects().FirstOrDefault(g => g.name == "Village");
            var root = village ? village.transform.Find(RootName) : null;
            var frame = root ? root.Find("WeaponRack") : null;
            Directory.CreateDirectory(ShotDir);
            var shots = new List<string>();
            if (frame)
            {
                Vector3 c = frame.position + Vector3.up * 0.9f, f = frame.forward, r = frame.right;
                Shot("1_rack_front", c + f * 3.2f + Vector3.up * 0.4f, c, 55f, shots);
                Shot("2_rack_close", c + f * 1.5f + r * 0.4f + Vector3.up * 0.2f, c, 60f, shots);
                Shot("3_rack_and_vineyard", c + f * 9f + r * 5f + Vector3.up * 5f, c - f * 4f, 55f, shots);
                Shot("4_map", c + Vector3.up * 50f + f * 0.01f, c, 0f, shots, ortho: 22f);
            }
            // First person, as the player sees each weapon in hand, and both lying on the ground.
            var rig = new GameObject("GuardPreviewRig") { hideFlags = HideFlags.HideAndDontSave };
            try
            {
                rig.transform.position = new Vector3(0f, -400f, 0f);
                var floor = GameObject.CreatePrimitive(PrimitiveType.Plane);
                floor.transform.SetParent(rig.transform, false);
                floor.transform.localScale = Vector3.one * 2f;
                floor.GetComponent<Renderer>().sharedMaterial = GenMat("Preview_Ground", new Color(0.42f, 0.5f, 0.3f), 0.1f);
                var lightGo = new GameObject("PreviewLight");
                lightGo.transform.SetParent(rig.transform, false);
                lightGo.transform.rotation = Quaternion.Euler(40f, -30f, 0f);
                var light = lightGo.AddComponent<Light>();
                light.type = LightType.Directional; light.intensity = 1.2f;

                var eye = new GameObject("Eye").transform;
                eye.SetParent(rig.transform, false);
                eye.localPosition = new Vector3(0f, 1.6f, 0f);
                foreach (var k in new[] { WeaponKind.Club, WeaponKind.Slingshot })
                {
                    var pivot = new GameObject("Pivot").transform;
                    pivot.SetParent(eye, false);
                    PlayerWeapon.ViewRestPose(k, out var p, out var q);
                    pivot.localPosition = p; pivot.localRotation = q;
                    Copy(table, k, pivot, Vector3.up, Vector3.forward, k == WeaponKind.Club ? table.clubLength : table.slingLength);
                    Shot(k == WeaponKind.Club ? "5_view_club" : "6_view_slingshot", eye.position, eye.position + Vector3.forward, 70f, shots);
                    Object.DestroyImmediate(pivot.gameObject);
                }
                // On the ground: club along x, slingshot front up (as WorldWeapon lays them).
                var g1 = new GameObject("GroundClub").transform; g1.SetParent(rig.transform, false); g1.localPosition = new Vector3(-0.5f, 0.05f, 1.6f);
                Copy(table, WeaponKind.Club, g1, Vector3.right, Vector3.up, table.clubLength);
                var g2 = new GameObject("GroundSling").transform; g2.SetParent(rig.transform, false); g2.localPosition = new Vector3(0.45f, 0.05f, 1.5f);
                Copy(table, WeaponKind.Slingshot, g2, Vector3.right, Vector3.up, table.slingLength * 1.3f);
                Shot("7_on_the_ground", eye.position + new Vector3(0f, 0.2f, 0f), rig.transform.position + new Vector3(0f, 0f, 1.5f), 50f, shots);
            }
            finally { Object.DestroyImmediate(rig); }
            return $"screenshots: {shots.Count} in {ShotDir}";
        }

        static void Shot(string name, Vector3 from, Vector3 at, float fov, List<string> list, float ortho = 0f)
        {
            var go = new GameObject("GuardShotCam") { hideFlags = HideFlags.HideAndDontSave };
            var cam = go.AddComponent<Camera>();
            var rt = new RenderTexture(1280, 720, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            try
            {
                cam.transform.position = from;
                cam.transform.rotation = ortho > 0f ? Quaternion.Euler(90f, 0f, 0f) : Quaternion.LookRotation(at - from, Vector3.up);
                cam.orthographic = ortho > 0f;
                if (ortho > 0f) cam.orthographicSize = ortho; else cam.fieldOfView = fov;
                cam.nearClipPlane = 0.02f; cam.farClipPlane = 600f;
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
}
