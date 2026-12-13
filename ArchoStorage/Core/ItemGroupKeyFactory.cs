using System.Runtime.CompilerServices;
using ArchoStorage.Domain;
using RimWorld;
using UnityEngine;
using Verse;

namespace ArchoStorage.Core
{
  /// <summary>
  /// Builds canonical <see cref="ItemGroupKey"/> instances from RimWorld <see cref="Thing"/>s
  /// and classifies whether an item requires perishable rot/melt tracking.
  /// </summary>
  public static class ItemGroupKeyFactory
  {
    private const int InlineDoerEntryBufferSize = 4;

    [InlineArray(InlineDoerEntryBufferSize)]
    private struct NamedFloatBuffer4
    {
      private (string Key, float Value) _element0;
    }

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "values")]
    private static extern ref Dictionary<ResearchProjectDef, float>? GetResearchDoerValues(
      ReadingOutcomeDoerGainResearch doer);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "hasQuest")]
    private static extern ref bool GetQuestDoerHasQuest(
      BookOutcomeDoer_GiveQuest doer);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "questDef")]
    private static extern ref QuestScriptDef? GetQuestDoerQuestDef(
      BookOutcomeDoer_GiveQuest doer);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "quest")]
    private static extern ref Quest? GetQuestDoerQuest(
      BookOutcomeDoer_GiveQuest doer);

    /// <summary>
    /// Creates an <see cref="ItemGroupKey"/> capturing all gameplay-relevant attributes
    /// of <paramref name="thing"/>.
    /// </summary>
    /// <param name="thing">RimWorld thing to classify.</param>
    /// <returns>Canonical group key.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="thing"/> is null.</exception>
    public static ItemGroupKey Create(Thing thing)
    {
      if (thing == null)
      {
        throw new ArgumentNullException(nameof(thing));
      }

      Thing inner = thing.GetInnerIfMinified() ?? thing;
      bool isWrapped = !ReferenceEquals(inner, thing);

      int? quality = inner.TryGetQuality(out QualityCategory qc)
        ? (int)qc
        : (isWrapped && thing.TryGetQuality(out qc) ? (int)qc : null);

      int hitPoints = inner.def.useHitPoints
        ? inner.HitPoints
        : (isWrapped && thing.def.useHitPoints ? thing.HitPoints : 0);

      Apparel? apparel = inner as Apparel ?? (isWrapped ? thing as Apparel : null);
      bool wornByCorpse = apparel?.WornByCorpse ?? false;

      bool biocoded = false;
      string? biocodedPawnId = null;
      CompBiocodable? bio = TryGetCompOnInnerOrOuter<CompBiocodable>(thing, inner, isWrapped);
      if (bio != null && bio.Biocoded)
      {
        biocoded = true;
        biocodedPawnId = bio.CodedPawn?.ThingID ?? bio.CodedPawnLabel;
      }

      ThingStyleDef? styleDef = inner.StyleDef ?? (isWrapped ? thing.StyleDef : null);
      string? styleDefName = styleDef?.defName;

      int? colorArgb = null;
      CompColorable? colorable = TryGetCompOnInnerOrOuter<CompColorable>(thing, inner, isWrapped);
      if (colorable != null && colorable.Active)
      {
        colorArgb = PackColorArgb(colorable.Color);
      }
      else if (inner is Building paintedBuilding && paintedBuilding.PaintColorDef != null)
      {
        colorArgb = PackColorArgb(paintedBuilding.PaintColorDef.color);
      }

      int rotStage = 0;
      int rotBucket = 0;
      CompRottable? rottable = TryGetCompOnInnerOrOuter<CompRottable>(thing, inner, isWrapped);
      if (rottable != null)
      {
        rotStage = (int)rottable.Stage;
        rotBucket = Mathf.Clamp((int)(rottable.RotProgressPct * 20f), 0, 20);
      }

      string? ingredientsSig = BuildIngredientsSignature(
        TryGetCompOnInnerOrOuter<CompIngredients>(thing, inner, isWrapped));
      string? innerDefName = isWrapped ? inner.def?.defName : null;
      ThingDef? stuff = inner.Stuff ?? (isWrapped ? thing.Stuff : null);

      Book? book = inner as Book ?? (isWrapped ? thing as Book : null);
      CompReadable? readable = book?.BookComp ?? TryGetCompOnInnerOrOuter<CompReadable>(thing, inner, isWrapped);
      string? bookAttributesSig = BuildBookAttributesSignature(book, readable);

      return new ItemGroupKey(
        defName: thing.def.defName,
        stuffDefName: stuff?.defName,
        quality: quality,
        hitPoints: hitPoints,
        wornByCorpse: wornByCorpse,
        biocoded: biocoded,
        biocodedPawnId: biocodedPawnId,
        styleDefName: styleDefName,
        colorArgb: colorArgb,
        rotStage: rotStage,
        rotBucket: rotBucket,
        ingredientsSignature: ingredientsSig,
        innerThingDefName: innerDefName,
        bookAttributesSignature: bookAttributesSig);
    }

    /// <summary>
    /// Returns true if <paramref name="thing"/> can rot or take temperature damage.
    /// Non-perishable items return false and incur zero per-tick simulation overhead.
    /// </summary>
    public static bool IsPerishable(Thing thing)
    {
      if (thing == null)
      {
        return false;
      }

      Thing inner = thing.GetInnerIfMinified() ?? thing;
      bool isWrapped = !ReferenceEquals(inner, thing);
      return TryGetCompOnInnerOrOuter<CompRottable>(thing, inner, isWrapped) != null
        || TryGetCompOnInnerOrOuter<CompTemperatureDamaged>(thing, inner, isWrapped) != null;
    }

    /// <summary>
    /// Resolves a component of type <typeparamref name="T"/> from <paramref name="item"/>'s
    /// inner thing when minified, falling back to the outer wrapper if absent.
    /// </summary>
    internal static T? TryGetCompOnItemOrInner<T>(Thing item) where T : ThingComp
    {
      Thing inner = item.GetInnerIfMinified() ?? item;
      return TryGetCompOnInnerOrOuter<T>(item, inner, !ReferenceEquals(inner, item));
    }

    /// <summary>
    /// Resolves a component of type <typeparamref name="T"/> from <paramref name="inner"/> first,
    /// falling back to <paramref name="outer"/> only when <paramref name="isWrapped"/> is true.
    /// </summary>
    internal static T? TryGetCompOnInnerOrOuter<T>(Thing outer, Thing inner, bool isWrapped) where T : ThingComp
    {
      T? comp = inner.TryGetComp<T>();
      return comp != null || !isWrapped ? comp : outer.TryGetComp<T>();
    }

    private static int PackColorArgb(Color32 c)
    {
      return (c.a << 24) | (c.r << 16) | (c.g << 8) | c.b;
    }

    private static string? BuildIngredientsSignature(CompIngredients? comp)
    {
      List<ThingDef>? ingredients = comp?.ingredients;
      if (ingredients == null || ingredients.Count == 0)
      {
        return null;
      }

      if (ingredients.Count == 1)
      {
        return ingredients[0]?.defName;
      }

      if (ingredients.Count == 2)
      {
        string? first = ingredients[0]?.defName;
        string? second = ingredients[1]?.defName;
        if (first == null)
        {
          return second;
        }

        if (second == null)
        {
          return first;
        }

        return string.CompareOrdinal(first, second) <= 0
          ? string.Concat(first, ",", second)
          : string.Concat(second, ",", first);
      }

      var names = new List<string>(ingredients.Count);
      for (int i = 0; i < ingredients.Count; i++)
      {
        ThingDef? def = ingredients[i];
        if (def != null)
        {
          names.Add(def.defName);
        }
      }

      if (names.Count == 0)
      {
        return null;
      }

      if (names.Count == 1)
      {
        return names[0];
      }

      names.Sort(StringComparer.Ordinal);
      return string.Join(",", names);
    }

    private static string? BuildBookAttributesSignature(Book? book, CompReadable? readable)
    {
      if (book == null && readable == null)
      {
        return null;
      }

      string? title = book != null ? (book.LabelNoParenthesis ?? book.Title) : null;
      string? flavor = book?.FlavorUI;
      float? mentalBreakChance = book?.MentalBreakChancePerHour;
      float? joyFactor = book?.JoyFactor;
      int? mentalBreakIntensity = readable?.Props != null ? (int)readable.Props.mentalBreakIntensity : null;

      List<string>? doerSignatures = null;
      IEnumerable<ReadingOutcomeDoer>? doers = readable?.Doers;
      if (doers != null)
      {
        foreach (ReadingOutcomeDoer doer in doers)
        {
          if (doer == null)
          {
            continue;
          }

          doerSignatures ??= new List<string>();
          doerSignatures.Add(BuildDoerSignature(doer));
        }
      }

      return BookAttributeSignatureBuilder.Build(
        title,
        flavor,
        mentalBreakChance,
        joyFactor,
        mentalBreakIntensity,
        doerSignatures);
    }

    private static string BuildDoerSignature(ReadingOutcomeDoer doer)
    {
      string typeName = doer.GetType().FullName ?? doer.GetType().Name;

      if (doer is BookOutcomeDoerGainSkillExp skillDoer)
      {
        return FormatDefFloatDictionary(typeName, skillDoer.Values);
      }

      if (doer is ReadingOutcomeDoerGainResearch researchDoer)
      {
        try
        {
          Dictionary<ResearchProjectDef, float>? researchValues = GetResearchDoerValues(researchDoer);
          return FormatDefFloatDictionary(typeName, researchValues);
        }
        catch (MissingFieldException)
        {
          return FormatFallbackDoer(typeName, researchDoer);
        }
      }

      if (doer is BookOutcomeDoer_GiveQuest questDoer)
      {
        try
        {
          bool hasQuest = GetQuestDoerHasQuest(questDoer);
          QuestScriptDef? questDef = GetQuestDoerQuestDef(questDoer);
          bool questGiven = GetQuestDoerQuest(questDoer) != null;
          return string.Concat(
            typeName,
            ":",
            hasQuest ? "1" : "0",
            ":",
            questDef?.defName ?? string.Empty,
            ":",
            questGiven ? "1" : "0");
        }
        catch (MissingFieldException)
        {
          return FormatFallbackDoer(typeName, questDoer);
        }
      }

      if (doer is BookOutcomeDoer bookDoer)
      {
        return FormatFallbackDoer(typeName, bookDoer);
      }

      return typeName;
    }

    private static string FormatDefFloatDictionary<TDef>(
      string typeName,
      Dictionary<TDef, float>? entries) where TDef : Def
    {
      if (entries == null || entries.Count == 0)
      {
        return BookAttributeSignatureBuilder.FormatNamedFloatEntries(typeName, ReadOnlySpan<(string, float)>.Empty);
      }

      if (entries.Count <= InlineDoerEntryBufferSize)
      {
        NamedFloatBuffer4 buffer = default;
        Span<(string Key, float Value)> span = buffer;
        int count = 0;
        foreach (KeyValuePair<TDef, float> kvp in entries)
        {
          if (kvp.Key != null)
          {
            span[count++] = (kvp.Key.defName, kvp.Value);
          }
        }

        return BookAttributeSignatureBuilder.FormatNamedFloatEntries(typeName, span[..count]);
      }

      var list = new List<(string Key, float Value)>(entries.Count);
      foreach (KeyValuePair<TDef, float> kvp in entries)
      {
        if (kvp.Key != null)
        {
          list.Add((kvp.Key.defName, kvp.Value));
        }
      }

      return BookAttributeSignatureBuilder.FormatNamedFloatEntries(typeName, list);
    }

    private static string FormatDefFloatDictionary<TDef>(
      string typeName,
      IEnumerable<KeyValuePair<TDef, float>>? entries) where TDef : Def
    {
      if (entries is Dictionary<TDef, float> dict)
      {
        return FormatDefFloatDictionary(typeName, dict);
      }

      if (entries == null)
      {
        return BookAttributeSignatureBuilder.FormatNamedFloatEntries(typeName, ReadOnlySpan<(string, float)>.Empty);
      }

      int capacity = entries is IReadOnlyCollection<KeyValuePair<TDef, float>> col ? col.Count : 2;
      var list = new List<(string Key, float Value)>(capacity);
      foreach (KeyValuePair<TDef, float> kvp in entries)
      {
        if (kvp.Key != null)
        {
          list.Add((kvp.Key.defName, kvp.Value));
        }
      }

      return BookAttributeSignatureBuilder.FormatNamedFloatEntries(typeName, list);
    }

    private static string FormatFallbackDoer(string typeName, BookOutcomeDoer bookDoer)
    {
      string? benefits = null;
      try
      {
        benefits = bookDoer.GetBenefitsString();
      }
      catch
      {
        // Guard against third-party modded BookOutcomeDoer implementations that assume a live reader.
      }

      return string.IsNullOrEmpty(benefits)
        ? typeName
        : string.Concat(typeName, ":", benefits);
    }
  }
}
