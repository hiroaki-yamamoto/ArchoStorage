namespace ArchoStorage.Domain
{
  /// <summary>
  /// Encapsulates thread-safe cryo-stasis refrigeration state, fixed power demand (1,200 W),
  /// and anti-oscillation brownout hysteresis. All state queries are lock-free and atomic.
  /// </summary>
  public sealed class RefrigerationController
  {
    /// <summary>Fixed power consumed in watts when refrigeration is active.</summary>
    public const float FixedWatts = 1200.0f;

    private const int SwitchEnabledFlag = 1;
    private const int IsRefrigeratingFlag = 2;

    private readonly object _syncRoot = new();
    private int _stateFlags = SwitchEnabledFlag | IsRefrigeratingFlag;

    /// <summary>
    /// User-controlled refrigeration switch state (defaults to ON).
    /// </summary>
    public bool SwitchEnabled
    {
      get => (Volatile.Read(ref _stateFlags) & SwitchEnabledFlag) != 0;
      set
      {
        lock (_syncRoot)
        {
          SetFlagsUnlocked(value, (_stateFlags & IsRefrigeratingFlag) != 0);
        }
      }
    }

    /// <summary>
    /// True while cryo-stasis is actively powered and halting rot/melting.
    /// </summary>
    public bool IsRefrigerating
    {
      get => (Volatile.Read(ref _stateFlags) & IsRefrigeratingFlag) != 0;
      set
      {
        lock (_syncRoot)
        {
          SetFlagsUnlocked((_stateFlags & SwitchEnabledFlag) != 0, value);
        }
      }
    }

    /// <summary>
    /// Atomically updates <see cref="SwitchEnabled"/> to <paramref name="value"/> and reports
    /// whether the switch actually changed as well as whether refrigeration was active prior to the change.
    /// </summary>
    /// <param name="value">Desired switch state.</param>
    /// <param name="wasRefrigerating">True if cryo-stasis was actively refrigerating prior to the update.</param>
    /// <returns>True if <see cref="SwitchEnabled"/> changed; false if it already matched <paramref name="value"/>.</returns>
    public bool TrySetSwitchEnabled(bool value, out bool wasRefrigerating)
    {
      lock (_syncRoot)
      {
        bool currentSwitch = (_stateFlags & SwitchEnabledFlag) != 0;
        wasRefrigerating = (_stateFlags & IsRefrigeratingFlag) != 0;
        if (currentSwitch == value)
        {
          return false;
        }

        SetFlagsUnlocked(value, wasRefrigerating);
        return true;
      }
    }

    /// <summary>
    /// Computes power demand in watts when refrigeration is enabled.
    /// </summary>
    /// <returns>Required watts (1,200 W when switch is ON, 0 W when OFF).</returns>
    public float GetRequiredWatts()
    {
      return (Volatile.Read(ref _stateFlags) & SwitchEnabledFlag) != 0 ? FixedWatts : 0f;
    }

    /// <summary>
    /// Computes the RimWorld CompPowerTrader PowerOutput value (negative for consumption).
    /// </summary>
    /// <returns>Negative watts (-1,200 W) when actively refrigerating; 0 when OFF or suspended.</returns>
    public float GetDesiredPowerOutput()
    {
      int flags = Volatile.Read(ref _stateFlags);
      return (flags & (SwitchEnabledFlag | IsRefrigeratingFlag)) == (SwitchEnabledFlag | IsRefrigeratingFlag)
        ? -FixedWatts
        : 0f;
    }

    /// <summary>
    /// Evaluates whether active refrigeration should continue, suspend due to power
    /// deficit, or resume once grid generation exceeds consumption by at least
    /// the storage's fixed demand.
    /// </summary>
    /// <param name="isSpawned">Whether the building is currently spawned on a map.</param>
    /// <param name="hasPowerNet">Whether the building is connected to a PowerNet.</param>
    /// <param name="hasActivePowerSource">Whether the PowerNet has an active generator/source.</param>
    /// <param name="compPowerOn">Whether RimWorld's CompPowerTrader currently reports PowerOn.</param>
    /// <param name="netSurplusWatts">Net grid surplus in watts (generation minus current consumption).</param>
    /// <returns>True if <see cref="IsRefrigerating"/> changed state.</returns>
    public bool Evaluate(
      bool isSpawned,
      bool hasPowerNet,
      bool hasActivePowerSource,
      bool compPowerOn,
      float netSurplusWatts)
    {
      lock (_syncRoot)
      {
        bool switchEnabled = (_stateFlags & SwitchEnabledFlag) != 0;
        bool previous = (_stateFlags & IsRefrigeratingFlag) != 0;
        bool next = previous;

        if (!isSpawned || !switchEnabled || !hasPowerNet || !hasActivePowerSource)
        {
          next = false;
        }
        else if (previous)
        {
          // Suspend if grid blacked out, reported non-finite surplus, or net consumption exceeds generation.
          if (!compPowerOn || float.IsNaN(netSurplusWatts) || netSurplusWatts < -0.01f)
          {
            next = false;
          }
        }
        else
        {
          // Resume only when net surplus is finite and can absorb the full refrigeration demand
          // so generation strictly meets or exceeds total consumption.
          if (!float.IsNaN(netSurplusWatts) && netSurplusWatts >= FixedWatts)
          {
            next = true;
          }
        }

        if (next != previous)
        {
          SetFlagsUnlocked(switchEnabled, next);
          return true;
        }

        return false;
      }
    }

    private void SetFlagsUnlocked(bool switchEnabled, bool isRefrigerating)
    {
      int flags = (switchEnabled ? SwitchEnabledFlag : 0) | (isRefrigerating ? IsRefrigeratingFlag : 0);
      Volatile.Write(ref _stateFlags, flags);
    }
  }
}
