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
using Vineyard.Bar;
using Vineyard.NPC;
using Vineyard.Winery;

namespace Vineyard.EditorTools
{
    /// <summary>
    /// Tools > Vineyard > Setup Bar. Idempotent: everything it makes lives under Village/Bar and is rebuilt on every run.
    ///
    ///  * The building: the Level1Bar you placed in the scene is used where it stands (it only gets colliders). Without
    ///    one, Assets/Level1Bar.fbx is placed at an empty GameObject named "BarSpot" (its forward = the door side), or
    ///    else on a free spot near the giant bottle with the door towards it.
    ///  * Inside: bar stools along the counter (Assets/BarStool.fbx) and tables (Assets/BarTable.fbx) with two stools
    ///    each where the floor has room; the bartender (a villager) behind the counter; the <see cref="BarController"/>
    ///    with a seat per stool, the door points and two clickable parts (the counter and the bartender) that take wine.
    ///  * NavMesh rebaked (the walls now block it), Logs/BarSetup: a report and screenshots.
    /// </summary>
    public static class BarSetup
    {
        const string BarFbx = "Assets/Level1Bar.fbx";
        const string StoolFbx = "Assets/BarStool.fbx";
        const string TableFbx = "Assets/BarTable.fbx";
        const string RootName = "Bar";
        const string MarkerName = "BarSpot";
        const string ShotDir = "Logs/BarSetup";
        const int MaxTables = 4;

        static readonly StringBuilder report = new StringBuilder();
        static void Log(string s) => report.AppendLine(s);

