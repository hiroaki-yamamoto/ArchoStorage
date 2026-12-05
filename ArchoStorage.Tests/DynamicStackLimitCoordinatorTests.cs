using System;
using System.Threading;
using System.Threading.Tasks;
using ArchoStorage.Domain;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ArchoStorage.Tests
{
  [TestClass]
  public sealed class DynamicStackLimitCoordinatorTests
  {
    private sealed class FakeThingDef
    {
      public FakeThingDef(int stackLimit)
      {
        StackLimit = stackLimit;
      }

      public int StackLimit { get; set; }
    }

    private static int GetLimit(FakeThingDef d) => d.StackLimit;
    private static void SetLimit(FakeThingDef d, int v) => d.StackLimit = v;

    [TestMethod]
    public void Enter_WhenWithinOriginalStackLimit_DoesNotMutateOrActivate()
    {
      var coordinator = new DynamicStackLimitCoordinator<FakeThingDef>();
      var bioferriteDef = new FakeThingDef(stackLimit: 1000);

      var lease = coordinator.Enter(bioferriteDef, requiredStackLimit: 500, GetLimit, SetLimit);
      Assert.IsFalse(lease.IsActive);
      Assert.IsFalse(coordinator.HasAnyActiveOverride);
      Assert.IsFalse(coordinator.IsOverrideActive(bioferriteDef));
      Assert.AreEqual(1000, bioferriteDef.StackLimit);

      coordinator.Exit(ref lease, SetLimit);
      Assert.AreEqual(1000, bioferriteDef.StackLimit);
    }

    [TestMethod]
    public void EnterAndExit_ElevatesToStackCountAndRestoresOriginalLimit()
    {
      var coordinator = new DynamicStackLimitCoordinator<FakeThingDef>();
      var bioferriteDef = new FakeThingDef(stackLimit: 1000);
      var steelDef = new FakeThingDef(stackLimit: 75);

      var lease = coordinator.Enter(bioferriteDef, requiredStackLimit: 2926, GetLimit, SetLimit);
      Assert.IsTrue(lease.IsActive);
      Assert.IsTrue(coordinator.HasAnyActiveOverride);
      Assert.IsTrue(coordinator.IsOverrideActive(bioferriteDef));
      Assert.IsFalse(coordinator.IsOverrideActive(steelDef));
      Assert.AreEqual(2926, bioferriteDef.StackLimit);
      Assert.AreEqual(75, steelDef.StackLimit);

      coordinator.Exit(ref lease, SetLimit);
      Assert.IsFalse(lease.IsActive);
      Assert.IsFalse(coordinator.HasAnyActiveOverride);
      Assert.IsFalse(coordinator.IsOverrideActive(bioferriteDef));
      Assert.AreEqual(1000, bioferriteDef.StackLimit);

      // Idempotent double-exit does not corrupt or underflow.
      coordinator.Exit(ref lease, SetLimit);
      Assert.AreEqual(1000, bioferriteDef.StackLimit);
    }

    [TestMethod]
    public void NestedScopes_PreserveOriginalLimitUntilOutermostExits()
    {
      var coordinator = new DynamicStackLimitCoordinator<FakeThingDef>();
      var def = new FakeThingDef(stackLimit: 1000);

      var outer = coordinator.Enter(def, requiredStackLimit: 2926, GetLimit, SetLimit);
      Assert.AreEqual(2926, def.StackLimit);

      // Inner scope requesting higher limit raises further while keeping original = 1000.
      var innerHigher = coordinator.Enter(def, requiredStackLimit: 5000, GetLimit, SetLimit);
      Assert.IsTrue(innerHigher.IsActive);
      Assert.AreEqual(5000, def.StackLimit);

      // Inner scope requesting smaller limit still acquires depth so outer exit won't restore early.
      var innerSmaller = coordinator.Enter(def, requiredStackLimit: 1500, GetLimit, SetLimit);
      Assert.IsTrue(innerSmaller.IsActive);
      Assert.AreEqual(5000, def.StackLimit);

      coordinator.Exit(ref outer, SetLimit);
      Assert.IsTrue(coordinator.IsOverrideActive(def));
      Assert.AreEqual(5000, def.StackLimit);

      coordinator.Exit(ref innerHigher, SetLimit);
      Assert.IsTrue(coordinator.IsOverrideActive(def));
      Assert.AreEqual(5000, def.StackLimit);

      coordinator.Exit(ref innerSmaller, SetLimit);
      Assert.IsFalse(coordinator.IsOverrideActive(def));
      Assert.IsFalse(coordinator.HasAnyActiveOverride);
      Assert.AreEqual(1000, def.StackLimit);
    }

    [TestMethod]
    public void ConcurrentScopes_AlwaysRestoreExactOriginalLimit()
    {
      var coordinator = new DynamicStackLimitCoordinator<FakeThingDef>();
      var defA = new FakeThingDef(stackLimit: 1000);
      var defB = new FakeThingDef(stackLimit: 75);

      Parallel.For(0, 16, worker =>
      {
        var rng = new Random(worker + 17);
        for (int i = 0; i < 500; i++)
        {
          bool isA = (i & 1) == 0;
          FakeThingDef target = isA ? defA : defB;
          int baseLimit = isA ? 1000 : 75;
          int required = baseLimit + 100 + rng.Next(5000);
          var lease = coordinator.Enter(target, required, GetLimit, SetLimit);
          try
          {
            Assert.IsTrue(lease.IsActive);
            Assert.IsGreaterThanOrEqualTo(required, target.StackLimit);
          }
          finally
          {
            coordinator.Exit(ref lease, SetLimit);
          }
        }
      });

      Assert.IsFalse(coordinator.HasAnyActiveOverride);
      Assert.AreEqual(1000, defA.StackLimit);
      Assert.AreEqual(75, defB.StackLimit);
    }
  }
}
