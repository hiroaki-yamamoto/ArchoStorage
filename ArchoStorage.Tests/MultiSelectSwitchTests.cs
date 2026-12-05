using ArchoStorage.Domain;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ArchoStorage.Tests
{
  [TestClass]
  public sealed class MultiSelectSwitchTests
  {
    [TestMethod]
    public void MixedStates_EvaluateAsOffAndToggleAllOn()
    {
      bool[] mixed = { true, false, true };
      Assert.IsFalse(MultiSelectSwitchEvaluator.EvaluateCombinedState(mixed));
      Assert.IsTrue(MultiSelectSwitchEvaluator.ComputeNextToggleTarget(mixed));
    }

    [TestMethod]
    public void AllOff_EvaluateAsOffAndToggleAllOn()
    {
      bool[] allOff = { false, false };
      Assert.IsFalse(MultiSelectSwitchEvaluator.EvaluateCombinedState(allOff));
      Assert.IsTrue(MultiSelectSwitchEvaluator.ComputeNextToggleTarget(allOff));
    }

    [TestMethod]
    public void AllOn_EvaluateAsOnAndToggleAllOff()
    {
      bool[] allOn = { true, true, true };
      Assert.IsTrue(MultiSelectSwitchEvaluator.EvaluateCombinedState(allOn));
      Assert.IsFalse(MultiSelectSwitchEvaluator.ComputeNextToggleTarget(allOn));
    }

    [TestMethod]
    public void GenericSelectorOverloads_MatchEnumerableBehavior()
    {
      (string Name, bool Enabled)[] mixed = { ("A", true), ("B", false) };
      (string Name, bool Enabled)[] allOn = { ("A", true), ("B", true) };
      (string Name, bool Enabled)[] empty = Array.Empty<(string, bool)>();

      Assert.IsFalse(MultiSelectSwitchEvaluator.EvaluateCombinedState(mixed, static x => x.Enabled));
      Assert.IsTrue(MultiSelectSwitchEvaluator.ComputeNextToggleTarget(mixed, static x => x.Enabled));

      Assert.IsTrue(MultiSelectSwitchEvaluator.EvaluateCombinedState(allOn, static x => x.Enabled));
      Assert.IsFalse(MultiSelectSwitchEvaluator.ComputeNextToggleTarget(allOn, static x => x.Enabled));

      Assert.IsFalse(MultiSelectSwitchEvaluator.EvaluateCombinedState(empty, static x => x.Enabled));
      Assert.IsTrue(MultiSelectSwitchEvaluator.ComputeNextToggleTarget(empty, static x => x.Enabled));
    }
  }
}
