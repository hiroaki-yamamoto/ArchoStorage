---
id: spec
title: Detailed Specification
content: Detailed technical and functional specification for the ArchoStorage RimWorld mod
---

# 1. Overview & Target Environment

`ArchoStorage` is a RimWorld 1.7 mod that adds an Ultratech, Archonexus-core-inspired high-capacity storage building with unlimited practical item capacity, optional refrigeration, toggleable colony wealth contribution, and a dedicated item search and retrieval UI.

## 1.1 Technical Stack (Verified from Workspace)

- **Target Framework**: `.NET 10.0` (`net10.0`)
- **Game Reference**: `Krafs.Rimworld.Ref` `1.7.5028`
- **Patching Library**: `Lib.Harmony` `3.0.0-rc.11` (`ExcludeAssets="runtime"`, provided at runtime by RimWorld Harmony mod)
- **Solution / Projects**: `ArchoStorage.slnx` (`ArchoStorage/ArchoStorage.csproj`, `ArchoStorage.Tests/ArchoStorage.Tests.csproj`)
- **Test Runner & CI**: `Microsoft.Testing.Platform` (`global.json`), `MSTest.TestFramework` / `MSTest.TestAdapter` `4.5.3`, `Microsoft.NET.Test.Sdk` `18.13.0`, GitHub Actions workflow `.github/workflows/test.yml`
- **Compiled Output**: `1.7/Assemblies/ArchoStorage.dll` (Release build)

## 1.2 Mod Directory Layout

`LoadFolders.xml` mounts `/` (shared `Languages`, `Textures`) and `1.7` (`1.7/Assemblies`, `1.7/Defs`) for RimWorld 1.7:

```text
ArchoStorage/ (mod root)
├── About/
│   └── About.xml
├── LoadFolders.xml
├── global.json
├── ArchoStorage.slnx
├── .github/
│   ├── CODEOWNERS
│   └── workflows/
│       └── test.yml
├── 1.7/
│   ├── Assemblies/
│   │   └── ArchoStorage.dll
│   └── Defs/
│       ├── JobDefs/
│       │   └── Jobs_ArchoStorage.xml
│       ├── ResearchProjectDefs/
│       │   └── ResearchProjects_ArchoStorage.xml
│       └── ThingDefs_Buildings/
│           └── Buildings_ArchoStorage.xml
├── Languages/
│   ├── English/
│   │   └── Keyed/
│   │       └── ArchoStorage_Keys.xml
│   └── Japanese/
│       └── Keyed/
│           └── ArchoStorage_Keys.xml
├── Textures/
│   ├── Things/
│   │   └── Building/
│   │       └── ArchoStorage/
│   │           ├── ArchoStorage_Off_east.png
│   │           ├── ArchoStorage_Off_north.png
│   │           ├── ArchoStorage_Off_south.png
│   │           ├── ArchoStorage_Off_west.png
│   │           ├── ArchoStorage_On_east.png
│   │           ├── ArchoStorage_On_north.png
│   │           ├── ArchoStorage_On_south.png
│   │           └── ArchoStorage_On_west.png
│   └── UI/
│       └── Commands/
│           ├── CheckContents.png
│           ├── Refrigeration.png
│           └── WealthCount.png
├── ArchoStorage/
│   ├── ArchoStorage.csproj
│   ├── ArchoStorageMod.cs
│   ├── Components/
│   │   └── CompArchoGlower.cs
│   ├── Core/
│   │   ├── ArchoStorageCellLayout.cs
│   │   ├── ArchoStorageSelectionUtility.cs
│   │   ├── ArchoStorageStackUtility.cs
│   │   ├── Building_ArchoStorage.cs
│   │   ├── Command_ArchoToggle.cs
│   │   ├── ItemGroupKeyFactory.cs
│   │   ├── MapComponent_ArchoStorageRegistry.cs
│   │   └── RimWorldItemAdapter.cs
│   ├── Domain/
│   │   ├── BookAttributeSignatureBuilder.cs
│   │   ├── BuildingStatPolicy.cs
│   │   ├── DynamicStackLimitCoordinator.cs
│   │   ├── ItemGroupKey.cs
│   │   ├── MapAccountingCoordinator.cs
│   │   ├── MultiSelectSwitchEvaluator.cs
│   │   ├── QuantityResolver.cs
│   │   ├── RefrigerationController.cs
│   │   ├── SearchRefreshCoordinator.cs
│   │   ├── StackMergePolicy.cs
│   │   ├── StorageCatalog.cs
│   │   ├── StorageOwnershipPolicy.cs
│   │   ├── StoredThingGizmoPolicy.cs
│   │   └── VirtualReservation.cs
│   ├── Integration/
│   │   ├── ISidearmBridge.cs
│   │   ├── ReflectionSidearmBridge.cs
│   │   └── SidearmDelegateCompiler.cs
│   ├── Jobs/
│   │   └── JobDriver_EquipFromStorage.cs
│   ├── Patches/
│   │   ├── BuildingStatsPatches.cs
│   │   ├── StackLimitPatches.cs
│   │   ├── StorageHaulAndSearchPatches.cs
│   │   ├── TradeAndCaravanPatches.cs
│   │   ├── VisualAndInteractionPatches.cs
│   │   └── WealthAndResourcePatches.cs
│   └── UI/
│       └── Dialog_ArchoStorageSearch.cs
└── ArchoStorage.Tests/
    ├── ArchoStorage.Tests.csproj
    ├── BookAttributeSignatureBuilderTests.cs
    ├── BuildingStatPolicyTests.cs
    ├── DynamicStackLimitCoordinatorTests.cs
    ├── ItemGroupKeyTests.cs
    ├── MapAccountingCoordinatorTests.cs
    ├── MultiSelectSwitchTests.cs
    ├── QuantityResolverTests.cs
    ├── RefrigerationControllerTests.cs
    ├── SearchRefreshCoordinatorTests.cs
    ├── SidearmDelegateCompilerTests.cs
    ├── StackMergePolicyTests.cs
    ├── StorageCatalogTests.cs
    ├── StorageOwnershipPolicyTests.cs
    ├── StoredThingGizmoPolicyTests.cs
    └── TestFileLocator.cs
```

---

# 2. Resource & Asset Specifications

## 2.1 Building Visual Textures

- **Art Direction**: Match RimWorld's vanilla art style; modeled after the **Archonexus core** (faceted metallic-white/gold/dark-slate casing with recessed energy conduits).
- **Footprint & Orientation**: `2x2` tiles (`drawSize = (2, 2)`).
- **Rotatable Graphics**: Uses `Graphic_Multi` (`ShaderDatabase.Cutout`) with four directional variants (`_north`, `_east`, `_south`, `_west`) so rotation is visually distinct and accurate.
- **No Stored Item Rendering**: Because capacity is unlimited and stored items are hidden visually, the texture is self-contained with no item slots or shelf overlays.
- **Refrigeration Visual State**:
  - **OFF State (`ArchoStorage_Off_*`)**: Dormant/unlit conduits. Displayed when the Refrigeration Switch is OFF, the building is unpowered/disconnected, or refrigeration is suspended due to insufficient grid power.
  - **ON State (`ArchoStorage_On_*`)**: Active glowing cyan/archo-frost conduits, paired with `CompArchoGlower` (`glowRadius = 4`, `glowColor = (70, 225, 240, 0)`) emitting cyan light only when `Spawned && IsRefrigerating`. Displayed only when the Refrigeration Switch is ON and grid power sustains the refrigeration load.

## 2.2 Command Palette Textures

| Command Button | Texture Path | Visual Concept |
|---|---|---|
| Check Contents | `UI/Commands/CheckContents` | Magnifying glass over an Archotech cube/container |
| Wealth Count Switch | `UI/Commands/WealthCount` | Silver coin / wealth icon combined with storage core |
| Refrigeration Switch | `UI/Commands/Refrigeration` | Snowflake / frost icon in vanilla command style |
| Forbid Switch | Vanilla `TexCommand.ForbidOn` (with `Command_Toggle` ON/OFF indicator) | Standard RimWorld forbid hand/cross icon with toggle indicator |

## 2.3 Definition Files

