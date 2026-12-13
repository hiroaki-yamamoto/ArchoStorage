using ArchoStorage.Domain;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ArchoStorage.Tests
{
  [TestClass]
  public sealed class BookAttributeSignatureBuilderTests
  {
    [TestMethod]
    public void Build_AllNullInputs_ReturnsNull()
    {
      Assert.IsNull(BookAttributeSignatureBuilder.Build(null, null, null, null, null, null));
      Assert.IsNull(BookAttributeSignatureBuilder.Build(null, null, null, null, null, Array.Empty<string>()));
    }

    [TestMethod]
    public void Build_IdenticalBookAttributes_ProduceIdenticalSignatures()
    {
      string skillDoer1 = BookAttributeSignatureBuilder.FormatNamedFloatEntries(
        "RimWorld.BookOutcomeDoerGainSkillExp",
        new[] { ("Shooting", 0.1f), ("Melee", 0.0625f) });
      string skillDoer2 = BookAttributeSignatureBuilder.FormatNamedFloatEntries(
        "RimWorld.BookOutcomeDoerGainSkillExp",
        new[] { ("Melee", 0.0625f), ("Shooting", 0.1f) });

      string? sig1 = BookAttributeSignatureBuilder.Build(
        title: "Combat Basics",
        flavorText: "An old military manual.",
        mentalBreakChancePerHour: 0.025f,
        joyFactor: 1.6f,
        mentalBreakIntensity: 1,
        doerSignatures: new[] { skillDoer1 });

      string? sig2 = BookAttributeSignatureBuilder.Build(
        title: "Combat Basics",
        flavorText: "An old military manual.",
        mentalBreakChancePerHour: 0.025f,
        joyFactor: 1.6f,
        mentalBreakIntensity: 1,
        doerSignatures: new[] { skillDoer2 });

      Assert.IsNotNull(sig1);
      Assert.AreEqual(sig1, sig2);
    }

    [TestMethod]
    public void Build_DifferingBookAttributes_ProduceDistinctSignatures()
    {
      string baseDoer = BookAttributeSignatureBuilder.FormatNamedFloatEntries(
        "RimWorld.BookOutcomeDoerGainSkillExp",
        new[] { ("Shooting", 0.1f) });

      string? baseline = BookAttributeSignatureBuilder.Build(
        "Tome of Shadows",
        "Dark writings.",
        mentalBreakChancePerHour: 0.02f,
        joyFactor: 1.0f,
        mentalBreakIntensity: 1,
        doerSignatures: new[] { baseDoer });

      // Different title
      Assert.AreNotEqual(baseline, BookAttributeSignatureBuilder.Build(
        "Tome of Light", "Dark writings.", 0.02f, 1.0f, 1, new[] { baseDoer }));

      // Different flavor
      Assert.AreNotEqual(baseline, BookAttributeSignatureBuilder.Build(
        "Tome of Shadows", "Bright writings.", 0.02f, 1.0f, 1, new[] { baseDoer }));

      // Different mental break probability
      Assert.AreNotEqual(baseline, BookAttributeSignatureBuilder.Build(
        "Tome of Shadows", "Dark writings.", 0.045f, 1.0f, 1, new[] { baseDoer }));

      // Different joy factor
      Assert.AreNotEqual(baseline, BookAttributeSignatureBuilder.Build(
        "Tome of Shadows", "Dark writings.", 0.02f, 1.8f, 1, new[] { baseDoer }));

      // Different mental break intensity
      Assert.AreNotEqual(baseline, BookAttributeSignatureBuilder.Build(
        "Tome of Shadows", "Dark writings.", 0.02f, 1.0f, 2, new[] { baseDoer }));

      // Different target skill
      string meleeDoer = BookAttributeSignatureBuilder.FormatNamedFloatEntries(
        "RimWorld.BookOutcomeDoerGainSkillExp",
        new[] { ("Melee", 0.1f) });
      Assert.AreNotEqual(baseline, BookAttributeSignatureBuilder.Build(
        "Tome of Shadows", "Dark writings.", 0.02f, 1.0f, 1, new[] { meleeDoer }));

      // Different XP rate
      string higherXpDoer = BookAttributeSignatureBuilder.FormatNamedFloatEntries(
        "RimWorld.BookOutcomeDoerGainSkillExp",
        new[] { ("Shooting", 0.125f) });
      Assert.AreNotEqual(baseline, BookAttributeSignatureBuilder.Build(
        "Tome of Shadows", "Dark writings.", 0.02f, 1.0f, 1, new[] { higherXpDoer }));
    }

    [TestMethod]
    public void FormatNamedFloatEntries_IsOrderIndependentForZeroOneTwoAndMany()
    {
      Assert.AreEqual("H:0", BookAttributeSignatureBuilder.FormatNamedFloatEntries("H", null));
      Assert.AreEqual("H:0", BookAttributeSignatureBuilder.FormatNamedFloatEntries("H", Array.Empty<(string, float)>()));

      string one = BookAttributeSignatureBuilder.FormatNamedFloatEntries("H", new[] { ("Alpha", 1.5f) });
      Assert.StartsWith("H:1|", one);

      string twoA = BookAttributeSignatureBuilder.FormatNamedFloatEntries("H", new[] { ("Beta", 2f), ("Alpha", 1f) });
      string twoB = BookAttributeSignatureBuilder.FormatNamedFloatEntries("H", new[] { ("Alpha", 1f), ("Beta", 2f) });
      Assert.AreEqual(twoA, twoB);

      string manyA = BookAttributeSignatureBuilder.FormatNamedFloatEntries("H", new[] { ("Gamma", 3f), ("Alpha", 1f), ("Beta", 2f) });
      string manyB = BookAttributeSignatureBuilder.FormatNamedFloatEntries("H", new[] { ("Beta", 2f), ("Gamma", 3f), ("Alpha", 1f) });
      Assert.AreEqual(manyA, manyB);
    }

    [TestMethod]
    public void FormatNamedFloatEntries_SpanOverloadMatchesListOverload()
    {
      (string Key, float Value)[] one = { ("Alpha", 1.5f) };
      (string Key, float Value)[] two = { ("Beta", 2f), ("Alpha", 1f) };
      (string Key, float Value)[] many = { ("Gamma", 3f), ("Alpha", 1f), ("Beta", 2f) };

      Assert.AreEqual(
        BookAttributeSignatureBuilder.FormatNamedFloatEntries("H", (IReadOnlyList<(string, float)>?)null),
        BookAttributeSignatureBuilder.FormatNamedFloatEntries("H", ReadOnlySpan<(string, float)>.Empty));
      Assert.AreEqual(
        BookAttributeSignatureBuilder.FormatNamedFloatEntries("H", one),
        BookAttributeSignatureBuilder.FormatNamedFloatEntries("H", one.AsSpan()));
      Assert.AreEqual(
        BookAttributeSignatureBuilder.FormatNamedFloatEntries("H", two),
        BookAttributeSignatureBuilder.FormatNamedFloatEntries("H", two.AsSpan()));
      Assert.AreEqual(
        BookAttributeSignatureBuilder.FormatNamedFloatEntries("H", many),
        BookAttributeSignatureBuilder.FormatNamedFloatEntries("H", many.AsSpan()));
    }

    [TestMethod]
    public void ToCanonicalSingleBits_NormalizesNegativeZeroAndNaN()
    {
      Assert.AreEqual(
        BookAttributeSignatureBuilder.ToCanonicalSingleBits(0.0f),
        BookAttributeSignatureBuilder.ToCanonicalSingleBits(-0.0f));

      Assert.AreEqual(
        BookAttributeSignatureBuilder.ToCanonicalSingleBits(float.NaN),
        BookAttributeSignatureBuilder.ToCanonicalSingleBits(-float.NaN));

      Assert.AreNotEqual(
        BookAttributeSignatureBuilder.ToCanonicalSingleBits(0.01f),
        BookAttributeSignatureBuilder.ToCanonicalSingleBits(0.02f));
    }

    [TestMethod]
    public void Build_LengthPrefixPreventsDelimiterInjectionCollisions()
    {
      string? a = BookAttributeSignatureBuilder.Build("A;1:B", "C", 0f, 1f, 0, null);
      string? b = BookAttributeSignatureBuilder.Build("A", "1:B;C", 0f, 1f, 0, null);

      Assert.AreNotEqual(a, b);
    }

    [TestMethod]
    public void Build_ConcurrentCallsProduceConsistentResults()
    {
      string? expected = BookAttributeSignatureBuilder.Build(
        "Parallel Tome",
        "Concurrent description",
        0.03f,
        1.4f,
        1,
        new[]
        {
          BookAttributeSignatureBuilder.FormatNamedFloatEntries(
            "Doer",
            new[] { ("SkillB", 0.2f), ("SkillA", 0.1f), ("SkillC", 0.3f) })
        });

      Parallel.For(0, 64, _ =>
      {
        string? actual = BookAttributeSignatureBuilder.Build(
          "Parallel Tome",
          "Concurrent description",
          0.03f,
          1.4f,
          1,
          new[]
          {
            BookAttributeSignatureBuilder.FormatNamedFloatEntries(
              "Doer",
              new[] { ("SkillC", 0.3f), ("SkillA", 0.1f), ("SkillB", 0.2f) })
          });
        Assert.AreEqual(expected, actual);
      });
    }

    [TestMethod]
    public void ItemGroupKeyFactory_UsesUnsafeAccessorInsteadOfReflection()
    {
      string source = File.ReadAllText(
        TestFileLocator.FindModFile("ArchoStorage", "Core", "ItemGroupKeyFactory.cs"));

      Assert.IsFalse(source.Contains("using System.Reflection;", StringComparison.Ordinal));
      Assert.IsFalse(source.Contains("FieldInfo", StringComparison.Ordinal));
      Assert.IsTrue(source.Contains("[UnsafeAccessor(", StringComparison.Ordinal));
    }
  }
}
