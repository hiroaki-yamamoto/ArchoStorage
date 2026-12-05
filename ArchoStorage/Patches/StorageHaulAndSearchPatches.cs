using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using ArchoStorage.Core;
using ArchoStorage.Domain;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace ArchoStorage.Patches
{
  /// <summary>
  /// Harmony patches enabling multi-pawn concurrent hauling, virtual reservations,
  /// item discovery via <see cref="GenClosest"/> and <see cref="WorkGiver_DoBill"/>,
  /// and on-demand extraction at pickup time.
  /// </summary>
  [HarmonyPatch]
  public static class StorageHaulAndSearchPatches
  {
    [ThreadStatic]
    private static bool _inClosestSearch;

    private static readonly FieldInfo? JobDriverGlobalFailConditionsField =
      AccessTools.Field(typeof(JobDriver), "globalFailConditions");

    /// <summary>
    /// Ensures <see cref="Building_Storage.SpaceRemainingFor"/> returns unlimited
    /// space when invoked on a <see cref="Building_ArchoStorage"/>.
    /// </summary>
    [HarmonyPatch(typeof(Building_Storage), nameof(Building_Storage.SpaceRemainingFor))]
    [HarmonyPrefix]
    public static bool SpaceRemainingFor_Prefix(Building_Storage __instance, ref int __result)
    {
      if (__instance is Building_ArchoStorage)
      {
        __result = Building_ArchoStorage.SafeSpaceRemaining;
        return false;
      }

      return true;
    }

    /// <summary>
    /// Routes <see cref="Building_Storage.Accepts"/> checks to
    /// <see cref="Building_ArchoStorage.Accepts"/>.
    /// </summary>
    [HarmonyPatch(typeof(Building_Storage), nameof(Building_Storage.Accepts))]
    [HarmonyPrefix]
    public static bool Accepts_Prefix(Building_Storage __instance, Thing t, ref bool __result)
    {
      if (__instance is Building_ArchoStorage storage)
      {
        __result = storage.Accepts(t);
        return false;
      }

      return true;
    }

    /// <summary>
    /// Allows multiple haulers to deliver items simultaneously to cells of an
    /// <see cref="Building_ArchoStorage"/> without cell-occupancy blocks.
    /// </summary>
    [HarmonyPatch(typeof(StoreUtility), "NoStorageBlockersIn")]
    [HarmonyPostfix]
    public static void NoStorageBlockersIn_Postfix(
      IntVec3 c,
      Map map,
      Thing thing,
      ref bool __result)
    {
      if (__result || map == null || thing == null)
      {
        return;
      }

      SlotGroup? group = c.GetSlotGroup(map);
      if (group?.parent is Building_ArchoStorage storage && storage.Accepts(thing))
      {
        __result = true;
      }
    }

    /// <summary>
    /// Allows multiple pawns to reserve cells on an <see cref="Building_ArchoStorage"/>
    /// (for hauling in) or virtual slices of stored stacks (for retrieving/crafting).
    /// </summary>
    [HarmonyPatch(typeof(ReservationManager), nameof(ReservationManager.CanReserve))]
    [HarmonyPrefix]
    public static bool CanReserve_Prefix(
      Map ___map,
      Pawn claimant,
      LocalTargetInfo target,
      int stackCount,
      ref bool __result)
    {
      if (target.HasThing && target.Thing.ParentHolder is Building_ArchoStorage storage)
      {
        if (!storage.Spawned || claimant == null || target.Thing.Destroyed)
        {
          __result = false;
          return false;
        }

        long needed = stackCount > 0 ? stackCount : 1;
        ItemGroupKey key = ItemGroupKeyFactory.Create(target.Thing);
        long available = GetAvailableCountForKey(storage, key);
        if (available < needed && claimant.jobs?.curDriver != null && claimant.CurJob != null)
        {
          available += storage.Catalog.GetReservedQuantity(claimant.CurJob.loadID, key);
        }

        __result = available >= needed;
        return false;
      }

      if (!target.HasThing && target.Cell.IsValid && ___map != null)
      {
        SlotGroup? group = target.Cell.GetSlotGroup(___map);
        if (group?.parent is Building_ArchoStorage)
        {
          __result = true;
          return false;
        }
      }

      return true;
    }

    /// <summary>
    /// Reports unreserved stored stack count for <see cref="ReservationManager.CanReserveStack"/>
    /// when targeting a virtual item inside <see cref="Building_ArchoStorage"/>.
    /// </summary>
    [HarmonyPatch(typeof(ReservationManager), nameof(ReservationManager.CanReserveStack))]
    [HarmonyPrefix]
    public static bool CanReserveStack_Prefix(
      Pawn claimant,
      LocalTargetInfo target,
      ref int __result)
    {
      if (target.HasThing && target.Thing.ParentHolder is Building_ArchoStorage storage)
      {
        if (!storage.Spawned || claimant == null || target.Thing.Destroyed)
        {
          __result = 0;
          return false;
        }

        long available = GetAvailableCountForThing(storage, target.Thing);
        __result = available > int.MaxValue ? int.MaxValue : (int)available;
        return false;
      }

      return true;
    }

    /// <summary>
    /// Records virtual reservations for stored items and avoids single-pawn lockouts
    /// on <see cref="Building_ArchoStorage"/> cells.
    /// </summary>
    [HarmonyPatch(typeof(ReservationManager), nameof(ReservationManager.Reserve))]
    [HarmonyPrefix]
    public static bool Reserve_Prefix(
      Map ___map,
      Pawn claimant,
      Job job,
      LocalTargetInfo target,
      int stackCount,
      ref bool __result)
    {
      if (target.HasThing && target.Thing.ParentHolder is Building_ArchoStorage storage)
      {
        if (!storage.Spawned || claimant == null || job == null || target.Thing.Destroyed)
        {
          __result = false;
          return false;
        }

        long qty = ResolveReserveQuantity(job, target.Thing, stackCount);
        ItemGroupKey key = ItemGroupKeyFactory.Create(target.Thing);
        string pawnId = claimant.ThingID ?? claimant.GetUniqueLoadID();
        __result = storage.Catalog.TryReserve(job.loadID, pawnId, key, qty);
        return false;
      }

      if (!target.HasThing && target.Cell.IsValid && ___map != null)
      {
        SlotGroup? group = target.Cell.GetSlotGroup(___map);
        if (group?.parent is Building_ArchoStorage)
        {
          __result = true;
          return false;
        }
      }

      return true;
    }

    /// <summary>
    /// Releases virtual reservations when a reservation on a stored item is released.
    /// </summary>
    [HarmonyPatch(typeof(ReservationManager), nameof(ReservationManager.Release))]
    [HarmonyPostfix]
    public static void Release_Postfix(LocalTargetInfo target, Job job)
    {
      if (job != null && target.HasThing && target.Thing.ParentHolder is Building_ArchoStorage storage)
      {
        storage.Catalog.ReleaseReservation(job.loadID);
      }
    }

    /// <summary>
    /// Ensures any job ending or releasing its reservations also releases virtual
    /// reservations held in any <see cref="Building_ArchoStorage"/> on the map.
    /// </summary>
    [HarmonyPatch(typeof(ReservationManager), nameof(ReservationManager.ReleaseClaimedBy))]
    [HarmonyPostfix]
    public static void ReleaseClaimedBy_Postfix(Map ___map, Job job)
    {
      if (job == null || ___map == null)
      {
        return;
      }

      MapComponent_ArchoStorageRegistry? registry = MapComponent_ArchoStorageRegistry.GetForMap(___map);
      if (registry == null)
      {
        return;
      }

      List<Building_ArchoStorage> buildings = registry.GetSpawnedBuildings();
      for (int i = 0; i < buildings.Count; i++)
      {
        buildings[i].Catalog.ReleaseReservation(job.loadID);
      }
    }

    /// <summary>
    /// Reports virtual reservations held inside <see cref="Building_ArchoStorage"/>
    /// when vanilla queries <see cref="ReservationManager.ReservedBy"/>.
    /// </summary>
    [HarmonyPatch(
      typeof(ReservationManager),
      nameof(ReservationManager.ReservedBy),
      typeof(LocalTargetInfo),
      typeof(Pawn),
      typeof(Job))]
    [HarmonyPrefix]
    public static bool ReservedBy_Prefix(
      LocalTargetInfo target,
      Pawn claimant,
      Job? job,
      ref bool __result)
    {
      if (target.HasThing && target.Thing.ParentHolder is Building_ArchoStorage storage)
      {
        if (!storage.Spawned || claimant == null || target.Thing.Destroyed)
        {
          __result = false;
          return false;
        }

        ItemGroupKey key = ItemGroupKeyFactory.Create(target.Thing);
        string pawnId = claimant.ThingID ?? claimant.GetUniqueLoadID();
        __result = storage.Catalog.HasReservation(pawnId, key, job?.loadID);
        return false;
      }

      return true;
    }

    /// <summary>
    /// Allows immediate-reachability checks (<see cref="ReachabilityImmediate.CanReachImmediate"/>
    /// and <c>FailOnCannotTouch</c>) on an unspawned stored item to succeed when the pawn
    /// can immediately reach its owning <see cref="Building_ArchoStorage"/>.
    /// </summary>
    [HarmonyPatch(
      typeof(ReachabilityImmediate),
      nameof(ReachabilityImmediate.CanReachImmediate),
      typeof(IntVec3),
      typeof(LocalTargetInfo),
      typeof(Map),
      typeof(PathEndMode),
      typeof(Pawn))]
    [HarmonyPostfix]
    public static void CanReachImmediate_Postfix(
      IntVec3 start,
      LocalTargetInfo target,
      Map map,
      PathEndMode peMode,
      Pawn pawn,
      ref bool __result)
    {
      if (!__result
        && target.HasThing
        && map != null
        && target.Thing.ParentHolder is Building_ArchoStorage storage
        && storage.Spawned
        && !storage.Destroyed
        && storage.Map == map)
      {
        __result = ReachabilityImmediate.CanReachImmediate(start, storage, map, peMode, pawn);
      }
    }

    /// <summary>
    /// Allows <see cref="Reachability.CanReach(IntVec3, LocalTargetInfo, PathEndMode, TraverseParms)"/>
    /// checks (used by caravan packing, shuttle autoloading, and global reachable searches) to succeed
    /// when targeting an unspawned item inside a reachable spawned <see cref="Building_ArchoStorage"/>.
    /// </summary>
    [HarmonyPatch(
      typeof(Reachability),
      nameof(Reachability.CanReach),
      typeof(IntVec3),
      typeof(LocalTargetInfo),
      typeof(PathEndMode),
      typeof(TraverseParms))]
    [HarmonyPostfix]
    public static void CanReach_Postfix(
      Reachability __instance,
      Map ___map,
      IntVec3 start,
      LocalTargetInfo dest,
      PathEndMode peMode,
      TraverseParms traverseParams,
      ref bool __result)
    {
      if (!__result
        && ___map != null
        && dest.HasThing
        && dest.Thing != null
        && !dest.Thing.Destroyed
        && !dest.Thing.Spawned
        && dest.Thing.ParentHolder is Building_ArchoStorage storage
        && storage.Spawned
        && !storage.Destroyed
        && storage.Map == ___map)
      {
        __result = __instance.CanReach(start, storage, peMode, traverseParams);
      }
    }

    /// <summary>
    /// Includes unreserved items stored inside spawned <see cref="Building_ArchoStorage"/> cores
    /// when RimWorld evaluates <see cref="ItemAvailability.ThingsAvailableAnywhere"/>.
    /// </summary>
    [HarmonyPatch(typeof(ItemAvailability), nameof(ItemAvailability.ThingsAvailableAnywhere))]
    [HarmonyPostfix]
    public static void ThingsAvailableAnywhere_Postfix(
      Map ___map,
      ThingDef need,
      int amount,
      Pawn pawn,
      ref bool __result)
    {
      if (__result || ___map == null || need == null || amount <= 0)
      {
        return;
      }

      if (pawn != null && pawn.Faction != null && pawn.Faction != Faction.OfPlayer)
      {
        return;
      }

      long stored = MapComponent_ArchoStorageRegistry.GetForMap(___map)?.GetAvailableCountByDef(need) ?? 0;
      if (stored <= 0)
      {
        return;
      }

      if (stored >= amount)
      {
        __result = true;
        return;
      }

      long mapTotal = stored;
      List<Thing>? onMap = ___map.listerThings?.ThingsOfDef(need);
      if (onMap != null)
      {
        for (int i = 0; i < onMap.Count; i++)
        {
          Thing t = onMap[i];
          if (t != null && !t.Destroyed && !t.IsForbidden(Faction.OfPlayer))
          {
            mapTotal += t.stackCount;
            if (mapTotal >= amount)
            {
              __result = true;
              return;
            }
          }
        }
      }
    }

    /// <summary>
    /// Exposes matching stored items when callers query <see cref="ListerThings.GetAllThings"/>
    /// with <c>lookInHaulSources = true</c>.
    /// </summary>
    [HarmonyPatch(
      typeof(ListerThings),
      nameof(ListerThings.GetAllThings),
      typeof(Predicate<Thing>),
      typeof(bool))]
    [HarmonyPostfix]
    public static void ListerThings_GetAllThingsEnumerable_Postfix(
      ListerThings __instance,
      Predicate<Thing> validator,
      bool lookInHaulSources,
      ref IEnumerable<Thing> __result)
    {
      if (!lookInHaulSources || __result == null)
      {
        return;
      }

      Map? map = MapComponent_ArchoStorageRegistry.ResolveMapForLister(__instance);
      MapComponent_ArchoStorageRegistry? registry = MapComponent_ArchoStorageRegistry.GetForMap(map);
      if (registry == null)
      {
        return;
      }

      var extras = new List<Thing>();
      registry.CollectMatchingItems(null, validator, extras);
      if (extras.Count > 0)
      {
        __result = MapComponent_ArchoStorageRegistry.AppendExtras(__result, extras);
      }
    }

    /// <summary>
    /// Redirects <see cref="Toils_Goto.GotoThing"/> targeting an unspawned item inside
    /// <see cref="Building_ArchoStorage"/> to walk to the spawned parent storage building.
    /// </summary>
    [HarmonyPatch(typeof(Toils_Goto), nameof(Toils_Goto.GotoThing), typeof(TargetIndex), typeof(PathEndMode), typeof(bool))]
    [HarmonyPrefix]
    public static void GotoThing_Prefix(ref bool canGotoSpawnedParent)
    {
      canGotoSpawnedParent = true;
    }

    /// <summary>
    /// Extracts the reserved item stack on demand when a pawn arrives at
    /// <see cref="Building_ArchoStorage"/> to start carrying it.
    /// </summary>
    [HarmonyPatch(typeof(Toils_Haul), nameof(Toils_Haul.StartCarryThing))]
    [HarmonyPostfix]
    public static void StartCarryThing_Postfix(TargetIndex haulableInd, ref Toil __result)
    {
      WrapPickupToil(
        ref __result,
        haulableInd,
        static (actor, curJob, targetThing) =>
        {
          int maxCarry = actor.carryTracker?.AvailableStackSpace(targetThing.def) ?? targetThing.def.stackLimit;
          if (maxCarry <= 0)
          {
            return 0;
          }

          int requested = curJob.count > 0
            ? Math.Min(curJob.count, Math.Min(maxCarry, targetThing.def.stackLimit))
            : Math.Min(maxCarry, targetThing.def.stackLimit);
          return Math.Max(1, requested);
        },
        failIfNoCapacity: true);
    }

    /// <summary>
    /// Extracts the reserved ingestible (meal, drug, etc.) on demand when a pawn
    /// reaches <see cref="Building_ArchoStorage"/> to pick it up via <see cref="Toils_Ingest.PickupIngestible"/>.
    /// </summary>
    [HarmonyPatch(typeof(Toils_Ingest), nameof(Toils_Ingest.PickupIngestible), typeof(TargetIndex), typeof(Pawn))]
    [HarmonyPostfix]
    public static void PickupIngestible_Postfix(TargetIndex ind, ref Toil __result)
    {
      WrapPickupToil(
        ref __result,
        ind,
        static (actor, curJob, targetThing) =>
        {
          if (curJob.count <= 0)
          {
            return -1;
          }

          int maxCarry = actor.carryTracker?.AvailableStackSpace(targetThing.def) ?? targetThing.def.stackLimit;
          if (maxCarry <= 0)
          {
            return 0;
          }

          return Math.Max(1, Math.Min(curJob.count, Math.Min(maxCarry, targetThing.def.stackLimit)));
        },
        failIfNoCapacity: true);
    }

    /// <summary>
    /// Extracts reserved medicine on demand when a pawn reaches <see cref="Building_ArchoStorage"/>
    /// to pick it up via <see cref="Toils_Tend.PickupMedicine"/>.
    /// </summary>
    [HarmonyPatch(typeof(Toils_Tend), nameof(Toils_Tend.PickupMedicine), typeof(TargetIndex), typeof(Pawn))]
    [HarmonyPostfix]
    public static void PickupMedicine_Postfix(TargetIndex ind, ref Toil __result)
    {
      WrapPickupToil(
        ref __result,
        ind,
        static (actor, curJob, targetThing) =>
        {
          int maxCarry = actor.carryTracker?.AvailableStackSpace(targetThing.def) ?? targetThing.def.stackLimit;
          if (maxCarry <= 0)
          {
            return 0;
          }

          int requested = curJob.count > 0
            ? Math.Min(curJob.count, Math.Min(maxCarry, targetThing.def.stackLimit))
            : Math.Min(maxCarry, targetThing.def.stackLimit);
          return Math.Max(1, requested);
        },
        failIfNoCapacity: true);
    }

    /// <summary>
    /// Extracts reserved items on demand when a pawn reaches <see cref="Building_ArchoStorage"/>
    /// to place them into inventory via <see cref="Toils_Haul.TakeToInventory(TargetIndex, int)"/>.
    /// </summary>
    [HarmonyPatch(typeof(Toils_Haul), nameof(Toils_Haul.TakeToInventory), typeof(TargetIndex), typeof(int))]
    [HarmonyPostfix]
    public static void TakeToInventoryInt_Postfix(TargetIndex ind, int count, ref Toil __result)
    {
      WrapPickupToil(
        ref __result,
        ind,
        (actor, curJob, targetThing) =>
        {
          if (count <= 0)
          {
            return -1;
          }

          return Math.Max(1, Math.Min(count, targetThing.def.stackLimit));
        },
        failIfNoCapacity: false);
    }

    /// <summary>
    /// Extracts reserved items on demand when a pawn reaches <see cref="Building_ArchoStorage"/>
    /// to place them into inventory via <see cref="Toils_Haul.TakeToInventory(TargetIndex, Func{int})"/>.
    /// </summary>
    [HarmonyPatch(typeof(Toils_Haul), nameof(Toils_Haul.TakeToInventory), typeof(TargetIndex), typeof(Func<int>))]
    [HarmonyPostfix]
    public static void TakeToInventoryFunc_Postfix(TargetIndex ind, Func<int> countGetter, ref Toil __result)
    {
      WrapPickupToil(
        ref __result,
        ind,
        (actor, curJob, targetThing) =>
        {
          int count = countGetter?.Invoke() ?? 0;
          if (count <= 0)
          {
            return -1;
          }

          return Math.Max(1, Math.Min(count, targetThing.def.stackLimit));
        },
        failIfNoCapacity: false);
    }

    private static void WrapPickupToil(
      ref Toil __result,
      TargetIndex targetInd,
      Func<Pawn, Job, Thing, int> countResolver,
      bool failIfNoCapacity)
    {
      if (__result == null)
      {
        return;
      }

      Action? originalInit = __result.initAction;
      Toil capturedToil = __result;

      capturedToil.initAction = () =>
      {
        Pawn? actor = capturedToil.actor;
        Job? curJob = actor?.CurJob;
        Thing? extracted = null;
        Building_ArchoStorage? extractedFrom = null;
        IDisposable? suppressScope = null;

        if (actor != null && curJob != null)
        {
          Thing? targetThing = curJob.GetTarget(targetInd).Thing;
          if (targetThing != null
            && !targetThing.Destroyed
            && !targetThing.Spawned
            && targetThing.ParentHolder is Building_ArchoStorage storage
            && storage.Spawned
            && storage.Map != null)
          {
            int requested = countResolver(actor, curJob, targetThing);
            if (requested == 0 && failIfNoCapacity)
            {
              storage.Catalog.ReleaseReservation(curJob.loadID);
              actor.jobs?.EndCurrentJob(JobCondition.Incompletable, startNewJob: false);
              return;
            }

            if (requested > 0)
            {
              extracted = storage.ExtractForPawnJob(targetThing, requested, curJob.loadID);
              if (extracted == null)
              {
                actor.jobs?.EndCurrentJob(JobCondition.Incompletable, startNewJob: false);
                return;
              }

              extractedFrom = storage;
              // Suppress auto-ingest while the extracted stack is momentarily spawned
              // on the storage tile so vanilla pickup toils can pick it up.
              suppressScope = Building_ArchoStorage.SuppressAutoIngest(extracted);
              GenSpawn.Spawn(extracted, storage.Position, storage.Map, WipeMode.Vanish);
              curJob.SetTarget(targetInd, extracted);
            }
          }
        }

        try
        {
          originalInit?.Invoke();
        }
        finally
        {
          suppressScope?.Dispose();
          if (extracted != null
            && extractedFrom != null
            && !extractedFrom.Destroyed
            && !extracted.Destroyed
            && extracted.Spawned
            && extracted.ParentHolder is not Pawn_CarryTracker
            && extracted.ParentHolder is not Pawn_InventoryTracker)
          {
            extractedFrom.IngestThing(extracted);
          }
        }
      };
    }

    /// <summary>
    /// Allows <see cref="GenClosest.ClosestThingReachable"/> to discover matching
    /// items inside spawned <see cref="Building_ArchoStorage"/> cores.
    /// </summary>
    [HarmonyPatch(typeof(GenClosest), nameof(GenClosest.ClosestThingReachable))]
    [HarmonyPostfix]
    public static void ClosestThingReachable_Postfix(
      IntVec3 root,
      Map map,
      ThingRequest thingReq,
      PathEndMode peMode,
      TraverseParms traverseParams,
      float maxDistance,
      Predicate<Thing>? validator,
      ref Thing? __result)
    {
      if (_inClosestSearch || map == null)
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

      _inClosestSearch = true;
      try
      {
        float bestDistSq = __result != null
          ? (__result.PositionHeld - root).LengthHorizontalSquared
          : float.MaxValue;
        float maxDistSq = maxDistance >= 9999f ? float.MaxValue : maxDistance * maxDistance;

        for (int i = 0; i < buildings.Count; i++)
        {
          Building_ArchoStorage storage = buildings[i];
          float distSq = (storage.Position - root).LengthHorizontalSquared;
          if (distSq > maxDistSq || distSq >= bestDistSq)
          {
            continue;
          }

          if (!map.reachability.CanReach(root, storage, peMode, traverseParams))
          {
            continue;
          }

          Thing? match = FindBestMatchingInBuilding(storage, thingReq, validator);
          if (match != null)
          {
            bestDistSq = distSq;
            __result = match;
          }
        }
      }
      finally
      {
        _inClosestSearch = false;
      }
    }

    /// <summary>
    /// Allows <see cref="WorkGiver_DoBill.TryFindBestIngredientsHelper"/> to fall back
    /// to ingredients stored inside reachable <see cref="Building_ArchoStorage"/> cores
    /// when floor/shelf supplies alone do not satisfy the bill.
    /// </summary>
    [HarmonyPatch(typeof(WorkGiver_DoBill), "TryFindBestIngredientsHelper")]
    [HarmonyPostfix]
    public static void TryFindBestIngredientsHelper_Postfix(
      Predicate<Thing> thingValidator,
      Predicate<List<Thing>> foundAllIngredientsAndChoose,
      List<IngredientCount> ingredients,
      Pawn pawn,
      Thing billGiver,
      float searchRadius,
      ref bool __result)
    {
      if (__result || pawn?.Map == null || billGiver == null || ingredients == null)
      {
        return;
      }

      MapComponent_ArchoStorageRegistry? registry = MapComponent_ArchoStorageRegistry.GetForMap(pawn.Map);
      if (registry == null)
      {
        return;
      }

      List<Building_ArchoStorage> buildings = registry.GetSpawnedBuildings();
      if (buildings.Count == 0)
      {
        return;
      }

      var candidateList = new List<Thing>();
      float maxDistSq = searchRadius >= 9999f ? float.MaxValue : searchRadius * searchRadius;

      for (int i = 0; i < buildings.Count; i++)
      {
        Building_ArchoStorage storage = buildings[i];
        if ((storage.Position - billGiver.Position).LengthHorizontalSquared > maxDistSq)
        {
          continue;
        }

        if (!pawn.CanReach(storage, PathEndMode.Touch, Danger.Some))
        {
          continue;
        }

        IReadOnlyList<StorageBucketSnapshot<Thing>> snapshots = storage.Catalog.GetSnapshots();
        for (int j = 0; j < snapshots.Count; j++)
        {
          if (snapshots[j].AvailableCount <= 0)
          {
            continue;
          }

          Thing rep = snapshots[j].Representative;
          if (thingValidator == null || thingValidator(rep))
          {
            candidateList.Add(rep);
          }
        }
      }

      if (candidateList.Count > 0 && foundAllIngredientsAndChoose != null)
      {
        __result = foundAllIngredientsAndChoose(candidateList);
      }
    }

    private static Thing? FindBestMatchingInBuilding(
      Building_ArchoStorage storage,
      ThingRequest thingReq,
      Predicate<Thing>? validator)
    {
      if (thingReq.singleDef != null)
      {
        IReadOnlyList<StorageBucketSnapshot<Thing>> snaps = storage.Catalog.GetSnapshotsByDef(thingReq.singleDef.defName);
        for (int i = 0; i < snaps.Count; i++)
        {
          if (snaps[i].AvailableCount <= 0)
          {
            continue;
          }

          Thing rep = snaps[i].Representative;
          if (validator == null || validator(rep))
          {
            return rep;
          }
        }

        return null;
      }

      IReadOnlyList<StorageBucketSnapshot<Thing>> all = storage.Catalog.GetSnapshots();
      for (int i = 0; i < all.Count; i++)
      {
        if (all[i].AvailableCount <= 0)
        {
          continue;
        }

        Thing rep = all[i].Representative;
        if (thingReq.Accepts(rep) && (validator == null || validator(rep)))
        {
          return rep;
        }
      }

      return null;
    }

    private static long GetAvailableCountForThing(Building_ArchoStorage storage, Thing thing)
    {
      ItemGroupKey key = ItemGroupKeyFactory.Create(thing);
      return GetAvailableCountForKey(storage, key);
    }

    private static long GetAvailableCountForKey(Building_ArchoStorage storage, ItemGroupKey key)
    {
      IReadOnlyList<StorageBucketSnapshot<Thing>> snaps = storage.Catalog.GetSnapshotsByDef(key.DefName);
      for (int i = 0; i < snaps.Count; i++)
      {
        if (snaps[i].Key.Equals(key))
        {
          return snaps[i].AvailableCount;
        }
      }

      return 0;
    }

    internal static IEnumerable<MethodBase> GetFailConditionTargets(string methodName)
    {
      var targets = new List<MethodBase>();
      var seenPointers = new HashSet<IntPtr>();
      MethodInfo[] methods = typeof(ToilFailConditions).GetMethods(BindingFlags.Public | BindingFlags.Static);
      Type[] genericArgsToTest = new[] { typeof(Toil), typeof(JobDriver) };

      for (int i = 0; i < methods.Length; i++)
      {
        MethodInfo m = methods[i];
        if (!string.Equals(m.Name, methodName, StringComparison.Ordinal))
        {
          continue;
        }

        ParameterInfo[] parameters = m.GetParameters();
        if (parameters.Length != 2 || parameters[1].ParameterType != typeof(TargetIndex))
        {
          continue;
        }

        if (!m.IsGenericMethodDefinition)
        {
          targets.Add(m);
          continue;
        }

        for (int g = 0; g < genericArgsToTest.Length; g++)
        {
          MethodInfo closed = m.MakeGenericMethod(genericArgsToTest[g]);
          RuntimeHelpers.PrepareMethod(closed.MethodHandle);
          IntPtr ptr = closed.MethodHandle.GetFunctionPointer();
          if (seenPointers.Add(ptr))
          {
            targets.Add(closed);
          }
        }
      }

      return targets;
    }

    internal static void WrapLastEndCondition(object? targetObj, TargetIndex ind, bool checkForbidden)
    {
      if (targetObj is Toil toil)
      {
        List<Func<JobCondition>>? list = toil.endConditions;
        if (list == null || list.Count == 0)
        {
          return;
        }

        int lastIdx = list.Count - 1;
        Func<JobCondition> originalCond = list[lastIdx];
        list[lastIdx] = () =>
        {
          JobCondition res = originalCond();
          if (res == JobCondition.Incompletable && IsValidStoredTarget(toil.actor, ind, checkForbidden))
          {
            return JobCondition.Ongoing;
          }

          return res;
        };
      }
      else if (targetObj is JobDriver driver && JobDriverGlobalFailConditionsField != null)
      {
        if (JobDriverGlobalFailConditionsField.GetValue(driver) is not List<Func<JobCondition>> list || list.Count == 0)
        {
          return;
        }

        int lastIdx = list.Count - 1;
        Func<JobCondition> originalCond = list[lastIdx];
        list[lastIdx] = () =>
        {
          JobCondition res = originalCond();
          if (res == JobCondition.Incompletable && IsValidStoredTarget(driver.pawn, ind, checkForbidden))
          {
            return JobCondition.Ongoing;
          }

          return res;
        };
      }
    }

    private static bool IsValidStoredTarget(Pawn? actor, TargetIndex ind, bool checkForbidden)
    {
      if (actor?.CurJob == null)
      {
        return false;
      }

      Thing? thing = actor.CurJob.GetTarget(ind).Thing;
      if (thing == null || thing.Destroyed || thing.Spawned)
      {
        return false;
      }

      if (thing.ParentHolder is not Building_ArchoStorage storage
        || !storage.Spawned
        || storage.Destroyed
        || storage.Map != actor.Map)
      {
        return false;
      }

      if (checkForbidden && thing.IsForbidden(actor))
      {
        return false;
      }

      return true;
    }

    private static long ResolveReserveQuantity(Job job, Thing targetThing, int stackCount)
    {
      if (stackCount > 0)
      {
        return stackCount;
      }

      if (job.count > 0)
      {
        return Math.Max(1L, Math.Min(job.count, targetThing.stackCount));
      }

      int queuedCount = FindQueuedCount(job.targetQueueB, job.countQueue, targetThing)
        ?? FindQueuedCount(job.targetQueueA, job.countQueue, targetThing)
        ?? 1;
      return Math.Max(1L, Math.Min(queuedCount, targetThing.stackCount));
    }

    private static int? FindQueuedCount(List<LocalTargetInfo>? queue, List<int>? countQueue, Thing targetThing)
    {
      if (queue == null || countQueue == null)
      {
        return null;
      }

      int limit = Math.Min(queue.Count, countQueue.Count);
      for (int i = 0; i < limit; i++)
      {
        if (queue[i].Thing == targetThing && countQueue[i] > 0)
        {
          return countQueue[i];
        }
      }

      return null;
    }
  }

  /// <summary>
  /// Prevents <see cref="ToilFailConditions.FailOnDespawnedOrNull{T}"/> from aborting jobs
  /// whose target is validly stored inside a spawned <see cref="Building_ArchoStorage"/>.
  /// </summary>
  [HarmonyPatch]
  internal static class FailOnDespawnedOrNullPatch
  {
    [HarmonyTargetMethods]
    public static IEnumerable<MethodBase> TargetMethods()
      => StorageHaulAndSearchPatches.GetFailConditionTargets(nameof(ToilFailConditions.FailOnDespawnedOrNull));

    [HarmonyPostfix]
    public static void Postfix(object __0, TargetIndex __1)
      => StorageHaulAndSearchPatches.WrapLastEndCondition(__0, __1, checkForbidden: false);
  }

  /// <summary>
  /// Prevents <see cref="ToilFailConditions.FailOnDespawnedNullOrForbidden{T}"/> from aborting jobs
  /// whose target is validly stored and unforbidden inside a spawned <see cref="Building_ArchoStorage"/>.
  /// </summary>
  [HarmonyPatch]
  internal static class FailOnDespawnedNullOrForbiddenPatch
  {
    [HarmonyTargetMethods]
    public static IEnumerable<MethodBase> TargetMethods()
      => StorageHaulAndSearchPatches.GetFailConditionTargets(nameof(ToilFailConditions.FailOnDespawnedNullOrForbidden));

    [HarmonyPostfix]
    public static void Postfix(object __0, TargetIndex __1)
      => StorageHaulAndSearchPatches.WrapLastEndCondition(__0, __1, checkForbidden: true);
  }

  /// <summary>
  /// Appends matching stored items when callers populate a list via
  /// <see cref="ListerThings.GetAllThings(ref List{Thing}, Predicate{Thing}, bool)"/>
  /// with <c>lookInHaulSources = true</c>.
  /// </summary>
  [HarmonyPatch]
  internal static class ListerThingsGetAllThingsListPatch
  {
    [HarmonyTargetMethod]
    public static MethodBase? TargetMethod()
      => AccessTools.Method(
        typeof(ListerThings),
        nameof(ListerThings.GetAllThings),
        new[] { typeof(List<Thing>).MakeByRefType(), typeof(Predicate<Thing>), typeof(bool) });

    [HarmonyPostfix]
    public static void Postfix(
      ListerThings __instance,
      ref List<Thing> list,
      Predicate<Thing> validator,
      bool lookInHaulSources)
    {
      if (!lookInHaulSources || list == null)
      {
        return;
      }

      Map? map = MapComponent_ArchoStorageRegistry.ResolveMapForLister(__instance);
      MapComponent_ArchoStorageRegistry.GetForMap(map)?.CollectMatchingItems(null, validator, list);
    }
  }

  /// <summary>
  /// Appends matching stored items when callers populate a list via
  /// <see cref="ListerThings.GetAllThings(ref List{Thing}, ThingRequestGroup, Predicate{Thing}, bool)"/>
  /// with <c>lookInHaulSources = true</c>.
  /// </summary>
  [HarmonyPatch]
  internal static class ListerThingsGetAllThingsGroupListPatch
  {
    [HarmonyTargetMethod]
    public static MethodBase? TargetMethod()
      => AccessTools.Method(
        typeof(ListerThings),
        nameof(ListerThings.GetAllThings),
        new[] { typeof(List<Thing>).MakeByRefType(), typeof(ThingRequestGroup), typeof(Predicate<Thing>), typeof(bool) });

    [HarmonyPostfix]
    public static void Postfix(
      ListerThings __instance,
      ref List<Thing> list,
      ThingRequestGroup group,
      Predicate<Thing> validator,
      bool lookInHaulSources)
    {
      if (!lookInHaulSources || list == null)
      {
        return;
      }

      Map? map = MapComponent_ArchoStorageRegistry.ResolveMapForLister(__instance);
      MapComponent_ArchoStorageRegistry.GetForMap(map)?.CollectMatchingItems(group, validator, list);
    }
  }
}
