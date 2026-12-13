using System.Runtime.CompilerServices;
using ArchoStorage.Domain;
using RimWorld;
using Verse;

namespace ArchoStorage.Core
{
  /// <summary>
  /// Manages physical item placement, 4-cell stack balancing, map-cell reconciliation,
  /// visual suppression, and adjacent drop-cell selection for a <see cref="Building_ArchoStorage"/>.
  /// </summary>
  internal static class ArchoStorageCellLayout
  {
    private const int MaxCellsPerBuilding = 4;

    [InlineArray(MaxCellsPerBuilding)]
    private struct CellBuffer4
    {
      private IntVec3 _element0;
    }

    [InlineArray(MaxCellsPerBuilding)]
    private struct ThingSlotBuffer4
    {
      private Thing? _element0;
    }

    [InlineArray(MaxCellsPerBuilding)]
    private struct ThingBuffer4
    {
      private Thing _element0;
    }

    [InlineArray(MaxCellsPerBuilding)]
    private struct IntSlotBuffer4
    {
      private int _element0;
    }

    /// <summary>
    /// Returns true if <paramref name="t"/> is an eligible item for storage inside
    /// <paramref name="owner"/> (rejecting destroyed things, non-items, and nested ArchoStorage cores).
    /// </summary>
    public static bool IsStorableCandidate(Building_ArchoStorage owner, Thing? t)
    {
      bool isNullOrDestroyed = t == null || t.Destroyed;
      bool isSameAsOwner = ReferenceEquals(t, owner);
      bool isItemCategory = !isNullOrDestroyed && t!.def?.category == ThingCategory.Item;

      // Reject ArchoStorage cores (including minified ones) to prevent nested storage recursion.
      bool isArcho = !isNullOrDestroyed
        && isItemCategory
        && (t is Building_ArchoStorage || t!.GetInnerIfMinified() is Building_ArchoStorage);

      return StorageOwnershipPolicy.IsStorableItemCandidate(
        isNullOrDestroyed,
        isSameAsOwner,
        isItemCategory,
        isArcho);
    }

    /// <summary>
    /// Fills <paramref name="destination"/> with all in-bounds footprint cells occupied by <paramref name="owner"/>.
    /// </summary>
    private static int FillStorageCells(Building_ArchoStorage owner, Map map, Span<IntVec3> destination)
    {
      int count = 0;
      foreach (IntVec3 cell in owner.OccupiedRect())
      {
        if (cell.InBounds(map) && count < destination.Length)
        {
          destination[count++] = cell;
        }
      }

      return count;
    }

    /// <summary>
    /// Collects all storable items currently resting on <paramref name="owner"/>'s footprint cells.
    /// </summary>
    public static List<Thing> CollectAllItemsOnCells(Building_ArchoStorage owner, Map map)
    {
      var items = new List<Thing>();
      foreach (IntVec3 cell in owner.OccupiedRect())
      {
        if (!cell.InBounds(map))
        {
          continue;
        }

        List<Thing> thingsAt = map.thingGrid.ThingsListAt(cell);
        for (int i = 0; i < thingsAt.Count; i++)
        {
          Thing t = thingsAt[i];
          if (IsStorableCandidate(owner, t))
          {
            items.Add(t);
          }
        }
      }

      return items;
    }

