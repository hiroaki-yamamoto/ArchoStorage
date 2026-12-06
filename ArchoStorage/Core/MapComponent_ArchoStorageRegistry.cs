using System.Runtime.CompilerServices;
using ArchoStorage.Domain;
using Verse;

namespace ArchoStorage.Core
{
  /// <summary>
  /// Per-map registry tracking all spawned <see cref="Building_ArchoStorage"/> cores
  /// for fast lock-free O(1) cell lookup, wealth computation, and job reservation release.
  /// </summary>
  public sealed class MapComponent_ArchoStorageRegistry : MapComponent
  {
    private static readonly ConditionalWeakTable<Map, MapComponent_ArchoStorageRegistry> MapCache = new();
    private static readonly object MapAttachLock = new();

    private readonly object _syncRoot = new();
    private readonly HashSet<Building_ArchoStorage> _buildings = new();
    private readonly MapAccountingCoordinator _accounting = new();
    private volatile Building_ArchoStorage?[]? _storageByCell;
    private volatile Building_ArchoStorage[] _spawnedSnapshot = Array.Empty<Building_ArchoStorage>();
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
      IReadOnlyList<Building_ArchoStorage> buildings = GetSpawnedBuildingsSnapshot();
      for (int i = 0; i < buildings.Count; i++)
      {
        Building_ArchoStorage b = buildings[i];
        if (b != null && b.Spawned && !b.Destroyed)
        {
          b.OnMapLoadFinalized();
        }
      }
    }

    /// <inheritdoc />
    public override void MapComponentTick()
    {
      base.MapComponentTick();

      if (!_accounting.HasPendingUpdates || map == null || Current.ProgramState != ProgramState.Playing)
      {
        return;
      }

      int currentTick = Find.TickManager?.TicksGame ?? 0;
      AccountingFlushRequest flush = _accounting.ConsumeReadyFlushes(currentTick);
      if (flush.FlushWealth && map.wealthWatcher != null)
      {
        map.wealthWatcher.ForceRecount(allowDuringInit: false);
      }

      if (flush.FlushResourceCounts)
      {
        map.resourceCounter?.UpdateResourceCounts();
      }
    }

    /// <summary>
    /// Schedules a batched, cooldown-debounced wealth and/or resource-count refresh.
    /// </summary>
    public void RequestDeferredAccounting(bool wealth, bool resourceCounts)
    {
      _accounting.RequestDeferred(wealth, resourceCounts);
    }

    /// <summary>
    /// Records that an immediate wealth and/or resource-count refresh was already executed.
    /// </summary>
    public void RecordImmediateAccountingFlush(bool wealth, bool resourceCounts)
    {
      _accounting.RecordImmediateFlush(Find.TickManager?.TicksGame ?? 0, wealth, resourceCounts);
    }

    /// <summary>
    /// Looks up an existing registry component for <paramref name="map"/> without mutating
    /// <see cref="Map.components"/> or taking attachment locks on read-only hot paths.
    /// </summary>
    public static MapComponent_ArchoStorageRegistry? TryGetExistingForMap(Map? map)
    {
      if (map == null)
      {
        return null;
      }

      if (MapCache.TryGetValue(map, out MapComponent_ArchoStorageRegistry? cached))
      {
        return cached;
      }

      List<MapComponent>? components = map.components;
      if (components != null)
      {
        for (int i = 0; i < components.Count; i++)
        {
          if (components[i] is MapComponent_ArchoStorageRegistry existing)
          {
            MapCache.AddOrUpdate(map, existing);
            return existing;
          }
        }
      }

      return null;
    }

    /// <summary>
    /// Gets or creates the registry component for <paramref name="map"/> in a thread-safe manner.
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

      lock (MapAttachLock)
      {
        if (MapCache.TryGetValue(map, out cached))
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
    }

    /// <summary>
    /// Looks up the spawned <see cref="Building_ArchoStorage"/> occupying <paramref name="cell"/>
    /// on <paramref name="map"/> in O(1) lock-free array lookup without mutating map state.
    /// </summary>
    public static Building_ArchoStorage? TryGetStorageAt(Map? map, IntVec3 cell)
    {
      if (map == null || !cell.IsValid)
      {
        return null;
      }

      MapComponent_ArchoStorageRegistry? registry = TryGetExistingForMap(map);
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
      return (uint)idx < (uint)grid.Length ? Volatile.Read(ref grid[idx]) : null;
    }

