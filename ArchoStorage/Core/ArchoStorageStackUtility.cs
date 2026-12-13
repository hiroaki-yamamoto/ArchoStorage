using ArchoStorage.Domain;
using Verse;

namespace ArchoStorage.Core
{
  /// <summary>
  /// Coordinates overflow-safe stack merging and storage ownership checks for items
  /// managed by <see cref="Building_ArchoStorage"/>.
  /// </summary>
  internal static class ArchoStorageStackUtility
  {
    [ThreadStatic]
    private static int _safeAbsorbDepth;

    /// <summary>
    /// True while the current thread is executing <see cref="TrySafeAbsorbStack"/>,
    /// allowing <c>Thing.TryAbsorbStack</c> Harmony patches to avoid duplicating merge validation
    /// and hit point recomputation already handled by this helper.
    /// </summary>
    internal static bool IsInSafeAbsorbScope => _safeAbsorbDepth > 0;

    /// <summary>
    /// Returns <c>true</c> if <paramref name="thing"/> is currently stored inside a
    /// <see cref="Building_ArchoStorage"/>, either spawned on its footprint cells or
    /// held inside its internal container while minified/unstashed.
    /// </summary>
    /// <param name="thing">Candidate item to inspect.</param>
    /// <returns><c>true</c> if owned by an ArchoStorage core; otherwise <c>false</c>.</returns>
    public static bool IsStoredInArchoStorage(Thing? thing)
    {
      if (thing == null || thing.Destroyed || thing.def?.category != ThingCategory.Item)
      {
        return false;
      }

      if (MapComponent_ArchoStorageRegistry.IsStoredItem(thing))
      {
        return true;
      }

      return thing.ParentHolder is Building_ArchoStorage holder
        && !holder.Destroyed
        && ArchoStorageCellLayout.IsStorableCandidate(holder, thing);
    }

    /// <summary>
    /// Attempts to absorb <paramref name="incoming"/> completely into <paramref name="target"/>
    /// bypassing vanilla stack limits while enforcing <see cref="StackMergePolicy.VirtualMergeCap"/>
    /// and restoring exact <see cref="Int128"/>-computed hit points afterward.
    /// </summary>
    /// <param name="target">Destination stack receiving absorbed items.</param>
    /// <param name="incoming">Incoming stack to absorb.</param>
    /// <returns><c>true</c> if <paramref name="incoming"/> was completely absorbed into <paramref name="target"/>; otherwise <c>false</c>.</returns>
    public static bool TrySafeAbsorbStack(Thing? target, Thing? incoming)
    {
      if (target == null
        || incoming == null
        || ReferenceEquals(target, incoming)
        || target.Destroyed
        || incoming.Destroyed)
      {
        return false;
      }

      if (target.stackCount < 0 || incoming.stackCount <= 0)
      {
        return false;
      }

      if (!StackMergePolicy.CanMergeCounts(target.stackCount, incoming.stackCount))
      {
        return false;
      }

      if (!target.CanStackWith(incoming))
      {
        return false;
      }

      bool useHitPoints = target.def != null && target.def.useHitPoints;
      StackMergePolicy.MergeHitPointsState hpState = useHitPoints
        ? StackMergePolicy.CreateMergeHitPointsState(
            useHitPoints: true,
            target.HitPoints,
            target.stackCount,
            incoming.HitPoints,
            incoming.stackCount,
            target.MaxHitPoints)
        : default;

      bool absorbed;
      _safeAbsorbDepth++;
      try
      {
        absorbed = target.TryAbsorbStack(incoming, respectStackLimit: false);
      }
      finally
      {
        _safeAbsorbDepth--;
      }

      if (useHitPoints
        && StackMergePolicy.TryResolveCorrectedHitPoints(
          in hpState,
          target.stackCount,
          target.MaxHitPoints,
          out int correctedHp))
      {
        target.HitPoints = correctedHp;
      }

      return absorbed;
    }
  }
}