    /// <summary>
    /// Scans all items on <paramref name="owner"/>'s cells, normalizes stackable items to
    /// at most one stack per footprint cell per <see cref="ItemGroupKey"/>, distributes oversized
    /// single-cell stacks across empty cells, hides visuals, and rebuilds <paramref name="catalog"/>.
    /// </summary>
    public static void ReconcileStateFromMapCells(
      Building_ArchoStorage owner,
      StorageCatalog<Thing> catalog,
      Map map)
    {
      CellRect rect = owner.OccupiedRect();
      CellBuffer4 cellBuffer = default;
      Span<IntVec3> cellSpan = rect.Area <= MaxCellsPerBuilding
        ? cellBuffer
        : new IntVec3[rect.Area];
      int cellCount = FillStorageCells(owner, map, cellSpan);
      if (cellCount == 0)
      {
        catalog.Clear();
        return;
      }

      ReadOnlySpan<IntVec3> cells = cellSpan[..cellCount];
      List<Thing> allCellItems = CollectAllItemsOnCells(owner, map);
      var entries = new List<(Thing Item, ItemGroupKey Key, bool IsPerishable)>(allCellItems.Count);
      var perKeyCellStacks = new Dictionary<ItemGroupKey, Thing?[]>();

      for (int i = 0; i < allCellItems.Count; i++)
      {
        Thing item = allCellItems[i];
        if (item == null || item.Destroyed || item.stackCount <= 0)
        {
          continue;
        }

        ItemGroupKey key = ItemGroupKeyFactory.Create(item);
        bool isPerishable = ItemGroupKeyFactory.IsPerishable(item);

        if (item.def.stackLimit <= 1)
        {
          HideItemVisualsOnMap(item, map, dirtyMapMesh: false);
          entries.Add((item, key, isPerishable));
          continue;
        }

        if (!perKeyCellStacks.TryGetValue(key, out Thing?[]? slots))
        {
          slots = new Thing?[cells.Length];
          perKeyCellStacks.Add(key, slots);
        }

        int cellIdx = FindCellIndex(cells, item.Position);
        if (cellIdx >= 0 && slots[cellIdx] == null)
        {
          slots[cellIdx] = item;
          HideItemVisualsOnMap(item, map, dirtyMapMesh: false);
          entries.Add((item, key, isPerishable));
          continue;
        }

        // Duplicate stackable of same key on same cell or outside slots: find empty slot or merge.
        int emptyIdx = FindFirstNullIndex(slots);
        if (emptyIdx >= 0)
        {
          MoveThingToCell(item, cells[emptyIdx], map);
          slots[emptyIdx] = item;
          HideItemVisualsOnMap(item, map, dirtyMapMesh: false);
          entries.Add((item, key, isPerishable));
        }
        else
        {
          Thing? target = FindSmallestStackable(slots, exclude: item);
          if (ArchoStorageStackUtility.TrySafeAbsorbStack(target, item))
          {
            continue;
          }

          HideItemVisualsOnMap(item, map, dirtyMapMesh: false);
          entries.Add((item, key, isPerishable));
        }
      }

      // If any stackable key has an oversized stack and unoccupied cells (e.g., partial migration),
      // split evenly across up to 4 cells.
      IntSlotBuffer4 targetSlotBuffer = default;
      Span<int> targetSlotSpan = cells.Length <= MaxCellsPerBuilding
        ? targetSlotBuffer
        : new int[cells.Length];

      foreach (KeyValuePair<ItemGroupKey, Thing?[]> kvp in perKeyCellStacks)
      {
        Thing?[] slots = kvp.Value;
        if (CountNullSlots(slots) == 0)
        {
          continue;
        }

        Thing? sole = FindSingleNonNull(slots, out int soleIdx);
        if (sole != null && sole.stackCount > sole.def.stackLimit && sole.stackCount >= 2)
        {
          bool isPerishable = ItemGroupKeyFactory.IsPerishable(sole);
          int targetCount = CollectAvailableSlotIndices(slots, soleIdx, targetSlotSpan);
          SplitOversizedStackAcrossSlots(
            sole,
            cells,
            targetSlotSpan[..targetCount],
            map,
            onSplitCreated: (split, slotIdx) =>
            {
              slots[slotIdx] = split;
              entries.Add((split, kvp.Key, isPerishable));
            },
            dirtyMapMesh: false);
        }
      }

      if (allCellItems.Count > 0 && map.mapDrawer != null)
      {
        for (int i = 0; i < cells.Length; i++)
        {
          map.mapDrawer.MapMeshDirty(cells[i], MapMeshFlagDefOf.Things);
        }
      }

      catalog.RebuildPreservingReservations(entries, allowMerge: false);
    }

