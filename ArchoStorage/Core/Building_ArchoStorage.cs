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
  public sealed class Building_ArchoStorage : Building_Storage, IThingHolder, IThingHolderTickable, IThingHolderEvents<Thing>
  {
    private const int PowerEvalIntervalTicks = 120;
    private const int PerishableTickInterval = 250;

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

    private static readonly object AssetLoadLock = new();
    private static volatile bool _assetsLoaded;
    private static Graphic? _offGraphic;
    private static Graphic? _onGraphic;
    private static Texture2D? _checkContentsIcon;
    private static Texture2D? _wealthCountIcon;
    private static Texture2D? _refrigerationIcon;

    // Preserved for legacy save migration and Uninstall/Reinstall (MinifiedThing) stashing.
    private ThingOwner<Thing> _innerContainer;
    private readonly StorageCatalog<Thing> _catalog;
    private readonly RefrigerationController _refrigeration = new();

    private int _wealthCountEnabled = 1;
    private volatile bool _forbidOnRetrieveEnabled = true;
    private int _lastRotProcessedTick;
    private int _reconcilingInternalContainerDepth;
    private int _reconcilingMapCellsDepth;
    private CompPowerTrader? _cachedPowerComp;
    private CompArchoGlower? _cachedGlowerComp;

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

    private bool IsReconcilingMapCells => Volatile.Read(ref _reconcilingMapCellsDepth) > 0;
    private bool IsReconcilingInternalContainer => Volatile.Read(ref _reconcilingInternalContainerDepth) > 0;

    /// <summary>Indexed catalog of all stored items.</summary>
    public StorageCatalog<Thing> Catalog => _catalog;

    /// <summary>True if stored item market value is counted toward colony wealth.</summary>
    public bool WealthCountEnabled
    {
      get => Volatile.Read(ref _wealthCountEnabled) != 0;
      set
      {
        int next = value ? 1 : 0;
        if (Interlocked.Exchange(ref _wealthCountEnabled, next) == next)
        {
          return;
        }

        TryForceWealthRecount(Map);
      }
    }

    /// <summary>True if the user has enabled cryo-stasis refrigeration.</summary>
    public bool RefrigerationSwitchEnabled
    {
      get => _refrigeration.SwitchEnabled;
      set
      {
        if (!_refrigeration.TrySetSwitchEnabled(value, out bool wasRefrigerating))
        {
          return;
        }

        if (wasRefrigerating && !value)
        {
          Volatile.Write(ref _lastRotProcessedTick, Find.TickManager?.TicksGame ?? 0);
        }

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
      if (!ArchoStorageCellLayout.IsStorableCandidate(this, t))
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
        int lastRotTick = Volatile.Read(ref _lastRotProcessedTick);
        if (!RefrigerationSwitchEnabled && lastRotTick > 0 && now > lastRotTick)
        {
          ProcessStashedPerishableDelta(now - lastRotTick);
        }

        Volatile.Write(ref _lastRotProcessedTick, now);
      }

      SynchronizeSpawnedState(map);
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

      SynchronizeSpawnedState(Map);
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

      Volatile.Write(ref _lastRotProcessedTick, Find.TickManager?.TicksGame ?? 0);
      _catalog.ClearAllReservations();
      MapComponent_ArchoStorageRegistry.TryGetExistingForMap(previousMap)?.Unregister(this);

      _refrigeration.IsRefrigerating = false;
      UpdatePowerOutput();

      base.DeSpawn(mode);
      NotifyMapAccountingChanged(previousMap);
    }

    /// <inheritdoc />
    public override void Destroy(DestroyMode mode = DestroyMode.Vanish)
    {
      Map? previousMap = Map;
      bool wasSpawned = Spawned;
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

      MapComponent_ArchoStorageRegistry.TryGetExistingForMap(previousMap)?.Unregister(this);
      base.Destroy(mode);

      // When spawned, base.Destroy invokes DeSpawn which already flushed map accounting.
      if (!wasSpawned)
      {
        NotifyMapAccountingChanged(previousMap);
      }
    }

    /// <inheritdoc />
    public override void Notify_ReceivedThing(Thing newItem)
    {
      base.Notify_ReceivedThing(newItem);

      if (IsReconcilingMapCells || !ArchoStorageCellLayout.IsStorableCandidate(this, newItem))
      {
        return;
      }

      IngestThing(newItem);
    }

    /// <inheritdoc />
    public override void Notify_LostThing(Thing newItem)
    {
      base.Notify_LostThing(newItem);

      if (IsReconcilingMapCells || newItem == null || newItem.def.category != ThingCategory.Item)
      {
        return;
      }

      if (!_catalog.RemoveExactItem(newItem))
      {
        // Item was untracked or cell state drifted; sync from live map cells.
        ReconcileStateFromMapCells(Map);
      }

      RequestDeferredAccounting(Map, ItemWealthEventKind.TransferOrMutate, resourceCountsChanged: true);
    }

    /// <summary>
    /// Integrates <paramref name="newItem"/> onto this storage core's 4 map cells
    /// (distributing stackables up to 4 per-cell objects beyond stackLimit, keeping
    /// distinct attribute groups separate, and hiding visuals/selection).
    /// </summary>
    public void IngestThing(Thing newItem)
    {
      if (!ArchoStorageCellLayout.IsStorableCandidate(this, newItem))
      {
        return;
      }

      Map? map = Map;
      if (!Spawned || map == null)
      {
        StashThingIntoInnerContainer(newItem);
        return;
      }

      using (EnterReconcile(mapCells: true, internalContainer: false))
      {
        if (newItem.holdingOwner != null && !newItem.Spawned)
        {
          newItem.holdingOwner.Remove(newItem);
        }

        ItemGroupKey key = ItemGroupKeyFactory.Create(newItem);
        bool isPerishable = ItemGroupKeyFactory.IsPerishable(newItem);
        ArchoStorageCellLayout.PlaceOrMergeOnCells(this, _catalog, newItem, key, isPerishable, map);
        _catalog.SyncBucketFromLiveItems(key);
      }

      RequestDeferredAccounting(map, ItemWealthEventKind.TransferOrMutate, resourceCountsChanged: true);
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
      using (EnterReconcile(mapCells: true, internalContainer: true))
      {
        extracted = _catalog.Extract(key, requestedQuantity, releaseJobId, allowReserved);
        DetachExtractedThings(extracted);
      }

      RequestDeferredAccounting(Map, ItemWealthEventKind.TransferOrMutate, resourceCountsChanged: true);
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

      ItemGroupKey key = GetOrCreateItemKey(sourceThing);
      IReadOnlyList<Thing> extracted;
      using (EnterReconcile(mapCells: true, internalContainer: true))
      {
        extracted = _catalog.ExtractForTrade(sourceThing, key, requestedQuantity);
        DetachExtractedThings(extracted);
      }

      RequestDeferredAccounting(Map, ItemWealthEventKind.TransferOrMutate, resourceCountsChanged: true);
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

      ItemGroupKey key = GetOrCreateItemKey(sourceThing);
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
      MapComponent_ArchoStorageRegistry? registry = MapComponent_ArchoStorageRegistry.TryGetExistingForMap(map);
      IntVec3 dropAnchor = ArchoStorageCellLayout.FindAdjacentOutsideCell(this, ownRect, map, registry) ?? Position;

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

    /// <summary>
    /// Resolves the cached <see cref="ItemGroupKey"/> for a stored <paramref name="item"/> in O(1),
    /// falling back to <see cref="ItemGroupKeyFactory.Create"/> if not currently indexed.
    /// </summary>
    internal ItemGroupKey GetOrCreateItemKey(Thing item)
    {
      return _catalog.TryGetItemKey(item, out ItemGroupKey key)
        ? key
        : ItemGroupKeyFactory.Create(item);
    }

    /// <inheritdoc />
    public void Notify_ItemAdded(Thing item) => NotifyInternalThingMutated(item);

    /// <inheritdoc />
    public void Notify_ItemRemoved(Thing item) => NotifyInternalThingMutated(item);

    /// <summary>
    /// Synchronizes <see cref="Catalog"/> when an item residing on this building's cells
    /// has its stack count mutated externally (e.g., <see cref="Thing.SplitOff"/> or
    /// <see cref="Thing.TryAbsorbStack"/>).
    /// </summary>
    internal void NotifyMapItemStackMutated(Thing item)
    {
      if (IsReconcilingMapCells || item == null)
      {
        return;
      }

      ItemGroupKey key = GetOrCreateItemKey(item);
      if (!_catalog.SyncBucketFromLiveItems(key))
      {
        ReconcileStateFromMapCells(Map);
      }

      RequestDeferredAccounting(Map, ItemWealthEventKind.TransferOrMutate, resourceCountsChanged: true);
    }

    /// <summary>
    /// Reconciles <see cref="Catalog"/> when external code mutates an item inside
    /// <see cref="_innerContainer"/> while stashed.
    /// </summary>
    internal void NotifyInternalThingMutated(Thing item)
    {
      if (IsReconcilingInternalContainer || IsReconcilingMapCells || item == null)
      {
        return;
      }

      if (Spawned && Map != null)
      {
        NotifyMapItemStackMutated(item);
        return;
      }

      RebuildCatalogFromInnerContainer();
      RequestDeferredAccounting(Map, ItemWealthEventKind.TransferOrMutate, resourceCountsChanged: true);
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

        Volatile.Write(ref _lastRotProcessedTick, now);
      }
    }

    /// <inheritdoc />
    public override void ExposeData()
    {
      base.ExposeData();
      Scribe_Deep.Look(ref _innerContainer, "innerContainer", this);

      bool wealthCount = WealthCountEnabled;
      Scribe_Values.Look(ref wealthCount, "wealthCountEnabled", true);
      Volatile.Write(ref _wealthCountEnabled, wealthCount ? 1 : 0);

      bool refrigSwitch = _refrigeration.SwitchEnabled;
      Scribe_Values.Look(ref refrigSwitch, "refrigerationEnabled", true);
      _refrigeration.SwitchEnabled = refrigSwitch;

      bool isRefrig = _refrigeration.IsRefrigerating;
      Scribe_Values.Look(ref isRefrig, "isRefrigerating", true);
      _refrigeration.IsRefrigerating = isRefrig;

      bool forbidOnRetrieve = _forbidOnRetrieveEnabled;
      Scribe_Values.Look(ref forbidOnRetrieve, "forbidOnRetrieveEnabled", true);
      _forbidOnRetrieveEnabled = forbidOnRetrieve;

      int lastRotTick = Volatile.Read(ref _lastRotProcessedTick);
      Scribe_Values.Look(ref lastRotTick, "lastRotProcessedTick", 0);
      Volatile.Write(ref _lastRotProcessedTick, lastRotTick);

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
      if (WealthCountEnabled)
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
          _refrigeration.GetRequiredWatts().ToString("N0")));
      }
      else
      {
        sb.Append("ArchoStorage_InspectRefrigSuspended".Translate(
          _refrigeration.GetRequiredWatts().ToString("N0")));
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
        icon = TexCommand.ForbidOn
      };
    }

    private void SynchronizeSpawnedState(Map map)
    {
      // Migrate legacy innerContainer items (or restore items stashed during Uninstall) onto the 4 map cells.
      if (_innerContainer.Count > 0)
      {
        DeployInnerContainerToMapCells(map);
      }

      ReconcileStateFromMapCells(map);
      EvaluateRefrigerationAndPower(forceRefreshGraphic: true);
      NotifyMapAccountingChanged(map);
    }

    private void StashThingIntoInnerContainer(Thing newItem)
    {
      if (newItem.ParentHolder == this || _innerContainer.Contains(newItem))
      {
        return;
      }

      if (newItem.Spawned)
      {
        newItem.DeSpawn(DestroyMode.Vanish);
      }
      else if (newItem.holdingOwner != null)
      {
        newItem.holdingOwner.Remove(newItem);
      }

      using (EnterReconcile(mapCells: false, internalContainer: true))
      {
        if (!_innerContainer.TryAdd(newItem, canMergeWithExistingStacks: false))
        {
          return;
        }

        bool absorbed = _catalog.Add(
          newItem,
          ItemGroupKeyFactory.Create(newItem),
          ItemGroupKeyFactory.IsPerishable(newItem));
        if (absorbed && _innerContainer.Contains(newItem))
        {
          _innerContainer.Remove(newItem);
        }
      }
    }

    private void DeployInnerContainerToMapCells(Map map)
    {
      if (_innerContainer.Count == 0 || map == null)
      {
        return;
      }

      using (EnterReconcile(mapCells: true, internalContainer: true))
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
          ArchoStorageCellLayout.PlaceOrMergeOnCells(this, _catalog, item, key, isPerishable, map);
        }
      }
    }

    private void StashMapCellsToInnerContainer(Map map)
    {
      if (map == null)
      {
        return;
      }

      using (EnterReconcile(mapCells: true, internalContainer: true))
      {
        List<Thing> cellItems = ArchoStorageCellLayout.CollectAllItemsOnCells(this, map);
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
    }

    private void ReconcileStateFromMapCells(Map? map)
    {
      if (map == null || !Spawned)
      {
        return;
      }

      using (EnterReconcile(mapCells: true, internalContainer: false))
      {
        ArchoStorageCellLayout.ReconcileStateFromMapCells(this, _catalog, map);
      }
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
      using (EnterReconcile(mapCells: true, internalContainer: true))
      {
        if (map != null)
        {
          List<Thing> cellItems = ArchoStorageCellLayout.CollectAllItemsOnCells(this, map);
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
    }

    private void DropAllStoredItemsClamped(IntVec3 pos, Map map)
    {
      using (EnterReconcile(mapCells: true, internalContainer: true))
      {
        MapComponent_ArchoStorageRegistry? registry = MapComponent_ArchoStorageRegistry.TryGetExistingForMap(map);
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
          DetachExtractedThings(stacks);

          for (int j = 0; j < stacks.Count; j++)
          {
            Thing stack = stacks[j];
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
          if (item.Destroyed || !item.Spawned || item.stackCount <= 0)
          {
            if (_catalog.RemoveExactItem(item, key))
            {
              changed = true;
            }

            continue;
          }

          ItemGroupKey newKey = ItemGroupKeyFactory.Create(item);
          if (!newKey.Equals(key)
            && _catalog.TryReindexItem(
              item,
              key,
              newKey,
              ItemGroupKeyFactory.IsPerishable(item),
              allowMerge: false,
              out _))
          {
            changed = true;
          }
        }
      }

      if (changed)
      {
        RequestDeferredAccounting(Map, ItemWealthEventKind.PerishedOrDestroyed, resourceCountsChanged: true);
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
        ItemGroupKey originalKey = groups[g].Key;
        List<Thing> items = groups[g].Items;
        for (int i = 0; i < items.Count; i++)
        {
          Thing item = items[i];
          ItemGroupKey currentKey = originalKey;
          if (item.Destroyed)
          {
            RemoveSpoiledStashedItem(item);
            continue;
          }

          CompRottable? rot = ItemGroupKeyFactory.TryGetCompOnItemOrInner<CompRottable>(item);
          if (rot != null && rot.Active && rotRate > 0f)
          {
            rot.RotProgress += deltaTicks * rotRate;
            if (item.Destroyed || (rot.Stage == RotStage.Dessicated && rot.PropsRot.rotDestroys))
            {
              RemoveSpoiledStashedItem(item);
              continue;
            }

            currentKey = ReindexStashedItemGroup(item, currentKey);
          }

          CompTemperatureDamaged? tempDmg = ItemGroupKeyFactory.TryGetCompOnItemOrInner<CompTemperatureDamaged>(item);
          if (tempDmg != null)
          {
            int steps = Math.Max(1, Math.Min(24, deltaTicks / PerishableTickInterval));
            for (int s = 0; s < steps && !item.Destroyed; s++)
            {
              tempDmg.CompTickRare();
            }

            if (item.Destroyed)
            {
              RemoveSpoiledStashedItem(item);
            }
            else
            {
              ReindexStashedItemGroup(item, currentKey);
            }
          }
        }
      }
    }

    private void RemoveSpoiledStashedItem(Thing item)
    {
      using (EnterReconcile(mapCells: false, internalContainer: true))
      {
        _catalog.RemoveExactItem(item);
        if (_innerContainer.Contains(item))
        {
          _innerContainer.Remove(item);
        }

        if (!item.Destroyed)
        {
          item.Destroy(DestroyMode.Vanish);
        }
      }
    }

    private ItemGroupKey ReindexStashedItemGroup(Thing item, ItemGroupKey oldKey)
    {
      ItemGroupKey newKey = ItemGroupKeyFactory.Create(item);
      if (newKey.Equals(oldKey))
      {
        return oldKey;
      }

      using (EnterReconcile(mapCells: false, internalContainer: true))
      {
        if (_catalog.TryReindexItem(
          item,
          oldKey,
          newKey,
          ItemGroupKeyFactory.IsPerishable(item),
          allowMerge: true,
          out bool absorbed)
          && absorbed
          && _innerContainer.Contains(item))
        {
          _innerContainer.Remove(item);
        }
      }

      return newKey;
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

    private void OpenSearchWindowForSelection()
    {
      List<Building_ArchoStorage> selectedBuildings =
        ArchoStorageSelectionUtility.CollectSelectedBuildings(this, requireSpawned: true);
      if (selectedBuildings.Count > 0)
      {
        Find.WindowStack.Add(new Dialog_ArchoStorageSearch(selectedBuildings));
      }
    }

    private void EvaluateRefrigerationAndPower(bool forceRefreshGraphic)
    {
      CompPowerTrader? powerComp = GetPowerComp();
      PowerNet? net = powerComp?.PowerNet;
      bool hasNet = net != null;
      bool hasSource = net != null && net.HasActivePowerSource;
      bool compPowerOn = powerComp != null && powerComp.PowerOn;
      float netSurplusWatts = net != null
        ? net.CurrentEnergyGainRate() / CompPower.WattsToWattDaysPerTick
        : 0f;

      bool changed = _refrigeration.Evaluate(
        Spawned,
        hasNet,
        hasSource,
        compPowerOn,
        netSurplusWatts);

      UpdatePowerOutput(powerComp);

      if ((changed || forceRefreshGraphic) && Spawned && Map != null)
      {
        Map.mapDrawer?.MapMeshDirty(Position, MapMeshFlagDefOf.Things);
        GetGlowerComp()?.UpdateLit(Map);
      }
    }

    private void UpdatePowerOutput(CompPowerTrader? powerComp = null)
    {
      powerComp ??= GetPowerComp();
      if (powerComp == null)
      {
        return;
      }

      powerComp.PowerOutput = _refrigeration.GetDesiredPowerOutput();
    }

    private CompPowerTrader? GetPowerComp() => _cachedPowerComp ??= GetComp<CompPowerTrader>();

    private CompArchoGlower? GetGlowerComp() => _cachedGlowerComp ??= GetComp<CompArchoGlower>();

    private ReconcileScope EnterReconcile(bool mapCells, bool internalContainer)
    {
      return new ReconcileScope(this, mapCells, internalContainer);
    }

    private static void EnsureAssetsLoaded()
    {
      if (_assetsLoaded)
      {
        return;
      }

      lock (AssetLoadLock)
      {
        if (_assetsLoaded)
        {
          return;
        }

        _offGraphic ??= GraphicDatabase.Get<Graphic_Multi>(
          "Things/Building/ArchoStorage/ArchoStorage_Off",
          ShaderDatabase.Cutout,
          new Vector2(2f, 2f),
          Color.white);

        _onGraphic ??= GraphicDatabase.Get<Graphic_Multi>(
          "Things/Building/ArchoStorage/ArchoStorage_On",
          ShaderDatabase.Cutout,
          new Vector2(2f, 2f),
          Color.white);

        _checkContentsIcon ??= ContentFinder<Texture2D>.Get("UI/Commands/CheckContents", reportFailure: false) ?? BaseContent.BadTex;
        _wealthCountIcon ??= ContentFinder<Texture2D>.Get("UI/Commands/WealthCount", reportFailure: false) ?? BaseContent.BadTex;
        _refrigerationIcon ??= ContentFinder<Texture2D>.Get("UI/Commands/Refrigeration", reportFailure: false) ?? BaseContent.BadTex;
        _assetsLoaded = true;
      }
    }

    private void RequestDeferredAccounting(
      Map? map,
      ItemWealthEventKind wealthEventKind,
      bool resourceCountsChanged)
    {
      if (map == null)
      {
        return;
      }

      bool requestWealth = MapAccountingCoordinator.ShouldRequestWealthRecount(
        wealthEventKind,
        WealthCountEnabled);
      if (!requestWealth && !resourceCountsChanged)
      {
        return;
      }

      MapComponent_ArchoStorageRegistry.TryGetExistingForMap(map)?.RequestDeferredAccounting(
        requestWealth,
        resourceCountsChanged);
    }

    private static void NotifyMapAccountingChanged(Map? map)
    {
      if (map == null)
      {
        return;
      }

      bool flushedWealth = TryForceWealthRecountCore(map);
      bool flushedResources = false;
      if (map.resourceCounter != null)
      {
        map.resourceCounter.UpdateResourceCounts();
        flushedResources = true;
      }

      if (flushedWealth || flushedResources)
      {
        MapComponent_ArchoStorageRegistry.TryGetExistingForMap(map)?.RecordImmediateAccountingFlush(
          flushedWealth,
          flushedResources);
      }
    }

    private static void TryForceWealthRecount(Map? map)
    {
      if (TryForceWealthRecountCore(map))
      {
        MapComponent_ArchoStorageRegistry.TryGetExistingForMap(map)?.RecordImmediateAccountingFlush(
          wealth: true,
          resourceCounts: false);
      }
    }

    private static bool TryForceWealthRecountCore(Map? map)
    {
      if (map?.wealthWatcher != null && Current.ProgramState == ProgramState.Playing)
      {
        map.wealthWatcher.ForceRecount(allowDuringInit: false);
        return true;
      }

      return false;
    }

    private struct ReconcileScope : IDisposable
    {
      private readonly Building_ArchoStorage _owner;
      private readonly bool _mapCells;
      private readonly bool _internalContainer;
      private bool _disposed;

      public ReconcileScope(Building_ArchoStorage owner, bool mapCells, bool internalContainer)
      {
        _owner = owner;
        _mapCells = mapCells;
        _internalContainer = internalContainer;
        _disposed = false;

        if (_mapCells)
        {
          Interlocked.Increment(ref _owner._reconcilingMapCellsDepth);
        }

        if (_internalContainer)
        {
          Interlocked.Increment(ref _owner._reconcilingInternalContainerDepth);
        }
      }

      public void Dispose()
      {
        if (_disposed)
        {
          return;
        }

        _disposed = true;
        if (_internalContainer)
        {
          Interlocked.Decrement(ref _owner._reconcilingInternalContainerDepth);
        }

        if (_mapCells)
        {
          Interlocked.Decrement(ref _owner._reconcilingMapCellsDepth);
        }
      }
    }
  }
}
