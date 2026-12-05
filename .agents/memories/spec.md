---
id: spec
title: Detailed Specification
content: Detailed technical and functional specification for the ArchoStorage RimWorld mod
---

# 1. Overview & Target Environment

`ArchoStorage` is a RimWorld 1.7 mod that adds an Ultratech, Archonexus-core-inspired high-capacity storage building with unlimited item capacity, optional refrigeration, toggleable colony wealth contribution, and a dedicated item search and retrieval UI.

## 1.1 Technical Stack (Verified from Workspace)

- **Target Framework**: `.NET 10.0` (`net10.0`)
- **Game Reference**: `Krafs.Rimworld.Ref` `1.7.5028`
- **Patching Library**: `Lib.Harmony` `3.0.0-rc.10` (`ExcludeAssets="runtime"`, provided at runtime by RimWorld Harmony mod)
- **Solution / Projects**: `ArchoStorage.slnx` (`ArchoStorage/ArchoStorage.csproj`, `ArchoStorage.Tests/ArchoStorage.Tests.csproj`)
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
│   │   ├── Building_ArchoStorage.cs
│   │   ├── Command_ArchoToggle.cs
│   │   ├── ItemGroupKeyFactory.cs
│   │   ├── MapComponent_ArchoStorageRegistry.cs
│   │   └── RimWorldItemAdapter.cs
│   ├── Domain/
│   │   ├── ItemGroupKey.cs
│   │   ├── MultiSelectSwitchEvaluator.cs
│   │   ├── QuantityResolver.cs
│   │   ├── RefrigerationController.cs
│   │   ├── StorageCatalog.cs
│   │   └── VirtualReservation.cs
│   ├── Integration/
│   │   ├── ISidearmBridge.cs
│   │   └── ReflectionSidearmBridge.cs
│   ├── Jobs/
│   │   └── JobDriver_EquipFromStorage.cs
│   ├── Patches/
│   │   ├── StorageHaulAndSearchPatches.cs
│   │   ├── TradeAndCaravanPatches.cs
│   │   └── WealthAndResourcePatches.cs
│   └── UI/
│       └── Dialog_ArchoStorageSearch.cs
└── ArchoStorage.Tests/
    ├── ArchoStorage.Tests.csproj
    ├── ItemGroupKeyTests.cs
    ├── MultiSelectSwitchTests.cs
    ├── QuantityResolverTests.cs
    ├── RefrigerationControllerTests.cs
    └── StorageCatalogTests.cs
