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
    private static readonly ConditionalWeakTable<ListerThings, Map> ListerToMap = new();

    private readonly object _syncRoot = new();
    private readonly HashSet<Building_ArchoStorage> _buildings = new();

    /// <summary>
    /// Initializes a new <see cref="MapComponent_ArchoStorageRegistry"/> for <paramref name="map"/>.
    /// </summary>
    public MapComponent_ArchoStorageRegistry(Map map) : base(map)
    {
      if (map?.listerThings != null)
      {
        ListerToMap.AddOrUpdate(map.listerThings, map);
      }
    }

    /// <summary>
    /// Resolves the owning <see cref="Map"/> for <paramref name="lister"/> in O(1) amortized.
    /// </summary>
    public static Map? ResolveMapForLister(ListerThings? lister)
    {
      if (lister == null)
      {
        return null;
      }

      if (ListerToMap.TryGetValue(lister, out Map? cached))
      {
        return cached;
      }

      List<Map>? maps = Find.Maps;
      if (maps != null)
      {
        for (int i = 0; i < maps.Count; i++)
        {
          Map m = maps[i];
          if (m?.listerThings == lister)
          {
            ListerToMap.AddOrUpdate(lister, m);
            return m;
          }
        }
      }

      return null;
    }

    /// <summary>
    /// Appends <paramref name="extras"/> after <paramref name="original"/> lazily.
    /// </summary>
    internal static IEnumerable<Thing> AppendExtras(IEnumerable<Thing> original, List<Thing> extras)
    {
      foreach (Thing t in original)
      {
        yield return t;
      }

      for (int i = 0; i < extras.Count; i++)
      {
        yield return extras[i];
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

      MapComponent_ArchoStorageRegistry? comp = map.GetComponent<MapComponent_ArchoStorageRegistry>();
      if (comp == null)
      {
        comp = new MapComponent_ArchoStorageRegistry(map);
        map.components.Add(comp);
      }

      return comp;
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

    /// <summary>
    /// Adds stored item counts from all spawned ArchoStorage buildings into
    /// RimWorld's <see cref="ResourceCounter"/> dictionary.
    /// </summary>
    public void PopulateResourceCounts(Dictionary<ThingDef, int> countedAmounts)
    {
      if (countedAmounts == null)
      {
        return;
      }

      List<Building_ArchoStorage> buildings = GetSpawnedBuildings();
      for (int i = 0; i < buildings.Count; i++)
      {
        Building_ArchoStorage b = buildings[i];
        IReadOnlyList<string> defNames = b.Catalog.GetStoredDefNames();
        for (int j = 0; j < defNames.Count; j++)
        {
          string defName = defNames[j];
          ThingDef? def = DefDatabase<ThingDef>.GetNamedSilentFail(defName);
          if (def == null || !def.CountAsResource)
          {
            continue;
          }

          long stored = b.Catalog.GetTotalCountByDef(defName);
          if (stored <= 0)
          {
            continue;
          }

          countedAmounts.TryGetValue(def, out int existing);
          long combined = existing + stored;
          countedAmounts[def] = combined > int.MaxValue ? int.MaxValue : (int)combined;
        }
      }
    }

    /// <summary>
    /// Returns the total unreserved count of <paramref name="def"/> across all
    /// spawned player-accessible ArchoStorage cores on this map.
    /// </summary>
    public long GetAvailableCountByDef(ThingDef def)
    {
      if (def == null)
      {
        return 0;
      }

      long total = 0;
      List<Building_ArchoStorage> buildings = GetSpawnedBuildings();
      for (int i = 0; i < buildings.Count; i++)
      {
        Building_ArchoStorage b = buildings[i];
        if (b.Faction == null || b.Faction == Faction.OfPlayer)
        {
          total += b.Catalog.GetAvailableCountByDef(def.defName);
        }
      }

      return total;
    }

    /// <summary>
    /// Appends stored items matching optional <paramref name="groupFilter"/> and
    /// <paramref name="validator"/> across all spawned ArchoStorage cores on this map.
    /// </summary>
    public void CollectMatchingItems(
      ThingRequestGroup? groupFilter,
      Predicate<Thing>? validator,
      List<Thing> output)
    {
      if (output == null)
      {
        return;
      }

      ThingRequest? req = groupFilter.HasValue && groupFilter.Value != ThingRequestGroup.Everything
        ? ThingRequest.ForGroup(groupFilter.Value)
        : null;

      List<Building_ArchoStorage> buildings = GetSpawnedBuildings();
      for (int i = 0; i < buildings.Count; i++)
      {
        Building_ArchoStorage b = buildings[i];
        IReadOnlyList<StorageBucketItems<Thing>> buckets = b.Catalog.GetBucketsWithItems(respectReservations: false);
        for (int j = 0; j < buckets.Count; j++)
        {
          StorageBucketItems<Thing> bucket = buckets[j];
          if (req.HasValue && !req.Value.Accepts(bucket.Representative))
          {
            continue;
          }

          IReadOnlyList<Thing> items = bucket.Items;
          for (int k = 0; k < items.Count; k++)
          {
            Thing item = items[k];
            if (item != null && !item.Destroyed && (validator == null || validator(item)))
            {
              output.Add(item);
            }
          }
        }
      }
    }

    /// <summary>
    /// Enumerates representative stored items matching <paramref name="request"/>
    /// across all spawned ArchoStorage cores on this map.
    /// </summary>
    public IEnumerable<Thing> EnumerateMatchingItems(ThingRequest request)
    {
      List<Building_ArchoStorage> buildings = GetSpawnedBuildings();
      for (int i = 0; i < buildings.Count; i++)
      {
        Building_ArchoStorage b = buildings[i];
        if (!b.Spawned || b.Destroyed)
        {
          continue;
        }

        if (request.singleDef != null)
        {
          var snaps = b.Catalog.GetSnapshotsByDef(request.singleDef.defName);
          for (int j = 0; j < snaps.Count; j++)
          {
            if (snaps[j].AvailableCount > 0)
            {
              yield return snaps[j].Representative;
            }
          }
        }
        else
        {
          var snaps = b.Catalog.GetSnapshots();
          for (int j = 0; j < snaps.Count; j++)
          {
            Thing rep = snaps[j].Representative;
            if (snaps[j].AvailableCount > 0 && request.Accepts(rep))
            {
              yield return rep;
            }
          }
        }
      }
    }
  }
}