1. **Research Definition (`ResearchProjects_ArchoStorage.xml`)**: Defines `ArchoStorage_Research` unlocking the building.
2. **Building Definition (`Buildings_ArchoStorage.xml`)**: Defines `ArchoStorage_Core` (`ArchoStorage.Core.Building_ArchoStorage`), `useHitPoints = false` (no HP attribute), `drawDamagedOverlay = false`, `tickerType = Normal`, `maxItemsInCell = 100000`, `preventDeteriorationOnTop = true`, `ignoreStoredThingsBeauty = true`, `blueprintClass = Blueprint_Storage`, `storageGroupTag = ArchoStorage`, `fixedStorageSettings` (allowing `Root` with `disallowNotEverStorable = true`, disallowing `Plants` and `ArchoStorage_Core` while allowing `Buildings` for minified buildings), `defaultStorageSettings` (`Preferred` priority), `inspectorTabs` (`ITab_Storage`), stats (excluding `MaxHitPoints`), build cost (`Plasteel 100`, `Gold 20`, `ComponentSpacer 4`), `<minifiedDef>MinifiedThing</minifiedDef>`, `<thingCategories><li>BuildingsMisc</li></thingCategories>`, `CompPowerTrader` (`basePowerConsumption = 0`), `ArchoStorage.CompProperties_ArchoGlower`, and `GraphicData` (without `damageData`).
3. **Job Definitions (`Jobs_ArchoStorage.xml`)**: Defines `ArchoStorage_EquipFromStorage` (`ArchoStorage.JobDriver_EquipFromStorage`) and `ArchoStorage_EquipSidearmFromStorage` (`ArchoStorage.JobDriver_EquipSidearmFromStorage`).

---

# 3. Functional & Non-Functional Specifications

## 3.1 Research

- **DefName**: `ArchoStorage_Research`
- **Label**: `archotech matter containment`
- **Tech Level**: `Ultra` (Ultratech)
- **Research Cost (`baseCost`)**: `5520`
- **Prerequisites**: `ComplexFurniture` (Complex furniture)
- **Research Tree Coordinates**: `researchViewX = 2.00`, `researchViewY = 4.20`
- **Description**: Explains non-Euclidean archotech containment fields capable of compressing arbitrary quantities of matter into an extradimensional pocket without spatial degradation, paired with optional cryo-stasis.

## 3.2 Building Behavior & Placement

- **DefName**: `ArchoStorage_Core`
- **ThingClass**: `ArchoStorage.Core.Building_ArchoStorage` (inherits `Building_Storage`, implements `IThingHolder`, `IThingHolderTickable`, `IThingHolderEvents<Thing>` with `ShouldTickContents => false`)
- **Size & Placement**: `2x2` (`<size>(2,2)</size>`), `<rotatable>true</rotatable>`, `<defaultPlacingRot>South</defaultPlacingRot>`, `<surfaceType>Item</surfaceType>`, `<canOverlapZones>false</canOverlapZones>`, `<terrainAffordanceNeeded>Light</terrainAffordanceNeeded>`, `<designationCategory>Furniture</designationCategory>`, `<uiOrder>2060</uiOrder>`.
- **Stats & Cost**: `WorkToBuild = 4000`, `Mass = 25`, `Flammability = 0`, `Beauty = 4`; build cost `100` Plasteel, `20` Gold, `4` Spacer Components.
- **No Hit Points (HP Attribute Absent)**:
  - The building object has no Hit Points attribute concept itself (`<useHitPoints>false</useHitPoints>`, `<drawDamagedOverlay>false</drawDamagedOverlay>`, `<repairable>false</repairable>`, no `<MaxHitPoints>` in `<statBases>`, and no `<damageData>` in `<graphicData>`).
  - It displays no health bar, cannot take damage from combat/fire/explosions/deterioration, cannot be targeted for repair or tantrum smashing, and does not serialize HP in `ExposeData()`.
  - `BuildingStatsPatches` (`StatWorker.ShouldShowFor` postfix) delegates to `BuildingStatPolicy.ShouldShowStat` to hide `StatDefOf.MaxHitPoints` when inspecting `ArchoStorage_Core` in InfoCards.
- **Wall-Mounted Item Non-Obstruction**:
  - Must **not** obstruct Pawns from installing, uninstalling, or repairing wall-mounted items (e.g., wall lamps, switches, vents, coolers) on adjacent walls.
  - Configured with `<passability>PassThroughOnly</passability>`, `<pathCost>40</pathCost>`, `<fillPercent>0.5</fillPercent>`, `<castEdgeShadows>false</castEdgeShadows>`, `<staticSunShadowHeight>0</staticSunShadowHeight>`, and `<blockLight>false</blockLight>`.
  - Pawns can traverse or stand on the building's footprint tiles to reach adjacent wall tiles without `Impassable` adjacency blocks.
- **Storage Filter & Linking**:
  - Inherits standard `Building_Storage` `StorageSettings` (`Allow/Disallow` categories, items, hit points %, quality, rotten, taint) and RimWorld's storage group linking (`<storageGroupTag>ArchoStorage</storageGroupTag>`).
  - `Accepts(Thing)` rejects destroyed things, non-items, and nested `ArchoStorage_Core` buildings (including minified ones), checks `HaulDestinationEnabled`, and delegates to `settings.AllowedToAccept(t)`.
  - `defaultStorageSettings` uses `Preferred` priority and enables `Foods`, `Manufactured`, `ResourcesRaw`, `Items`, `Buildings`, `Weapons`, `Apparel`, and `BodyParts`.
- **Minification (Uninstall / Reinstall)**:
  - **Minifiable**: Configured with `<minifiedDef>MinifiedThing</minifiedDef>` and `<thingCategories><li>BuildingsMisc</li></thingCategories>` for standard RimWorld **Uninstall** and **Reinstall** commands.
  - **Uninstall Behavior**: When uninstalled (`DeSpawn(DestroyMode.Vanish)`), `StashMapCellsToInnerContainer` despawns all items resting on the building's 4 footprint cells and moves them into `_innerContainer` (`ThingOwner<Thing>`, `dontTickContents = true`), rebuilding `_catalog` from `_innerContainer` (items are **not** dropped and **not** destroyed).
    - Records `_lastRotProcessedTick`, cancels all active `VirtualReservation`s, unregisters the building from `MapComponent_ArchoStorageRegistry`, sets `IsRefrigerating = false` (`0 W` power output), and notifies `WealthWatcher` and `ResourceCounter`.
  - **Reinstall Behavior**: When the `MinifiedThing` is reinstalled (`SpawnSetup`), the exact `Building_ArchoStorage` instance re-registers with `MapComponent_ArchoStorageRegistry` with all stored items, switch states (`WealthCountEnabled`, `RefrigerationSwitchEnabled`, `ForbidOnRetrieveEnabled`), and `StorageSettings` intact. If `!respawningAfterLoad && !RefrigerationSwitchEnabled && _lastRotProcessedTick > 0`, `ProcessStashedPerishableDelta` evaluates elapsed unrefrigerated rot/temperature damage. `SynchronizeSpawnedState` then deploys `_innerContainer` items back onto the 4 map cells (`DeployInnerContainerToMapCells`), reconciles `_catalog` from map cells, re-evaluates refrigeration/power, and updates `WealthWatcher` / `ResourceCounter`.
- **Deconstruction & Destruction**:
  - **Deconstruct (`DestroyMode.Deconstruct`)**: When the building is deconstructed, all stored items on the 4 footprint cells and inside `_innerContainer` are **destroyed (vanish)** — they are **not** dropped onto the map.
    - Releases `VirtualReservation`s, destroys all cell items with `DestroyMode.Vanish`, calls `_innerContainer.ClearAndDestroyContents(DestroyMode.Vanish)`, and calls `_catalog.Clear()`. Standard building construction material refund (`GenLeaving`) applies only to the building itself. When the building was spawned prior to `Destroy`, `base.Destroy` triggers `DeSpawn` which flushes map accounting once (avoiding a duplicate flush).
  - **Forced Destruction Fallback (`DestroyMode.KillFinalize`)**: Combat/damage destruction cannot occur because the object has no HP attribute; if forced destruction occurs via engine events (such as overhead mountain roof collapse or dev tools), `DropAllStoredItemsClamped` extracts all stored items from `_catalog` in stack-limit-clamped chunks and drops them near `Position` outside other `Building_ArchoStorage` cells (followed by `_innerContainer.TryDropAll` and `_catalog.Clear()`).

## 3.3 Storage Architecture & High-Scale Performance (50,000+ Items)

### 3.3.1 Architectural Choice & Rationale

To provide unlimited practical storage with full vanilla AI/bill/resource/trade/caravan interoperability while avoiding TPS degradation and visual clutter at 50,000+ items (e.g., 50,000 cloth robes), `ArchoStorage` uses a **Hidden Map-Cell Physical Storage + 4-Cell Stack Balancing + $O(1)$-Indexed `StorageCatalog<Thing>` + `ThingOwner` Minified Stashing** architecture:

