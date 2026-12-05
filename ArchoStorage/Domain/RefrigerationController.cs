using System;

namespace ArchoStorage.Domain
{
  /// <summary>
  /// Encapsulates cryo-stasis refrigeration state, per-item power demand (1 W/item),
  /// and anti-oscillation brownout hysteresis.
  /// </summary>
  public sealed class RefrigerationController
  {
    /// <summary>Power consumed per stored item in watts when refrigeration is active.</summary>
    public const float WattsPerItem = 1.0f;

    /// <summary>
    /// User-controlled refrigeration switch state (defaults to ON).
    /// </summary>
    public bool SwitchEnabled { get; set; } = true;

    /// <summary>
    /// True while cryo-stasis is actively powered and halting rot/melting.
    /// </summary>
    public bool IsRefrigerating { get; set; } = true;

    /// <summary>
    /// Computes power demand in watts when refrigeration is enabled.
    /// </summary>
    /// <param name="totalItemCount">Total stored item units.</param>
    /// <returns>Required watts (1 W per stored item when switch is ON, 0 W when OFF).</returns>
    public float GetRequiredWatts(long totalItemCount)
    {
      if (!SwitchEnabled || totalItemCount <= 0)
      {
        return 0f;
      }

      return totalItemCount * WattsPerItem;
    }

    /// <summary>
    /// Computes the RimWorld CompPowerTrader PowerOutput value (negative for consumption).
    /// </summary>
    /// <param name="totalItemCount">Total stored item units.</param>
    /// <returns>Negative watts when actively refrigerating; 0 when OFF or suspended.</returns>
    public float GetDesiredPowerOutput(long totalItemCount)
    {
      if (!SwitchEnabled || !IsRefrigerating || totalItemCount <= 0)
      {
        return 0f;
      }

      return -(totalItemCount * WattsPerItem);
    }

    /// <summary>
    /// Evaluates whether active refrigeration should continue, suspend due to power
    /// deficit, or resume once grid generation exceeds consumption by at least
    /// the storage's demand.
    /// </summary>
    /// <param name="totalItemCount">Current stored item units.</param>
    /// <param name="isSpawned">Whether the building is currently spawned on a map.</param>
    /// <param name="hasPowerNet">Whether the building is connected to a PowerNet.</param>
    /// <param name="hasActivePowerSource">Whether the PowerNet has an active generator/source.</param>
    /// <param name="compPowerOn">Whether RimWorld's CompPowerTrader currently reports PowerOn.</param>
    /// <param name="netSurplusWatts">Net grid surplus in watts (generation minus current consumption).</param>
    /// <returns>True if <see cref="IsRefrigerating"/> changed state.</returns>
    public bool Evaluate(
      long totalItemCount,
      bool isSpawned,
      bool hasPowerNet,
      bool hasActivePowerSource,
      bool compPowerOn,
      float netSurplusWatts)
    {
      bool previous = IsRefrigerating;

      if (!isSpawned || !SwitchEnabled || !hasPowerNet || !hasActivePowerSource)
      {
        IsRefrigerating = false;
        return previous != IsRefrigerating;
      }

      float required = GetRequiredWatts(totalItemCount);
      if (required <= 0f)
      {
        IsRefrigerating = compPowerOn;
        return previous != IsRefrigerating;
      }

      if (IsRefrigerating)
      {
        // Suspend if grid blacked out or net consumption exceeds generation.
        if (!compPowerOn || netSurplusWatts < -0.01f)
        {
          IsRefrigerating = false;
        }
      }
      else
      {
        // Resume only when net surplus can absorb the full refrigeration demand
        // so generation strictly meets or exceeds total consumption.
        if (netSurplusWatts >= required)
        {
          IsRefrigerating = true;
        }
      }

      return previous != IsRefrigerating;
    }
  }
}
