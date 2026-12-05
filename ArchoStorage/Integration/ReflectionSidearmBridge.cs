using System;
using System.Linq;
using System.Reflection;
using RimWorld;
using Verse;

namespace ArchoStorage.Integration
{
  /// <summary>
  /// Reflection-based soft-dependency adapter supporting both PeteTimesSix's
  /// Simple Sidearms and Dreadarm's Simple Sidearms - Reworked without any
  /// compile-time assembly reference.
  /// </summary>
  public sealed class ReflectionSidearmBridge : ISidearmBridge
  {
    private static readonly string[] SidearmPackageIds =
    {
      "petetimessix.simplesidearms",
      "dreadarm.simplesidearms"
    };

    private static readonly string[] SidearmAssemblyNames =
    {
      "SimpleSidearms",
      "Dreadarm.SimpleSidearms"
    };

    private static ReflectionSidearmBridge? _instance;

    private readonly bool _isModActive;
    private readonly MethodInfo? _equipSpecificWeaponMethod;
    private readonly MethodInfo? _getMemoryCompMethod;
    private readonly MethodInfo? _informAddedMethod;
    private readonly MethodInfo? _canCarrySidearmMethod;

    /// <summary>Singleton bridge instance.</summary>
    public static ReflectionSidearmBridge Instance => _instance ??= new ReflectionSidearmBridge();

    private ReflectionSidearmBridge()
    {
      _isModActive = DetectActiveMod();
      if (!_isModActive)
      {
        return;
      }

      Assembly[] assemblies = AppDomain.CurrentDomain.GetAssemblies();
      foreach (Assembly asm in assemblies)
      {
        string? asmName = asm.GetName().Name;
        if (string.IsNullOrEmpty(asmName)
          || !SidearmAssemblyNames.Any(n => string.Equals(asmName, n, StringComparison.OrdinalIgnoreCase)))
        {
          continue;
        }

        _equipSpecificWeaponMethod ??= FindEquipSpecificWeapon(asm);
        if (_getMemoryCompMethod == null)
        {
          (_getMemoryCompMethod, _informAddedMethod) = FindMemoryCompMethods(asm);
        }

        _canCarrySidearmMethod ??= FindCanCarryMethod(asm);
      }
    }

    /// <summary>
    /// Eagerly initializes and caches reflection handles at mod startup.
    /// </summary>
    public static void Initialize()
    {
      _instance = new ReflectionSidearmBridge();
    }

    /// <inheritdoc />
    public bool IsSidearmModActive => _isModActive;

    /// <inheritdoc />
    public bool IsValidSidearmItem(Thing item)
    {
      if (!_isModActive || item == null || item.Destroyed)
      {
        return false;
      }

      return item is ThingWithComps
        && (item.def.IsWeapon || item.TryGetComp<CompEquippable>() != null);
    }

    /// <inheritdoc />
    public bool CanPawnEquipSidearm(Pawn pawn, Thing item)
    {
      if (!IsValidSidearmItem(item) || pawn == null || pawn.Dead || pawn.Downed)
      {
        return false;
      }

      if (!pawn.IsColonistPlayerControlled || pawn.equipment == null || pawn.inventory == null)
      {
        return false;
      }

      if (item.def.IsWeapon && pawn.WorkTagIsDisabled(WorkTags.Violent))
      {
        return false;
      }

      if (CompBiocodable.IsBiocoded(item) && !CompBiocodable.IsBiocodedFor(item, pawn))
      {
        return false;
      }

      if (_canCarrySidearmMethod != null && item is ThingWithComps twc)
      {
        try
        {
          ParameterInfo[] ps = _canCarrySidearmMethod.GetParameters();
          if (ps.Length == 3 && ps[2].ParameterType.IsByRef)
          {
            object?[] args = { twc.def, pawn, null };
            object? res = _canCarrySidearmMethod.Invoke(null, args);
            if (res is bool b)
            {
              return b;
            }
          }
          else if (ps.Length == 2)
          {
            object? res = _canCarrySidearmMethod.Invoke(null, new object[] { pawn, twc });
            if (res is bool b)
            {
              return b;
            }
          }
        }
        catch
        {
          // Ignore optional signature drift and fall back to base checks.
        }
      }

      return true;
    }

