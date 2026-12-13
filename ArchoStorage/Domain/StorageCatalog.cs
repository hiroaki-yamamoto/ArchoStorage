namespace ArchoStorage.Domain
{
  /// <summary>
  /// Abstraction over stored item instances so <see cref="StorageCatalog{TItem}"/>
  /// can operate identically on RimWorld Things in-game and lightweight fakes in unit tests.
  /// </summary>
  /// <typeparam name="TItem">Item entity type.</typeparam>
  public interface IItemAdapter<TItem>
  {
    /// <summary>Gets the current stack count of <paramref name="item"/>.</summary>
    int GetStackCount(TItem item);

    /// <summary>Gets the vanilla max stack limit of <paramref name="item"/>.</summary>
    int GetStackLimit(TItem item);

    /// <summary>Gets the unit market value of a single unit of <paramref name="item"/>.</summary>
    double GetUnitMarketValue(TItem item);

    /// <summary>
    /// Attempts to merge <paramref name="incoming"/> into <paramref name="target"/>
    /// bypassing vanilla stack limits.
    /// </summary>
    /// <returns>True if <paramref name="incoming"/> was fully absorbed into <paramref name="target"/>.</returns>
    bool TryMergeUnlimited(TItem target, TItem incoming);

    /// <summary>
    /// Splits off <paramref name="count"/> units from <paramref name="source"/> into a new item instance.
    /// When <paramref name="count"/> equals the full stack count, returns <paramref name="source"/> directly.
    /// </summary>
    TItem SplitOff(TItem source, int count);
  }

  /// <summary>
  /// Immutable read snapshot of a single grouped entry in <see cref="StorageCatalog{TItem}"/>.
  /// </summary>
  /// <typeparam name="TItem">Item entity type.</typeparam>
  public sealed class StorageBucketSnapshot<TItem>
  {
    /// <summary>
    /// Initializes a new <see cref="StorageBucketSnapshot{TItem}"/>.
    /// </summary>
    public StorageBucketSnapshot(
      ItemGroupKey key,
      TItem representative,
      long totalCount,
      long reservedCount,
      double unitMarketValue,
      int stackLimit,
      bool isPerishable)
    {
      Key = key;
      Representative = representative;
      TotalCount = totalCount;
      ReservedCount = reservedCount;
      UnitMarketValue = unitMarketValue;
      StackLimit = stackLimit;
      IsPerishable = isPerishable;
    }

    /// <summary>Canonical group key.</summary>
    public ItemGroupKey Key { get; }

    /// <summary>Representative item instance for UI rendering and stats.</summary>
    public TItem Representative { get; }

    /// <summary>Total stored unit count across all stacks/instances in the group.</summary>
    public long TotalCount { get; }

    /// <summary>Units currently claimed by active virtual reservations.</summary>
    public long ReservedCount { get; }

    /// <summary>Unreserved units available for retrieval or new jobs.</summary>
    public long AvailableCount => Math.Max(0L, TotalCount - ReservedCount);

    /// <summary>Cached market value per unit.</summary>
    public double UnitMarketValue { get; }

    /// <summary>Total market value of this group.</summary>
    public double TotalMarketValue => UnitMarketValue * TotalCount;

    /// <summary>Vanilla stack limit for this item type.</summary>
    public int StackLimit { get; }

    /// <summary>True if the bucket contains perishable/meltable items.</summary>
    public bool IsPerishable { get; }
  }

  /// <summary>
  /// Immutable read snapshot of a bucket along with its backing item instances.
  /// </summary>
  /// <typeparam name="TItem">Item entity type.</typeparam>
  public sealed class StorageBucketItems<TItem>
  {
    /// <summary>
    /// Initializes a new <see cref="StorageBucketItems{TItem}"/>.
    /// </summary>
    public StorageBucketItems(
      ItemGroupKey key,
      TItem representative,
      long totalCount,
      long availableCount,
      int stackLimit,
      IReadOnlyList<TItem> items)
    {
      Key = key;
      Representative = representative;
      TotalCount = totalCount;
      AvailableCount = availableCount;
      StackLimit = stackLimit;
      Items = items;
    }

    /// <summary>Canonical group key.</summary>
    public ItemGroupKey Key { get; }

    /// <summary>Representative item instance for group-level filtering.</summary>
    public TItem Representative { get; }

    /// <summary>Total unit count in the group.</summary>
    public long TotalCount { get; }

    /// <summary>Unreserved unit count available.</summary>
    public long AvailableCount { get; }

    /// <summary>Vanilla stack limit for this item type.</summary>
    public int StackLimit { get; }

    /// <summary>Snapshot list of backing item instances.</summary>
    public IReadOnlyList<TItem> Items { get; }
  }

  /// <summary>
  /// Thread-safe, O(1)-indexed catalog of stored items supporting unlimited
  /// capacity, virtual stack merging for stackables, O(1) cached item count and
  /// market value totals, perishable-only tracking, and virtual job reservations.
  /// </summary>
  /// <typeparam name="TItem">Item entity type.</typeparam>
  public sealed class StorageCatalog<TItem> where TItem : notnull
  {
    private sealed class Bucket
    {
      public Bucket(ItemGroupKey key, double unitMarketValue, int stackLimit, bool isPerishable)
      {
        Key = key;
        UnitMarketValue = unitMarketValue;
        StackLimit = Math.Max(1, stackLimit);
        IsPerishable = isPerishable;
      }

      private HashSet<int>? _reservedJobIds;

      public ItemGroupKey Key { get; }
      public List<TItem> Items { get; } = new();
      public List<int> TrackedCounts { get; } = new();
      public Dictionary<TItem, int> ItemIndices { get; } = new();
      public HashSet<int>? ReservedJobIds => _reservedJobIds;
      public bool HasReservedJobs => _reservedJobIds != null && _reservedJobIds.Count > 0;
      public long TotalCount { get; set; }
      public long ReservedCount { get; set; }
      public double UnitMarketValue { get; set; }
      public int StackLimit { get; }
      public bool IsPerishable { get; }
      public long AvailableCount => Math.Max(0L, TotalCount - ReservedCount);

      public void AddReservedJobId(int jobId)
      {
        _reservedJobIds ??= new HashSet<int>();
        _reservedJobIds.Add(jobId);
      }

      public void RemoveReservedJobId(int jobId)
      {
        _reservedJobIds?.Remove(jobId);
      }

      public void ClearReservedJobIds()
      {
        _reservedJobIds?.Clear();
      }

      public bool ContainsItem(TItem item) => ItemIndices.ContainsKey(item);

      public int IndexOfItem(TItem item) => ItemIndices.TryGetValue(item, out int index) ? index : -1;

      public void AddItem(TItem item, int trackedCount)
      {
        int index = Items.Count;
        Items.Add(item);
        TrackedCounts.Add(trackedCount);
        ItemIndices[item] = index;
      }

      /// <summary>
      /// Removes the item at <paramref name="index"/> in O(1) using swap-with-last,
      /// preserving front indices whenever removing from the tail.
      /// </summary>
      public void RemoveItemAt(int index)
      {
        int lastIndex = Items.Count - 1;
        TItem removed = Items[index];
        if (index != lastIndex)
        {
          TItem moved = Items[lastIndex];
          Items[index] = moved;
          TrackedCounts[index] = TrackedCounts[lastIndex];
          ItemIndices[moved] = index;
        }

        Items.RemoveAt(lastIndex);
        TrackedCounts.RemoveAt(lastIndex);
        if (ItemIndices.TryGetValue(removed, out int recordedIndex) && recordedIndex == index)
        {
          ItemIndices.Remove(removed);
        }
      }
    }

    private readonly record struct ReservationKey(int JobId, ItemGroupKey ItemKey);

    private readonly IItemAdapter<TItem> _adapter;
    private readonly object _syncRoot = new();
    private readonly Dictionary<ItemGroupKey, Bucket> _buckets = new();
    private readonly Dictionary<TItem, ItemGroupKey> _itemKeys = new();
    private readonly Dictionary<string, HashSet<ItemGroupKey>> _keysByDef =
      new(StringComparer.Ordinal);
    private readonly HashSet<ItemGroupKey> _perishableKeys = new();
    private readonly Dictionary<ReservationKey, VirtualReservation> _reservations = new();
    private readonly Dictionary<int, HashSet<ItemGroupKey>> _reservationKeysByJob = new();

    private long _totalItemCount;
    private double _totalMarketValue;
    private long _totalMarketValueBits;
    private volatile int _distinctGroupCount;
    private volatile int _perishableGroupCount;
    private volatile int _activeReservationCount;
    private long _version;
    private long _structureVersion;

    /// <summary>
    /// Initializes a new <see cref="StorageCatalog{TItem}"/>.
    /// </summary>
    /// <param name="adapter">Adapter mediating stack count, market value, merging, and splitting.</param>
    public StorageCatalog(IItemAdapter<TItem> adapter)
    {
      _adapter = adapter ?? throw new ArgumentNullException(nameof(adapter));
    }

    /// <summary>Lock-free total stored item units across all groups in O(1).</summary>
    public long TotalItemCount => Interlocked.Read(ref _totalItemCount);

    /// <summary>Lock-free total cached market value across all stored items in O(1).</summary>
    public double TotalMarketValue =>
      BitConverter.Int64BitsToDouble(Interlocked.Read(ref _totalMarketValueBits));

    /// <summary>Lock-free count of distinct item attribute groups in O(1).</summary>
    public int DistinctGroupCount => _distinctGroupCount;

    /// <summary>Lock-free count of distinct perishable groups in O(1).</summary>
    public int PerishableGroupCount => _perishableGroupCount;

    /// <summary>Lock-free check indicating whether any virtual job reservations are active.</summary>
    public bool HasActiveReservations => _activeReservationCount > 0;

    /// <summary>
    /// Lock-free monotonically increasing version incremented whenever catalog items,
    /// counts, market values, or reservations mutate.
    /// </summary>
    public long Version => Interlocked.Read(ref _version);

    /// <summary>
    /// Lock-free monotonically increasing version incremented when buckets are added or removed,
    /// or when a bucket's representative item instance changes.
    /// </summary>
    public long StructureVersion => Interlocked.Read(ref _structureVersion);

    /// <summary>
    /// Attempts to look up the canonical <see cref="ItemGroupKey"/> currently associated
    /// with <paramref name="item"/> in O(1) without recomputing item attributes.
    /// </summary>
    public bool TryGetItemKey(TItem item, out ItemGroupKey key)
    {
      if (item is null)
      {
        key = default;
        return false;
      }

      lock (_syncRoot)
      {
        return _itemKeys.TryGetValue(item, out key);
      }
    }

    /// <summary>
    /// Adds an item to the catalog, virtually merging stackable items into an
    /// existing bucket entry when possible.
    /// </summary>
    /// <param name="item">Item instance to store.</param>
    /// <param name="key">Canonical group key for <paramref name="item"/>.</param>
    /// <param name="isPerishable">True if item can rot or melt.</param>
    /// <returns>True if <paramref name="item"/> was absorbed into an existing stack instance; false if stored as a distinct reference.</returns>
    public bool Add(TItem item, ItemGroupKey key, bool isPerishable)
    {
      if (item is null)
      {
        throw new ArgumentNullException(nameof(item));
      }

      int count = _adapter.GetStackCount(item);
      if (count <= 0)
      {
        return false;
      }

      double unitValue = _adapter.GetUnitMarketValue(item);
      int stackLimit = _adapter.GetStackLimit(item);

      lock (_syncRoot)
      {
        if (_itemKeys.TryGetValue(item, out ItemGroupKey existingKey))
        {
          if (existingKey.Equals(key))
          {
            return false;
          }

          ReindexItemUnlocked(item, existingKey, key, isPerishable, count, unitValue, stackLimit, allowMerge: true, out bool absorbedOnReindex);
          return absorbedOnReindex;
        }

        return AddUnlocked(item, key, isPerishable, count, unitValue, stackLimit, allowMerge: true);
      }
    }

    /// <summary>
    /// Registers an already-placed live item instance on the map without attempting to
    /// merge it into another stack, preserving distinct per-cell objects (e.g., 4 stacks on 2x2 cells).
    /// Returns false if the exact instance is already registered in this bucket.
    /// </summary>
    public bool RegisterPlacedItem(TItem item, ItemGroupKey key, bool isPerishable)
    {
      if (item is null)
      {
        throw new ArgumentNullException(nameof(item));
      }

      int count = _adapter.GetStackCount(item);
      if (count <= 0)
      {
        return false;
      }

      double unitValue = _adapter.GetUnitMarketValue(item);
      int stackLimit = _adapter.GetStackLimit(item);

      lock (_syncRoot)
      {
        if (_itemKeys.TryGetValue(item, out ItemGroupKey existingKey))
        {
          if (existingKey.Equals(key))
          {
            return false;
          }

          return ReindexItemUnlocked(item, existingKey, key, isPerishable, count, unitValue, stackLimit, allowMerge: false, out _);
        }

        AddUnlocked(item, key, isPerishable, count, unitValue, stackLimit, allowMerge: false);
        return true;
      }
    }

    /// <summary>
    /// Attempts to copy all backing item references for <paramref name="key"/> into
    /// <paramref name="destination"/> without heap allocation.
    /// </summary>
    /// <param name="key">Target group key.</param>
    /// <param name="destination">Caller-provided span receiving backing items.</param>
    /// <param name="copiedCount">Number of item references written when returning <c>true</c>.</param>
    /// <returns>
    /// <c>true</c> if all items in the bucket fit in <paramref name="destination"/> (including when the bucket is empty);
    /// <c>false</c> if the bucket holds more items than <paramref name="destination"/> can accommodate.
    /// </returns>
    public bool TryCopyBucketItems(ItemGroupKey key, Span<TItem> destination, out int copiedCount)
    {
      lock (_syncRoot)
      {
        if (!_buckets.TryGetValue(key, out Bucket? bucket) || bucket.Items.Count == 0)
        {
          copiedCount = 0;
          return true;
        }

        if (bucket.Items.Count > destination.Length)
        {
          copiedCount = 0;
          return false;
        }

        for (int i = 0; i < bucket.Items.Count; i++)
        {
          destination[i] = bucket.Items[i];
        }

        copiedCount = bucket.Items.Count;
        return true;
      }
    }

    /// <summary>
    /// Returns a snapshot copy of all item instances currently in the bucket for <paramref name="key"/>.
    /// </summary>
    public IReadOnlyList<TItem> GetBucketItems(ItemGroupKey key)
    {
      lock (_syncRoot)
      {
        if (!_buckets.TryGetValue(key, out Bucket? bucket) || bucket.Items.Count == 0)
        {
          return Array.Empty<TItem>();
        }

        return new List<TItem>(bucket.Items);
      }
    }

    /// <summary>
    /// Attempts to place a virtual reservation on <paramref name="quantity"/> units
    /// of <paramref name="key"/> for <paramref name="jobId"/>.
    /// </summary>
    public bool TryReserve(int jobId, string pawnId, ItemGroupKey key, long quantity)
    {
      if (quantity <= 0)
      {
        return false;
      }

      lock (_syncRoot)
      {
        if (!_buckets.TryGetValue(key, out Bucket? bucket))
        {
          return false;
        }

        var resKey = new ReservationKey(jobId, key);
        if (_reservations.TryGetValue(resKey, out VirtualReservation existing))
        {
          if (existing.Quantity >= quantity)
          {
            return true;
          }

          long delta = quantity - existing.Quantity;
          if (bucket.AvailableCount < delta)
          {
            return false;
          }

          _reservations[resKey] = new VirtualReservation(jobId, pawnId, key, quantity);
          bucket.ReservedCount += delta;
          MarkModifiedUnlocked(structureChanged: false);
          return true;
        }

        if (bucket.AvailableCount < quantity)
        {
          return false;
        }

        var reservation = new VirtualReservation(jobId, pawnId, key, quantity);
        _reservations.Add(resKey, reservation);
        _activeReservationCount = _reservations.Count;
        if (!_reservationKeysByJob.TryGetValue(jobId, out HashSet<ItemGroupKey>? jobKeys))
        {
          jobKeys = new HashSet<ItemGroupKey>();
          _reservationKeysByJob.Add(jobId, jobKeys);
        }

        jobKeys.Add(key);
        bucket.AddReservedJobId(jobId);
        bucket.ReservedCount += quantity;
        MarkModifiedUnlocked(structureChanged: false);
        return true;
      }
    }

    /// <summary>
    /// Releases a single active virtual reservation for <paramref name="jobId"/> on
    /// <paramref name="key"/> without disturbing reservations held by <paramref name="jobId"/>
    /// on other keys. Uses a lock-free O(1) fast path when no reservations are active.
    /// </summary>
    /// <param name="jobId">Job load ID owning the reservation.</param>
    /// <param name="key">Specific item group key to release.</param>
    /// <returns>The quantity released, or 0 if no matching reservation existed.</returns>
    public long ReleaseReservation(int jobId, ItemGroupKey key)
    {
      if (_activeReservationCount == 0)
      {
        return 0;
      }

      lock (_syncRoot)
      {
        long released = ReleaseReservationForKeyUnlocked(jobId, key, out bool removed);
        if (removed)
        {
          MarkModifiedUnlocked(structureChanged: false);
        }

        return released;
      }
    }

    /// <summary>
    /// Releases any active virtual reservations associated with <paramref name="jobId"/>.
    /// Uses a lock-free O(1) fast path when no reservations are active.
    /// </summary>
    /// <returns>The quantity released, or 0 if no reservation existed.</returns>
    public long ReleaseReservation(int jobId)
    {
      if (_activeReservationCount == 0)
      {
        return 0;
      }

      lock (_syncRoot)
      {
        if (!_reservationKeysByJob.Remove(jobId, out HashSet<ItemGroupKey>? jobKeys))
        {
          return 0;
        }

        long released = 0;
        foreach (ItemGroupKey key in jobKeys)
        {
          if (_reservations.Remove(new ReservationKey(jobId, key), out VirtualReservation reservation))
          {
            released += reservation.Quantity;
            if (_buckets.TryGetValue(reservation.Key, out Bucket? bucket))
            {
              bucket.RemoveReservedJobId(jobId);
              bucket.ReservedCount = Math.Max(0L, bucket.ReservedCount - reservation.Quantity);
            }
          }
        }

        _activeReservationCount = _reservations.Count;
        if (released > 0 || jobKeys.Count > 0)
        {
          MarkModifiedUnlocked(structureChanged: false);
        }

        return released;
      }
    }

    /// <summary>
    /// Returns the unreserved unit count for a specific <paramref name="key"/> in O(1) with zero allocations.
    /// </summary>
    public long GetAvailableCount(ItemGroupKey key)
    {
      lock (_syncRoot)
      {
        return _buckets.TryGetValue(key, out Bucket? bucket) ? bucket.AvailableCount : 0L;
      }
    }

    /// <summary>
    /// Atomically returns the unit count available to <paramref name="jobId"/> for <paramref name="key"/>,
    /// combining unreserved stock with any quantity already reserved by <paramref name="jobId"/> under a single lock.
    /// </summary>
    /// <param name="key">Target group key.</param>
    /// <param name="jobId">Optional job load ID whose existing reservation should be treated as available to itself.</param>
    /// <returns>Available unit count for the querying job.</returns>
    public long GetAvailableCountForJob(ItemGroupKey key, int? jobId)
    {
      lock (_syncRoot)
      {
        if (!_buckets.TryGetValue(key, out Bucket? bucket))
        {
          return 0L;
        }

        long available = bucket.AvailableCount;
        if (jobId.HasValue
          && _reservations.TryGetValue(new ReservationKey(jobId.Value, key), out VirtualReservation existing))
        {
          available += existing.Quantity;
        }

        return available;
      }
    }

    /// <summary>
    /// Returns the number of units in a physical stack of size <paramref name="targetStackCount"/>
    /// that can be reserved by <paramref name="jobId"/> for <paramref name="key"/>, treating
    /// <paramref name="jobId"/>'s own existing reservation as available and clamping to <paramref name="targetStackCount"/>.
    /// </summary>
    /// <param name="key">Target group key.</param>
    /// <param name="jobId">Optional job load ID whose existing reservation should be treated as available to itself.</param>
    /// <param name="targetStackCount">Physical stack count of the targeted item stack.</param>
    /// <returns>Reservable stack count in <c>[0, targetStackCount]</c>.</returns>
    public int GetReservableStackCountForJob(ItemGroupKey key, int? jobId, int targetStackCount)
    {
      if (targetStackCount <= 0)
      {
        return 0;
      }

      long available = GetAvailableCountForJob(key, jobId);
      if (available <= 0)
      {
        return 0;
      }

      long clamped = Math.Min(available, targetStackCount);
      return clamped > int.MaxValue ? int.MaxValue : (int)clamped;
    }

    /// <summary>
    /// Returns the quantity currently reserved by <paramref name="jobId"/> for <paramref name="key"/>.
    /// </summary>
    public long GetReservedQuantity(int jobId, ItemGroupKey key)
    {
      if (_activeReservationCount == 0)
      {
        return 0L;
      }

      lock (_syncRoot)
      {
        return _reservations.TryGetValue(new ReservationKey(jobId, key), out VirtualReservation reservation)
          ? reservation.Quantity
          : 0L;
      }
    }

    /// <summary>
    /// Returns true if <paramref name="pawnId"/> holds an active virtual reservation for
    /// <paramref name="key"/> (optionally filtered to <paramref name="jobId"/>).
    /// </summary>
    public bool HasReservation(string pawnId, ItemGroupKey key, int? jobId = null)
    {
      if (string.IsNullOrEmpty(pawnId) || _activeReservationCount == 0)
      {
        return false;
      }

      lock (_syncRoot)
      {
        if (jobId.HasValue)
        {
          return _reservations.TryGetValue(new ReservationKey(jobId.Value, key), out VirtualReservation reservation)
            && string.Equals(reservation.PawnId, pawnId, StringComparison.Ordinal);
        }

        if (!_buckets.TryGetValue(key, out Bucket? bucket) || !bucket.HasReservedJobs)
        {
          return false;
        }

        foreach (int reservedJobId in bucket.ReservedJobIds!)
        {
          if (_reservations.TryGetValue(new ReservationKey(reservedJobId, key), out VirtualReservation reservation)
            && string.Equals(reservation.PawnId, pawnId, StringComparison.Ordinal))
          {
            return true;
          }
        }

        return false;
      }
    }

    /// <summary>
    /// Rebuilds all item buckets from <paramref name="items"/> while preserving valid
    /// active virtual reservations (clamping or removing any whose backing items shrank or vanished).
    /// </summary>
    public void RebuildPreservingReservations(
      IEnumerable<(TItem Item, ItemGroupKey Key, bool IsPerishable)> items,
      bool allowMerge = true)
    {
      if (items is null)
      {
        throw new ArgumentNullException(nameof(items));
      }

      lock (_syncRoot)
      {
        _buckets.Clear();
        _itemKeys.Clear();
        _keysByDef.Clear();
        _perishableKeys.Clear();

        long rebuiltTotalCount = 0L;
        double rebuiltTotalMarketValue = 0d;

        foreach ((TItem item, ItemGroupKey key, bool isPerishable) in items)
        {
          if (item is null || _itemKeys.ContainsKey(item))
          {
            continue;
          }

          int count = _adapter.GetStackCount(item);
          if (count <= 0)
          {
            continue;
          }

          double unitValue = _adapter.GetUnitMarketValue(item);
          int stackLimit = _adapter.GetStackLimit(item);
          Bucket bucket = GetOrCreateBucketUnlocked(key, unitValue, stackLimit, isPerishable, out _);
          InsertOrMergeIntoBucketUnlocked(bucket, key, item, count, allowMerge);
          bucket.TotalCount += count;
          rebuiltTotalCount += count;
          rebuiltTotalMarketValue += bucket.UnitMarketValue * count;
        }

        SetTotalsUnlocked(rebuiltTotalCount, rebuiltTotalMarketValue);
        SyncGroupCountsUnlocked();

        if (_reservations.Count > 0)
        {
          var keys = new List<ReservationKey>(_reservations.Keys);
          for (int i = 0; i < keys.Count; i++)
          {
            ReservationKey resKey = keys[i];
            VirtualReservation reservation = _reservations[resKey];
            if (!_buckets.TryGetValue(resKey.ItemKey, out Bucket? bucket) || bucket.AvailableCount <= 0)
            {
              RemoveReservationInternal(resKey);
              continue;
            }

            if (reservation.Quantity > bucket.AvailableCount)
            {
              long clamped = bucket.AvailableCount;
              _reservations[resKey] = new VirtualReservation(resKey.JobId, reservation.PawnId, resKey.ItemKey, clamped);
              bucket.AddReservedJobId(resKey.JobId);
              bucket.ReservedCount += clamped;
            }
            else
            {
              bucket.AddReservedJobId(resKey.JobId);
              bucket.ReservedCount += reservation.Quantity;
            }
          }
        }

        MarkModifiedUnlocked(structureChanged: true);
      }
    }

    /// <summary>
    /// Extracts up to <paramref name="requestedQuantity"/> units from <paramref name="key"/>,
    /// splitting stacks cleanly so each returned item obeys its vanilla stack limit.
    /// </summary>
    /// <param name="key">Target group key.</param>
    /// <param name="requestedQuantity">Maximum units to extract.</param>
    /// <param name="releaseJobId">Optional job ID whose virtual reservation should be released first.</param>
    /// <param name="allowReserved">Whether unreserved-check is bypassed when extracting.</param>
    /// <returns>List of extracted item stacks ready to place on the map or give to a pawn.</returns>
    public IReadOnlyList<TItem> Extract(
      ItemGroupKey key,
      long requestedQuantity,
      int? releaseJobId = null,
      bool allowReserved = false)
    {
      if (requestedQuantity <= 0)
      {
        return Array.Empty<TItem>();
      }

      lock (_syncRoot)
      {
        bool reservationChanged = false;
        if (releaseJobId.HasValue)
        {
          ReleaseReservationForKeyUnlocked(releaseJobId.Value, key, out reservationChanged);
        }

        if (!_buckets.TryGetValue(key, out Bucket? bucket) || bucket.TotalCount <= 0)
        {
          if (reservationChanged)
          {
            MarkModifiedUnlocked(structureChanged: false);
          }

          return Array.Empty<TItem>();
        }

        long maxExtractable = allowReserved ? bucket.TotalCount : bucket.AvailableCount;
        long remaining = Math.Min(requestedQuantity, maxExtractable);
        if (remaining <= 0)
        {
          if (reservationChanged)
          {
            MarkModifiedUnlocked(structureChanged: false);
          }

          return Array.Empty<TItem>();
        }

        return ExtractFromBucketUnlocked(key, bucket, remaining, preferredItem: default, hasPreferred: false, reservationChanged);
      }
    }

    /// <summary>
    /// Extracts up to <paramref name="requestedQuantity"/> units for trade or caravan
    /// transfer, preferring <paramref name="preferredItem"/> if still present in the bucket
    /// and splitting stacks to obey the vanilla stack limit.
    /// </summary>
    public IReadOnlyList<TItem> ExtractForTrade(
      TItem? preferredItem,
      ItemGroupKey key,
      long requestedQuantity)
    {
      if (requestedQuantity <= 0)
      {
        return Array.Empty<TItem>();
      }

      lock (_syncRoot)
      {
        if (!_buckets.TryGetValue(key, out Bucket? bucket) || bucket.TotalCount <= 0)
        {
          return Array.Empty<TItem>();
        }

        long remaining = Math.Min(requestedQuantity, bucket.TotalCount);
        if (remaining <= 0)
        {
          return Array.Empty<TItem>();
        }

        return ExtractFromBucketUnlocked(
          key,
          bucket,
          remaining,
          preferredItem,
          hasPreferred: preferredItem is not null,
          reservationChanged: false);
      }
    }

    /// <summary>
    /// Removes a specific item instance directly in O(1) using its cached reverse-index key.
    /// </summary>
    public bool RemoveExactItem(TItem item)
    {
      if (item is null)
      {
        return false;
      }

      lock (_syncRoot)
      {
        return _itemKeys.TryGetValue(item, out ItemGroupKey key) && RemoveExactItemUnlocked(item, key);
      }
    }

    /// <summary>
    /// Removes a specific item instance directly in O(1) (e.g., if spoiled or destroyed internally).
    /// </summary>
    public bool RemoveExactItem(TItem item, ItemGroupKey key)
    {
      if (item is null)
      {
        return false;
      }

      lock (_syncRoot)
      {
        return RemoveExactItemUnlocked(item, key);
      }
    }

    /// <summary>
    /// Atomically moves <paramref name="item"/> from <paramref name="expectedOldKey"/> to
    /// <paramref name="newKey"/> under a single lock so concurrent readers never observe
    /// a transient disappearance window between removal and re-insertion.
    /// </summary>
    /// <param name="item">Live item instance whose grouping attributes changed.</param>
    /// <param name="expectedOldKey">Bucket key the item is expected to belong to.</param>
    /// <param name="newKey">New canonical bucket key.</param>
    /// <param name="isPerishable">Whether the item requires perishable tracking under <paramref name="newKey"/>.</param>
    /// <param name="allowMerge">True to allow merging stackables into an existing target bucket stack.</param>
    /// <param name="absorbed">Set to true if <paramref name="item"/> was absorbed into another stack in the new bucket.</param>
    /// <returns>True if the item was found under <paramref name="expectedOldKey"/> and moved; otherwise false.</returns>
    public bool TryReindexItem(
      TItem item,
      ItemGroupKey expectedOldKey,
      ItemGroupKey newKey,
      bool isPerishable,
      bool allowMerge,
      out bool absorbed)
    {
      absorbed = false;
      if (item is null || expectedOldKey.Equals(newKey))
      {
        return false;
      }

      int count = _adapter.GetStackCount(item);
      if (count <= 0)
      {
        return false;
      }

      double unitValue = _adapter.GetUnitMarketValue(item);
      int stackLimit = _adapter.GetStackLimit(item);

      lock (_syncRoot)
      {
        if (!_itemKeys.TryGetValue(item, out ItemGroupKey currentKey) || !currentKey.Equals(expectedOldKey))
        {
          return false;
        }

        return ReindexItemUnlocked(item, expectedOldKey, newKey, isPerishable, count, unitValue, stackLimit, allowMerge, out absorbed);
      }
    }

    private bool ReindexItemUnlocked(
      TItem item,
      ItemGroupKey oldKey,
      ItemGroupKey newKey,
      bool isPerishable,
      int count,
      double unitValue,
      int stackLimit,
      bool allowMerge,
      out bool absorbed)
    {
      absorbed = false;
      if (!_buckets.TryGetValue(oldKey, out Bucket? oldBucket))
      {
        return false;
      }

      int idx = oldBucket.IndexOfItem(item);
      if (idx < 0)
      {
        return false;
      }

      bool oldHadRep = oldBucket.Items.Count > 0;
      TItem oldPrevRep = oldHadRep ? oldBucket.Items[0] : default!;
      int oldTrackedCount = oldBucket.TrackedCounts[idx];
      long removedFromOld = Math.Min(oldBucket.TotalCount, oldTrackedCount);
      double oldValueDelta = oldBucket.UnitMarketValue * removedFromOld;

      // Remove from old bucket first without publishing transient zero totals.
      oldBucket.RemoveItemAt(idx);
      _itemKeys.Remove(item);
      oldBucket.TotalCount -= removedFromOld;

      // Ensure destination bucket exists before finalizing old bucket so _buckets never dips to 0.
      Bucket newBucket = GetOrCreateBucketUnlocked(newKey, unitValue, stackLimit, isPerishable, out bool createdBucket);
      absorbed = InsertOrMergeIntoBucketUnlocked(newBucket, newKey, item, count, allowMerge);
      newBucket.TotalCount += count;

      FinalizeBucketMutationUnlocked(oldKey, oldBucket);
      SyncGroupCountsUnlocked();

      double newValueDelta = newBucket.UnitMarketValue * count;
      SetTotalsUnlocked(
        Math.Max(0L, _totalItemCount - removedFromOld + count),
        Math.Max(0d, _totalMarketValue - oldValueDelta + newValueDelta));

      bool oldStructureChanged = IsBucketStructureChangedUnlocked(oldKey, oldHadRep, oldPrevRep);
      MarkModifiedUnlocked(structureChanged: createdBucket || oldStructureChanged);
      return true;
    }

    private bool RemoveExactItemUnlocked(TItem item, ItemGroupKey key)
    {
      if (!_buckets.TryGetValue(key, out Bucket? bucket))
      {
        return false;
      }

      int idx = bucket.IndexOfItem(item);
      if (idx < 0)
      {
        return false;
      }

      bool hadRep = bucket.Items.Count > 0;
      TItem prevRep = hadRep ? bucket.Items[0] : default!;
      int trackedCount = bucket.TrackedCounts[idx];
      long removedCount = Math.Min(bucket.TotalCount, trackedCount);
      bucket.RemoveItemAt(idx);
      _itemKeys.Remove(item);
      bucket.TotalCount -= removedCount;
      SetTotalsUnlocked(
        Math.Max(0L, _totalItemCount - removedCount),
        Math.Max(0d, _totalMarketValue - (bucket.UnitMarketValue * removedCount)));

      FinalizeBucketMutationUnlocked(key, bucket);
      MarkModifiedAfterBucketMutationUnlocked(key, hadRep, prevRep);
      return true;
    }

    /// <summary>
    /// Recomputes a bucket's total count and market value from its live backing items
    /// (O(1) for stackable buckets of up to 4 cell stacks) and clamps reservations if needed.
    /// </summary>
    public bool SyncBucketFromLiveItems(ItemGroupKey key)
    {
      lock (_syncRoot)
      {
        if (!_buckets.TryGetValue(key, out Bucket? bucket))
        {
          return false;
        }

        bool hadRep = bucket.Items.Count > 0;
        TItem prevRep = hadRep ? bucket.Items[0] : default!;
        long prevTotal = bucket.TotalCount;
        long newTotal = 0;
        bool removedAny = false;
        for (int i = bucket.Items.Count - 1; i >= 0; i--)
        {
          TItem item = bucket.Items[i];
          int c = _adapter.GetStackCount(item);
          if (c <= 0)
          {
            bucket.RemoveItemAt(i);
            _itemKeys.Remove(item);
            removedAny = true;
          }
          else
          {
            bucket.TrackedCounts[i] = c;
            newTotal += c;
          }
        }

        long delta = newTotal - prevTotal;
        bucket.TotalCount = newTotal;
        SetTotalsUnlocked(
          Math.Max(0L, _totalItemCount + delta),
          Math.Max(0d, _totalMarketValue + (bucket.UnitMarketValue * delta)));

        bool willClamp = bucket.ReservedCount > bucket.TotalCount;
        FinalizeBucketMutationUnlocked(key, bucket);
        bool structureChanged = IsBucketStructureChangedUnlocked(key, hadRep, prevRep);
        if (structureChanged || removedAny || delta != 0 || willClamp)
        {
          MarkModifiedUnlocked(structureChanged);
        }

        return true;
      }
    }

    /// <summary>
    /// Splits <paramref name="totalCount"/> evenly into at most <paramref name="slotCount"/>
    /// positive stack amounts (e.g. for distributing a stack across 2x2 storage cells).
    /// </summary>
    public static int[] ComputeEvenCellCounts(long totalCount, int slotCount = 4)
    {
      if (totalCount <= 0 || slotCount <= 0)
      {
        return Array.Empty<int>();
      }

      int activeSlots = (int)Math.Min(totalCount, slotCount);
      var result = new int[activeSlots];
      FillEvenCellCounts(totalCount, result);
      return result;
    }

    /// <summary>
    /// Allocation-free variant of <see cref="ComputeEvenCellCounts"/> writing up to
    /// <paramref name="destination"/>.Length evenly balanced stack counts into <paramref name="destination"/>.
    /// </summary>
    /// <param name="totalCount">Total item count to partition.</param>
    /// <param name="destination">Target span whose length caps the maximum number of slots.</param>
    /// <returns>Number of positive stack counts written into <paramref name="destination"/>.</returns>
    public static int FillEvenCellCounts(long totalCount, Span<int> destination)
    {
      if (totalCount <= 0 || destination.IsEmpty)
      {
        return 0;
      }

      int activeSlots = (int)Math.Min(totalCount, destination.Length);
      long baseAmt = totalCount / activeSlots;
      long remainder = totalCount % activeSlots;
      for (int i = 0; i < activeSlots; i++)
      {
        long part = baseAmt + (i < remainder ? 1 : 0);
        destination[i] = part > int.MaxValue ? int.MaxValue : (int)part;
      }

      return activeSlots;
    }

    /// <summary>
    /// Returns true if the catalog contains at least one unreserved item matching <paramref name="defName"/>.
    /// </summary>
    public bool ContainsAvailableDef(string defName)
    {
      return GetAvailableCountByDef(defName) > 0;
    }

    /// <summary>
    /// Returns total unreserved count for a given <paramref name="defName"/>.
    /// </summary>
    public long GetAvailableCountByDef(string defName) => SumByDef(defName, availableOnly: true);

    /// <summary>
    /// Returns total stored count (including reserved) for a given <paramref name="defName"/>.
    /// </summary>
    public long GetTotalCountByDef(string defName) => SumByDef(defName, availableOnly: false);

    private long SumByDef(string defName, bool availableOnly)
    {
      if (string.IsNullOrEmpty(defName))
      {
        return 0;
      }

      lock (_syncRoot)
      {
        if (!_keysByDef.TryGetValue(defName, out HashSet<ItemGroupKey>? keys))
        {
          return 0;
        }

        long sum = 0;
        foreach (ItemGroupKey key in keys)
        {
          if (_buckets.TryGetValue(key, out Bucket? bucket))
          {
            sum += availableOnly ? bucket.AvailableCount : bucket.TotalCount;
          }
        }

        return sum;
      }
    }

    /// <summary>
    /// Returns all currently stored defNames in the catalog.
    /// </summary>
    public IReadOnlyList<string> GetStoredDefNames()
    {
      lock (_syncRoot)
      {
        var result = new List<string>(_keysByDef.Count);
        foreach (string defName in _keysByDef.Keys)
        {
          result.Add(defName);
        }

        return result;
      }
    }

    /// <summary>
    /// Returns an immutable thread-safe snapshot of all stored buckets.
    /// </summary>
    public IReadOnlyList<StorageBucketSnapshot<TItem>> GetSnapshots()
    {
      return GetSnapshots(out _, out _);
    }

    /// <summary>
    /// Returns an immutable thread-safe snapshot of all stored buckets together with
    /// the exact <see cref="Version"/> and <see cref="StructureVersion"/> observed under the same lock.
    /// </summary>
    public IReadOnlyList<StorageBucketSnapshot<TItem>> GetSnapshots(
      out long version,
      out long structureVersion)
    {
      lock (_syncRoot)
      {
        version = _version;
        structureVersion = _structureVersion;
        var snapshots = new List<StorageBucketSnapshot<TItem>>(_buckets.Count);
        foreach (Bucket bucket in _buckets.Values)
        {
          if (bucket.Items.Count > 0 && bucket.TotalCount > 0)
          {
            snapshots.Add(CreateSnapshotUnlocked(bucket));
          }
        }

        return snapshots;
      }
    }

    /// <summary>
    /// Returns snapshots for buckets belonging to <paramref name="defName"/>.
    /// </summary>
    public IReadOnlyList<StorageBucketSnapshot<TItem>> GetSnapshotsByDef(string defName)
    {
      if (string.IsNullOrEmpty(defName))
      {
        return Array.Empty<StorageBucketSnapshot<TItem>>();
      }

      lock (_syncRoot)
      {
        if (!_keysByDef.TryGetValue(defName, out HashSet<ItemGroupKey>? keys))
        {
          return Array.Empty<StorageBucketSnapshot<TItem>>();
        }

        var snapshots = new List<StorageBucketSnapshot<TItem>>(keys.Count);
        foreach (ItemGroupKey key in keys)
        {
          if (_buckets.TryGetValue(key, out Bucket? bucket)
            && bucket.Items.Count > 0
            && bucket.TotalCount > 0)
          {
            snapshots.Add(CreateSnapshotUnlocked(bucket));
          }
        }

        return snapshots;
      }
    }

    /// <summary>
    /// Returns snapshots of all buckets along with their backing item instances.
    /// For non-stackable buckets when <paramref name="respectReservations"/> is true,
    /// omits reserved slots from the front so job-targeted representatives stay intact.
    /// </summary>
    public IReadOnlyList<StorageBucketItems<TItem>> GetBucketsWithItems(bool respectReservations = true)
    {
      lock (_syncRoot)
      {
        var result = new List<StorageBucketItems<TItem>>(_buckets.Count);
        foreach (Bucket bucket in _buckets.Values)
        {
          StorageBucketItems<TItem>? entry = CreateBucketItemsUnlocked(bucket, respectReservations);
          if (entry != null)
          {
            result.Add(entry);
          }
        }

        return result;
      }
    }

    /// <summary>
    /// Returns bucket item snapshots belonging to <paramref name="defName"/>.
    /// </summary>
    public IReadOnlyList<StorageBucketItems<TItem>> GetBucketsByDefWithItems(
      string defName,
      bool respectReservations = true)
    {
      if (string.IsNullOrEmpty(defName))
      {
        return Array.Empty<StorageBucketItems<TItem>>();
      }

      lock (_syncRoot)
      {
        if (!_keysByDef.TryGetValue(defName, out HashSet<ItemGroupKey>? keys))
        {
          return Array.Empty<StorageBucketItems<TItem>>();
        }

        var result = new List<StorageBucketItems<TItem>>(keys.Count);
        foreach (ItemGroupKey key in keys)
        {
          if (_buckets.TryGetValue(key, out Bucket? bucket))
          {
            StorageBucketItems<TItem>? entry = CreateBucketItemsUnlocked(bucket, respectReservations);
            if (entry != null)
            {
              result.Add(entry);
            }
          }
        }

        return result;
      }
    }

    /// <summary>
    /// Copies references of items currently in perishable buckets so only
    /// perishable items are processed during rot/melt ticks.
    /// </summary>
    public IReadOnlyList<(ItemGroupKey Key, List<TItem> Items)> GetPerishableItemsSnapshot()
    {
      lock (_syncRoot)
      {
        if (_perishableKeys.Count == 0)
        {
          return Array.Empty<(ItemGroupKey, List<TItem>)>();
        }

        var list = new List<(ItemGroupKey, List<TItem>)>(_perishableKeys.Count);
        foreach (ItemGroupKey key in _perishableKeys)
        {
          if (_buckets.TryGetValue(key, out Bucket? bucket) && bucket.Items.Count > 0)
          {
            list.Add((key, new List<TItem>(bucket.Items)));
          }
        }

        return list;
      }
    }

    /// <summary>
    /// Clears all virtual reservations (e.g., on building despawn/uninstall).
    /// </summary>
    public void ClearAllReservations()
    {
      if (_activeReservationCount == 0)
      {
        return;
      }

      lock (_syncRoot)
      {
        bool hadReservations = _reservations.Count > 0 || _reservationKeysByJob.Count > 0;
        _reservations.Clear();
        _reservationKeysByJob.Clear();
        _activeReservationCount = 0;
        foreach (Bucket bucket in _buckets.Values)
        {
          if (bucket.ReservedCount > 0 || bucket.HasReservedJobs)
          {
            hadReservations = true;
          }

          bucket.ReservedCount = 0;
          bucket.ClearReservedJobIds();
        }

        if (hadReservations)
        {
          MarkModifiedUnlocked(structureChanged: false);
        }
      }
    }

    /// <summary>
    /// Recalculates total market value in place using current adapter prices.
    /// </summary>
    public void RefreshMarketValues()
    {
      lock (_syncRoot)
      {
        bool changed = false;
        double total = 0d;
        foreach (Bucket bucket in _buckets.Values)
        {
          if (bucket.Items.Count > 0)
          {
            double nextUnitValue = _adapter.GetUnitMarketValue(bucket.Items[0]);
            if (nextUnitValue != bucket.UnitMarketValue)
            {
              changed = true;
            }

            bucket.UnitMarketValue = nextUnitValue;
            total += nextUnitValue * bucket.TotalCount;
          }
        }

        if (changed || total != _totalMarketValue)
        {
          SetTotalsUnlocked(_totalItemCount, total);
          MarkModifiedUnlocked(structureChanged: false);
        }
      }
    }

    /// <summary>
    /// Clears all stored buckets, counts, market value, and reservations in O(1) amortized.
    /// </summary>
    public void Clear()
    {
      lock (_syncRoot)
      {
        bool hadState = _buckets.Count > 0 || _reservations.Count > 0 || _totalItemCount != 0;
        _buckets.Clear();
        _itemKeys.Clear();
        _keysByDef.Clear();
        _perishableKeys.Clear();
        _reservations.Clear();
        _reservationKeysByJob.Clear();
        _activeReservationCount = 0;
        SetTotalsUnlocked(0L, 0d);
        SyncGroupCountsUnlocked();
        if (hadState)
        {
          MarkModifiedUnlocked(structureChanged: true);
        }
      }
    }

    private bool AddUnlocked(
      TItem item,
      ItemGroupKey key,
      bool isPerishable,
      int count,
      double unitValue,
      int stackLimit,
      bool allowMerge)
    {
      Bucket bucket = GetOrCreateBucketUnlocked(key, unitValue, stackLimit, isPerishable, out bool createdBucket);
      if (createdBucket)
      {
        SyncGroupCountsUnlocked();
      }

      bool absorbed = InsertOrMergeIntoBucketUnlocked(bucket, key, item, count, allowMerge);

      bucket.TotalCount += count;
      SetTotalsUnlocked(
        _totalItemCount + count,
        _totalMarketValue + (bucket.UnitMarketValue * count));
      MarkModifiedUnlocked(structureChanged: createdBucket);
      return absorbed;
    }

    private Bucket GetOrCreateBucketUnlocked(
      ItemGroupKey key,
      double unitValue,
      int stackLimit,
      bool isPerishable,
      out bool created)
    {
      if (_buckets.TryGetValue(key, out Bucket? bucket))
      {
        created = false;
        return bucket;
      }

      created = true;
      bucket = new Bucket(key, unitValue, stackLimit, isPerishable);
      _buckets.Add(key, bucket);

      if (!_keysByDef.TryGetValue(key.DefName, out HashSet<ItemGroupKey>? defKeys))
      {
        defKeys = new HashSet<ItemGroupKey>();
        _keysByDef.Add(key.DefName, defKeys);
      }

      defKeys.Add(key);
      if (isPerishable)
      {
        _perishableKeys.Add(key);
      }

      return bucket;
    }

    private bool InsertOrMergeIntoBucketUnlocked(
      Bucket bucket,
      ItemGroupKey key,
      TItem item,
      int count,
      bool allowMerge)
    {
      bool absorbed = false;
      if (allowMerge && bucket.StackLimit > 1 && bucket.Items.Count > 0)
      {
        int tailIdx = bucket.Items.Count - 1;
        TItem tail = bucket.Items[tailIdx];
        int tailCount = _adapter.GetStackCount(tail);
        if (StackMergePolicy.CanMergeCounts(tailCount, count))
        {
          absorbed = _adapter.TryMergeUnlimited(tail, item);
          if (absorbed)
          {
            bucket.TrackedCounts[tailIdx] += count;
          }
        }
      }

      if (!absorbed)
      {
        bucket.AddItem(item, count);
        _itemKeys[item] = key;
      }

      return absorbed;
    }

    private long ReleaseReservationForKeyUnlocked(int jobId, ItemGroupKey key, out bool removed)
    {
      var resKey = new ReservationKey(jobId, key);
      if (!_reservations.TryGetValue(resKey, out VirtualReservation res))
      {
        removed = false;
        return 0L;
      }

      RemoveReservationInternal(resKey);
      removed = true;
      if (_buckets.TryGetValue(res.Key, out Bucket? resBucket))
      {
        resBucket.RemoveReservedJobId(jobId);
        resBucket.ReservedCount = Math.Max(0L, resBucket.ReservedCount - res.Quantity);
      }

      return res.Quantity;
    }

    private void RemoveReservationInternal(ReservationKey resKey)
    {
      _reservations.Remove(resKey);
      _activeReservationCount = _reservations.Count;
      if (_reservationKeysByJob.TryGetValue(resKey.JobId, out HashSet<ItemGroupKey>? jobKeys))
      {
        jobKeys.Remove(resKey.ItemKey);
        if (jobKeys.Count == 0)
        {
          _reservationKeysByJob.Remove(resKey.JobId);
        }
      }
    }

    private void RemoveBucketInternal(ItemGroupKey key, Bucket bucket)
    {
      for (int i = 0; i < bucket.Items.Count; i++)
      {
        _itemKeys.Remove(bucket.Items[i]);
      }

      _buckets.Remove(key);
      _perishableKeys.Remove(key);
      SyncGroupCountsUnlocked();

      if (_keysByDef.TryGetValue(key.DefName, out HashSet<ItemGroupKey>? defKeys))
      {
        defKeys.Remove(key);
        if (defKeys.Count == 0)
        {
          _keysByDef.Remove(key.DefName);
        }
      }

      if (bucket.HasReservedJobs)
      {
        foreach (int jobId in bucket.ReservedJobIds!)
        {
          RemoveReservationInternal(new ReservationKey(jobId, key));
        }

        bucket.ClearReservedJobIds();
        bucket.ReservedCount = 0;
      }
    }

    private void FinalizeBucketMutationUnlocked(ItemGroupKey key, Bucket bucket)
    {
      if (bucket.TotalCount <= 0 || bucket.Items.Count == 0)
      {
        if (bucket.TotalCount > 0)
        {
          long residual = bucket.TotalCount;
          bucket.TotalCount = 0;
          SetTotalsUnlocked(
            Math.Max(0L, _totalItemCount - residual),
            Math.Max(0d, _totalMarketValue - (bucket.UnitMarketValue * residual)));
        }

        RemoveBucketInternal(key, bucket);
      }
      else if (bucket.ReservedCount > bucket.TotalCount)
      {
        ClampReservationsToBucketTotalUnlocked(key, bucket);
      }

      if (_buckets.Count == 0)
      {
        SetTotalsUnlocked(0L, 0d);
      }
    }

    private IReadOnlyList<TItem> ExtractFromBucketUnlocked(
      ItemGroupKey key,
      Bucket bucket,
      long remaining,
      TItem? preferredItem,
      bool hasPreferred,
      bool reservationChanged)
    {
      bool hadRep = bucket.Items.Count > 0;
      TItem prevRep = hadRep ? bucket.Items[0] : default!;
      var extracted = new List<TItem>();
      long removedTotal = 0;

      if (hasPreferred && preferredItem is not null)
      {
        int prefIdx = bucket.IndexOfItem(preferredItem);
        if (prefIdx >= 0)
        {
          removedTotal += ExtractFromIndexUnlocked(bucket, prefIdx, ref remaining, extracted);
        }
      }

      while (remaining > 0 && bucket.Items.Count > 0)
      {
        int lastIndex = bucket.Items.Count - 1;
        removedTotal += ExtractFromIndexUnlocked(bucket, lastIndex, ref remaining, extracted);
      }

      bucket.TotalCount = Math.Max(0L, bucket.TotalCount - removedTotal);
      SetTotalsUnlocked(
        Math.Max(0L, _totalItemCount - removedTotal),
        Math.Max(0d, _totalMarketValue - (bucket.UnitMarketValue * removedTotal)));

      FinalizeBucketMutationUnlocked(key, bucket);
      bool structureChanged = IsBucketStructureChangedUnlocked(key, hadRep, prevRep);
      if (structureChanged || reservationChanged || extracted.Count > 0 || removedTotal != 0)
      {
        MarkModifiedUnlocked(structureChanged);
      }

      return extracted;
    }

    private void SetTotalsUnlocked(long totalItems, double totalMarketValue)
    {
      Interlocked.Exchange(ref _totalItemCount, totalItems);
      _totalMarketValue = totalMarketValue;
      Interlocked.Exchange(ref _totalMarketValueBits, BitConverter.DoubleToInt64Bits(totalMarketValue));
    }

    private void SyncGroupCountsUnlocked()
    {
      _distinctGroupCount = _buckets.Count;
      _perishableGroupCount = _perishableKeys.Count;
    }

    private void MarkModifiedUnlocked(bool structureChanged)
    {
      Interlocked.Increment(ref _version);
      if (structureChanged)
      {
        Interlocked.Increment(ref _structureVersion);
      }
    }

    private void MarkModifiedAfterBucketMutationUnlocked(
      ItemGroupKey key,
      bool hadRep,
      TItem prevRep)
    {
      MarkModifiedUnlocked(IsBucketStructureChangedUnlocked(key, hadRep, prevRep));
    }

    private bool IsBucketStructureChangedUnlocked(
      ItemGroupKey key,
      bool hadRep,
      TItem prevRep)
    {
      if (!_buckets.TryGetValue(key, out Bucket? currentBucket) || currentBucket.Items.Count == 0)
      {
        return true;
      }

      return !hadRep || !EqualityComparer<TItem>.Default.Equals(prevRep, currentBucket.Items[0]);
    }

    private long ExtractFromIndexUnlocked(
      Bucket bucket,
      int index,
      ref long remaining,
      List<TItem> extracted)
    {
      TItem source = bucket.Items[index];
      int trackedCount = bucket.TrackedCounts[index];
      int sourceCount = _adapter.GetStackCount(source);
      if (sourceCount <= 0)
      {
        bucket.RemoveItemAt(index);
        _itemKeys.Remove(source);
        return trackedCount;
      }

      long removedFromThisSource = 0;
      int stepLimit = bucket.StackLimit;

      while (remaining > 0 && sourceCount > 0)
      {
        int take = (int)Math.Min(remaining, Math.Min(sourceCount, stepLimit));
        if (take == sourceCount)
        {
          bucket.RemoveItemAt(index);
          _itemKeys.Remove(source);
          extracted.Add(source);
          sourceCount = 0;
        }
        else
        {
          TItem piece = _adapter.SplitOff(source, take);
          extracted.Add(piece);
          sourceCount -= take;
          bucket.TrackedCounts[index] = sourceCount;
        }

        remaining -= take;
        removedFromThisSource += take;
      }

      return (long)trackedCount - sourceCount;
    }

    private void ClampReservationsToBucketTotalUnlocked(ItemGroupKey key, Bucket bucket)
    {
      long excess = bucket.ReservedCount - bucket.TotalCount;
      if (excess <= 0 || !bucket.HasReservedJobs)
      {
        return;
      }

      var jobIds = new List<int>(bucket.ReservedJobIds!);
      for (int i = 0; i < jobIds.Count && excess > 0; i++)
      {
        var resKey = new ReservationKey(jobIds[i], key);
        if (!_reservations.TryGetValue(resKey, out VirtualReservation reservation))
        {
          bucket.RemoveReservedJobId(jobIds[i]);
          continue;
        }

        if (reservation.Quantity <= excess)
        {
          excess -= reservation.Quantity;
          bucket.ReservedCount = Math.Max(0L, bucket.ReservedCount - reservation.Quantity);
          bucket.RemoveReservedJobId(jobIds[i]);
          RemoveReservationInternal(resKey);
        }
        else
        {
          long updatedQty = reservation.Quantity - excess;
          _reservations[resKey] = new VirtualReservation(resKey.JobId, reservation.PawnId, resKey.ItemKey, updatedQty);
          bucket.ReservedCount = Math.Max(0L, bucket.ReservedCount - excess);
          excess = 0;
        }
      }
    }

    private static StorageBucketSnapshot<TItem> CreateSnapshotUnlocked(Bucket bucket)
    {
      return new StorageBucketSnapshot<TItem>(
        bucket.Key,
        bucket.Items[0],
        bucket.TotalCount,
        bucket.ReservedCount,
        bucket.UnitMarketValue,
        bucket.StackLimit,
        bucket.IsPerishable);
    }

    private static StorageBucketItems<TItem>? CreateBucketItemsUnlocked(
      Bucket bucket,
      bool respectReservations)
    {
      if (bucket.Items.Count == 0 || bucket.TotalCount <= 0)
      {
        return null;
      }

      long available = respectReservations ? bucket.AvailableCount : bucket.TotalCount;
      if (available <= 0)
      {
        return null;
      }

      List<TItem> items;
      if (bucket.StackLimit > 1 || !respectReservations || available >= bucket.Items.Count)
      {
        items = new List<TItem>(bucket.Items);
      }
      else
      {
        int countToTake = (int)Math.Min(available, bucket.Items.Count);
        int startIndex = bucket.Items.Count - countToTake;
        items = new List<TItem>(countToTake);
        for (int i = startIndex; i < bucket.Items.Count; i++)
        {
          items.Add(bucket.Items[i]);
        }
      }

      return new StorageBucketItems<TItem>(
        bucket.Key,
        items[0],
        bucket.TotalCount,
        available,
        bucket.StackLimit,
        items);
    }
  }
}
