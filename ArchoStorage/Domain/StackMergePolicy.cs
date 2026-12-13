namespace ArchoStorage.Domain
{
  /// <summary>
  /// Pure domain policy governing safe stack merging for oversized stacks stored inside
  /// <c>Building_ArchoStorage</c>, enforcing merge capacity limits and computing weighted-average
  /// hit points in zero-allocation 128-bit <see cref="Int128"/> integer arithmetic before converting
  /// back to RimWorld's 32-bit <see cref="int"/> representation.
  /// </summary>
  public static class StackMergePolicy
  {
    /// <summary>
    /// Captures pre-absorption stack state for <c>Thing.TryAbsorbStack</c> Harmony
    /// Prefix/Postfix protection so stored items restore exact <see cref="Int128"/>
    /// weighted-average hit points after vanilla execution.
    /// </summary>
    public readonly struct MergeHitPointsState
    {
      /// <summary>
      /// Initializes a new <see cref="MergeHitPointsState"/>.
      /// </summary>
      /// <param name="shouldCorrectHitPoints">True if post-absorption hit point correction is required.</param>
      /// <param name="oldTargetCount">Target stack count before absorption.</param>
      /// <param name="oldTargetHitPoints">Target hit points before absorption.</param>
      /// <param name="oldIncomingHitPoints">Incoming stack hit points before absorption.</param>
      /// <param name="plannedAbsorbCount">Planned absorbed unit count computed in Prefix.</param>
      /// <param name="expectedHitPoints">Precomputed post-merge hit points for <paramref name="plannedAbsorbCount"/>.</param>
      public MergeHitPointsState(
        bool shouldCorrectHitPoints,
        int oldTargetCount,
        int oldTargetHitPoints,
        int oldIncomingHitPoints,
        int plannedAbsorbCount,
        int expectedHitPoints)
      {
        ShouldCorrectHitPoints = shouldCorrectHitPoints;
        OldTargetCount = oldTargetCount;
        OldTargetHitPoints = oldTargetHitPoints;
        OldIncomingHitPoints = oldIncomingHitPoints;
        PlannedAbsorbCount = plannedAbsorbCount;
        ExpectedHitPoints = expectedHitPoints;
      }

      /// <summary>True when Postfix must verify and restore <c>HitPoints</c>.</summary>
      public bool ShouldCorrectHitPoints { get; }

      /// <summary>Target stack count prior to absorption.</summary>
      public int OldTargetCount { get; }

      /// <summary>Target stack hit points prior to absorption.</summary>
      public int OldTargetHitPoints { get; }

      /// <summary>Incoming stack hit points prior to absorption.</summary>
      public int OldIncomingHitPoints { get; }

      /// <summary>Planned absorbed unit count used to precompute <see cref="ExpectedHitPoints"/>.</summary>
      public int PlannedAbsorbCount { get; }

      /// <summary>Precomputed weighted-average hit points for <see cref="PlannedAbsorbCount"/>.</summary>
      public int ExpectedHitPoints { get; }
    }

    /// <summary>
    /// Maximum combined stack count permitted for a single virtualized stack before keeping
    /// incoming items as a separate stack.
    /// </summary>
    public const int VirtualMergeCap = 1_000_000_000;

    /// <summary>
    /// Evaluates whether merging <paramref name="incomingStackCount"/> units into an existing stack
    /// of <paramref name="targetStackCount"/> units stays within <paramref name="mergeCap"/> and
    /// <see cref="int.MaxValue"/> without overflow.
    /// </summary>
    /// <param name="targetStackCount">Existing stack count of the target stack.</param>
    /// <param name="incomingStackCount">Unit count being absorbed into the target stack.</param>
    /// <param name="mergeCap">Maximum allowed post-merge stack count.</param>
    /// <returns>
    /// <c>true</c> if <paramref name="targetStackCount"/> is non-negative,
    /// <paramref name="incomingStackCount"/> and <paramref name="mergeCap"/> are positive,
    /// and the combined sum fits within both <paramref name="mergeCap"/> and <see cref="int.MaxValue"/>;
    /// otherwise <c>false</c>.
    /// </returns>
    public static bool CanMergeCounts(
      int targetStackCount,
      int incomingStackCount,
      int mergeCap = VirtualMergeCap)
    {
      if (targetStackCount < 0 || incomingStackCount <= 0 || mergeCap <= 0)
      {
        return false;
      }

      long combined = (long)targetStackCount + incomingStackCount;
      return combined <= mergeCap && combined <= int.MaxValue;
    }

    /// <summary>
    /// Computes the ceiling-rounded weighted-average hit points after absorbing
    /// <paramref name="absorbedCount"/> units at <paramref name="incomingHitPoints"/> into
    /// <paramref name="targetStackCount"/> units at <paramref name="targetHitPoints"/>.
    /// Fast-paths identical hit points in O(1) without division, and evaluates all intermediate
    /// products, sums, division, ceiling rounding, and range clamping in zero-allocation 128-bit
    /// <see cref="Int128"/> arithmetic to prevent 32-bit or 64-bit integer overflow and
    /// floating-point precision loss, then converts back to a clamped <see cref="int"/> in
    /// <c>[1, max(1, maxHitPoints)]</c>.
    /// </summary>
    /// <param name="targetHitPoints">Current hit points of the target stack.</param>
    /// <param name="targetStackCount">Stack count of the target stack prior to absorption.</param>
    /// <param name="incomingHitPoints">Current hit points of the absorbed stack.</param>
    /// <param name="absorbedCount">Number of units absorbed from the incoming stack.</param>
    /// <param name="maxHitPoints">Maximum hit points of the item definition.</param>
    /// <returns>Clamped post-merge hit points as a 32-bit signed integer.</returns>
    public static int ComputeMergedHitPoints(
      int targetHitPoints,
      int targetStackCount,
      int incomingHitPoints,
      int absorbedCount,
      int maxHitPoints)
    {
      int safeMaxHp = Math.Max(1, maxHitPoints);
      if (absorbedCount <= 0 || targetHitPoints == incomingHitPoints)
      {
        return ClampHitPoints(targetHitPoints, safeMaxHp);
      }

      int safeTargetCount = Math.Max(0, targetStackCount);
      Int128 targetCountWide = safeTargetCount;
      Int128 absorbedCountWide = absorbedCount;
      Int128 totalCount = targetCountWide + absorbedCountWide;

      if (totalCount <= Int128.Zero)
      {
        return ClampHitPoints(targetHitPoints, safeMaxHp);
      }

      Int128 numerator =
        ((Int128)targetHitPoints * targetCountWide)
        + ((Int128)incomingHitPoints * absorbedCountWide);

      (Int128 quotient, Int128 remainder) = Int128.DivRem(numerator, totalCount);
      if (remainder > Int128.Zero)
      {
        quotient += Int128.One;
      }

      return ClampInt128HitPoints(quotient, safeMaxHp);
    }

    /// <summary>
    /// Creates a pre-absorption <see cref="MergeHitPointsState"/> snapshot when hit point
    /// correction is applicable.
    /// </summary>
    /// <param name="useHitPoints">Whether the item definition tracks hit points.</param>
    /// <param name="targetHitPoints">Current hit points of the target stack.</param>
    /// <param name="targetStackCount">Current stack count of the target stack.</param>
    /// <param name="incomingHitPoints">Current hit points of the incoming stack.</param>
    /// <param name="plannedAbsorbCount">Planned absorbed unit count.</param>
    /// <param name="maxHitPoints">Maximum hit points of the item definition.</param>
    /// <returns>Initialized state snapshot, or <c>default</c> when correction is not needed.</returns>
    public static MergeHitPointsState CreateMergeHitPointsState(
      bool useHitPoints,
      int targetHitPoints,
      int targetStackCount,
      int incomingHitPoints,
      int plannedAbsorbCount,
      int maxHitPoints)
    {
      if (!useHitPoints || plannedAbsorbCount <= 0)
      {
        return default;
      }

      int expectedHp = ComputeMergedHitPoints(
        targetHitPoints,
        targetStackCount,
        incomingHitPoints,
        plannedAbsorbCount,
        maxHitPoints);

      return new MergeHitPointsState(
        shouldCorrectHitPoints: true,
        targetStackCount,
        targetHitPoints,
        incomingHitPoints,
        plannedAbsorbCount,
        expectedHp);
    }

    /// <summary>
    /// Resolves the post-absorption hit points from <paramref name="state"/> when one or more
    /// units were actually absorbed into the target stack.
    /// </summary>
    /// <param name="state">Pre-absorption snapshot created before <c>TryAbsorbStack</c>.</param>
    /// <param name="currentTargetCount">Target stack count after <c>TryAbsorbStack</c>.</param>
    /// <param name="maxHitPoints">Maximum hit points of the item definition.</param>
    /// <param name="correctedHitPoints">Resolved hit points when returning <c>true</c>.</param>
    /// <returns><c>true</c> if hit points should be restored to <paramref name="correctedHitPoints"/>; otherwise <c>false</c>.</returns>
    public static bool TryResolveCorrectedHitPoints(
      in MergeHitPointsState state,
      int currentTargetCount,
      int maxHitPoints,
      out int correctedHitPoints)
    {
      if (!state.ShouldCorrectHitPoints)
      {
        correctedHitPoints = 0;
        return false;
      }

      int actualAbsorbed = currentTargetCount - state.OldTargetCount;
      if (actualAbsorbed <= 0)
      {
        correctedHitPoints = 0;
        return false;
      }

      correctedHitPoints = actualAbsorbed == state.PlannedAbsorbCount
        ? state.ExpectedHitPoints
        : ComputeMergedHitPoints(
            state.OldTargetHitPoints,
            state.OldTargetCount,
            state.OldIncomingHitPoints,
            actualAbsorbed,
            maxHitPoints);
      return true;
    }

    /// <summary>
    /// Clamps <paramref name="hitPoints"/> to the valid in-game range <c>[1, max(1, maxHitPoints)]</c>.
    /// </summary>
    /// <param name="hitPoints">Hit points value to clamp.</param>
    /// <param name="maxHitPoints">Maximum hit points upper bound.</param>
    /// <returns>Clamped hit points in <c>[1, max(1, maxHitPoints)]</c>.</returns>
    public static int ClampHitPoints(int hitPoints, int maxHitPoints)
    {
      int safeMaxHp = Math.Max(1, maxHitPoints);
      return Math.Clamp(hitPoints, 1, safeMaxHp);
    }

    private static int ClampInt128HitPoints(Int128 value, int safeMaxHp)
    {
      if (value < Int128.One)
      {
        return 1;
      }

      if (value > safeMaxHp)
      {
        return safeMaxHp;
      }

      return (int)value;
    }
  }
}
