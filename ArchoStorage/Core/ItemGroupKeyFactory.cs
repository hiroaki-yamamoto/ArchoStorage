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
    /// <summary>
    /// Creates an <see cref="ItemGroupKey"/> capturing all gameplay-relevant attributes
    /// of <paramref name="thing"/>.
    /// </summary>
    /// <param name="thing">RimWorld thing to classify.</param>
    /// <returns>Canonical group key.</returns>
    public static ItemGroupKey Create(Thing thing)
    {
      if (thing == null)
      {
        throw new ArgumentNullException(nameof(thing));
      }

      Thing inner = thing.GetInnerIfMinified();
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
      CompBiocodable? bio = TryGetComp<CompBiocodable>(thing, inner, isWrapped);
      if (bio != null && bio.Biocoded)
      {
        biocoded = true;
        biocodedPawnId = bio.CodedPawn?.ThingID ?? bio.CodedPawnLabel;
      }

      ThingStyleDef? styleDef = inner.StyleDef ?? (isWrapped ? thing.StyleDef : null);
      string? styleDefName = styleDef?.defName;

      int? colorArgb = null;
      CompColorable? colorable = TryGetComp<CompColorable>(thing, inner, isWrapped);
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
      CompRottable? rottable = TryGetComp<CompRottable>(thing, inner, isWrapped);
      if (rottable != null)
      {
        rotStage = (int)rottable.Stage;
        rotBucket = Mathf.Clamp((int)(rottable.RotProgressPct * 20f), 0, 20);
      }

      string? ingredientsSig = BuildIngredientsSignature(
        TryGetComp<CompIngredients>(thing, inner, isWrapped));
      string? innerDefName = isWrapped ? inner.def?.defName : null;
      ThingDef? stuff = inner.Stuff ?? (isWrapped ? thing.Stuff : null);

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
        innerThingDefName: innerDefName);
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

      Thing inner = thing.GetInnerIfMinified();
      bool isWrapped = !ReferenceEquals(inner, thing);
      return TryGetComp<CompRottable>(thing, inner, isWrapped) != null
        || TryGetComp<CompTemperatureDamaged>(thing, inner, isWrapped) != null;
    }

    private static T? TryGetComp<T>(Thing outer, Thing inner, bool isWrapped) where T : ThingComp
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
  }
}
