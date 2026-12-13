using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;

namespace ArchoStorage.Domain
{
  /// <summary>
  /// Builds canonical, collision-free attribute signatures for readable items and books
  /// so <see cref="ItemGroupKey"/> separates items differing in title, flavor description,
  /// target skills/research, mental break probability/intensity, joy factor, or quest state
  /// while incurring zero overhead for non-book items.
  /// </summary>
  public static class BookAttributeSignatureBuilder
  {
    private const int CanonicalNaNBits = 0x7FC00000;

    /// <summary>
    /// Converts a <see cref="float"/> to a canonical 32-bit IEEE representation,
    /// normalizing negative zero to positive zero and all <c>NaN</c> payloads to a single value.
    /// </summary>
    /// <param name="value">Floating-point value to normalize.</param>
    /// <returns>Canonical 32-bit integer bit representation.</returns>
    public static int ToCanonicalSingleBits(float value)
    {
      if (float.IsNaN(value))
      {
        return CanonicalNaNBits;
      }

      return value == 0f ? 0 : BitConverter.SingleToInt32Bits(value);
    }

    /// <summary>
    /// Formats a collection of named floating-point entries (such as skill or research
    /// experience rates) into a canonical, order-independent signature segment.
    /// </summary>
    /// <param name="header">Doer type header identifying the entry kind.</param>
    /// <param name="entries">Named float entries to format.</param>
    /// <returns>Canonical signature string for the entries.</returns>
    /// <exception cref="ArgumentNullException">Thrown if <paramref name="header"/> is null.</exception>
    public static string FormatNamedFloatEntries(
      string header,
      IReadOnlyList<(string Key, float Value)>? entries)
    {
      if (header == null)
      {
        throw new ArgumentNullException(nameof(header));
      }

      if (entries == null || entries.Count == 0)
      {
        return string.Concat(header, ":0");
      }

      if (entries.Count == 1)
      {
        (string key, float value) = entries[0];
        return FormatSinglePair(header, key, ToCanonicalSingleBits(value));
      }

      if (entries.Count == 2)
      {
        return FormatTwoPairs(header, entries[0], entries[1]);
      }

      var sorted = new List<(string Key, int Bits)>(entries.Count);
      for (int i = 0; i < entries.Count; i++)
      {
        sorted.Add((entries[i].Key ?? string.Empty, ToCanonicalSingleBits(entries[i].Value)));
      }

      sorted.Sort(CompareNamedBits);
      return FormatSortedPairs(header, sorted);
    }

    /// <summary>
    /// Allocation-friendly span overload of <see cref="FormatNamedFloatEntries(string, IReadOnlyList{ValueTuple{string, float}}?)"/>.
    /// </summary>
    /// <param name="header">Doer type header identifying the entry kind.</param>
    /// <param name="entries">Named float entries to format.</param>
    /// <returns>Canonical signature string for the entries.</returns>
    /// <exception cref="ArgumentNullException">Thrown if <paramref name="header"/> is null.</exception>
    [OverloadResolutionPriority(-1)]
    public static string FormatNamedFloatEntries(
      string header,
      ReadOnlySpan<(string Key, float Value)> entries)
    {
      if (header == null)
      {
        throw new ArgumentNullException(nameof(header));
      }

      if (entries.IsEmpty)
      {
        return string.Concat(header, ":0");
      }

      if (entries.Length == 1)
      {
        (string key, float value) = entries[0];
        return FormatSinglePair(header, key, ToCanonicalSingleBits(value));
      }

      if (entries.Length == 2)
      {
        return FormatTwoPairs(header, entries[0], entries[1]);
      }

      var sorted = new List<(string Key, int Bits)>(entries.Length);
      for (int i = 0; i < entries.Length; i++)
      {
        sorted.Add((entries[i].Key ?? string.Empty, ToCanonicalSingleBits(entries[i].Value)));
      }

      sorted.Sort(CompareNamedBits);
      return FormatSortedPairs(header, sorted);
    }

