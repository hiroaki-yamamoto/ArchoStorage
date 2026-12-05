using System;
using System.Collections.Generic;
using System.Text;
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

      int? quality = thing.TryGetQuality(out QualityCategory qc) ? (int)qc : null;
      int hitPoints = thing.def.useHitPoints ? thing.HitPoints : 0;
      bool wornByCorpse = (thing as Apparel)?.WornByCorpse ?? false;

      bool biocoded = false;
      string? biocodedPawnId = null;
      CompBiocodable? bio = thing.TryGetComp<CompBiocodable>();
      if (bio != null && bio.Biocoded)
      {
        biocoded = true;
        biocodedPawnId = bio.CodedPawn?.ThingID ?? bio.CodedPawnLabel;
      }

      string? styleDefName = thing.StyleDef?.defName;

      int? colorArgb = null;
      CompColorable? colorable = thing.TryGetComp<CompColorable>();
      if (colorable != null && colorable.Active)
      {
        Color32 c = colorable.Color;
        colorArgb = (c.a << 24) | (c.r << 16) | (c.g << 8) | c.b;
      }

      int rotStage = 0;
      int rotBucket = 0;
      CompRottable? rottable = thing.TryGetComp<CompRottable>();
      if (rottable != null)
      {
        rotStage = (int)rottable.Stage;
        rotBucket = Mathf.Clamp((int)(rottable.RotProgressPct * 20f), 0, 20);
      }

      string? ingredientsSig = BuildIngredientsSignature(thing.TryGetComp<CompIngredients>());
      string? innerDefName = (thing as MinifiedThing)?.InnerThing?.def?.defName;

      return new ItemGroupKey(
        defName: thing.def.defName,
        stuffDefName: thing.Stuff?.defName,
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

      return thing.TryGetComp<CompRottable>() != null
        || thing.TryGetComp<CompTemperatureDamaged>() != null;
    }

    private static string? BuildIngredientsSignature(CompIngredients? comp)
    {
      if (comp == null || comp.ingredients == null || comp.ingredients.Count == 0)
      {
        return null;
      }

      var names = new List<string>(comp.ingredients.Count);
      for (int i = 0; i < comp.ingredients.Count; i++)
      {
        ThingDef? def = comp.ingredients[i];
        if (def != null)
        {
          names.Add(def.defName);
        }
      }

      if (names.Count == 0)
      {
        return null;
      }

      names.Sort(StringComparer.Ordinal);
      var sb = new StringBuilder();
      for (int i = 0; i < names.Count; i++)
      {
        if (i > 0)
        {
          sb.Append(',');
        }
        sb.Append(names[i]);
      }

      return sb.ToString();
    }
  }
}
