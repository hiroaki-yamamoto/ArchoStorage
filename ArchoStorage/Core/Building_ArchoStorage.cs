using System;
using System.Collections.Generic;
using System.Text;
using ArchoStorage.Domain;
using ArchoStorage.UI;
using RimWorld;
using UnityEngine;
using Verse;

namespace ArchoStorage.Core
{
  /// <summary>
  /// Ultratech 2x2 storage monolith that keeps stored items as invisible, unselectable
  /// physical <see cref="Thing"/>s directly on its 4 footprint cells (with stackables merged
  /// beyond vanilla stack limits across up to 4 per-cell objects per attribute group),
  /// backed by an O(1)-indexed <see cref="StorageCatalog{TItem}"/>.
  /// </summary>
  [StaticConstructorOnStartup]
  public sealed class Building_ArchoStorage : Building_Storage, IThingHolder, IThingHolderTickable, IThingHolderEvents<Thing>
  {
    private const int PowerEvalIntervalTicks = 120;
    private const int PerishableTickInterval = 250;
    private const int MaxCellsPerBuilding = 4;

    /// <summary>
    /// Per-cell item count limit exposed to vanilla <see cref="GridsUtility.GetMaxItemsAllowedInCell"/>.
    /// Kept well below <see cref="int.MaxValue"/> so multiplying by large mod stack limits
    /// never overflows 32-bit signed integers, while allowing massive numbers of distinct non-stackables.
    /// </summary>
    internal const int SafeMaxItemsInCell = 100_000;

    /// <summary>
    /// Reported remaining stack capacity for <see cref="SpaceRemainingFor"/> and
    /// <see cref="GridsUtility.GetItemStackSpaceLeftFor"/> so callers never observe 0 or overflow.
    /// </summary>
    internal const int SafeSpaceRemaining = 4096;

    private static Graphic? _offGraphic;
    private static Graphic? _onGraphic;
    private static Texture2D? _checkContentsIcon;
    private static Texture2D? _wealthCountIcon;
    private static Texture2D? _refrigerationIcon;

    // Preserved for legacy save migration and Uninstall/Reinstall (MinifiedThing) stashing.
    private ThingOwner<Thing> _innerContainer;
    private readonly StorageCatalog<Thing> _catalog;
    private readonly RefrigerationController _refrigeration = new();

    private bool _wealthCountEnabled = true;
    private bool _forbidOnRetrieveEnabled = true;
    private int _lastRotProcessedTick;
    private bool _reconcilingInternalContainer;
    private bool _reconcilingMapCells;

    /// <summary>
    /// Initializes a new <see cref="Building_ArchoStorage"/>.
    /// </summary>
    public Building_ArchoStorage()
    {
      _innerContainer = new ThingOwner<Thing>(this, oneStackOnly: false, LookMode.Deep)
      {
        dontTickContents = true
      };
      _catalog = new StorageCatalog<Thing>(RimWorldItemAdapter.Instance);
    }

    /// <summary>Indexed catalog of all stored items.</summary>
    public StorageCatalog<Thing> Catalog => _catalog;

    /// <summary>True if stored item market value is counted toward colony wealth.</summary>
    public bool WealthCountEnabled
    {
      get => _wealthCountEnabled;
      set
      {
        if (_wealthCountEnabled == value)
        {
          return;
        }

        _wealthCountEnabled = value;
        TryForceWealthRecount(Map);
      }
    }

    /// <summary>True if the user has enabled cryo-stasis refrigeration.</summary>
    public bool RefrigerationSwitchEnabled
    {
      get => _refrigeration.SwitchEnabled;
      set
      {
        if (_refrigeration.SwitchEnabled == value)
        {
          return;
        }

        if (_refrigeration.IsRefrigerating && !value)
        {
          _lastRotProcessedTick = Find.TickManager?.TicksGame ?? 0;
        }

        _refrigeration.SwitchEnabled = value;
        EvaluateRefrigerationAndPower(forceRefreshGraphic: true);
      }
    }

    /// <summary>True if retrieved items from the search window should spawn forbidden.</summary>
    public bool ForbidOnRetrieveEnabled
    {
      get => _forbidOnRetrieveEnabled;
      set => _forbidOnRetrieveEnabled = value;
    }

    /// <summary>True while cryo-stasis is actively powered and halting rot/melting.</summary>
    public bool IsRefrigerating => _refrigeration.IsRefrigerating;

    /// <inheritdoc />
    public bool ShouldTickContents => false;

    /// <inheritdoc />
    public override int MaxItemsInCell => SafeMaxItemsInCell;

    /// <inheritdoc />
    public override Graphic Graphic
    {
      get
      {
        EnsureAssetsLoaded();
        return IsRefrigerating ? (_onGraphic ?? base.Graphic) : (_offGraphic ?? base.Graphic);
      }
    }

    /// <inheritdoc />
    public ThingOwner GetDirectlyHeldThings() => _innerContainer;

    /// <inheritdoc />
    public void GetChildHolders(List<IThingHolder> outChildren)
    {
      ThingOwnerUtility.AppendThingHoldersFromThings(outChildren, GetDirectlyHeldThings());
    }

    /// <summary>Returns bounded non-overflowing remaining storage capacity per query.</summary>
    public new int SpaceRemainingFor(ThingDef _) => SafeSpaceRemaining;

    /// <summary>Checks whether <paramref name="t"/> is accepted by this storage core.</summary>
    public new bool Accepts(Thing t)
    {
      if (t == null || t.Destroyed || t == this || t is Building_ArchoStorage || t.def.category != ThingCategory.Item)
      {
        return false;
      }

      if (!HaulDestinationEnabled)
      {
        return false;
      }

      return settings != null && settings.AllowedToAccept(t);
    }

    /// <inheritdoc />
    public override void SpawnSetup(Map map, bool respawningAfterLoad)
    {
      base.SpawnSetup(map, respawningAfterLoad);
      MapComponent_ArchoStorageRegistry.GetForMap(map)?.Register(this);

      if (!respawningAfterLoad)
      {
        int now = Find.TickManager?.TicksGame ?? 0;
        if (!RefrigerationSwitchEnabled && _lastRotProcessedTick > 0 && now > _lastRotProcessedTick)
        {
          ProcessStashedPerishableDelta(now - _lastRotProcessedTick);
        }
        _lastRotProcessedTick = now;
      }

      // Migrate legacy innerContainer items (or restore items stashed during Uninstall) onto the 4 map cells.
      if (_innerContainer.Count > 0)
      {
        DeployInnerContainerToMapCells(map);
      }

      ReconcileStateFromMapCells(map);

      EvaluateRefrigerationAndPower(forceRefreshGraphic: true);
      TryForceWealthRecount(map);
      map.resourceCounter?.UpdateResourceCounts();
    }

