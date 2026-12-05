using ArchoStorage.Domain;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ArchoStorage.Tests
{
  [TestClass]
  public sealed class RefrigerationControllerTests
  {
    [TestMethod]
    public void PowerConsumption_IsOneWattPerItemOnlyWhenActive()
    {
      var ctrl = new RefrigerationController();
      Assert.AreEqual(500f, ctrl.GetRequiredWatts(500));
      Assert.AreEqual(-500f, ctrl.GetDesiredPowerOutput(500));

      ctrl.SwitchEnabled = false;
      Assert.AreEqual(0f, ctrl.GetRequiredWatts(500));
      Assert.AreEqual(0f, ctrl.GetDesiredPowerOutput(500));
    }

    [TestMethod]
    public void BrownoutHysteresis_SuspendsOnDeficitAndResumesOnlyWhenSurplusCoversDemand()
    {
      var ctrl = new RefrigerationController();

      // Active with 1000 items and grid surplus >= 0
      ctrl.Evaluate(1000, isSpawned: true, hasPowerNet: true, hasActivePowerSource: true, compPowerOn: true, netSurplusWatts: 200f);
      Assert.IsTrue(ctrl.IsRefrigerating);
      Assert.AreEqual(-1000f, ctrl.GetDesiredPowerOutput(1000));

      // Grid consumption exceeds generation (negative net surplus) -> suspend & drop to 0W
      bool changed = ctrl.Evaluate(1000, isSpawned: true, hasPowerNet: true, hasActivePowerSource: true, compPowerOn: true, netSurplusWatts: -50f);
      Assert.IsTrue(changed);
      Assert.IsFalse(ctrl.IsRefrigerating);
      Assert.AreEqual(0f, ctrl.GetDesiredPowerOutput(1000));

      // Grid surplus is positive (900W) but still < 1000W needed -> stay suspended (no oscillation)
      changed = ctrl.Evaluate(1000, isSpawned: true, hasPowerNet: true, hasActivePowerSource: true, compPowerOn: true, netSurplusWatts: 900f);
      Assert.IsFalse(changed);
      Assert.IsFalse(ctrl.IsRefrigerating);

      // Grid generation now exceeds consumption by >= 1000W -> resume
      changed = ctrl.Evaluate(1000, isSpawned: true, hasPowerNet: true, hasActivePowerSource: true, compPowerOn: true, netSurplusWatts: 1050f);
      Assert.IsTrue(changed);
      Assert.IsTrue(ctrl.IsRefrigerating);
      Assert.AreEqual(-1000f, ctrl.GetDesiredPowerOutput(1000));
    }

    [TestMethod]
    public void Despawned_SuspendsRefrigeration()
    {
      var ctrl = new RefrigerationController();
      ctrl.Evaluate(100, isSpawned: false, hasPowerNet: true, hasActivePowerSource: true, compPowerOn: true, netSurplusWatts: 500f);
      Assert.IsFalse(ctrl.IsRefrigerating);
      Assert.AreEqual(0f, ctrl.GetDesiredPowerOutput(100));
    }
  }
}
