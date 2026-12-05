using RimWorld;
using Verse;

namespace ArchoStorage.Integration
{
  /// <summary>
  /// Soft-dependency contract for equipping weapons as sidearms when Simple Sidearms
  /// or Simple Sidearms - Reworked is active.
  /// </summary>
  public interface ISidearmBridge
  {
    /// <summary>
    /// True if Simple Sidearms or Simple Sidearms - Reworked is currently loaded.
    /// </summary>
    bool IsSidearmModActive { get; }

    /// <summary>
    /// Determines whether <paramref name="item"/> can be equipped as a sidearm in general
    /// (independent of a specific pawn).
    /// </summary>
    bool IsValidSidearmItem(Thing item);

    /// <summary>
    /// Determines whether <paramref name="pawn"/> is eligible to equip <paramref name="item"/>
    /// as a sidearm.
    /// </summary>
    bool CanPawnEquipSidearm(Pawn pawn, Thing item);

    /// <summary>
    /// Commands <paramref name="pawn"/> to equip an extracted <paramref name="weapon"/>
    /// as a sidearm via the active sidearm mod's API.
    /// </summary>
    /// <returns>True if the weapon was successfully added/equipped as a sidearm.</returns>
    bool TryEquipAsSidearm(Pawn pawn, ThingWithComps weapon);
  }
}