    /// <summary>
    /// Ensures stored items are reconciled after all spawned things on the map finish
    /// loading in <c>Map.FinalizeInit</c>, regardless of spawn order during load.
    /// </summary>
    internal void OnMapLoadFinalized()
    {
      if (!Spawned || Map == null)
      {
        return;
      }

      if (_innerContainer.Count > 0)
      {
        DeployInnerContainerToMapCells(Map);
      }

      ReconcileStateFromMapCells(Map);
      EvaluateRefrigerationAndPower(forceRefreshGraphic: true);
      TryForceWealthRecount(Map);
      Map.resourceCounter?.UpdateResourceCounts();
    }

    /// <inheritdoc />
    public override void DeSpawn(DestroyMode mode = DestroyMode.Vanish)
    {
      Map? previousMap = Map;

      if (mode == DestroyMode.Vanish && previousMap != null)
      {
        // Preserve stored items inside _innerContainer during Uninstall / Minify.
        StashMapCellsToInnerContainer(previousMap);
      }

      _lastRotProcessedTick = Find.TickManager?.TicksGame ?? 0;
      _catalog.ClearAllReservations();
      MapComponent_ArchoStorageRegistry.GetForMap(previousMap)?.Unregister(this);

      _refrigeration.IsRefrigerating = false;
      UpdatePowerOutput();

      base.DeSpawn(mode);
      TryForceWealthRecount(previousMap);
      previousMap?.resourceCounter?.UpdateResourceCounts();
    }

    /// <inheritdoc />
    public override void Destroy(DestroyMode mode = DestroyMode.Vanish)
    {
      Map? previousMap = Map;
      _catalog.ClearAllReservations();

      if (mode == DestroyMode.Deconstruct)
      {
        // Deconstruction permanently destroys all stored items without dropping them.
        DestroyAllStoredItems(previousMap);
      }
      else if (mode == DestroyMode.KillFinalize && previousMap != null)
      {
        // Forced destruction fallback (e.g., overhead mountain collapse or dev tools).
        DropAllStoredItemsClamped(Position, previousMap);
      }

      MapComponent_ArchoStorageRegistry.GetForMap(previousMap)?.Unregister(this);
      base.Destroy(mode);
      TryForceWealthRecount(previousMap);
      previousMap?.resourceCounter?.UpdateResourceCounts();
    }

    /// <inheritdoc />
    public override void Notify_ReceivedThing(Thing newItem)
    {
      base.Notify_ReceivedThing(newItem);

      if (_reconcilingMapCells
        || newItem == null
        || newItem.Destroyed
        || newItem is Building_ArchoStorage
        || newItem.def.category != ThingCategory.Item)
      {
        return;
      }

      IngestThing(newItem);
    }

    /// <inheritdoc />
    public override void Notify_LostThing(Thing newItem)
    {
      base.Notify_LostThing(newItem);

      if (_reconcilingMapCells || newItem == null || newItem.def.category != ThingCategory.Item)
      {
        return;
      }

      ItemGroupKey key = ItemGroupKeyFactory.Create(newItem);
      if (!_catalog.RemoveExactItem(newItem, key))
      {
        // Key may have mutated (e.g., rot stage or HP) while on cell; sync from live map cells.
        ReconcileStateFromMapCells(Map);
      }
      else
      {
        UpdatePowerOutput();
        TryForceWealthRecount(Map);
      }
    }

    /// <summary>
    /// Integrates <paramref name="newItem"/> onto this storage core's 4 map cells
    /// (distributing stackables up to 4 per-cell objects beyond stackLimit, keeping
    /// distinct attribute groups separate, and hiding visuals/selection).
    /// </summary>
    public void IngestThing(Thing newItem)
    {
      if (newItem == null
        || newItem.Destroyed
        || newItem is Building_ArchoStorage
        || newItem.def.category != ThingCategory.Item)
      {
        return;
      }

      Map? map = Map;
      if (!Spawned || map == null)
      {
        if (newItem.ParentHolder != this && !_innerContainer.Contains(newItem))
        {
          if (newItem.Spawned)
          {
            newItem.DeSpawn(DestroyMode.Vanish);
          }
          else if (newItem.holdingOwner != null)
          {
            newItem.holdingOwner.Remove(newItem);
          }

          _reconcilingInternalContainer = true;
          try
          {
            _innerContainer.TryAdd(newItem, canMergeWithExistingStacks: false);
          }
          finally
          {
            _reconcilingInternalContainer = false;
          }
          _catalog.Add(newItem, ItemGroupKeyFactory.Create(newItem), ItemGroupKeyFactory.IsPerishable(newItem));
        }
        return;
      }

      _reconcilingMapCells = true;
      try
      {
        if (newItem.holdingOwner != null && !newItem.Spawned)
        {
          newItem.holdingOwner.Remove(newItem);
        }

        ItemGroupKey key = ItemGroupKeyFactory.Create(newItem);
        bool isPerishable = ItemGroupKeyFactory.IsPerishable(newItem);
        PlaceOrMergeOnCellsUnlocked(newItem, key, isPerishable, map);
        _catalog.SyncBucketFromLiveItems(key);
      }
      finally
      {
        _reconcilingMapCells = false;
      }

      UpdatePowerOutput();
      TryForceWealthRecount(map);
      map.resourceCounter?.UpdateResourceCounts();
    }

    /// <summary>
    /// Extracts up to <paramref name="requestedQuantity"/> units matching <paramref name="key"/>
    /// from the live items resting on this building's cells, returning unspawned stacks ready for placement.
    /// </summary>
    public IReadOnlyList<Thing> ExtractItems(
      ItemGroupKey key,
      long requestedQuantity,
      int? releaseJobId = null,
      bool allowReserved = false)
    {
      IReadOnlyList<Thing> extracted;
      _reconcilingMapCells = true;
      _reconcilingInternalContainer = true;
      try
      {
        extracted = _catalog.Extract(key, requestedQuantity, releaseJobId, allowReserved);
        DetachExtractedThings(extracted);
      }
      finally
      {
        _reconcilingInternalContainer = false;
        _reconcilingMapCells = false;
      }

      UpdatePowerOutput();
      TryForceWealthRecount(Map);
      Map?.resourceCounter?.UpdateResourceCounts();
      return extracted;
    }

