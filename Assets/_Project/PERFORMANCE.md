# Performance

Tooling: `Assets/_Project/Editor/VillagePerformance.cs` (menu **Tools > Vineyard > Performance**).

1. **Capture Baseline (Play Mode)**: static scene stats plus runtime counters (FPS, frame ms, batches,
   SetPass calls, triangles, shadow casters, main-thread / GPU time, memory) from 4 fixed views.
   Output: `Logs/Performance/Baseline.txt`.
2. **Apply Optimizations**: backs up the scene (`Scenes/Backups/Village_BeforePerfOpt_*`) and the settings
   files (`Logs/Performance/Backup_*`), then applies the changes below. Idempotent.
3. **Capture After Optimization (Play Mode)**: writes `After.txt` and `Comparison.txt`.

Use the same machine, Game view size and quality tier for both captures, and keep the Scene view hidden.

## What gets changed

| Area | Change |
|---|---|
| Import (.meta only) | Mesh LOD generation on Grapevine, GrapeBunch, GiantWineTank, SmallGrapePress, SmallFermentationStation |
| URP PC asset | 4 → 2 shadow cascades (first split 10 m), soft shadows High → Medium, opaque texture off |
| PC renderer | SSAO half resolution, depth source (no depth-normals pre-pass) |
| Quality / Player | PC tier V-Sync on, Metal API validation off, frame timing stats on |
| Scene | grape bunch shadows off; tiny/flat decoration shadows off; cull-only LODGroups on small props (≤1.3 m); Crate/Flower Pot MeshCollider → BoxCollider; colliders outside the walkable bounds disabled; terrain detail distance 75 → 60 m, pixel error 3 → 4 |
| Scripts | `GrapevineController` skips transform writes for settled bunches/foliage; `WineryHUD` caches its camera |

The Village builder re-applies the scene changes after every rebuild.

## Still needs Blender

- **SmallGrapePress.fbx**: 34.8k tris for a 1.2 m prop (8 parts, up to 5 materials each). Target 3–5k.
- **GiantWineTank.fbx**: 31.3k tris, 30 renderers, 12 materials. Merge the non-interactive details (bolts,
  emblem, bands, flanges) into the support mesh; keep funnel / pipe / tap / glass / liquid / cork separate.
- **Material atlasing**: every custom model uses several flat-colour URP/Lit materials (vine 6, bunch 3, press 5,
  fermenter 4+, tank 12). One palette texture per model would cut the vineyard from about 420 sub-mesh draws (20 vines × 6 + 100 bunches × 3) to about 120.
- Hand-made LODs for the vine leaves, if the automatic Mesh LOD silhouettes are not good enough at mid range.
- **Villager.fbx (NPCs)**: each villager draws about 20 separate parts, so 12 villagers cost about 240 draws.
  Join the parts per moving group in Blender (head + hat/hair/face, torso + apron/bag/basket, each arm, each leg)
  to get about 5 draws per villager (~30 min). Keep the group pivots (shoulders, hips, neck) because `Villager.cs`
  swings them procedurally, and keep the optional accessories as separate objects if seed-based variation still
  needs to toggle them. Then update the `Groups` map in `VillagerSetup.cs`.

## Villager model pipeline (Blender → Unity)

Source: `Art/Villager.blend`, exported to `Assets/Villager.fbx`; prefab built by **Tools > Vineyard > Setup Villagers**
(`Editor/VillagerSetup.cs`, also run by **Setup Build System**).

- **Export the FBX flat: no parenting.** The first export with a parent hierarchy came into Unity with the head,
  hats and boots detached from the body and lying on the ground (parent-inverse matrices + axis conversion).
  Each part is exported at its own pivot instead.
- `VillagerSetup.cs` rebuilds the hierarchy in Unity (`Groups`: which parts follow the head, each arm, each leg) and
  turns the model to face +Z if the nose is behind the head.
- Regression check: `WineryLoopTest` → "Head parts and boots sit where they belong" fails if any head-group part sits
  below 1.1 m or a boot sits above 0.4 m. Run it after every re-export.

## Day / night lighting

Built by **Tools > Vineyard > Setup Day-Night** (`Editor/DayNightSetup.cs`, also run by the Village builder).

- 63 realtime point / spot lights (47 lanterns, 13 festoon bulbs, 3 bottle uplights), all shadowless. They are
  disabled during the day and only switch on at dusk. The PC renderer uses Forward+, so the count is fine there.
  The Mobile renderer is plain Forward with 4 additional lights per object: lanterns may pop in and out on mobile.
- The sun light doubles as the moon at night (one shadowed directional light at all times).
- Runtime material copies: 6 lantern-glass groups, 3 house-window groups, 1 festoon bulb material. Assets are never modified.
- Fireflies: 3 particle systems, at most 170 particles, emitting only at night.
