using ArchoStorage.Core;
using ArchoStorage.Domain;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace ArchoStorage.Patches
{
  /// <summary>
  /// Harmony patches enabling multi-pawn concurrent hauling into and out of
  /// <see cref="Building_ArchoStorage"/> cells, safe cell stack-space reporting beyond
  /// vanilla stack limits, merge-loop prevention, and virtual reservations.
  /// </summary>
  [HarmonyPatch]
  public static class StorageHaulAndSearchPatches
  {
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
    /// Reports non-overflowing available stack space on <see cref="Building_ArchoStorage"/>
    /// cells even when physical stacks on the cell exceed vanilla <c>def.stackLimit</c>.
    /// </summary>
    [HarmonyPatch(typeof(GridsUtility), nameof(GridsUtility.GetItemStackSpaceLeftFor))]
    [HarmonyPrefix]
    public static bool GetItemStackSpaceLeftFor_Prefix(IntVec3 c, Map map, ref int __result)
    {
      if (map != null && MapComponent_ArchoStorageRegistry.TryGetStorageAt(map, c) != null)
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
    /// Prevents RimWorld's container-hauling and reinstall pipelines from treating
    /// <see cref="Building_ArchoStorage"/>'s internal uninstall-stash container as an
    /// interactable drop-in container when spawned.
    /// </summary>
    [HarmonyPatch(typeof(ThingOwnerUtility), nameof(ThingOwnerUtility.TryGetInnerInteractableThingOwner), typeof(Thing))]
    [HarmonyPostfix]
    public static void TryGetInnerInteractableThingOwner_Postfix(Thing thing, ref ThingOwner? __result)
    {
      if (__result != null
        && StorageOwnershipPolicy.ShouldSuppressInteractableThingOwner(thing is Building_ArchoStorage))
      {
        __result = null;
      }
    }

    /// <summary>
    /// Allows multiple haulers to deliver items simultaneously to cells of an
    /// <see cref="Building_ArchoStorage"/> without cell-occupancy or stack-limit blocks.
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

      Building_ArchoStorage? storage = MapComponent_ArchoStorageRegistry.TryGetStorageAt(map, c);
      if (storage != null && storage.Accepts(thing))
      {
        __result = true;
      }
    }

    /// <summary>
    /// Prevents vanilla <see cref="WorkGiver_Merge"/> from attempting to merge stacks
    /// between the 4 cells of a <see cref="Building_ArchoStorage"/>.
    /// </summary>
    [HarmonyPatch(typeof(ListerMergeables), "ShouldBeMergeable")]
    [HarmonyPostfix]
    public static void ShouldBeMergeable_Postfix(Thing t, ref bool __result)
    {
      if (__result && MapComponent_ArchoStorageRegistry.IsStoredItem(t))
      {
        __result = false;
      }
    }

    /// <summary>
    /// Allows multiple pawns to reserve cells on a <see cref="Building_ArchoStorage"/>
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
      if (target.HasThing
        && MapComponent_ArchoStorageRegistry.TryGetOwningStorage(target.Thing, ___map, out Building_ArchoStorage? storage)
        && storage != null)
      {
        if (claimant == null || target.Thing.Destroyed)
        {
          __result = false;
          return false;
        }

        long needed = stackCount > 0 ? stackCount : 1;
        ItemGroupKey key = storage.GetOrCreateItemKey(target.Thing);
        long available = storage.Catalog.GetAvailableCountForJob(key, GetClaimantJobId(claimant));

        __result = available >= needed;
        return false;
      }

      if (!target.HasThing && target.Cell.IsValid && ___map != null)
      {
        if (MapComponent_ArchoStorageRegistry.TryGetStorageAt(___map, target.Cell) != null)
        {
          __result = true;
          return false;
        }
      }

      return true;
    }

    /// <summary>
    /// Reports unreserved stored stack count for <see cref="ReservationManager.CanReserveStack"/>
    /// when targeting an item inside <see cref="Building_ArchoStorage"/>, treating the querying
    /// claimant's active job reservation as available to itself (matching vanilla semantics).
    /// </summary>
    [HarmonyPatch(typeof(ReservationManager), nameof(ReservationManager.CanReserveStack))]
    [HarmonyPrefix]
    public static bool CanReserveStack_Prefix(
      Map ___map,
      Pawn claimant,
      LocalTargetInfo target,
      ref int __result)
    {
      if (target.HasThing
        && MapComponent_ArchoStorageRegistry.TryGetOwningStorage(target.Thing, ___map, out Building_ArchoStorage? storage)
        && storage != null)
      {
        if (claimant == null || target.Thing.Destroyed)
        {
          __result = 0;
          return false;
        }

        ItemGroupKey key = storage.GetOrCreateItemKey(target.Thing);
        __result = storage.Catalog.GetReservableStackCountForJob(
          key,
          GetClaimantJobId(claimant),
          target.Thing.stackCount);
        return false;
      }

      return true;
    }

    private static int? GetClaimantJobId(Pawn claimant)
    {
      return claimant.jobs?.curDriver != null ? claimant.CurJob?.loadID : null;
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
      if (target.HasThing
        && MapComponent_ArchoStorageRegistry.TryGetOwningStorage(target.Thing, ___map, out Building_ArchoStorage? storage)
        && storage != null)
      {
        if (claimant == null || job == null || target.Thing.Destroyed)
        {
          __result = false;
          return false;
        }

        long qty = ResolveReserveQuantity(job, target.Thing, stackCount);
        ItemGroupKey key = storage.GetOrCreateItemKey(target.Thing);
        string pawnId = claimant.ThingID ?? claimant.GetUniqueLoadID();
        __result = storage.Catalog.TryReserve(job.loadID, pawnId, key, qty);
        return false;
      }

      if (!target.HasThing && target.Cell.IsValid && ___map != null)
      {
        if (MapComponent_ArchoStorageRegistry.TryGetStorageAt(___map, target.Cell) != null)
        {
          __result = true;
          return false;
        }
      }

      return true;
    }

    /// <summary>
    /// Releases virtual reservations when <see cref="ReservationManager.Release"/> is called
    /// for an item or cell managed by <see cref="Building_ArchoStorage"/>, and skips vanilla
    /// release when no matching vanilla reservation exists so unconditional callers (such as
    /// <see cref="Toils_Tend.PickupMedicine"/> or <see cref="Toils_Reserve.Release"/>) do not
    /// log false "wasn't reserved" errors.
    /// </summary>
    [HarmonyPatch(typeof(ReservationManager), nameof(ReservationManager.Release))]
    [HarmonyPrefix]
    public static bool Release_Prefix(
      Map ___map,
      List<ReservationManager.Reservation>? ___reservations,
      LocalTargetInfo target,
      Pawn claimant,
      Job? job)
    {
      if (target.HasThing)
      {
        if (MapComponent_ArchoStorageRegistry.TryGetOwningStorage(target.Thing, ___map, out Building_ArchoStorage? storage)
          && storage != null)
        {
          if (job != null)
          {
            storage.Catalog.ReleaseReservation(job.loadID, storage.GetOrCreateItemKey(target.Thing));
          }

          return StorageOwnershipPolicy.ShouldForwardReservationReleaseToVanilla(
            HasVanillaReservation(___reservations, target, claimant, job),
            isArchoStorageManagedTarget: true);
        }

        if (job != null && ___map != null)
        {
          MapComponent_ArchoStorageRegistry? registry = MapComponent_ArchoStorageRegistry.TryGetExistingForMap(___map);
          if (registry != null && AnyStorageHasActiveReservations(registry))
          {
            if (HasVanillaReservation(___reservations, target, claimant, job))
            {
              return true;
            }

            long released = target.Thing.def != null
              ? ReleaseReservationForKeyAcrossBuildings(registry, job.loadID, ItemGroupKeyFactory.Create(target.Thing))
              : 0L;
            if (released == 0L)
            {
              released = ReleaseReservationAcrossBuildings(registry, job.loadID);
            }
            return StorageOwnershipPolicy.ShouldForwardReservationReleaseToVanilla(
              hasVanillaReservation: false,
              isArchoStorageManagedTarget: released > 0);
          }
        }

        return true;
      }

      if (target.Cell.IsValid
        && ___map != null
        && MapComponent_ArchoStorageRegistry.TryGetStorageAt(___map, target.Cell) != null)
      {
        return StorageOwnershipPolicy.ShouldForwardReservationReleaseToVanilla(
          HasVanillaReservation(___reservations, target, claimant, job),
          isArchoStorageManagedTarget: true);
      }

      return true;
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

      MapComponent_ArchoStorageRegistry? registry = MapComponent_ArchoStorageRegistry.TryGetExistingForMap(___map);
      if (registry != null)
      {
        ReleaseReservationAcrossBuildings(registry, job.loadID);
      }
    }

    private static bool HasVanillaReservation(
      List<ReservationManager.Reservation>? reservations,
      LocalTargetInfo target,
      Pawn? claimant,
      Job? job)
    {
      if (reservations == null || reservations.Count == 0)
      {
        return false;
      }

      for (int i = 0; i < reservations.Count; i++)
      {
        ReservationManager.Reservation r = reservations[i];
        if (r != null && r.Target == target && r.Claimant == claimant && r.Job == job)
        {
          return true;
        }
      }

      return false;
    }

    private static bool AnyStorageHasActiveReservations(MapComponent_ArchoStorageRegistry registry)
    {
      if (!registry.HasSpawnedBuildings)
      {
        return false;
      }

      IReadOnlyList<Building_ArchoStorage> buildings = registry.GetSpawnedBuildingsSnapshot();
      for (int i = 0; i < buildings.Count; i++)
      {
        Building_ArchoStorage b = buildings[i];
        if (b != null && b.Spawned && !b.Destroyed && b.Catalog.HasActiveReservations)
        {
          return true;
        }
      }

      return false;
    }

    private static long ReleaseReservationForKeyAcrossBuildings(
      MapComponent_ArchoStorageRegistry registry,
      int jobId,
      ItemGroupKey key)
    {
      if (!registry.HasSpawnedBuildings)
      {
        return 0L;
      }

      long totalReleased = 0L;
      IReadOnlyList<Building_ArchoStorage> buildings = registry.GetSpawnedBuildingsSnapshot();
      for (int i = 0; i < buildings.Count; i++)
      {
        Building_ArchoStorage b = buildings[i];
        if (b != null && b.Spawned && !b.Destroyed)
        {
          totalReleased += b.Catalog.ReleaseReservation(jobId, key);
        }
      }

      return totalReleased;
    }

    private static long ReleaseReservationAcrossBuildings(MapComponent_ArchoStorageRegistry registry, int jobId)
    {
      if (!registry.HasSpawnedBuildings)
      {
        return 0L;
      }

      long totalReleased = 0L;
      IReadOnlyList<Building_ArchoStorage> buildings = registry.GetSpawnedBuildingsSnapshot();
      for (int i = 0; i < buildings.Count; i++)
      {
        Building_ArchoStorage b = buildings[i];
        if (b != null && b.Spawned && !b.Destroyed)
        {
          totalReleased += b.Catalog.ReleaseReservation(jobId);
        }
      }

      return totalReleased;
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
      Map ___map,
      LocalTargetInfo target,
      Pawn claimant,
      Job? job,
      ref bool __result)
    {
      if (target.HasThing
        && MapComponent_ArchoStorageRegistry.TryGetOwningStorage(target.Thing, ___map, out Building_ArchoStorage? storage)
        && storage != null)
      {
        if (claimant == null || target.Thing.Destroyed)
        {
          __result = false;
          return false;
        }

        ItemGroupKey key = storage.GetOrCreateItemKey(target.Thing);
        string pawnId = claimant.ThingID ?? claimant.GetUniqueLoadID();
        __result = storage.Catalog.HasReservation(pawnId, key, job?.loadID);
        return false;
      }

      return true;
    }

    /// <summary>
    /// Releases the virtual reservation on arrival and falls back to a matching stored stack
    /// if another concurrent hauler consumed the original target stack in the meantime.
    /// </summary>
    [HarmonyPatch(typeof(Toils_Haul), nameof(Toils_Haul.StartCarryThing))]
    [HarmonyPostfix]
    public static void StartCarryThing_Postfix(TargetIndex haulableInd, ref Toil __result)
      => WrapPickupToil(ref __result, haulableInd);

    /// <summary>
    /// Wraps <see cref="Toils_Ingest.PickupIngestible"/> to release virtual reservations and
    /// substitute an equivalent live stored stack if the original stack was merged or consumed.
    /// </summary>
    [HarmonyPatch(typeof(Toils_Ingest), nameof(Toils_Ingest.PickupIngestible), typeof(TargetIndex), typeof(Pawn))]
    [HarmonyPostfix]
    public static void PickupIngestible_Postfix(TargetIndex ind, ref Toil __result)
      => WrapPickupToil(ref __result, ind);

    /// <summary>
    /// Wraps <see cref="Toils_Tend.PickupMedicine"/> to release virtual reservations and
    /// substitute an equivalent live stored stack if the original stack was merged or consumed.
    /// </summary>
    [HarmonyPatch(typeof(Toils_Tend), nameof(Toils_Tend.PickupMedicine), typeof(TargetIndex), typeof(Pawn))]
    [HarmonyPostfix]
    public static void PickupMedicine_Postfix(TargetIndex ind, ref Toil __result)
      => WrapPickupToil(ref __result, ind);

    /// <summary>
    /// Wraps <see cref="Toils_Haul.TakeToInventory(TargetIndex, int)"/> to release virtual
    /// reservations and substitute an equivalent live stored stack if needed.
    /// </summary>
    [HarmonyPatch(typeof(Toils_Haul), nameof(Toils_Haul.TakeToInventory), typeof(TargetIndex), typeof(int))]
    [HarmonyPostfix]
    public static void TakeToInventoryInt_Postfix(TargetIndex ind, ref Toil __result)
      => WrapPickupToil(ref __result, ind);

    /// <summary>
    /// Wraps <see cref="Toils_Haul.TakeToInventory(TargetIndex, Func{int})"/> to release virtual
    /// reservations and substitute an equivalent live stored stack if needed.
    /// </summary>
    [HarmonyPatch(typeof(Toils_Haul), nameof(Toils_Haul.TakeToInventory), typeof(TargetIndex), typeof(Func<int>))]
    [HarmonyPostfix]
    public static void TakeToInventoryFunc_Postfix(TargetIndex ind, ref Toil __result)
      => WrapPickupToil(ref __result, ind);

    private static void WrapPickupToil(ref Toil __result, TargetIndex targetInd)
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
        if (actor != null && curJob != null && actor.Map != null)
        {
          Thing? targetThing = curJob.GetTarget(targetInd).Thing;
          if (targetThing != null)
          {
            if (MapComponent_ArchoStorageRegistry.TryGetOwningStorage(targetThing, actor.Map, out Building_ArchoStorage? storage)
              && storage != null)
            {
              storage.Catalog.ReleaseReservation(curJob.loadID, storage.GetOrCreateItemKey(targetThing));
            }
            else if ((targetThing.Destroyed || !targetThing.Spawned) && targetThing.def != null)
            {
              TrySubstituteStoredStack(actor, curJob, targetInd, targetThing);
            }
          }
        }

        originalInit?.Invoke();
      };
    }

    private static void TrySubstituteStoredStack(
      Pawn actor,
      Job curJob,
      TargetIndex targetInd,
      Thing originalTarget)
    {
      MapComponent_ArchoStorageRegistry? registry = MapComponent_ArchoStorageRegistry.TryGetExistingForMap(actor.Map);
      if (registry == null || !registry.HasSpawnedBuildings)
      {
        return;
      }

      ItemGroupKey key = ItemGroupKeyFactory.Create(originalTarget);

      // O(1) direct lookup at the target item's last known cell before falling back to nearby scan.
      if (originalTarget.Position.IsValid)
      {
        Building_ArchoStorage? directStorage = registry.TryGetStorageAtCell(originalTarget.Position);
        if (directStorage != null && directStorage.Spawned && !directStorage.Destroyed)
        {
          Thing? directReplacement = directStorage.FindAvailableItemForJob(key);
          if (directReplacement != null)
          {
            directStorage.Catalog.ReleaseReservation(curJob.loadID, key);
            curJob.SetTarget(targetInd, directReplacement);
            return;
          }
        }
      }

      IReadOnlyList<Building_ArchoStorage> buildings = registry.GetSpawnedBuildingsSnapshot();
      for (int i = 0; i < buildings.Count; i++)
      {
        Building_ArchoStorage b = buildings[i];
        if (b == null || !b.Spawned || b.Destroyed)
        {
          continue;
        }

        if (b.OccupiedRect().ExpandedBy(1).Contains(actor.Position)
          || actor.Position.DistanceToSquared(b.Position) <= 16f)
        {
          Thing? replacement = b.FindAvailableItemForJob(key);
          if (replacement != null)
          {
            b.Catalog.ReleaseReservation(curJob.loadID, key);
            curJob.SetTarget(targetInd, replacement);
            return;
          }
        }
      }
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
}
