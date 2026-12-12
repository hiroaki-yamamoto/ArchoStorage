using ArchoStorage.Domain;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ArchoStorage.Tests
{
  [TestClass]
  public sealed class ItemGroupKeyTests
  {
    [TestMethod]
    public void IdenticalAttributes_ProduceEqualKeysAndHashCodes()
    {
      var k1 = new ItemGroupKey(
        defName: "Apparel_Robe",
        stuffDefName: "Cloth",
        quality: 2,
        hitPoints: 100,
        wornByCorpse: false,
        biocoded: false,
        biocodedPawnId: null,
        styleDefName: null,
        colorArgb: null,
        rotStage: 0,
        rotBucket: 0,
        ingredientsSignature: null,
        innerThingDefName: null);

      var k2 = new ItemGroupKey(
        defName: "Apparel_Robe",
        stuffDefName: "Cloth",
        quality: 2,
        hitPoints: 100);

      Assert.AreEqual(k1, k2);
      Assert.AreEqual(k1.GetHashCode(), k2.GetHashCode());
      Assert.IsTrue(k1 == k2);
    }

    [TestMethod]
    public void DifferingAttributes_ProduceDistinctKeys()
    {
      var baseline = new ItemGroupKey("Apparel_Robe", "Cloth", quality: 2, hitPoints: 100);

      Assert.AreNotEqual(baseline, new ItemGroupKey("Apparel_Robe", "DevilstrandCloth", quality: 2, hitPoints: 100));
      Assert.AreNotEqual(baseline, new ItemGroupKey("Apparel_Robe", "Cloth", quality: 3, hitPoints: 100));
      Assert.AreNotEqual(baseline, new ItemGroupKey("Apparel_Robe", "Cloth", quality: 2, hitPoints: 99));
      Assert.AreNotEqual(baseline, new ItemGroupKey("Apparel_Robe", "Cloth", quality: 2, hitPoints: 100, wornByCorpse: true));
      Assert.AreNotEqual(baseline, new ItemGroupKey("Apparel_Robe", "Cloth", quality: 2, hitPoints: 100, biocoded: true, biocodedPawnId: "Pawn_1"));
      Assert.AreNotEqual(baseline, new ItemGroupKey("Apparel_Robe", "Cloth", quality: 2, hitPoints: 100, styleDefName: "Morbid"));
      Assert.AreNotEqual(baseline, new ItemGroupKey("Apparel_Robe", "Cloth", quality: 2, hitPoints: 100, colorArgb: unchecked((int)0xFFFF0000)));
      Assert.AreNotEqual(baseline, new ItemGroupKey("MealSimple", rotStage: 1, rotBucket: 5, ingredientsSignature: "Meat_Muffalo,RawRice"));
    }

    [TestMethod]
    public void MinifiedBuildings_GroupByInnerBuildingAndAttributes()
    {
      var woodBed1 = new ItemGroupKey(
        defName: "MinifiedThing",
        stuffDefName: "WoodLog",
        quality: 2,
        hitPoints: 160,
        innerThingDefName: "Bed");

      var woodBed2 = new ItemGroupKey(
        defName: "MinifiedThing",
        stuffDefName: "WoodLog",
        quality: 2,
        hitPoints: 160,
        innerThingDefName: "Bed");

      var steelBed = new ItemGroupKey(
        defName: "MinifiedThing",
        stuffDefName: "Steel",
        quality: 2,
        hitPoints: 160,
        innerThingDefName: "Bed");

      var woodDresser = new ItemGroupKey(
        defName: "MinifiedThing",
        stuffDefName: "WoodLog",
        quality: 2,
        hitPoints: 160,
        innerThingDefName: "Dresser");

      var paintedBed = new ItemGroupKey(
        defName: "MinifiedThing",
        stuffDefName: "WoodLog",
        quality: 2,
        hitPoints: 160,
        colorArgb: unchecked((int)0xFF336699),
        innerThingDefName: "Bed");

      Assert.AreEqual(woodBed1, woodBed2);
      Assert.AreEqual(woodBed1.GetHashCode(), woodBed2.GetHashCode());
      Assert.AreNotEqual(woodBed1, steelBed);
      Assert.AreNotEqual(woodBed1, woodDresser);
      Assert.AreNotEqual(woodBed1, paintedBed);
    }

    [TestMethod]
    public void DefaultKey_HasConsistentEqualityAndHashCode()
    {
      ItemGroupKey def1 = default;
      ItemGroupKey def2 = default;
      var constructed = new ItemGroupKey("Steel");

      Assert.AreEqual(def1, def2);
      Assert.AreEqual(def1.GetHashCode(), def2.GetHashCode());
      Assert.AreNotEqual(def1, constructed);
      Assert.AreNotEqual(constructed, def1);
    }

    [TestMethod]
    public void BooksWithDifferingAttributes_ProduceDistinctKeysAndSeparateCatalogBuckets()
    {
      string? textbook1Sig = BookAttributeSignatureBuilder.Build(
        "Marksman Manual",
        "Teaches shooting.",
        mentalBreakChancePerHour: 0f,
        joyFactor: 1f,
        mentalBreakIntensity: 1,
        doerSignatures: new[]
        {
          BookAttributeSignatureBuilder.FormatNamedFloatEntries(
            "RimWorld.BookOutcomeDoerGainSkillExp",
            new[] { ("Shooting", 0.1f) })
        });

      string? textbook2Sig = BookAttributeSignatureBuilder.Build(
        "Chef's Guide",
        "Teaches cooking.",
        mentalBreakChancePerHour: 0f,
        joyFactor: 1f,
        mentalBreakIntensity: 1,
        doerSignatures: new[]
        {
          BookAttributeSignatureBuilder.FormatNamedFloatEntries(
            "RimWorld.BookOutcomeDoerGainSkillExp",
            new[] { ("Cooking", 0.1f) })
        });

      var textbook1Key = new ItemGroupKey("TextBook", quality: 2, hitPoints: 60, bookAttributesSignature: textbook1Sig);
      var textbook1KeyCopy = new ItemGroupKey("TextBook", quality: 2, hitPoints: 60, bookAttributesSignature: textbook1Sig);
      var textbook2Key = new ItemGroupKey("TextBook", quality: 2, hitPoints: 60, bookAttributesSignature: textbook2Sig);

      Assert.AreEqual(textbook1Key, textbook1KeyCopy);
      Assert.AreEqual(textbook1Key.GetHashCode(), textbook1KeyCopy.GetHashCode());
      Assert.AreNotEqual(textbook1Key, textbook2Key);

      var catalog = new StorageCatalog<FakeItem>(new FakeItemAdapter());
      var book1 = new FakeItem("TextBook", 1, 1, 160.0);
      var book2 = new FakeItem("TextBook", 1, 1, 160.0);
      Assert.IsTrue(catalog.RegisterPlacedItem(book1, textbook1Key, isPerishable: false));
      Assert.IsTrue(catalog.RegisterPlacedItem(book2, textbook2Key, isPerishable: false));

      Assert.AreEqual(2, catalog.DistinctGroupCount);
      Assert.AreEqual(2L, catalog.TotalItemCount);
      IReadOnlyList<StorageBucketSnapshot<FakeItem>> snapshots = catalog.GetSnapshots();
      Assert.HasCount(2, snapshots);
    }
  }
}
