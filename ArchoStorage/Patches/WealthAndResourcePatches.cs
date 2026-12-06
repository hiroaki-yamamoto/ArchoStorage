using ArchoStorage.Core;
using HarmonyLib;
using RimWorld;
using Verse;

namespace ArchoStorage.Patches
{
  /// <summary>
  /// Harmony patches integrating ArchoStorage into colony wealth calculation in O(B)
  /// (excluding stored map-cell items from per-item MarketValue traversal and adding cached
  /// totals only when Wealth Count is enabled) and handling refrigerated container states.
  /// </summary>
  [HarmonyPatch]
  public static class WealthAndResourcePatches
  {
    /// <summary>
    /// Saves the outer thread-local wealth calculation context to ensure re-entrancy safety.
    /// </summary>
    public readonly struct WealthCalcScope
    {
      internal WealthCalcScope(
        Map? previousMap,
        MapComponent_ArchoStorageRegistry? previousRegistry,
        bool isNested)
      {
        PreviousMap = previousMap;
        PreviousRegistry = previousRegistry;
        IsNested = isNested;
      }

      internal Map? PreviousMap { get; }
      internal MapComponent_ArchoStorageRegistry? PreviousRegistry { get; }
      internal bool IsNested { get; }
    }

    [ThreadStatic]
    private static Map? _wealthCalcMap;

    [ThreadStatic]
    private static MapComponent_ArchoStorageRegistry? _wealthCalcRegistry;

    [ThreadStatic]
    private static List<Thing>? _filteredHaulablesBuffer;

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

      if (x is Thing storedThing && MapComponent_ArchoStorageRegistry.IsStoredItem(storedThing))
      {
        __result = false;
        return false;
      }

      return true;
    }

    /// <summary>
    /// Marks the active map during <c>WealthWatcher.CalculateWealthItems</c> so
    /// <see cref="ListerThings.ThingsInGroup"/> skips per-item market value evaluation
    /// on items resting inside spawned <see cref="Building_ArchoStorage"/> cores.
    /// </summary>
    [HarmonyPatch(typeof(WealthWatcher), "CalculateWealthItems")]
    [HarmonyPrefix]
    public static void CalculateWealthItems_Prefix(Map ___map, out WealthCalcScope __state)
    {
      __state = new WealthCalcScope(_wealthCalcMap, _wealthCalcRegistry, isNested: _wealthCalcMap != null);
      if (___map == null)
      {
        _wealthCalcMap = null;
        _wealthCalcRegistry = null;
        return;
      }

      MapComponent_ArchoStorageRegistry? registry = MapComponent_ArchoStorageRegistry.TryGetExistingForMap(___map);
      if (registry != null && registry.HasSpawnedBuildings)
      {
        _wealthCalcMap = ___map;
        _wealthCalcRegistry = registry;
      }
      else
      {
        _wealthCalcMap = null;
        _wealthCalcRegistry = null;
      }
    }

    /// <summary>
    /// Restores the outer wealth calculation context even if an exception occurs.
    /// </summary>
    [HarmonyPatch(typeof(WealthWatcher), "CalculateWealthItems")]
    [HarmonyFinalizer]
    public static void CalculateWealthItems_Finalizer(WealthCalcScope __state)
    {
      _wealthCalcMap = __state.PreviousMap;
      _wealthCalcRegistry = __state.PreviousRegistry;
      if (!__state.IsNested)
      {
        _filteredHaulablesBuffer?.Clear();
      }
    }

    /// <summary>
    /// Filters out items resting on <see cref="Building_ArchoStorage"/> cells during
    /// <c>WealthWatcher.CalculateWealthItems</c> so they are counted once via
    /// cached <see cref="Building_ArchoStorage.Catalog"/> totals according to each
    /// building's Wealth Count switch.
    /// </summary>
    [HarmonyPatch(typeof(ListerThings), nameof(ListerThings.ThingsInGroup))]
    [HarmonyPostfix]
    public static void ThingsInGroup_WealthFilter_Postfix(
      ListerThings __instance,
      ThingRequestGroup group,
      ref List<Thing> __result)
    {
      Map? map = _wealthCalcMap;
      MapComponent_ArchoStorageRegistry? registry = _wealthCalcRegistry;
      if (map == null
        || registry == null
        || group != ThingRequestGroup.HaulableEver
        || __instance != map.listerThings
        || __result == null
        || __result.Count == 0)
      {
        return;
      }

      List<Thing> buffer = _filteredHaulablesBuffer ??= new List<Thing>();
      buffer.Clear();
      for (int i = 0; i < __result.Count; i++)
      {
        Thing t = __result[i];
        if (t == null)
        {
          continue;
        }

        if (t.Spawned && registry.TryGetStorageAtCell(t.Position) != null)
        {
          continue;
        }

        buffer.Add(t);
      }

      __result = buffer;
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

      double addedWealth = 0d;
      MapComponent_ArchoStorageRegistry? registry = MapComponent_ArchoStorageRegistry.TryGetExistingForMap(___map);
      if (registry != null)
      {
        addedWealth += registry.GetTotalSpawnedTrackedWealth();
      }

      List<Thing>? minifiedThings = ___map.listerThings?.ThingsInGroup(ThingRequestGroup.MinifiedThing);
      if (minifiedThings != null)
      {
        for (int i = 0; i < minifiedThings.Count; i++)
        {
          if (minifiedThings[i] is MinifiedThing mt
            && mt.InnerThing is Building_ArchoStorage innerStorage
            && innerStorage.WealthCountEnabled)
          {
            addedWealth += innerStorage.Catalog.TotalMarketValue;
          }
        }
      }

      if (addedWealth > 0d)
      {
        double combined = __result + addedWealth;
        __result = combined > float.MaxValue ? float.MaxValue : (float)combined;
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
