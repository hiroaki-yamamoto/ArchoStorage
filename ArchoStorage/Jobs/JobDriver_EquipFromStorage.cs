using ArchoStorage.Core;
using ArchoStorage.Domain;
using ArchoStorage.Integration;
using RimWorld;
using Verse;
using Verse.AI;

namespace ArchoStorage
{
  /// <summary>
  /// Base job driver that walks a pawn to an <see cref="ArchoStorage.Core.Building_ArchoStorage"/>,
  /// extracts the reserved item on arrival (preventing floor clutter on job cancellation),
  /// and executes the subclass equip/wear action.
  /// </summary>
  public abstract class JobDriver_ArchoStorageEquipBase : JobDriver
  {
    /// <summary>Target index pointing to the owning <see cref="Building_ArchoStorage"/>.</summary>
    protected const TargetIndex StorageInd = TargetIndex.A;

    /// <summary>Target index pointing to the reserved representative <see cref="Thing"/> inside storage.</summary>
    protected const TargetIndex ItemInd = TargetIndex.B;

    /// <inheritdoc />
    public override bool TryMakePreToilReservations(bool errorOnFailed)
    {
      if (TargetThingA is not Building_ArchoStorage storage || TargetThingB == null)
      {
        return false;
      }

      ItemGroupKey key = storage.GetOrCreateItemKey(TargetThingB);
      string pawnId = pawn.ThingID ?? pawn.GetUniqueLoadID();
      return storage.Catalog.TryReserve(job.loadID, pawnId, key, 1);
    }

    /// <inheritdoc />
    protected override IEnumerable<Toil> MakeNewToils()
    {
      this.FailOnDestroyedOrNull(StorageInd);

      AddFinishAction(_ =>
      {
        if (TargetThingA is Building_ArchoStorage storage)
        {
          storage.Catalog.ReleaseReservation(job.loadID);
        }
      });

      yield return Toils_Goto.GotoThing(StorageInd, PathEndMode.Touch);

      Toil extractAndEquip = ToilMaker.MakeToil("ArchoStorageExtractAndEquip");
      extractAndEquip.initAction = () =>
      {
        if (TargetThingA is not Building_ArchoStorage storage || TargetThingB == null)
        {
          EndJobWith(JobCondition.Incompletable);
          return;
        }

        Thing? extracted = storage.ExtractForPawnJob(TargetThingB, 1, job.loadID);
        if (extracted == null)
        {
          EndJobWith(JobCondition.Incompletable);
          return;
        }

        ExecuteEquip(extracted);
      };
      extractAndEquip.defaultCompleteMode = ToilCompleteMode.Instant;
      yield return extractAndEquip;
    }

    /// <summary>
    /// Performs the equip/wear/sidearm assignment once <paramref name="extracted"/>
    /// has been removed from storage.
    /// </summary>
    protected abstract void ExecuteEquip(Thing extracted);

    /// <summary>
    /// Safely drops <paramref name="extracted"/> near the pawn if equipping failed
    /// and the pawn is still on a valid map.
    /// </summary>
    protected void DropFallback(Thing extracted)
    {
      if (pawn.Map != null && !extracted.Destroyed)
      {
        GenPlace.TryPlaceThing(extracted, pawn.Position, pawn.Map, ThingPlaceMode.Near);
      }
    }
  }

  /// <summary>
  /// Equips a weapon as primary or wears an apparel item extracted from ArchoStorage.
  /// </summary>
  public sealed class JobDriver_EquipFromStorage : JobDriver_ArchoStorageEquipBase
  {
    /// <inheritdoc />
    protected override void ExecuteEquip(Thing extracted)
    {
      if (CompBiocodable.IsBiocoded(extracted) && !CompBiocodable.IsBiocodedFor(extracted, pawn))
      {
        DropFallback(extracted);
        return;
      }

      if (extracted is Apparel apparel)
      {
        if (pawn.apparel == null || !ApparelUtility.HasPartsToWear(pawn, apparel.def))
        {
          DropFallback(extracted);
          return;
        }

        pawn.apparel.Wear(apparel, dropReplacedApparel: true);
        return;
      }

      if (extracted is ThingWithComps weapon)
      {
        if (pawn.equipment == null || (weapon.def.IsWeapon && pawn.WorkTagIsDisabled(WorkTags.Violent)))
        {
          DropFallback(extracted);
          return;
        }

        ThingWithComps? oldPrimary = pawn.equipment.Primary;
        if (oldPrimary != null)
        {
          pawn.equipment.TryDropEquipment(oldPrimary, out _, pawn.Position);
        }

        pawn.equipment.AddEquipment(weapon);
        return;
      }

      DropFallback(extracted);
    }
  }

  /// <summary>
  /// Equips a weapon as a sidearm via <see cref="ReflectionSidearmBridge"/> after
  /// extracting it from ArchoStorage.
  /// </summary>
  public sealed class JobDriver_EquipSidearmFromStorage : JobDriver_ArchoStorageEquipBase
  {
    /// <inheritdoc />
    protected override void ExecuteEquip(Thing extracted)
    {
      if (extracted is not ThingWithComps weapon
        || !ReflectionSidearmBridge.Instance.TryEquipAsSidearm(pawn, weapon))
      {
        DropFallback(extracted);
      }
    }
  }
}