    /// <summary>
    /// Places or merges <paramref name="incoming"/> onto <paramref name="owner"/>'s 4 map cells,
    /// distributing oversized stackables across empty cells or absorbing into the smallest existing stack.
    /// Uses stack-allocated inline buffers for standard 2x2 footprints to avoid heap allocations.
    /// </summary>
    public static void PlaceOrMergeOnCells(
      Building_ArchoStorage owner,
      StorageCatalog<Thing> catalog,
      Thing incoming,
      ItemGroupKey key,
      bool isPerishable,
      Map map)
    {
      CellRect rect = owner.OccupiedRect();
      CellBuffer4 cellBuffer = default;
      Span<IntVec3> cellSpan = rect.Area <= MaxCellsPerBuilding
        ? cellBuffer
        : new IntVec3[rect.Area];
      int cellCount = FillStorageCells(owner, map, cellSpan);
      if (cellCount == 0)
      {
        return;
      }

      ReadOnlySpan<IntVec3> cells = cellSpan[..cellCount];

      if (incoming.def.stackLimit <= 1)
      {
        if (!incoming.Spawned || FindCellIndex(cells, incoming.Position) < 0)
        {
          IntVec3 targetCell = FindLeastCrowdedCell(cells, map);
          MoveThingToCell(incoming, targetCell, map);
        }

        HideItemVisualsOnMap(incoming, map);
        catalog.RegisterPlacedItem(incoming, key, isPerishable);
        return;
      }

      // Collect existing stacks of the same ItemGroupKey on our cells without heap allocation in the common 4-cell case.
      ThingSlotBuffer4 slotBuffer = default;
      Span<Thing?> slots = cells.Length <= MaxCellsPerBuilding
        ? ((Span<Thing?>)slotBuffer)[..cells.Length]
        : new Thing?[cells.Length];

      ThingBuffer4 existingBuffer = default;
      int incomingSlotIdx = -1;
      if (catalog.TryCopyBucketItems(key, existingBuffer, out int copiedCount))
      {
        Span<Thing> existingSpan = ((Span<Thing>)existingBuffer)[..copiedCount];
        for (int i = 0; i < existingSpan.Length; i++)
        {
          MapExistingStackToSlot(existingSpan[i], incoming, cells, slots, ref incomingSlotIdx);
        }
      }
      else
      {
        IReadOnlyList<Thing> existing = catalog.GetBucketItems(key);
        for (int i = 0; i < existing.Count; i++)
        {
          MapExistingStackToSlot(existing[i], incoming, cells, slots, ref incomingSlotIdx);
        }
      }

      // Incoming is already placed in one of this core's cell slots for this key.
      if (incomingSlotIdx >= 0)
      {
        if (incoming.stackCount > incoming.def.stackLimit && CountNullSlots(slots) > 0)
        {
          DistributeLargeStackIntoEmptySlots(catalog, incoming, key, isPerishable, cells, slots, incomingSlotIdx, map);
          return;
        }

        HideItemVisualsOnMap(incoming, map);
        return;
      }

      if (incoming.Spawned)
      {
        int currentIdx = FindCellIndex(cells, incoming.Position);
        if (currentIdx >= 0 && slots[currentIdx] == null)
        {
          if (incoming.stackCount > incoming.def.stackLimit && CountNullSlots(slots) > 1)
          {
            DistributeLargeStackIntoEmptySlots(catalog, incoming, key, isPerishable, cells, slots, currentIdx, map);
            return;
          }

          HideItemVisualsOnMap(incoming, map);
          catalog.RegisterPlacedItem(incoming, key, isPerishable);
          return;
        }
      }

      // Incoming is either unspawned or landed on a cell already occupied by the same ItemGroupKey.
      int emptyIdx = FindFirstNullIndex(slots);
      if (emptyIdx >= 0)
      {
        if (incoming.stackCount > incoming.def.stackLimit && CountNullSlots(slots) > 1)
        {
          DistributeLargeStackIntoEmptySlots(catalog, incoming, key, isPerishable, cells, slots, occupiedSlotIdx: -1, map);
          return;
        }

        MoveThingToCell(incoming, cells[emptyIdx], map);
        HideItemVisualsOnMap(incoming, map);
        catalog.RegisterPlacedItem(incoming, key, isPerishable);
        return;
      }

      // All 4 cells already hold a stack of this key: absorb into the smallest stack beyond stackLimit.
      Thing? smallest = FindSmallestStackable(slots, exclude: incoming);
      if (ArchoStorageStackUtility.TrySafeAbsorbStack(smallest, incoming))
      {
        HideItemVisualsOnMap(smallest!, map);
        return;
      }

      // Fallback if external comps disallow stacking: keep on cell.
      if (!incoming.Spawned || FindCellIndex(cells, incoming.Position) < 0)
      {
        MoveThingToCell(incoming, cells[0], map);
      }

      HideItemVisualsOnMap(incoming, map);
      catalog.RegisterPlacedItem(incoming, key, isPerishable);
    }

