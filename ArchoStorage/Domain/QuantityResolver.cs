using System;

namespace ArchoStorage.Domain
{
  /// <summary>
  /// Resolves retrieval quantity input according to ArchoStorage UI rules:
  /// empty or 0 resolves to 1 full stack (clamped by available stock), and
  /// explicit quantities are clamped to [1, min(stackLimit, availableCount)].
  /// </summary>
  public static class QuantityResolver
  {
    /// <summary>
    /// Computes the exact item quantity to extract for a retrieval action.
    /// </summary>
    /// <param name="rawInput">Raw text from the Quantity input field.</param>
    /// <param name="stackLimit">Vanilla stack limit of the selected item.</param>
    /// <param name="availableCount">Available unreserved quantity in storage.</param>
    /// <returns>Resolved quantity in [0, min(stackLimit, availableCount)].</returns>
    public static long ResolveRetrieveQuantity(
      string? rawInput,
      int stackLimit,
      long availableCount)
    {
      if (availableCount <= 0)
      {
        return 0;
      }

      int normalizedLimit = Math.Max(1, stackLimit);
      long oneStackMax = Math.Min(normalizedLimit, availableCount);

      if (normalizedLimit == 1)
      {
        return 1;
      }

      if (string.IsNullOrWhiteSpace(rawInput))
      {
        return oneStackMax;
      }

      if (!long.TryParse(rawInput.Trim(), out long parsed) || parsed <= 0)
      {
        return oneStackMax;
      }

      return Math.Min(parsed, oneStackMax);
    }

    /// <summary>
    /// Filters raw text input so only non-negative integer digits remain.
    /// </summary>
    public static string SanitizeNumericInput(string? rawInput)
    {
      if (string.IsNullOrEmpty(rawInput))
      {
        return string.Empty;
      }

      Span<char> buffer = stackalloc char[rawInput.Length];
      int idx = 0;
      foreach (char c in rawInput)
      {
        if (c >= '0' && c <= '9')
        {
          buffer[idx++] = c;
        }
      }

      return idx == 0 ? string.Empty : new string(buffer[..idx]);
    }
  }
}
