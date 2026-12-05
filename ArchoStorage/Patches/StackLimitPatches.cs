using System;
using ArchoStorage.Core;
using ArchoStorage.Domain;
using HarmonyLib;
using Verse;

namespace ArchoStorage.Patches
{
  /// <summary>
  /// Harmony patches that dynamically elevate <see cref="ThingDef.stackLimit"/> to match
  /// <see cref="Thing.stackCount"/> solely while an oversized item stored inside a
  /// <see cref="Building_ArchoStorage"/> runs <c>PostMapInit</c> or <c>SpawnSetup</c>,
  /// preventing load-time truncation (e.g., Vanilla Expanded PipeSystem's <c>PostMapInit</c> check)
  /// without affecting unstored items or post-init stack limits.
  /// </summary>
  [HarmonyPatch]
  public static class StackLimitPatches
  {
    private static readonly DynamicStackLimitCoordinator<ThingDef> Coordinator = new();
    private static readonly Func<ThingDef, int> GetStackLimit = static def => def.stackLimit;
    private static readonly Action<ThingDef, int> SetStackLimit = static (def, limit) => def.stackLimit = limit;

    /// <summary>
    /// Temporarily raises <c>__instance.def.stackLimit</c> before <see cref="Thing.PostMapInit"/>
    /// (and any mod prefixes such as PipeSystem) when <paramref name="__instance"/> is stored in
    /// a <see cref="Building_ArchoStorage"/> and exceeds its definition's stack limit.
    /// </summary>
    [HarmonyPatch(typeof(Thing), nameof(Thing.PostMapInit))]
    [HarmonyPrefix]
    [HarmonyPriority(Priority.First)]
    [HarmonyBefore("OskarPotocki.VFECore", "OskarPotocki.VanillaExpandedFramework", "PipeSystem")]
    public static void Thing_PostMapInit_Prefix(
      Thing __instance,
      out DynamicStackLimitCoordinator<ThingDef>.Lease __state)
    {
      __state = EnterForPostMapInit(__instance);
    }

    /// <summary>
    /// Restores the original <see cref="ThingDef.stackLimit"/> immediately after
    /// <see cref="Thing.PostMapInit"/> completes or throws.
    /// </summary>
    [HarmonyPatch(typeof(Thing), nameof(Thing.PostMapInit))]
    [HarmonyFinalizer]
    [HarmonyPriority(Priority.Last)]
    public static void Thing_PostMapInit_Finalizer(
      ref DynamicStackLimitCoordinator<ThingDef>.Lease __state)
    {
      Coordinator.Exit(ref __state, SetStackLimit);
    }

    /// <summary>
    /// Temporarily raises <c>__instance.def.stackLimit</c> around <see cref="ThingWithComps.PostMapInit"/>
    /// so both <see cref="Thing.PostMapInit"/> and component <c>PostMapInit</c> hooks observe a
    /// consistent stack limit for oversized stored items.
    /// </summary>
    [HarmonyPatch(typeof(ThingWithComps), nameof(ThingWithComps.PostMapInit))]
    [HarmonyPrefix]
    [HarmonyPriority(Priority.First)]
    [HarmonyBefore("OskarPotocki.VFECore", "OskarPotocki.VanillaExpandedFramework", "PipeSystem")]
    public static void ThingWithComps_PostMapInit_Prefix(
      ThingWithComps __instance,
      out DynamicStackLimitCoordinator<ThingDef>.Lease __state)
    {
      __state = EnterForPostMapInit(__instance);
    }

    /// <summary>
    /// Restores the original <see cref="ThingDef.stackLimit"/> immediately after
    /// <see cref="ThingWithComps.PostMapInit"/> completes or throws.
    /// </summary>
    [HarmonyPatch(typeof(ThingWithComps), nameof(ThingWithComps.PostMapInit))]
    [HarmonyFinalizer]
    [HarmonyPriority(Priority.Last)]
    public static void ThingWithComps_PostMapInit_Finalizer(
      ref DynamicStackLimitCoordinator<ThingDef>.Lease __state)
    {
      Coordinator.Exit(ref __state, SetStackLimit);
    }

