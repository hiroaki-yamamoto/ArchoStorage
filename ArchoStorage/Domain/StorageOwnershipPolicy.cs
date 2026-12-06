namespace ArchoStorage.Domain
{
  /// <summary>
  /// Evaluates whether a <c>Thing</c> represents a storable item owned by an
  /// ArchoStorage core (rather than the storage building itself, a blueprint, a pawn,
  /// or a minified ArchoStorage core) and whether internal container exposure should
  /// be suppressed for RimWorld's interactable-container heuristics.
  /// </summary>
  public static class StorageOwnershipPolicy
  {
    /// <summary>
    /// Returns <c>true</c> if an entity with the given attributes is eligible to be
    /// treated as a stored item inside an ArchoStorage core.
    /// </summary>
    /// <param name="isNullOrDestroyed">True if the candidate reference is null or destroyed.</param>
    /// <param name="isSameAsOwner">True if the candidate is the owning storage building itself.</param>
    /// <param name="isItemCategory">True if the candidate has <c>ThingCategory.Item</c>.</param>
    /// <param name="isArchoStorageOrMinifiedArchoStorage">
    /// True if the candidate is an <c>ArchoStorage</c> core or a <c>MinifiedThing</c> wrapping one.
    /// </param>
    public static bool IsStorableItemCandidate(
      bool isNullOrDestroyed,
      bool isSameAsOwner,
      bool isItemCategory,
      bool isArchoStorageOrMinifiedArchoStorage)
    {
      return !isNullOrDestroyed
        && !isSameAsOwner
        && isItemCategory
        && !isArchoStorageOrMinifiedArchoStorage;
    }

    /// <summary>
    /// Returns <c>true</c> when <c>ThingOwnerUtility.TryGetInnerInteractableThingOwner</c>
    /// must return <c>null</c> for an ArchoStorage core so RimWorld's container-hauling
    /// and reinstall pipelines treat it as a cell-based <c>Building_Storage</c> rather than
    /// an interactable container.
    /// </summary>
    /// <param name="isArchoStorageBuilding">True if the target <c>Thing</c> is an ArchoStorage building.</param>
    public static bool ShouldSuppressInteractableThingOwner(bool isArchoStorageBuilding)
    {
      return isArchoStorageBuilding;
    }
  }
}