    /// <summary>
    /// Finds the best adjacent cell outside <paramref name="ownRect"/> and any other
    /// <see cref="Building_ArchoStorage"/> footprint for placing retrieved items.
    /// </summary>
    public static IntVec3? FindAdjacentOutsideCell(
      Building_ArchoStorage owner,
      CellRect ownRect,
      Map map,
      MapComponent_ArchoStorageRegistry? registry)
    {
      IntVec3? fallbackStandable = null;
      IntVec3? fallbackWalkable = null;

      foreach (IntVec3 adj in GenAdj.CellsAdjacent8Way(owner))
      {
        if (!adj.InBounds(map) || ownRect.Contains(adj))
        {
          continue;
        }

        if (registry != null && registry.TryGetStorageAtCell(adj) != null)
        {
          continue;
        }

        if (adj.Standable(map))
        {
          if (adj.GetSlotGroup(map) == null)
          {
            return adj;
          }

          fallbackStandable ??= adj;
        }
        else if (fallbackWalkable == null && adj.Walkable(map))
        {
          fallbackWalkable = adj;
        }
      }

      return fallbackStandable ?? fallbackWalkable;
    }

    private static void MapExistingStackToSlot(
      Thing? existing,
      Thing incoming,
      ReadOnlySpan<IntVec3> cells,
      Span<Thing?> slots,
      ref int incomingSlotIdx)
    {
      if (existing == null || existing.Destroyed || !existing.Spawned || existing.stackCount <= 0)
      {
        return;
      }

      int idx = FindCellIndex(cells, existing.Position);
      if (ReferenceEquals(existing, incoming))
      {
        incomingSlotIdx = idx;
      }

      if (idx >= 0 && slots[idx] == null)
      {
        slots[idx] = existing;
      }
    }

    private static void DistributeLargeStackIntoEmptySlots(
      StorageCatalog<Thing> catalog,
      Thing largeStack,
      ItemGroupKey key,
      bool isPerishable,
      ReadOnlySpan<IntVec3> cells,
      ReadOnlySpan<Thing?> slots,
      int occupiedSlotIdx,
      Map map)
    {
      IntSlotBuffer4 emptyIndexBuffer = default;
      Span<int> emptyIndexSpan = slots.Length <= MaxCellsPerBuilding
        ? emptyIndexBuffer
        : new int[slots.Length];
      int emptyCount = CollectAvailableSlotIndices(slots, occupiedSlotIdx, emptyIndexSpan);
      ReadOnlySpan<int> emptyCellIndices = emptyIndexSpan[..emptyCount];

      if (emptyCellIndices.Length <= 1)
      {
        IntVec3 dest = emptyCellIndices.Length == 1 ? cells[emptyCellIndices[0]] : cells[0];
        MoveThingToCell(largeStack, dest, map);
        HideItemVisualsOnMap(largeStack, map);
        catalog.RegisterPlacedItem(largeStack, key, isPerishable);
        return;
      }

      IntVec3 primaryCell = cells[emptyCellIndices[0]];
      if (!largeStack.Spawned || largeStack.Position != primaryCell)
      {
        MoveThingToCell(largeStack, primaryCell, map);
      }

      SplitOversizedStackAcrossSlots(
        largeStack,
        cells,
        emptyCellIndices,
        map,
        onSplitCreated: (chunk, _) => catalog.RegisterPlacedItem(chunk, key, isPerishable));

      HideItemVisualsOnMap(largeStack, map);
      catalog.RegisterPlacedItem(largeStack, key, isPerishable);
    }