1. **Hidden Map-Cell Residence (When Spawned)**:
   - Stored items remain physically spawned on the building's 4 `2x2` footprint cells (`MaxItemsInCell = SafeMaxItemsInCell = 100,000`, `SpaceRemainingFor = SafeSpaceRemaining = 4096`), so vanilla systems (`WorkGiver_DoBill`, `GenClosest`, `ResourceCounter`, `TradeUtility`, `Dialog_FormCaravan`) discover and interact with stored items naturally without custom search overrides.
   - `VisualAndInteractionPatches` makes stored items resting on `Building_ArchoStorage` cells **100% visually transparent** (suppressing `Thing.Print`, `ThingWithComps.Print`, `MinifiedThing.Print`, `DrawAt`, `DynamicDrawPhaseAt`, `DrawNowAt`, `DrawGUIOverlay`, `OverlayDrawer.DrawOverlay`, `RenderForbiddenOverlay`, `RenderForbiddenBigOverlay`, `DynamicDrawManager.RegisterDrawable`, and `TooltipGiverList.Notify_ThingSpawned`).
   - `VisualAndInteractionPatches` prevents direct player selection (`GenUI.ThingsUnderMouse`, `Selector.SelectableObjectsAt`, `Selector.SelectableObjectsUnderMouse`, `Selector.SelectInternal`).
   - During `Building_ArchoStorage.GetGizmos()`, `StoredThingGizmoPolicy.BeginSuppressScope()` suppresses `SlotGroup.HeldThings` (avoiding $O(N)$ per-item gizmo generation) and filters out `Command_SelectStorage`.
2. **4-Cell Stack Balancing & Beyond-Limit Merging (`ArchoStorageCellLayout` & `StackLimitPatches`)**:
   - **Stackable Items (`def.stackLimit > 1`)**: Normalized to at most **one stack per footprint cell per `ItemGroupKey`** (up to 4 live stacks per attribute group). `ArchoStorageCellLayout` uses stack-allocated `[InlineArray(4)]` buffers (`CellBuffer4`, `ThingSlotBuffer4`, `ThingBuffer4`, `IntSlotBuffer4`), `StorageCatalog.TryCopyBucketItems`, and `StorageCatalog.FillEvenCellCounts` so standard `2x2` ingestion and distribution incur zero heap allocations (falling back to heap buffers only for larger footprints or overflowed buckets). If `incoming` already occupies a footprint cell slot (`incomingSlotIdx >= 0`), `PlaceOrMergeOnCells` keeps it in place (only splitting if oversized with empty slots remaining) rather than relocating or collapsing existing cell stacks. When an oversized stack arrives with empty cell slots available, it is distributed evenly across up to 4 cells. Once all 4 footprint cells hold a stack of that `ItemGroupKey`, incoming items merge into the smallest stack via `ArchoStorageStackUtility.TrySafeAbsorbStack` (up to `StackMergePolicy.VirtualMergeCap = 1_000_000_000`), which validates counts in 64-bit `long`, fast-paths identical hit points in $O(1)$ without division, and computes weighted-average hit points in zero-allocation 128-bit `System.Int128` arithmetic before restoring a clamped `int` (`[1, MaxHitPoints]`). A thread-local `ArchoStorageStackUtility.IsInSafeAbsorbScope` flag avoids duplicating merge validation and hit-point recomputation in `TradeAndCaravanPatches.Thing_TryAbsorbStack_Prefix/Postfix`, while external `Thing.TryAbsorbStack` calls on stored items remain fully protected via `StackMergePolicy.CreateMergeHitPointsState` and `TryResolveCorrectedHitPoints`.
   - `ListerMergeables.ShouldBeMergeable` is patched to return `false` for stored items so `WorkGiver_Merge` never loops merging the 4 cell stacks.
   - **Dynamic Stack-Limit Guard (`StackLimitPatches` + `DynamicStackLimitCoordinator<ThingDef>`)**: Temporarily elevates `ThingDef.stackLimit` to `Thing.stackCount` via a thread-safe, reference-counted `Lease` solely during `Thing.PostMapInit`, `ThingWithComps.PostMapInit`, `Thing.SpawnSetup`, and `ThingWithComps.SpawnSetup` for oversized stored items (reusing `ArchoStorageStackUtility.IsStoredInArchoStorage` for `PostMapInit` ownership checks and running before `OskarPotocki.VFECore`, `OskarPotocki.VanillaExpandedFramework`, and `PipeSystem`), restoring the exact original limit on exit so unstored items are unaffected and stored stacks are never truncated on load.
   - **Non-Stackable Items (`def.stackLimit == 1`)**: Placed on the least crowded footprint cell and registered as distinct references in `StorageCatalog` (`List<TItem>` paired with lockstep `List<int> TrackedCounts`, `Dictionary<TItem, int> ItemIndices`, and swap-with-last removal for $O(1)$ removal).
3. **Canonical Indexing & Lock-Free $O(1)$ Cached Aggregates (`StorageCatalog<TItem>`)**:
   - `StorageCatalog<TItem>` maintains `Dictionary<ItemGroupKey, Bucket>` for $O(1)$ insertion, lookup, and removal, a reverse index `Dictionary<TItem, ItemGroupKey> _itemKeys` for $O(1)$ key resolution (`TryGetItemKey`, duplicate-instance protection in `Add`, `RemoveExactItem(item)`, and atomic cross-key re-indexing via `TryReindexItem` / `RegisterPlacedItem`), `Dictionary<string, HashSet<ItemGroupKey>> _keysByDef`, and `HashSet<ItemGroupKey> _perishableKeys`. Each `Bucket` maintains `TrackedCounts` in lockstep with `Items` so `RemoveExactItem`, `TryReindexItem`, and `Extract` reconcile exact previously accounted quantities even if an item's live `stackCount` was zeroed or mutated externally (preventing ghost counts and wealth drift), and lazily allocates its `ReservedJobIds` set only when a reservation is placed on that bucket.
   - `TotalItemCount` (`long`), `TotalMarketValue` (`double` via atomic 64-bit IEEE bits), `DistinctGroupCount` (`int`), `PerishableGroupCount` (`int`), `HasActiveReservations` (`bool`), `Version` (`long`), and `StructureVersion` (`long`) are all readable lock-free in $O(1)$ time, maintained incrementally (with `TryReindexItem` creating the destination bucket before removing from the source bucket and `RebuildPreservingReservations` accumulating totals locally before a single end-of-rebuild publication so concurrent lock-free readers never observe transient zero dips) and synchronized via `SyncBucketFromLiveItems(key)` when external code splits or absorbs stacks (`Thing.SplitOff`, `Thing.TryAbsorbStack` postfixes in `TradeAndCaravanPatches`).
   - Reservation queries and releases (`ReleaseReservation(jobId)`, per-key `ReleaseReservation(jobId, key)`, `GetReservedQuantity`, `HasReservation`, `ClearAllReservations`) short-circuit lock-free in $O(1)$ when `HasActiveReservations == false`; `GetAvailableCountForJob(key, jobId)` atomically computes available stock plus a job's own reservation under a single lock, and `GetReservableStackCountForJob(key, jobId, targetStackCount)` clamps that count to the targeted physical stack size.
   - `PerishableBuckets`: tracks only keys containing `CompRottable` or `CompTemperatureDamaged` items so non-perishable items (e.g., 50,000 cloth robes) incur **0 CPU cost** during periodic perishable syncs.
4. **Thread-Safety & Concurrency Discipline**:
   - `StorageCatalog`, `RefrigerationController`, `DynamicStackLimitCoordinator`, `MapAccountingCoordinator`, `SearchRefreshCoordinator`, and `MapComponent_ArchoStorageRegistry` protect structural mutations with synchronization locks while exposing lock-free atomic reads or immutable snapshots (`_spawnedSnapshot`, fully populated before publication `Volatile`-accessed `_storageByCell`, `RefrigerationController` packed state bitmask + atomic `TrySetSwitchEnabled`, `StorageBucketSnapshot<TItem>`).
   - `MapComponent_ArchoStorageRegistry.TryGetExistingForMap` serves read-only hot paths lock-free in $O(1)$ via `ConditionalWeakTable` cache hits without mutating `Map.components`, synchronizing only on cache misses under `MapAttachLock`.
   - `Building_ArchoStorage` synchronizes `WealthCountEnabled` via `Interlocked.Exchange`, `_lastRotProcessedTick` via `Volatile`, graphic/icon loading via a double-checked `_assetsLoaded` release-acquire flag, caches `CompPowerTrader` / `CompArchoGlower` references, and guards `ReconcileScope` against double-dispose underflow; `StoredThingGizmoPolicy`, `ArchoStorageStackUtility` (`_safeAbsorbDepth`), and `TradeAndCaravanPatches` (`_giveSoldThingDepth`) use `[ThreadStatic]` re-entrancy-safe scopes.

