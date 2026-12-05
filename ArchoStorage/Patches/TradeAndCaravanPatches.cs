using System.Collections.Generic;
using ArchoStorage.Core;
using ArchoStorage.Domain;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace ArchoStorage.Patches
{
  /// <summary>
  /// Harmony patches integrating ArchoStorage contents with orbital trade beacons,
  /// caravan formation item lists, and external stack splits/removals.
  /// </summary>
  [HarmonyPatch]
  public static class TradeAndCaravanPatches
  {
    /// <summary>
    /// Exposes sellable items inside spawned <see cref="Building_ArchoStorage"/> cores
    /// that overlap any powered orbital trade beacon's tradeable radius.
    /// </summary>
    [HarmonyPatch(typeof(TradeUtility), nameof(TradeUtility.AllLaunchableThingsForTrade))]
    [HarmonyPostfix]
    public static void AllLaunchableThingsForTrade_Postfix(
      Map map,
      ITrader trader,
      ref IEnumerable<Thing> __result)
    {
      if (map == null)
      {
        return;
      }

      MapComponent_ArchoStorageRegistry? registry = MapComponent_ArchoStorageRegistry.GetForMap(map);
      if (registry == null)
      {
        return;
      }

      List<Building_ArchoStorage> buildings = registry.GetSpawnedBuildings();
      if (buildings.Count == 0)
      {
        return;
      }

      var beaconCells = new HashSet<IntVec3>();
      foreach (Building_OrbitalTradeBeacon beacon in Building_OrbitalTradeBeacon.AllPowered(map))
      {
        foreach (IntVec3 cell in beacon.TradeableCells)
        {
          beaconCells.Add(cell);
        }
      }

      if (beaconCells.Count == 0)
      {
        return;
      }

      var extras = new List<Thing>();
      for (int i = 0; i < buildings.Count; i++)
      {
        Building_ArchoStorage storage = buildings[i];
        bool inRange = false;
        foreach (IntVec3 cell in storage.OccupiedRect())
        {
          if (beaconCells.Contains(cell))
          {
            inRange = true;
            break;
          }
        }

        if (!inRange)
        {
          continue;
        }

        IReadOnlyList<StorageBucketSnapshot<Thing>> snapshots = storage.Catalog.GetSnapshots();
        for (int j = 0; j < snapshots.Count; j++)
        {
          Thing rep = snapshots[j].Representative;
          if (TradeUtility.PlayerSellableNow(rep, trader))
          {
            extras.Add(rep);
          }
        }
      }

      if (extras.Count > 0)
      {
        __result = AppendExtras(__result, extras);
      }
    }

    /// <summary>
    /// Exposes items inside spawned <see cref="Building_ArchoStorage"/> cores to the
    /// caravan formation dialog.
    /// </summary>
    [HarmonyPatch(typeof(CaravanFormingUtility), nameof(CaravanFormingUtility.AllReachableColonyItems))]
    [HarmonyPostfix]
    public static void AllReachableColonyItems_Postfix(
      Map map,
      ref List<Thing> __result)
    {
      if (map == null || __result == null)
      {
        return;
      }

      MapComponent_ArchoStorageRegistry? registry = MapComponent_ArchoStorageRegistry.GetForMap(map);
      if (registry == null)
      {
        return;
      }

      List<Building_ArchoStorage> buildings = registry.GetSpawnedBuildings();
      for (int i = 0; i < buildings.Count; i++)
      {
        ThingOwner held = buildings[i].GetDirectlyHeldThings();
        for (int j = 0; j < held.Count; j++)
        {
          Thing item = held[j];
          if (item != null && !item.Destroyed && !item.IsForbidden(Faction.OfPlayer))
          {
            __result.Add(item);
          }
        }
      }
    }

    /// <summary>
    /// Keeps <see cref="Building_ArchoStorage"/> catalog totals synchronized if
    /// external code splits an item directly inside the container.
    /// </summary>
    [HarmonyPatch(typeof(Thing), nameof(Thing.SplitOff))]
    [HarmonyPostfix]
    public static void Thing_SplitOff_Postfix(Thing __instance, Thing __result)
    {
      if (__result != null && __instance != __result && __instance.ParentHolder is Building_ArchoStorage storage)
      {
        storage.NotifyInternalThingMutated(__instance);
      }
    }

    private static IEnumerable<Thing> AppendExtras(IEnumerable<Thing> original, List<Thing> extras)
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
  }
}
