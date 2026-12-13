using ArchoStorage.Domain;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ArchoStorage.Tests
{
  [TestClass]
  public sealed class StackMergePolicyTests
  {
    [TestMethod]
    public void ComputeMergedHitPoints_StandardWeightedCeiling_MatchesVanilla()
    {
      // Equal HP stays exact.
      Assert.AreEqual(100, StackMergePolicy.ComputeMergedHitPoints(100, 50, 100, 25, 100));

      // (100 * 1 + 99 * 1) / 2 = 99.5 -> ceil = 100.
      Assert.AreEqual(100, StackMergePolicy.ComputeMergedHitPoints(100, 1, 99, 1, 100));

      // (100 * 1 + 98 * 1) / 2 = 99.0 -> ceil = 99.
      Assert.AreEqual(99, StackMergePolicy.ComputeMergedHitPoints(100, 1, 98, 1, 100));

      // (10 * 3 + 11 * 1) / 4 = 10.25 -> ceil = 11.
      Assert.AreEqual(11, StackMergePolicy.ComputeMergedHitPoints(10, 3, 11, 1, 100));
    }

    [TestMethod]
    public void ComputeMergedHitPoints_Prevents32BitIntOverflowInLargeStacks()
    {
      // Vanilla Thing.TryAbsorbStack overflows int when 100 * 21_474_837 > int.MaxValue (2_147_483_647),
      // wrapping the numerator negative and producing ~ -100 HP.
      Assert.AreEqual(
        100,
        StackMergePolicy.ComputeMergedHitPoints(
          targetHitPoints: 100,
          targetStackCount: 21_474_837,
          incomingHitPoints: 100,
          absorbedCount: 1,
          maxHitPoints: 100));

      // Higher-HP item crossing 32-bit int.MaxValue at smaller stack counts (300 * 7_158_279 > int.MaxValue).
      Assert.AreEqual(
        300,
        StackMergePolicy.ComputeMergedHitPoints(
          targetHitPoints: 300,
          targetStackCount: 7_158_279,
          incomingHitPoints: 300,
          absorbedCount: 100_000,
          maxHitPoints: 300));

      // Near VirtualMergeCap (1_000_000_000).
      Assert.AreEqual(
        250,
        StackMergePolicy.ComputeMergedHitPoints(
          targetHitPoints: 250,
          targetStackCount: 999_999_925,
          incomingHitPoints: 250,
          absorbedCount: 75,
          maxHitPoints: 250));
    }

    [TestMethod]
    public void ComputeMergedHitPoints_HandlesValuesExceeding64BitLongAndDoublePrecision()
    {
      // Intermediate product exceeds long.MaxValue (2^63 - 1):
      // int.MaxValue * int.MaxValue * 2 == 2 * (2^31 - 1)^2 > 2^63 - 1.
      Assert.AreEqual(
        int.MaxValue,
        StackMergePolicy.ComputeMergedHitPoints(
          targetHitPoints: int.MaxValue,
          targetStackCount: int.MaxValue,
          incomingHitPoints: int.MaxValue,
          absorbedCount: int.MaxValue,
          maxHitPoints: int.MaxValue));

      // Remainder precision test beyond IEEE-754 double's 53-bit integer significand:
      // numerator = 1_000_000_000 * 100_000_000 + 1_000_000_001 * 1 = 10^17 + 10^9 + 1.
      // Exact ceiling of (10^17 + 10^9 + 1) / 100_000_001 is 1_000_000_001 (double loses the +1).
      Assert.AreEqual(
        1_000_000_001,
        StackMergePolicy.ComputeMergedHitPoints(
          targetHitPoints: 1_000_000_000,
          targetStackCount: 100_000_000,
          incomingHitPoints: 1_000_000_001,
          absorbedCount: 1,
          maxHitPoints: 2_000_000_000));
    }

    [TestMethod]
    public void ComputeMergedHitPoints_ClampsInvalidOrOutOfRangeInputs()
    {
      // Negative input hit points clamp up to 1.
      Assert.AreEqual(1, StackMergePolicy.ComputeMergedHitPoints(-50, 10, -50, 10, 100));

      // Over-max hit points clamp down to maxHitPoints.
      Assert.AreEqual(100, StackMergePolicy.ComputeMergedHitPoints(200, 10, 200, 10, 100));

      // Non-positive absorbedCount preserves clamped target HP.
      Assert.AreEqual(75, StackMergePolicy.ComputeMergedHitPoints(75, 10, 10, 0, 100));
      Assert.AreEqual(1, StackMergePolicy.ComputeMergedHitPoints(-5, 10, 10, -1, 100));

      // Non-positive maxHitPoints safely falls back to 1.
      Assert.AreEqual(1, StackMergePolicy.ComputeMergedHitPoints(50, 10, 50, 10, 0));
    }

    [TestMethod]
    public void CanMergeCounts_EnforcesVirtualMergeCapAndPreventsIntOverflow()
    {
      Assert.IsTrue(StackMergePolicy.CanMergeCounts(0, 1));
      Assert.IsTrue(StackMergePolicy.CanMergeCounts(999_999_925, 75));
      Assert.IsTrue(StackMergePolicy.CanMergeCounts(StackMergePolicy.VirtualMergeCap - 1, 1));

      Assert.IsFalse(StackMergePolicy.CanMergeCounts(StackMergePolicy.VirtualMergeCap, 1));
      Assert.IsFalse(StackMergePolicy.CanMergeCounts(999_999_950, 75));

      // Combined sum exceeding int.MaxValue even when a higher cap is passed must be rejected.
      Assert.IsFalse(StackMergePolicy.CanMergeCounts(1_500_000_000, 1_500_000_000, mergeCap: int.MaxValue));
      Assert.IsFalse(StackMergePolicy.CanMergeCounts(-1, 1));
      Assert.IsFalse(StackMergePolicy.CanMergeCounts(10, 0));
      Assert.IsFalse(StackMergePolicy.CanMergeCounts(10, -5));
      Assert.IsFalse(StackMergePolicy.CanMergeCounts(10, 5, mergeCap: 0));
    }

    [TestMethod]
    public void ComputeMergedHitPoints_IsThreadSafeUnderConcurrentExecution()
    {
      Parallel.For(0, 16, worker =>
      {
        for (int i = 0; i < 1_000; i++)
        {
          int hp = 100 + (worker * 10) + (i % 5);
          int count = 25_000_000 + (i * 1_000);
          int result = StackMergePolicy.ComputeMergedHitPoints(hp, count, hp, 75, 500);
          Assert.AreEqual(hp, result);
        }
      });
    }

    [TestMethod]
    public void ModMergeCallSitesAndPatches_UseSafeBigIntMergePipeline()
    {
      string adapterSource = File.ReadAllText(
        TestFileLocator.FindModFile("ArchoStorage", "Core", "RimWorldItemAdapter.cs"));
      Assert.IsTrue(adapterSource.Contains("ArchoStorageStackUtility.TrySafeAbsorbStack", StringComparison.Ordinal));
      Assert.IsFalse(adapterSource.Contains(".TryAbsorbStack(", StringComparison.Ordinal));

      string cellLayoutSource = File.ReadAllText(
        TestFileLocator.FindModFile("ArchoStorage", "Core", "ArchoStorageCellLayout.cs"));
      Assert.IsTrue(cellLayoutSource.Contains("ArchoStorageStackUtility.TrySafeAbsorbStack", StringComparison.Ordinal));
      Assert.IsFalse(cellLayoutSource.Contains(".TryAbsorbStack(", StringComparison.Ordinal));

      string catalogSource = File.ReadAllText(
        TestFileLocator.FindModFile("ArchoStorage", "Domain", "StorageCatalog.cs"));
      Assert.IsTrue(catalogSource.Contains("StackMergePolicy.CanMergeCounts", StringComparison.Ordinal));

      string stackUtilitySource = File.ReadAllText(
        TestFileLocator.FindModFile("ArchoStorage", "Core", "ArchoStorageStackUtility.cs"));
      Assert.IsTrue(stackUtilitySource.Contains("StackMergePolicy.CanMergeCounts", StringComparison.Ordinal));
      Assert.IsTrue(stackUtilitySource.Contains("StackMergePolicy.CreateMergeHitPointsState", StringComparison.Ordinal));
      Assert.IsTrue(stackUtilitySource.Contains("StackMergePolicy.TryResolveCorrectedHitPoints", StringComparison.Ordinal));

      string patchesSource = File.ReadAllText(
        TestFileLocator.FindModFile("ArchoStorage", "Patches", "TradeAndCaravanPatches.cs"));
      Assert.IsTrue(patchesSource.Contains("Thing_TryAbsorbStack_Prefix", StringComparison.Ordinal));
      Assert.IsTrue(patchesSource.Contains("Thing_TryAbsorbStack_Postfix", StringComparison.Ordinal));
      Assert.IsTrue(patchesSource.Contains("ArchoStorageStackUtility.IsInSafeAbsorbScope", StringComparison.Ordinal));
      Assert.IsTrue(patchesSource.Contains("ArchoStorageStackUtility.IsStoredInArchoStorage", StringComparison.Ordinal));
      Assert.IsTrue(patchesSource.Contains("StackMergePolicy.CreateMergeHitPointsState", StringComparison.Ordinal));
      Assert.IsTrue(patchesSource.Contains("StackMergePolicy.TryResolveCorrectedHitPoints", StringComparison.Ordinal));
    }

    [TestMethod]
    public void MergeHitPointsState_ResolvesFullPartialAndNoOpAbsorptions()
    {
      // Full absorption uses precomputed expected HP.
      StackMergePolicy.MergeHitPointsState state = StackMergePolicy.CreateMergeHitPointsState(
        useHitPoints: true,
        targetHitPoints: 100,
        targetStackCount: 25_000_000,
        incomingHitPoints: 100,
        plannedAbsorbCount: 1_000,
        maxHitPoints: 100);
      Assert.IsTrue(state.ShouldCorrectHitPoints);
      Assert.IsTrue(StackMergePolicy.TryResolveCorrectedHitPoints(
        in state,
        currentTargetCount: 25_001_000,
        maxHitPoints: 100,
        out int fullHp));
      Assert.AreEqual(100, fullHp);

      // Partial absorption recomputes weighted HP using actual absorbed count.
      StackMergePolicy.MergeHitPointsState partialState = StackMergePolicy.CreateMergeHitPointsState(
        useHitPoints: true,
        targetHitPoints: 10,
        targetStackCount: 3,
        incomingHitPoints: 20,
        plannedAbsorbCount: 5,
        maxHitPoints: 100);
      // Actual absorbed = 1 -> (10 * 3 + 20 * 1) / 4 = 12.5 -> ceil = 13.
      Assert.IsTrue(StackMergePolicy.TryResolveCorrectedHitPoints(
        in partialState,
        currentTargetCount: 4,
        maxHitPoints: 100,
        out int partialHp));
      Assert.AreEqual(13, partialHp);

      // Zero absorbed (e.g., cancelled by another prefix) does not mutate HP.
      Assert.IsFalse(StackMergePolicy.TryResolveCorrectedHitPoints(
        in state,
        currentTargetCount: 25_000_000,
        maxHitPoints: 100,
        out _));

      // Disabled useHitPoints returns inactive state.
      StackMergePolicy.MergeHitPointsState inactive = StackMergePolicy.CreateMergeHitPointsState(
        useHitPoints: false,
        targetHitPoints: 100,
        targetStackCount: 10,
        incomingHitPoints: 100,
        plannedAbsorbCount: 5,
        maxHitPoints: 100);
      Assert.IsFalse(inactive.ShouldCorrectHitPoints);
      Assert.IsFalse(StackMergePolicy.TryResolveCorrectedHitPoints(
        in inactive,
        currentTargetCount: 15,
        maxHitPoints: 100,
        out _));
    }
  }
}