    /// <summary>
    /// Returns true if <paramref name="thing"/> is a spawned item currently resting
    /// inside any spawned <see cref="Building_ArchoStorage"/> footprint on its map.
    /// </summary>
    public static bool IsStoredItem(Thing? thing)
    {
      if (thing == null || !thing.Spawned || thing.Destroyed || thing.def?.category != ThingCategory.Item)
      {
        return false;
      }

      Building_ArchoStorage? storage = TryGetStorageAt(thing.Map, thing.Position);
      return storage != null && ArchoStorageCellLayout.IsStorableCandidate(storage, thing);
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
      if (thing == null || thing.Destroyed || thing.def?.category != ThingCategory.Item)
      {
        return false;
      }

      if (thing.Spawned)
      {
        Map? targetMap = thing.Map ?? mapHint;
        Building_ArchoStorage? candidate = TryGetStorageAt(targetMap, thing.Position);
        if (candidate != null
          && candidate.Spawned
          && !candidate.Destroyed
          && ArchoStorageCellLayout.IsStorableCandidate(candidate, thing))
        {
          storage = candidate;
          return true;
        }

        return false;
      }

      if (thing.ParentHolder is Building_ArchoStorage holder
        && holder.Spawned
        && !holder.Destroyed
        && ArchoStorageCellLayout.IsStorableCandidate(holder, thing))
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
        SetBuildingCellsUnlocked(building, building);
        RebuildSnapshotUnlocked();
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
        SetBuildingCellsUnlocked(building, null, onlyIfOwnedBy: building);
        RebuildSnapshotUnlocked();
      }
    }

    /// <summary>
    /// Returns a lock-free, zero-allocation immutable snapshot of all registered
    /// ArchoStorage buildings on this map.
    /// </summary>
    public IReadOnlyList<Building_ArchoStorage> GetSpawnedBuildingsSnapshot() => _spawnedSnapshot;

    /// <summary>
    /// Returns a newly copied list of all currently spawned ArchoStorage buildings on this map.
    /// </summary>
    public List<Building_ArchoStorage> GetSpawnedBuildings()
    {
      Building_ArchoStorage[] snapshot = _spawnedSnapshot;
      var list = new List<Building_ArchoStorage>(snapshot.Length);
      for (int i = 0; i < snapshot.Length; i++)
      {
        Building_ArchoStorage b = snapshot[i];
        if (b != null && b.Spawned && !b.Destroyed)
        {
          list.Add(b);
        }
      }

      return list;
    }

    /// <summary>
    /// Computes the total market value of all spawned ArchoStorage buildings
    /// that currently have their Wealth Count switch enabled, in O(B) lock-free time
    /// where B is the number of ArchoStorage buildings on the map.
    /// </summary>
    public float GetTotalSpawnedTrackedWealth()
    {
      double total = 0d;
      Building_ArchoStorage[] snapshot = _spawnedSnapshot;
      for (int i = 0; i < snapshot.Length; i++)
      {
        Building_ArchoStorage b = snapshot[i];
        if (b != null && b.Spawned && !b.Destroyed && b.WealthCountEnabled)
        {
          total += b.Catalog.TotalMarketValue;
        }
      }

      return total > float.MaxValue ? float.MaxValue : (float)total;
    }

    /// <summary>
    /// Computes the total market value of all spawned, unfogged ArchoStorage buildings
    /// that currently have their Wealth Count switch disabled, in O(B) lock-free time
    /// so their stored item values can be subtracted from RimWorld's vanilla wealth total.
    /// </summary>
    public double GetTotalSpawnedExcludedWealth()
    {
      double total = 0d;
      Building_ArchoStorage[] snapshot = _spawnedSnapshot;
      for (int i = 0; i < snapshot.Length; i++)
      {
        Building_ArchoStorage b = snapshot[i];
        if (b != null
          && b.Spawned
          && !b.Destroyed
          && !b.WealthCountEnabled
          && (map?.fogGrid == null || !b.Position.Fogged(map)))
        {
          total += b.Catalog.TotalMarketValue;
        }
      }

      return total;
    }

    private void RebuildSnapshotUnlocked()
    {
      _spawnedBuildingCount = _buildings.Count;
      if (_buildings.Count == 0)
      {
        _spawnedSnapshot = Array.Empty<Building_ArchoStorage>();
        return;
      }

      var snapshot = new Building_ArchoStorage[_buildings.Count];
      _buildings.CopyTo(snapshot);
      _spawnedSnapshot = snapshot;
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

      Building_ArchoStorage?[]? grid = _storageByCell;
      if (grid == null || grid.Length != totalCells)
      {
        if (value == null)
        {
          return;
        }

        grid = new Building_ArchoStorage?[totalCells];
        _storageByCell = grid;
      }

      foreach (IntVec3 cell in building.OccupiedRect())
      {
        if (!cell.InBounds(map))
        {
          continue;
        }

        int idx = map.cellIndices.CellToIndex(cell);
        if ((uint)idx < (uint)grid.Length)
        {
          if (onlyIfOwnedBy == null || ReferenceEquals(Volatile.Read(ref grid[idx]), onlyIfOwnedBy))
          {
            Volatile.Write(ref grid[idx], value);
          }
        }
      }
    }
  }
}