    /// <summary>
    /// Builds a canonical length-prefixed signature capturing all gameplay-relevant
    /// book or readable attributes. Returns <c>null</c> only when all arguments are null/empty.
    /// </summary>
    /// <param name="title">Book title, or null if not applicable.</param>
    /// <param name="flavorText">Book flavor description, or null if not applicable.</param>
    /// <param name="mentalBreakChancePerHour">Per-hour mental break probability, or null.</param>
    /// <param name="joyFactor">Reading joy factor, or null.</param>
    /// <param name="mentalBreakIntensity">Mental break intensity integer, or null.</param>
    /// <param name="doerSignatures">Ordered per-doer attribute signatures, or null.</param>
    /// <returns>Canonical signature string, or <c>null</c> when no readable attributes exist.</returns>
    public static string? Build(
      string? title,
      string? flavorText,
      float? mentalBreakChancePerHour,
      float? joyFactor,
      int? mentalBreakIntensity,
      IReadOnlyList<string>? doerSignatures)
    {
      bool hasDoers = doerSignatures != null && doerSignatures.Count > 0;
      if (title == null
        && flavorText == null
        && !mentalBreakChancePerHour.HasValue
        && !joyFactor.HasValue
        && !mentalBreakIntensity.HasValue
        && !hasDoers)
      {
        return null;
      }

      var sb = new StringBuilder(128);
      AppendLengthPrefixed(sb, title);
      AppendLengthPrefixed(sb, flavorText);
      AppendNullableInt(sb, mentalBreakChancePerHour.HasValue
        ? ToCanonicalSingleBits(mentalBreakChancePerHour.Value)
        : null);
      AppendNullableInt(sb, joyFactor.HasValue
        ? ToCanonicalSingleBits(joyFactor.Value)
        : null);
      AppendNullableInt(sb, mentalBreakIntensity);

      int doerCount = doerSignatures?.Count ?? 0;
      sb.Append(CultureInfo.InvariantCulture, $"{doerCount};");
      if (doerSignatures != null)
      {
        for (int i = 0; i < doerSignatures.Count; i++)
        {
          AppendLengthPrefixed(sb, doerSignatures[i]);
        }
      }

      return sb.ToString();
    }

    private static string FormatSinglePair(string header, string? key, int bits)
    {
      string safeKey = key ?? string.Empty;
      var sb = new StringBuilder(header.Length + safeKey.Length + 20);
      sb.Append(header).Append(":1");
      AppendNamedBits(sb, safeKey, bits);
      return sb.ToString();
    }

    private static string FormatTwoPairs(
      string header,
      (string Key, float Value) a,
      (string Key, float Value) b)
    {
      var first = (Key: a.Key ?? string.Empty, Bits: ToCanonicalSingleBits(a.Value));
      var second = (Key: b.Key ?? string.Empty, Bits: ToCanonicalSingleBits(b.Value));
      if (CompareNamedBits(first, second) > 0)
      {
        (first, second) = (second, first);
      }

      var sb = new StringBuilder(header.Length + first.Key.Length + second.Key.Length + 36);
      sb.Append(header).Append(":2");
      AppendNamedBits(sb, first.Key, first.Bits);
      AppendNamedBits(sb, second.Key, second.Bits);
      return sb.ToString();
    }

    private static string FormatSortedPairs(string header, List<(string Key, int Bits)> sorted)
    {
      var sb = new StringBuilder(header.Length + 16 + (sorted.Count * 24));
      sb.Append(CultureInfo.InvariantCulture, $"{header}:{sorted.Count}");
      for (int i = 0; i < sorted.Count; i++)
      {
        AppendNamedBits(sb, sorted[i].Key, sorted[i].Bits);
      }

      return sb.ToString();
    }

    private static void AppendNamedBits(StringBuilder sb, string key, int bits)
    {
      sb.Append(CultureInfo.InvariantCulture, $"|{key.Length}:{key}={bits:X8}");
    }

    private static void AppendLengthPrefixed(StringBuilder sb, string? value)
    {
      if (value == null)
      {
        sb.Append("-1;");
        return;
      }

      sb.Append(CultureInfo.InvariantCulture, $"{value.Length}:{value};");
    }

    private static void AppendNullableInt(StringBuilder sb, int? value)
    {
      if (!value.HasValue)
      {
        sb.Append("n;");
        return;
      }

      sb.Append(CultureInfo.InvariantCulture, $"{value.Value:X8};");
    }

    private static int CompareNamedBits((string Key, int Bits) left, (string Key, int Bits) right)
    {
      int keyCmp = string.CompareOrdinal(left.Key, right.Key);
      return keyCmp != 0 ? keyCmp : left.Bits.CompareTo(right.Bits);
    }
  }
}