    /// <summary>
    /// Temporarily raises <c>__instance.def.stackLimit</c> around <see cref="Thing.SpawnSetup"/>
    /// when an oversized item is spawned directly onto a <see cref="Building_ArchoStorage"/> cell
    /// (e.g., during reinstall or 4-cell stack balancing).
    /// </summary>
    [HarmonyPatch(typeof(Thing), nameof(Thing.SpawnSetup), typeof(Map), typeof(bool))]
    [HarmonyPrefix]
    [HarmonyPriority(Priority.First)]
    [HarmonyBefore("OskarPotocki.VFECore", "OskarPotocki.VanillaExpandedFramework", "PipeSystem")]
    public static void Thing_SpawnSetup_Prefix(
      Thing __instance,
      Map map,
      out DynamicStackLimitCoordinator<ThingDef>.Lease __state)
    {
      __state = EnterForSpawnSetup(__instance, map);
    }

    /// <summary>
    /// Restores the original <see cref="ThingDef.stackLimit"/> immediately after
    /// <see cref="Thing.SpawnSetup"/> completes or throws.
    /// </summary>
    [HarmonyPatch(typeof(Thing), nameof(Thing.SpawnSetup), typeof(Map), typeof(bool))]
    [HarmonyFinalizer]
    [HarmonyPriority(Priority.Last)]
    public static void Thing_SpawnSetup_Finalizer(
      ref DynamicStackLimitCoordinator<ThingDef>.Lease __state)
    {
      Coordinator.Exit(ref __state, SetStackLimit);
    }

    /// <summary>
    /// Temporarily raises <c>__instance.def.stackLimit</c> around <see cref="ThingWithComps.SpawnSetup"/>
    /// when an oversized item is spawned directly onto a <see cref="Building_ArchoStorage"/> cell.
    /// </summary>
    [HarmonyPatch(typeof(ThingWithComps), nameof(ThingWithComps.SpawnSetup), typeof(Map), typeof(bool))]
    [HarmonyPrefix]
    [HarmonyPriority(Priority.First)]
    [HarmonyBefore("OskarPotocki.VFECore", "OskarPotocki.VanillaExpandedFramework", "PipeSystem")]
    public static void ThingWithComps_SpawnSetup_Prefix(
      ThingWithComps __instance,
      Map map,
      out DynamicStackLimitCoordinator<ThingDef>.Lease __state)
    {
      __state = EnterForSpawnSetup(__instance, map);
    }

    /// <summary>
    /// Restores the original <see cref="ThingDef.stackLimit"/> immediately after
    /// <see cref="ThingWithComps.SpawnSetup"/> completes or throws.
    /// </summary>
    [HarmonyPatch(typeof(ThingWithComps), nameof(ThingWithComps.SpawnSetup), typeof(Map), typeof(bool))]
    [HarmonyFinalizer]
    [HarmonyPriority(Priority.Last)]
    public static void ThingWithComps_SpawnSetup_Finalizer(
      ref DynamicStackLimitCoordinator<ThingDef>.Lease __state)
    {
      Coordinator.Exit(ref __state, SetStackLimit);
    }

    private static DynamicStackLimitCoordinator<ThingDef>.Lease EnterForPostMapInit(Thing? thing)
    {
      if (thing == null || thing.Destroyed || thing.def == null || thing.def.category != ThingCategory.Item)
      {
        return default;
      }

      if (!Coordinator.HasAnyActiveOverride && thing.stackCount <= thing.def.stackLimit)
      {
        return default;
      }

      if (!IsStoredInArchoStorageForPostMapInit(thing))
      {
        return default;
      }

      return Coordinator.Enter(thing.def, thing.stackCount, GetStackLimit, SetStackLimit);
    }

    private static DynamicStackLimitCoordinator<ThingDef>.Lease EnterForSpawnSetup(Thing? thing, Map? map)
    {
      if (thing == null
        || map == null
        || thing.Destroyed
        || thing.def == null
        || thing.def.category != ThingCategory.Item)
      {
        return default;
      }

      if (!Coordinator.HasAnyActiveOverride && thing.stackCount <= thing.def.stackLimit)
      {
        return default;
      }

      if (!thing.Position.IsValid || MapComponent_ArchoStorageRegistry.TryGetStorageAt(map, thing.Position) == null)
      {
        return default;
      }

      return Coordinator.Enter(thing.def, thing.stackCount, GetStackLimit, SetStackLimit);
    }

    private static bool IsStoredInArchoStorageForPostMapInit(Thing thing)
    {
      if (MapComponent_ArchoStorageRegistry.IsStoredItem(thing))
      {
        return true;
      }

      return thing.ParentHolder is Building_ArchoStorage holder && !holder.Destroyed;
    }
  }
}
