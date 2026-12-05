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
  }
}
