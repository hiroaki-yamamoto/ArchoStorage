namespace ArchoStorage.Domain
{
  /// <summary>
  /// Encapsulates thread-safe cryo-stasis refrigeration state, fixed power demand (1,200 W),
  /// and anti-oscillation brownout hysteresis.
  /// </summary>
  public sealed class RefrigerationController
  {
    /// <summary>Fixed power consumed in watts when refrigeration is active.</summary>
    public const float FixedWatts = 1200.0f;

    private readonly object _syncRoot = new();
    private bool _switchEnabled = true;
    private bool _isRefrigerating = true;

    /// <summary>
    /// User-controlled refrigeration switch state (defaults to ON).
    /// </summary>
    public bool SwitchEnabled
    {
      get
      {
        lock (_syncRoot)
        {
          return _switchEnabled;
        }
      }
      set
      {
        lock (_syncRoot)
        {
          _switchEnabled = value;
        }
      }
    }

    /// <summary>
    /// True while cryo-stasis is actively powered and halting rot/melting.
    /// </summary>
    public bool IsRefrigerating
    {
      get
      {
        lock (_syncRoot)
        {
          return _isRefrigerating;
        }
      }
      set
      {
        lock (_syncRoot)
        {
          _isRefrigerating = value;
        }
      }
    }

    /// <summary>
    /// Computes power demand in watts when refrigeration is enabled.
    /// </summary>
    /// <returns>Required watts (1,200 W when switch is ON, 0 W when OFF).</returns>
    public float GetRequiredWatts()
    {
      lock (_syncRoot)
      {
        return _switchEnabled ? FixedWatts : 0f;
      }
    }

    /// <summary>
    /// Computes the RimWorld CompPowerTrader PowerOutput value (negative for consumption).
    /// </summary>
    /// <returns>Negative watts (-1,200 W) when actively refrigerating; 0 when OFF or suspended.</returns>
    public float GetDesiredPowerOutput()
    {
      lock (_syncRoot)
      {
        return _switchEnabled && _isRefrigerating ? -FixedWatts : 0f;
      }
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
        bool previous = _isRefrigerating;

        if (!isSpawned || !_switchEnabled || !hasPowerNet || !hasActivePowerSource)
        {
          _isRefrigerating = false;
          return previous != _isRefrigerating;
        }

        if (_isRefrigerating)
        {
          // Suspend if grid blacked out or net consumption exceeds generation.
          if (!compPowerOn || netSurplusWatts < -0.01f)
          {
            _isRefrigerating = false;
          }
        }
        else
        {
          // Resume only when net surplus can absorb the full refrigeration demand
          // so generation strictly meets or exceeds total consumption.
          if (netSurplusWatts >= FixedWatts)
          {
            _isRefrigerating = true;
          }
        }

        return previous != _isRefrigerating;
      }
    }
  }
}
