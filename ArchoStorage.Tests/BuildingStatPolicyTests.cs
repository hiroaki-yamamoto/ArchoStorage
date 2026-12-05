using System.Xml.Linq;
using ArchoStorage.Core;
using ArchoStorage.Domain;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ArchoStorage.Tests
{
  [TestClass]
  public sealed class BuildingStatPolicyTests
  {
    [TestMethod]
    public void ShouldShowStat_HidesMaxHitPointsForHitPointlessArchoStorage()
    {
      Assert.IsFalse(BuildingStatPolicy.ShouldShowStat(
        isMaxHitPointsStat: true,
        useHitPoints: false,
        isArchoStorageBuilding: true));

      Assert.IsTrue(BuildingStatPolicy.ShouldShowStat(
        isMaxHitPointsStat: false,
        useHitPoints: false,
        isArchoStorageBuilding: true));

      Assert.IsTrue(BuildingStatPolicy.ShouldShowStat(
        isMaxHitPointsStat: true,
        useHitPoints: true,
        isArchoStorageBuilding: true));

      Assert.IsTrue(BuildingStatPolicy.ShouldShowStat(
        isMaxHitPointsStat: true,
        useHitPoints: false,
        isArchoStorageBuilding: false));
    }

    [TestMethod]
    public void BuildingDefXml_ReferencesExistingThingClassAndHasNoHitPoints()
    {
      string xmlPath = FindModFile(
        "1.7", "Defs", "ThingDefs_Buildings", "Buildings_ArchoStorage.xml");
      XDocument doc = XDocument.Load(xmlPath);
      XElement def = doc.Root!
        .Elements("ThingDef")
        .Single(e => (string?)e.Element("defName") == "ArchoStorage_Core");

      string? declaredThingClass = (string?)def.Element("thingClass");
      Assert.AreEqual($"ArchoStorage.Core.{nameof(Building_ArchoStorage)}", declaredThingClass);

      string csPath = FindModFile(
        "ArchoStorage", "Core", "Building_ArchoStorage.cs");
      string csSource = File.ReadAllText(csPath);
      Assert.IsTrue(csSource.Contains("namespace ArchoStorage.Core", StringComparison.Ordinal));
      Assert.IsTrue(csSource.Contains($"class {nameof(Building_ArchoStorage)}", StringComparison.Ordinal));
      Assert.AreEqual("false", ((string?)def.Element("useHitPoints"))?.ToLowerInvariant());
      Assert.AreEqual("false", ((string?)def.Element("drawDamagedOverlay"))?.ToLowerInvariant());
      Assert.AreEqual("Normal", (string?)def.Element("tickerType"));

      XElement? statBases = def.Element("statBases");
      Assert.IsNotNull(statBases);
      Assert.IsNull(statBases.Element("MaxHitPoints"));

      XElement? graphicData = def.Element("graphicData");
      Assert.IsNotNull(graphicData);
      Assert.IsNull(graphicData.Element("damageData"));

      XElement? building = def.Element("building");
      Assert.IsNotNull(building);
      Assert.AreEqual("false", ((string?)building.Element("repairable"))?.ToLowerInvariant());
    }

    [TestMethod]
    public void BuildingDefXml_AllowsReinstallableBuildingsAndPreventsSelfNesting()
    {
      string xmlPath = FindModFile(
        "1.7", "Defs", "ThingDefs_Buildings", "Buildings_ArchoStorage.xml");
      XDocument doc = XDocument.Load(xmlPath);
      XElement def = doc.Root!
        .Elements("ThingDef")
        .Single(e => (string?)e.Element("defName") == "ArchoStorage_Core");

      XElement? building = def.Element("building");
      Assert.IsNotNull(building);

      XElement? fixedFilter = building.Element("fixedStorageSettings")?.Element("filter");
      Assert.IsNotNull(fixedFilter);

      string[] fixedDisallowedCategories = fixedFilter
        .Element("disallowedCategories")?
        .Elements("li")
        .Select(e => e.Value.Trim())
        .ToArray() ?? Array.Empty<string>();
      CollectionAssert.DoesNotContain(fixedDisallowedCategories, "Buildings");
      CollectionAssert.Contains(fixedDisallowedCategories, "Plants");

      string[] fixedDisallowedDefs = fixedFilter
        .Element("disallowedThingDefs")?
        .Elements("li")
        .Select(e => e.Value.Trim())
        .ToArray() ?? Array.Empty<string>();
      CollectionAssert.Contains(fixedDisallowedDefs, "ArchoStorage_Core");

      XElement? defaultFilter = building.Element("defaultStorageSettings")?.Element("filter");
      Assert.IsNotNull(defaultFilter);

      string[] defaultCategories = defaultFilter
        .Element("categories")?
        .Elements("li")
        .Select(e => e.Value.Trim())
        .ToArray() ?? Array.Empty<string>();
      CollectionAssert.Contains(defaultCategories, "Buildings");
    }

    private static string FindModFile(params string[] pathSegments)
    {
      if (pathSegments == null || pathSegments.Length == 0)
      {
        throw new ArgumentException(
          "At least one path segment must be provided.",
          nameof(pathSegments));
      }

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
