using System;
using System.Collections.Generic;
using ArchoStorage.Core;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using Verse;
using Verse.AI;

namespace ArchoStorage.Patches
{
  /// <summary>
  /// Harmony patches integrating ArchoStorage contents with orbital trade beacons,
  /// visiting trader caravans, trade deal position checks, caravan formation,
  /// transporter/shuttle loading, and trade/launch stack extraction.
  /// </summary>
  [HarmonyPatch]
  public static class TradeAndCaravanPatches
  {
    [ThreadStatic]
    private static bool _inGiveSoldThing;

    /// <summary>
    /// Exposes sellable items inside spawned <see cref="Building_ArchoStorage"/> cores
    /// that overlap any powered orbital trade beacon's tradeable radius.
    /// Emits every available non-stackable instance rather than a single representative.
    /// </summary>
    [HarmonyPatch(typeof(TradeUtility), nameof(TradeUtility.AllLaunchableThingsForTrade))]
    [HarmonyPostfix]
    public static void AllLaunchableThingsForTrade_Postfix(
      Map map,
      ITrader trader,
      ref IEnumerable<Thing> __result)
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
      if (buildings.Count == 0)
      {
        return;
      }

      HashSet<IntVec3> beaconCells = CollectPoweredBeaconCells(map);
      if (beaconCells.Count == 0)
      {
        return;
      }

      var extras = new List<Thing>();
      for (int i = 0; i < buildings.Count; i++)
      {
        Building_ArchoStorage storage = buildings[i];
        if (!IsPlayerAccessibleStorage(storage) || !IsStorageInBeaconCells(storage, beaconCells))
        {
          continue;
        }

        storage.CollectItems(
          rep => TradeUtility.PlayerSellableNow(rep, trader),
          excludePlayerForbidden: true,
          respectReservations: true,
          extras);
      }

      if (extras.Count > 0)
      {
        __result = MapComponent_ArchoStorageRegistry.AppendExtras(__result, extras);
      }
    }

    /// <summary>
    /// Ensures <see cref="TradeUtility.ColonyHasEnoughSilver"/> counts silver stored inside
    /// beacon-covered <see cref="Building_ArchoStorage"/> cores even if another mod alters
    /// the primary check.
    /// </summary>
    [HarmonyPatch(typeof(TradeUtility), nameof(TradeUtility.ColonyHasEnoughSilver))]
    [HarmonyPostfix]
    public static void ColonyHasEnoughSilver_Postfix(Map map, int fee, ref bool __result)
    {
      if (__result || map == null)
      {
        return;
      }

      if (fee <= 0)
      {
        __result = true;
        return;
      }

      long totalSilver = 0;
      foreach (Thing t in TradeUtility.AllLaunchableThingsForTrade(map, null))
      {
        if (t != null && !t.Destroyed && t.def == ThingDefOf.Silver)
        {
          totalSilver += t.stackCount;
          if (totalSilver >= fee)
          {
            __result = true;
            return;
          }
        }
      }
    }

    /// <summary>
    /// Exposes sellable items inside reachable spawned <see cref="Building_ArchoStorage"/> cores
    /// when trading with visiting ground caravans and faction traders.
    /// </summary>
    [HarmonyPatch(typeof(Pawn_TraderTracker), nameof(Pawn_TraderTracker.ColonyThingsWillingToBuy))]
    [HarmonyPostfix]
    public static void PawnTrader_ColonyThingsWillingToBuy_Postfix(
      Pawn ___pawn,
      Pawn playerNegotiator,
      ref IEnumerable<Thing> __result)
    {
      if (___pawn == null || __result == null)
      {
        return;
      }

      Map? map = ___pawn.Map ?? playerNegotiator?.Map;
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

      var extras = new List<Thing>();
      for (int i = 0; i < buildings.Count; i++)
      {
        Building_ArchoStorage storage = buildings[i];
        if (!IsPlayerAccessibleStorage(storage) || !CanTraderReachStorage(___pawn, playerNegotiator, storage))
        {
          continue;
        }

        storage.CollectItems(
          rep => TradeUtility.PlayerSellableNow(rep, ___pawn),
          excludePlayerForbidden: true,
          respectReservations: true,
          extras);
      }

      if (extras.Count > 0)
      {
        __result = MapComponent_ArchoStorageRegistry.AppendExtras(__result, extras);
      }
    }

