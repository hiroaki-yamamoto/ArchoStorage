using System.Diagnostics;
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

    [TestMethod]
    public void GetBucketsWithItems_EmitsAllNonStackablesAndPreservesReservedHead()
    {
      var catalog = new StorageCatalog<FakeItem>(new FakeItemAdapter());
      var key = new ItemGroupKey("Apparel_Robe", "Cloth", quality: 2, hitPoints: 100);
      var robes = new List<FakeItem>();
      for (int i = 0; i < 10; i++)
      {
        var item = new FakeItem("Apparel_Robe", 1, 1, 40.0);
        robes.Add(item);
        catalog.Add(item, key, isPerishable: false);
      }

      IReadOnlyList<StorageBucketItems<FakeItem>> allBuckets = catalog.GetBucketsWithItems(respectReservations: true);
      Assert.HasCount(1, allBuckets);
      Assert.HasCount(10, allBuckets[0].Items);

      Assert.IsTrue(catalog.TryReserve(201, "Pawn_1", key, 3));
      IReadOnlyList<StorageBucketItems<FakeItem>> filteredBuckets = catalog.GetBucketsWithItems(respectReservations: true);
      Assert.HasCount(1, filteredBuckets);
      Assert.HasCount(7, filteredBuckets[0].Items);
      // Front 3 items remain untouched for reserved jobs.
      CollectionAssert.DoesNotContain((System.Collections.ICollection)filteredBuckets[0].Items, robes[0]);
      CollectionAssert.DoesNotContain((System.Collections.ICollection)filteredBuckets[0].Items, robes[1]);
      CollectionAssert.DoesNotContain((System.Collections.ICollection)filteredBuckets[0].Items, robes[2]);

      IReadOnlyList<StorageBucketItems<FakeItem>> unfiltered = catalog.GetBucketsWithItems(respectReservations: false);
      Assert.HasCount(10, unfiltered[0].Items);
    }

    [TestMethod]
    public void ExtractForTrade_SplitsMergedStacksAndClampsExcessReservations()
    {
      var catalog = new StorageCatalog<FakeItem>(new FakeItemAdapter());
      var key = new ItemGroupKey("Silver");
      var stack = new FakeItem("Silver", 500, 75, 1.0);
      catalog.Add(stack, key, isPerishable: false);

      Assert.IsTrue(catalog.TryReserve(301, "Pawn_1", key, 300));
      IReadOnlyList<FakeItem> extracted = catalog.ExtractForTrade(stack, key, 350);

      Assert.HasCount(5, extracted);
      Assert.AreEqual(75, extracted[0].StackCount);
      Assert.AreEqual(75, extracted[1].StackCount);
      Assert.AreEqual(75, extracted[2].StackCount);
      Assert.AreEqual(75, extracted[3].StackCount);
      Assert.AreEqual(50, extracted[4].StackCount);

      Assert.AreEqual(150L, catalog.TotalItemCount);
      Assert.AreEqual(150L, catalog.GetReservedQuantity(301, key));
      Assert.AreEqual(0L, catalog.GetAvailableCountByDef("Silver"));

      // Full remaining extraction cleans up bucket and reservations cleanly.
      IReadOnlyList<FakeItem> rest = catalog.ExtractForTrade(stack, key, 150);
      Assert.HasCount(2, rest);
      Assert.AreEqual(75, rest[0].StackCount);
      Assert.AreEqual(75, rest[1].StackCount);
      Assert.AreEqual(0L, catalog.TotalItemCount);
      Assert.AreEqual(0L, catalog.TotalMarketValue, 0.001);
      Assert.AreEqual(0, catalog.DistinctGroupCount);
      Assert.AreEqual(0L, catalog.GetReservedQuantity(301, key));
    }

    [TestMethod]
    public void ExtractForTrade_ExtractsExactNonStackableInstance()
    {
      var catalog = new StorageCatalog<FakeItem>(new FakeItemAdapter());
      var key = new ItemGroupKey("Gun_AssaultRifle", quality: 3, hitPoints: 100);
      var items = new List<FakeItem>();
      for (int i = 0; i < 50; i++)
      {
        var rifle = new FakeItem("Gun_AssaultRifle", 1, 1, 250.0);
        items.Add(rifle);
        catalog.Add(rifle, key, isPerishable: false);
      }

      FakeItem target = items[25];
      IReadOnlyList<FakeItem> extracted = catalog.ExtractForTrade(target, key, 1);
      Assert.HasCount(1, extracted);
      Assert.AreSame(target, extracted[0]);
      Assert.AreEqual(49L, catalog.TotalItemCount);
      Assert.AreEqual(49 * 250.0, catalog.TotalMarketValue, 0.001);
    }

    [TestMethod]
    public void RegisterPlacedItem_PreservesFourCellStacksAndSyncsLiveMutations()
    {
      var catalog = new StorageCatalog<FakeItem>(new FakeItemAdapter());
      var key = new ItemGroupKey("Steel");
      var s0 = new FakeItem("Steel", 1250, 75, 1.9);
      var s1 = new FakeItem("Steel", 1250, 75, 1.9);
      var s2 = new FakeItem("Steel", 1250, 75, 1.9);
      var s3 = new FakeItem("Steel", 1250, 75, 1.9);

      Assert.IsTrue(catalog.RegisterPlacedItem(s0, key, isPerishable: false));
      Assert.IsTrue(catalog.RegisterPlacedItem(s1, key, isPerishable: false));
      Assert.IsTrue(catalog.RegisterPlacedItem(s2, key, isPerishable: false));
      Assert.IsTrue(catalog.RegisterPlacedItem(s3, key, isPerishable: false));
      // Duplicate registration of the same live instance is ignored.
      Assert.IsFalse(catalog.RegisterPlacedItem(s0, key, isPerishable: false));

      Assert.HasCount(4, catalog.GetBucketItems(key));
      Assert.AreEqual(5000L, catalog.TotalItemCount);
      Assert.AreEqual(5000 * 1.9, catalog.TotalMarketValue, 0.01);

      Assert.IsTrue(catalog.TryReserve(401, "Pawn_1", key, 4500));

      // Simulate vanilla SplitOff taking 1000 from s0 on cell 0.
      s0.StackCount = 250;
      Assert.IsTrue(catalog.SyncBucketFromLiveItems(key));
      Assert.AreEqual(4000L, catalog.TotalItemCount);
      Assert.AreEqual(4000 * 1.9, catalog.TotalMarketValue, 0.01);
      Assert.AreEqual(4000L, catalog.GetReservedQuantity(401, key));
    }

    [TestMethod]
    public void Extract_FromFourCellStacks_ClampsToStackLimitAndPreservesRemainingCells()
    {
      var catalog = new StorageCatalog<FakeItem>(new FakeItemAdapter());
      var key = new ItemGroupKey("Steel");
      var s0 = new FakeItem("Steel", 100, 75, 1.9);
      var s1 = new FakeItem("Steel", 100, 75, 1.9);
      var s2 = new FakeItem("Steel", 40, 75, 1.9);
      var s3 = new FakeItem("Steel", 35, 75, 1.9);

      Assert.IsTrue(catalog.RegisterPlacedItem(s0, key, isPerishable: false));
      Assert.IsTrue(catalog.RegisterPlacedItem(s1, key, isPerishable: false));
      Assert.IsTrue(catalog.RegisterPlacedItem(s2, key, isPerishable: false));
      Assert.IsTrue(catalog.RegisterPlacedItem(s3, key, isPerishable: false));

      // Extract 75 units: consumes s3 (35) and s2 (40) cleanly.
      IReadOnlyList<FakeItem> first = catalog.Extract(key, 75);
      Assert.HasCount(2, first);
      Assert.AreEqual(75, first[0].StackCount + first[1].StackCount);
      Assert.AreEqual(200L, catalog.TotalItemCount);
      Assert.HasCount(2, catalog.GetBucketItems(key));

      // Extract another 75 units: splits 75 off s1 (leaving 25 on s1).
      IReadOnlyList<FakeItem> second = catalog.Extract(key, 75);
      Assert.HasCount(1, second);
      Assert.AreEqual(75, second[0].StackCount);
      Assert.AreEqual(25, s1.StackCount);
      Assert.AreEqual(125L, catalog.TotalItemCount);
    }

    [TestMethod]
    public void ComputeEvenCellCounts_SplitsAcrossUpToFourSlots()
    {
      CollectionAssert.AreEqual(new[] { 1250, 1250, 1250, 1250 }, StorageCatalog<FakeItem>.ComputeEvenCellCounts(5000));
      CollectionAssert.AreEqual(new[] { 3, 3, 2, 2 }, StorageCatalog<FakeItem>.ComputeEvenCellCounts(10));
      CollectionAssert.AreEqual(new[] { 1, 1, 1 }, StorageCatalog<FakeItem>.ComputeEvenCellCounts(3));
      CollectionAssert.AreEqual(new[] { 1 }, StorageCatalog<FakeItem>.ComputeEvenCellCounts(1));
      CollectionAssert.AreEqual(Array.Empty<int>(), StorageCatalog<FakeItem>.ComputeEvenCellCounts(0));
    }

    [TestMethod]
    public void GetAvailableCount_ReturnsO1UnreservedCountForSpecificKey()
    {
      var catalog = new StorageCatalog<FakeItem>(new FakeItemAdapter());
      var normalRobe = new ItemGroupKey("Apparel_Robe", "Cloth", quality: 2, hitPoints: 100);
      var goodRobe = new ItemGroupKey("Apparel_Robe", "Cloth", quality: 3, hitPoints: 100);

      for (int i = 0; i < 5; i++)
      {
        catalog.Add(new FakeItem("Apparel_Robe", 1, 1, 40.0), normalRobe, isPerishable: false);
      }

      for (int i = 0; i < 3; i++)
      {
        catalog.Add(new FakeItem("Apparel_Robe", 1, 1, 60.0), goodRobe, isPerishable: false);
      }

      Assert.IsTrue(catalog.TryReserve(701, "Pawn_1", normalRobe, 2));
      Assert.AreEqual(3L, catalog.GetAvailableCount(normalRobe));
      Assert.AreEqual(3L, catalog.GetAvailableCount(goodRobe));
      Assert.AreEqual(0L, catalog.GetAvailableCount(new ItemGroupKey("NonExistent")));
    }

    [TestMethod]
    public void RegisterPlacedItemAndRemoveExactItem_50000NonStackables_StayO1AndZeroDrift()
    {
      var catalog = new StorageCatalog<FakeItem>(new FakeItemAdapter());
      var key = new ItemGroupKey("Apparel_Robe", "Cloth", quality: 2, hitPoints: 100);
      var items = new List<FakeItem>(50_000);

      var sw = Stopwatch.StartNew();
      for (int i = 0; i < 50_000; i++)
      {
        var item = new FakeItem("Apparel_Robe", 1, 1, 19.37);
        items.Add(item);
        Assert.IsTrue(catalog.RegisterPlacedItem(item, key, isPerishable: false));
      }

      // Duplicate check stays O(1).
      Assert.IsFalse(catalog.RegisterPlacedItem(items[25_000], key, isPerishable: false));

      // Remove all 50,000 items from front/middle/back in O(1) each.
      for (int i = 0; i < items.Count; i++)
      {
        Assert.IsTrue(catalog.RemoveExactItem(items[i], key));
      }

      sw.Stop();
      Assert.AreEqual(0L, catalog.TotalItemCount);
      Assert.AreEqual(0d, catalog.TotalMarketValue);
      Assert.AreEqual(0, catalog.DistinctGroupCount);
      Assert.IsLessThan(2000, sw.ElapsedMilliseconds, $"50k RegisterPlacedItem + RemoveExactItem took {sw.ElapsedMilliseconds} ms");
    }

    [TestMethod]
    public void ConcurrentReserveReleaseAndExtract_RemainConsistent()
    {
      var catalog = new StorageCatalog<FakeItem>(new FakeItemAdapter());
      var key = new ItemGroupKey("Steel");
      catalog.Add(new FakeItem("Steel", 10_000, 75, 1.9), key, isPerishable: false);

      long extractedTotal = 0;
      Parallel.For(0, 8, worker =>
      {
        for (int i = 0; i < 100; i++)
        {
          int jobId = (worker * 1000) + i;
          string pawnId = $"Pawn_{worker}";
          if (catalog.TryReserve(jobId, pawnId, key, 5))
          {
            Assert.IsTrue(catalog.HasReservation(pawnId, key, jobId));
            Assert.IsTrue(catalog.HasReservation(pawnId, key));
            if ((i & 1) == 0)
            {
              IReadOnlyList<FakeItem> pulled = catalog.Extract(key, 5, releaseJobId: jobId);
              long pulledSum = 0;
              for (int j = 0; j < pulled.Count; j++)
              {
                pulledSum += pulled[j].StackCount;
              }

              Interlocked.Add(ref extractedTotal, pulledSum);
            }
            else
            {
              catalog.ReleaseReservation(jobId);
            }
          }
        }
      });

      Assert.AreEqual(10_000L - extractedTotal, catalog.TotalItemCount);
      Assert.AreEqual(catalog.TotalItemCount, catalog.GetAvailableCount(key));
    }

    [TestMethod]
    public void ReverseKeyIndex_TracksInsertedExtractedAndSyncedItemsInO1()
    {
      var catalog = new StorageCatalog<FakeItem>(new FakeItemAdapter());
      var stackKey = new ItemGroupKey("Steel");
      var weaponKey = new ItemGroupKey("Gun_AssaultRifle", quality: 3, hitPoints: 100);

      var primaryStack = new FakeItem("Steel", 50, 75, 1.9);
      var absorbedStack = new FakeItem("Steel", 25, 75, 1.9);
      Assert.IsFalse(catalog.Add(primaryStack, stackKey, isPerishable: false));
      Assert.IsTrue(catalog.Add(absorbedStack, stackKey, isPerishable: false));

      Assert.IsTrue(catalog.TryGetItemKey(primaryStack, out ItemGroupKey foundStackKey));
      Assert.AreEqual(stackKey, foundStackKey);
      Assert.IsFalse(catalog.TryGetItemKey(absorbedStack, out _));

      var rifle1 = new FakeItem("Gun_AssaultRifle", 1, 1, 250.0);
      var rifle2 = new FakeItem("Gun_AssaultRifle", 1, 1, 250.0);
      Assert.IsTrue(catalog.RegisterPlacedItem(rifle1, weaponKey, isPerishable: false));
      Assert.IsTrue(catalog.RegisterPlacedItem(rifle2, weaponKey, isPerishable: false));

      Assert.IsTrue(catalog.TryGetItemKey(rifle1, out ItemGroupKey foundWeaponKey));
      Assert.AreEqual(weaponKey, foundWeaponKey);

      // RemoveExactItem overload without key removes in O(1) and cleans up reverse index.
      Assert.IsTrue(catalog.RemoveExactItem(rifle1));
      Assert.IsFalse(catalog.RemoveExactItem(rifle1));
      Assert.IsFalse(catalog.TryGetItemKey(rifle1, out _));
      Assert.IsTrue(catalog.TryGetItemKey(rifle2, out _));

      // Partial extraction keeps primaryStack indexed while split piece is not indexed.
      IReadOnlyList<FakeItem> splitOut = catalog.Extract(stackKey, 10);
      Assert.HasCount(1, splitOut);
      Assert.IsTrue(catalog.TryGetItemKey(primaryStack, out _));
      Assert.IsFalse(catalog.TryGetItemKey(splitOut[0], out _));

      // SyncBucketFromLiveItems clears reverse index for depleted items.
      primaryStack.StackCount = 0;
      Assert.IsTrue(catalog.SyncBucketFromLiveItems(stackKey));
      Assert.IsFalse(catalog.TryGetItemKey(primaryStack, out _));

      catalog.Clear();
      Assert.IsFalse(catalog.TryGetItemKey(rifle2, out _));
    }

    [TestMethod]
    public void Version_IncrementsOnlyOnMutationsAndReservations()
    {
      var catalog = new StorageCatalog<FakeItem>(new FakeItemAdapter());
      var key = new ItemGroupKey("Apparel_Robe", "Cloth", quality: 2, hitPoints: 100);
      long v = catalog.Version;
      Assert.AreEqual(0L, v);

      // Read-only queries and no-op clears do not advance Version.
      _ = catalog.GetSnapshots();
      _ = catalog.GetAvailableCount(key);
      catalog.Clear();
      Assert.AreEqual(v, catalog.Version);

      var robe = new FakeItem("Apparel_Robe", 1, 1, 40.0);
      catalog.RegisterPlacedItem(robe, key, isPerishable: false);
      Assert.IsGreaterThan(v, catalog.Version);
      v = catalog.Version;

      // Reserving changes Version; idempotent re-reserve does not.
      Assert.IsTrue(catalog.TryReserve(10, "Pawn_1", key, 1));
      Assert.IsGreaterThan(v, catalog.Version);
      v = catalog.Version;

      Assert.IsTrue(catalog.TryReserve(10, "Pawn_1", key, 1));
      Assert.AreEqual(v, catalog.Version);

      // Releasing unknown job is a no-op; releasing active job advances Version.
      Assert.AreEqual(0L, catalog.ReleaseReservation(999));
      Assert.AreEqual(v, catalog.Version);

      Assert.AreEqual(1L, catalog.ReleaseReservation(10));
      Assert.IsGreaterThan(v, catalog.Version);
      v = catalog.Version;

      // Sync with unchanged live count does not advance Version.
      Assert.IsTrue(catalog.SyncBucketFromLiveItems(key));
      Assert.AreEqual(v, catalog.Version);

      // Removal advances Version.
      Assert.IsTrue(catalog.RemoveExactItem(robe));
      Assert.IsGreaterThan(v, catalog.Version);
    }

    [TestMethod]
    public void StructureVersion_SeparatesCountChangesFromBucketAndRepresentativeChanges()
    {
      var catalog = new StorageCatalog<FakeItem>(new FakeItemAdapter());
      var steelKey = new ItemGroupKey("Steel");
      var robeKey = new ItemGroupKey("Apparel_Robe", "Cloth", quality: 2, hitPoints: 100);

      long sv = catalog.StructureVersion;
      Assert.AreEqual(0L, sv);

      // Adding a new bucket advances both Version and StructureVersion.
      var steel1 = new FakeItem("Steel", 50, 75, 1.9);
      catalog.Add(steel1, steelKey, isPerishable: false);
      Assert.IsGreaterThan(sv, catalog.StructureVersion);
      sv = catalog.StructureVersion;
      long v = catalog.Version;

      // Merging into existing bucket advances Version only, not StructureVersion.
      catalog.Add(new FakeItem("Steel", 25, 75, 1.9), steelKey, isPerishable: false);
      Assert.IsGreaterThan(v, catalog.Version);
      Assert.AreEqual(sv, catalog.StructureVersion);
      v = catalog.Version;

      // Reserving / releasing advances Version only, not StructureVersion.
      Assert.IsTrue(catalog.TryReserve(101, "Pawn_1", steelKey, 20));
      Assert.IsGreaterThan(v, catalog.Version);
      Assert.AreEqual(sv, catalog.StructureVersion);
      v = catalog.Version;

      Assert.AreEqual(20L, catalog.ReleaseReservation(101));
      Assert.IsGreaterThan(v, catalog.Version);
      Assert.AreEqual(sv, catalog.StructureVersion);
      v = catalog.Version;

      // Partial extraction keeps bucket and representative intact -> StructureVersion unchanged.
      IReadOnlyList<FakeItem> pulled = catalog.Extract(steelKey, 10);
      Assert.HasCount(1, pulled);
      Assert.IsGreaterThan(v, catalog.Version);
      Assert.AreEqual(sv, catalog.StructureVersion);

      // Non-stackable group: adding 2nd item keeps Items[0] representative -> StructureVersion changes on 1st only.
      var robe1 = new FakeItem("Apparel_Robe", 1, 1, 40.0);
      var robe2 = new FakeItem("Apparel_Robe", 1, 1, 40.0);
      catalog.RegisterPlacedItem(robe1, robeKey, isPerishable: false);
      Assert.IsGreaterThan(sv, catalog.StructureVersion);
      sv = catalog.StructureVersion;

      catalog.RegisterPlacedItem(robe2, robeKey, isPerishable: false);
      Assert.AreEqual(sv, catalog.StructureVersion);

      // Removing the representative (Items[0]) promotes robe2 -> StructureVersion advances.
      Assert.IsTrue(catalog.RemoveExactItem(robe1));
      Assert.IsGreaterThan(sv, catalog.StructureVersion);
      sv = catalog.StructureVersion;

      // GetSnapshots(out version, out structureVersion) returns consistent versions.
      IReadOnlyList<StorageBucketSnapshot<FakeItem>> snaps = catalog.GetSnapshots(
        out long snapVersion,
        out long snapStructureVersion);
      Assert.HasCount(2, snaps);
      Assert.AreEqual(catalog.Version, snapVersion);
      Assert.AreEqual(sv, snapStructureVersion);

      // Removing last item in robeKey removes bucket -> StructureVersion advances.
      Assert.IsTrue(catalog.RemoveExactItem(robe2));
      Assert.IsGreaterThan(sv, catalog.StructureVersion);
      sv = catalog.StructureVersion;

      // Clear advances StructureVersion when non-empty.
      catalog.Clear();
      Assert.IsGreaterThan(sv, catalog.StructureVersion);
    }

    [TestMethod]
    public void GetAvailableCountForJob_IncludesOwnReservationAtomically()
    {
      var catalog = new StorageCatalog<FakeItem>(new FakeItemAdapter());
      var key = new ItemGroupKey("Steel");
      catalog.Add(new FakeItem("Steel", 100, 75, 1.9), key, isPerishable: false);

      Assert.IsFalse(catalog.HasActiveReservations);
      Assert.IsTrue(catalog.TryReserve(10, "Pawn_1", key, 70));
      Assert.IsTrue(catalog.TryReserve(20, "Pawn_2", key, 20));
      Assert.IsTrue(catalog.HasActiveReservations);

      Assert.AreEqual(10L, catalog.GetAvailableCountForJob(key, jobId: null));
      Assert.AreEqual(80L, catalog.GetAvailableCountForJob(key, jobId: 10));
      Assert.AreEqual(30L, catalog.GetAvailableCountForJob(key, jobId: 20));
      Assert.AreEqual(10L, catalog.GetAvailableCountForJob(key, jobId: 99));
      Assert.AreEqual(0L, catalog.GetAvailableCountForJob(new ItemGroupKey("Missing"), jobId: 10));

      catalog.ReleaseReservation(10);
      Assert.IsTrue(catalog.HasActiveReservations);
      catalog.ReleaseReservation(20);
      Assert.IsFalse(catalog.HasActiveReservations);
      Assert.AreEqual(100L, catalog.GetAvailableCountForJob(key, jobId: 10));
    }

    [TestMethod]
    public void TryCopyBucketItems_CopiesUpToCapacityAndReturnsFalseOnOverflow()
    {
      var catalog = new StorageCatalog<FakeItem>(new FakeItemAdapter());
      var key = new ItemGroupKey("Steel");
      var buffer = new FakeItem[4];

      Assert.IsTrue(catalog.TryCopyBucketItems(key, buffer, out int emptyCount));
      Assert.AreEqual(0, emptyCount);

      var s0 = new FakeItem("Steel", 50, 75, 1.9);
      var s1 = new FakeItem("Steel", 50, 75, 1.9);
      var s2 = new FakeItem("Steel", 50, 75, 1.9);
      var s3 = new FakeItem("Steel", 50, 75, 1.9);
      catalog.RegisterPlacedItem(s0, key, isPerishable: false);
      catalog.RegisterPlacedItem(s1, key, isPerishable: false);
      catalog.RegisterPlacedItem(s2, key, isPerishable: false);
      catalog.RegisterPlacedItem(s3, key, isPerishable: false);

      Assert.IsTrue(catalog.TryCopyBucketItems(key, buffer, out int copied));
      Assert.AreEqual(4, copied);
      Assert.AreSame(s0, buffer[0]);
      Assert.AreSame(s3, buffer[3]);

      // Adding a 5th stack overflows a 4-element destination span cleanly.
      var s4 = new FakeItem("Steel", 50, 75, 1.9);
      catalog.RegisterPlacedItem(s4, key, isPerishable: false);
      Assert.IsFalse(catalog.TryCopyBucketItems(key, buffer, out int overflowCopied));
      Assert.AreEqual(0, overflowCopied);
    }

    [TestMethod]
    public void FillEvenCellCounts_MatchesComputeEvenCellCounts()
    {
      Span<int> buffer = stackalloc int[4];

      Assert.AreEqual(0, StorageCatalog<FakeItem>.FillEvenCellCounts(0, buffer));

      int c1 = StorageCatalog<FakeItem>.FillEvenCellCounts(1, buffer);
      Assert.AreEqual(1, c1);
      Assert.AreEqual(1, buffer[0]);

      int c10 = StorageCatalog<FakeItem>.FillEvenCellCounts(10, buffer);
      Assert.AreEqual(4, c10);
      CollectionAssert.AreEqual(new[] { 3, 3, 2, 2 }, buffer[..c10].ToArray());

      int c5000 = StorageCatalog<FakeItem>.FillEvenCellCounts(5000, buffer);
      Assert.AreEqual(4, c5000);
      CollectionAssert.AreEqual(new[] { 1250, 1250, 1250, 1250 }, buffer[..c5000].ToArray());
    }

    [TestMethod]
    public void RegisterPlacedItem_ReindexesWhenItemMovesToNewKeyWithoutDuplication()
    {
      var catalog = new StorageCatalog<FakeItem>(new FakeItemAdapter());
      var freshKey = new ItemGroupKey("MealSimple", rotStage: 0, rotBucket: 0);
      var agingKey = new ItemGroupKey("MealSimple", rotStage: 0, rotBucket: 5);
      var meal = new FakeItem("MealSimple", 10, 10, 12.0);

      Assert.IsTrue(catalog.RegisterPlacedItem(meal, freshKey, isPerishable: true));
      Assert.AreEqual(10L, catalog.TotalItemCount);
      Assert.AreEqual(1, catalog.DistinctGroupCount);
      Assert.AreEqual(1, catalog.PerishableGroupCount);

      // Re-registering the same live instance under a new key moves it cleanly.
      Assert.IsTrue(catalog.RegisterPlacedItem(meal, agingKey, isPerishable: true));
      Assert.AreEqual(10L, catalog.TotalItemCount);
      Assert.AreEqual(120.0, catalog.TotalMarketValue, 0.001);
      Assert.AreEqual(1, catalog.DistinctGroupCount);
      Assert.AreEqual(1, catalog.PerishableGroupCount);
      Assert.IsTrue(catalog.TryGetItemKey(meal, out ItemGroupKey currentKey));
      Assert.AreEqual(agingKey, currentKey);
      Assert.AreEqual(0L, catalog.GetAvailableCount(freshKey));
      Assert.AreEqual(10L, catalog.GetAvailableCount(agingKey));
    }

    [TestMethod]
    public void VirtualReservation_EqualityOperatorsMatchEquals()
    {
      var key = new ItemGroupKey("Steel");
      var r1 = new VirtualReservation(1, "Pawn_1", key, 5);
      var r2 = new VirtualReservation(1, "Pawn_1", key, 5);
      var r3 = new VirtualReservation(1, "Pawn_1", key, 10);

      Assert.IsTrue(r1 == r2);
      Assert.IsFalse(r1 != r2);
      Assert.IsTrue(r1 != r3);
      Assert.IsFalse(r1 == r3);
      Assert.AreEqual(r1.GetHashCode(), r2.GetHashCode());
    }

    [TestMethod]
    public void GetReservableStackCountForJob_IncludesOwnReservationAndClampsToTargetStack()
    {
      var catalog = new StorageCatalog<FakeItem>(new FakeItemAdapter());
      var key = new ItemGroupKey("RL_Saviour", hitPoints: 959);
      // Two cell stacks (1 + 1 = 2 total); job 10 reserves 2 (or 1 on stack1) leaving 0 unreserved.
      var stack1 = new FakeItem("RL_Saviour", 1, 75, 100.0);
      var stack2 = new FakeItem("RL_Saviour", 1, 75, 100.0);
      catalog.RegisterPlacedItem(stack1, key, isPerishable: false);
      catalog.RegisterPlacedItem(stack2, key, isPerishable: false);

      // Before reservation: clamped to physical target stackCount (1), even though bucket has 2.
      Assert.AreEqual(1, catalog.GetReservableStackCountForJob(key, jobId: 10, targetStackCount: stack1.StackCount));

      // Simulate TendPatient.TryMakePreToilReservations reserving all remaining units.
      Assert.IsTrue(catalog.TryReserve(10, "Pawn_Missy", key, 2));
      Assert.AreEqual(0L, catalog.GetAvailableCount(key));

      // Simulate Toils_Tend.ReserveMedicine re-querying CanReserveStack for the same job 10:
      // must still see its own reservation (clamped to target stackCount), while other/null jobs see 0.
      Assert.AreEqual(1, catalog.GetReservableStackCountForJob(key, jobId: 10, targetStackCount: stack1.StackCount));
      Assert.AreEqual(0, catalog.GetReservableStackCountForJob(key, jobId: 99, targetStackCount: stack1.StackCount));
      Assert.AreEqual(0, catalog.GetReservableStackCountForJob(key, jobId: null, targetStackCount: stack1.StackCount));
      Assert.AreEqual(0, catalog.GetReservableStackCountForJob(key, jobId: 10, targetStackCount: 0));
      Assert.AreEqual(0, catalog.GetReservableStackCountForJob(key, jobId: 10, targetStackCount: -1));

      // Re-reserving the same or smaller amount for job 10 succeeds idempotently.
      Assert.IsTrue(catalog.TryReserve(10, "Pawn_Missy", key, 1));
    }

    [TestMethod]
    public void GetReservableStackCountForJob_RespectsOtherJobsReservationsOnSingleOversizedStack()
    {
      var catalog = new StorageCatalog<FakeItem>(new FakeItemAdapter());
      var key = new ItemGroupKey("MedicineIndustrial");
      var stack = new FakeItem("MedicineIndustrial", 10, 25, 18.0);
      catalog.RegisterPlacedItem(stack, key, isPerishable: false);

      Assert.IsTrue(catalog.TryReserve(101, "Pawn_1", key, 7));
      Assert.IsTrue(catalog.TryReserve(102, "Pawn_2", key, 3));

      // Remaining unreserved is 0; each job sees only its own reserved portion.
      Assert.AreEqual(7, catalog.GetReservableStackCountForJob(key, jobId: 101, targetStackCount: stack.StackCount));
      Assert.AreEqual(3, catalog.GetReservableStackCountForJob(key, jobId: 102, targetStackCount: stack.StackCount));
      Assert.AreEqual(0, catalog.GetReservableStackCountForJob(key, jobId: 103, targetStackCount: stack.StackCount));
    }

    [TestMethod]
    public void TryReindexItem_AtomicallyMovesAndMergesItemsAcrossKeys()
    {
      var catalog = new StorageCatalog<FakeItem>(new FakeItemAdapter());
      var freshKey = new ItemGroupKey("MealSimple", rotStage: 0, rotBucket: 0);
      var agingKey = new ItemGroupKey("MealSimple", rotStage: 0, rotBucket: 4);

      var meal1 = new FakeItem("MealSimple", 5, 10, 12.0);
      var meal2 = new FakeItem("MealSimple", 3, 10, 12.0);
      Assert.IsTrue(catalog.RegisterPlacedItem(meal1, freshKey, isPerishable: true));
      Assert.IsTrue(catalog.RegisterPlacedItem(meal2, agingKey, isPerishable: true));

      // Move without merging keeps distinct instances under the new key.
      Assert.IsTrue(catalog.TryReindexItem(meal1, freshKey, agingKey, isPerishable: true, allowMerge: false, out bool absorbedNoMerge));
      Assert.IsFalse(absorbedNoMerge);
      Assert.AreEqual(8L, catalog.TotalItemCount);
      Assert.AreEqual(1, catalog.DistinctGroupCount);
      Assert.HasCount(2, catalog.GetBucketItems(agingKey));
      Assert.IsTrue(catalog.TryGetItemKey(meal1, out ItemGroupKey updatedKey));
      Assert.AreEqual(agingKey, updatedKey);

      // Re-indexing back with allowMerge absorbs into existing stack in the destination bucket.
      var rottenKey = new ItemGroupKey("MealSimple", rotStage: 1, rotBucket: 20);
      var meal3 = new FakeItem("MealSimple", 4, 10, 12.0);
      Assert.IsTrue(catalog.RegisterPlacedItem(meal3, rottenKey, isPerishable: true));
      Assert.IsTrue(catalog.TryReindexItem(meal1, agingKey, rottenKey, isPerishable: true, allowMerge: true, out bool absorbedMerge));
      Assert.IsTrue(absorbedMerge);
      Assert.AreEqual(9, meal3.StackCount);
      Assert.AreEqual(12L, catalog.TotalItemCount);
      Assert.AreEqual(2, catalog.DistinctGroupCount);
      Assert.IsFalse(catalog.TryGetItemKey(meal1, out _));
    }

    [TestMethod]
    public void TryReindexItem_NoOpOnSameKeyOrMismatchedExpectedKey()
    {
      var catalog = new StorageCatalog<FakeItem>(new FakeItemAdapter());
      var keyA = new ItemGroupKey("MealSimple", rotStage: 0, rotBucket: 0);
      var keyB = new ItemGroupKey("MealSimple", rotStage: 0, rotBucket: 5);
      var meal = new FakeItem("MealSimple", 5, 10, 12.0);
      catalog.RegisterPlacedItem(meal, keyA, isPerishable: true);

      long versionBefore = catalog.Version;
      Assert.IsFalse(catalog.TryReindexItem(meal, keyA, keyA, isPerishable: true, allowMerge: false, out _));
      Assert.IsFalse(catalog.TryReindexItem(meal, keyB, keyA, isPerishable: true, allowMerge: false, out _));
      Assert.AreEqual(versionBefore, catalog.Version);
      Assert.AreEqual(5L, catalog.TotalItemCount);
    }

    [TestMethod]
    public void TryReindexItem_ConcurrentReindexAndReadsNeverLoseItemCount()
    {
      var catalog = new StorageCatalog<FakeItem>(new FakeItemAdapter());
      var keyA = new ItemGroupKey("MealSimple", rotStage: 0, rotBucket: 1);
      var keyB = new ItemGroupKey("MealSimple", rotStage: 0, rotBucket: 2);
      var meal = new FakeItem("MealSimple", 10, 10, 12.0);
      catalog.RegisterPlacedItem(meal, keyA, isPerishable: true);

      using var cts = new CancellationTokenSource();
      var readerTask = Task.Run(() =>
      {
        while (!cts.IsCancellationRequested)
        {
          // Under atomic reindex, lock-free totals and group counts never transiently drop to 0.
          Assert.AreEqual(10L, catalog.TotalItemCount);
          Assert.AreEqual(1, catalog.DistinctGroupCount);
          Assert.AreEqual(1, catalog.PerishableGroupCount);
          Assert.AreEqual(120.0, catalog.TotalMarketValue, 0.001);
          Assert.IsTrue(catalog.TryGetItemKey(meal, out _));
        }
      });

      try
      {
        ItemGroupKey current = keyA;
        for (int i = 0; i < 2000; i++)
        {
          ItemGroupKey next = current.Equals(keyA) ? keyB : keyA;
          Assert.IsTrue(catalog.TryReindexItem(meal, current, next, isPerishable: true, allowMerge: false, out _));
          current = next;
        }
      }
      finally
      {
        cts.Cancel();
        readerTask.GetAwaiter().GetResult();
      }

      Assert.AreEqual(10L, catalog.TotalItemCount);
    }

    [TestMethod]
    public void RemoveExactItem_WhenLiveStackCountAlreadyZeroed_SubtractsTrackedCountWithZeroDrift()
    {
      var catalog = new StorageCatalog<FakeItem>(new FakeItemAdapter());
      var mealKey = new ItemGroupKey("MealSimple");
      var steelKey = new ItemGroupKey("Steel");

      var meal1 = new FakeItem("MealSimple", 50, 10, 12.0);
      var meal2 = new FakeItem("MealSimple", 20, 10, 12.0);
      var steel = new FakeItem("Steel", 100, 75, 2.0);

      catalog.RegisterPlacedItem(meal1, mealKey, isPerishable: true);
      catalog.RegisterPlacedItem(meal2, mealKey, isPerishable: true);
      catalog.RegisterPlacedItem(steel, steelKey, isPerishable: false);

      // Simulate external depletion/destruction setting StackCount = 0 before RemoveExactItem runs.
      meal1.StackCount = 0;
      Assert.IsTrue(catalog.RemoveExactItem(meal1, mealKey));
      Assert.AreEqual(120L, catalog.TotalItemCount);
      Assert.AreEqual(20L, catalog.GetAvailableCount(mealKey));
      Assert.AreEqual((20 * 12.0) + (100 * 2.0), catalog.TotalMarketValue, 0.001);

      // Deplete the last stack in mealKey while steelKey still exists.
      meal2.StackCount = 0;
      Assert.IsTrue(catalog.RemoveExactItem(meal2));
      Assert.AreEqual(100L, catalog.TotalItemCount);
      Assert.AreEqual(1, catalog.DistinctGroupCount);
      Assert.AreEqual(0, catalog.PerishableGroupCount);
      Assert.AreEqual(200.0, catalog.TotalMarketValue, 0.001);
    }

    [TestMethod]
    public void Add_DuplicateLiveInstance_IsIdempotentAndDoesNotDoubleCount()
    {
      var catalog = new StorageCatalog<FakeItem>(new FakeItemAdapter());
      var key = new ItemGroupKey("Apparel_Robe", "Cloth", quality: 2, hitPoints: 100);
      var robe = new FakeItem("Apparel_Robe", 1, 1, 40.0);

      Assert.IsFalse(catalog.Add(robe, key, isPerishable: false));
      Assert.IsFalse(catalog.Add(robe, key, isPerishable: false));

      Assert.AreEqual(1L, catalog.TotalItemCount);
      Assert.AreEqual(40.0, catalog.TotalMarketValue, 0.001);
      Assert.HasCount(1, catalog.GetBucketItems(key));
    }

    [TestMethod]
    public void ReleaseReservation_ByJobIdAndKey_ReleasesOnlyTargetedKey()
    {
      var catalog = new StorageCatalog<FakeItem>(new FakeItemAdapter());
      var neutroKey = new ItemGroupKey("Neutroamine");
      var clothKey = new ItemGroupKey("Cloth");

      catalog.Add(new FakeItem("Neutroamine", 20, 75, 6.0), neutroKey, isPerishable: false);
      catalog.Add(new FakeItem("Cloth", 30, 75, 1.5), clothKey, isPerishable: false);

      Assert.IsTrue(catalog.TryReserve(601, "Pawn_1", neutroKey, 5));
      Assert.IsTrue(catalog.TryReserve(601, "Pawn_1", clothKey, 10));

      Assert.AreEqual(5L, catalog.ReleaseReservation(601, neutroKey));
      Assert.AreEqual(0L, catalog.GetReservedQuantity(601, neutroKey));
      Assert.AreEqual(20L, catalog.GetAvailableCount(neutroKey));

      // Cloth reservation for the same job remains intact.
      Assert.AreEqual(10L, catalog.GetReservedQuantity(601, clothKey));
      Assert.AreEqual(20L, catalog.GetAvailableCount(clothKey));
      Assert.IsTrue(catalog.HasActiveReservations);

      // Releasing an unreserved key is a no-op.
      Assert.AreEqual(0L, catalog.ReleaseReservation(601, neutroKey));

      Assert.AreEqual(10L, catalog.ReleaseReservation(601, clothKey));
      Assert.IsFalse(catalog.HasActiveReservations);
    }

    [TestMethod]
    public void RebuildPreservingReservations_ConcurrentLockFreeReadsNeverObserveZeroDip()
    {
      var catalog = new StorageCatalog<FakeItem>(new FakeItemAdapter());
      var key = new ItemGroupKey("Steel");
      var stack = new FakeItem("Steel", 500, 75, 2.0);
      var entries = new[] { (stack, key, false) };
      catalog.RebuildPreservingReservations(entries, allowMerge: false);

      using var cts = new CancellationTokenSource();
      var readerTask = Task.Run(() =>
      {
        while (!cts.IsCancellationRequested)
        {
          Assert.AreEqual(500L, catalog.TotalItemCount);
          Assert.AreEqual(1, catalog.DistinctGroupCount);
          Assert.AreEqual(1000.0, catalog.TotalMarketValue, 0.001);
        }
      });

      try
      {
        for (int i = 0; i < 2000; i++)
        {
          catalog.RebuildPreservingReservations(entries, allowMerge: false);
        }
      }
      finally
      {
        cts.Cancel();
        readerTask.GetAwaiter().GetResult();
      }
    }
  }
}
