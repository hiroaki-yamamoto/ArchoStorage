namespace ArchoStorage.Domain
{
  /// <summary>
  /// Classifies the minimum UI synchronization work required for the storage search window.
  /// </summary>
  public enum SearchRefreshKind
  {
    /// <summary>No monitored catalog changed; skip all snapshot and UI rebuild work.</summary>
    None = 0,

    /// <summary>
    /// Only item counts, market values, or virtual reservations changed; update existing
    /// entry snapshots in place without re-sorting, re-filtering, or rebuilding strings.
    /// </summary>
    CountsOnly = 1,

    /// <summary>
    /// Bucket keys, representatives, or building validity changed; perform a structural
    /// rebuild while reusing cached entry metadata where representatives are unchanged.
    /// </summary>
    FullRebuild = 2
  }

  /// <summary>
  /// Observed version tuple for a single monitored <c>StorageCatalog</c> source.
  /// </summary>
  /// <param name="IsValid">True if the owning storage building is currently spawned and non-destroyed.</param>
  /// <param name="Version">Observed <c>StorageCatalog.Version</c> (or -1 when invalid).</param>
  /// <param name="StructureVersion">Observed <c>StorageCatalog.StructureVersion</c> (or -1 when invalid).</param>
  public readonly record struct CatalogSourceState(
    bool IsValid,
    long Version,
    long StructureVersion)
  {
    /// <summary>Canonical state representing a missing, despawned, or destroyed storage source.</summary>
    public static CatalogSourceState Invalid => new(false, -1L, -1L);
  }

  /// <summary>
  /// Thread-safe refresh gate and change classifier for the search dialog.
  /// Combines game-tick advancement with real-time throttling so 3x/4x speed play
  /// never triggers excessive UI rebuilds, and separates count-only updates from
  /// structural rebuilds.
  /// </summary>
  public sealed class SearchRefreshCoordinator
  {
    /// <summary>Default minimum game ticks between periodic refresh checks.</summary>
    public const int DefaultMinTickInterval = 30;

    /// <summary>Default minimum real-time seconds between periodic refresh checks.</summary>
    public const float DefaultMinRealtimeSeconds = 0.5f;

    private readonly object _syncRoot = new();
    private readonly CatalogSourceState[] _lastStates;
    private readonly int _minTickInterval;
    private readonly float _minRealtimeSeconds;

    private bool _hasRecordedState;
    private int _lastCheckTick;
    private float _lastCheckRealtime;

    /// <summary>
    /// Initializes a new <see cref="SearchRefreshCoordinator"/> tracking <paramref name="sourceCount"/> sources.
    /// </summary>
    public SearchRefreshCoordinator(
      int sourceCount,
      int minTickInterval = DefaultMinTickInterval,
      float minRealtimeSeconds = DefaultMinRealtimeSeconds)
    {
      if (sourceCount < 0)
      {
        throw new ArgumentOutOfRangeException(nameof(sourceCount), sourceCount, "Source count must be non-negative.");
      }

      if (minTickInterval < 0)
      {
        throw new ArgumentOutOfRangeException(nameof(minTickInterval), minTickInterval, "Min tick interval must be non-negative.");
      }

      if (float.IsNaN(minRealtimeSeconds) || minRealtimeSeconds < 0f)
      {
        throw new ArgumentOutOfRangeException(nameof(minRealtimeSeconds), minRealtimeSeconds, "Min realtime seconds must be non-negative.");
      }

      _lastStates = new CatalogSourceState[sourceCount];
      _minTickInterval = minTickInterval;
      _minRealtimeSeconds = minRealtimeSeconds;
    }

    /// <summary>
    /// Returns true if enough game ticks (unpaused) and real-time seconds have elapsed
    /// since the previous check to poll catalog versions.
    /// </summary>
    public bool IsCheckDue(int currentTick, float currentRealtimeSeconds)
    {
      lock (_syncRoot)
      {
        if (!_hasRecordedState)
        {
          return true;
        }

        if (currentTick < _lastCheckTick || currentRealtimeSeconds < _lastCheckRealtime)
        {
          return true;
        }

        return ((long)currentTick - _lastCheckTick) >= _minTickInterval
          && (currentRealtimeSeconds - _lastCheckRealtime) >= _minRealtimeSeconds;
      }
    }

    /// <summary>
    /// Compares <paramref name="currentStates"/> against the last applied states,
    /// advances check timestamps, and classifies the minimal refresh action needed.
    /// </summary>
    public SearchRefreshKind EvaluateChanges(
      int currentTick,
      float currentRealtimeSeconds,
      ReadOnlySpan<CatalogSourceState> currentStates)
    {
      if (currentStates.Length != _lastStates.Length)
      {
        throw new ArgumentException(
          $"Expected {_lastStates.Length} source states, got {currentStates.Length}.",
          nameof(currentStates));
      }

      lock (_syncRoot)
      {
        _lastCheckTick = currentTick;
        _lastCheckRealtime = currentRealtimeSeconds;

        if (!_hasRecordedState)
        {
          return SearchRefreshKind.FullRebuild;
        }

        bool anyVersionChanged = false;
        for (int i = 0; i < _lastStates.Length; i++)
        {
          CatalogSourceState prev = _lastStates[i];
          CatalogSourceState curr = currentStates[i];

          if (prev.IsValid != curr.IsValid || prev.StructureVersion != curr.StructureVersion)
          {
            return SearchRefreshKind.FullRebuild;
          }

          if (prev.Version != curr.Version)
          {
            anyVersionChanged = true;
          }
        }

        return anyVersionChanged ? SearchRefreshKind.CountsOnly : SearchRefreshKind.None;
      }
    }

    /// <summary>
    /// Records the exact source states observed when building or updating the UI,
    /// resetting both tick and real-time cooldowns.
    /// </summary>
    public void RecordAppliedStates(
      int currentTick,
      float currentRealtimeSeconds,
      ReadOnlySpan<CatalogSourceState> appliedStates)
    {
      if (appliedStates.Length != _lastStates.Length)
      {
        throw new ArgumentException(
          $"Expected {_lastStates.Length} source states, got {appliedStates.Length}.",
          nameof(appliedStates));
      }

      lock (_syncRoot)
      {
        appliedStates.CopyTo(_lastStates);
        _lastCheckTick = currentTick;
        _lastCheckRealtime = currentRealtimeSeconds;
        _hasRecordedState = true;
      }
    }
  }
}