    /// <summary>
    /// Extracts up to <paramref name="requestedQuantity"/> units for trade or orbital launch
    /// consumption in stack-limit-compliant chunks.
    /// </summary>
    internal IReadOnlyList<Thing> ExtractStacksForTrade(Thing sourceThing, int requestedQuantity)
    {
      if (sourceThing == null || requestedQuantity <= 0)
      {
        return Array.Empty<Thing>();
      }

      ItemGroupKey key = ItemGroupKeyFactory.Create(sourceThing);
      IReadOnlyList<Thing> extracted;
      _reconcilingMapCells = true;
      _reconcilingInternalContainer = true;
      try
      {
        extracted = _catalog.ExtractForTrade(sourceThing, key, requestedQuantity);
        DetachExtractedThings(extracted);
      }
      finally
      {
        _reconcilingInternalContainer = false;
        _reconcilingMapCells = false;
      }

      UpdatePowerOutput();
      TryForceWealthRecount(Map);
      Map?.resourceCounter?.UpdateResourceCounts();
      return extracted;
    }

    /// <summary>
    /// Extracts up to <paramref name="count"/> units of a specific stored <paramref name="sourceThing"/>
    /// for a pawn job (releasing any associated <see cref="VirtualReservation"/>).
    /// </summary>
    public Thing? ExtractForPawnJob(Thing sourceThing, int count, int jobId)
    {
      if (sourceThing == null || count <= 0)
      {
        return null;
      }

      ItemGroupKey key = ItemGroupKeyFactory.Create(sourceThing);
      IReadOnlyList<Thing> list = ExtractItems(key, count, releaseJobId: jobId, allowReserved: false);
      if (list.Count == 0)
      {
        return null;
      }

      Thing primary = list[0];
      for (int i = 1; i < list.Count; i++)
      {
        IngestThing(list[i]);
      }

      return primary;
    }

    /// <summary>
    /// Spawns and places extracted stacks adjacent to (but outside) this building's footprint
    /// and any other <see cref="Building_ArchoStorage"/> cells, applying the building's Forbid
    /// Switch setting so retrieved items are never immediately re-absorbed.
    /// </summary>
    public long RetrieveAndSpawn(ItemGroupKey key, long requestedQuantity)
    {
      if (!Spawned || Map == null)
      {
        return 0;
      }

      IReadOnlyList<Thing> extracted = ExtractItems(key, requestedQuantity);
      if (extracted.Count == 0)
      {
        return 0;
      }

      Map map = Map;
      CellRect ownRect = this.OccupiedRect();
      MapComponent_ArchoStorageRegistry? registry = MapComponent_ArchoStorageRegistry.GetForMap(map);
      IntVec3 dropAnchor = FindAdjacentOutsideCell(ownRect, map, registry) ?? Position;

      bool IsValidDropCell(IntVec3 c) =>
        !ownRect.Contains(c) && (registry == null || registry.TryGetStorageAtCell(c) == null);

      long totalRetrieved = 0;
      for (int i = 0; i < extracted.Count; i++)
      {
        Thing stack = extracted[i];
        int initialCount = stack.stackCount;
        stack.SetForbidden(_forbidOnRetrieveEnabled, warnOnFail: false);

        bool placed = GenPlace.TryPlaceThing(
          stack,
          dropAnchor,
          map,
          ThingPlaceMode.Near,
          extraValidator: IsValidDropCell);

        if (placed)
        {
          totalRetrieved += initialCount;
        }
        else
        {
          int unplacedCount = stack.Destroyed ? 0 : Math.Max(0, stack.stackCount);
          totalRetrieved += Math.Max(0, initialCount - unplacedCount);
          if (!stack.Destroyed && stack.stackCount > 0)
          {
            IngestThing(stack);
          }
        }
      }

      return totalRetrieved;
    }

    /// <summary>
    /// Collects stored item instances matching <paramref name="bucketPredicate"/>
    /// across all buckets (emitting all instances for non-stackables).
    /// </summary>
    internal void CollectItems(
      Func<Thing, bool>? bucketPredicate,
      bool excludePlayerForbidden,
      bool respectReservations,
      List<Thing> output)
    {
      if (output == null)
      {
        return;
      }

      IReadOnlyList<StorageBucketItems<Thing>> buckets = _catalog.GetBucketsWithItems(respectReservations);
      for (int i = 0; i < buckets.Count; i++)
      {
        StorageBucketItems<Thing> bucket = buckets[i];
        Thing rep = bucket.Representative;
        if (rep == null || rep.Destroyed)
        {
          continue;
        }

        if (bucketPredicate != null && !bucketPredicate(rep))
        {
          continue;
        }

        IReadOnlyList<Thing> items = bucket.Items;
        for (int j = 0; j < items.Count; j++)
        {
          Thing item = items[j];
          if (item == null || item.Destroyed)
          {
            continue;
          }

          if (excludePlayerForbidden && item.IsForbidden(Faction.OfPlayer))
          {
            continue;
          }

          output.Add(item);
        }
      }
    }

    /// <summary>
    /// Finds an available replacement item matching <paramref name="key"/> on this storage's cells.
    /// </summary>
    internal Thing? FindAvailableItemForJob(ItemGroupKey key)
    {
      IReadOnlyList<Thing> items = _catalog.GetBucketItems(key);
      for (int i = 0; i < items.Count; i++)
      {
        Thing item = items[i];
        if (item != null && !item.Destroyed && item.Spawned && item.stackCount > 0)
        {
          return item;
        }
      }

      return null;
    }

    /// <inheritdoc />
    public void Notify_ItemAdded(Thing item)
    {
      NotifyInternalThingMutated(item);
    }

    /// <inheritdoc />
    public void Notify_ItemRemoved(Thing item)
    {
      NotifyInternalThingMutated(item);
    }

    /// <summary>
    /// Synchronizes <see cref="Catalog"/> when an item residing on this building's cells
    /// has its stack count mutated externally (e.g., <see cref="Thing.SplitOff"/> or
    /// <see cref="Thing.TryAbsorbStack"/>).
    /// </summary>
    internal void NotifyMapItemStackMutated(Thing item)
    {
      if (_reconcilingMapCells || item == null)
      {
        return;
      }

      ItemGroupKey key = ItemGroupKeyFactory.Create(item);
      if (!_catalog.SyncBucketFromLiveItems(key))
      {
        ReconcileStateFromMapCells(Map);
      }
      else
      {
        UpdatePowerOutput();
        TryForceWealthRecount(Map);
      }
    }

