using System;
using System.Threading;
using ArchoStorage.Domain;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ArchoStorage.Tests
{
  [TestClass]
  public sealed class StoredThingGizmoPolicyTests
  {
    [TestMethod]
    public void OutsideScope_DoesNotSuppressSlotGroupHeldThings()
    {
      Assert.IsFalse(StoredThingGizmoPolicy.IsSuppressing);
      Assert.IsFalse(StoredThingGizmoPolicy.ShouldSuppressSlotGroupHeldThings(isArchoStorageParent: true));
      Assert.IsFalse(StoredThingGizmoPolicy.ShouldSuppressSlotGroupHeldThings(isArchoStorageParent: false));
    }

    [TestMethod]
    public void InsideScope_SuppressesOnlyArchoStorageParents()
    {
      using (StoredThingGizmoPolicy.BeginSuppressScope())
      {
        Assert.IsTrue(StoredThingGizmoPolicy.IsSuppressing);
        Assert.IsTrue(StoredThingGizmoPolicy.ShouldSuppressSlotGroupHeldThings(isArchoStorageParent: true));
        Assert.IsFalse(StoredThingGizmoPolicy.ShouldSuppressSlotGroupHeldThings(isArchoStorageParent: false));
      }

      Assert.IsFalse(StoredThingGizmoPolicy.IsSuppressing);
      Assert.IsFalse(StoredThingGizmoPolicy.ShouldSuppressSlotGroupHeldThings(isArchoStorageParent: true));
    }

    [TestMethod]
    public void NestedScopes_PreserveSuppressionUntilOutermostDisposed()
    {
      using (StoredThingGizmoPolicy.BeginSuppressScope())
      {
        Assert.IsTrue(StoredThingGizmoPolicy.IsSuppressing);

        using (StoredThingGizmoPolicy.BeginSuppressScope())
        {
          Assert.IsTrue(StoredThingGizmoPolicy.IsSuppressing);
        }

        Assert.IsTrue(StoredThingGizmoPolicy.IsSuppressing);
      }

      Assert.IsFalse(StoredThingGizmoPolicy.IsSuppressing);
    }

    [TestMethod]
    public void ExitSuppress_WhenZero_DoesNotUnderflow()
    {
      StoredThingGizmoPolicy.ExitSuppress();
      Assert.IsFalse(StoredThingGizmoPolicy.IsSuppressing);

      using (StoredThingGizmoPolicy.BeginSuppressScope())
      {
        Assert.IsTrue(StoredThingGizmoPolicy.IsSuppressing);
      }

      Assert.IsFalse(StoredThingGizmoPolicy.IsSuppressing);
    }

    [TestMethod]
    public void SuppressionScope_IsThreadLocal()
    {
      using var workerEntered = new ManualResetEventSlim(false);
      using var allowWorkerExit = new ManualResetEventSlim(false);
      bool workerObservedSuppression = false;
      bool mainObservedLeak = false;

      var worker = new Thread(() =>
      {
        using (StoredThingGizmoPolicy.BeginSuppressScope())
        {
          workerObservedSuppression = StoredThingGizmoPolicy.ShouldSuppressSlotGroupHeldThings(true);
          workerEntered.Set();
          allowWorkerExit.Wait();
        }
      });

      worker.Start();
      workerEntered.Wait();
      mainObservedLeak = StoredThingGizmoPolicy.IsSuppressing;
      allowWorkerExit.Set();
      worker.Join();

      Assert.IsTrue(workerObservedSuppression);
      Assert.IsFalse(mainObservedLeak);
    }

    [TestMethod]
    public void ShouldFilterGizmo_FiltersSelectStorageCommandsOnly()
    {
      Assert.IsTrue(StoredThingGizmoPolicy.ShouldFilterGizmo(isSelectStorageCommand: true));
      Assert.IsFalse(StoredThingGizmoPolicy.ShouldFilterGizmo(isSelectStorageCommand: false));
    }
  }
}