    /// <summary>
    /// Marks unspawned items stored inside a reachable <see cref="Building_ArchoStorage"/>
    /// as reachable for ground trader evaluation.
    /// </summary>
    [HarmonyPatch(typeof(Pawn_TraderTracker), "ReachableForTrade")]
    [HarmonyPostfix]
    public static void PawnTrader_ReachableForTrade_Postfix(
      Pawn ___pawn,
      Thing thing,
      ref bool __result)
    {
      if (__result
        || ___pawn == null
        || thing == null
        || thing.Destroyed
        || thing.ParentHolder is not Building_ArchoStorage storage
        || !storage.Spawned
        || storage.Destroyed
        || storage.Map != ___pawn.Map
        || !IsPlayerAccessibleStorage(storage))
      {
        return;
      }

      if (CanTraderReachStorage(___pawn, null, storage))
      {
        __result = true;
      }
    }

    /// <summary>
    /// Safely extracts and stack-normalizes items sold from a <see cref="Building_ArchoStorage"/>
    /// to a ground caravan/visitor trader, preventing virtual over-limit stacks or missed full-stack removals.
    /// </summary>
    [HarmonyPatch(typeof(Pawn_TraderTracker), nameof(Pawn_TraderTracker.GiveSoldThingToTrader))]
    [HarmonyPrefix]
    public static bool PawnTrader_GiveSoldThingToTrader_Prefix(
      Pawn_TraderTracker __instance,
      Thing toGive,
      int countToGive,
      Pawn playerNegotiator)
    {
      return DispatchSoldStacks(
        toGive,
        countToGive,
        (chunk, count) => __instance.GiveSoldThingToTrader(chunk, count, playerNegotiator));
    }

    /// <summary>
    /// Safely extracts and stack-normalizes items sold from a <see cref="Building_ArchoStorage"/>
    /// to an orbital trade ship.
    /// </summary>
    [HarmonyPatch(typeof(TradeShip), nameof(TradeShip.GiveSoldThingToTrader))]
    [HarmonyPrefix]
    public static bool TradeShip_GiveSoldThingToTrader_Prefix(
      TradeShip __instance,
      Thing toGive,
      int countToGive,
      Pawn playerNegotiator)
    {
      return DispatchSoldStacks(
        toGive,
        countToGive,
        (chunk, count) => __instance.GiveSoldThingToTrader(chunk, count, playerNegotiator));
    }

    /// <summary>
    /// Ensures <see cref="TradeDeal.InSellablePosition"/> recognizes unspawned items
    /// stored inside a valid spawned <see cref="Building_ArchoStorage"/> during both
    /// orbital and caravan trade sessions.
    /// </summary>
    [HarmonyPatch(typeof(TradeDeal), "InSellablePosition")]
    [HarmonyPostfix]
    public static void InSellablePosition_Postfix(
      Thing t,
      ref string? reason,
      ref bool __result)
    {
      if (__result
        || t == null
        || t.Destroyed
        || t.ParentHolder is not Building_ArchoStorage storage
        || !storage.Spawned
        || storage.Destroyed
        || storage.Map == null
        || !IsPlayerAccessibleStorage(storage))
      {
        return;
      }

      ITrader? trader = TradeSession.trader;
      if (trader == null)
      {
        return;
      }

      if (trader is TradeShip)
      {
        HashSet<IntVec3> beaconCells = CollectPoweredBeaconCells(storage.Map);
        if (IsStorageInBeaconCells(storage, beaconCells))
        {
          __result = true;
          reason = null;
        }
        return;
      }

      if (trader is Pawn traderPawn)
      {
        if (traderPawn.Map == storage.Map
          && CanTraderReachStorage(traderPawn, TradeSession.playerNegotiator, storage))
        {
          __result = true;
          reason = null;
        }
        return;
      }

      if (TradeSession.playerNegotiator?.Map == storage.Map)
      {
        __result = true;
        reason = null;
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
      bool allowEvenIfReserved,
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
        Building_ArchoStorage storage = buildings[i];
        if (!IsPlayerAccessibleStorage(storage))
        {
          continue;
        }

        storage.CollectItems(
          bucketPredicate: null,
          excludePlayerForbidden: true,
          respectReservations: !allowEvenIfReserved,
          __result);
      }
    }

    /// <summary>
    /// Exposes items inside spawned <see cref="Building_ArchoStorage"/> cores to
    /// transport pod and shuttle loading dialogs.
    /// </summary>
    [HarmonyPatch(typeof(TransporterUtility), nameof(TransporterUtility.AllSendableItems))]
    [HarmonyPostfix]
    public static void AllSendableItems_Postfix(
      List<CompTransporter> transporters,
      Map map,
      ref IEnumerable<Thing> __result)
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
      if (buildings.Count == 0)
      {
        return;
      }

