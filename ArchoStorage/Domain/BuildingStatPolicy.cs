namespace ArchoStorage.Domain
{
  /// <summary>
  /// Evaluates stat visibility rules for ArchoStorage building definitions.
  /// </summary>
  public static class BuildingStatPolicy
  {
    /// <summary>
    /// Determines whether a stat should remain visible for a thing or definition.
    /// </summary>
    /// <param name="isMaxHitPointsStat">True when evaluating the <c>MaxHitPoints</c> stat.</param>
    /// <param name="useHitPoints">Whether the target <c>ThingDef</c> uses hit points.</param>
    /// <param name="isArchoStorageBuilding">Whether the target <c>ThingDef</c> represents an ArchoStorage building.</param>
    /// <returns>
    /// <c>false</c> when <c>MaxHitPoints</c> should be hidden for an ArchoStorage building without HP;
    /// otherwise <c>true</c>.
    /// </returns>
    public static bool ShouldShowStat(
      bool isMaxHitPointsStat,
      bool useHitPoints,
      bool isArchoStorageBuilding)
    {
      if (isMaxHitPointsStat && !useHitPoints && isArchoStorageBuilding)
      {
        return false;
      }

      return true;
    }
  }
}