    /// <summary>
    /// Reconciles <see cref="Catalog"/> when external code mutates an item inside
    /// <see cref="_innerContainer"/> while stashed.
    /// </summary>
    internal void NotifyInternalThingMutated(Thing item)
    {
      if (_reconcilingInternalContainer || _reconcilingMapCells || item == null)
      {
        return;
      }

      if (Spawned && Map != null)
      {
        NotifyMapItemStackMutated(item);
        return;
      }

      RebuildCatalogFromInnerContainer();
      UpdatePowerOutput();
      TryForceWealthRecount(Map);
      Map?.resourceCounter?.UpdateResourceCounts();
    }

    /// <inheritdoc />
    protected override void Tick()
    {
      base.Tick();

      if (!Spawned)
      {
        return;
      }

      if (this.IsHashIntervalTick(PowerEvalIntervalTicks))
      {
        EvaluateRefrigerationAndPower(forceRefreshGraphic: false);
      }

      if (this.IsHashIntervalTick(PerishableTickInterval))
      {
        int now = Find.TickManager.TicksGame;
        if (!IsRefrigerating && _catalog.PerishableGroupCount > 0)
        {
          SyncPerishableBucketsOnMap();
        }

        _lastRotProcessedTick = now;
      }
    }

    /// <inheritdoc />
    public override void ExposeData()
    {
      base.ExposeData();
      Scribe_Deep.Look(ref _innerContainer, "innerContainer", this);
      Scribe_Values.Look(ref _wealthCountEnabled, "wealthCountEnabled", true);

      bool refrigSwitch = _refrigeration.SwitchEnabled;
      Scribe_Values.Look(ref refrigSwitch, "refrigerationEnabled", true);
      _refrigeration.SwitchEnabled = refrigSwitch;

      bool isRefrig = _refrigeration.IsRefrigerating;
      Scribe_Values.Look(ref isRefrig, "isRefrigerating", true);
      _refrigeration.IsRefrigerating = isRefrig;

      Scribe_Values.Look(ref _forbidOnRetrieveEnabled, "forbidOnRetrieveEnabled", true);
      Scribe_Values.Look(ref _lastRotProcessedTick, "lastRotProcessedTick", 0);

      if (Scribe.mode == LoadSaveMode.PostLoadInit)
      {
        if (_innerContainer == null)
        {
          _innerContainer = new ThingOwner<Thing>(this, oneStackOnly: false, LookMode.Deep);
        }

        _innerContainer.dontTickContents = true;
        if (!Spawned)
        {
          RebuildCatalogFromInnerContainer();
        }
      }
    }

    /// <inheritdoc />
    public override string GetInspectString()
    {
      var sb = new StringBuilder();
      string baseText = base.GetInspectString();
      if (!string.IsNullOrEmpty(baseText))
      {
        sb.Append(baseText);
      }

      if (sb.Length > 0)
      {
        sb.AppendLine();
      }

      sb.Append("ArchoStorage_InspectSummary".Translate(
        _catalog.TotalItemCount.ToString("N0"),
        _catalog.DistinctGroupCount.ToString("N0")));

      sb.AppendLine();
      if (_wealthCountEnabled)
      {
        sb.Append("ArchoStorage_InspectWealthOn".Translate(((float)_catalog.TotalMarketValue).ToStringMoney()));
      }
      else
      {
        sb.Append("ArchoStorage_InspectWealthOff".Translate());
      }

      sb.AppendLine();
      if (!RefrigerationSwitchEnabled)
      {
        sb.Append("ArchoStorage_InspectRefrigOff".Translate());
      }
      else if (IsRefrigerating)
      {
        sb.Append("ArchoStorage_InspectRefrigActive".Translate(
          _refrigeration.GetRequiredWatts(_catalog.TotalItemCount).ToString("N0")));
      }
      else
      {
        sb.Append("ArchoStorage_InspectRefrigSuspended".Translate(
          _refrigeration.GetRequiredWatts(_catalog.TotalItemCount).ToString("N0")));
      }

      return sb.ToString();
    }

    /// <inheritdoc />
    public override IEnumerable<Gizmo> GetGizmos()
    {
      using (IEnumerator<Gizmo> baseEnumerator = base.GetGizmos().GetEnumerator())
      {
        while (true)
        {
          bool moved;
          using (StoredThingGizmoPolicy.BeginSuppressScope())
          {
            moved = baseEnumerator.MoveNext();
          }

          if (!moved)
          {
            break;
          }

          Gizmo g = baseEnumerator.Current;
          if (StoredThingGizmoPolicy.ShouldFilterGizmo(g is Command_SelectStorage))
          {
            continue;
          }

          yield return g;
        }
      }

      EnsureAssetsLoaded();

      yield return new Command_Action
      {
        defaultLabel = "ArchoStorage_CheckContents_Label".Translate(),
        defaultDesc = "ArchoStorage_CheckContents_Desc".Translate(),
        icon = _checkContentsIcon,
        action = OpenSearchWindowForSelection
      };

      yield return new Command_ArchoToggle(
        ArchoSwitchKind.WealthCount,
        this,
        static b => b.WealthCountEnabled,
        static (b, val) => b.WealthCountEnabled = val)
      {
        defaultLabel = "ArchoStorage_WealthCount_Label".Translate(),
        defaultDesc = "ArchoStorage_WealthCount_Desc".Translate(),
        icon = _wealthCountIcon
      };

      yield return new Command_ArchoToggle(
        ArchoSwitchKind.Refrigeration,
        this,
        static b => b.RefrigerationSwitchEnabled,
        static (b, val) => b.RefrigerationSwitchEnabled = val)
      {
        defaultLabel = "ArchoStorage_Refrigeration_Label".Translate(),
        defaultDesc = "ArchoStorage_Refrigeration_Desc".Translate(),
        icon = _refrigerationIcon
      };

      yield return new Command_ArchoToggle(
        ArchoSwitchKind.ForbidOnRetrieve,
        this,
        static b => b.ForbidOnRetrieveEnabled,
        static (b, val) => b.ForbidOnRetrieveEnabled = val)
      {
        defaultLabel = "ArchoStorage_ForbidOnRetrieve_Label".Translate(),
        defaultDesc = "ArchoStorage_ForbidOnRetrieve_Desc".Translate(),
        icon = TexCommand.ForbidOff
      };
    }