      var extras = new List<Thing>();
      for (int i = 0; i < buildings.Count; i++)
      {
        Building_ArchoStorage storage = buildings[i];
        if (!IsPlayerAccessibleStorage(storage) || !CanTransportersReachStorage(transporters, map, storage))
        {
          continue;
        }

        storage.CollectItems(
          bucketPredicate: null,
          excludePlayerForbidden: true,
          respectReservations: true,
          extras);
      }

      if (extras.Count > 0)
      {
        __result = MapComponent_ArchoStorageRegistry.AppendExtras(__result, extras);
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

    private static bool DispatchSoldStacks(
      Thing? toGive,
      int countToGive,
      Action<Thing, int> forwardAction)
    {
      if (_inGiveSoldThing || toGive == null || countToGive <= 0)
      {
        return true;
      }

      if (toGive.ParentHolder is Building_ArchoStorage storage)
      {
        IReadOnlyList<Thing> chunks = storage.ExtractStacksForTrade(toGive, countToGive);
        _inGiveSoldThing = true;
        try
        {
          for (int i = 0; i < chunks.Count; i++)
          {
            Thing chunk = chunks[i];
            if (chunk != null && !chunk.Destroyed && chunk.stackCount > 0)
            {
              forwardAction(chunk, chunk.stackCount);
            }
          }
        }
        finally
        {
          _inGiveSoldThing = false;
        }

        return false;
      }

      // Guard against oversized stacks created if external callers called Thing.SplitOff directly
      // on a virtually merged stack before passing it to GiveSoldThingToTrader.
      int stackLimit = Math.Max(1, toGive.def.stackLimit);
      if (countToGive > stackLimit && toGive.stackCount > stackLimit)
      {
        int remaining = Math.Min(countToGive, toGive.stackCount);
        _inGiveSoldThing = true;
        try
        {
          while (remaining > 0 && !toGive.Destroyed && toGive.stackCount > 0)
          {
            int take = Math.Min(remaining, Math.Min(toGive.stackCount, stackLimit));
            Thing chunk = toGive.SplitOff(take);
            remaining -= take;
            forwardAction(chunk, chunk.stackCount);
          }
        }
        finally
        {
          _inGiveSoldThing = false;
        }

        return false;
      }

      return true;
    }

    private static bool IsPlayerAccessibleStorage(Building_ArchoStorage storage)
    {
      return storage.Faction == null || storage.Faction == Faction.OfPlayer;
    }

    private static HashSet<IntVec3> CollectPoweredBeaconCells(Map map)
    {
      var beaconCells = new HashSet<IntVec3>();
      foreach (Building_OrbitalTradeBeacon beacon in Building_OrbitalTradeBeacon.AllPowered(map))
      {
        foreach (IntVec3 cell in beacon.TradeableCells)
        {
          beaconCells.Add(cell);
        }
      }

      return beaconCells;
    }

    private static bool IsStorageInBeaconCells(Building_ArchoStorage storage, HashSet<IntVec3> beaconCells)
    {
      if (beaconCells.Count == 0)
      {
        return false;
      }

      foreach (IntVec3 cell in storage.OccupiedRect())
      {
        if (beaconCells.Contains(cell))
        {
          return true;
        }
      }

      return false;
    }

    private static bool CanTraderReachStorage(
      Pawn traderPawn,
      Pawn? playerNegotiator,
      Building_ArchoStorage storage)
    {
      Map? map = storage.Map;
      if (map == null)
      {
        return false;
      }

      if (traderPawn.Map == map
        && map.reachability.CanReach(
          traderPawn.Position,
          storage,
          PathEndMode.Touch,
          TraverseParms.For(TraverseMode.PassDoors)))
      {
        return true;
      }

      return playerNegotiator != null
        && playerNegotiator.Map == map
        && playerNegotiator.CanReach(storage, PathEndMode.Touch, Danger.Some);
    }

    private static bool CanTransportersReachStorage(
      List<CompTransporter>? transporters,
      Map map,
      Building_ArchoStorage storage)
    {
      if (transporters == null || transporters.Count == 0)
      {
        return true;
      }

      for (int i = 0; i < transporters.Count; i++)
      {
        Thing? parent = transporters[i]?.parent;
        if (parent != null
          && parent.Spawned
          && parent.Map == map
          && map.reachability.CanReach(
            parent.Position,
            storage,
            PathEndMode.Touch,
            TraverseParms.For(TraverseMode.PassDoors)))
        {
          return true;
        }
      }

      return false;
    }
  }
}
