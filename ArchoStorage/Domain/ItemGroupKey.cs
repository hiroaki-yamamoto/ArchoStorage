namespace ArchoStorage.Domain
{
  /// <summary>
  /// Immutable value object uniquely identifying a group of identical items
  /// stored inside an ArchoStorage core. Items differing in any gameplay-
  /// relevant attribute produce distinct keys.
  /// </summary>
  public readonly struct ItemGroupKey : IEquatable<ItemGroupKey>
  {
    private readonly int _hashCode;
    /// <summary>
    /// Initializes a new <see cref="ItemGroupKey"/>.
    /// </summary>
    /// <param name="defName">Primary ThingDef defName.</param>
    /// <param name="stuffDefName">Stuff ThingDef defName, or null if not stuffed.</param>
    /// <param name="quality">Quality category integer, or null if not applicable.</param>
    /// <param name="hitPoints">Current hit points (0 when item does not use hit points).</param>
    /// <param name="wornByCorpse">Whether the apparel is tainted by a corpse.</param>
    /// <param name="biocoded">Whether the item is biocoded.</param>
    /// <param name="biocodedPawnId">Identifier or label of the biocoded pawn, if any.</param>
    /// <param name="styleDefName">Style defName, if styled.</param>
    /// <param name="colorArgb">Packed ARGB color value when CompColorable is active.</param>
    /// <param name="rotStage">Current rot stage integer (0 = fresh/non-perishable).</param>
    /// <param name="rotBucket">Quantized rot progress bucket for perishable items.</param>
    /// <param name="ingredientsSignature">Canonical sorted ingredient defNames, if applicable.</param>
    /// <param name="innerThingDefName">Inner ThingDef defName if minified or wrapped.</param>
    /// <param name="bookAttributesSignature">Canonical book/readable attributes signature, if applicable.</param>
    public ItemGroupKey(
      string defName,
      string? stuffDefName = null,
      int? quality = null,
      int hitPoints = 0,
      bool wornByCorpse = false,
      bool biocoded = false,
      string? biocodedPawnId = null,
      string? styleDefName = null,
      int? colorArgb = null,
      int rotStage = 0,
      int rotBucket = 0,
      string? ingredientsSignature = null,
      string? innerThingDefName = null,
      string? bookAttributesSignature = null)
    {
      DefName = defName ?? throw new ArgumentNullException(nameof(defName));
      StuffDefName = stuffDefName;
      Quality = quality;
      HitPoints = hitPoints;
      WornByCorpse = wornByCorpse;
      Biocoded = biocoded;
      BiocodedPawnId = biocodedPawnId;
      StyleDefName = styleDefName;
      ColorArgb = colorArgb;
      RotStage = rotStage;
      RotBucket = rotBucket;
      IngredientsSignature = ingredientsSignature;
      InnerThingDefName = innerThingDefName;
      BookAttributesSignature = bookAttributesSignature;
      _hashCode = ComputeHashCode(
        DefName,
        StuffDefName,
        Quality,
        HitPoints,
        WornByCorpse,
        Biocoded,
        BiocodedPawnId,
        StyleDefName,
        ColorArgb,
        RotStage,
        RotBucket,
        IngredientsSignature,
        InnerThingDefName,
        BookAttributesSignature);
    }

    /// <summary>Primary ThingDef defName.</summary>
    public string DefName { get; }

    /// <summary>Stuff ThingDef defName, or null if not stuffed.</summary>
    public string? StuffDefName { get; }

    /// <summary>Quality category integer, or null when no CompQuality exists.</summary>
    public int? Quality { get; }

    /// <summary>Hit points when def.useHitPoints is true; otherwise 0.</summary>
    public int HitPoints { get; }

    /// <summary>True when apparel is tainted (worn by a corpse).</summary>
    public bool WornByCorpse { get; }

    /// <summary>True when item is biocoded.</summary>
    public bool Biocoded { get; }

    /// <summary>Identifier or label of the pawn the item is biocoded to.</summary>
    public string? BiocodedPawnId { get; }

    /// <summary>ThingStyleDef defName if applied.</summary>
    public string? StyleDefName { get; }

    /// <summary>Packed ARGB color when CompColorable is active.</summary>
    public int? ColorArgb { get; }

    /// <summary>Current rot stage (0 = Fresh, 1 = Rotting, 2 = Dessicated).</summary>
    public int RotStage { get; }

    /// <summary>Quantized rot progress bucket for perishable items.</summary>
    public int RotBucket { get; }

    /// <summary>Sorted ingredient defName signature for meals with CompIngredients.</summary>
    public string? IngredientsSignature { get; }

    /// <summary>Inner ThingDef defName when the item wraps another (e.g., MinifiedThing).</summary>
    public string? InnerThingDefName { get; }

    /// <summary>Canonical readable/book attribute signature (title, skills, research, mental break, quest).</summary>
    public string? BookAttributesSignature { get; }

    /// <inheritdoc />
    public bool Equals(ItemGroupKey other)
    {
      return _hashCode == other._hashCode
        && HitPoints == other.HitPoints
        && Quality == other.Quality
        && WornByCorpse == other.WornByCorpse
        && Biocoded == other.Biocoded
        && ColorArgb == other.ColorArgb
        && RotStage == other.RotStage
        && RotBucket == other.RotBucket
        && string.Equals(DefName, other.DefName, StringComparison.Ordinal)
        && string.Equals(StuffDefName, other.StuffDefName, StringComparison.Ordinal)
        && string.Equals(BiocodedPawnId, other.BiocodedPawnId, StringComparison.Ordinal)
        && string.Equals(StyleDefName, other.StyleDefName, StringComparison.Ordinal)
        && string.Equals(IngredientsSignature, other.IngredientsSignature, StringComparison.Ordinal)
        && string.Equals(InnerThingDefName, other.InnerThingDefName, StringComparison.Ordinal)
        && string.Equals(BookAttributesSignature, other.BookAttributesSignature, StringComparison.Ordinal);
    }

    /// <inheritdoc />
    public override bool Equals(object? obj)
    {
      return obj is ItemGroupKey other && Equals(other);
    }

    /// <inheritdoc />
    public override int GetHashCode() => _hashCode;

    private static int ComputeHashCode(
      string defName,
      string? stuffDefName,
      int? quality,
      int hitPoints,
      bool wornByCorpse,
      bool biocoded,
      string? biocodedPawnId,
      string? styleDefName,
      int? colorArgb,
      int rotStage,
      int rotBucket,
      string? ingredientsSignature,
      string? innerThingDefName,
      string? bookAttributesSignature)
    {
      var hash = new HashCode();
      hash.Add(defName, StringComparer.Ordinal);
      hash.Add(stuffDefName, StringComparer.Ordinal);
      hash.Add(quality);
      hash.Add(hitPoints);
      hash.Add(wornByCorpse);
      hash.Add(biocoded);
      hash.Add(biocodedPawnId, StringComparer.Ordinal);
      hash.Add(styleDefName, StringComparer.Ordinal);
      hash.Add(colorArgb);
      hash.Add(rotStage);
      hash.Add(rotBucket);
      hash.Add(ingredientsSignature, StringComparer.Ordinal);
      hash.Add(innerThingDefName, StringComparer.Ordinal);
      hash.Add(bookAttributesSignature, StringComparer.Ordinal);
      return hash.ToHashCode();
    }

    /// <summary>Equality operator.</summary>
    public static bool operator ==(ItemGroupKey left, ItemGroupKey right) => left.Equals(right);

    /// <summary>Inequality operator.</summary>
    public static bool operator !=(ItemGroupKey left, ItemGroupKey right) => !left.Equals(right);
  }
}
