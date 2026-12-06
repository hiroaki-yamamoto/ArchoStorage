namespace ArchoStorage.Domain
{
  /// <summary>
  /// Represents a pawn job's virtual claim on stored items without spawning
  /// physical entities onto the map until pickup.
  /// </summary>
  public readonly struct VirtualReservation : IEquatable<VirtualReservation>
  {
    /// <summary>
    /// Initializes a new <see cref="VirtualReservation"/>.
    /// </summary>
    /// <param name="jobId">Unique RimWorld job load ID.</param>
    /// <param name="pawnId">Unique pawn identifier.</param>
    /// <param name="key">Target item group key.</param>
    /// <param name="quantity">Reserved unit count.</param>
    public VirtualReservation(
      int jobId,
      string pawnId,
      ItemGroupKey key,
      long quantity)
    {
      if (quantity <= 0)
      {
        throw new ArgumentOutOfRangeException(
          nameof(quantity),
          "Reserved quantity must be positive.");
      }

      JobId = jobId;
      PawnId = pawnId ?? throw new ArgumentNullException(nameof(pawnId));
      Key = key;
      Quantity = quantity;
    }

    /// <summary>Job load ID owning this reservation.</summary>
    public int JobId { get; }

    /// <summary>Pawn identifier claiming this reservation.</summary>
    public string PawnId { get; }

    /// <summary>Target item group key.</summary>
    public ItemGroupKey Key { get; }

    /// <summary>Number of units reserved.</summary>
    public long Quantity { get; }

    /// <inheritdoc />
    public bool Equals(VirtualReservation other)
    {
      return JobId == other.JobId
        && Quantity == other.Quantity
        && string.Equals(PawnId, other.PawnId, StringComparison.Ordinal)
        && Key.Equals(other.Key);
    }

    /// <inheritdoc />
    public override bool Equals(object? obj)
    {
      return obj is VirtualReservation other && Equals(other);
    }

    /// <inheritdoc />
    public override int GetHashCode()
    {
      return HashCode.Combine(JobId, PawnId, Key, Quantity);
    }

    /// <summary>Equality operator.</summary>
    public static bool operator ==(VirtualReservation left, VirtualReservation right) => left.Equals(right);

    /// <summary>Inequality operator.</summary>
    public static bool operator !=(VirtualReservation left, VirtualReservation right) => !left.Equals(right);
  }
}
