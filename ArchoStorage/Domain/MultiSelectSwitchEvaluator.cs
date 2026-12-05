namespace ArchoStorage.Domain
{
  /// <summary>
  /// Evaluates combined switch state and synchronized bulk toggle targets when
  /// multiple ArchoStorage buildings are selected simultaneously.
  /// </summary>
  public static class MultiSelectSwitchEvaluator
  {
    /// <summary>
    /// Evaluates the displayed toggle state across selected buildings.
    /// Mixed states are treated as OFF (<c>false</c>); returns <c>true</c> only
    /// when every selected building has the switch ON.
    /// </summary>
    /// <param name="states">Individual boolean states of selected buildings.</param>
    /// <returns>True only if non-empty and all elements are true; otherwise false.</returns>
    public static bool EvaluateCombinedState(IEnumerable<bool> states)
    {
      if (states is null)
      {
        throw new ArgumentNullException(nameof(states));
      }

      bool any = false;
      foreach (bool state in states)
      {
        any = true;
        if (!state)
        {
          return false;
        }
      }

      return any;
    }

    /// <summary>
    /// Allocation-free overload evaluating the combined switch state directly from
    /// <paramref name="items"/> using <paramref name="selector"/>.
    /// </summary>
    public static bool EvaluateCombinedState<T>(IReadOnlyList<T> items, Func<T, bool> selector)
    {
      if (items is null)
      {
        throw new ArgumentNullException(nameof(items));
      }

      if (selector is null)
      {
        throw new ArgumentNullException(nameof(selector));
      }

      if (items.Count == 0)
      {
        return false;
      }

      for (int i = 0; i < items.Count; i++)
      {
        if (!selector(items[i]))
        {
          return false;
        }
      }

      return true;
    }

    /// <summary>
    /// Computes the uniform target boolean state to apply to all selected
    /// buildings when the switch button is clicked.
    /// </summary>
    /// <param name="states">Current individual states of selected buildings.</param>
    /// <returns>False if all are currently ON; otherwise true.</returns>
    public static bool ComputeNextToggleTarget(IEnumerable<bool> states)
    {
      return !EvaluateCombinedState(states);
    }

    /// <summary>
    /// Allocation-free overload computing the uniform target boolean state directly
    /// from <paramref name="items"/> using <paramref name="selector"/>.
    /// </summary>
    public static bool ComputeNextToggleTarget<T>(IReadOnlyList<T> items, Func<T, bool> selector)
    {
      return !EvaluateCombinedState(items, selector);
    }
  }
}
