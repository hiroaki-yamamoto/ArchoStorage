using Verse;

namespace ArchoStorage.Core
{
  /// <summary>
  /// Shared helper for gathering currently selected <see cref="Building_ArchoStorage"/>
  /// instances from <see cref="Find.Selector"/> with consistent fallback semantics.
  /// </summary>
  internal static class ArchoStorageSelectionUtility
  {
    /// <summary>
    /// Collects all non-destroyed selected <see cref="Building_ArchoStorage"/> instances
    /// (optionally requiring <see cref="Thing.Spawned"/>), falling back to
    /// <paramref name="fallbackOwner"/> if none are selected.
    /// </summary>
    public static List<Building_ArchoStorage> CollectSelectedBuildings(
      Building_ArchoStorage fallbackOwner,
      bool requireSpawned)
    {
      var result = new List<Building_ArchoStorage>();
      List<object>? selected = Find.Selector?.SelectedObjects;
      if (selected != null)
      {
        for (int i = 0; i < selected.Count; i++)
        {
          if (selected[i] is Building_ArchoStorage storage
            && !storage.Destroyed
            && (!requireSpawned || storage.Spawned))
          {
            result.Add(storage);
          }
        }
      }

      if (result.Count == 0
        && !fallbackOwner.Destroyed
        && (!requireSpawned || fallbackOwner.Spawned))
      {
        result.Add(fallbackOwner);
      }

      return result;
    }

    /// <summary>
    /// Allocation-free combined-state evaluation across all currently selected
    /// <see cref="Building_ArchoStorage"/> instances.
    /// Returns true only when at least one storage is selected (or fallback is valid)
    /// and <paramref name="selector"/> returns true for every one of them.
    /// </summary>
    public static bool EvaluateCombinedForSelection(
      Building_ArchoStorage fallbackOwner,
      Func<Building_ArchoStorage, bool> selector)
    {
      bool anySelected = false;
      List<object>? selected = Find.Selector?.SelectedObjects;
      if (selected != null)
      {
        for (int i = 0; i < selected.Count; i++)
        {
          if (selected[i] is Building_ArchoStorage storage && !storage.Destroyed)
          {
            anySelected = true;
            if (!selector(storage))
            {
              return false;
            }
          }
        }
      }

      if (anySelected)
      {
        return true;
      }

      return !fallbackOwner.Destroyed && selector(fallbackOwner);
    }
  }
}
