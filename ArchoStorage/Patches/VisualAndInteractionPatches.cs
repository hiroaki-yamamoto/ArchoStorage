using ArchoStorage.Core;
using ArchoStorage.Domain;
using HarmonyLib;
using RimWorld;
using Verse;

namespace ArchoStorage.Patches
{
  /// <summary>
  /// Harmony patches keeping items stored on <see cref="Building_ArchoStorage"/> cells
  /// 100% transparent (no mesh, dynamic draw, GUI stack label, overlay, or tooltip),
  /// unselectable directly by clicks or drag boxes, and frozen while refrigerated.
  /// </summary>
  [HarmonyPatch]
  public static class VisualAndInteractionPatches
  {
    private static bool IsRefrigeratedStoredItem(Thing? thing)
    {
      if (thing == null || !thing.Spawned || thing.Destroyed || thing.def.category != ThingCategory.Item)
      {
        return false;
      }

      Building_ArchoStorage? storage = MapComponent_ArchoStorageRegistry.TryGetStorageAt(thing.Map, thing.Position);
      return storage != null && storage.IsRefrigerating;
    }

    // --- Visual Suppression (100% Transparent) ---

    [HarmonyPatch(typeof(Thing), nameof(Thing.Print))]
    [HarmonyPrefix]
    public static bool Thing_Print_Prefix(Thing __instance)
    {
      return !MapComponent_ArchoStorageRegistry.IsStoredItem(__instance);
    }

    [HarmonyPatch(typeof(ThingWithComps), nameof(ThingWithComps.Print))]
    [HarmonyPrefix]
    public static bool ThingWithComps_Print_Prefix(ThingWithComps __instance)
    {
      return !MapComponent_ArchoStorageRegistry.IsStoredItem(__instance);
    }

    [HarmonyPatch(typeof(Thing), "DrawAt")]
    [HarmonyPrefix]
    public static bool Thing_DrawAt_Prefix(Thing __instance)
    {
      return !MapComponent_ArchoStorageRegistry.IsStoredItem(__instance);
    }

    [HarmonyPatch(typeof(ThingWithComps), "DrawAt")]
    [HarmonyPrefix]
    public static bool ThingWithComps_DrawAt_Prefix(ThingWithComps __instance)
    {
      return !MapComponent_ArchoStorageRegistry.IsStoredItem(__instance);
    }

    [HarmonyPatch(typeof(MinifiedThing), nameof(MinifiedThing.Print))]
    [HarmonyPrefix]
    public static bool MinifiedThing_Print_Prefix(MinifiedThing __instance)
    {
      return !MapComponent_ArchoStorageRegistry.IsStoredItem(__instance);
    }

    [HarmonyPatch(typeof(MinifiedThing), "DrawAt")]
    [HarmonyPrefix]
    public static bool MinifiedThing_DrawAt_Prefix(MinifiedThing __instance)
    {
      return !MapComponent_ArchoStorageRegistry.IsStoredItem(__instance);
    }

    [HarmonyPatch(typeof(Thing), nameof(Thing.DynamicDrawPhaseAt))]
    [HarmonyPrefix]
    public static bool Thing_DynamicDrawPhaseAt_Prefix(Thing __instance)
    {
      return !MapComponent_ArchoStorageRegistry.IsStoredItem(__instance);
    }

    [HarmonyPatch(typeof(Thing), nameof(Thing.DrawNowAt))]
    [HarmonyPrefix]
    public static bool Thing_DrawNowAt_Prefix(Thing __instance)
    {
      return !MapComponent_ArchoStorageRegistry.IsStoredItem(__instance);
    }

    [HarmonyPatch(typeof(Thing), nameof(Thing.DrawGUIOverlay))]
    [HarmonyPrefix]
    public static bool Thing_DrawGUIOverlay_Prefix(Thing __instance)
    {
      return !MapComponent_ArchoStorageRegistry.IsStoredItem(__instance);
    }

    [HarmonyPatch(typeof(ThingWithComps), nameof(ThingWithComps.DrawGUIOverlay))]
    [HarmonyPrefix]
    public static bool ThingWithComps_DrawGUIOverlay_Prefix(ThingWithComps __instance)
    {
      return !MapComponent_ArchoStorageRegistry.IsStoredItem(__instance);
    }

    [HarmonyPatch(typeof(OverlayDrawer), nameof(OverlayDrawer.DrawOverlay))]
    [HarmonyPrefix]
    public static bool OverlayDrawer_DrawOverlay_Prefix(Thing t)
    {
      return !MapComponent_ArchoStorageRegistry.IsStoredItem(t);
    }

    [HarmonyPatch(typeof(OverlayDrawer), "RenderForbiddenOverlay")]
    [HarmonyPrefix]
    public static bool OverlayDrawer_RenderForbiddenOverlay_Prefix(Thing t)
    {
      return !MapComponent_ArchoStorageRegistry.IsStoredItem(t);
    }