    private void DeployInnerContainerToMapCells(Map map)
    {
      if (_innerContainer.Count == 0 || map == null)
      {
        return;
      }

      _reconcilingMapCells = true;
      _reconcilingInternalContainer = true;
      try
      {
        var items = new List<Thing>(_innerContainer.Count);
        for (int i = 0; i < _innerContainer.Count; i++)
        {
          Thing item = _innerContainer[i];
          if (item != null && !item.Destroyed)
          {
            items.Add(item);
          }
        }

        _innerContainer.Clear();

        for (int i = 0; i < items.Count; i++)
        {
          Thing item = items[i];
          if (item.Destroyed || item.stackCount <= 0)
          {
            continue;
          }

          ItemGroupKey key = ItemGroupKeyFactory.Create(item);
          bool isPerishable = ItemGroupKeyFactory.IsPerishable(item);
          PlaceOrMergeOnCellsUnlocked(item, key, isPerishable, map);
        }
      }
      finally
      {
        _reconcilingInternalContainer = false;
        _reconcilingMapCells = false;
      }
    }

    private void StashMapCellsToInnerContainer(Map map)
    {
      if (map == null)
      {
        return;
      }

      _reconcilingMapCells = true;
      _reconcilingInternalContainer = true;
      try
      {
        List<Thing> cellItems = CollectAllItemsOnCells(map);
        for (int i = 0; i < cellItems.Count; i++)
        {
          Thing item = cellItems[i];
          if (item.Destroyed || item.stackCount <= 0)
          {
            continue;
          }

          if (item.Spawned)
          {
            item.DeSpawn(DestroyMode.Vanish);
          }

          _innerContainer.TryAdd(item, canMergeWithExistingStacks: false);
        }

        RebuildCatalogFromInnerContainer();
      }
      finally
      {
        _reconcilingInternalContainer = false;
        _reconcilingMapCells = false;
      }
    }

    private void ReconcileStateFromMapCells(Map? map)
    {
      if (map == null || !Spawned)
      {
        return;
      }

      _reconcilingMapCells = true;
      try
      {
        List<IntVec3> cells = GetStorageCells(map);
        if (cells.Count == 0)
        {
          _catalog.Clear();
          return;
        }

        List<Thing> allCellItems = CollectAllItemsOnCells(map);
        var entries = new List<(Thing Item, ItemGroupKey Key, bool IsPerishable)>(allCellItems.Count);
        var perKeyCellStacks = new Dictionary<ItemGroupKey, Thing?[]>();

        for (int i = 0; i < allCellItems.Count; i++)
        {
          Thing item = allCellItems[i];
          if (item == null || item.Destroyed || item.stackCount <= 0)
          {
            continue;
          }

          ItemGroupKey key = ItemGroupKeyFactory.Create(item);
          bool isPerishable = ItemGroupKeyFactory.IsPerishable(item);

          if (item.def.stackLimit <= 1)
          {
            HideItemVisualsOnMap(item, map);
            entries.Add((item, key, isPerishable));
            continue;
          }

          if (!perKeyCellStacks.TryGetValue(key, out Thing?[]? slots))
          {
            slots = new Thing?[cells.Count];
            perKeyCellStacks.Add(key, slots);
          }

          int cellIdx = FindCellIndex(cells, item.Position);
          if (cellIdx >= 0 && slots[cellIdx] == null)
          {
            slots[cellIdx] = item;
            HideItemVisualsOnMap(item, map);
            entries.Add((item, key, isPerishable));
            continue;
          }

          // Duplicate stackable of same key on same cell or outside slots: find empty slot or merge.
          int emptyIdx = FindFirstNullIndex(slots);
          if (emptyIdx >= 0)
          {
            MoveThingToCell(item, cells[emptyIdx], map);
            slots[emptyIdx] = item;
            HideItemVisualsOnMap(item, map);
            entries.Add((item, key, isPerishable));
          }
          else
          {
            Thing? target = FindSmallestStackable(slots, exclude: item);
            if (target != null && target.CanStackWith(item) && target.TryAbsorbStack(item, respectStackLimit: false))
            {
              continue;
            }

            HideItemVisualsOnMap(item, map);
            entries.Add((item, key, isPerishable));
          }
        }

        // If any stackable key has an oversized stack and unoccupied cells (e.g. partial migration), split evenly across up to 4 cells.
        foreach (KeyValuePair<ItemGroupKey, Thing?[]> kvp in perKeyCellStacks)
        {
          Thing?[] slots = kvp.Value;
          int emptyCount = CountNullSlots(slots);
          if (emptyCount == 0)
          {
            continue;
          }

          Thing? sole = FindSingleNonNull(slots, out int soleIdx);
          if (sole != null && sole.stackCount > sole.def.stackLimit && sole.stackCount >= 2)
          {
            int[] parts = StorageCatalog<Thing>.ComputeEvenCellCounts(sole.stackCount, cells.Count);
            if (parts.Length > 1)
            {
              bool isPerishable = ItemGroupKeyFactory.IsPerishable(sole);
              int partIdx = 1;
              for (int c = 0; c < cells.Count && partIdx < parts.Length; c++)
              {
                if (c == soleIdx || slots[c] != null)
                {
                  continue;
                }

                Thing split = sole.SplitOff(parts[partIdx++]);
                GenSpawn.Spawn(split, cells[c], map, Rot4.North, WipeMode.Vanish);
                HideItemVisualsOnMap(split, map);
                slots[c] = split;
                entries.Add((split, kvp.Key, isPerishable));
              }
            }
          }
        }

        _catalog.RebuildPreservingReservations(entries, allowMerge: false);
      }
      finally
      {
        _reconcilingMapCells = false;
      }
    }

