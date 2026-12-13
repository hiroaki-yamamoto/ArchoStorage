using System.Linq.Expressions;
using System.Reflection;
using ArchoStorage.Integration;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ArchoStorage.Tests
{
  [TestClass]
  public sealed class SidearmDelegateCompilerTests
  {
    private sealed class FakeDef
    {
      public FakeDef(string name, bool allowed)
      {
        Name = name;
        Allowed = allowed;
      }

      public string Name { get; }
      public bool Allowed { get; }
    }

    private sealed class FakeWeapon
    {
      public FakeWeapon(FakeDef def)
      {
        this.def = def;
      }

      public readonly FakeDef def;
    }

    private sealed class FakePawn
    {
      public FakePawn(string id, FakeMemoryComp? memory = null)
      {
        Id = id;
        Memory = memory;
      }

      public string Id { get; }
      public FakeMemoryComp? Memory { get; }
      public FakeWeapon? LastEquipped { get; set; }
      public bool? LastArg3 { get; set; }
      public bool? LastArg4 { get; set; }
    }

    private sealed class FakeMemoryComp
    {
      public FakeWeapon? AddedWeapon { get; private set; }

      public void InformOfAddedSidearm(FakeWeapon weapon)
      {
        AddedWeapon = weapon;
      }
    }

    private static class FakeSidearmsApi
    {
      public static void Equip4(FakePawn p, FakeWeapon w, bool dropCurrent, bool intentional)
      {
        p.LastEquipped = w;
        p.LastArg3 = dropCurrent;
        p.LastArg4 = intentional;
      }

      public static bool Equip3(FakePawn p, FakeWeapon w, bool dropCurrent)
      {
        p.LastEquipped = w;
        p.LastArg3 = dropCurrent;
        return true;
      }

      public static bool EquipFail(FakePawn p, FakeWeapon w)
      {
        return false;
      }

      public static void Equip2(FakePawn p, FakeWeapon w)
      {
        p.LastEquipped = w;
      }

      public static void InvalidEquip(FakePawn p, string wrongType)
      {
      }

      public static bool CanCarryWithOut(FakeDef def, FakePawn pawn, out string reason)
      {
        reason = def.Allowed ? string.Empty : "TooHeavy";
        return def.Allowed && !string.IsNullOrEmpty(pawn.Id);
      }

      public static bool CanCarryTwoArgs(FakePawn pawn, FakeWeapon weapon)
      {
        return weapon.def.Allowed && !string.IsNullOrEmpty(pawn.Id);
      }

      public static FakeMemoryComp? GetMemoryCompForPawn(FakePawn pawn) => pawn.Memory;
    }

    [TestMethod]
    public void TryCompileEquipWeapon_Compiles4_3_And2ParameterOverloads()
    {
      var def = new FakeDef("Gun_Pistol", allowed: true);
      var weapon = new FakeWeapon(def);

      MethodInfo? m4 = typeof(FakeSidearmsApi).GetMethod(nameof(FakeSidearmsApi.Equip4));
      Action<FakePawn, FakeWeapon>? d4 = SidearmDelegateCompiler.TryCompileEquipWeapon<FakePawn, FakeWeapon>(m4);
      Assert.IsNotNull(d4);
      var p4 = new FakePawn("P4");
      d4(p4, weapon);
      Assert.AreSame(weapon, p4.LastEquipped);
      Assert.IsFalse(p4.LastArg3);
      Assert.IsTrue(p4.LastArg4);

      MethodInfo? m3 = typeof(FakeSidearmsApi).GetMethod(nameof(FakeSidearmsApi.Equip3));
      Action<FakePawn, FakeWeapon>? d3 = SidearmDelegateCompiler.TryCompileEquipWeapon<FakePawn, FakeWeapon>(m3);
      Assert.IsNotNull(d3);
      var p3 = new FakePawn("P3");
      d3(p3, weapon);
      Assert.AreSame(weapon, p3.LastEquipped);
      Assert.IsFalse(p3.LastArg3);

      MethodInfo? m2 = typeof(FakeSidearmsApi).GetMethod(nameof(FakeSidearmsApi.Equip2));
      Action<FakePawn, FakeWeapon>? d2 = SidearmDelegateCompiler.TryCompileEquipWeapon<FakePawn, FakeWeapon>(m2);
      Assert.IsNotNull(d2);
      var p2 = new FakePawn("P2");
      d2(p2, weapon);
      Assert.AreSame(weapon, p2.LastEquipped);

      MethodInfo? invalid = typeof(FakeSidearmsApi).GetMethod(nameof(FakeSidearmsApi.InvalidEquip));
      Assert.IsNull(SidearmDelegateCompiler.TryCompileEquipWeapon<FakePawn, FakeWeapon>(invalid));
    }

    [TestMethod]
    public void TryCompileEquipWeaponFunc_PreservesBoolReturnAndReturnsTrueForVoid()
    {
      var weapon = new FakeWeapon(new FakeDef("Gun_Pistol", allowed: true));

      MethodInfo? voidMethod = typeof(FakeSidearmsApi).GetMethod(nameof(FakeSidearmsApi.Equip4));
      Func<FakePawn, FakeWeapon, bool>? voidFunc =
        SidearmDelegateCompiler.TryCompileEquipWeaponFunc<FakePawn, FakeWeapon>(voidMethod);
      Assert.IsNotNull(voidFunc);
      var p1 = new FakePawn("P1");
      Assert.IsTrue(voidFunc(p1, weapon));
      Assert.AreSame(weapon, p1.LastEquipped);

      MethodInfo? trueMethod = typeof(FakeSidearmsApi).GetMethod(nameof(FakeSidearmsApi.Equip3));
      Func<FakePawn, FakeWeapon, bool>? trueFunc =
        SidearmDelegateCompiler.TryCompileEquipWeaponFunc<FakePawn, FakeWeapon>(trueMethod);
      Assert.IsNotNull(trueFunc);
      Assert.IsTrue(trueFunc(new FakePawn("P2"), weapon));

      MethodInfo? falseMethod = typeof(FakeSidearmsApi).GetMethod(nameof(FakeSidearmsApi.EquipFail));
      Func<FakePawn, FakeWeapon, bool>? falseFunc =
        SidearmDelegateCompiler.TryCompileEquipWeaponFunc<FakePawn, FakeWeapon>(falseMethod);
      Assert.IsNotNull(falseFunc);
      Assert.IsFalse(falseFunc(new FakePawn("P3"), weapon));
    }

    [TestMethod]
    public void TryCompileCanCarry_CompilesOutAndTwoArgSignatures()
    {
      var allowedWeapon = new FakeWeapon(new FakeDef("Gun_Pistol", allowed: true));
      var heavyWeapon = new FakeWeapon(new FakeDef("Gun_Minigun", allowed: false));
      var pawn = new FakePawn("P1");

      MethodInfo? outMethod = typeof(FakeSidearmsApi).GetMethod(nameof(FakeSidearmsApi.CanCarryWithOut));
      Func<FakePawn, FakeWeapon, bool>? canCarryOut =
        SidearmDelegateCompiler.TryCompileCanCarry<FakePawn, FakeWeapon, FakeDef>(
          outMethod,
          static w => Expression.Field(w, nameof(FakeWeapon.def)));
      Assert.IsNotNull(canCarryOut);
      Assert.IsTrue(canCarryOut(pawn, allowedWeapon));
      Assert.IsFalse(canCarryOut(pawn, heavyWeapon));

      MethodInfo? twoArgMethod = typeof(FakeSidearmsApi).GetMethod(nameof(FakeSidearmsApi.CanCarryTwoArgs));
      Func<FakePawn, FakeWeapon, bool>? canCarryTwo =
        SidearmDelegateCompiler.TryCompileCanCarry<FakePawn, FakeWeapon, FakeDef>(
          twoArgMethod,
          static w => Expression.Field(w, nameof(FakeWeapon.def)));
      Assert.IsNotNull(canCarryTwo);
      Assert.IsTrue(canCarryTwo(pawn, allowedWeapon));
      Assert.IsFalse(canCarryTwo(pawn, heavyWeapon));
    }

    [TestMethod]
    public void TryCompileMemoryInform_InvokesInformAndSafelySkipsNullComp()
    {
      MethodInfo? getComp = typeof(FakeSidearmsApi).GetMethod(nameof(FakeSidearmsApi.GetMemoryCompForPawn));
      MethodInfo? inform = typeof(FakeMemoryComp).GetMethod(nameof(FakeMemoryComp.InformOfAddedSidearm));

      Action<FakePawn, FakeWeapon>? compiled =
        SidearmDelegateCompiler.TryCompileMemoryInform<FakePawn, FakeWeapon>(getComp, inform);
      Assert.IsNotNull(compiled);

      var weapon = new FakeWeapon(new FakeDef("MeleeWeapon_Knife", allowed: true));
      var memory = new FakeMemoryComp();
      var pawnWithMem = new FakePawn("P1", memory);
      compiled(pawnWithMem, weapon);
      Assert.AreSame(weapon, memory.AddedWeapon);

      // Should not throw when GetMemoryCompForPawn returns null.
      var pawnWithoutMem = new FakePawn("P2", memory: null);
      compiled(pawnWithoutMem, weapon);
    }

    [TestMethod]
    public void CompiledDelegates_AreThreadSafeAcrossConcurrentCalls()
    {
      MethodInfo? outMethod = typeof(FakeSidearmsApi).GetMethod(nameof(FakeSidearmsApi.CanCarryWithOut));
      Func<FakePawn, FakeWeapon, bool>? canCarry =
        SidearmDelegateCompiler.TryCompileCanCarry<FakePawn, FakeWeapon, FakeDef>(
          outMethod,
          static w => Expression.Field(w, nameof(FakeWeapon.def)));
      Assert.IsNotNull(canCarry);

      var allowed = new FakeWeapon(new FakeDef("Knife", allowed: true));
      var disallowed = new FakeWeapon(new FakeDef("Cannon", allowed: false));

      Parallel.For(0, 16, i =>
      {
        var pawn = new FakePawn($"P_{i}");
        for (int j = 0; j < 200; j++)
        {
          Assert.IsTrue(canCarry(pawn, allowed));
          Assert.IsFalse(canCarry(pawn, disallowed));
        }
      });
    }
  }
}
