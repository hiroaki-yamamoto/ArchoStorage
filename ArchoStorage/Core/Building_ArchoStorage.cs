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
  /// Ultratech 2x2 storage monolith that absorbs hauled items into an unspawned
  /// <see cref="ThingOwner{T}"/> backed by an O(1)-indexed <see cref="StorageCatalog{TItem}"/>.
  /// Supports unlimited capacity, optional per-item cryo-stasis refrigeration (1 W/item),
  /// toggleable colony wealth contribution, and full Uninstall/Reinstall preservation.
  /// </summary>
  [StaticConstructorOnStartup]
  public sealed class Building_ArchoStorage : Building_Storage, IThingHolder, IThingHolderTickable, IThingHolderEvents<Thing>
  {
    private const int PowerEvalIntervalTicks = 120;
    private const int PerishableTickInterval = 250;

    /// <summary>
    /// Per-cell stack limit exposed to vanilla <see cref="GridsUtility.GetItemStackSpaceLeftFor"/>.
    /// Kept well below <see cref="int.MaxValue"/> so multiplying by large mod stack limits
    /// never overflows 32-bit signed integers, while still allowing unbounded concurrent hauling
    /// because ingested items are immediately despawned from the cell.
    /// </summary>
    internal const int SafeMaxItemsInCell = 256;

    /// <summary>
    /// Reported remaining stack capacity for <see cref="SpaceRemainingFor"/> so external
    /// callers summing or multiplying capacity across cells do not overflow <see cref="int"/>.
    /// </summary>
    internal const int SafeSpaceRemaining = SafeMaxItemsInCell * 4;

    [ThreadStatic]
    private static Thing? _suppressedAutoIngestThing;

    private static Graphic? _offGraphic;
    private static Graphic? _onGraphic;
    private static Texture2D? _checkContentsIcon;
    private static Texture2D? _wealthCountIcon;
    private static Texture2D? _refrigerationIcon;

    private ThingOwner<Thing> _innerContainer;
    private readonly StorageCatalog<Thing> _catalog;
    private readonly RefrigerationController _refrigeration = new();

    private bool _wealthCountEnabled = true;
    private bool _forbidOnRetrieveEnabled = true;
    private int _lastRotProcessedTick;
    private bool _reconcilingInternalContainer;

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

    /// <summary>
    /// Temporarily suppresses automatic ingestion of <paramref name="thing"/> while it is
    /// spawned on the storage tile for immediate pawn pickup in <c>StartCarryThing</c>.
    /// </summary>
    internal static IDisposable SuppressAutoIngest(Thing thing)
    {
      Thing? previous = _suppressedAutoIngestThing;
      _suppressedAutoIngestThing = thing;
      return new AutoIngestSuppressionScope(previous);
    }

    /// <summary>Checks whether <paramref name="t"/> is accepted by this storage core.</summary>
    public new bool Accepts(Thing t)
    {
      if (t == null || t.Destroyed || t == this || t is Building_ArchoStorage)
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
        if (_lastRotProcessedTick > 0 && now > _lastRotProcessedTick)
        {
          ProcessPerishableDelta(now - _lastRotProcessedTick);
        }
        _lastRotProcessedTick = now;
      }

      EvaluateRefrigerationAndPower(forceRefreshGraphic: true);
      TryForceWealthRecount(map);
      map.resourceCounter?.UpdateResourceCounts();
    }

    /// <inheritdoc />
    public override void DeSpawn(DestroyMode mode = DestroyMode.Vanish)
    {
      // Flush any elapsed unrefrigerated rot/melt delta before leaving the map (e.g., Uninstall).
      int now = Find.TickManager?.TicksGame ?? 0;
      if (!IsRefrigerating && _lastRotProcessedTick > 0 && now > _lastRotProcessedTick)
      {
        ProcessPerishableDelta(now - _lastRotProcessedTick);
      }
      _lastRotProcessedTick = now;

      _catalog.ClearAllReservations();
      Map? previousMap = Map;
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
      MapComponent_ArchoStorageRegistry.GetForMap(previousMap)?.Unregister(this);

      if (mode == DestroyMode.Deconstruct)
      {
        // Deconstruction permanently destroys all stored items without dropping them.
        _reconcilingInternalContainer = true;
        try
        {
          _innerContainer.ClearAndDestroyContents(DestroyMode.Vanish);
          _catalog.Clear();
        }
        finally
        {
          _reconcilingInternalContainer = false;
        }
      }
      else if (mode == DestroyMode.KillFinalize && previousMap != null)
      {
        // Forced destruction fallback (e.g., overhead mountain collapse or dev tools);
        // combat/HP destruction cannot occur because the building has no HP attribute.
        DropAllStoredItemsClamped(Position, previousMap);
      }

      base.Destroy(mode);
      TryForceWealthRecount(previousMap);
      previousMap?.resourceCounter?.UpdateResourceCounts();
    }

    /// <inheritdoc />
    public override void Notify_ReceivedThing(Thing newItem)
    {
      if (newItem == null || ReferenceEquals(newItem, _suppressedAutoIngestThing))
      {
        return;
      }

      base.Notify_ReceivedThing(newItem);
      IngestThing(newItem);
    }

    /// <summary>
    /// Absorbs <paramref name="newItem"/> from the map into the hidden internal
    /// container and updates <see cref="Catalog"/>, power demand, and counters in O(1).
    /// </summary>
    public void IngestThing(Thing newItem)
    {
      if (newItem == null
        || newItem.Destroyed
        || newItem is Building_ArchoStorage
        || ReferenceEquals(newItem, _suppressedAutoIngestThing))
      {
        return;
      }

      if (newItem.ParentHolder == this && _innerContainer.Contains(newItem))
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

      ItemGroupKey key = ItemGroupKeyFactory.Create(newItem);
      bool isPerishable = ItemGroupKeyFactory.IsPerishable(newItem);
      bool absorbedIntoExisting = _catalog.Add(newItem, key, isPerishable);

      if (!absorbedIntoExisting && !newItem.Destroyed)
      {
        _reconcilingInternalContainer = true;
        try
        {
          _innerContainer.TryAdd(newItem, canMergeWithExistingStacks: false);
        }
        finally
        {
          _reconcilingInternalContainer = false;
        }
      }

      UpdatePowerOutput();
      Map?.resourceCounter?.UpdateResourceCounts();
    }

    /// <summary>
    /// Extracts up to <paramref name="requestedQuantity"/> units matching <paramref name="key"/>
    /// from internal storage.
    /// </summary>
    public IReadOnlyList<Thing> ExtractItems(
      ItemGroupKey key,
      long requestedQuantity,
      int? releaseJobId = null,
      bool allowReserved = false)
    {
      IReadOnlyList<Thing> extracted;
      _reconcilingInternalContainer = true;
      try
      {
        extracted = _catalog.Extract(key, requestedQuantity, releaseJobId, allowReserved);
        for (int i = 0; i < extracted.Count; i++)
        {
          Thing item = extracted[i];
          if (item.holdingOwner == _innerContainer)
          {
            _innerContainer.Remove(item);
          }
        }
      }
      finally
      {
        _reconcilingInternalContainer = false;
      }

      UpdatePowerOutput();
      Map?.resourceCounter?.UpdateResourceCounts();
      return extracted;
    }

    /// <summary>
    /// Extracts up to <paramref name="requestedQuantity"/> units for trade or orbital
    /// launch consumption in stack-limit-compliant chunks, updating the catalog in O(1)
    /// without a full container rebuild.
    /// </summary>
    internal IReadOnlyList<Thing> ExtractStacksForTrade(Thing sourceThing, int requestedQuantity)
    {
      if (sourceThing == null || requestedQuantity <= 0)
      {
        return Array.Empty<Thing>();
      }

      ItemGroupKey key = ItemGroupKeyFactory.Create(sourceThing);
      IReadOnlyList<Thing> extracted;
      _reconcilingInternalContainer = true;
      try
      {
        extracted = _catalog.ExtractForTrade(sourceThing, key, requestedQuantity);
        for (int i = 0; i < extracted.Count; i++)
        {
          Thing item = extracted[i];
          if (item.holdingOwner == _innerContainer)
          {
            _innerContainer.Remove(item);
          }
        }
      }
      finally
      {
        _reconcilingInternalContainer = false;
      }

      UpdatePowerOutput();
      TryForceWealthRecount(Map);
      Map?.resourceCounter?.UpdateResourceCounts();
      return extracted;
    }

    /// <summary>
    /// Collects stored item instances matching <paramref name="bucketPredicate"/>
    /// across all buckets (emitting all instances for non-stackables, not just 1 representative).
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
    /// Spawns and places extracted stacks around this building, applying the
    /// building's Forbid Switch setting.
    /// </summary>
    public long RetrieveAndSpawn(ItemGroupKey key, long requestedQuantity)
    {
      if (!Spawned || Map == null)
      {
        return 0;
      }

      IReadOnlyList<Thing> extracted = ExtractItems(key, requestedQuantity);
      long totalRetrieved = 0;
      for (int i = 0; i < extracted.Count; i++)
      {
        Thing stack = extracted[i];
        totalRetrieved += stack.stackCount;
        stack.SetForbidden(_forbidOnRetrieveEnabled, warnOnFail: false);
        GenPlace.TryPlaceThing(stack, Position, Map, ThingPlaceMode.Near);
      }

      return totalRetrieved;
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
    /// Reconciles <see cref="Catalog"/> when vanilla or external code directly mutates
    /// an item inside <see cref="_innerContainer"/> (e.g., <see cref="Thing.SplitOff"/>,
    /// direct <see cref="ThingOwner"/> removal, or external insertion during trade/caravan).
    /// </summary>
    internal void NotifyInternalThingMutated(Thing item)
    {
      if (_reconcilingInternalContainer || item == null)
      {
        return;
      }

      // Rebuild from innerContainer in rare external mutation cases to stay 100% consistent.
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
          int delta = _lastRotProcessedTick > 0 ? Math.Max(PerishableTickInterval, now - _lastRotProcessedTick) : PerishableTickInterval;
          ProcessPerishableDelta(delta);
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
        RebuildCatalogFromInnerContainer();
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
      foreach (Gizmo g in base.GetGizmos())
      {
        yield return g;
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

    private void ProcessPerishableDelta(int deltaTicks)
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
            RemoveSpoiledItem(item, key);
            continue;
          }

          CompRottable? rot = item.TryGetComp<CompRottable>();
          if (rot != null && rot.Active && rotRate > 0f)
          {
            RotStage prevStage = rot.Stage;
            rot.RotProgress += deltaTicks * rotRate;
            if (item.Destroyed || (rot.Stage == RotStage.Dessicated && rot.PropsRot.rotDestroys))
            {
              RemoveSpoiledItem(item, key);
              continue;
            }

            if (rot.Stage != prevStage)
            {
              ReindexItemGroup(item, key);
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
              RemoveSpoiledItem(item, key);
            }
          }
        }
      }
    }

    private void RemoveSpoiledItem(Thing item, ItemGroupKey key)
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

      UpdatePowerOutput();
      Map?.resourceCounter?.UpdateResourceCounts();
    }

    private void ReindexItemGroup(Thing item, ItemGroupKey oldKey)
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

      _catalog.RebuildPreservingReservations(entries);
    }

    private void DropAllStoredItemsClamped(IntVec3 pos, Map map)
    {
      _reconcilingInternalContainer = true;
      try
      {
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
            if (stack.holdingOwner == _innerContainer)
            {
              _innerContainer.Remove(stack);
            }
            GenPlace.TryPlaceThing(stack, pos, map, ThingPlaceMode.Near);
          }
        }

        _innerContainer.TryDropAll(pos, map, ThingPlaceMode.Near);
        _catalog.Clear();
      }
      finally
      {
        _reconcilingInternalContainer = false;
      }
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

    private sealed class AutoIngestSuppressionScope : IDisposable
    {
      private readonly Thing? _previous;
      private bool _disposed;

      public AutoIngestSuppressionScope(Thing? previous)
      {
        _previous = previous;
      }

      public void Dispose()
      {
        if (_disposed)
        {
          return;
        }

        _disposed = true;
        _suppressedAutoIngestThing = _previous;
      }
    }
  }
}
