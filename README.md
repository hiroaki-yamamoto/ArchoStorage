# ArchoStorage

[![Test](https://github.com/hiroaki-yamamoto/ArchoStorage/actions/workflows/test.yml/badge.svg)](https://github.com/hiroaki-yamamoto/ArchoStorage/actions/workflows/test.yml)

> [!NOTE]
> **AI-Assisted Development Notice:** This mod was developed with AI coding assistance (see [`About/About.xml`](About/About.xml)).

**Because half your mountain base shouldn't be a glorified warehouse.**

Every RimWorld colony eventually reaches the same tragic milestone: dozens of rows of vanilla Shelves groaning under 50,000 cloth robes, piles of tainted tribalwear, stray steel slag, and questionable meat—turning your carefully planned fortress into an Amazon fulfillment center staffed by stressed-out pawns.

Archotech transcends space-time—and your colonists' hoarding problem is no exception. **ArchoStorage** adds an Ultratech, Archonexus-core-inspired **2×2 containment monolith** that folds virtually unlimited quantities of items into a hidden non-Euclidean pocket, keeping your base tidy, your TPS smooth, and your shelves from staging an intervention.

---

## Features

### 1. Archostorage Core (`2×2` Ultratech Storage)
- **Research & Construction:**
  - **Research:** *archotech matter containment* (Tech Level: **Ultratech**, Cost: **5,520**, Prerequisite: **Complex furniture**).
  - **Build Menu:** Found under **Furniture** (`100` Plasteel, `20` Gold, `4` Spacer Components; `4,000` work to build).
  - **Stats:** `2×2` footprint, rotatable (`North` / `East` / `South` / `West` textures), `Beauty +4`, `Flammability 0%`, `Mass 25 kg`.
- **Unlimited Practical Capacity & High-Scale Performance:**
  - Stores massive quantities of items (tested at **50,000+ items**) with no artificial slot cap.
  - Stored items are completely hidden from view inside the core—no visual clutter, no stored-item selection gizmos, and no rendering lag.
  - Built with $O(1)$-indexed tracking and stack distribution so vanilla colonists can still haul items in, cook/craft from bills, trade at orbital beacons, and pack caravans naturally.
  - **Multi-Pawn Friendly:** Multiple colonists can haul into, search, and retrieve from the same core simultaneously without single-stack lockouts.
- **No Hit Points (Indestructible):**
  - The core has no Hit Points stat at all—it displays no health bar, cannot be damaged by combat, fire, explosions, or deterioration, and never requires repairs.
- **Wall-Mounted Item Friendly:**
  - Designed as pass-through (`fillPercent: 0.5`, `PassThroughOnly`), so placing it directly against walls will **not** block colonists from installing, uninstalling, or repairing wall lamps, switches, vents, or coolers on adjacent wall tiles.
- **Vanilla Storage Filters & Linking:**
  - Uses RimWorld's standard storage filter settings (default priority: **Preferred**, allowing foods, manufactured goods, raw resources, items, minified buildings, weapons, apparel, and body parts; disallows plants and nesting an `ArchoStorage Core` inside another `ArchoStorage Core`).
  - Supports **Copy / Paste settings** and **Storage Group Linking**.

### 2. Command Palette Switches & Multi-Select Control
Selecting one or more **Archostorage Cores** provides four dedicated commands alongside standard storage controls:

| Command | Default | Description |
|---|---|---|
| **Check contents** | — | Opens the search, retrieval, and equipment window for all selected cores. |
| **Count wealth** | `ON` | Toggles whether the market value of items inside contributes to colony wealth (applies both when built and when uninstalled/minified). |
| **Refrigeration** | `ON` | Toggles cryo-stasis refrigeration. |
| **Forbid retrieved** | `ON` | Toggles whether items ejected via the **Retrieve** button start marked as forbidden (`ON`) or allowed (`OFF`). |

- **Multi-Selection Behavior:** When multiple cores are selected and their switch states differ, the button displays as `OFF`. Clicking it synchronizes all selected cores (`OFF` / mixed → all `ON`; all `ON` → all `OFF`).

### 3. Cryo-Stasis Refrigeration (`0 W` Base / Fixed `1,200 W` Active)
- **Zero Power Containment:** Storing items requires **0 W** of electricity.
- **Optional Fixed-Cost Cryo-Stasis:** Enabling **Refrigeration** consumes a flat **1,200 W** regardless of how many thousands of items are stored inside, completely halting **rotting** and **melting**.
- **Visual Feedback:** Active refrigeration illuminates the monolith's cyan conduits and emits a soft cyan glow (`CompArchoGlower`); turning refrigeration off or losing power reverts it to the dormant dark state.
- **Automatic Brownout Protection:** If grid power drops below demand, refrigeration suspends automatically (dropping draw to `0 W` without grid flicker) and resumes only once grid surplus is at least **1,200 W**.

### 4. Search, Retrieval & Equipment Window
Click **Check contents** to open a non-pausing, draggable, resizable window (`880×640` initial size):
- **Keyword Search & Category Filter:** Case-insensitive search across item name, `defName`, material (`Stuff`), and description, paired with a category dropdown.
- **Attribute-Aware Grouping:** Groups identical stacks while keeping items distinct whenever material, quality, hit points, taint, biocoding, style, color, freshness/rot stage, meal ingredients, or minified inner buildings differ. Also displays currently reserved quantities (`(X reserved)`).
- **Item Inspection:** Displays flavor description, a structured attribute summary (category, material, quality, hit points, unit & total market value, mass, stack limit, tainted, biocoded, freshness, nutrition, armor), and a vanilla **`i` (Show details)** InfoCard button.
- **Retrieve:** Enter a quantity up to 1 stack (leaving the field empty or `0` retrieves **1 stack**; non-stackable items retrieve `1`). Retrieved items spawn just outside the core's footprint without being re-absorbed, honoring the **Forbid retrieved** toggle.
- **Equip:** Select an eligible colonist from a dropdown to order them to equip the selected apparel or weapon directly from storage.
- **Equip as Sidearm:** When **Simple Sidearms** or **Simple Sidearms - Reworked** is installed, lets you order an eligible colonist to equip a stored weapon as a sidearm (disabled when neither mod is active).

### 5. Uninstall vs. Deconstruct (Important!)
> [!WARNING]
> **Deconstructing an Archostorage Core permanently destroys all items stored inside!**
>
> - **Uninstall / Reinstall:** Safely preserves **all** stored items, switch states, and storage filters inside the minified core so you can relocate it freely. *(Note: if Refrigeration is `OFF` while uninstalled, unrefrigerated perishables will advance rot/aging based on elapsed time upon reinstallation.)*
> - **Deconstruct:** Intentionally vaporizes all contents inside the core without dropping them onto the map. Only the core's own construction material refund applies. Make sure you retrieve what you want—or use **Uninstall**—before deconstructing!

---

## Requirements & Compatibility

- **RimWorld:** `1.7`
- **Required Dependency:** [Harmony](https://github.com/pardeike/HarmonyRimWorld/releases/latest) (`brrainz.harmony` / Steam Workshop ID `2009463077`)
- **Optional Soft-Dependencies:**
  - **Simple Sidearms** (`petetimessix.simplesidearms`)
  - **Simple Sidearms - Reworked** (`Dreadarm.SimpleSidearms`)
- **Mod Load Order:** Load **ArchoStorage** *after* **Harmony** (and after **Simple Sidearms** / **Simple Sidearms - Reworked** if used).
- **Other Mod Compatibility:** Includes dynamic stack-limit protection during map/save initialization so oversized stacks stored inside `ArchoStorage` are not truncated by mods such as **Vanilla Expanded Framework** or **PipeSystem**, while keeping unstored items at normal limits.
- **Supported Languages:** English, Japanese (`Languages/English`, `Languages/Japanese`).
- **Adding / Removing Mid-Save:** Safe to add to an existing save. Before removing `ArchoStorage` from an existing save, retrieve all stored items and deconstruct/remove all cores first.

---

## Installation

Prebuilt assemblies (`1.7/Assemblies/ArchoStorage.dll`) are included in the repository.

1. Download or subscribe to **Harmony** (`brrainz.harmony`).
2. Download or clone this repository into your RimWorld `Mods` directory:
   ```text
   <RimWorld>/Mods/ArchoStorage/
   ```
   *(Ensure `About/About.xml`, `LoadFolders.xml`, `1.7/`, `Languages/`, and `Textures/` sit directly inside `<RimWorld>/Mods/ArchoStorage/`.)*
3. Launch RimWorld, open the **Mods** menu, and enable **Harmony** above **ArchoStorage** (and above **Simple Sidearms** / **Simple Sidearms - Reworked** if installed).
4. Restart RimWorld when prompted.

---

## Building from Source

### Prerequisites
- [.NET 10 SDK](https://dotnet.microsoft.com/) (`net10.0` target framework)

NuGet packages (`Krafs.Rimworld.Ref` `1.7.5028` and `Lib.Harmony` `3.0.0-rc.10`) are restored automatically—no manual copying of local RimWorld DLLs is needed.

### Build Commands
From the repository root:

```powershell
dotnet restore ArchoStorage.slnx
dotnet build ArchoStorage/ArchoStorage.csproj --no-restore -c Release
```

The `Release` build outputs the mod assembly directly to:
```text
1.7/Assemblies/ArchoStorage.dll
```

---

## Running Unit Tests

`ArchoStorage.Tests` uses `Microsoft.Testing.Platform` (configured in [`global.json`](global.json)) with MSTest to test pure C# domain logic, policies, coordinators, XML definitions, and Expression-Tree sidearm delegate compilation without needing a running RimWorld instance.

From the repository root:

```powershell
dotnet restore ArchoStorage.slnx
dotnet test --project ArchoStorage.Tests/ArchoStorage.Tests.csproj --no-restore -c Debug
```

---

## Contributing

> [!IMPORTANT]
> **Pull Requests Only — No Issue Reports:**
> Due to maintenance cost constraints, **bug reports and feature requests via GitHub Issues are not accepted**. Only **Pull Requests (PRs)** are accepted.

If you would like to contribute a fix or improvement:
1. Fork the repository and create a branch for your change.
2. Make sure your changes follow existing project conventions and pass all unit tests locally:
   ```powershell
   dotnet restore ArchoStorage.slnx
   dotnet test --project ArchoStorage.Tests/ArchoStorage.Tests.csproj --no-restore -c Debug
   ```
3. Open a Pull Request targeting `master` with a clear description of the problem solved, the behavioral change, and how you verified it (including in-game verification in RimWorld 1.7 when applicable).

---

## License

This project is licensed under the **MIT License** — see [`LICENSE.md`](LICENSE.md) for details.