    [HarmonyPatch(typeof(OverlayDrawer), "RenderForbiddenBigOverlay")]
    [HarmonyPrefix]
    public static bool OverlayDrawer_RenderForbiddenBigOverlay_Prefix(Thing t)
    {
      return !MapComponent_ArchoStorageRegistry.IsStoredItem(t);
    }

    [HarmonyPatch(typeof(DynamicDrawManager), nameof(DynamicDrawManager.RegisterDrawable))]
    [HarmonyPrefix]
    public static bool DynamicDrawManager_RegisterDrawable_Prefix(Thing t)
    {
      return !MapComponent_ArchoStorageRegistry.IsStoredItem(t);
    }

    [HarmonyPatch(typeof(TooltipGiverList), nameof(TooltipGiverList.Notify_ThingSpawned))]
    [HarmonyPrefix]
    public static bool TooltipGiverList_NotifyThingSpawned_Prefix(Thing t)
    {
      return !MapComponent_ArchoStorageRegistry.IsStoredItem(t);
    }

    // --- Direct Selection Prevention ---

    [HarmonyPatch(typeof(GenUI), nameof(GenUI.ThingsUnderMouse))]
    [HarmonyPostfix]
    public static void GenUI_ThingsUnderMouse_Postfix(List<Thing> __result)
    {
      if (__result == null || __result.Count == 0)
      {
        return;
      }

      for (int i = __result.Count - 1; i >= 0; i--)
      {
        if (MapComponent_ArchoStorageRegistry.IsStoredItem(__result[i]))
        {
          __result.RemoveAt(i);
        }
      }
    }

    [HarmonyPatch(typeof(Selector), nameof(Selector.SelectableObjectsAt))]
    [HarmonyPostfix]
    public static void Selector_SelectableObjectsAt_Postfix(ref IEnumerable<object> __result)
    {
      if (__result == null)
      {
        return;
      }

      __result = FilterOutStoredItems(__result);
    }

    [HarmonyPatch(typeof(Selector), "SelectableObjectsUnderMouse")]
    [HarmonyPostfix]
    public static void Selector_SelectableObjectsUnderMouse_Postfix(ref IEnumerable<object> __result)
    {
      if (__result == null)
      {
        return;
      }

      __result = FilterOutStoredItems(__result);
    }

    [HarmonyPatch(typeof(Selector), "SelectInternal")]
    [HarmonyPrefix]
    public static bool Selector_SelectInternal_Prefix(object obj)
    {
      return obj is not Thing t || !MapComponent_ArchoStorageRegistry.IsStoredItem(t);
    }

    [HarmonyPatch(typeof(SlotGroup), nameof(SlotGroup.HeldThings), MethodType.Getter)]
    [HarmonyPrefix]
    public static bool SlotGroup_HeldThings_Prefix(SlotGroup __instance, ref IEnumerable<Thing> __result)
    {
      if (StoredThingGizmoPolicy.ShouldSuppressSlotGroupHeldThings(__instance?.parent is Building_ArchoStorage))
      {
        __result = Array.Empty<Thing>();
        return false;
      }

      return true;
    }

    // --- Cryo-Stasis Refrigeration Halting Rot & Temperature Damage ---

    [HarmonyPatch(typeof(CompRottable), nameof(CompRottable.CompTickRare))]
    [HarmonyPrefix]
    public static bool CompRottable_CompTickRare_Prefix(CompRottable __instance)
    {
      return !IsRefrigeratedStoredItem(__instance.parent);
    }

    [HarmonyPatch(typeof(CompRottable), nameof(CompRottable.CompTickInterval))]
    [HarmonyPrefix]
    public static bool CompRottable_CompTickInterval_Prefix(CompRottable __instance)
    {
      return !IsRefrigeratedStoredItem(__instance.parent);
    }

    [HarmonyPatch(typeof(CompTemperatureDamaged), nameof(CompTemperatureDamaged.CompTick))]
    [HarmonyPrefix]
    public static bool CompTemperatureDamaged_CompTick_Prefix(CompTemperatureDamaged __instance)
    {
      return !IsRefrigeratedStoredItem(__instance.parent);
    }

    [HarmonyPatch(typeof(CompTemperatureDamaged), nameof(CompTemperatureDamaged.CompTickRare))]
    [HarmonyPrefix]
    public static bool CompTemperatureDamaged_CompTickRare_Prefix(CompTemperatureDamaged __instance)
    {
      return !IsRefrigeratedStoredItem(__instance.parent);
    }

    private static IEnumerable<object> FilterOutStoredItems(IEnumerable<object> source)
    {
      foreach (object obj in source)
      {
        if (obj is Thing t && MapComponent_ArchoStorageRegistry.IsStoredItem(t))
        {
          continue;
        }

        yield return obj;
      }
    }
  }
}