        [MenuItem("Tools/Vineyard/Setup Bar")]
        public static void Menu()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                EditorUtility.DisplayDialog("Bar", "Exit Play Mode first.", "OK");
                return;
            }
            Debug.Log("[Bar] " + SetupAll());
        }

        public static string SetupAll()
        {
            report.Clear();
            string s = SetupScene(out var building);
            EditorSceneManager.SaveOpenScenes();
            string shots = Screenshots(building);
            Directory.CreateDirectory(ShotDir);
            File.WriteAllText(Path.Combine(ShotDir, "report.txt"), $"{s}\n{shots}\n\n{report}");
            return $"{s} | {shots}";
        }

        /// <summary>True for everything this tool owns (Village/Bar), so other setup tools leave it alone.</summary>
        public static bool IsBarObject(Transform t)
        {
            for (var p = t; p != null; p = p.parent)
                if (p.name == RootName && p.parent != null && p.parent.name == "Village") return true;
            return false;
        }

        // ================================================================== helpers

        static Vector2 XZ(Vector3 v) => new Vector2(v.x, v.z);
        static Vector3 X0Z(Vector2 v, float y = 0f) => new Vector3(v.x, y, v.y);

        static Transform Part(Transform root, string name) =>
            root.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == name);

        static IEnumerable<Transform> Parts(Transform root, string prefix) =>
            root.GetComponentsInChildren<Transform>(true).Where(t => t.name.StartsWith(prefix));

        /// <summary>Bounds of the meshes under <paramref name="parts"/> in <paramref name="frame"/>'s space (exact for parts aligned with it).</summary>
        static Bounds FrameBounds(Transform frame, IEnumerable<Transform> parts)
        {
            bool any = false;
            var b = new Bounds();
            foreach (var part in parts)
                foreach (var mf in part.GetComponentsInChildren<MeshFilter>(true))
                {
                    var m = mf.sharedMesh;
                    if (m == null) continue;
                    var mb = m.bounds;
                    for (int i = 0; i < 8; i++)
                    {
                        var c = mb.center + Vector3.Scale(mb.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                        var p = frame.InverseTransformPoint(mf.transform.TransformPoint(c));
                        if (!any) { b = new Bounds(p, Vector3.zero); any = true; }
                        else b.Encapsulate(p);
                    }
                }
            return b;
        }

        static Rect Rect2(Bounds b) => new Rect(b.min.x, b.min.z, b.size.x, b.size.z);
        static Rect Grow(Rect r, float m) => new Rect(r.x - m, r.y - m, r.width + 2 * m, r.height + 2 * m);
        static bool Inside(Rect outer, Rect inner) => inner.xMin >= outer.xMin && inner.xMax <= outer.xMax && inner.yMin >= outer.yMin && inner.yMax <= outer.yMax;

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

        /// <summary>A model instance (unpacked, no colliders), scaled so its height is <paramref name="height"/> when it is far off.</summary>
        static GameObject Prop(GameObject asset, Transform parent, string name, Vector2 heightRange, float height, out float scale)
        {
            var go = (GameObject)PrefabUtility.InstantiatePrefab(asset, parent);
            go.name = name;
            go.transform.localPosition = Vector3.zero;
            go.transform.localRotation = Quaternion.identity;
            scale = 1f;
            var b = WinerySetup.WorldBounds(go.transform);
            if (b.size.y < heightRange.x || b.size.y > heightRange.y)
            {
                scale = height / Mathf.Max(0.01f, b.size.y);
                go.transform.localScale *= scale;
            }
            return go;
        }

        /// <summary>Puts a prop with its footprint centred on <paramref name="p"/>, standing on <paramref name="floorY"/>.</summary>
        static void Stand(GameObject go, Vector3 p, float floorY, Quaternion rot)
        {
            go.transform.rotation = rot;
            Physics.SyncTransforms();
            var b = WinerySetup.WorldBounds(go.transform);
            go.transform.position += new Vector3(p.x - b.center.x, floorY - b.min.y, p.z - b.center.z);
        }

        // ================================================================== scene

        public static string SetupScene(out Transform building)
        {
            building = null;
            var scene = EditorSceneManager.GetActiveScene();
            var village = scene.GetRootGameObjects().FirstOrDefault(g => g.name == "Village");
            if (village == null) return "Village root not found — open Village.unity first.";
            var old = village.transform.Find(RootName);
            if (old) Object.DestroyImmediate(old.gameObject);
            Physics.SyncTransforms();
            var all = scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<Transform>(true)).ToList();
            var terrain = Terrain.activeTerrain ? Terrain.activeTerrain : Object.FindFirstObjectByType<Terrain>();

            var root = new GameObject(RootName).transform;
            root.SetParent(village.transform, false);
            root.gameObject.AddComponent<NavMeshModifier>().ignoreFromBuild = true;   // stools / tables / click zones aren't ground

            // ---------------- the building
            building = all.Where(t => t && t.name.StartsWith("Level1Bar") && (t.parent == null || !t.parent.name.StartsWith("Level1Bar")))
                          .FirstOrDefault();
            string where;
            if (building)
            {
                where = $"your Level1Bar at ({building.position.x:F1}, {building.position.y:F2}, {building.position.z:F1})";
                Log($"Using the Level1Bar in the scene: {AnimationPath(building)}");
            }
            else
            {
                var asset = AssetDatabase.LoadAssetAtPath<GameObject>(BarFbx);
                if (asset == null) { Object.DestroyImmediate(root.gameObject); return $"{BarFbx} missing and no Level1Bar in the scene."; }
                // Under Village, not Village/Bar: it is kept on the next run (and found as yours), and its walls go into the NavMesh.
                var go = (GameObject)PrefabUtility.InstantiatePrefab(asset, village.transform);
                go.name = "Level1Bar";
                building = go.transform;
                var hb = WinerySetup.WorldBounds(building);
                if (hb.size.y < 2.5f || hb.size.y > 8f) { building.localScale *= 4.2f / Mathf.Max(0.01f, hb.size.y); }
                where = PlaceBuilding(building, all, terrain);
                if (where == null) { Object.DestroyImmediate(root.gameObject); return $"bar: NO FREE SPOT near the giant bottle — put the Level1Bar (or an empty GameObject named {MarkerName}) where it should go and run again"; }
            }

            // Solid walls and floor for players and the NavMesh.
            int cols = 0;
            foreach (var mf in building.GetComponentsInChildren<MeshFilter>(true))
            {
                if (!mf.sharedMesh || mf.GetComponent<Collider>()) continue;
                if (mf.name.StartsWith("Bar_Lettering") || mf.name.StartsWith("Bar_Sign")) continue;
                mf.gameObject.AddComponent<MeshCollider>().sharedMesh = mf.sharedMesh;
                cols++;
            }
            Physics.SyncTransforms();

            string inside = Furnish(root, building, terrain);
            var onValidate = typeof(NetworkIdentity).GetMethod("OnValidate", BindingFlags.Instance | BindingFlags.NonPublic);
            foreach (var id in root.GetComponentsInChildren<NetworkIdentity>(true)) onValidate?.Invoke(id, null);
            EditorSceneManager.MarkSceneDirty(scene);
            string nav = RebakeNavMesh();
            return $"Bar: {where} ({cols} colliders added); {inside}; {nav}";
        }

        static string AnimationPath(Transform t)
        {
            var parts = new List<string>();
            for (var p = t; p != null; p = p.parent) parts.Insert(0, p.name);
            return string.Join("/", parts);
        }

        /// <summary>Our own copy of the bar: at the BarSpot marker, else on a free flat spot near the giant bottle.</summary>
        static string PlaceBuilding(Transform building, List<Transform> all, Terrain terrain)
        {
            building.rotation = Quaternion.identity;
            Physics.SyncTransforms();
            var hb = WinerySetup.WorldBounds(building);
            Vector3 centreOff = hb.center - building.position;
            float bottomOff = hb.min.y - building.position.y;
            var door = Part(building, "Door_Frame");
            Vector3 doorRaw = door ? WinerySetup.WorldBounds(door).center - hb.center : Vector3.forward;
            doorRaw.y = 0f;
            Vector3 doorLocal = Mathf.Abs(doorRaw.x) > Mathf.Abs(doorRaw.z) ? new Vector3(Mathf.Sign(doorRaw.x), 0f, 0f) : new Vector3(0f, 0f, Mathf.Sign(doorRaw.z == 0f ? 1f : doorRaw.z));
            Vector2 half = new Vector2(hb.size.x, hb.size.z) * 0.5f;

            var marker = all.FirstOrDefault(t => t && t.name == MarkerName);
            Vector2 p; Vector2 face;
            var bottle = Object.FindFirstObjectByType<GiantWineBottleController>();
            Vector2 towards = bottle ? XZ(bottle.transform.position) : Vector2.zero;
            if (marker)
            {
                p = XZ(marker.position);
                face = Quaternion.Angle(marker.rotation, Quaternion.identity) > 1f ? XZ(marker.forward).normalized : (towards - p).normalized;
                Log($"Bar at the {MarkerName} marker");
            }
            else
            {
                if (terrain == null) return null;
                float best = float.MaxValue; p = default; face = Vector2.up;
                int nRoad = 0, nBlocked = 0, nSlope = 0;
                float radius = Mathf.Max(half.x, half.y);
                for (float r = 10f; r <= 40f; r += 1.5f)
                    for (float a = 0f; a < 360f; a += 10f)
                    {
                        Vector2 c = towards + new Vector2(Mathf.Cos(a * Mathf.Deg2Rad), Mathf.Sin(a * Mathf.Deg2Rad)) * r;
                        if (c.x < -50f || c.x > 50f || c.y < -45f || c.y > 46f) continue;
                        if (RoadDistance(c) < radius * 0.8f) { nRoad++; continue; }
                        Vector2 f = (towards - c).normalized;
                        var rot = Quaternion.Euler(0f, Vector3.SignedAngle(doorLocal, X0Z(f), Vector3.up), 0f);
                        float lo = float.MaxValue, hi = float.MinValue;
                        for (int i = -1; i <= 1; i++)
                            for (int j = -1; j <= 1; j++)
                            {
                                float h = terrain.SampleHeight(X0Z(c) + rot * new Vector3(i * half.x, 0f, j * half.y)) + terrain.transform.position.y;
                                lo = Mathf.Min(lo, h); hi = Mathf.Max(hi, h);
                            }
                        if (hi - lo > 0.8f) { nSlope++; continue; }
                        var hits = Physics.OverlapBox(X0Z(c, lo + 2f), new Vector3(half.x + 0.6f, 1.8f, half.y + 0.6f), rot, ~0, QueryTriggerInteraction.Ignore);
                        if (hits.Any(h => !(h is TerrainCollider) && !h.transform.IsChildOf(building))) { nBlocked++; continue; }
                        float score = r + (hi - lo) * 6f;
                        if (score < best) { best = score; p = c; face = f; }
                    }
                Log($"Spot search: rejected {nRoad} (road), {nBlocked} (something in the way), {nSlope} (slope)");
                if (best == float.MaxValue) return null;
            }
            var yawRot = Quaternion.Euler(0f, Vector3.SignedAngle(doorLocal, X0Z(face), Vector3.up), 0f);
            float ground = terrain ? terrain.SampleHeight(X0Z(p)) + terrain.transform.position.y : 0f;
            building.rotation = yawRot;
            building.position = X0Z(p, ground) - yawRot * new Vector3(centreOff.x, 0f, centreOff.z) + Vector3.up * (-bottomOff - 0.05f);
            return $"placed a Level1Bar at ({p.x:F1}, {p.y:F1}), door towards the giant bottle";
        }

        // ------------------------------------------------------------------ inside

        static string Furnish(Transform root, Transform building, Terrain terrain)
        {
            // A frame on the building, turned with it, metres (no scale): the layout works in its x / z.
            var frameGo = new GameObject("BarFrame");
            frameGo.transform.SetParent(root, false);
            var frame = frameGo.transform;
            frame.SetPositionAndRotation(building.position, Quaternion.Euler(0f, building.eulerAngles.y, 0f));
            Vector3 W(Vector2 local, float y) { var w = frame.TransformPoint(new Vector3(local.x, 0f, local.y)); w.y = y; return w; }

            var floorT = Part(building, "Floor");
            var floorB = floorT ? FrameBounds(frame, new[] { floorT }) : FrameBounds(frame, new[] { building });
            float floorLocalY = floorT ? floorB.max.y : floorB.min.y;
            float floorY = frame.TransformPoint(new Vector3(0f, floorLocalY, 0f)).y;
            // The room: the floor inside the walls.
            var wallParts = Parts(building, "Wall_").Concat(Parts(building, "FrontWall")).ToList();
            Rect room = Grow(Rect2(floorB), -0.4f);
            Log($"Floor {floorB.size.x:F2} x {floorB.size.z:F2} m at y {floorY:F2}; {wallParts.Count} wall parts; room {room.width:F2} x {room.height:F2} m");

            // Door: which side of the room it is on, and the way in.
            var doorParts = Parts(building, "Door_").ToList();
            Vector2 doorC = doorParts.Count > 0 ? (Vector2)Rect2(FrameBounds(frame, doorParts)).center : new Vector2(room.center.x, room.yMin);
            float dL = Mathf.Abs(doorC.x - room.xMin), dR = Mathf.Abs(doorC.x - room.xMax), dB = Mathf.Abs(doorC.y - room.yMin), dF = Mathf.Abs(doorC.y - room.yMax);
            float dm = Mathf.Min(Mathf.Min(dL, dR), Mathf.Min(dB, dF));
            Vector2 inward = dm == dL ? Vector2.right : dm == dR ? Vector2.left : dm == dB ? Vector2.up : Vector2.down;
            // The door centre on the room's edge.
            Vector2 doorEdge = doorC;
            if (inward.x != 0f) doorEdge.x = inward.x > 0 ? room.xMin : room.xMax; else doorEdge.y = inward.y > 0 ? room.yMin : room.yMax;
            Log($"Door at ({doorC.x:F2}, {doorC.y:F2}) in the bar's frame, way in {inward}");

            var station = new GameObject("Station_Bar");
            station.transform.SetParent(root, false);
            station.AddComponent<NetworkIdentity>();
            var bar = station.AddComponent<BarController>();
            bar.displayName = "Meyhane";

            var doorOut = new GameObject("DoorOutside").transform; doorOut.SetParent(root, false);
            Vector3 outside = W(doorEdge - inward * 1.8f, floorY);
            if (terrain) outside.y = terrain.SampleHeight(outside) + terrain.transform.position.y;
            doorOut.position = outside;
            doorOut.rotation = Quaternion.LookRotation(frame.TransformDirection(X0Z(inward)), Vector3.up);
            var doorIn = new GameObject("DoorInside").transform; doorIn.SetParent(root, false);
            doorIn.position = W(doorEdge + inward * 0.9f, floorY);
            doorIn.rotation = doorOut.rotation;
            bar.doorOutside = doorOut; bar.doorInside = doorIn;

            // Things in the way of tables: the counter and the bartender's side, the shelves, the way in.
            var blocked = new List<Rect>();
            {
                Vector2 perp = new Vector2(Mathf.Abs(inward.y), Mathf.Abs(inward.x));
                Vector2 a0 = doorEdge - perp * 0.8f, a1 = doorEdge + perp * 0.8f + inward * 2f;
                blocked.Add(Rect.MinMaxRect(Mathf.Min(a0.x, a1.x), Mathf.Min(a0.y, a1.y), Mathf.Max(a0.x, a1.x), Mathf.Max(a0.y, a1.y)));
            }
            foreach (var n in new[] { "Bar_Shelves", "Bar_BottleDisplay" })
            {
                var t = Part(building, n);
                if (t) blocked.Add(Grow(Rect2(FrameBounds(frame, new[] { t })), 0.25f));
            }

            var stoolAsset = AssetDatabase.LoadAssetAtPath<GameObject>(StoolFbx);
            var tableAsset = AssetDatabase.LoadAssetAtPath<GameObject>(TableFbx);
            var furniture = new GameObject("Furniture").transform;
            furniture.SetParent(root, false);
            var seats = new List<Transform>();
            var tops = new List<float>();

            GameObject Stool(Vector2 at, Vector2 facing, string name)
            {
                GameObject go;
                if (stoolAsset != null) go = Prop(stoolAsset, furniture, name, new Vector2(0.45f, 1.05f), 0.75f, out _);
                else
                {
                    go = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                    go.name = name; go.transform.SetParent(furniture, false);
                    go.transform.localScale = new Vector3(0.36f, 0.37f, 0.36f);
                }
                var rot = Quaternion.LookRotation(frame.TransformDirection(X0Z(facing)), Vector3.up);
                Stand(go, W(at, floorY), floorY, rot);
                foreach (var c in go.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(c);
                var seat = new GameObject($"Seat_{seats.Count + 1}").transform;
                seat.SetParent(root, false);
                seat.SetPositionAndRotation(W(at, floorY), rot);
                seats.Add(seat);
                tops.Add(WinerySetup.WorldBounds(go.transform).max.y);
                return go;
            }

            // ---------------- counter, stools along it, the bartender behind it
            var counterT = Part(building, "Bar_Counter");
            var parts = new List<WineryInteractable>();
            Vector2 behind = Vector2.zero, cCentre = room.center;
            int counterStools = 0;
            Bounds cb = default;
            if (counterT)
            {
                cb = FrameBounds(frame, new[] { counterT });
                Rect cr = Rect2(cb);
                cCentre = cr.center;
                bool alongX = cr.width >= cr.height;
                // Customers on the side with more room (normally the door's side), the bartender on the other.
                Vector2 n1 = alongX ? Vector2.up : Vector2.right;
                float room1 = alongX ? room.yMax - cr.yMax : room.xMax - cr.xMax;
                float room2 = alongX ? cr.yMin - room.yMin : cr.xMin - room.xMin;
                Vector2 front = room1 >= room2 ? n1 : -n1;
                float backGap = room1 >= room2 ? room2 : room1;
                behind = -front;
                float halfDepth = alongX ? cr.height * 0.5f : cr.width * 0.5f;
                float len = alongX ? cr.width : cr.height;
                Vector2 axis = alongX ? Vector2.right : Vector2.up;
                Log($"Counter {cr.width:F2} x {cr.height:F2} m at ({cCentre.x:F2}, {cCentre.y:F2}), customers on the {front} side, {backGap:F2} m behind it");

                int n = Mathf.Clamp(Mathf.FloorToInt((len - 0.2f) / 0.62f), 1, 6);
                for (int i = 0; i < n; i++)
                {
                    float k = n == 1 ? 0f : (i / (float)(n - 1) - 0.5f) * (len - 0.6f);
                    Stool(cCentre + axis * k + front * (halfDepth + 0.38f), -front, $"BarStool_Counter_{i + 1}");
                }
                counterStools = n;
                blocked.Add(Grow(cr, 0.3f));
                // Stools and the space to walk behind them.
                var custRect = new Rect(cr.x, cr.y, cr.width, cr.height);
                if (front.x > 0) custRect.xMax += 1.3f; else if (front.x < 0) custRect.xMin -= 1.3f;
                else if (front.y > 0) custRect.yMax += 1.3f; else custRect.yMin -= 1.3f;
                blocked.Add(Grow(custRect, 0.2f));

                // The bartender: between the counter and the back wall, or at the end of the counter if there is no room.
                Vector2 bt = backGap >= 0.45f ? cCentre + behind * (halfDepth + Mathf.Min(0.45f, backGap * 0.5f + 0.05f))
                                              : cCentre + axis * (len * 0.5f + 0.45f);
                if (backGap < 0.45f) Log("Little room behind the counter: the bartender stands at its end");
                var bk = Grow(new Rect(bt.x - 0.3f, bt.y - 0.3f, 0.6f, 0.6f), 0.2f);
                blocked.Add(bk);
                parts.Add(Bartender(root, bar, W(bt, floorY), Quaternion.LookRotation(frame.TransformDirection(X0Z(front)), Vector3.up)));

                // The counter takes wine: a click box around it (the counter's own collider is inside it).
                var zone = new GameObject("CounterZone");
                zone.transform.SetParent(root, false);
                zone.transform.SetPositionAndRotation(frame.TransformPoint(cb.center), frame.rotation);
                var box = zone.AddComponent<BoxCollider>();
                box.isTrigger = true;
                box.size = cb.size + new Vector3(0.1f, 0.12f, 0.1f);
                var it = zone.AddComponent<WineryInteractable>();
                it.station = bar; it.part = InteractionPart.BarStock; it.index = 0;
                it.highlightRenderers = counterT.GetComponentsInChildren<Renderer>(true);
                it.colliders = new Collider[] { box };
                parts.Add(it);
            }
            else
            {
                Log("No Bar_Counter in the model: the bartender stands at the back wall, no counter stools");
                Vector2 bt = room.center - inward * (Mathf.Abs(inward.x) > 0 ? room.width : room.height) * 0.35f;
                parts.Add(Bartender(root, bar, W(bt, floorY), Quaternion.LookRotation(frame.TransformDirection(X0Z(inward)), Vector3.up)));
            }

            // ---------------- tables with a stool on each side
            int tables = 0;
            if (tableAsset != null)
            {
                var probe = Prop(tableAsset, furniture, "probe", new Vector2(0.6f, 1.25f), 1.0f, out float tScale);
                probe.transform.rotation = frame.rotation;
                Physics.SyncTransforms();
                var pb = FrameBounds(frame, new[] { probe.transform });
                Vector2 tHalf = new Vector2(pb.size.x, pb.size.z) * 0.5f;
                Object.DestroyImmediate(probe);
                Log($"Bar table {tHalf.x * 2f:F2} x {tHalf.y * 2f:F2} m (scale {tScale:F2})");
                // Table plus a stool on its left and right, and room to walk round.
                Vector2 groupHalf = new Vector2(tHalf.x + 0.55f, Mathf.Max(tHalf.y, 0.25f)) + Vector2.one * 0.3f;
                var free = new List<Vector2>();
                for (float x = room.xMin + groupHalf.x; x <= room.xMax - groupHalf.x; x += 0.2f)
                    for (float z = room.yMin + groupHalf.y; z <= room.yMax - groupHalf.y; z += 0.2f)
                        free.Add(new Vector2(x, z));
                // Far from the counter first: the tables fill the room's other end.
                foreach (var c in free.OrderByDescending(c => Vector2.Distance(c, cCentre)))
                {
                    if (tables >= MaxTables) break;
                    var r = new Rect(c - groupHalf, groupHalf * 2f);
                    if (!Inside(room, r) || blocked.Any(b => b.Overlaps(r))) continue;
                    var table = Prop(tableAsset, furniture, $"BarTable_{tables + 1}", new Vector2(0.6f, 1.25f), 1.0f, out _);
                    Stand(table, W(c, floorY), floorY, frame.rotation);
                    foreach (var col in table.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(col);
                    var tb = WinerySetup.WorldBounds(table.transform);
                    var solid = table.AddComponent<BoxCollider>();   // players walk round it
                    solid.center = table.transform.InverseTransformPoint(tb.center);
                    var ls = table.transform.lossyScale;
                    solid.size = new Vector3(tb.size.x / ls.x, tb.size.y / ls.y, tb.size.z / ls.z);
                    Stool(c + Vector2.left * (tHalf.x + 0.32f), Vector2.right, $"BarStool_T{tables + 1}_A");
                    Stool(c + Vector2.right * (tHalf.x + 0.32f), Vector2.left, $"BarStool_T{tables + 1}_B");
                    blocked.Add(r);
                    tables++;
                }
            }
            else Log($"{TableFbx} missing: no tables");

            bar.seats = seats.ToArray();
            bar.seatTops = tops.ToArray();
            bar.interactables = parts.ToArray();
            Object.DestroyImmediate(frameGo);
            return $"inside: {counterStools} stools at the counter, {tables} tables ({tables * 2} stools), {seats.Count} seats, bartender behind the counter";
        }

        /// <summary>The bartender: a villager who stays behind the counter; clicking him gives him the wine.</summary>
        static WineryInteractable Bartender(Transform root, BarController bar, Vector3 pos, Quaternion rot)
        {
            var prefab = Villager.Prefab;
            if (prefab == null) { Log("Villager prefab missing (Resources/Villager): no bartender — run Tools > Vineyard > Setup Villagers"); return null; }
            var vgo = (GameObject)PrefabUtility.InstantiatePrefab(prefab, root);
            vgo.name = "Bartender";
            vgo.transform.SetPositionAndRotation(pos, rot);
            var v = vgo.GetComponent<Villager>();
            v.stationary = true;
            var agent = vgo.GetComponent<UnityEngine.AI.NavMeshAgent>();
            if (agent) agent.enabled = false;
            bar.bartender = v;
            var talk = new GameObject("TalkZone");
            talk.transform.SetParent(vgo.transform, false);
            var cap = talk.AddComponent<CapsuleCollider>();
            cap.isTrigger = true; cap.center = new Vector3(0f, 0.95f, 0f); cap.radius = 0.42f; cap.height = 1.9f;
            var it = talk.AddComponent<WineryInteractable>();
            it.station = bar; it.part = InteractionPart.BarStock; it.index = 0;
            it.highlightRenderers = vgo.GetComponentsInChildren<Renderer>(true);
            it.colliders = new Collider[] { cap };
            Log($"Bartender at ({pos.x:F1}, {pos.y:F2}, {pos.z:F1})");
            return it;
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

        static string Screenshots(Transform building)
        {
            var scene = EditorSceneManager.GetActiveScene();
            var village = scene.GetRootGameObjects().FirstOrDefault(g => g.name == "Village");
            var root = village ? village.transform.Find(RootName) : null;
            if (!root || !building) return "screenshots: skipped (no bar)";
            Directory.CreateDirectory(ShotDir);
            var shots = new List<string>();
            var doorOut = root.Find("DoorOutside");
            var bartender = root.Find("Bartender");
            var hb = WinerySetup.WorldBounds(building);
            Vector3 c = hb.center;
            Vector3 face = doorOut ? (doorOut.position - c) : building.forward;
            face.y = 0f; face.Normalize();
            Vector3 side = Vector3.Cross(Vector3.up, face);
            // The roof hides the inside from above.
            var roof = building.GetComponentsInChildren<Renderer>(true)
                               .Where(r => r.name.Contains("Roof") || r.name.Contains("Gable") || r.name.StartsWith("TopBeam")).ToList();
            try
            {
                Shot("1_outside", c + face * 11f + side * 5f + Vector3.up * 4f, c, 55f, shots);
                if (doorOut) Shot("2_from_the_door", doorOut.position + Vector3.up * 1.65f - face * 0.3f, c + Vector3.up * -0.2f, 75f, shots);
                if (bartender) Shot("3_bartender", bartender.position + bartender.forward * 2.2f + Vector3.up * 1.6f, bartender.position + Vector3.up * 1.1f, 60f, shots);
                foreach (var r in roof) r.enabled = false;
                Shot("4_inside_from_above", c + Vector3.up * 30f + face * 0.01f, c, 0f, shots, ortho: Mathf.Max(hb.extents.x, hb.extents.z) + 0.8f);
                Shot("5_inside_angle", c + face * 3f + side * 3f + Vector3.up * 6f, c - Vector3.up * 1f, 60f, shots);
                foreach (var r in roof) r.enabled = true;
                Shot("6_map", c + Vector3.up * 60f + face * 0.01f, c, 0f, shots, ortho: 28f);
            }
            finally { foreach (var r in roof) if (r) r.enabled = true; }
            return $"screenshots: {shots.Count} in {ShotDir}";
        }

        static void Shot(string name, Vector3 from, Vector3 at, float fov, List<string> list, float ortho = 0f)
        {
            var go = new GameObject("BarShotCam") { hideFlags = HideFlags.HideAndDontSave };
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
