using System;

namespace ArchoStorage.Domain
{
  /// <summary>
  /// Coordinates thread-local suppression of vanilla stored-item selection gizmos while
  /// enumerating base storage gizmos for <c>Building_ArchoStorage</c>.
  /// </summary>
  public static class StoredThingGizmoPolicy
  {
    [ThreadStatic]
    private static int _suppressDepth;

    /// <summary>
    /// True when the current thread is inside an active gizmo-suppression scope.
    /// </summary>
    public static bool IsSuppressing => _suppressDepth > 0;

    /// <summary>
    /// Enters a thread-local suppression scope. Pair with <see cref="ExitSuppress"/>
    /// or dispose the returned <see cref="SuppressionScope"/>.
    /// </summary>
    public static SuppressionScope BeginSuppressScope()
    {
      _suppressDepth++;
      return new SuppressionScope(active: true);
    }

    /// <summary>
    /// Exits one nesting level of thread-local suppression.
    /// </summary>
    public static void ExitSuppress()
    {
      if (_suppressDepth > 0)
      {
        _suppressDepth--;
      }
    }

    /// <summary>
    /// Returns true when <c>SlotGroup.HeldThings</c> should short-circuit to an empty
    /// sequence to avoid generating per-item selection gizmos and O(N) traversal.
    /// </summary>
    public static bool ShouldSuppressSlotGroupHeldThings(bool isArchoStorageParent)
    {
      return _suppressDepth > 0 && isArchoStorageParent;
    }

    /// <summary>
    /// Returns true when an already-produced gizmo represents a stored-item selection
    /// command that must be hidden from the ArchoStorage command palette.
    /// </summary>
    public static bool ShouldFilterGizmo(bool isSelectStorageCommand)
    {
      return isSelectStorageCommand;
    }

    /// <summary>
    /// Zero-allocation RAII scope for <see cref="BeginSuppressScope"/>.
    /// </summary>
    public readonly struct SuppressionScope : IDisposable
    {
      private readonly bool _active;

      internal SuppressionScope(bool active)
      {
        _active = active;
      }

      /// <inheritdoc />
      public void Dispose()
      {
        if (_active)
        {
          ExitSuppress();
        }
      }
    }
  }
}
