using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using ArchoStorage.Domain;
using RimWorld;
using Verse;

namespace ArchoStorage.Core
{
  /// <summary>
  /// Per-map registry tracking all spawned <see cref="Building_ArchoStorage"/> cores
  /// for fast O(1)/O(K) item discovery, wealth computation, and resource counting.
  /// </summary>
  public sealed class MapComponent_ArchoStorageRegistry : MapComponent
  {
    private static readonly ConditionalWeakTable<Map, MapComponent_ArchoStorageRegistry> MapCache = new();

    private readonly object _syncRoot = new();
    private readonly HashSet<Building_ArchoStorage> _buildings = new();
    private Building_ArchoStorage?[]? _storageByCell;
    private volatile int _spawnedBuildingCount;

    /// <summary>
    /// Initializes a new <see cref="MapComponent_ArchoStorageRegistry"/> for <paramref name="map"/>.
    /// </summary>
    public MapComponent_ArchoStorageRegistry(Map map) : base(map)
    {
      if (map != null)
      {
        MapCache.AddOrUpdate(map, this);
      }
    }

    /// <summary>True if at least one spawned ArchoStorage core is currently registered on this map.</summary>
    public bool HasSpawnedBuildings => _spawnedBuildingCount > 0;

    /// <inheritdoc />
    public override void FinalizeInit()
    {
      base.FinalizeInit();
      List<Building_ArchoStorage> buildings = GetSpawnedBuildings();
      for (int i = 0; i < buildings.Count; i++)
      {
        buildings[i].OnMapLoadFinalized();
      }
    }

    /// <summary>
    /// Gets or creates the registry component for <paramref name="map"/>.
    /// </summary>
    public static MapComponent_ArchoStorageRegistry? GetForMap(Map? map)
    {
      if (map == null)
      {
        return null;
      }

      if (MapCache.TryGetValue(map, out MapComponent_ArchoStorageRegistry? cached))
      {
        return cached;
      }

      MapComponent_ArchoStorageRegistry? comp = map.GetComponent<MapComponent_ArchoStorageRegistry>();
      if (comp == null)
      {
        comp = new MapComponent_ArchoStorageRegistry(map);
        map.components.Add(comp);
      }
      else
      {
        MapCache.AddOrUpdate(map, comp);
      }

      return comp;
    }

    /// <summary>
    /// Looks up the spawned <see cref="Building_ArchoStorage"/> occupying <paramref name="cell"/>
    /// on <paramref name="map"/> in O(1) lock-free array lookup.
    /// </summary>
    public static Building_ArchoStorage? TryGetStorageAt(Map? map, IntVec3 cell)
    {
      if (map == null || !cell.IsValid)
      {
        return null;
      }

      MapComponent_ArchoStorageRegistry? registry = GetForMap(map);
      return registry?.TryGetStorageAtCell(cell);
    }

    /// <summary>
    /// Looks up the spawned <see cref="Building_ArchoStorage"/> occupying <paramref name="cell"/>
    /// on this map in O(1) lock-free array lookup.
    /// </summary>
    public Building_ArchoStorage? TryGetStorageAtCell(IntVec3 cell)
    {
      if (_spawnedBuildingCount == 0 || !cell.IsValid)
      {
        return null;
      }

      Building_ArchoStorage?[]? grid = _storageByCell;
      if (grid == null || map?.cellIndices == null)
      {
        return null;
      }

      int idx = map.cellIndices.CellToIndex(cell);
      return (uint)idx < (uint)grid.Length ? grid[idx] : null;
    }

    /// <summary>
    /// Returns true if <paramref name="thing"/> is a spawned item currently resting
    /// inside any spawned <see cref="Building_ArchoStorage"/> footprint on its map.
    /// </summary>
    public static bool IsStoredItem(Thing? thing)
    {
      if (thing == null || !thing.Spawned || thing.Destroyed || thing.def.category != ThingCategory.Item)
      {
        return false;
      }

      return TryGetStorageAt(thing.Map, thing.Position) != null;
    }