```

---

# 2. Resource & Asset Specifications

## 2.1 Building Visual Textures

- **Art Direction**: Match RimWorld's vanilla art style; modeled after the **Archonexus core** (faceted metallic-white/gold/dark-slate casing with recessed energy conduits).
- **Footprint & Orientation**: `2x2` tiles (`drawSize = (2, 2)` or scaled appropriately for crispness at 128px/256px per tile).
- **Rotatable Graphics**: Must use `Graphic_Multi` with four directional variants (`_north`, `_east`, `_south`, `_west`) so rotation is visually distinct and accurate.
- **No Stored Item Rendering**: Because capacity is unlimited and stored items are hidden internally, the texture must be self-contained with no item slots or shelf overlays.
- **Refrigeration Visual State**:
  - **OFF State (`ArchoStorage_Off_*`)**: Dormant/unlit conduits. Displayed when the Refrigeration Switch is OFF, the building is unpowered/disconnected, or refrigeration is suspended due to insufficient grid power.
  - **ON State (`ArchoStorage_On_*`)**: Active glowing cyan/archo-frost conduits (optionally paired with a subtle `CompGlower` cyan light while actively refrigerating). Displayed only when the Refrigeration Switch is ON and grid power sustains the refrigeration load.

## 2.2 Command Palette Textures

| Command Button | Texture Path | Visual Concept |
|---|---|---|
| Check Contents | `UI/Commands/CheckContents` | Magnifying glass over an Archotech cube/container |
| Wealth Count Switch | `UI/Commands/WealthCount` | Silver coin / wealth icon combined with storage core |
| Refrigeration Switch | `UI/Commands/Refrigeration` | Snowflake / frost icon in vanilla command style |
| Forbid Switch | Vanilla `TexCommand.ForbidOff` / `TexCommand.ForbidOn` | Standard RimWorld forbid hand/cross icon with toggle indicator |

## 2.3 Definition Files

1. **Research Definition (`ResearchProjects_ArchoStorage.xml`)**: Unlocks the building.
2. **Building Definition (`Buildings_ArchoStorage.xml`)**: Defines `ArchoStorage_Core` (`ArchoStorage.Core.Building_ArchoStorage`), `useHitPoints = false` (no HP attribute), `tickerType = Normal`, stats (excluding `MaxHitPoints`), build cost, `<minifiedDef>MinifiedThing</minifiedDef>`, `<thingCategories>`, `CompPowerTrader`, `StorageSettings`, and `GraphicData` (without `damageData`).
3. **Job Definitions (`Jobs_ArchoStorage.xml`)**: Custom `JobDef`s if needed for direct equip / sidearm equip / container extraction orchestration.

---

# 3. Functional & Non-Functional Specifications

## 3.1 Research

- **DefName**: `ArchoStorage_Research`
- **Tech Level**: `Ultra` (Ultratech)
- **Research Cost (`baseCost`)**: `5520`
- **Prerequisites**: `ComplexFurniture` (Complex furniture)
- **Name & Description**: Lore-consistent Ultratech name (e.g., *Archotech Matter Containment*) and description explaining non-Euclidean Archotech containment fields capable of holding arbitrary matter with optional cryo-stasis.

## 3.2 Building Behavior & Placement

- **DefName**: `ArchoStorage_Core`
- **ThingClass**: `ArchoStorage.Core.Building_ArchoStorage` (inherits `Building_Storage`, implements `IThingHolder`)
- **Size**: `2x2` (`<size>(2,2)</size>`)
- **Rotatable**: `<rotatable>true</rotatable>`
- **No Hit Points (HP Attribute Absent)**:
  - The building object has no Hit Points attribute concept itself (`<useHitPoints>false</useHitPoints>`, `<drawDamagedOverlay>false</drawDamagedOverlay>`, `<repairable>false</repairable>`, no `<MaxHitPoints>` in `<statBases>`, and no `<damageData>` in `<graphicData>`).
  - It displays no health bar, cannot take damage from combat/fire/explosions/deterioration, cannot be targeted for repair or tantrum smashing, and does not serialize HP in `ExposeData()`.
  - A Harmony postfix on `StatWorker.ShouldShowFor` hides `StatDefOf.MaxHitPoints` when inspecting the `ArchoStorage_Core` definition in InfoCards.
- **Wall-Mounted Item Non-Obstruction**:
  - Must **not** obstruct Pawns from installing, uninstalling, or repairing wall-mounted items (e.g., wall lamps, switches, vents, coolers) on adjacent walls.
  - Configure `<passability>PassThroughOnly</passability>`, `<pathCost>40</pathCost>` (or similar vanilla shelf value), `<fillPercent>0.5</fillPercent>`, `<castEdgeShadows>false</castEdgeShadows>`, and `<staticSunShadowHeight>0</staticSunShadowHeight>`.
  - Pawns can traverse or stand on the building's footprint tiles to reach adjacent wall tiles without `Impassable` adjacency blocks.
- **Storage Filter & Linking**:
  - Inherits standard `Building_Storage` `StorageSettings` (`Allow/Disallow` categories, items, hit points %, quality, rotten, taint) and RimWorld's storage group linking (`StorageGroup`).
  - Default filter allows standard haulable items (`defaultStorageSettings` configured similarly to a shelf).
- **Minification (Uninstall / Reinstall)**:
  - **Minifiable**: Configure `<minifiedDef>MinifiedThing</minifiedDef>` and `<thingCategories><li>BuildingsMisc</li></thingCategories>` so the building supports standard RimWorld **Uninstall** and **Reinstall** commands.
  - **Uninstall Behavior**: When uninstalled (`MinifyUtility.MakeMinified` -> `DeSpawn(DestroyMode.Vanish)`), all stored items remain preserved inside `Building_ArchoStorage`'s `innerContainer` and `StorageCatalog` (items are **not** dropped and **not** destroyed).
    - Upon `DeSpawn`, cancel all active `VirtualReservation`s, unregister the building from `MapComponent_ArchoStorageRegistry` so Pawns cannot target it while minified, flush any pending unrefrigerated rot/melt delta, and set `isRefrigerating = false` (`0 W` power output).
  - **Reinstall Behavior**: When the `MinifiedThing` is reinstalled (`SpawnSetup`), the exact `Building_ArchoStorage` instance resumes with all stored items, switch states (`wealthCountEnabled`, `refrigerationEnabled`, `forbidOnRetrieveEnabled`), and `StorageSettings` intact, re-registers with `MapComponent_ArchoStorageRegistry`, updates `WealthWatcher` / `ResourceCounter`, and resumes refrigeration if enabled and grid power is sufficient.
- **Deconstruction & Destruction**:
  - **Deconstruct (`DestroyMode.Deconstruct`)**: When the building is deconstructed (via the Deconstruct command/job, distinct from Uninstall), all stored items inside `innerContainer` and `StorageCatalog` are **destroyed (vanish)** — they are **not** dropped onto the map.
    - Before `base.Destroy(DestroyMode.Deconstruct)`, release any `VirtualReservation`s, call `innerContainer.ClearAndDestroyContents(DestroyMode.Vanish)`, and clear `StorageCatalog` (resetting `TotalItemCount`, `TotalMarketValue`, and `PerishableBuckets` to `0`). Standard building construction material refund (`GenLeaving`) applies only to the building itself.
  - **Forced Destruction Fallback (`DestroyMode.KillFinalize`)**: Combat/damage destruction cannot occur because the object has no HP attribute; however, if forced destruction occurs via engine events (such as overhead mountain roof collapse or dev tools), remaining contents are handled safely via stack-clamped `ThingOwner.TryDropAll` and `StorageCatalog.Clear()`.

## 3.3 Storage Architecture & High-Scale Performance (50,000+ Items)

### 3.3.1 Architectural Choice & Rationale

Keeping 50,000 physical `Thing` entities spawned on map cells—even with large-stack merging—causes severe TPS degradation for non-stackable items (`stackLimit == 1`, such as 50,000 robes), because:
- `Map.thingGrid` and `Region.ListerThings` must traverse all entities on those cells during pathing, rendering, click selection, and `GenRadial` / `RegionwiseBFS` searches.
- `WealthWatcher` and `TickManager` iterate spawned things across the map.
- Large-stack merging cannot merge non-stackable items with distinct quality, hit points, stuff, or flags.

Therefore, `ArchoStorage` adopts an **Internal `IThingHolder` Container + Canonical Indexed Catalog (`StorageCatalog`) + Lazy Simulation + On-Demand Extraction** architecture:

1. **Unspawned Internal Containment**:
   - Items hauled into any cell of the building's `SlotGroup` are immediately ingested into an internal `ThingOwner<Thing>` (with `dontTickContents = true`) and despawned from the map grid.
   - Stored items are completely hidden from map rendering, cell tooltips, and `Map.thingGrid`.
2. **Canonical Indexing (`StorageCatalog`)**:
   - `StorageCatalog` maintains a `Dictionary<ItemGroupKey, ItemBucket>` for `$O(1)$` insertion, lookup, and removal, plus a secondary `Dictionary<ThingDef, HashSet<ItemGroupKey>>` index for fast AI/UI queries.
   - **Stackable Items (`def.stackLimit > 1`)**: Merged virtually into a single `Thing` (or `long` quantity) per matching `ItemGroupKey` inside the bucket, bypassing `def.stackLimit` internally and clamping to `[1, def.stackLimit]` when spawned/ejected. 50,000 units of steel occupy 1 object in memory.
   - **Non-Stackable Items (`def.stackLimit == 1`)**: Stored as `Thing` references inside the bucket's list (for exact fidelity of comps/metadata) with zero per-tick updates on non-perishable items.
3. **$O(1)$ Cached Aggregates**:
   - `TotalItemCount` (`long`): sum of all item unit counts, updated incrementally on add/remove. Used directly for refrigeration power calculation.
   - `TotalMarketValue` (`double`): sum of `MarketValue` across all stored items, updated incrementally on add/remove (with optional periodic refresh if global price modifiers change, or exact calculation via `StatDefOf.MarketValue`). Used directly by `WealthWatcher`.
   - `PerishableBuckets`: tracks only buckets containing `CompRottable` or temperature-meltable items so non-perishable items (e.g., 50,000 cloth robes) incur **0 CPU cost** during refrigeration/rot checks.
4. **Thread-Safety & Concurrency Discipline**:
   - While RimWorld's simulation runs on the main thread, `StorageCatalog` guards structural mutations and snapshot generation with a synchronization lock (or immutable read snapshots for UI rendering) so background diagnostic/UI reads cannot observe torn state.

### 3.3.2 `ItemGroupKey` Definition

Items are grouped by type (`ThingDef`) and treated as separate entries whenever any gameplay-relevant attribute differs:
- `ThingDef` (`def`)
- `ThingDef` (`stuffDef`, null if not stuffed)
- `QualityCategory?` (from `CompQuality`)
- `int HitPoints` (when `def.useHitPoints` is true)
- `bool WornByCorpse` (tainted apparel flag)
- `bool Biocoded` / `biocodedPawnId` (from `CompBiocodable`)
- `ThingStyleDef` / `Color?` (from `CompColorable` / style)
- `RotStage` (and quantized or exact rot progress bucket if `CompRottable`)
- `Ingredients` hash/set (for meals with `CompIngredients`, when applicable)
- `InnerThingDef` (if minified or wrapped container)

### 3.3.3 Complexity Summary

| Operation | Time Complexity | Space Complexity | Notes |
|---|---|---|---|
| Ingest item (haul in) | $O(1)$ amortized | $O(1)$ per distinct item, $O(1)$ for stackables | Instant cell clearance |
| Power calculation | $O(1)$ | $O(1)$ | Reads cached `TotalItemCount` |
| Wealth calculation | $O(1)$ | $O(1)$ | Reads cached `TotalMarketValue` |
| AI search by `ThingDef` | $O(1)$ per building | $O(\text{distinct defs})$ | Via `MapComponent_ArchoStorageRegistry` |
| Search Window filter | $O(G)$ | $O(G)$ | $G$ = distinct `ItemGroupKey` groups, virtualized scroll draws only visible rows |
| Load (`ExposeData`) | $O(N)$ | $O(N)$ | Single pass on save load to populate `StorageCatalog` |

### 3.3.4 Multi-Pawn Concurrency (Storing, Searching, Retrieving)

- **Multiple Pawns Storing Simultaneously**:
  - When a Pawn delivers an item to any cell of `Building_ArchoStorage`, `Notify_ReceivedThing` immediately absorbs the item into `StorageCatalog` and `ThingOwner`, leaving the cell empty.
  - Patch `StoreUtility.NoStorageBlockersIn` and `ReservationManager` (or `WorkGiver_HaulGeneral`) for `Building_ArchoStorage` cells so multiple Pawns can simultaneously reserve and haul items to the storage without a single-Pawn cell reservation lock blocking other haulers.
- **Multiple Pawns Searching & Retrieving Simultaneously**:
  - `MapComponent_ArchoStorageRegistry` indexes all active `Building_ArchoStorage` buildings on a map by `ThingDef` and `ThingRequestGroup`.
  - Harmony bridges expose stored items to vanilla searchers (`WorkGiver_DoBill`, `GenClosest.ClosestThingReachable`, `ResourceCounter`, `TradeUtility` when near an Orbital Trade Beacon, and `Dialog_FormCaravan` / `TransferableUtility`).
  - **Virtual Reservations**: When a Pawn reserves items for a job (bill, eating, doctoring, fueling, construction, equipping), `StorageCatalog` records a `VirtualReservation(jobId, pawn, bucketKey, count)` reducing available unreserved count without prematurely spawning items on the map.
  - **On-Demand Extraction**: When the Pawn reaches the storage (`StartCarry` / pickup toil), the exact reserved item/quantity is extracted from `ThingOwner` and placed directly into the Pawn's carry tracker (or spawned at the building's interaction cell). If a job is canceled mid-walk, only the `VirtualReservation` is released—zero floor clutter is left behind.

## 3.4 Power & Refrigeration System

- **Power Consumption Rules**:
  - `RefrigerationSwitch == OFF`: Consumes **0 W**. Storing items itself requires no power.
  - `RefrigerationSwitch == ON`: Consumes **1 W per stored item** (`PowerOutput = -TotalItemCount` W).
- **Power Deficit / Brownout Handling (Anti-Oscillation)**:
  - Refrigeration is **active** (`isRefrigerating == true`) only when:
    1. `RefrigerationSwitch == true`, AND
    2. The building is connected to a `PowerNet`, AND
    3. The `PowerNet` can sustain the required load (`TotalItemCount` W) without total grid consumption exceeding generation (checked via `CompPowerTrader.PowerOn` and `PowerNet` surplus/battery check).
  - **When consumption exceeds generation**:
    - `isRefrigerating` transitions to `false`, `PowerOutput` drops to `0` W (or minimal standby `0` W so the storage does not lock the rest of the colony's grid in a permanent brownout loop), and the building switches to the **OFF** texture.
    - While suspended due to insufficient power, the building periodically (e.g., every `120` ticks) queries its `PowerNet` available generation surplus (`netGeneration - otherConsumption`). Only when available surplus `>= TotalItemCount` W (generation exceeds consumption by enough to power the storage) does `isRefrigerating` transition back to `true` and resume drawing `TotalItemCount` W.
- **Rotting & Melting Mechanics**:
  - **When `isRefrigerating == true`**: Rotting (`CompRottable`) and melting/heat spoilage are completely halted.
  - **When `isRefrigerating == false`**: Rotting and melting start or continue at the ambient temperature of the building's cell/room.
  - **Lazy Delta Simulation**: Track `unrefrigeratedTicks` / `lastTempCheckTick` on `PerishableBuckets`. Whenever refrigeration turns OFF -> ON, on `DeSpawn` (including Uninstall), on `SpawnSetup` (including Reinstall, evaluating elapsed unrefrigerated ticks while minified using ambient temperature if available or safe fallback), or when a perishable item is inspected in the UI or retrieved/extracted, apply the elapsed unrefrigerated rot/melt delta in batch, plus a periodic staggered check (e.g., every `250` ticks) only on `PerishableBuckets` so items that fully rot away are destroyed/handled accurately without per-tick overhead on non-perishables.

## 3.5 Colony Wealth & Resource Integration

- **Wealth Count Switch**:
  - Default: `ON` (`true`).
  - When `ON`: `TotalMarketValue` of all stored items is included in `WealthWatcher.wealthItems` in $O(1)$ time via a Harmony patch on `WealthWatcher.ForceRecount` (preventing vanilla recursive traversal of 50,000 items inside `IThingHolder`—both when spawned on the map and when wrapped inside a `MinifiedThing`—and instead adding `TotalMarketValue` directly).
  - When `OFF`: Stored items are excluded from `WealthWatcher.wealthItems` (contributes `0` wealth), both when spawned and when minified.
  - Toggling the switch triggers `map.wealthWatcher.ForceRecount()` (or marks wealth dirty) so the colony wealth readout updates immediately.
- **Resource Counter**:
  - Harmony patch on `ResourceCounter.UpdateResourceCounts` includes stored `ThingDef` counts from `StorageCatalog` for spawned `Building_ArchoStorage` instances (via `MapComponent_ArchoStorageRegistry`) so colony stockpile totals on the left HUD remain accurate; uninstalled (`MinifiedThing`) instances are excluded until reinstalled.

## 3.6 Command Palette (Gizmos) & Multi-Selection Behavior

In addition to vanilla `Building_Storage` gizmos (Storage filter settings, Copy/Paste settings, Link settings, Uninstall, Deconstruct), `Building_ArchoStorage.GetGizmos()` provides:

1. **Check Contents (`Command_Action`)**:
   - Icon: `UI/Commands/CheckContents`
   - Action: Opens the Search Window (`Dialog_ArchoStorageSearch`). If one building is selected, inspects that building. If multiple `ArchoStorage` buildings are selected, aggregates their contents (retrieving from the owning building).
2. **Wealth Count Switch (`Command_Toggle`)**:
   - Icon: `UI/Commands/WealthCount`
   - Default: `ON` (`true`)
   - Action: Toggles `wealthCountEnabled`.
3. **Refrigeration Switch (`Command_Toggle`)**:
   - Icon: `UI/Commands/Refrigeration`
   - Default: `ON` (`true`)
   - Action: Toggles `refrigerationEnabled`, recalculates power demand, updates `isRefrigerating` and building graphic.
4. **Forbid Switch (`Command_Toggle`)**:
   - Icon: Vanilla forbid icon (`TexCommand.ForbidOff` / `TexCommand.ForbidOn` with toggle state)
   - Default: `ON` (`true`)
   - Action: Toggles `forbidOnRetrieve`.

### Multi-Selection Switch Rules

When multiple `Building_ArchoStorage` objects are selected simultaneously:
- **Mixed-State Display Rule**: For each switch (`Wealth Count`, `Refrigeration`, `Forbid`), if any selected building has a different boolean value from the others, the command button's active state **must evaluate to `false` ("OFF")**. It evaluates to `true` ("ON") only when **all** selected buildings have that switch `ON`.
- **Synchronized Toggle Rule**: Clicking a switch button toggles all selected buildings uniformly to the new target state:
  - If treated as `OFF` (all OFF or mixed), clicking sets **all** selected buildings to `ON` (`true`).
  - If treated as `ON` (all ON), clicking sets **all** selected buildings to `OFF` (`false`).
  - Implementation note: Override `Command_Toggle` grouping (`GroupsWith` / `MergeWith` / custom `Command_ArchoToggle`) so RimWorld invokes the toggle handler once across the full selected set rather than inverting each building independently.

## 3.7 Search Window for Stored Items (`Dialog_ArchoStorageSearch`)

Opening via **Check Contents** displays a modal/resizable RimWorld `Window` containing:

1. **Keyword Search**:
   - Text input field with clear (`X`) button.
   - Matches case-insensitively against item label, `defName`, `stuffDef.label`, and description text.
2. **Category Filter**:
   - Dropdown button listing `All` plus relevant `ThingCategoryDef` categories present in the storage (hierarchical or flat sorted list).
3. **Selectable Item List**:
   - Virtualized scroll list (`ListView` drawing only visible row indices) displaying each `ItemGroupKey` entry:
     - Item icon (`Widgets.ThingIcon`)
     - Item display label (including stuff, quality, HP% when damaged, tainted/biocoded tags)
     - Available quantity (`count`, minus any active `VirtualReservation`s, or total with reserved indicator)
   - Clicking a row selects it and populates the right-hand detail pane.
4. **Item Description**:
   - Scrollable text area showing the selected item's description (`Thing.DescriptionFlavor` / `def.description`).
5. **Item Attribute Summary**:
   - Structured key-value summary of the selected item group:
     - Category, Material/Stuff, Quality, Hit Points (`hp / maxHp`), Market Value (unit & group total), Mass, Tainted/Biocoded flags, Rot stage / time remaining (if perishable), and key combat/apparel/nutrition stats if applicable.
6. **"Show Details" ("i" Info) Button**:
   - Standard `Widgets.InfoCardButton` positioned in the detail header.
   - Opens `Dialog_InfoCard` for the selected representative `Thing`. Enabled only when an item is selected.
7. **Quantity Input Field ("Quantity")**:
   - Numeric integer text input field.
   - **Explicit UI Notice**: Displays a clear label/caption directly adjacent to the field: *"Empty or 0 = retrieve 1 stack"* (localized via `ArchoStorage_Keys.xml`).
   - **Validation & Clamping**:
     - Stackable items (`def.stackLimit > 1`): Accepts `0`..`min(def.stackLimit, availableCount)`. If empty or `0`, resolves to `min(def.stackLimit, availableCount)` (1 stack). Values exceeding `min(def.stackLimit, availableCount)` are clamped to 1 stack max.
     - Non-stackable items (`def.stackLimit == 1`): 1 stack = 1 item. Empty, `0`, or `1` all resolve to `1`.
8. **"Retrieve" Button**:
   - **Enabled condition**: Only when an item is selected from the list (and `availableCount > 0`).
   - **Behavior**:
     - Resolves target quantity `qty` (per Quantity field rules).
     - Extracts `qty` units from the owning `Building_ArchoStorage`'s `ThingOwner` and `StorageCatalog`.
     - Spawns/places the item(s) around the owning storage building (`GenPlace.TryPlaceThing(..., ThingPlaceMode.Near)`).
     - Applies the building's **Forbid Switch**:
       - `Forbid Switch == ON`: calls `thing.SetForbidden(true, false)` (forbidden).
       - `Forbid Switch == OFF`: calls `thing.SetForbidden(false, false)` (allowed).
9. **"Equip" Button**:
   - **Enabled condition**: Only when an item is selected **AND** the item is equippable (`def.IsWeapon` / `CompEquippable` or `def.IsApparel`).
   - **Behavior**:
     - Opens a `FloatMenu` dropdown listing eligible colonists on the map (player-faction colonists capable of equipping/wearing the item, e.g., not downed/dead, and meeting apparel/weapon capability checks such as non-violent check for weapons).
     - Selecting a colonist creates a `VirtualReservation` (or extracts and places near the storage) and issues an ordered `Job` (`JobDefOf.Equip` / `JobDefOf.Wear` or `ArchoStorage_EquipFromStorage`) to that colonist via `pawn.jobs.TryTakeOrderedJob`.
10. **"Equip as Sidearm" Button**:
    - **Enabled condition**: Only when:
      1. An item is selected, **AND**
      2. The item is equippable as a sidearm (`def.IsWeapon` / `CompEquippable` and accepted by Simple Sidearms), **AND**
      3. Either **Simple Sidearms** or **Simple Sidearms - Reworked** is active.
    - **Behavior**:
      - Opens a `FloatMenu` dropdown listing eligible colonists on the map.
      - Selecting a colonist extracts/reserves 1 unit and commands the colonist to equip the item as a sidearm through the `ISidearmBridge` adapter.

---

# 4. Software Architecture & Module Design

## 4.1 SOLID Component Breakdown

| Class / Interface | Responsibility |
|---|---|
| `ArchoStorageMod` | Mod entry point (`Mod`), initializes Harmony patches and optional `ISidearmBridge` detection at startup. |
| `Building_ArchoStorage` | `Building_Storage` + `IThingHolder` subclass; manages `ThingOwner`, `StorageCatalog`, switch states, `ExposeData`, gizmos, cell ingestion (`Notify_ReceivedThing`), `DeSpawn` (preserving contents on Uninstall), and `Destroy` (destroying stored contents on `DestroyMode.Deconstruct`). |
| `StorageCatalog` | Pure/isolated in-memory indexer (`Dictionary<ItemGroupKey, ItemBucket>`); maintains `$O(1)$` `TotalItemCount`, `TotalMarketValue`, `PerishableBuckets`, and `VirtualReservation`s. |
| `ItemGroupKey` | Immutable value-object (`readonly record struct` / `IEquatable<ItemGroupKey>`) capturing `ThingDef`, `Stuff`, `Quality`, `HitPoints`, `Tainted`, `Biocoded`, `Style`, `RotStage`, etc. |
| `RefrigerationController` | Encapsulates power demand calculation (`1W * TotalItemCount`), `PowerNet` surplus hysteresis, `isRefrigerating` state, and lazy delta rot/melt progression. |
| `MapComponent_ArchoStorageRegistry` | Per-map registry mapping `ThingDef` / `ThingRequestGroup` to `Building_ArchoStorage` instances for `$O(1)$` Pawn item discovery. |
| `Dialog_ArchoStorageSearch` | RimWorld `Window` implementing search, category filter, virtualized list, item details/attributes, quantity input, Retrieve, Equip, and Equip as Sidearm actions. |
| `Command_ArchoToggle` | Custom `Command_Toggle` handling multi-selection mixed-state ("treated as OFF") evaluation and synchronized bulk toggle. |
| `ISidearmBridge` / `ReflectionSidearmBridge` | Soft-dependency adapter detecting Simple Sidearms / Simple Sidearms - Reworked via `LoadedModManager` / reflection with no hard DLL dependency. |
| `ArchoStorage/Patches/*` | Focused Harmony patches (`BuildingStatsPatches`, `WealthAndResourcePatches`, `StorageHaulAndSearchPatches`, `TradeAndCaravanPatches`) for hiding `MaxHitPoints` on `ArchoStorage_Core`, `WealthWatcher` (including `MinifiedThing`-wrapped `Building_ArchoStorage`), `ResourceCounter`, `StoreUtility`, `WorkGiver_DoBill`, `GenClosest`, `TradeUtility`, and `TransferableUtility`. |

## 4.2 Serialization (`ExposeData`) Schema

`Building_ArchoStorage.ExposeData()` persists:
- `base.ExposeData()` (position, rotation, `StorageSettings`, etc.; no hit points because `useHitPoints` is `false`)
- `innerContainer` (`Scribe_Deep.Look`)
- `wealthCountEnabled` (`Scribe_Values`, default `true`)
- `refrigerationEnabled` (`Scribe_Values`, default `true`)
- `forbidOnRetrieveEnabled` (`Scribe_Values`, default `true`)
- `isRefrigerating` (`Scribe_Values`, default `true`)
- `lastRotProcessedTick` (`Scribe_Values`, default `0`)

On `Scribe.mode == LoadSaveMode.PostLoadInit`:
- Rebuild `StorageCatalog` from `innerContainer` in a single `$O(N)$` pass (runs regardless of whether the building is spawned or inside a `MinifiedThing`).
- Recompute `TotalItemCount`, `TotalMarketValue`, and `PerishableBuckets`.
- Register with `MapComponent_ArchoStorageRegistry` upon `SpawnSetup` (when placed or reinstalled on a map).

## 4.3 Soft-Dependency Detection for Sidearms

`ReflectionSidearmBridge` checks active mods/assemblies at startup without referencing external DLLs:
- Detects active mod matching known Simple Sidearms / Simple Sidearms - Reworked package IDs or loaded assembly (`SimpleSidearms` / `PeteTimesSix.SimpleSidearms`).
- Resolves the sidearm equip/add-to-memory API via cached reflection delegates (`MethodInfo` / `Func<>` compiled once at startup, zero per-frame reflection overhead).
- If neither mod is active, `IsSidearmModActive` returns `false` and the "Equip as Sidearm" button stays disabled.

---

# 5. Verification, Testing & Acceptance Criteria

## 5.1 Automated Unit Tests (`ArchoStorage.Tests`)

Decouple pure C# domain logic from Unity/RimWorld runtime dependencies so unit tests run headless via `dotnet test`:
- `ItemGroupKeyTests`: Identical items group together; differing quality, stuff, hit points, taint, or biocoding produce distinct keys.
- `StorageCatalogTests`: Add/remove stackable & non-stackable items; verify `$O(1)` `TotalItemCount`, `TotalMarketValue`, `VirtualReservation` clamping, and 50,000-item insertion/query benchmark completes in milliseconds.
- `QuantityResolverTests`: Empty/0 resolves to 1 stack (`min(stackLimit, available)`); non-stackable clamps to 1; values above 1 stack clamp properly.
- `MultiSelectSwitchTests`: Mixed states `[true, false]` evaluate to `false` ("OFF") and toggle all targets to `true`; `[true, true]` evaluates to `true` and toggles all to `false`.
- `RefrigerationControllerTests`: 0W when switch OFF; `1W * N` when ON; brownout suspends refrigeration and prevents oscillation until generation surplus `>= N`.

## 5.2 In-Game Integration & Stress Tests

1. **50,000 Robes Stress Test**: Spawn 50,000 robes into `ArchoStorage_Core`. Verify stable TPS (60 FPS / max speed without stutter), hidden visuals, accurate Search Window scrolling, and `$O(1)` wealth recalculation.
2. **Wall-Mounted Item Test**: Place `ArchoStorage_Core` directly adjacent to wall lamps, switches, and coolers on all 4 rotations; verify Pawns install, uninstall, and repair wall-mounted items without pathing/interaction errors.
3. **Multi-Pawn Concurrency Test**: Assign 10+ Pawns to simultaneously haul items in, cook/craft using stored ingredients, eat stored meals, and equip stored gear; verify zero blocking and zero orphaned floor items on job cancellation.
4. **Power & Refrigeration Test**: Toggle Refrigeration Switch (verify texture change OFF <-> ON, 0W vs 1W/item); induce grid overload (verify refrigeration disables, texture switches to OFF, items begin rotting/melting, and auto-resumes only when generation exceeds demand).
5. **Wealth & Forbid Switches**: Toggle Wealth Count Switch and verify colony wealth graph/readout changes by exact `TotalMarketValue`; toggle Forbid Switch and verify retrieved items spawn forbidden (ON) vs allowed (OFF).
6. **Simple Sidearms Test**: Test with neither installed (button disabled), Simple Sidearms installed (button enabled for weapons, equips as sidearm), and Simple Sidearms - Reworked installed (button enabled for weapons, equips as sidearm).
7. **Uninstall / Reinstall Test**: Store mixed stackable and non-stackable items (and test with 50,000 items), Uninstall `ArchoStorage_Core`, verify no stored items drop on the floor, verify Pawns cannot target the uninstalled storage and TPS/wealth recount stays `$O(1)$`, save/reload while minified, then Reinstall and verify all items, counts, switch states, and storage filters are intact.
8. **Deconstruct Item Destruction Test**: Store items in `ArchoStorage_Core`, designate and complete **Deconstruct** (not Uninstall), and verify all stored items vanish completely (zero stored items dropped on the map, colony wealth and resource counts reflect their removal).
9. **No-HP Building Verification**: Inspect `ArchoStorage_Core` both in the Architect InfoCard and when placed on the map; verify no Hit Points / Max Hit Points stat or health bar appears, pawns cannot repair it, and attacks/explosions/fire deal no damage.

## 5.3 Requirements Traceability Matrix

| Requirement (`requirements.md`) | Spec Section |
|---|---|
| Rotatable textures & Archonexus style, OFF/ON visuals | §2.1, §3.2 |
| Command palette textures (Check, Wealth, Refrigeration, Forbid) | §2.2, §3.6 |
| Research (Ultratech, Complex furniture, 5,520 cost) | §3.1 |
| 2x2 size, wall-mounted item non-obstruction, no HP attribute | §3.2 |
| Uninstall / Reinstall support (preserve contents) | §2.3, §3.2, §3.4, §3.5, §4.2 |
| Deconstruct destroys stored items (not Uninstall) | §3.2, §4.1 |
| Unlimited capacity & 50,000 robes performance | §3.3 |
| Hidden stored items, multi-pawn concurrency | §3.3.1, §3.3.4 |
| Refrigeration (1W/item, brownout disable/resume, rot & melt) | §3.4 |
| Wealth Count Switch (default ON) | §3.5, §3.6 |
| Forbid Switch (default ON) | §3.6, §3.7 |
| Multi-select mixed = OFF & bulk toggle | §3.6 |
| Search Window (all 10 components & rules) | §3.7 |
| Simple Sidearms & Reworked integration | §3.7, §4.3 |
