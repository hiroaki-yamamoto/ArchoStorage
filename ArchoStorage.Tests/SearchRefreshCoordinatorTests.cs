using ArchoStorage.Domain;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ArchoStorage.Tests
{
  [TestClass]
  public sealed class SearchRefreshCoordinatorTests
  {
    [TestMethod]
    public void IsCheckDue_EnforcesBothTickIntervalAndRealtimeSeconds()
    {
      var coordinator = new SearchRefreshCoordinator(sourceCount: 1, minTickInterval: 30, minRealtimeSeconds: 0.5f);
      Assert.IsTrue(coordinator.IsCheckDue(currentTick: 100, currentRealtimeSeconds: 10.0f));

      coordinator.RecordAppliedStates(
        currentTick: 100,
        currentRealtimeSeconds: 10.0f,
        new[] { new CatalogSourceState(true, 1L, 1L) });

      // Paused game: real time advanced, but game ticks did not -> skip check.
      Assert.IsFalse(coordinator.IsCheckDue(currentTick: 100, currentRealtimeSeconds: 15.0f));
      Assert.IsFalse(coordinator.IsCheckDue(currentTick: 129, currentRealtimeSeconds: 15.0f));

      // 3x/4x speed: ticks advanced by 30+, but real time < 0.5s -> throttled.
      Assert.IsFalse(coordinator.IsCheckDue(currentTick: 130, currentRealtimeSeconds: 10.2f));
      Assert.IsFalse(coordinator.IsCheckDue(currentTick: 300, currentRealtimeSeconds: 10.49f));

      // Both thresholds satisfied -> check due.
      Assert.IsTrue(coordinator.IsCheckDue(currentTick: 130, currentRealtimeSeconds: 10.5f));

      // Clock rewind (e.g., load game) -> check due immediately.
      Assert.IsTrue(coordinator.IsCheckDue(currentTick: 50, currentRealtimeSeconds: 10.6f));
      Assert.IsTrue(coordinator.IsCheckDue(currentTick: 200, currentRealtimeSeconds: 1.0f));
    }

    [TestMethod]
    public void EvaluateChanges_ClassifiesNoneCountsOnlyAndFullRebuild()
    {
      var coordinator = new SearchRefreshCoordinator(sourceCount: 2, minTickInterval: 30, minRealtimeSeconds: 0.5f);
      coordinator.RecordAppliedStates(
        currentTick: 100,
        currentRealtimeSeconds: 10.0f,
        new[]
        {
          new CatalogSourceState(true, 5L, 2L),
          new CatalogSourceState(true, 8L, 3L)
        });

      // Unchanged -> None (and advances check cooldown).
      Assert.AreEqual(
        SearchRefreshKind.None,
        coordinator.EvaluateChanges(
          currentTick: 130,
          currentRealtimeSeconds: 10.5f,
          new[]
          {
            new CatalogSourceState(true, 5L, 2L),
            new CatalogSourceState(true, 8L, 3L)
          }));
      Assert.IsFalse(coordinator.IsCheckDue(currentTick: 140, currentRealtimeSeconds: 10.6f));

      // Only Version changed -> CountsOnly.
      Assert.AreEqual(
        SearchRefreshKind.CountsOnly,
        coordinator.EvaluateChanges(
          currentTick: 160,
          currentRealtimeSeconds: 11.0f,
          new[]
          {
            new CatalogSourceState(true, 6L, 2L),
            new CatalogSourceState(true, 8L, 3L)
          }));

      // StructureVersion changed -> FullRebuild.
      Assert.AreEqual(
        SearchRefreshKind.FullRebuild,
        coordinator.EvaluateChanges(
          currentTick: 190,
          currentRealtimeSeconds: 11.5f,
          new[]
          {
            new CatalogSourceState(true, 7L, 3L),
            new CatalogSourceState(true, 8L, 3L)
          }));

      // Building validity changed (despawned/destroyed) -> FullRebuild.
      Assert.AreEqual(
        SearchRefreshKind.FullRebuild,
        coordinator.EvaluateChanges(
          currentTick: 220,
          currentRealtimeSeconds: 12.0f,
          new[]
          {
            new CatalogSourceState(true, 5L, 2L),
            CatalogSourceState.Invalid
          }));
    }

    [TestMethod]
    public void ConcurrentEvaluationsAndRecordedStates_RemainThreadSafe()
    {
      var coordinator = new SearchRefreshCoordinator(sourceCount: 2, minTickInterval: 1, minRealtimeSeconds: 0.01f);
      coordinator.RecordAppliedStates(
        currentTick: 0,
        currentRealtimeSeconds: 0f,
        new[]
        {
          new CatalogSourceState(true, 0L, 0L),
          new CatalogSourceState(true, 0L, 0L)
        });

      Parallel.For(0, 8, worker =>
      {
        var states = new CatalogSourceState[2];
        for (int i = 1; i <= 200; i++)
        {
          int tick = worker * 300 + i;
          float time = tick * 0.02f;
          _ = coordinator.IsCheckDue(tick, time);
          states[0] = new CatalogSourceState(true, i, i / 10);
          states[1] = new CatalogSourceState(true, i, 0);
          SearchRefreshKind kind = coordinator.EvaluateChanges(tick, time, states);
          Assert.IsTrue(
            kind == SearchRefreshKind.None
            || kind == SearchRefreshKind.CountsOnly
            || kind == SearchRefreshKind.FullRebuild);
          if ((i & 3) == 0)
          {
            coordinator.RecordAppliedStates(tick, time, states);
          }
        }
      });
    }
  }
}