    private void PlaceOrMergeOnCellsUnlocked(
      Thing incoming,
      ItemGroupKey key,
      bool isPerishable,
      Map map)
    {
      List<IntVec3> cells = GetStorageCells(map);
      if (cells.Count == 0)
      {
        return;
      }

      if (incoming.def.stackLimit <= 1)
      {
        if (!incoming.Spawned || FindCellIndex(cells, incoming.Position) < 0)
        {
          IntVec3 targetCell = FindLeastCrowdedCell(cells, map);
          MoveThingToCell(incoming, targetCell, map);
        }

        HideItemVisualsOnMap(incoming, map);
        _catalog.RegisterPlacedItem(incoming, key, isPerishable);
        return;
      }

      // Collect existing stacks of the same ItemGroupKey on our cells.
      IReadOnlyList<Thing> existing = _catalog.GetBucketItems(key);
      var slots = new Thing?[cells.Count];
      int incomingSlotIdx = -1;

      for (int i = 0; i < existing.Count; i++)
      {
        Thing ex = existing[i];
        if (ex == null || ex.Destroyed || !ex.Spawned || ex.stackCount <= 0)
        {
          continue;
        }

        if (ReferenceEquals(ex, incoming))
        {
          incomingSlotIdx = FindCellIndex(cells, ex.Position);
          if (incomingSlotIdx >= 0 && slots[incomingSlotIdx] == null)
          {
            slots[incomingSlotIdx] = ex;
          }
          continue;
        }

        int idx = FindCellIndex(cells, ex.Position);
        if (idx >= 0 && slots[idx] == null)
        {
          slots[idx] = ex;
        }
      }

      if (incoming.Spawned && incomingSlotIdx < 0)
      {
        int currentIdx = FindCellIndex(cells, incoming.Position);
        if (currentIdx >= 0 && slots[currentIdx] == null)
        {
          if (incoming.stackCount > incoming.def.stackLimit && CountNullSlots(slots) > 1)
          {
            DistributeLargeStackIntoEmptySlots(incoming, key, isPerishable, cells, slots, currentIdx, map);
            return;
          }

          HideItemVisualsOnMap(incoming, map);
          _catalog.RegisterPlacedItem(incoming, key, isPerishable);
          return;
        }
      }

      // Incoming is either unspawned or landed on a cell already occupied by the same ItemGroupKey.
      int emptyIdx = FindFirstNullIndex(slots);
      if (emptyIdx >= 0)
      {
        if (incoming.stackCount > incoming.def.stackLimit && CountNullSlots(slots) > 1)
        {
          DistributeLargeStackIntoEmptySlots(incoming, key, isPerishable, cells, slots, occupiedSlotIdx: -1, map);
          return;
        }

        MoveThingToCell(incoming, cells[emptyIdx], map);
        HideItemVisualsOnMap(incoming, map);
        _catalog.RegisterPlacedItem(incoming, key, isPerishable);
        return;
      }

      // All 4 cells already hold a stack of this key: absorb into the smallest stack beyond stackLimit.
      Thing? smallest = FindSmallestStackable(slots, exclude: incoming);
      if (smallest != null && smallest.CanStackWith(incoming) && smallest.TryAbsorbStack(incoming, respectStackLimit: false))
      {
        HideItemVisualsOnMap(smallest, map);
        return;
      }

      // Fallback if external comps disallow stacking: keep on cell.
      if (!incoming.Spawned || FindCellIndex(cells, incoming.Position) < 0)
      {
        MoveThingToCell(incoming, cells[0], map);
      }

      HideItemVisualsOnMap(incoming, map);
      _catalog.RegisterPlacedItem(incoming, key, isPerishable);
    }

    private void DistributeLargeStackIntoEmptySlots(
      Thing largeStack,
      ItemGroupKey key,
      bool isPerishable,
      List<IntVec3> cells,
      Thing?[] slots,
      int occupiedSlotIdx,
      Map map)
    {
      var emptyCellIndices = new List<int>(cells.Count);
      if (occupiedSlotIdx >= 0)
      {
        emptyCellIndices.Add(occupiedSlotIdx);
      }

      for (int i = 0; i < slots.Length; i++)
      {
        if (i != occupiedSlotIdx && slots[i] == null)
        {
          emptyCellIndices.Add(i);
        }
      }

      if (emptyCellIndices.Count <= 1)
      {
        IntVec3 dest = emptyCellIndices.Count == 1 ? cells[emptyCellIndices[0]] : cells[0];
        MoveThingToCell(largeStack, dest, map);
        HideItemVisualsOnMap(largeStack, map);
        _catalog.RegisterPlacedItem(largeStack, key, isPerishable);
        return;
      }

      int[] parts = StorageCatalog<Thing>.ComputeEvenCellCounts(largeStack.stackCount, emptyCellIndices.Count);
      IntVec3 primaryCell = cells[emptyCellIndices[0]];
      if (!largeStack.Spawned || largeStack.Position != primaryCell)
      {
        MoveThingToCell(largeStack, primaryCell, map);
      }

      for (int i = 1; i < parts.Length; i++)
      {
        Thing chunk = largeStack.SplitOff(parts[i]);
        GenSpawn.Spawn(chunk, cells[emptyCellIndices[i]], map, Rot4.North, WipeMode.Vanish);
        HideItemVisualsOnMap(chunk, map);
        _catalog.RegisterPlacedItem(chunk, key, isPerishable);
      }

      HideItemVisualsOnMap(largeStack, map);
      _catalog.RegisterPlacedItem(largeStack, key, isPerishable);
    }

    private void DetachExtractedThings(IReadOnlyList<Thing> extracted)
    {
      for (int i = 0; i < extracted.Count; i++)
      {
        Thing item = extracted[i];
        if (item == null)
        {
          continue;
        }

        if (item.Spawned)
        {
          item.DeSpawn(DestroyMode.Vanish);
        }
        else if (item.holdingOwner == _innerContainer)
        {
          _innerContainer.Remove(item);
        }
      }
    }

    private void DestroyAllStoredItems(Map? map)
    {
      _reconcilingMapCells = true;
      _reconcilingInternalContainer = true;
      try
      {
        if (map != null)
        {
          List<Thing> cellItems = CollectAllItemsOnCells(map);
          for (int i = 0; i < cellItems.Count; i++)
          {
            Thing item = cellItems[i];
            if (item != null && !item.Destroyed)
            {
              item.Destroy(DestroyMode.Vanish);
            }
          }
        }

        _innerContainer.ClearAndDestroyContents(DestroyMode.Vanish);
        _catalog.Clear();
      }
      finally
      {
        _reconcilingInternalContainer = false;
        _reconcilingMapCells = false;
      }
    }

    private void DropAllStoredItemsClamped(IntVec3 pos, Map map)
    {
      _reconcilingMapCells = true;
      _reconcilingInternalContainer = true;
      try
      {
        MapComponent_ArchoStorageRegistry? registry = MapComponent_ArchoStorageRegistry.GetForMap(map);
        bool IsNotOtherStorageCell(IntVec3 c)
        {
          Building_ArchoStorage? storageAtCell = registry?.TryGetStorageAtCell(c);
          return storageAtCell == null || ReferenceEquals(storageAtCell, this);
        }

        IReadOnlyList<StorageBucketSnapshot<Thing>> snapshots = _catalog.GetSnapshots();
        for (int i = 0; i < snapshots.Count; i++)
        {
          IReadOnlyList<Thing> stacks = _catalog.Extract(
            snapshots[i].Key,
            snapshots[i].TotalCount,
            allowReserved: true);
          for (int j = 0; j < stacks.Count; j++)
          {
            Thing stack = stacks[j];
            if (stack.Spawned)
            {
              stack.DeSpawn(DestroyMode.Vanish);
            }
            else if (stack.holdingOwner == _innerContainer)
            {
              _innerContainer.Remove(stack);
            }

            if (!GenPlace.TryPlaceThing(
              stack,
              pos,
              map,
              ThingPlaceMode.Near,
              extraValidator: IsNotOtherStorageCell))
            {
              GenPlace.TryPlaceThing(stack, pos, map, ThingPlaceMode.Near);
            }
          }
        }

        _innerContainer.TryDropAll(pos, map, ThingPlaceMode.Near);
        _catalog.Clear();
      }
      finally
      {
        _reconcilingInternalContainer = false;
        _reconcilingMapCells = false;
      }
    }