    /// <inheritdoc />
    public bool TryEquipAsSidearm(Pawn pawn, ThingWithComps weapon)
    {
      if (!_isModActive || pawn == null || weapon == null || weapon.Destroyed)
      {
        return false;
      }

      // Primary path: Simple Sidearms WeaponAssingment.equipSpecificWeapon(Pawn, ThingWithComps, bool, bool)
      if (_equipSpecificWeaponMethod != null)
      {
        try
        {
          ParameterInfo[] parameters = _equipSpecificWeaponMethod.GetParameters();
          if (parameters.Length == 4)
          {
            _equipSpecificWeaponMethod.Invoke(null, new object[] { pawn, weapon, false, true });
            return true;
          }
          if (parameters.Length == 3)
          {
            _equipSpecificWeaponMethod.Invoke(null, new object[] { pawn, weapon, false });
            return true;
          }
          if (parameters.Length == 2)
          {
            _equipSpecificWeaponMethod.Invoke(null, new object[] { pawn, weapon });
            return true;
          }
        }
        catch (Exception ex)
        {
          Log.Warning($"[ArchoStorage] Sidearm equipSpecificWeapon fallback triggered: {ex.Message}");
        }
      }

      // Secondary path: add to inventory + inform CompSidearmMemory
      try
      {
        bool added = pawn.inventory?.innerContainer?.TryAddOrTransfer(weapon, false) ?? false;
        if (added && _getMemoryCompMethod != null && _informAddedMethod != null)
        {
          object? memComp = _getMemoryCompMethod.Invoke(null, new object[] { pawn });
          if (memComp != null)
          {
            _informAddedMethod.Invoke(memComp, new object[] { weapon });
          }

          return true;
        }
      }
      catch (Exception ex)
      {
        Log.Error($"[ArchoStorage] Failed to equip sidearm via reflection: {ex}");
      }

      return false;
    }

    private static bool DetectActiveMod()
    {
      try
      {
        foreach (ModContentPack mod in LoadedModManager.RunningMods)
        {
          if (SidearmPackageIds.Any(id =>
            string.Equals(mod.PackageId, id, StringComparison.OrdinalIgnoreCase)))
          {
            return true;
          }
        }
      }
      catch
      {
        // Safe fallback for unit test / non-loaded environments.
      }

      return AppDomain.CurrentDomain.GetAssemblies().Any(a =>
      {
        string? name = a.GetName().Name;
        return name != null && SidearmAssemblyNames.Any(n =>
          string.Equals(name, n, StringComparison.OrdinalIgnoreCase));
      });
    }

    private static MethodInfo? FindEquipSpecificWeapon(Assembly asm)
    {
      string[] candidateTypeNames =
      {
        "PeteTimesSix.SimpleSidearms.Utilities.WeaponAssingment",
        "PeteTimesSix.SimpleSidearms.Utilities.WeaponAssignment",
        "Dreadarm.SimpleSidearms.Utilities.WeaponAssingment",
        "Dreadarm.SimpleSidearms.Utilities.WeaponAssignment",
        "Dreadarm.SimpleSidearms.Api.V1.SidearmsApi",
        "Dreadarm.SimpleSidearms.Api.V1.SimpleSidearmsApi"
      };

      foreach (string typeName in candidateTypeNames)
      {
        Type? type = asm.GetType(typeName, throwOnError: false);
        if (type == null)
        {
          continue;
        }

        MethodInfo? method = type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)
          .FirstOrDefault(m =>
            string.Equals(m.Name, "equipSpecificWeapon", StringComparison.OrdinalIgnoreCase)
            || string.Equals(m.Name, "EquipSidearm", StringComparison.OrdinalIgnoreCase)
            || string.Equals(m.Name, "TryEquipSidearm", StringComparison.OrdinalIgnoreCase));
        if (method != null)
        {
          return method;
        }
      }

      return null;
    }

    private static (MethodInfo? GetComp, MethodInfo? InformAdded) FindMemoryCompMethods(Assembly asm)
    {
      string[] candidateTypeNames =
      {
        "SimpleSidearms.rimworld.CompSidearmMemory",
        "PeteTimesSix.SimpleSidearms.CompSidearmMemory",
        "Dreadarm.SimpleSidearms.Rimworld.CompSidearmMemory",
        "Dreadarm.SimpleSidearms.CompSidearmMemory"
      };

      foreach (string typeName in candidateTypeNames)
      {
        Type? type = asm.GetType(typeName, throwOnError: false);
        if (type == null)
        {
          continue;
        }

        MethodInfo? getComp = type.GetMethod(
          "GetMemoryCompForPawn",
          BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
        MethodInfo? informAdded = type.GetMethod(
          "InformOfAddedSidearm",
          BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        if (getComp != null && informAdded != null)
        {
          return (getComp, informAdded);
        }
      }

      return (null, null);
    }

    private static MethodInfo? FindCanCarryMethod(Assembly asm)
    {
      string[] candidateTypeNames =
      {
        "PeteTimesSix.SimpleSidearms.Utilities.StatCalculator",
        "Dreadarm.SimpleSidearms.Utilities.StatCalculator",
        "Dreadarm.SimpleSidearms.Api.V1.SidearmsApi"
      };

      foreach (string typeName in candidateTypeNames)
      {
        Type? type = asm.GetType(typeName, throwOnError: false);
        if (type == null)
        {
          continue;
        }

        MethodInfo? method = type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)
          .FirstOrDefault(m =>
            string.Equals(m.Name, "CanCarrySidearm", StringComparison.OrdinalIgnoreCase)
            || string.Equals(m.Name, "canCarrySidearm", StringComparison.OrdinalIgnoreCase));
        if (method != null)
        {
          return method;
        }
      }

      return null;
    }
  }
}
