using ArchoStorage.Core;
using ArchoStorage.Domain;
using HarmonyLib;
using RimWorld;
using Verse;

namespace ArchoStorage.Patches
{
  /// <summary>
  /// Harmony patches integrating ArchoStorage into colony wealth calculation in O(B + M)
  /// (leaving vanilla calculation intact when Count Wealth is enabled on spawned cores,
  /// subtracting cached stored market value when disabled on spawned cores, and adding
  /// stashed market value for minified cores with Count Wealth enabled) and handling
  /// refrigerated container states.
  /// </summary>
  [HarmonyPatch]
  public static class WealthAndResourcePatches
  {
    /// <summary>
    /// Prevents <c>WealthWatcher.CalculateWealthItems</c> from recursively walking
    /// stashed items inside <see cref="Building_ArchoStorage"/> (e.g., when minified).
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
    /// Adjusts <c>WealthWatcher.CalculateWealthItems</c> in O(B + M) time:
    /// spawned cores with Count Wealth enabled already have their cell items counted by
    /// vanilla RimWorld (so no adjustment is applied), spawned cores with Count Wealth
    /// disabled subtract their cached stored market value, and minified cores with Count
    /// Wealth enabled add their cached stashed market value.
    /// </summary>
    [HarmonyPatch(typeof(WealthWatcher), "CalculateWealthItems")]
    [HarmonyPostfix]
    public static void CalculateWealthItems_Postfix(Map ___map, ref float __result)
    {
      if (___map == null)
      {
        return;
      }

      MapComponent_ArchoStorageRegistry? registry = MapComponent_ArchoStorageRegistry.TryGetExistingForMap(___map);
      double spawnedExcludedWealth = registry != null ? registry.GetTotalSpawnedExcludedWealth() : 0d;

      double minifiedIncludedWealth = 0d;
      List<Thing>? minifiedThings = ___map.listerThings?.ThingsInGroup(ThingRequestGroup.MinifiedThing);
      if (minifiedThings != null)
      {
        for (int i = 0; i < minifiedThings.Count; i++)
        {
          if (minifiedThings[i] is MinifiedThing mt
            && mt.InnerThing is Building_ArchoStorage innerStorage
            && innerStorage.WealthCountEnabled
            && (___map.fogGrid == null || !mt.PositionHeld.Fogged(___map)))
          {
            minifiedIncludedWealth += innerStorage.Catalog.TotalMarketValue;
          }
        }
      }

      if (spawnedExcludedWealth > 0d || minifiedIncludedWealth > 0d)
      {
        __result = MapAccountingCoordinator.AdjustItemWealth(
          __result,
          spawnedExcludedWealth,
          minifiedIncludedWealth);
      }
    }

    /// <summary>
    /// Reports stashed contents as suspended while <see cref="Building_ArchoStorage"/>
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
    /// Provides a cryo-stasis fixed temperature (-10 C) for UI inspection of stashed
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