    private void SyncPerishableBucketsOnMap()
    {
      IReadOnlyList<(ItemGroupKey Key, List<Thing> Items)> groups = _catalog.GetPerishableItemsSnapshot();
      bool changed = false;

      for (int g = 0; g < groups.Count; g++)
      {
        ItemGroupKey key = groups[g].Key;
        List<Thing> items = groups[g].Items;
        for (int i = 0; i < items.Count; i++)
        {
          Thing item = items[i];
          if (item.Destroyed || !item.Spawned)
          {
            if (_catalog.RemoveExactItem(item, key))
            {
              changed = true;
            }
            continue;
          }

          ItemGroupKey newKey = ItemGroupKeyFactory.Create(item);
          if (!newKey.Equals(key))
          {
            if (_catalog.RemoveExactItem(item, key))
            {
              _catalog.RegisterPlacedItem(item, newKey, ItemGroupKeyFactory.IsPerishable(item));
              changed = true;
            }
          }
        }
      }

      if (changed)
      {
        UpdatePowerOutput();
        TryForceWealthRecount(Map);
      }
    }

    private void ProcessStashedPerishableDelta(int deltaTicks)
    {
      if (deltaTicks <= 0 || _catalog.PerishableGroupCount == 0)
      {
        return;
      }

      float temp = Spawned ? AmbientTemperature : 21f;
      float rotRate = GenTemperature.RotRateAtTemperature(temp);
      IReadOnlyList<(ItemGroupKey Key, List<Thing> Items)> groups = _catalog.GetPerishableItemsSnapshot();

      for (int g = 0; g < groups.Count; g++)
      {
        ItemGroupKey key = groups[g].Key;
        List<Thing> items = groups[g].Items;
        for (int i = 0; i < items.Count; i++)
        {
          Thing item = items[i];
          if (item.Destroyed)
          {
            RemoveSpoiledStashedItem(item, key);
            continue;
          }

          CompRottable? rot = item.TryGetComp<CompRottable>();
          if (rot != null && rot.Active && rotRate > 0f)
          {
            RotStage prevStage = rot.Stage;
            rot.RotProgress += deltaTicks * rotRate;
            if (item.Destroyed || (rot.Stage == RotStage.Dessicated && rot.PropsRot.rotDestroys))
            {
              RemoveSpoiledStashedItem(item, key);
              continue;
            }

            if (rot.Stage != prevStage)
            {
              ReindexStashedItemGroup(item, key);
            }
          }

          CompTemperatureDamaged? tempDmg = item.TryGetComp<CompTemperatureDamaged>();
          if (tempDmg != null)
          {
            int steps = Math.Max(1, Math.Min(24, deltaTicks / PerishableTickInterval));
            for (int s = 0; s < steps && !item.Destroyed; s++)
            {
              tempDmg.CompTickRare();
            }

            if (item.Destroyed)
            {
              RemoveSpoiledStashedItem(item, key);
            }
          }
        }
      }
    }

    private void RemoveSpoiledStashedItem(Thing item, ItemGroupKey key)
    {
      _reconcilingInternalContainer = true;
      try
      {
        _catalog.RemoveExactItem(item, key);
        if (_innerContainer.Contains(item))
        {
          _innerContainer.Remove(item);
        }
        if (!item.Destroyed)
        {
          item.Destroy(DestroyMode.Vanish);
        }
      }
      finally
      {
        _reconcilingInternalContainer = false;
      }
    }

    private void ReindexStashedItemGroup(Thing item, ItemGroupKey oldKey)
    {
      ItemGroupKey newKey = ItemGroupKeyFactory.Create(item);
      if (newKey.Equals(oldKey))
      {
        return;
      }

      if (_catalog.RemoveExactItem(item, oldKey))
      {
        _catalog.Add(item, newKey, ItemGroupKeyFactory.IsPerishable(item));
      }
    }

    private void RebuildCatalogFromInnerContainer()
    {
      var entries = new List<(Thing Item, ItemGroupKey Key, bool IsPerishable)>(_innerContainer.Count);
      for (int i = 0; i < _innerContainer.Count; i++)
      {
        Thing item = _innerContainer[i];
        if (item == null || item.Destroyed)
        {
          continue;
        }

        entries.Add((item, ItemGroupKeyFactory.Create(item), ItemGroupKeyFactory.IsPerishable(item)));
      }

      _catalog.RebuildPreservingReservations(entries, allowMerge: true);
    }

    private List<IntVec3> GetStorageCells(Map map)
    {
      var cells = new List<IntVec3>(MaxCellsPerBuilding);
      foreach (IntVec3 cell in this.OccupiedRect())
      {
        if (cell.InBounds(map))
        {
          cells.Add(cell);
        }
      }

      return cells;
    }

    private List<Thing> CollectAllItemsOnCells(Map map)
    {
      var items = new List<Thing>();
      foreach (IntVec3 cell in this.OccupiedRect())
      {
        if (!cell.InBounds(map))
        {
          continue;
        }

        List<Thing> thingsAt = map.thingGrid.ThingsListAt(cell);
        for (int i = 0; i < thingsAt.Count; i++)
        {
          Thing t = thingsAt[i];
          if (t != null && !t.Destroyed && t != this && t.def.category == ThingCategory.Item)
          {
            items.Add(t);
          }
        }
      }

      return items;
    }

    private static void HideItemVisualsOnMap(Thing item, Map map)
    {
      map.dynamicDrawManager?.DeRegisterDrawable(item);
      map.overlayDrawer?.DisposeHandle(item);
      map.tooltipGiverList?.Notify_ThingDespawned(item);
      item.DirtyMapMesh(map);
    }

    private static void MoveThingToCell(Thing item, IntVec3 targetCell, Map map)
    {
      if (item.Spawned)
      {
        if (item.Position == targetCell && item.Map == map)
        {
          return;
        }

        item.DeSpawn(DestroyMode.Vanish);
      }

      GenSpawn.Spawn(item, targetCell, map, Rot4.North, WipeMode.Vanish);
    }

