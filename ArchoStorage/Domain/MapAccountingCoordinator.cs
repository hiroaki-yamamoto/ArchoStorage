namespace ArchoStorage.Domain
{
  /// <summary>
  /// Classifies item-level storage mutations for colony wealth recount filtering.
  /// </summary>
  public enum ItemWealthEventKind
  {
    /// <summary>
    /// Item entered, exited, split, or merged within storage without being destroyed.
    /// When <c>WealthCountEnabled</c> is true, colony wealth does not change by moving
    /// map items into/out of storage, so an immediate recount is omitted.
    /// </summary>
    TransferOrMutate = 0,

    /// <summary>
    /// Item inside storage spoiled or was destroyed/removed due to decay.
    /// Affects colony wealth only when <c>WealthCountEnabled</c> is true.
    /// </summary>
    PerishedOrDestroyed = 1
  }

  /// <summary>
  /// Describes which map-level accounting caches should be flushed on the current tick.
  /// </summary>
  /// <param name="FlushWealth">True if <c>WealthWatcher.ForceRecount</c> should run.</param>
  /// <param name="FlushResourceCounts">True if <c>ResourceCounter.UpdateResourceCounts</c> should run.</param>
  public readonly record struct AccountingFlushRequest(bool FlushWealth, bool FlushResourceCounts);

  /// <summary>
  /// Thread-safe, lock-free-fast-path debouncer for map-level colony wealth and
  /// resource-counter updates, preventing redundant full-map scans during burst hauling.
  /// </summary>
  public sealed class MapAccountingCoordinator
  {
    /// <summary>Default minimum tick interval between batched map accounting flushes.</summary>
    public const int DefaultCooldownTicks = 120;

    private const int WealthFlag = 1;
    private const int ResourceCountFlag = 2;

    private readonly object _syncRoot = new();
    private readonly int _cooldownTicks;

    private int _dirtyFlags;
    private bool _wealthDirty;
    private bool _resourceCountDirty;
    private bool _hasFlushedWealth;
    private bool _hasFlushedResourceCount;
    private int _lastWealthFlushTick;
    private int _lastResourceCountFlushTick;

    /// <summary>
    /// Initializes a new <see cref="MapAccountingCoordinator"/> with the specified cooldown.
    /// </summary>
    /// <param name="cooldownTicks">Minimum ticks between successive batched flushes.</param>
    public MapAccountingCoordinator(int cooldownTicks = DefaultCooldownTicks)
    {
      if (cooldownTicks < 0)
      {
        throw new ArgumentOutOfRangeException(
          nameof(cooldownTicks),
          cooldownTicks,
          "Cooldown ticks must be non-negative.");
      }

      _cooldownTicks = cooldownTicks;
    }

    /// <summary>
    /// Lock-free check indicating whether any deferred wealth or resource update is pending.
    /// </summary>
    public bool HasPendingUpdates => Volatile.Read(ref _dirtyFlags) != 0;

    /// <summary>
    /// Determines whether an item-level storage event should schedule a colony wealth recount.
    /// </summary>
    /// <param name="eventKind">Nature of the item mutation.</param>
    /// <param name="wealthCountEnabled">Whether the storage core currently counts toward wealth.</param>
    /// <returns>True if colony wealth may have changed and requires recounting.</returns>
    public static bool ShouldRequestWealthRecount(
      ItemWealthEventKind eventKind,
      bool wealthCountEnabled)
    {
      return eventKind switch
      {
        ItemWealthEventKind.TransferOrMutate => !wealthCountEnabled,
        ItemWealthEventKind.PerishedOrDestroyed => wealthCountEnabled,
        _ => false
      };
    }

    /// <summary>
    /// Computes the adjusted colony item wealth from RimWorld's vanilla calculated total
    /// (<paramref name="baseItemWealth"/>) by subtracting the stored market value of spawned
    /// storage cores whose Count Wealth switch is disabled and adding the stored market value
    /// of minified storage cores whose Count Wealth switch is enabled, clamped to
    /// <c>[0, float.MaxValue]</c>.
    /// </summary>
    /// <param name="baseItemWealth">Item wealth computed by RimWorld's <c>WealthWatcher</c>.</param>
    /// <param name="spawnedExcludedWealth">Sum of stored market values in spawned cores with Count Wealth disabled.</param>
    /// <param name="minifiedIncludedWealth">Sum of stored market values in minified cores with Count Wealth enabled.</param>
    /// <returns>Adjusted item wealth clamped to valid non-negative <see cref="float"/> bounds.</returns>
    public static float AdjustItemWealth(
      float baseItemWealth,
      double spawnedExcludedWealth,
      double minifiedIncludedWealth)
    {
      double baseWealth = double.IsNaN(baseItemWealth) || double.IsInfinity(baseItemWealth)
        ? 0d
        : baseItemWealth;
      double excluded = spawnedExcludedWealth > 0d && !double.IsInfinity(spawnedExcludedWealth)
        ? spawnedExcludedWealth
        : 0d;
      double included = minifiedIncludedWealth > 0d && !double.IsInfinity(minifiedIncludedWealth)
        ? minifiedIncludedWealth
        : 0d;

      double adjusted = baseWealth - excluded + included;
      if (adjusted <= 0d)
      {
        return 0f;
      }

      return adjusted >= float.MaxValue ? float.MaxValue : (float)adjusted;
    }

    /// <summary>
    /// Marks wealth and/or resource counts as needing a deferred batched update.
    /// </summary>
    public void RequestDeferred(bool wealth, bool resourceCounts)
    {
      if (!wealth && !resourceCounts)
      {
        return;
      }

      lock (_syncRoot)
      {
        if (wealth)
        {
          _wealthDirty = true;
        }

        if (resourceCounts)
        {
          _resourceCountDirty = true;
        }

        UpdateDirtyFlagsUnlocked();
      }
    }

    /// <summary>
    /// Evaluates pending dirty flags against <paramref name="currentTick"/> and consumes
    /// any updates whose cooldown interval has elapsed.
    /// </summary>
    public AccountingFlushRequest ConsumeReadyFlushes(int currentTick)
    {
      if (Volatile.Read(ref _dirtyFlags) == 0)
      {
        return default;
      }

      lock (_syncRoot)
      {
        bool flushWealth = _wealthDirty && IsCooldownElapsed(
          currentTick,
          _hasFlushedWealth,
          _lastWealthFlushTick);

        bool flushResourceCounts = _resourceCountDirty && IsCooldownElapsed(
          currentTick,
          _hasFlushedResourceCount,
          _lastResourceCountFlushTick);

        if (!flushWealth && !flushResourceCounts)
        {
          return default;
        }

        if (flushWealth)
        {
          _wealthDirty = false;
          _hasFlushedWealth = true;
          _lastWealthFlushTick = currentTick;
        }

        if (flushResourceCounts)
        {
          _resourceCountDirty = false;
          _hasFlushedResourceCount = true;
          _lastResourceCountFlushTick = currentTick;
        }

        UpdateDirtyFlagsUnlocked();
        return new AccountingFlushRequest(flushWealth, flushResourceCounts);
      }
    }

    /// <summary>
    /// Clears pending dirty flags and advances cooldown timestamps after an immediate
    /// (e.g., switch toggle or building spawn/despawn) flush has executed.
    /// </summary>
    public void RecordImmediateFlush(int currentTick, bool wealth, bool resourceCounts)
    {
      if (!wealth && !resourceCounts)
      {
        return;
      }

      lock (_syncRoot)
      {
        if (wealth)
        {
          _wealthDirty = false;
          _hasFlushedWealth = true;
          _lastWealthFlushTick = currentTick;
        }

        if (resourceCounts)
        {
          _resourceCountDirty = false;
          _hasFlushedResourceCount = true;
          _lastResourceCountFlushTick = currentTick;
        }

        UpdateDirtyFlagsUnlocked();
      }
    }

    private bool IsCooldownElapsed(int currentTick, bool hasFlushedBefore, int lastFlushTick)
    {
      if (!hasFlushedBefore || currentTick < lastFlushTick)
      {
        return true;
      }

      return (long)currentTick - lastFlushTick >= _cooldownTicks;
    }

    private void UpdateDirtyFlagsUnlocked()
    {
      int flags = (_wealthDirty ? WealthFlag : 0) | (_resourceCountDirty ? ResourceCountFlag : 0);
      Volatile.Write(ref _dirtyFlags, flags);
    }
  }
}
