using System.Linq.Expressions;
using System.Reflection;
using RimWorld;
using Verse;

namespace ArchoStorage.Integration
{
  /// <summary>
  /// Soft-dependency adapter supporting both PeteTimesSix's Simple Sidearms and
  /// Dreadarm's Simple Sidearms - Reworked without any compile-time assembly reference.
  /// Resolves external APIs once at initialization and compiles strongly-typed delegates
  /// so runtime calls incur zero reflection overhead.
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

    private static readonly string[] EquipTypeNames =
    {
      "PeteTimesSix.SimpleSidearms.Utilities.WeaponAssingment",
      "PeteTimesSix.SimpleSidearms.Utilities.WeaponAssignment",
      "Dreadarm.SimpleSidearms.Utilities.WeaponAssingment",
      "Dreadarm.SimpleSidearms.Utilities.WeaponAssignment",
      "Dreadarm.SimpleSidearms.Api.V1.SidearmsApi",
      "Dreadarm.SimpleSidearms.Api.V1.SimpleSidearmsApi"
    };

    private static readonly string[] EquipMethodNames =
    {
      "equipSpecificWeapon",
      "EquipSidearm",
      "TryEquipSidearm"
    };

    private static readonly string[] MemoryCompTypeNames =
    {
      "SimpleSidearms.rimworld.CompSidearmMemory",
      "PeteTimesSix.SimpleSidearms.CompSidearmMemory",
      "Dreadarm.SimpleSidearms.Rimworld.CompSidearmMemory",
      "Dreadarm.SimpleSidearms.CompSidearmMemory"
    };

    private static readonly string[] CanCarryTypeNames =
    {
      "PeteTimesSix.SimpleSidearms.Utilities.StatCalculator",
      "Dreadarm.SimpleSidearms.Utilities.StatCalculator",
      "Dreadarm.SimpleSidearms.Api.V1.SidearmsApi"
    };

    private static readonly string[] CanCarryMethodNames =
    {
      "CanCarrySidearm"
    };

    private static readonly object InstanceLock = new();
    private static volatile ReflectionSidearmBridge? _instance;

    private readonly bool _isModActive;
    private readonly Func<Pawn, ThingWithComps, bool>? _equipSpecificWeapon;
    private readonly Action<Pawn, ThingWithComps>? _informMemoryAdded;
    private readonly Func<Pawn, ThingWithComps, bool>? _canCarrySidearm;

    /// <summary>Thread-safe singleton bridge instance.</summary>
    public static ReflectionSidearmBridge Instance
    {
      get
      {
        ReflectionSidearmBridge? current = _instance;
        if (current != null)
        {
          return current;
        }

        lock (InstanceLock)
        {
          return _instance ??= new ReflectionSidearmBridge();
        }
      }
    }

    private ReflectionSidearmBridge()
    {
      bool activeByModList = DetectActiveModByPackageId();
      bool activeByAssembly = false;

      Assembly[] assemblies = AppDomain.CurrentDomain.GetAssemblies();
      for (int i = 0; i < assemblies.Length; i++)
      {
        Assembly asm = assemblies[i];
        string? asmName;
        try
        {
          asmName = asm.GetName().Name;
        }
        catch
        {
          continue;
        }

        if (string.IsNullOrEmpty(asmName) || !ContainsOrdinalIgnoreCase(SidearmAssemblyNames, asmName))
        {
          continue;
        }

        activeByAssembly = true;
        try
        {
          _equipSpecificWeapon ??= FindAndCompileEquipDelegate(asm);
          _informMemoryAdded ??= FindAndCompileMemoryInformDelegate(asm);
          _canCarrySidearm ??= FindAndCompileCanCarryDelegate(asm);
        }
        catch (Exception ex)
        {
          Log.Warning($"[ArchoStorage] Failed while inspecting sidearm assembly '{asmName}': {ex.Message}");
        }
      }

      _isModActive = activeByModList || activeByAssembly;
    }

