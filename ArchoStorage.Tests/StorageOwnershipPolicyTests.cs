using System.Xml.Linq;
using ArchoStorage.Domain;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ArchoStorage.Tests
{
  [TestClass]
  public sealed class StorageOwnershipPolicyTests
  {
    [TestMethod]
    public void IsStorableItemCandidate_AcceptsOnlyValidNonArchoItems()
    {
      Assert.IsTrue(StorageOwnershipPolicy.IsStorableItemCandidate(
        isNullOrDestroyed: false,
        isSameAsOwner: false,
        isItemCategory: true,
        isArchoStorageOrMinifiedArchoStorage: false));
    }

    [TestMethod]
    public void IsStorableItemCandidate_RejectsBuildingItselfAndNonItems()
    {
      // Building_ArchoStorage itself (category == Building, same as owner)
      Assert.IsFalse(StorageOwnershipPolicy.IsStorableItemCandidate(
        isNullOrDestroyed: false,
        isSameAsOwner: true,
        isItemCategory: false,
        isArchoStorageOrMinifiedArchoStorage: true));

      // Blueprint_Install, Frame, Pawn, or another Building on footprint cells
      Assert.IsFalse(StorageOwnershipPolicy.IsStorableItemCandidate(
        isNullOrDestroyed: false,
        isSameAsOwner: false,
        isItemCategory: false,
        isArchoStorageOrMinifiedArchoStorage: false));

      // MinifiedThing wrapping an ArchoStorage core (category == Item, inner == Building_ArchoStorage)
      Assert.IsFalse(StorageOwnershipPolicy.IsStorableItemCandidate(
        isNullOrDestroyed: false,
        isSameAsOwner: false,
        isItemCategory: true,
        isArchoStorageOrMinifiedArchoStorage: true));

      // Null or destroyed entity
      Assert.IsFalse(StorageOwnershipPolicy.IsStorableItemCandidate(
        isNullOrDestroyed: true,
        isSameAsOwner: false,
        isItemCategory: true,
        isArchoStorageOrMinifiedArchoStorage: false));
    }

    [TestMethod]
    public void ShouldSuppressInteractableThingOwner_SuppressesOnlyArchoStorageBuilding()
    {
      Assert.IsTrue(StorageOwnershipPolicy.ShouldSuppressInteractableThingOwner(isArchoStorageBuilding: true));
      Assert.IsFalse(StorageOwnershipPolicy.ShouldSuppressInteractableThingOwner(isArchoStorageBuilding: false));
    }

    [TestMethod]
    public void BuildingDefXml_IsMinifiableForUninstallAndReinstall()
    {
      string xmlPath = FindModFile(
        "1.7", "Defs", "ThingDefs_Buildings", "Buildings_ArchoStorage.xml");
      XDocument doc = XDocument.Load(xmlPath);
      XElement def = doc.Root!
        .Elements("ThingDef")
        .Single(e => (string?)e.Element("defName") == "ArchoStorage_Core");

      Assert.AreEqual("MinifiedThing", (string?)def.Element("minifiedDef"));
      string[] categories = def.Element("thingCategories")?
        .Elements("li")
        .Select(e => e.Value.Trim())
        .ToArray() ?? Array.Empty<string>();
      CollectionAssert.Contains(categories, "BuildingsMisc");
      Assert.AreEqual("Blueprint_Storage", (string?)def.Element("building")?.Element("blueprintClass"));
    }

    [TestMethod]
    public void RegistryAndPatches_GuardNonItemsAndSuppressInteractableOwner()
    {
      string registrySource = File.ReadAllText(
        FindModFile("ArchoStorage", "Core", "MapComponent_ArchoStorageRegistry.cs"));
      Assert.IsTrue(registrySource.Contains("ThingCategory.Item", StringComparison.Ordinal));
      Assert.IsTrue(registrySource.Contains("IsStorableCandidate", StringComparison.Ordinal));

      string patchesSource = File.ReadAllText(
        FindModFile("ArchoStorage", "Patches", "StorageHaulAndSearchPatches.cs"));
      Assert.IsTrue(patchesSource.Contains("TryGetInnerInteractableThingOwner", StringComparison.Ordinal));
      Assert.IsTrue(patchesSource.Contains("ShouldSuppressInteractableThingOwner", StringComparison.Ordinal));
      Assert.IsTrue(patchesSource.Contains("GetReservableStackCountForJob", StringComparison.Ordinal));
      Assert.IsFalse(patchesSource.Contains("Catalog.GetAvailableCount(", StringComparison.Ordinal));
    }

    private static string FindModFile(params string[] pathSegments)
    {
      string relativePath = Path.Combine(pathSegments);
      var dir = new DirectoryInfo(AppContext.BaseDirectory);
      while (dir != null)
      {
        string candidate = Path.Combine(dir.FullName, relativePath);
        if (File.Exists(candidate))
        {
          return candidate;
        }

        dir = dir.Parent;
      }

      throw new FileNotFoundException($"Could not locate '{relativePath}' above '{AppContext.BaseDirectory}'.");
    }
  }
}
