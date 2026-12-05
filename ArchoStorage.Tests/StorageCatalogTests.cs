using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading.Tasks;
using ArchoStorage.Domain;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ArchoStorage.Tests
{
  internal sealed class FakeItem
  {
    public FakeItem(string defName, int stackCount, int stackLimit, double unitValue)
    {
      DefName = defName;
      StackCount = stackCount;
      StackLimit = stackLimit;
      UnitValue = unitValue;
    }

    public string DefName { get; }
    public int StackCount { get; set; }
    public int StackLimit { get; }
    public double UnitValue { get; }
  }

  internal sealed class FakeItemAdapter : IItemAdapter<FakeItem>
  {
    public int GetStackCount(FakeItem item) => item.StackCount;
    public int GetStackLimit(FakeItem item) => item.StackLimit;
    public double GetUnitMarketValue(FakeItem item) => item.UnitValue;

    public bool TryMergeUnlimited(FakeItem target, FakeItem incoming)
    {
      target.StackCount += incoming.StackCount;
      incoming.StackCount = 0;
      return true;
    }

    public FakeItem SplitOff(FakeItem source, int count)
    {
      source.StackCount -= count;
      return new FakeItem(source.DefName, count, source.StackLimit, source.UnitValue);
    }
  }

  [TestClass]
  public sealed class StorageCatalogTests
  {
    [TestMethod]
    public void StackableItems_MergeVirtuallyAndExtractClampedStacks()
    {
      var catalog = new StorageCatalog<FakeItem>(new FakeItemAdapter());
      var key = new ItemGroupKey("Steel");

      for (int i = 0; i < 10; i++)
      {
        catalog.Add(new FakeItem("Steel", 75, 75, 1.9), key, isPerishable: false);
      }

      Assert.AreEqual(750L, catalog.TotalItemCount);
      Assert.AreEqual(1, catalog.DistinctGroupCount);
      Assert.AreEqual(750 * 1.9, catalog.TotalMarketValue, 0.001);

      IReadOnlyList<FakeItem> extracted = catalog.Extract(key, 160);
      Assert.AreEqual(3, extracted.Count);
      Assert.AreEqual(75, extracted[0].StackCount);
      Assert.AreEqual(75, extracted[1].StackCount);
      Assert.AreEqual(10, extracted[2].StackCount);
      Assert.AreEqual(590L, catalog.TotalItemCount);
    }

    [TestMethod]
    public void NonStackable50000Robes_IngestQueryAndExtractFastWithZeroPerishableOverhead()
    {
      var catalog = new StorageCatalog<FakeItem>(new FakeItemAdapter());
      var key = new ItemGroupKey("Apparel_Robe", "Cloth", quality: 2, hitPoints: 100);

      var sw = Stopwatch.StartNew();
      for (int i = 0; i < 50_000; i++)
      {
        catalog.Add(new FakeItem("Apparel_Robe", 1, 1, 42.5), key, isPerishable: false);
      }
      sw.Stop();

      Assert.AreEqual(50_000L, catalog.TotalItemCount);
      Assert.AreEqual(1, catalog.DistinctGroupCount);
      Assert.AreEqual(0, catalog.PerishableGroupCount);
      Assert.AreEqual(50_000 * 42.5, catalog.TotalMarketValue, 0.01);
      Assert.IsLessThan(2000, sw.ElapsedMilliseconds, $"50k insert took {sw.ElapsedMilliseconds} ms");

      IReadOnlyList<FakeItem> pulled = catalog.Extract(key, 5);
      Assert.HasCount(5, pulled);
      Assert.AreEqual(49_995L, catalog.TotalItemCount);
    }

    [TestMethod]
    public void VirtualReservations_PreventOverAllocationAndReleaseCleanly()
    {
      var catalog = new StorageCatalog<FakeItem>(new FakeItemAdapter());
      var key = new ItemGroupKey("ComponentIndustrial");
      catalog.Add(new FakeItem("ComponentIndustrial", 10, 50, 32.0), key, isPerishable: false);

      Assert.IsTrue(catalog.TryReserve(101, "Pawn_1", key, 6));
      Assert.AreEqual(4L, catalog.GetAvailableCountByDef("ComponentIndustrial"));
      Assert.IsFalse(catalog.TryReserve(102, "Pawn_2", key, 5));
      Assert.IsTrue(catalog.TryReserve(102, "Pawn_2", key, 4));
      Assert.AreEqual(0L, catalog.GetAvailableCountByDef("ComponentIndustrial"));

      Assert.AreEqual(6L, catalog.ReleaseReservation(101));
      Assert.AreEqual(6L, catalog.GetAvailableCountByDef("ComponentIndustrial"));

      IReadOnlyList<FakeItem> extracted = catalog.Extract(key, 4, releaseJobId: 102);
      Assert.HasCount(1, extracted);
      Assert.AreEqual(4, extracted[0].StackCount);
      Assert.AreEqual(6L, catalog.TotalItemCount);
      Assert.AreEqual(6L, catalog.GetAvailableCountByDef("ComponentIndustrial"));
    }

    [TestMethod]
    public void ConcurrentOperations_RemainConsistent()
    {
      var catalog = new StorageCatalog<FakeItem>(new FakeItemAdapter());
      var key = new ItemGroupKey("Plasteel");

      Parallel.For(0, 8, worker =>
      {
        for (int i = 0; i < 500; i++)
        {
          catalog.Add(new FakeItem("Plasteel", 10, 75, 9.0), key, isPerishable: false);
          _ = catalog.TotalItemCount;
          _ = catalog.TotalMarketValue;
        }
      });

      Assert.AreEqual(40_000L, catalog.TotalItemCount);
    }

    [TestMethod]
    public void SameJobCanReserveMultipleDistinctKeysAndReleasePerKeyOnExtract()
    {
      var catalog = new StorageCatalog<FakeItem>(new FakeItemAdapter());
      var neutroKey = new ItemGroupKey("Neutroamine");
      var clothKey = new ItemGroupKey("Cloth");
      catalog.Add(new FakeItem("Neutroamine", 20, 75, 6.0), neutroKey, isPerishable: false);
      catalog.Add(new FakeItem("Cloth", 30, 75, 1.5), clothKey, isPerishable: false);

      Assert.IsTrue(catalog.TryReserve(500, "Pawn_1", neutroKey, 5));
      Assert.IsTrue(catalog.TryReserve(500, "Pawn_1", clothKey, 10));
      // Idempotent re-reservation for the same (jobId, key) succeeds.
      Assert.IsTrue(catalog.TryReserve(500, "Pawn_1", neutroKey, 5));

      Assert.AreEqual(15L, catalog.GetAvailableCountByDef("Neutroamine"));
      Assert.AreEqual(20L, catalog.GetAvailableCountByDef("Cloth"));

      // Extracting Neutroamine releases only the Neutroamine reservation for job 500;
      // Cloth remains reserved until extracted or ReleaseReservation(500) is called.
      IReadOnlyList<FakeItem> extracted = catalog.Extract(neutroKey, 5, releaseJobId: 500);
      Assert.HasCount(1, extracted);
      Assert.AreEqual(5, extracted[0].StackCount);
      Assert.AreEqual(15L, catalog.GetAvailableCountByDef("Neutroamine"));
      Assert.AreEqual(20L, catalog.GetAvailableCountByDef("Cloth"));

      Assert.AreEqual(10L, catalog.ReleaseReservation(500));
      Assert.AreEqual(30L, catalog.GetAvailableCountByDef("Cloth"));
    }

    [TestMethod]
    public void RebuildPreservingReservations_KeepsValidAndClampsOrDropsShrunk()
    {
      var catalog = new StorageCatalog<FakeItem>(new FakeItemAdapter());
      var yayoKey = new ItemGroupKey("Yayo");
      var steelKey = new ItemGroupKey("Steel");
      var mealKey = new ItemGroupKey("MealSimple");

      var yayo = new FakeItem("Yayo", 10, 150, 21.0);
      var steel = new FakeItem("Steel", 10, 75, 1.9);
      var meal = new FakeItem("MealSimple", 5, 10, 12.0);

      catalog.Add(yayo, yayoKey, isPerishable: false);
      catalog.Add(steel, steelKey, isPerishable: false);
      catalog.Add(meal, mealKey, isPerishable: true);

      Assert.IsTrue(catalog.TryReserve(101, "Pawn_1", yayoKey, 2));
      Assert.IsTrue(catalog.TryReserve(102, "Pawn_2", steelKey, 8));
      Assert.IsTrue(catalog.TryReserve(103, "Pawn_3", mealKey, 3));

      // Simulate external mutation: 1 Yayo taken, Steel reduced to 5, Meal removed completely.
      yayo.StackCount = 9;
      steel.StackCount = 5;
      catalog.RebuildPreservingReservations(new[]
      {
        (yayo, yayoKey, false),
        (steel, steelKey, false)
      });

      Assert.AreEqual(2L, catalog.GetReservedQuantity(101, yayoKey));
      Assert.AreEqual(7L, catalog.GetAvailableCountByDef("Yayo"));
      Assert.IsTrue(catalog.HasReservation("Pawn_1", yayoKey, 101));
      Assert.IsFalse(catalog.HasReservation("Pawn_1", yayoKey, 999));

      Assert.AreEqual(5L, catalog.GetReservedQuantity(102, steelKey));
      Assert.AreEqual(0L, catalog.GetAvailableCountByDef("Steel"));

      Assert.AreEqual(0L, catalog.GetReservedQuantity(103, mealKey));
      Assert.IsFalse(catalog.HasReservation("Pawn_3", mealKey));
    }
  }
}