### 3.3.2 `ItemGroupKey` Definition

`ItemGroupKey` (constructed by `ItemGroupKeyFactory.Create(Thing)`) groups items by type and separates entries whenever any of the following 14 attributes differ:
- `DefName` (`string`: `thing.def.defName`)
- `StuffDefName` (`string?`: `inner.Stuff?.defName`, null if not stuffed)
- `Quality` (`int?`: from `CompQuality` via `TryGetQuality`)
- `HitPoints` (`int`: `inner.HitPoints` when `useHitPoints` is true, else `0`)
- `WornByCorpse` (`bool`: tainted apparel flag)
- `Biocoded` (`bool`) & `BiocodedPawnId` (`string?`: `CodedPawn?.ThingID ?? CodedPawnLabel` from `CompBiocodable`)
- `StyleDefName` (`string?`: `StyleDef?.defName`)
- `ColorArgb` (`int?`: packed ARGB from active `CompColorable` or `Building.PaintColorDef`)
- `RotStage` (`int`) & `RotBucket` (`int`: `Mathf.Clamp((int)(RotProgressPct * 20f), 0, 20)`, 5% quantization)
- `IngredientsSignature` (`string?`: sorted comma-separated ingredient `defName`s from `CompIngredients`)
- `InnerThingDefName` (`string?`: inner `defName` when wrapped, e.g., `MinifiedThing`)
- `BookAttributesSignature` (`string?`: canonical length-prefixed signature from `BookAttributeSignatureBuilder` capturing `Book` title, flavor description, mental break chance/intensity, joy factor, and `CompReadable` / `BookOutcomeDoer` outcomes such as skill XP, research projects, quests, and modded doer benefits; reads RimWorld's non-public doer fields via .NET 10 `[UnsafeAccessor]` with zero reflection or boxing—falling back to `GetBenefitsString()` on `MissingFieldException`—uses interpolated `StringBuilder` handlers and a stack-allocated 4-slot span buffer for small skill/research dictionaries, and returns `null` with zero allocations for non-book items)

### 3.3.3 Complexity Summary

| Operation | Time Complexity | Space Complexity | Notes |
|---|---|---|---|
| Ingest item (`IngestThing`) | $O(1)$ amortized | $O(1)$ per distinct item, $O(1)$ per cell stack for stackables | Places/merges onto 4 cells and syncs at most 4 cell stacks |
| Remove exact item (`RemoveExactItem`) | $O(1)$ | $O(1)$ | `Dictionary<TItem, int>` + swap-with-last removal |
| Power evaluation | $O(1)$ | $O(1)$ | Fixed `1,200 W` check every `120` ticks |
| Map cell lookup | $O(1)$ | $O(\text{map cells})$ | Lock-free array index lookup in `MapComponent_ArchoStorageRegistry` |
| Wealth calculation | $O(B + M)$ | $O(1)$ | $B$ = spawned cores, $M$ = minified cores; reads cached `TotalMarketValue` |
| Search Window filter | $O(G)$ | $O(G)$ | $G$ = distinct `ItemGroupKey` groups, virtualized scroll draws only visible rows |
| Load / Reconcile | $O(N)$ | $O(N)$ | Single pass on `Map.FinalizeInit` / `PostLoadInit` to populate `StorageCatalog` |

### 3.3.4 Multi-Pawn Concurrency (Storing, Searching, Retrieving)

- **Multiple Pawns Storing Simultaneously (`StorageHaulAndSearchPatches`)**:
  - `Building_Storage.SpaceRemainingFor`, `GridsUtility.GetItemStackSpaceLeftFor`, `Building_Storage.Accepts`, and `StoreUtility.NoStorageBlockersIn` allow multiple haulers to reserve and haul items to `Building_ArchoStorage` cells concurrently without single-stack or single-cell occupancy blocks.
  - `ThingOwnerUtility.TryGetInnerInteractableThingOwner` postfix (via `StorageOwnershipPolicy.ShouldSuppressInteractableThingOwner`) returns `null` for `Building_ArchoStorage` so RimWorld's container-hauling and reinstall pipelines treat it as a cell-based `Building_Storage` rather than an interactable drop-in container.
  - `ReservationManager.CanReserve` and `ReservationManager.Reserve` allow cell-target reservations on `Building_ArchoStorage` cells without locking out other haulers.
  - On arrival/drop, `Notify_ReceivedThing` invokes `IngestThing` -> `ArchoStorageCellLayout.PlaceOrMergeOnCells` to organize/merge onto the 4 cells and suppress visuals.
- **Multiple Pawns Searching & Retrieving Simultaneously (`StorageHaulAndSearchPatches`)**:
  - Because items reside physically on the building's `SlotGroup` cells, vanilla AI (`WorkGiver_DoBill`, `GenClosest`, etc.) finds them automatically.
  - **Virtual Reservations**: `ReservationManager.CanReserve` (via atomic `StorageCatalog.GetAvailableCountForJob`), `CanReserveStack` (via `StorageCatalog.GetReservableStackCountForJob`, treating a job's own existing reservation as available and clamping to the targeted stack's `stackCount`), `Reserve`, `Release` (which releases only the targeted `(job.loadID, key)` virtual reservation to preserve other keys reserved by multi-ingredient jobs—falling back to full job release only if no key-matched reservation was found—and delegates to `StorageOwnershipPolicy.ShouldForwardReservationReleaseToVanilla` so managed targets without a matching vanilla reservation skip vanilla release and avoid spurious `"wasn't reserved"` errors), `ReleaseClaimedBy` (using `TryGetExistingForMap` and lock-free `ReleaseReservation(job.loadID)` short-circuit when idle), and `ReservedBy` map thing-target reservations inside `Building_ArchoStorage` to `StorageCatalog.TryReserve(job.loadID, pawnId, key, qty)`, preventing single-pawn lockouts on merged stacks and tracking per-job reserved quantities without prematurely moving or splitting items.
  - **Pickup Toil Wrapping & Stack Substitution**: `Toils_Haul.StartCarryThing`, `Toils_Ingest.PickupIngestible`, `Toils_Tend.PickupMedicine`, and both overloads of `Toils_Haul.TakeToInventory` are postfixed to release only the job's `(curJob.loadID, key)` `VirtualReservation` on arrival and automatically substitute an equivalent live stack (first via $O(1)$ lookup at the original target's cell, falling back to adjacent/nearby `Building_ArchoStorage` cores) if the originally targeted stack was merged or consumed while the pawn was walking.
  - **Trade & Caravan Stack Normalization (`TradeAndCaravanPatches`)**: `Pawn_TraderTracker.GiveSoldThingToTrader` and `TradeShip.GiveSoldThingToTrader` prefixes extract oversized stacks via `ExtractStacksForTrade` (or split chunks) so delivered stacks never exceed `def.stackLimit`.

## 3.4 Power & Refrigeration System

- **Power Consumption Rules (`RefrigerationController`)**:
  - `RefrigerationSwitch == OFF`: Consumes **0 W**. Storing items itself requires no power.
  - `RefrigerationSwitch == ON`: Consumes a fixed **1,200 W** (`FixedWatts = 1200.0f`) regardless of item count (`PowerOutput = -1200` W).
- **Power Deficit / Brownout Handling (Anti-Oscillation)**:
  - Evaluated every `120` ticks (`PowerEvalIntervalTicks`) and immediately on `SpawnSetup` or switch toggle:
    - Computes `netSurplusWatts = net.CurrentEnergyGainRate() / CompPower.WattsToWattDaysPerTick`.
    - Suspends (`IsRefrigerating = false`, `PowerOutput = 0` W, switches to OFF texture and turns off `CompArchoGlower`) if unspawned, switch is OFF, `PowerNet == null`, `!net.HasActivePowerSource`, `!compPowerOn`, `float.IsNaN(netSurplusWatts)`, or `netSurplusWatts < -0.01f`.
    - When suspended while switch is ON, resumes (`IsRefrigerating = true`, `PowerOutput = -1200` W, switches to ON texture and lights `CompArchoGlower`) only when `!float.IsNaN(netSurplusWatts) && netSurplusWatts >= 1200.0f` (generation exceeds consumption by at least the full `1,200 W` demand).