    /// <summary>
    /// Eagerly initializes and caches compiled delegates at mod startup.
    /// </summary>
    public static void Initialize()
    {
      lock (InstanceLock)
      {
        _instance = new ReflectionSidearmBridge();
      }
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

      if (_canCarrySidearm != null && item is ThingWithComps twc)
      {
        try
        {
          return _canCarrySidearm(pawn, twc);
        }
        catch
        {
          // Ignore optional runtime drift and fall back to base checks.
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

      // Primary path: compiled delegate to Simple Sidearms equipSpecificWeapon / EquipSidearm / TryEquipSidearm.
      if (_equipSpecificWeapon != null)
      {
        try
        {
          if (_equipSpecificWeapon(pawn, weapon))
          {
            return true;
          }
        }
        catch (Exception ex)
        {
          Log.Warning($"[ArchoStorage] Sidearm equipSpecificWeapon fallback triggered: {ex.Message}");
        }
      }

      // Secondary path: add to inventory + compiled delegate to CompSidearmMemory.
      if (_informMemoryAdded != null)
      {
        try
        {
          bool added = pawn.inventory?.innerContainer?.TryAddOrTransfer(weapon, false) ?? false;
          if (added)
          {
            _informMemoryAdded(pawn, weapon);
            return true;
          }
        }
        catch (Exception ex)
        {
          Log.Error($"[ArchoStorage] Failed to equip sidearm via delegate bridge: {ex}");
        }
      }

      return false;
    }

    private static bool DetectActiveModByPackageId()
    {
      try
      {
        foreach (ModContentPack mod in LoadedModManager.RunningMods)
        {
          if (ContainsOrdinalIgnoreCase(SidearmPackageIds, mod.PackageId))
          {
            return true;
          }
        }
      }
      catch
      {
        // Safe fallback for unit test / non-loaded environments.
      }

      return false;
    }

    private static Func<Pawn, ThingWithComps, bool>? FindAndCompileEquipDelegate(Assembly asm)
    {
      const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;
      for (int t = 0; t < EquipTypeNames.Length; t++)
      {
        Type? type = asm.GetType(EquipTypeNames[t], throwOnError: false);
        if (type == null)
        {
          continue;
        }

        MethodInfo[] methods = type.GetMethods(flags);
        for (int m = 0; m < methods.Length; m++)
        {
          if (!ContainsOrdinalIgnoreCase(EquipMethodNames, methods[m].Name))
          {
            continue;
          }

          Func<Pawn, ThingWithComps, bool>? compiled =
            SidearmDelegateCompiler.TryCompileEquipWeaponFunc<Pawn, ThingWithComps>(methods[m]);
          if (compiled != null)
          {
            return compiled;
          }
        }
      }

      return null;
    }

    private static Action<Pawn, ThingWithComps>? FindAndCompileMemoryInformDelegate(Assembly asm)
    {
      const BindingFlags staticFlags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;
      const BindingFlags instanceFlags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;

      for (int t = 0; t < MemoryCompTypeNames.Length; t++)
      {
        Type? type = asm.GetType(MemoryCompTypeNames[t], throwOnError: false);
        if (type == null)
        {
          continue;
        }

        MethodInfo? getComp = type.GetMethod("GetMemoryCompForPawn", staticFlags);
        MethodInfo? informAdded = type.GetMethod("InformOfAddedSidearm", instanceFlags);
        Action<Pawn, ThingWithComps>? compiled =
          SidearmDelegateCompiler.TryCompileMemoryInform<Pawn, ThingWithComps>(getComp, informAdded);
        if (compiled != null)
        {
          return compiled;
        }
      }

      return null;
    }

    private static Func<Pawn, ThingWithComps, bool>? FindAndCompileCanCarryDelegate(Assembly asm)
    {
      const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;
      for (int t = 0; t < CanCarryTypeNames.Length; t++)
      {
        Type? type = asm.GetType(CanCarryTypeNames[t], throwOnError: false);
        if (type == null)
        {
          continue;
        }

        MethodInfo[] methods = type.GetMethods(flags);
        for (int m = 0; m < methods.Length; m++)
        {
          if (!ContainsOrdinalIgnoreCase(CanCarryMethodNames, methods[m].Name))
          {
            continue;
          }

          Func<Pawn, ThingWithComps, bool>? compiled =
            SidearmDelegateCompiler.TryCompileCanCarry<Pawn, ThingWithComps, ThingDef>(
              methods[m],
              static weaponParam => Expression.Field(weaponParam, nameof(Thing.def)));
          if (compiled != null)
          {
            return compiled;
          }
        }
      }

      return null;
    }

    private static bool ContainsOrdinalIgnoreCase(string[] candidates, string? value)
    {
      if (value == null)
      {
        return false;
      }

      for (int i = 0; i < candidates.Length; i++)
      {
        if (string.Equals(candidates[i], value, StringComparison.OrdinalIgnoreCase))
        {
          return true;
        }
      }

      return false;
    }
  }
}
