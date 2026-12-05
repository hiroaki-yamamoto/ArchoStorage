using System;
using System.Collections.Generic;
using ArchoStorage.Domain;
using Verse;

namespace ArchoStorage.Core
{
  /// <summary>
  /// Identifies which boolean switch a <see cref="Command_ArchoToggle"/> controls.
  /// </summary>
  public enum ArchoSwitchKind
  {
    /// <summary>Toggles whether stored market value counts toward colony wealth.</summary>
    WealthCount,

    /// <summary>Toggles per-item cryo-stasis refrigeration (1 W per stored item).</summary>
    Refrigeration,

    /// <summary>Toggles whether retrieved items spawn forbidden.</summary>
    ForbidOnRetrieve
  }

  /// <summary>
  /// Custom toggle command supporting multi-selection semantics where mixed
  /// states across selected <see cref="Building_ArchoStorage"/> cores display
  /// as OFF and clicking applies a synchronized target state to all selected cores.
  /// </summary>
  public sealed class Command_ArchoToggle : Command_Toggle
  {
    private readonly ArchoSwitchKind _kind;
    private readonly Building_ArchoStorage _owner;
    private readonly Func<Building_ArchoStorage, bool> _getter;
    private readonly Action<Building_ArchoStorage, bool> _setter;

    /// <summary>
    /// Initializes a new <see cref="Command_ArchoToggle"/>.
    /// </summary>
    public Command_ArchoToggle(
      ArchoSwitchKind kind,
      Building_ArchoStorage owner,
      Func<Building_ArchoStorage, bool> getter,
      Action<Building_ArchoStorage, bool> setter)
    {
      _kind = kind;
      _owner = owner ?? throw new ArgumentNullException(nameof(owner));
      _getter = getter ?? throw new ArgumentNullException(nameof(getter));
      _setter = setter ?? throw new ArgumentNullException(nameof(setter));

      activateIfAmbiguous = false;
      isActive = EvaluateActiveState;
      toggleAction = ApplyBulkToggle;
    }

    /// <summary>Switch kind used for grouping gizmos across multi-selected cores.</summary>
    public ArchoSwitchKind Kind => _kind;

    /// <inheritdoc />
    public override bool GroupsWith(Gizmo other)
    {
      return other is Command_ArchoToggle otherToggle && otherToggle._kind == _kind;
    }

    /// <inheritdoc />
    public override bool InheritInteractionsFrom(Gizmo other)
    {
      // Bulk toggle is applied once across all selected buildings by ApplyBulkToggle.
      return false;
    }

    private bool EvaluateActiveState()
    {
      List<Building_ArchoStorage> targets = CollectSelectedBuildings();
      var states = new List<bool>(targets.Count);
      for (int i = 0; i < targets.Count; i++)
      {
        states.Add(_getter(targets[i]));
      }

      return MultiSelectSwitchEvaluator.EvaluateCombinedState(states);
    }

    private void ApplyBulkToggle()
    {
      List<Building_ArchoStorage> targets = CollectSelectedBuildings();
      var states = new List<bool>(targets.Count);
      for (int i = 0; i < targets.Count; i++)
      {
        states.Add(_getter(targets[i]));
      }

      bool nextState = MultiSelectSwitchEvaluator.ComputeNextToggleTarget(states);
      for (int i = 0; i < targets.Count; i++)
      {
        _setter(targets[i], nextState);
      }
    }

    private List<Building_ArchoStorage> CollectSelectedBuildings()
    {
      var result = new List<Building_ArchoStorage>();
      List<object>? selected = Find.Selector?.SelectedObjects;
      if (selected != null)
      {
        for (int i = 0; i < selected.Count; i++)
        {
          if (selected[i] is Building_ArchoStorage storage && !storage.Destroyed)
          {
            result.Add(storage);
          }
        }
      }

      if (result.Count == 0 && !_owner.Destroyed)
      {
        result.Add(_owner);
      }

      return result;
    }
  }
}
