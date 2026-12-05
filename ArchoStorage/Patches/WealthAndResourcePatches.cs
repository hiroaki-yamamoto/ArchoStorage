using System;
using System.Collections.Generic;
using ArchoStorage.Core;
using HarmonyLib;
using RimWorld;
using Verse;

namespace ArchoStorage.Patches
{
  /// <summary>
  /// Harmony patches integrating ArchoStorage into RimWorld's colony wealth calculation,
  /// resource counter HUD, and internal refrigeration temperature/suspension checks.
  /// </summary>
  [HarmonyPatch]
  public static class WealthAndResourcePatches
  {
    /// <summary>
    /// Prevents <see cref="WealthWatcher.CalculateWealthItems"/> from recursively walking
    /// up to 50,000+ stored items inside <see cref="Building_ArchoStorage"/> (both when
    /// spawned on the map and when wrapped inside a <see cref="MinifiedThing"/>).
    /// </summary>
    [HarmonyPatch(typeof(WealthWatcher), nameof(WealthWatcher.WealthItemsFilter))]
    [HarmonyPrefix]
    public static bool WealthItemsFilter_Prefix(IThingHolder x, ref bool __result)
    {
      if (x is Building_ArchoStorage)
      {
        __result = false;
        return false;
      }

      if (x is MinifiedThing minified && minified.InnerThing is Building_ArchoStorage)
      {
        __result = false;
        return false;
      }

      return true;
    }

    /// <summary>
    /// Adds cached <see cref="Building_ArchoStorage"/> item market values in O(B) time
    /// for all buildings whose Wealth Count switch is enabled (both spawned and minified).
    /// </summary>
    [HarmonyPatch(typeof(WealthWatcher), "CalculateWealthItems")]
    [HarmonyPostfix]
    public static void CalculateWealthItems_Postfix(Map ___map, ref float __result)
    {
      if (___map == null)
      {
        return;
      }

      MapComponent_ArchoStorageRegistry? registry = MapComponent_ArchoStorageRegistry.GetForMap(___map);
      if (registry != null)
      {
        __result += registry.GetTotalSpawnedTrackedWealth();
      }

      List<Thing> minifiedThings = ___map.listerThings?.ThingsInGroup(ThingRequestGroup.MinifiedThing)
        ?? new List<Thing>();
      for (int i = 0; i < minifiedThings.Count; i++)
      {
        if (minifiedThings[i] is MinifiedThing mt
          && mt.InnerThing is Building_ArchoStorage innerStorage
          && innerStorage.WealthCountEnabled)
        {
          __result += (float)innerStorage.Catalog.TotalMarketValue;
        }
      }
    }

    /// <summary>
    /// Includes items stored inside spawned <see cref="Building_ArchoStorage"/> cores
    /// in RimWorld's left-side <see cref="ResourceCounter"/> readout.
    /// </summary>
    [HarmonyPatch(typeof(ResourceCounter), nameof(ResourceCounter.UpdateResourceCounts))]
    [HarmonyPostfix]
    public static void UpdateResourceCounts_Postfix(
      Map ___map,
      Dictionary<ThingDef, int> ___countedAmounts)
    {
      if (___map == null || ___countedAmounts == null)
      {
        return;
      }

      MapComponent_ArchoStorageRegistry.GetForMap(___map)?.PopulateResourceCounts(___countedAmounts);
    }

    /// <summary>
    /// Reports stored contents as suspended while <see cref="Building_ArchoStorage"/>
    /// is actively refrigerating.
    /// </summary>
    [HarmonyPatch(typeof(ThingOwnerUtility), nameof(ThingOwnerUtility.ContentsSuspended))]
    [HarmonyPostfix]
    public static void ContentsSuspended_Postfix(IThingHolder holder, ref bool __result)
    {
      if (!__result && holder is Building_ArchoStorage storage && storage.IsRefrigerating)
      {
        __result = true;
      }
    }

    /// <summary>
    /// Provides a cryo-stasis fixed temperature (-10 C) for UI inspection of stored
    /// perishables when refrigeration is active.
    /// </summary>
    [HarmonyPatch(typeof(ThingOwnerUtility), nameof(ThingOwnerUtility.TryGetFixedTemperature))]
    [HarmonyPostfix]
    public static void TryGetFixedTemperature_Postfix(
      IThingHolder holder,
      ref float temperature,
      ref bool __result)
    {
      if (!__result && holder is Building_ArchoStorage storage && storage.IsRefrigerating)
      {
        temperature = -10f;
        __result = true;
      }
    }
  }
}
