using System;
using System.Collections.Generic;

namespace ArchoStorage.Domain
{
  /// <summary>
  /// Coordinates thread-safe, reference-counted temporary overrides of an item definition's
  /// stack limit while an oversized item stored in <c>Building_ArchoStorage</c> executes
  /// lifecycle hooks (such as <c>PostMapInit</c> or <c>SpawnSetup</c>), restoring the exact
  /// original limit when the outermost scope exits so unstored items are unaffected.
  /// </summary>
  /// <typeparam name="TDef">Item definition reference type.</typeparam>
  public sealed class DynamicStackLimitCoordinator<TDef> where TDef : class
  {
    private sealed class OverrideState
    {
      public OverrideState(int originalStackLimit)
      {
        OriginalStackLimit = originalStackLimit;
        Depth = 1;
      }

      public int OriginalStackLimit { get; }
      public int Depth { get; set; }
    }

    /// <summary>
    /// Value-type token representing an active or inactive stack-limit override scope.
    /// </summary>
    public readonly struct Lease
    {
      internal Lease(TDef? def)
      {
        Def = def;
      }

      internal TDef? Def { get; }

      /// <summary>True if this lease holds an active reference count in the coordinator.</summary>
      public bool IsActive => Def is not null;
    }

    private readonly object _syncRoot = new();
    private readonly Dictionary<TDef, OverrideState> _activeStates =
      new(ReferenceEqualityComparer.Instance);
    private volatile int _activeOverrideCount;

    /// <summary>
    /// Fast lock-free check indicating whether any stack-limit override is currently active.
    /// </summary>
    public bool HasAnyActiveOverride => _activeOverrideCount > 0;

    /// <summary>
    /// Enters a temporary override scope ensuring <paramref name="def"/> reports a stack limit
    /// of at least <paramref name="requiredStackLimit"/> while active.
    /// Returns an inactive <see cref="Lease"/> with zero mutation when no override is needed.
    /// </summary>
    /// <param name="def">Definition whose stack limit may need temporary elevation.</param>
    /// <param name="requiredStackLimit">Stack count of the stored item being processed.</param>
    /// <param name="getLimit">Delegate reading the current stack limit from <paramref name="def"/>.</param>
    /// <param name="setLimit">Delegate writing the temporary stack limit to <paramref name="def"/>.</param>
    /// <returns>A lease that must be passed to <see cref="Exit"/> upon completion.</returns>
    public Lease Enter(
      TDef? def,
      int requiredStackLimit,
      Func<TDef, int> getLimit,
      Action<TDef, int> setLimit)
    {
      if (getLimit is null)
      {
        throw new ArgumentNullException(nameof(getLimit));
      }

      if (setLimit is null)
      {
        throw new ArgumentNullException(nameof(setLimit));
      }

      if (def is null || requiredStackLimit <= 0)
      {
        return default;
      }

      lock (_syncRoot)
      {
        int currentLimit = getLimit(def);

        if (_activeStates.TryGetValue(def, out OverrideState? state))
        {
          // Always increment depth while an outer override is active so an earlier scope exiting
          // cannot restore the original limit prematurely while this inner/concurrent scope runs.
          if (requiredStackLimit > currentLimit)
          {
            setLimit(def, requiredStackLimit);
          }

          state.Depth++;
          return new Lease(def);
        }

        if (requiredStackLimit <= currentLimit)
        {
          return default;
        }

        state = new OverrideState(currentLimit);
        setLimit(def, requiredStackLimit);
        _activeStates.Add(def, state);
        _activeOverrideCount = _activeStates.Count;
        return new Lease(def);
      }
    }

    /// <summary>
    /// Releases an override <paramref name="lease"/> and restores the original stack limit when
    /// the last active scope for that definition exits. Idempotent on inactive or already-exited leases.
    /// </summary>
    /// <param name="lease">Lease returned by <see cref="Enter"/>.</param>
    /// <param name="setLimit">Delegate writing the restored stack limit to the definition.</param>
    public void Exit(ref Lease lease, Action<TDef, int> setLimit)
    {
      if (setLimit is null)
      {
        throw new ArgumentNullException(nameof(setLimit));
      }

      TDef? def = lease.Def;
      lease = default;
      if (def is null)
      {
        return;
      }

      lock (_syncRoot)
      {
        if (!_activeStates.TryGetValue(def, out OverrideState? state))
        {
          return;
        }

        state.Depth--;
        if (state.Depth <= 0)
        {
          _activeStates.Remove(def);
          _activeOverrideCount = _activeStates.Count;
          setLimit(def, state.OriginalStackLimit);
        }
      }
    }

    /// <summary>
    /// Returns true if an override scope is currently active for <paramref name="def"/>.
    /// </summary>
    public bool IsOverrideActive(TDef? def)
    {
      if (def is null)
      {
        return false;
      }

      lock (_syncRoot)
      {
        return _activeStates.ContainsKey(def);
      }
    }
  }
}
