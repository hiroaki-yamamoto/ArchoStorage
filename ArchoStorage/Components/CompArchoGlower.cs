using RimWorld;
using Verse;

namespace ArchoStorage
{
  /// <summary>
  /// Properties definition for <see cref="CompArchoGlower"/>.
  /// </summary>
  public sealed class CompProperties_ArchoGlower : CompProperties_Glower
  {
    /// <summary>
    /// Initializes a new <see cref="CompProperties_ArchoGlower"/> targeting <see cref="CompArchoGlower"/>.
    /// </summary>
    public CompProperties_ArchoGlower()
    {
      compClass = typeof(CompArchoGlower);
    }
  }

  /// <summary>
  /// Glower component that emits subtle cyan cryo-stasis light only while
  /// its parent <see cref="ArchoStorage.Core.Building_ArchoStorage"/> is actively refrigerating.
  /// </summary>
  public sealed class CompArchoGlower : CompGlower
  {
    /// <inheritdoc />
    protected override bool ShouldBeLitNow
    {
      get
      {
        if (parent is Core.Building_ArchoStorage storage)
        {
          return storage.Spawned && storage.IsRefrigerating;
        }

        return false;
      }
    }
  }
}