    /// <summary>
    /// Resolves the <see cref="Building_ArchoStorage"/> owning <paramref name="thing"/>,
    /// whether spawned on the storage cells or temporarily held inside the minified inner container.
    /// </summary>
    public static bool TryGetOwningStorage(
      Thing? thing,
      Map? mapHint,
      out Building_ArchoStorage? storage)
    {
      storage = null;
      if (thing == null || thing.Destroyed)
      {
        return false;
      }

      if (thing.Spawned)
      {
        Map? targetMap = thing.Map ?? mapHint;
        storage = TryGetStorageAt(targetMap, thing.Position);
        return storage != null && storage.Spawned && !storage.Destroyed;
      }

      if (thing.ParentHolder is Building_ArchoStorage holder && holder.Spawned && !holder.Destroyed)
      {
        storage = holder;
        return true;
      }

      return false;
    }

    /// <summary>
    /// Registers a spawned <see cref="Building_ArchoStorage"/> on this map.
    /// </summary>
    public void Register(Building_ArchoStorage building)
    {
      if (building == null)
      {
        return;
      }

      lock (_syncRoot)
      {
        _buildings.Add(building);
        _spawnedBuildingCount = _buildings.Count;
        SetBuildingCellsUnlocked(building, building);
      }
    }

    /// <summary>
    /// Unregisters a despawned or destroyed <see cref="Building_ArchoStorage"/>.
    /// </summary>
    public void Unregister(Building_ArchoStorage building)
    {
      if (building == null)
      {
        return;
      }

      lock (_syncRoot)
      {
        _buildings.Remove(building);
        _spawnedBuildingCount = _buildings.Count;
        SetBuildingCellsUnlocked(building, null, onlyIfOwnedBy: building);
      }
    }

    private void SetBuildingCellsUnlocked(
      Building_ArchoStorage building,
      Building_ArchoStorage? value,
      Building_ArchoStorage? onlyIfOwnedBy = null)
    {
      if (map?.cellIndices == null)
      {
        return;
      }

      int totalCells = map.cellIndices.NumGridCells;
      if (totalCells <= 0)
      {
        return;
      }

      if (_storageByCell == null || _storageByCell.Length != totalCells)
      {
        if (value == null)
        {
          return;
        }

        _storageByCell = new Building_ArchoStorage?[totalCells];
      }

      foreach (IntVec3 cell in building.OccupiedRect())
      {
        if (!cell.InBounds(map))
        {
          continue;
        }

        int idx = map.cellIndices.CellToIndex(cell);
        if ((uint)idx < (uint)_storageByCell.Length)
        {
          if (onlyIfOwnedBy == null || ReferenceEquals(_storageByCell[idx], onlyIfOwnedBy))
          {
            _storageByCell[idx] = value;
          }
        }
      }
    }

    /// <summary>
    /// Returns a snapshot list of all currently spawned ArchoStorage buildings on this map.
    /// </summary>
    public List<Building_ArchoStorage> GetSpawnedBuildings()
    {
      lock (_syncRoot)
      {
        var list = new List<Building_ArchoStorage>(_buildings.Count);
        foreach (Building_ArchoStorage b in _buildings)
        {
          if (b != null && b.Spawned && !b.Destroyed)
          {
            list.Add(b);
          }
        }

        return list;
      }
    }

    /// <summary>
    /// Computes the total market value of all spawned ArchoStorage buildings
    /// that currently have their Wealth Count switch enabled, in O(B) time
    /// where B is the number of ArchoStorage buildings on the map.
    /// </summary>
    public float GetTotalSpawnedTrackedWealth()
    {
      double total = 0d;
      List<Building_ArchoStorage> buildings = GetSpawnedBuildings();
      for (int i = 0; i < buildings.Count; i++)
      {
        Building_ArchoStorage b = buildings[i];
        if (b.WealthCountEnabled)
        {
          total += b.Catalog.TotalMarketValue;
        }
      }

      return total > float.MaxValue ? float.MaxValue : (float)total;
    }
  }
}
