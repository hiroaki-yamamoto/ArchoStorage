using System;
using System.Collections.Generic;
using ArchoStorage.Core;
using HarmonyLib;
using RimWorld;
using Verse;

namespace ArchoStorage.Patches
{
  /// <summary>
  /// Harmony patches ensuring trade transfers and external stack splits/merges on
  /// <see cref="Building_ArchoStorage"/> cells preserve vanilla stack limits and keep
  /// <see cref="Building_ArchoStorage.Catalog"/> synchronized in O(1).
  /// </summary>
  [HarmonyPatch]
  public static class TradeAndCaravanPatches
  {
    [ThreadStatic]
    private static bool _inGiveSoldThing;

    /// <summary>
    /// Safely extracts and stack-normalizes items sold from a <see cref="Building_ArchoStorage"/>
    /// cell to a ground caravan/visitor trader, keeping stacks within <c>def.stackLimit</c>.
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
    /// cell to an orbital trade ship, keeping stacks within <c>def.stackLimit</c>.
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
    /// Keeps <see cref="Building_ArchoStorage"/> catalog totals synchronized when
    /// external code splits an item resting on a storage cell (e.g., <see cref="TradeUtility.LaunchSilver"/>,
    /// hauling, crafting, or caravan packing).
    /// </summary>
    [HarmonyPatch(typeof(Thing), nameof(Thing.SplitOff))]
    [HarmonyPostfix]
    public static void Thing_SplitOff_Postfix(Thing __instance, Thing __result)
    {
      if (__result == null || __instance == __result)
      {
        return;
      }

      if (MapComponent_ArchoStorageRegistry.TryGetOwningStorage(__instance, __instance.Map, out Building_ArchoStorage? storage)
        && storage != null)
      {
        storage.NotifyMapItemStackMutated(__instance);
      }
    }

    /// <summary>
    /// Keeps <see cref="Building_ArchoStorage"/> catalog totals synchronized when
    /// external code merges into an item resting on a storage cell.
    /// </summary>
    [HarmonyPatch(typeof(Thing), nameof(Thing.TryAbsorbStack))]
    [HarmonyPostfix]
    public static void Thing_TryAbsorbStack_Postfix(Thing __instance, bool __result)
    {
      if (!__result)
      {
        return;
      }

      if (MapComponent_ArchoStorageRegistry.TryGetOwningStorage(__instance, __instance.Map, out Building_ArchoStorage? storage)
        && storage != null)
      {
        storage.NotifyMapItemStackMutated(__instance);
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

      if (MapComponent_ArchoStorageRegistry.TryGetOwningStorage(toGive, toGive.Map, out Building_ArchoStorage? storage)
        && storage != null)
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
      // on an over-limit stack before passing it to GiveSoldThingToTrader.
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
  }
}