    private static IntVec3 FindLeastCrowdedCell(List<IntVec3> cells, Map map)
    {
      IntVec3 best = cells[0];
      int bestCount = int.MaxValue;
      for (int i = 0; i < cells.Count; i++)
      {
        int count = map.thingGrid.ThingsListAt(cells[i]).Count;
        if (count < bestCount)
        {
          bestCount = count;
          best = cells[i];
        }
      }

      return best;
    }

    private static int FindCellIndex(List<IntVec3> cells, IntVec3 pos)
    {
      for (int i = 0; i < cells.Count; i++)
      {
        if (cells[i] == pos)
        {
          return i;
        }
      }

      return -1;
    }

    private static int FindFirstNullIndex(Thing?[] slots)
    {
      for (int i = 0; i < slots.Length; i++)
      {
        if (slots[i] == null)
        {
          return i;
        }
      }

      return -1;
    }

    private static int CountNullSlots(Thing?[] slots)
    {
      int count = 0;
      for (int i = 0; i < slots.Length; i++)
      {
        if (slots[i] == null)
        {
          count++;
        }
      }

      return count;
    }

    private static Thing? FindSingleNonNull(Thing?[] slots, out int index)
    {
      Thing? found = null;
      index = -1;
      for (int i = 0; i < slots.Length; i++)
      {
        if (slots[i] != null)
        {
          if (found != null)
          {
            index = -1;
            return null;
          }

          found = slots[i];
          index = i;
        }
      }

      return found;
    }

    private static Thing? FindSmallestStackable(Thing?[] slots, Thing? exclude)
    {
      Thing? best = null;
      int bestCount = int.MaxValue;
      for (int i = 0; i < slots.Length; i++)
      {
        Thing? candidate = slots[i];
        if (candidate != null && !candidate.Destroyed && !ReferenceEquals(candidate, exclude) && candidate.stackCount < bestCount)
        {
          bestCount = candidate.stackCount;
          best = candidate;
        }
      }

      return best;
    }

    private IntVec3? FindAdjacentOutsideCell(
      CellRect ownRect,
      Map map,
      MapComponent_ArchoStorageRegistry? registry)
    {
      IntVec3? fallbackStandable = null;
      IntVec3? fallbackWalkable = null;

      foreach (IntVec3 adj in GenAdj.CellsAdjacent8Way(this))
      {
        if (!adj.InBounds(map) || ownRect.Contains(adj))
        {
          continue;
        }

        if (registry != null && registry.TryGetStorageAtCell(adj) != null)
        {
          continue;
        }

        if (adj.Standable(map))
        {
          if (adj.GetSlotGroup(map) == null)
          {
            return adj;
          }

          fallbackStandable ??= adj;
        }
        else if (fallbackWalkable == null && adj.Walkable(map))
        {
          fallbackWalkable = adj;
        }
      }

      return fallbackStandable ?? fallbackWalkable;
    }

    private void OpenSearchWindowForSelection()
    {
      var selectedBuildings = new List<Building_ArchoStorage>();
      List<object>? selected = Find.Selector?.SelectedObjects;
      if (selected != null)
      {
        for (int i = 0; i < selected.Count; i++)
        {
          if (selected[i] is Building_ArchoStorage b && !b.Destroyed && b.Spawned)
          {
            selectedBuildings.Add(b);
          }
        }
      }

      if (selectedBuildings.Count == 0 && !Destroyed && Spawned)
      {
        selectedBuildings.Add(this);
      }

      if (selectedBuildings.Count > 0)
      {
        Find.WindowStack.Add(new Dialog_ArchoStorageSearch(selectedBuildings));
      }
    }

    private void EvaluateRefrigerationAndPower(bool forceRefreshGraphic)
    {
      CompPowerTrader? powerComp = GetComp<CompPowerTrader>();
      PowerNet? net = powerComp?.PowerNet;
      bool hasNet = net != null;
      bool hasSource = net != null && net.HasActivePowerSource;
      bool compPowerOn = powerComp != null && powerComp.PowerOn;
      float netSurplusWatts = 0f;

      if (net != null)
      {
        netSurplusWatts = net.CurrentEnergyGainRate() / CompPower.WattsToWattDaysPerTick;
      }

      bool changed = _refrigeration.Evaluate(
        _catalog.TotalItemCount,
        Spawned,
        hasNet,
        hasSource,
        compPowerOn,
        netSurplusWatts);

      UpdatePowerOutput();

      if ((changed || forceRefreshGraphic) && Spawned && Map != null)
      {
        Map.mapDrawer?.MapMeshDirty(Position, MapMeshFlagDefOf.Things);
        GetComp<CompArchoGlower>()?.UpdateLit(Map);
      }
    }

    private void UpdatePowerOutput()
    {
      CompPowerTrader? powerComp = GetComp<CompPowerTrader>();
      if (powerComp == null)
      {
        return;
      }

      powerComp.PowerOutput = _refrigeration.GetDesiredPowerOutput(_catalog.TotalItemCount);
    }

    private static void EnsureAssetsLoaded()
    {
      if (_offGraphic == null)
      {
        _offGraphic = GraphicDatabase.Get<Graphic_Multi>(
          "Things/Building/ArchoStorage/ArchoStorage_Off",
          ShaderDatabase.Cutout,
          new Vector2(2f, 2f),
          Color.white);
      }

      if (_onGraphic == null)
      {
        _onGraphic = GraphicDatabase.Get<Graphic_Multi>(
          "Things/Building/ArchoStorage/ArchoStorage_On",
          ShaderDatabase.Cutout,
          new Vector2(2f, 2f),
          Color.white);
      }

      _checkContentsIcon ??= ContentFinder<Texture2D>.Get("UI/Commands/CheckContents", reportFailure: false) ?? BaseContent.BadTex;
      _wealthCountIcon ??= ContentFinder<Texture2D>.Get("UI/Commands/WealthCount", reportFailure: false) ?? BaseContent.BadTex;
      _refrigerationIcon ??= ContentFinder<Texture2D>.Get("UI/Commands/Refrigeration", reportFailure: false) ?? BaseContent.BadTex;
    }

    private static void TryForceWealthRecount(Map? map)
    {
      if (map?.wealthWatcher != null && Current.ProgramState == ProgramState.Playing)
      {
        map.wealthWatcher.ForceRecount(allowDuringInit: false);
      }
    }
  }
}
