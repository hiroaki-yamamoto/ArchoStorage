using ArchoStorage.Core;
using ArchoStorage.Domain;
using HarmonyLib;
using RimWorld;
using Verse;

namespace ArchoStorage.Patches
{
  /// <summary>
  /// Harmony patches ensuring <see cref="Building_ArchoStorage"/> definitions do not expose
  /// hit point stats in InfoCards because the building has no HP attribute concept.
  /// </summary>
  [HarmonyPatch]
  public static class BuildingStatsPatches
  {
    /// <summary>
    /// Hides <see cref="StatDefOf.MaxHitPoints"/> when inspecting an
    /// <see cref="Building_ArchoStorage"/> definition that has <c>useHitPoints = false</c>.
    /// </summary>
    /// <param name="___stat">Stat definition evaluated by the worker.</param>
    /// <param name="req">Stat request describing the inspected definition or thing.</param>
    /// <param name="__result">Computed visibility flag.</param>
    [HarmonyPatch(typeof(StatWorker), nameof(StatWorker.ShouldShowFor))]
    [HarmonyPostfix]
    public static void ShouldShowFor_Postfix(StatDef ___stat, StatRequest req, ref bool __result)
    {
      if (!__result || ___stat == null || req.Def is not ThingDef thingDef)
      {
        return;
      }

      bool isMaxHp = ___stat == StatDefOf.MaxHitPoints;
      bool isArchoStorage = thingDef.thingClass == typeof(Building_ArchoStorage);
      if (!BuildingStatPolicy.ShouldShowStat(isMaxHp, thingDef.useHitPoints, isArchoStorage))
      {
        __result = false;
      }
    }
  }
}