    private static void SplitOversizedStackAcrossSlots(
      Thing primaryStack,
      ReadOnlySpan<IntVec3> cells,
      ReadOnlySpan<int> targetSlotIndices,
      Map map,
      Action<Thing, int> onSplitCreated,
      bool dirtyMapMesh = true)
    {
      IntSlotBuffer4 partsBuffer = default;
      Span<int> partsSpan = targetSlotIndices.Length <= MaxCellsPerBuilding
        ? ((Span<int>)partsBuffer)[..targetSlotIndices.Length]
        : new int[targetSlotIndices.Length];
      int partCount = StorageCatalog<Thing>.FillEvenCellCounts(primaryStack.stackCount, partsSpan);
      for (int i = 1; i < partCount; i++)
      {
        int slotIdx = targetSlotIndices[i];
        Thing chunk = primaryStack.SplitOff(partsSpan[i]);
        GenSpawn.Spawn(chunk, cells[slotIdx], map, Rot4.North, WipeMode.Vanish);
        HideItemVisualsOnMap(chunk, map, dirtyMapMesh);
        onSplitCreated(chunk, slotIdx);
      }
    }

    private static int CollectAvailableSlotIndices(
      ReadOnlySpan<Thing?> slots,
      int primarySlotIdx,
      Span<int> destination)
    {
      int count = 0;
      if (primarySlotIdx >= 0 && count < destination.Length)
      {
        destination[count++] = primarySlotIdx;
      }

      for (int i = 0; i < slots.Length && count < destination.Length; i++)
      {
        if (i != primarySlotIdx && slots[i] == null)
        {
          destination[count++] = i;
        }
      }

      return count;
    }

    private static void HideItemVisualsOnMap(Thing item, Map map, bool dirtyMapMesh = true)
    {
      map.dynamicDrawManager?.DeRegisterDrawable(item);
      map.overlayDrawer?.DisposeHandle(item);
      map.tooltipGiverList?.Notify_ThingDespawned(item);
      if (dirtyMapMesh)
      {
        item.DirtyMapMesh(map);
      }
    }

    private static void MoveThingToCell(Thing item, IntVec3 targetCell, Map map)
    {
      if (item.Spawned)
      {
        if (item.Position == targetCell && item.Map == map)
        {
          return;
        }

        item.DeSpawn(DestroyMode.Vanish);
      }

      GenSpawn.Spawn(item, targetCell, map, Rot4.North, WipeMode.Vanish);
    }

    private static IntVec3 FindLeastCrowdedCell(ReadOnlySpan<IntVec3> cells, Map map)
    {
      IntVec3 best = cells[0];
      int bestCount = int.MaxValue;
      for (int i = 0; i < cells.Length; i++)
      {
        int count = map.thingGrid.ThingsListAt(cells[i]).Count;
        if (count < bestCount)
        {
          bestCount = count;
          best = cells[i];
        }
      }

      return best;
    }

    private static int FindCellIndex(ReadOnlySpan<IntVec3> cells, IntVec3 pos)
    {
      for (int i = 0; i < cells.Length; i++)
      {
        if (cells[i] == pos)
        {
          return i;
        }
      }

      return -1;
    }

    private static int FindFirstNullIndex(ReadOnlySpan<Thing?> slots)
    {
      for (int i = 0; i < slots.Length; i++)
      {
        if (slots[i] == null)
        {
          return i;
        }
      }

      return -1;
    }

    private static int CountNullSlots(ReadOnlySpan<Thing?> slots)
    {
      int count = 0;
      for (int i = 0; i < slots.Length; i++)
      {
        if (slots[i] == null)
        {
          count++;
        }
      }

      return count;
    }

    private static Thing? FindSingleNonNull(ReadOnlySpan<Thing?> slots, out int index)
    {
      Thing? found = null;
      index = -1;
      for (int i = 0; i < slots.Length; i++)
      {
        if (slots[i] != null)
        {
          if (found != null)
          {
            index = -1;
            return null;
          }

          found = slots[i];
          index = i;
        }
      }

      return found;
    }

    private static Thing? FindSmallestStackable(ReadOnlySpan<Thing?> slots, Thing? exclude)
    {
      Thing? best = null;
      int bestCount = int.MaxValue;
      for (int i = 0; i < slots.Length; i++)
      {
        Thing? candidate = slots[i];
        if (candidate != null
          && !candidate.Destroyed
          && !ReferenceEquals(candidate, exclude)
          && candidate.stackCount < bestCount)
        {
          bestCount = candidate.stackCount;
          best = candidate;
        }
      }

      return best;
    }
  }
}
