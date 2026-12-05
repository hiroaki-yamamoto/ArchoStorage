using System;
using ArchoStorage.Domain;
using Verse;

namespace ArchoStorage.Core
{
  /// <summary>
  /// Bridges RimWorld <see cref="Thing"/> instances to <see cref="StorageCatalog{TItem}"/>.
  /// </summary>
  public sealed class RimWorldItemAdapter : IItemAdapter<Thing>
  {
    /// <summary>Shared stateless singleton instance.</summary>
    public static readonly RimWorldItemAdapter Instance = new();

    private RimWorldItemAdapter()
    {
    }

    /// <inheritdoc />
    public int GetStackCount(Thing item) => item?.stackCount ?? 0;

    /// <inheritdoc />
    public int GetStackLimit(Thing item) => item?.def?.stackLimit ?? 1;

    /// <inheritdoc />
    public double GetUnitMarketValue(Thing item) => item?.MarketValue ?? 0d;

    /// <inheritdoc />
    public bool TryMergeUnlimited(Thing target, Thing incoming)
    {
      if (target == null || incoming == null || target == incoming)
      {
        return false;
      }

      // Bypass vanilla stackLimit internally so e.g. 50,000 stackable items
      // collapse into a single in-memory Thing entity.
      return target.TryAbsorbStack(incoming, respectStackLimit: false);
    }

    /// <inheritdoc />
    public Thing SplitOff(Thing source, int count)
    {
      if (source == null)
      {
        throw new ArgumentNullException(nameof(source));
      }

      return source.SplitOff(count);
    }
  }
}
