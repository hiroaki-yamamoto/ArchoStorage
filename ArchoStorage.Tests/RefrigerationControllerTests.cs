using ArchoStorage.Domain;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ArchoStorage.Tests
{
  [TestClass]
  public sealed class RefrigerationControllerTests
  {
    [TestMethod]
    public void PowerConsumption_IsFixed1200WattsOnlyWhenActive()
    {
      var ctrl = new RefrigerationController();
      Assert.AreEqual(1200f, ctrl.GetRequiredWatts());
      Assert.AreEqual(-1200f, ctrl.GetDesiredPowerOutput());

      ctrl.SwitchEnabled = false;
      Assert.AreEqual(0f, ctrl.GetRequiredWatts());
      Assert.AreEqual(0f, ctrl.GetDesiredPowerOutput());
    }

    [TestMethod]
    public void BrownoutHysteresis_SuspendsOnDeficitAndResumesOnlyWhenSurplusCoversDemand()
    {
      var ctrl = new RefrigerationController();

      // Active with grid surplus >= 0
      ctrl.Evaluate(isSpawned: true, hasPowerNet: true, hasActivePowerSource: true, compPowerOn: true, netSurplusWatts: 200f);
      Assert.IsTrue(ctrl.IsRefrigerating);
      Assert.AreEqual(-1200f, ctrl.GetDesiredPowerOutput());

      // Grid consumption exceeds generation (negative net surplus) -> suspend & drop to 0W
      bool changed = ctrl.Evaluate(isSpawned: true, hasPowerNet: true, hasActivePowerSource: true, compPowerOn: true, netSurplusWatts: -50f);
      Assert.IsTrue(changed);
      Assert.IsFalse(ctrl.IsRefrigerating);
      Assert.AreEqual(0f, ctrl.GetDesiredPowerOutput());

      // Grid surplus is positive (1100W) but still < 1200W needed -> stay suspended (no oscillation)
      changed = ctrl.Evaluate(isSpawned: true, hasPowerNet: true, hasActivePowerSource: true, compPowerOn: true, netSurplusWatts: 1100f);
      Assert.IsFalse(changed);
      Assert.IsFalse(ctrl.IsRefrigerating);

      // Grid generation now exceeds consumption by >= 1200W -> resume
      changed = ctrl.Evaluate(isSpawned: true, hasPowerNet: true, hasActivePowerSource: true, compPowerOn: true, netSurplusWatts: 1200f);
      Assert.IsTrue(changed);
      Assert.IsTrue(ctrl.IsRefrigerating);
      Assert.AreEqual(-1200f, ctrl.GetDesiredPowerOutput());
    }

    [TestMethod]
    public void Despawned_SuspendsRefrigeration()
    {
      var ctrl = new RefrigerationController();
      ctrl.Evaluate(isSpawned: false, hasPowerNet: true, hasActivePowerSource: true, compPowerOn: true, netSurplusWatts: 2000f);
      Assert.IsFalse(ctrl.IsRefrigerating);
      Assert.AreEqual(0f, ctrl.GetDesiredPowerOutput());
    }

    [TestMethod]
    public void MissingPowerNetOrSource_SuspendsRefrigeration()
    {
      var ctrl = new RefrigerationController();
      ctrl.Evaluate(isSpawned: true, hasPowerNet: false, hasActivePowerSource: true, compPowerOn: true, netSurplusWatts: 2000f);
      Assert.IsFalse(ctrl.IsRefrigerating);
      Assert.AreEqual(0f, ctrl.GetDesiredPowerOutput());

      ctrl.IsRefrigerating = true;
      ctrl.Evaluate(isSpawned: true, hasPowerNet: true, hasActivePowerSource: false, compPowerOn: true, netSurplusWatts: 2000f);
      Assert.IsFalse(ctrl.IsRefrigerating);
      Assert.AreEqual(0f, ctrl.GetDesiredPowerOutput());
    }

    [TestMethod]
    public void ConcurrentEvaluateAndToggle_RemainsConsistent()
    {
      var ctrl = new RefrigerationController();
      Parallel.For(0, 8, worker =>
      {
        for (int i = 0; i < 500; i++)
        {
          if ((i & 3) == 0)
          {
            ctrl.SwitchEnabled = (i & 4) == 0;
          }

          float surplus = (i & 1) == 0 ? 1500f : -100f;
          ctrl.Evaluate(
            isSpawned: true,
            hasPowerNet: true,
            hasActivePowerSource: true,
            compPowerOn: true,
            netSurplusWatts: surplus);

          float output = ctrl.GetDesiredPowerOutput();
          Assert.IsTrue(output == 0f || output == -RefrigerationController.FixedWatts);
        }
      });

      ctrl.SwitchEnabled = true;
      ctrl.Evaluate(isSpawned: true, hasPowerNet: true, hasActivePowerSource: true, compPowerOn: true, netSurplusWatts: 2000f);
      Assert.IsTrue(ctrl.IsRefrigerating);
      Assert.AreEqual(-RefrigerationController.FixedWatts, ctrl.GetDesiredPowerOutput());
    }

    [TestMethod]
    public void TrySetSwitchEnabled_AtomicallyReportsTransitionAndPriorState()
    {
      var ctrl = new RefrigerationController();
      Assert.IsTrue(ctrl.SwitchEnabled);
      Assert.IsTrue(ctrl.IsRefrigerating);

      // No-op write returns false.
      Assert.IsFalse(ctrl.TrySetSwitchEnabled(true, out bool wasRefrigNoOp));
      Assert.IsTrue(wasRefrigNoOp);

      // Disabling reports true and captures that refrigeration was active.
      Assert.IsTrue(ctrl.TrySetSwitchEnabled(false, out bool wasRefrigBeforeOff));
      Assert.IsTrue(wasRefrigBeforeOff);
      Assert.IsFalse(ctrl.SwitchEnabled);
      Assert.AreEqual(0f, ctrl.GetRequiredWatts());
      Assert.AreEqual(0f, ctrl.GetDesiredPowerOutput());

      ctrl.Evaluate(isSpawned: true, hasPowerNet: true, hasActivePowerSource: true, compPowerOn: true, netSurplusWatts: 2000f);
      Assert.IsFalse(ctrl.IsRefrigerating);

      // Re-enabling reports true and captures that refrigeration was not active.
      Assert.IsTrue(ctrl.TrySetSwitchEnabled(true, out bool wasRefrigBeforeOn));
      Assert.IsFalse(wasRefrigBeforeOn);
      Assert.IsTrue(ctrl.SwitchEnabled);
      Assert.AreEqual(RefrigerationController.FixedWatts, ctrl.GetRequiredWatts());
    }

    [TestMethod]
    public void NonFiniteSurplus_SuspendsAndDoesNotResumeRefrigeration()
    {
      var ctrl = new RefrigerationController();
      Assert.IsTrue(ctrl.IsRefrigerating);

      bool changed = ctrl.Evaluate(
        isSpawned: true,
        hasPowerNet: true,
        hasActivePowerSource: true,
        compPowerOn: true,
        netSurplusWatts: float.NaN);
      Assert.IsTrue(changed);
      Assert.IsFalse(ctrl.IsRefrigerating);
      Assert.AreEqual(0f, ctrl.GetDesiredPowerOutput());

      changed = ctrl.Evaluate(
        isSpawned: true,
        hasPowerNet: true,
        hasActivePowerSource: true,
        compPowerOn: true,
        netSurplusWatts: float.NaN);
      Assert.IsFalse(changed);
      Assert.IsFalse(ctrl.IsRefrigerating);
    }
  }
}