- **Rotting & Melting Mechanics**:
  - **Spawned Items (`VisualAndInteractionPatches`)**:
    - When `IsRefrigerating == true`: Harmony prefixes on `CompRottable.CompTickRare`, `CompRottable.CompTickInterval`, `CompTemperatureDamaged.CompTick`, and `CompTemperatureDamaged.CompTickRare` return `false`, completely halting rotting and heat/melting damage.
    - When `IsRefrigerating == false`: Native RimWorld ticks progress rot and temperature damage at the room's ambient temperature. Every `250` ticks (`PerishableTickInterval`), `SyncPerishableBucketsOnMap()` iterates only `PerishableBuckets` to atomically re-index items whose `RotStage`/`RotBucket` changed via `_catalog.TryReindexItem` or remove spoiled/destroyed items.
  - **Stashed Items While Minified (`WealthAndResourcePatches` & `Building_ArchoStorage`)**:
    - `_innerContainer.dontTickContents = true` prevents unspawned ticking; `ThingOwnerUtility.ContentsSuspended` (`true`) and `ThingOwnerUtility.TryGetFixedTemperature` (`-10f` °C) report cryo-stasis while `IsRefrigerating == true`.
    - On reinstall (`SpawnSetup` with `!respawningAfterLoad`), if `!RefrigerationSwitchEnabled` and `_lastRotProcessedTick > 0`, `ProcessStashedPerishableDelta` checks both the outer item and minified inner item (`ItemGroupKeyFactory.TryGetCompOnItemOrInner`) to advance `CompRottable.RotProgress` using `GenTemperature.RotRateAtTemperature` and tick `CompTemperatureDamaged.CompTickRare` (up to 24 steps), atomically re-indexing any item whose `ItemGroupKey` changed via `_catalog.TryReindexItem` and removing any spoiled/destroyed items via reverse-indexed `_catalog.RemoveExactItem(item)`.

## 3.5 Colony Wealth & Resource Integration

