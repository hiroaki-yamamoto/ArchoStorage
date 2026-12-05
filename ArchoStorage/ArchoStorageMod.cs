using System;
using System.Reflection;
using ArchoStorage.Integration;
using HarmonyLib;
using Verse;

namespace ArchoStorage
{
  /// <summary>
  /// Mod entry point responsible for applying Harmony patches and initializing
  /// optional soft-dependency bridges at startup.
  /// </summary>
  public sealed class ArchoStorageMod : Mod
  {
    /// <summary>Unique Harmony instance identifier for ArchoStorage.</summary>
    public const string HarmonyId = "hiroakiyamamoto.ArchoStorage";

    /// <summary>
    /// Initializes the mod, detects soft dependencies, and applies all Harmony patches.
    /// </summary>
    /// <param name="content">RimWorld mod content pack metadata.</param>
    public ArchoStorageMod(ModContentPack content) : base(content)
    {
      ReflectionSidearmBridge.Initialize();

      try
      {
        var harmony = new Harmony(HarmonyId);
        harmony.PatchAll(Assembly.GetExecutingAssembly());
      }
      catch (Exception ex)
      {
        Log.Error($"[ArchoStorage] Failed to apply Harmony patches: {ex}");
      }
    }
  }
}
