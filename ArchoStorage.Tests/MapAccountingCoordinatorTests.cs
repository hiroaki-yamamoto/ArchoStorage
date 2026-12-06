using ArchoStorage.Domain;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ArchoStorage.Tests
{
  [TestClass]
  public sealed class MapAccountingCoordinatorTests
  {
    [TestMethod]
    public void ShouldRequestWealthRecount_OmitsTransfersWhenWealthCountEnabled()
    {
      Assert.IsFalse(MapAccountingCoordinator.ShouldRequestWealthRecount(
        ItemWealthEventKind.TransferOrMutate,
        wealthCountEnabled: true));
      Assert.IsTrue(MapAccountingCoordinator.ShouldRequestWealthRecount(
        ItemWealthEventKind.TransferOrMutate,
        wealthCountEnabled: false));

      Assert.IsTrue(MapAccountingCoordinator.ShouldRequestWealthRecount(
        ItemWealthEventKind.PerishedOrDestroyed,
        wealthCountEnabled: true));
      Assert.IsFalse(MapAccountingCoordinator.ShouldRequestWealthRecount(
        ItemWealthEventKind.PerishedOrDestroyed,
        wealthCountEnabled: false));
    }

    [TestMethod]
    public void ConsumeReadyFlushes_BatchesBurstsWithinCooldownAndFlushesOnceElapsed()
    {
      var coordinator = new MapAccountingCoordinator(cooldownTicks: 120);

      Assert.IsFalse(coordinator.HasPendingUpdates);
      Assert.AreEqual(default, coordinator.ConsumeReadyFlushes(100));

      coordinator.RequestDeferred(wealth: true, resourceCounts: true);
      Assert.IsTrue(coordinator.HasPendingUpdates);

      AccountingFlushRequest first = coordinator.ConsumeReadyFlushes(100);
      Assert.AreEqual(new AccountingFlushRequest(true, true), first);
      Assert.IsFalse(coordinator.HasPendingUpdates);

      // Burst requests during cooldown stay pending until tick 220.
      coordinator.RequestDeferred(wealth: true, resourceCounts: false);
      coordinator.RequestDeferred(wealth: false, resourceCounts: true);
      Assert.IsTrue(coordinator.HasPendingUpdates);
      Assert.AreEqual(default, coordinator.ConsumeReadyFlushes(150));
      Assert.AreEqual(default, coordinator.ConsumeReadyFlushes(219));
      Assert.IsTrue(coordinator.HasPendingUpdates);

      AccountingFlushRequest second = coordinator.ConsumeReadyFlushes(220);
      Assert.AreEqual(new AccountingFlushRequest(true, true), second);
      Assert.IsFalse(coordinator.HasPendingUpdates);
    }

    [TestMethod]
    public void RecordImmediateFlush_ClearsPendingAndResetsCooldown()
    {
      var coordinator = new MapAccountingCoordinator(cooldownTicks: 120);
      coordinator.RequestDeferred(wealth: true, resourceCounts: true);
      Assert.IsTrue(coordinator.HasPendingUpdates);

      coordinator.RecordImmediateFlush(currentTick: 500, wealth: true, resourceCounts: false);
      Assert.IsTrue(coordinator.HasPendingUpdates);

      // Resource count was not flushed immediately so it flushes right away,
      // whereas wealth cooldown was reset at tick 500.
      AccountingFlushRequest partial = coordinator.ConsumeReadyFlushes(510);
      Assert.AreEqual(new AccountingFlushRequest(false, true), partial);
      Assert.IsFalse(coordinator.HasPendingUpdates);

      coordinator.RequestDeferred(wealth: true, resourceCounts: false);
      Assert.AreEqual(default, coordinator.ConsumeReadyFlushes(619));
      Assert.AreEqual(
        new AccountingFlushRequest(true, false),
        coordinator.ConsumeReadyFlushes(620));
    }

    [TestMethod]
    public void ConcurrentRequestsAndFlushes_RemainConsistent()
    {
      var coordinator = new MapAccountingCoordinator(cooldownTicks: 10);
      int totalWealthFlushes = 0;
      int totalResourceFlushes = 0;

      Parallel.For(0, 8, worker =>
      {
        for (int i = 0; i < 400; i++)
        {
          coordinator.RequestDeferred(wealth: (i & 1) == 0, resourceCounts: (i & 2) == 0);
          AccountingFlushRequest req = coordinator.ConsumeReadyFlushes(worker * 50 + i);
          if (req.FlushWealth)
          {
            Interlocked.Increment(ref totalWealthFlushes);
          }

          if (req.FlushResourceCounts)
          {
            Interlocked.Increment(ref totalResourceFlushes);
          }
        }
      });

      coordinator.RequestDeferred(wealth: true, resourceCounts: true);
      AccountingFlushRequest finalFlush = coordinator.ConsumeReadyFlushes(100_000);
      Assert.IsTrue(finalFlush.FlushWealth);
      Assert.IsTrue(finalFlush.FlushResourceCounts);
      Assert.IsFalse(coordinator.HasPendingUpdates);
      Assert.IsTrue(totalWealthFlushes > 0);
      Assert.IsTrue(totalResourceFlushes > 0);
    }

    [TestMethod]
    public void AdjustItemWealth_PreservesBaseWhenAllSpawnedEnabled()
    {
      float result = MapAccountingCoordinator.AdjustItemWealth(
        baseItemWealth: 12500f,
        spawnedExcludedWealth: 0d,
        minifiedIncludedWealth: 0d);

      Assert.AreEqual(12500f, result);
    }

    [TestMethod]
    public void AdjustItemWealth_SubtractsDisabledSpawnedWealthAndClampsAtZero()
    {
      float reduced = MapAccountingCoordinator.AdjustItemWealth(
        baseItemWealth: 12500f,
        spawnedExcludedWealth: 4500d,
        minifiedIncludedWealth: 0d);

      Assert.AreEqual(8000f, reduced);

      float clamped = MapAccountingCoordinator.AdjustItemWealth(
        baseItemWealth: 1000f,
        spawnedExcludedWealth: 1500d,
        minifiedIncludedWealth: 0d);

      Assert.AreEqual(0f, clamped);
    }

    [TestMethod]
    public void AdjustItemWealth_AddsEnabledMinifiedWealthAndHandlesCombinedAndBounds()
    {
      float combined = MapAccountingCoordinator.AdjustItemWealth(
        baseItemWealth: 10000f,
        spawnedExcludedWealth: 3000d,
        minifiedIncludedWealth: 1200d);

      Assert.AreEqual(8200f, combined);

      float overflow = MapAccountingCoordinator.AdjustItemWealth(
        baseItemWealth: float.MaxValue,
        spawnedExcludedWealth: 0d,
        minifiedIncludedWealth: 1e38d);

      Assert.AreEqual(float.MaxValue, overflow);

      float nonFiniteBase = MapAccountingCoordinator.AdjustItemWealth(
        baseItemWealth: float.NaN,
        spawnedExcludedWealth: 100d,
        minifiedIncludedWealth: 500d);

      Assert.AreEqual(400f, nonFiniteBase);
    }
  }
}