- **Wealth Count Switch (`WealthAndResourcePatches`)**:
  - Default: `ON` (`true`).
  - `WealthWatcher.WealthItemsFilter` prefix returns `false` for `Building_ArchoStorage` and `MinifiedThing` wrapping `Building_ArchoStorage` so RimWorld never walks stashed `_innerContainer` items recursively.
  - Because stored items on spawned `Building_ArchoStorage` cores physically reside on the map cells, RimWorld's `WealthWatcher.CalculateWealthItems` naturally counts them into the base item wealth total.
  - `WealthWatcher.CalculateWealthItems` postfix delegates to `MapAccountingCoordinator.AdjustItemWealth`:
    - When `WealthCountEnabled == true` on a spawned core, no adjustment is applied (preserving RimWorld's original wealth, which already includes the stored items).
    - When `WealthCountEnabled == false` on a spawned (unfogged) core, `MapComponent_ArchoStorageRegistry.GetTotalSpawnedExcludedWealth()` sums `Catalog.TotalMarketValue` and subtracts it from the base total.
    - When minified (`MinifiedThing` wrapping `Building_ArchoStorage`), `WealthItemsFilter` suppresses `_innerContainer` traversal, so `CalculateWealthItems` postfix adds `innerStorage.Catalog.TotalMarketValue` when `WealthCountEnabled == true` (and adds `0` when `WealthCountEnabled == false`).
    - The adjusted total is clamped to `[0, float.MaxValue]`.
  - Toggling the switch calls `map.wealthWatcher.ForceRecount(allowDuringInit: false)` when `Current.ProgramState == ProgramState.Playing` and records the immediate flush in `MapAccountingCoordinator`.
- **Resource Counter & Debounced Map Accounting (`MapAccountingCoordinator`)**:
  - Because stored items remain physically spawned on `Building_ArchoStorage`'s `SlotGroup` cells while placed on the map, RimWorld's native `ResourceCounter` counts them automatically while spawned and excludes them automatically when uninstalled (`MinifiedThing`).
  - Immediate lifecycle changes (`SpawnSetup`, `DeSpawn`, `Destroy`) flush both `WealthWatcher` and `ResourceCounter` immediately and invoke `MapComponent_ArchoStorageRegistry.RecordImmediateAccountingFlush`.
  - High-frequency item mutations (`IngestThing`, `Notify_LostThing`, `ExtractItems`, `ExtractStacksForTrade`, `NotifyMapItemStackMutated`, `NotifyInternalThingMutated`, `SyncPerishableBucketsOnMap`) schedule cooldown-debounced (`DefaultCooldownTicks = 120`) refreshes via `MapAccountingCoordinator`, flushed during `MapComponent_ArchoStorageRegistry.MapComponentTick()`. `MapAccountingCoordinator.ShouldRequestWealthRecount` omits wealth recounts for `TransferOrMutate` when `WealthCountEnabled == true` (moving items between map cells and counted storage preserves colony wealth) and for `PerishedOrDestroyed` when `WealthCountEnabled == false`.

## 3.6 Command Palette (Gizmos) & Multi-Selection Behavior

In addition to vanilla `Building_Storage` gizmos (Storage filter settings, Copy/Paste settings, Link settings, Uninstall, Deconstruct), `Building_ArchoStorage.GetGizmos()` suppresses `SlotGroup.HeldThings` via `StoredThingGizmoPolicy.BeginSuppressScope()` and filters out `Command_SelectStorage` gizmos, then yields:

1. **Check Contents (`Command_Action`)**:
   - Icon: `UI/Commands/CheckContents`
   - Action: Opens `Dialog_ArchoStorageSearch` for all selected spawned `Building_ArchoStorage` cores (via `ArchoStorageSelectionUtility.CollectSelectedBuildings`).
2. **Wealth Count Switch (`Command_ArchoToggle`, `ArchoSwitchKind.WealthCount`)**:
   - Icon: `UI/Commands/WealthCount`
   - Default: `ON` (`true`)
   - Action: Toggles `WealthCountEnabled`.
3. **Refrigeration Switch (`Command_ArchoToggle`, `ArchoSwitchKind.Refrigeration`)**:
   - Icon: `UI/Commands/Refrigeration`
   - Default: `ON` (`true`)
   - Action: Toggles `RefrigerationSwitchEnabled`, recalculates power demand, updates `IsRefrigerating`, building graphic, and `CompArchoGlower`.
4. **Forbid Switch (`Command_ArchoToggle`, `ArchoSwitchKind.ForbidOnRetrieve`)**:
   - Icon: Vanilla `TexCommand.ForbidOn` (with `Command_Toggle` checkbox state)
   - Default: `ON` (`true`)
   - Action: Toggles `ForbidOnRetrieveEnabled`.

### Multi-Selection Switch Rules

When multiple `Building_ArchoStorage` objects are selected simultaneously (`Command_ArchoToggle`, `ArchoStorageSelectionUtility`, `MultiSelectSwitchEvaluator`):
- **Mixed-State Display Rule**: `activateIfAmbiguous = false`; for each switch, if any selected building has a different boolean value from the others, the command button's active state evaluates to `false` ("OFF"). It evaluates to `true` ("ON") only when **all** selected buildings have that switch `ON`.
- **Synchronized Toggle Rule**: `GroupsWith` groups toggles of the same `ArchoSwitchKind`, and `InheritInteractionsFrom` returns `false` so clicking executes `ApplyBulkToggle()` once across all selected buildings:
  - If treated as `OFF` (all OFF or mixed), sets **all** selected buildings to `ON` (`true`).
  - If treated as `ON` (all ON), sets **all** selected buildings to `OFF` (`false`).

## 3.7 Search Window for Stored Items (`Dialog_ArchoStorageSearch`)

Opening via **Check Contents** displays a non-pausing, draggable, resizable RimWorld `Window` (`InitialSize = (880, 640)`). Refresh gating is managed by `SearchRefreshCoordinator` combining a `30`-tick minimum game-tick interval (skipping polling while paused) and a `0.5s` minimum real-time throttle (preventing rebuild storms at 3x/4x speed), classifying catalog deltas via `StorageCatalog.Version` and `StructureVersion` into `None`, `CountsOnly` (in-place snapshot updates without re-sorting or re-filtering), or `FullRebuild` (reusing cached `StoredEntry` metadata across double-buffered `_entryCache`/`_entryCacheScratch` dictionaries and a reusable `_categorySet`). `StoredEntry` caches display labels, descriptions, search corpus, categories, and formatted quantity text/widths (invalidated only when counts change), and `Dialog_ArchoStorageSearch` caches the quantity notice string, preserves selection in a single `ApplyFilter` pass, preserves outer `GUI.enabled` state, and resets detail scroll positions when selecting a different item. The window contains:

1. **Keyword Search**:
   - Text input field with placeholder and `Clear` button.
   - Matches case-insensitively against item display label (`LabelNoCount`), inner `defName`, `Stuff.label`, and `DescriptionFlavor`.
2. **Category Filter**:
   - Dropdown button listing `All categories` plus sorted `ThingCategoryDef` categories present in the inspected storage cores.
3. **Selectable Item List**:
   - Virtualized scroll list (drawing only visible row indices at `RowHeight = 32f`) displaying each `(Owner, ItemGroupKey)` entry:
     - Item icon (`Widgets.ThingIcon`)
     - Item display label (`LabelNoCount`, including stuff, quality, tainted/biocoded tags)
     - Available quantity (`AvailableCount`, plus `({ReservedCount} reserved)` suffix when `ReservedCount > 0`)
   - Clicking a row selects it and populates the right-hand detail pane.
4. **Item Description**:
   - Scrollable text area showing `Representative.DescriptionFlavor`.
5. **Item Attribute Summary**:
   - Cached structured key-value summary of the selected item group:
     - Category, Material/Stuff (if present), Quality (if present), Hit Points (`hp / maxHp` when `useHitPoints`), Market Value (unit & group total), Mass (`kg`), Stack Limit, Tainted (if `WornByCorpse`), Biocoded (if `Biocoded`), Freshness (`Stage` + `RotProgressPct` if `CompRottable`), Nutrition (if `IsIngestible` and `> 0`), and Armor Sharp/Blunt/Heat (if `IsApparel`).
6. **"Show Details" ("i" Info) Button**:
   - Standard `Widgets.InfoCardButton` positioned in the detail header for `innerThing` (`rep.GetInnerIfMinified()`).
7. **Quantity Input Field ("Quantity")**:
   - Numeric integer text input field filtered via `QuantityResolver.SanitizeNumericInput` (disabled and fixed to `"1"` when `stackLimit == 1`).
   - **Explicit UI Notice**: Displays *"Empty or 0 = retrieve 1 stack (max {0})"* directly adjacent to the field (`ArchoStorage_QuantityNotice`).
   - **Validation & Clamping (`QuantityResolver.ResolveRetrieveQuantity`)**:
     - Stackable items (`def.stackLimit > 1`): Empty or `<= 0` resolves to `min(def.stackLimit, availableCount)` (1 stack). Explicit positive values clamp to `min(parsed, min(def.stackLimit, availableCount))`.
     - Non-stackable items (`def.stackLimit == 1`): Resolves to `1` when `availableCount > 0`.
8. **"Retrieve" Button**:
   - **Enabled condition**: `!entry.Owner.Destroyed && entry.Owner.Spawned && availableCount > 0`.
   - **Behavior**:
     - Resolves target quantity via `QuantityResolver.ResolveRetrieveQuantity`.
     - Calls `Building_ArchoStorage.RetrieveAndSpawn`: extracts stack-limit-clamped chunks and places them via `GenPlace.TryPlaceThing(..., ThingPlaceMode.Near)` anchored at `ArchoStorageCellLayout.FindAdjacentOutsideCell` (outside `ownRect` and any other `Building_ArchoStorage` footprint so retrieved items are never re-absorbed).
     - Applies the building's **Forbid Switch** (`stack.SetForbidden(_forbidOnRetrieveEnabled, warnOnFail: false)`).
9. **"Equip" Button**:
   - **Enabled condition**: `!entry.Owner.Destroyed && entry.Owner.Spawned && availableCount > 0` **AND** `IsEquippableItem(rep)` (`def.IsApparel || def.IsWeapon || TryGetComp<CompEquippable>() != null`).
   - **Behavior**:
     - Opens a `FloatMenu` listing eligible spawned player colonists (`FreeColonistsSpawned`, not dead/downed, biocoding check for both apparel and weapons, `ApparelUtility.HasPartsToWear` for apparel, not `WorkTags.Violent`-disabled for weapons).
     - Issues ordered job `ArchoStorage_EquipFromStorage` (`JobDriver_EquipFromStorage`), which reserves 1 unit via `VirtualReservation`, walks to the storage, extracts 1 unit on arrival via `ExtractForPawnJob`, re-verifies biocoding and violent-work eligibility, and wears the apparel or equips the weapon as primary (falling back to `DropFallback` if ineligible).
10. **"Equip as Sidearm" Button**:
    - **Enabled condition**: `!entry.Owner.Destroyed && entry.Owner.Spawned && availableCount > 0` **AND** `ISidearmBridge.IsValidSidearmItem(rep)` (`IsSidearmModActive && rep is ThingWithComps && (def.IsWeapon || TryGetComp<CompEquippable>() != null)`).
    - **Behavior**:
      - Opens a `FloatMenu` listing colonists eligible via `ISidearmBridge.CanPawnEquipSidearm` (checking colonist status, non-violent tag, biocoding, and compiled `CanCarrySidearm` delegate when available).
      - Issues ordered job `ArchoStorage_EquipSidearmFromStorage` (`JobDriver_EquipSidearmFromStorage`), which reserves 1 unit, walks to storage, extracts 1 unit on arrival, and equips it as a sidearm via `ReflectionSidearmBridge.TryEquipAsSidearm` (dropping via `DropFallback` if the sidearm API returns `false` or fails).

---

# 4. Software Architecture & Module Design

## 4.1 SOLID Component Breakdown

| Class / Interface | Responsibility |
|---|---|
| `ArchoStorageMod` | Mod entry point (`Mod`), initializes `ReflectionSidearmBridge` and applies Harmony patches at startup. |
| `Building_ArchoStorage` | `Building_Storage` subclass (`IThingHolder`, `IThingHolderTickable`, `IThingHolderEvents<Thing>`); coordinates map-cell storage, `_innerContainer` (for Uninstall/legacy migration), `_catalog`, switch states, cached power/glower comp lookups, double-dispose-safe `ReconcileScope`, `ExposeData`, gizmos, `DeSpawn`, and `Destroy`. |
| `ArchoStorageCellLayout` | Internal static helper managing physical 4-cell placement/balancing (using stack-allocated `[InlineArray(4)]` buffers for zero-allocation `2x2` ingestion and preserving already-slotted items), stack merging, map-cell reconciliation, visual cache cleanup, and adjacent drop-cell selection. |
| `ArchoStorageSelectionUtility` | Shared helper collecting selected `Building_ArchoStorage` instances and evaluating combined selection states without allocations. |
| `ArchoStorageStackUtility` | Internal helper routing mod stack merges through `TrySafeAbsorbStack` (`VirtualMergeCap`, `Int128` hit point restoration, and thread-local `IsInSafeAbsorbScope` deduplication) and evaluating stored-item ownership (`IsStoredInArchoStorage`). |
| `RimWorldItemAdapter` | `IItemAdapter<Thing>` bridging `Thing` stack counts, limits, market values, unlimited merging, and stack splitting to `StorageCatalog<Thing>`. |
| `ItemGroupKeyFactory` | Extracts `ItemGroupKey` attributes (with null-safe `GetInnerIfMinified()`, a zero-list fast path for 2-ingredient meals, zero-allocation fast path for non-books, zero-reflection .NET 10 `[UnsafeAccessor]` field reads with `MissingFieldException` fallback for book doers, stack-allocated 4-slot span buffer for small skill/research dictionaries, and shared `TryGetCompOnItemOrInner`/`TryGetCompOnInnerOrOuter` helpers) and classifies perishable items (`CompRottable` / `CompTemperatureDamaged`) from `Thing`s. |
| `BookAttributeSignatureBuilder` | Builds canonical, collision-free, order-independent signatures for `Book` and `CompReadable` attributes using interpolated `StringBuilder` handlers and a `ReadOnlySpan` overload (`[OverloadResolutionPriority(-1)]`). |
| `Command_ArchoToggle` | Custom `Command_Toggle` implementing mixed-state ("treated as OFF") display and single-shot synchronized bulk toggle across multi-selected cores. |
| `CompArchoGlower` / `CompProperties_ArchoGlower` | `CompGlower` subclass emitting cyan glow only while the parent core is spawned and actively refrigerating. |
| `MapComponent_ArchoStorageRegistry` | Per-map registry maintaining a `Volatile`-synchronized $O(1)$ lock-free `_storageByCell` lookup grid (fully populated before publication), side-effect-free `TryGetExistingForMap`, immutable `_spawnedSnapshot`, `GetTotalSpawnedExcludedWealth()`, debounced `MapAccountingCoordinator` ticking, and post-load `FinalizeInit()` reconciliation. |
| `StorageCatalog<TItem>` | Thread-safe, $O(1)$-indexed catalog (`Dictionary<ItemGroupKey, Bucket>`, reverse index `_itemKeys`, `ItemIndices` swap-with-last, lockstep `TrackedCounts` eliminating zeroed-item count/wealth drift, duplicate-instance guard in `Add`, atomic end-of-rebuild publication in `RebuildPreservingReservations`, and lazily allocated per-bucket `ReservedJobIds`); exposes lock-free `TotalItemCount`, `TotalMarketValue`, `DistinctGroupCount`, `PerishableGroupCount`, `HasActiveReservations`, `Version`, and `StructureVersion`, atomic `TryReindexItem`, `GetAvailableCountForJob`, `GetReservableStackCountForJob`, allocation-free `TryCopyBucketItems` and `FillEvenCellCounts`, and per-job / per-key `VirtualReservation` management. |
| `StorageOwnershipPolicy` | Pure domain policy governing storable item candidacy (rejecting self, non-items, and nested/minified `ArchoStorage_Core`), suppression of `TryGetInnerInteractableThingOwner`, and safe `ReservationManager.Release` forwarding. |
| `ItemGroupKey` | Immutable `readonly struct` (`IEquatable<ItemGroupKey>`) with precomputed hash capturing 14 gameplay-relevant item attributes. |
| `VirtualReservation` | Immutable `readonly struct` (`IEquatable<VirtualReservation>` with `==`/`!=`) tracking `(JobId, PawnId, Key, Quantity)` claims on stored buckets. |
| `RefrigerationController` | Thread-safe state machine encoding `(_switchEnabled, _isRefrigerating)` in an atomic bitmask for lock-free reads, atomic `TrySetSwitchEnabled`, fixed `1,200 W` demand, non-finite surplus protection, and anti-oscillation brownout hysteresis. |
| `MapAccountingCoordinator` | Thread-safe, lock-free-fast-path debouncer batching `WealthWatcher` and `ResourceCounter` flushes (`DefaultCooldownTicks = 120`) and filtering transfer vs. destruction wealth events. |
| `SearchRefreshCoordinator` | Thread-safe tick + real-time refresh gate classifying monitored catalog version deltas into `None`, `CountsOnly`, or `FullRebuild`. |
| `MultiSelectSwitchEvaluator` | Pure domain evaluator for multi-selection combined switch state and next toggle target. |
| `QuantityResolver` | Pure domain helper for digit sanitization and 1-stack-clamped retrieval quantity resolution. |
| `BuildingStatPolicy` | Pure domain policy hiding `MaxHitPoints` for HP-less `ArchoStorage` definitions. |
| `DynamicStackLimitCoordinator<TDef>` | Thread-safe, reference-counted coordinator temporarily elevating `ThingDef.stackLimit` around oversized item lifecycle hooks. |
| `StackMergePolicy` | Pure domain policy validating `VirtualMergeCap` merge counts in 64-bit `long`, fast-pathing identical hit points, and computing overflow-free weighted-average hit points via zero-allocation `Int128` arithmetic (`MergeHitPointsState`). |
| `StoredThingGizmoPolicy` | Thread-local suppression scope policy hiding stored-item `SlotGroup.HeldThings` and `Command_SelectStorage` gizmos during `GetGizmos()`. |
| `ISidearmBridge` / `ReflectionSidearmBridge` / `SidearmDelegateCompiler` | Soft-dependency adapter (defensive single-pass startup assembly scan, `bool`-result-preserving equip delegates, safe fallback ordering) and Expression-Tree delegate compiler supporting Simple Sidearms and Simple Sidearms - Reworked with zero compile-time dependency or runtime reflection overhead. |
| `JobDriver_ArchoStorageEquipBase` / `JobDriver_EquipFromStorage` / `JobDriver_EquipSidearmFromStorage` | Job drivers that reserve 1 unit, walk to storage, extract on arrival, re-verify biocoding/violent-work eligibility, equip/wear or assign as sidearm, and fall back via shared null-safe `DropFallback`. |
| `Dialog_ArchoStorageSearch` | RimWorld `Window` providing search, category filtering, virtualized list with cached row/detail formatting, double-buffered entry cache reuse, `SearchRefreshCoordinator`-driven incremental refresh, attribute summary, info card button, quantity input, Retrieve, Equip, and Equip as Sidearm actions. |
| `ArchoStorage/Patches/*` | Six focused, re-entrancy-safe Harmony patch classes: `BuildingStatsPatches`, `StackLimitPatches`, `StorageHaulAndSearchPatches`, `TradeAndCaravanPatches`, `VisualAndInteractionPatches`, and `WealthAndResourcePatches`. |

## 4.2 Serialization (`ExposeData`) Schema

`Building_ArchoStorage.ExposeData()` persists:
- `base.ExposeData()` (position, rotation, `StorageSettings`, etc.; no hit points because `useHitPoints` is `false`)
- `_innerContainer` (`Scribe_Deep.Look(..., "innerContainer", this)`)
- `wealthCountEnabled` (`Scribe_Values`, default `true`)
- `refrigerationEnabled` (`Scribe_Values`, default `true`)
- `isRefrigerating` (`Scribe_Values`, default `true`)
- `forbidOnRetrieveEnabled` (`Scribe_Values`, default `true`)
- `lastRotProcessedTick` (`Scribe_Values`, default `0`)

On `Scribe.mode == LoadSaveMode.PostLoadInit`:
- Ensures `_innerContainer` is initialized with `dontTickContents = true`.
- If `!Spawned` (e.g., inside a `MinifiedThing`), rebuilds `_catalog` directly from `_innerContainer` in a single $O(N)$ pass.
- If `Spawned`, `SpawnSetup` and `MapComponent_ArchoStorageRegistry.FinalizeInit()` -> `OnMapLoadFinalized()` deploy any legacy/stashed `_innerContainer` items and reconcile `_catalog` from the 4 map cells once all spawned things finish loading, with `StackLimitPatches` protecting oversized stacks during `PostMapInit` and `SpawnSetup`.

## 4.3 Soft-Dependency Detection for Sidearms

`ReflectionSidearmBridge` detects active mods and compiles delegates once at startup (`ReflectionSidearmBridge.Initialize()`), defensively scanning `AppDomain.CurrentDomain.GetAssemblies()` in a single pass:
- Matches active mods against package IDs `petetimessix.simplesidearms` and `dreadarm.simplesidearms` or loaded assemblies `SimpleSidearms` and `Dreadarm.SimpleSidearms`.
- Uses `SidearmDelegateCompiler` (Expression Trees) to compile:
  - `Func<Pawn, ThingWithComps, bool>` (`TryCompileEquipWeaponFunc`, alongside `Action<Pawn, ThingWithComps>` `TryCompileEquipWeapon`) for `equipSpecificWeapon` / `EquipSidearm` / `TryEquipSidearm` (2-4 parameters), preserving `bool` return values so a `false` return falls back to the secondary path or `DropFallback` rather than silently succeeding, and returning `true` for `void` methods.
  - `Action<Pawn, ThingWithComps>` for `CompSidearmMemory.GetMemoryCompForPawn` + `InformOfAddedSidearm` fallback (invoking inventory transfer only when the compiled memory notification delegate is available).
  - `Func<Pawn, ThingWithComps, bool>` for `StatCalculator` / `SidearmsApi.CanCarrySidearm` (`(ThingDef, Pawn, out reason)` or `(Pawn, ThingWithComps)`).
- If neither mod is active, `IsSidearmModActive` returns `false` and the "Equip as Sidearm" button stays disabled.

---

# 5. Verification, Testing & Acceptance Criteria

## 5.1 Automated Unit Tests (`ArchoStorage.Tests`)

Pure C# domain, policy, and compiler logic is decoupled from RimWorld runtime dependencies and verified via `dotnet test` (`Microsoft.Testing.Platform`, MSTest 4.5.3, CI in `.github/workflows/test.yml`, 104 tests across 14 test classes using shared `TestFileLocator`):
- `BookAttributeSignatureBuilderTests`: Verifies canonical signature generation, order independence, `ReadOnlySpan` overload parity, `-0f`/`NaN` normalization, delimiter collision safety, concurrency safety, and that `ItemGroupKeyFactory` uses `[UnsafeAccessor]` instead of `System.Reflection`.
- `BuildingStatPolicyTests`: Verifies `MaxHitPoints` hiding policy and validates `Buildings_ArchoStorage.xml` attributes (`thingClass`, `useHitPoints = false`, no `MaxHitPoints`/`damageData`, allows `Buildings`, disallows `Plants` and `ArchoStorage_Core`).
- `DynamicStackLimitCoordinatorTests`: Verifies no-op within limit, elevation/restoration, nested scope depth tracking, and 16-thread concurrency safety.
- `ItemGroupKeyTests`: Identical items group together; differing stuff, quality, hit points, taint, biocoding, style, color, rot, ingredients, inner building, or book attributes produce distinct keys.
- `MapAccountingCoordinatorTests`: Verifies wealth recount event filtering (`TransferOrMutate` vs. `PerishedOrDestroyed`), `AdjustItemWealth` calculations/clamping, 120-tick cooldown batching, immediate flush cooldown reset, and concurrent request/flush consistency.
- `MultiSelectSwitchTests`: Mixed states `[true, false]` evaluate to `false` ("OFF") and toggle all targets to `true`; `[true, true]` evaluates to `true` and toggles all to `false`, including allocation-free generic overloads.
- `QuantityResolverTests`: Empty/0 resolves to 1 stack (`min(stackLimit, available)`); non-stackable clamps to 1; values above 1 stack clamp properly; `SanitizeNumericInput` fast path and long input handling.
- `RefrigerationControllerTests`: 0W when switch OFF; fixed 1,200W when ON; brownout suspends refrigeration and prevents oscillation until generation surplus `>= 1200`; `float.NaN` surplus suspension; despawned/disconnected suspension, atomic `TrySetSwitchEnabled`, and concurrency safety.
- `SearchRefreshCoordinatorTests`: Verifies combined game-tick + real-time throttling, `None` / `CountsOnly` / `FullRebuild` classification, clock-rewind handling, and thread safety.
- `SidearmDelegateCompilerTests`: Verifies Expression-Tree compilation of 2/3/4-arg equip methods (`TryCompileEquipWeapon` and `bool`-preserving `TryCompileEquipWeaponFunc`), 2/3-arg `CanCarrySidearm` checks, null-safe `CompSidearmMemory` notifications, and thread safety.
- `StackMergePolicyTests`: Verifies `Int128`-based `ComputeMergedHitPoints` across 32-bit/64-bit integer overflow and `double` precision boundaries, clamping, `CanMergeCounts` `VirtualMergeCap` enforcement, `MergeHitPointsState` resolution, concurrency safety, and source-level verification of merge call sites, `IsInSafeAbsorbScope` deduplication, and `Thing.TryAbsorbStack` Harmony patches.
- `StorageCatalogTests`: Stackable virtual merging and clamped extraction, duplicate-instance idempotency in `Add`, 4-cell `RegisterPlacedItem` (including cross-key re-indexing) + `SyncBucketFromLiveItems`, zeroed-item `RemoveExactItem` tracked-count drift prevention, atomic `TryReindexItem` and `RebuildPreservingReservations` concurrent reader consistency without transient zero dips, `TryCopyBucketItems`, `ComputeEvenCellCounts` / `FillEvenCellCounts`, reverse `_itemKeys` index, `Version` / `StructureVersion` tracking, 50,000 non-stackable insert/remove performance benchmark, `VirtualReservation` clamping, per-key `ReleaseReservation(jobId, key)`, operators, `HasActiveReservations`, atomic `GetAvailableCountForJob` / `GetReservableStackCountForJob`, `ExtractForTrade`, and concurrent operations.
- `StorageOwnershipPolicyTests`: Verifies storable item candidacy rules, `TryGetInnerInteractableThingOwner` suppression, `ReservationManager.Release` forwarding policy, minifiable XML configuration, and source-level patch guardrails.
- `StoredThingGizmoPolicyTests`: Verifies thread-local suppression scope nesting, underflow safety, `SlotGroup.HeldThings` suppression scope, and `Command_SelectStorage` filtering.

## 5.2 In-Game Integration & Stress Tests

1. **50,000 Robes Stress Test**: Spawn 50,000 robes into `ArchoStorage_Core`. Verify stable TPS (60 FPS / max speed without stutter), hidden visuals, suppressed stored-item gizmos, accurate Search Window scrolling, and $O(B)$ wealth recalculation.
2. **Wall-Mounted Item Test**: Place `ArchoStorage_Core` directly adjacent to wall lamps, switches, and coolers on all 4 rotations; verify Pawns install, uninstall, and repair wall-mounted items without pathing/interaction errors.
3. **Multi-Pawn Concurrency Test**: Assign 10+ Pawns to simultaneously haul items in, cook/craft using stored ingredients, eat stored meals, and equip stored gear; verify zero blocking, automatic pickup stack substitution on merge/consumption, and zero orphaned floor items on job cancellation.
4. **Power & Refrigeration Test**: Toggle Refrigeration Switch (verify texture change OFF <-> ON, `CompArchoGlower` cyan light, 0W vs fixed 1,200W); induce grid overload (verify refrigeration disables, texture switches to OFF, items begin rotting/melting, and auto-resumes only when generation exceeds demand).
5. **Wealth & Forbid Switches**: Toggle Wealth Count Switch and verify colony wealth graph/readout changes by exact `TotalMarketValue`; toggle Forbid Switch and verify retrieved items spawn forbidden (ON) vs allowed (OFF).
6. **Simple Sidearms Test**: Test with neither installed (button disabled), Simple Sidearms installed (button enabled for weapons, equips as sidearm), and Simple Sidearms - Reworked installed (button enabled for weapons, equips as sidearm).
7. **Uninstall / Reinstall Test**: Store mixed stackable and non-stackable items (and test with 50,000 items), Uninstall `ArchoStorage_Core`, verify no stored items drop on the floor (stashed into `_innerContainer`), verify Pawns cannot target the uninstalled storage and TPS/wealth recount stays $O(B + M)$, save/reload while minified, then Reinstall and verify all items, counts, switch states, and storage filters deploy cleanly onto the 4 cells.
8. **Deconstruct Item Destruction Test**: Store items in `ArchoStorage_Core`, designate and complete **Deconstruct** (not Uninstall), and verify all stored items vanish completely (zero stored items dropped on the map, colony wealth and resource counts reflect their removal).
9. **No-HP Building Verification**: Inspect `ArchoStorage_Core` both in the Architect InfoCard and when placed on the map; verify no Hit Points / Max Hit Points stat or health bar appears, pawns cannot repair it, and attacks/explosions/fire deal no damage.
10. **Oversized Stack Load Compatibility Test**: Store > `stackLimit` quantities (e.g., 2,926 bioferrite) in `ArchoStorage_Core`, save, and reload (including with PipeSystem/VFE present); verify stack counts are preserved without load-time truncation while unstored stacks retain vanilla limits.

## 5.3 Requirements Traceability Matrix

| Requirement (`requirements.md`) | Spec Section |
|---|---|
| Rotatable textures & Archonexus style, OFF/ON visuals | §2.1, §3.2 |
| Command palette textures (Check, Wealth, Refrigeration, Forbid) | §2.2, §3.6 |
| Research (Ultratech, Complex furniture, 5,520 cost) | §3.1 |
| 2x2 size, wall-mounted item non-obstruction, no HP attribute | §3.2, §4.1 |
| Uninstall / Reinstall support (preserve contents) | §2.3, §3.2, §3.4, §3.5, §4.2 |
| Deconstruct destroys stored items (not Uninstall) | §3.2, §4.1 |
| Unlimited capacity & 50,000 robes performance | §3.3 |
| Hidden stored items, multi-pawn concurrency | §3.3.1, §3.3.4 |
| Refrigeration (fixed 1,200W, brownout disable/resume, rot & melt) | §3.4 |
| Wealth Count Switch (default ON) | §3.5, §3.6 |
| Forbid Switch (default ON) | §3.6, §3.7 |
| Multi-select mixed = OFF & bulk toggle | §3.6 |
| Search Window (all 10 components & rules) | §3.7 |
| Simple Sidearms & Reworked integration | §3.7, §4.3 |
