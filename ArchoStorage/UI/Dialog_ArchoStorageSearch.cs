using System.Runtime.CompilerServices;
using ArchoStorage.Core;
using ArchoStorage.Domain;
using ArchoStorage.Integration;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace ArchoStorage.UI
{
  /// <summary>
  /// Modal/resizable RimWorld search window for inspecting, filtering, retrieving,
  /// and equipping items stored inside one or more selected <see cref="Building_ArchoStorage"/> cores.
  /// Uses virtualized row rendering so 50,000+ stored items or thousands of groups draw smoothly.
  /// </summary>
  public sealed class Dialog_ArchoStorageSearch : Window
  {
    private readonly struct EntryCacheKey : IEquatable<EntryCacheKey>
    {
      public EntryCacheKey(Building_ArchoStorage owner, ItemGroupKey key)
      {
        Owner = owner;
        Key = key;
      }

      public Building_ArchoStorage Owner { get; }
      public ItemGroupKey Key { get; }

      public bool Equals(EntryCacheKey other) =>
        ReferenceEquals(Owner, other.Owner) && Key.Equals(other.Key);

      public override bool Equals(object? obj) =>
        obj is EntryCacheKey other && Equals(other);

      public override int GetHashCode() =>
        HashCode.Combine(RuntimeHelpers.GetHashCode(Owner), Key);
    }

    private sealed class StoredEntry
    {
      private long _cachedQtyAvailable = -1L;
      private long _cachedQtyReserved = -1L;
      private string _cachedQtyText = string.Empty;
      private float _cachedQtyWidth = -1f;

      public StoredEntry(Building_ArchoStorage owner, StorageBucketSnapshot<Thing> snapshot)
      {
        Owner = owner;
        Snapshot = snapshot;
        Thing rep = snapshot.Representative;
        Thing inner = rep.GetInnerIfMinified() ?? rep;
        DisplayLabel = rep.LabelNoCount;
        DisplayLabelCap = rep.LabelCapNoCount;
        Description = rep.DescriptionFlavor ?? string.Empty;
        SearchCorpus = string.Concat(
          DisplayLabel, " ",
          inner.def.defName, " ",
          inner.Stuff?.label ?? string.Empty, " ",
          Description);
        Categories = ResolveCategories(rep, inner);
      }

      public Building_ArchoStorage Owner { get; }
      public StorageBucketSnapshot<Thing> Snapshot { get; set; }
      public string DisplayLabel { get; }
      public string DisplayLabelCap { get; }
      public string Description { get; }
      public string SearchCorpus { get; }
      public IReadOnlyList<ThingCategoryDef> Categories { get; }

      public bool HasCategory(ThingCategoryDef category)
      {
        for (int i = 0; i < Categories.Count; i++)
        {
          if (ReferenceEquals(Categories[i], category))
          {
            return true;
          }
        }

        return false;
      }

      public (string Text, float Width) GetQuantityDisplay()
      {
        long available = Snapshot.AvailableCount;
        long reserved = Snapshot.ReservedCount;
        if (_cachedQtyAvailable != available || _cachedQtyReserved != reserved || _cachedQtyWidth < 0f)
        {
          string qtyText = "ArchoStorage_ItemCountFormat".Translate(available.ToString("N0"));
          if (reserved > 0)
          {
            qtyText += "ArchoStorage_ReservedSuffix".Translate(reserved.ToString("N0"));
          }

          _cachedQtyText = qtyText;
          _cachedQtyWidth = Mathf.Min(140f, Text.CalcSize(qtyText).x + 12f);
          _cachedQtyAvailable = available;
          _cachedQtyReserved = reserved;
        }

        return (_cachedQtyText, _cachedQtyWidth);
      }

      private static IReadOnlyList<ThingCategoryDef> ResolveCategories(Thing rep, Thing inner)
      {
        if (inner.def.thingCategories != null && inner.def.thingCategories.Count > 0)
        {
          return inner.def.thingCategories;
        }

        if (rep.def.thingCategories != null && rep.def.thingCategories.Count > 0)
        {
          return rep.def.thingCategories;
        }

        return Array.Empty<ThingCategoryDef>();
      }
    }

    private const float RowHeight = 32f;
    private const float HeaderHeight = 42f;
    private const float FooterHeight = 14f;

    private readonly List<Building_ArchoStorage> _buildings;
    private readonly SearchRefreshCoordinator _refreshCoordinator;
    private readonly CatalogSourceState[] _sourceStatesBuffer;
    private readonly ISidearmBridge _sidearmBridge;
    private readonly List<StoredEntry> _allEntries = new();
    private readonly List<StoredEntry> _filteredEntries = new();
    private readonly List<ThingCategoryDef> _availableCategories = new();
    private readonly HashSet<ThingCategoryDef> _categorySet = new();
    private Dictionary<EntryCacheKey, StoredEntry> _entryCache = new();
    private Dictionary<EntryCacheKey, StoredEntry> _entryCacheScratch = new();

    private string _searchKeyword = string.Empty;
    private ThingCategoryDef? _selectedCategory;
    private StoredEntry? _selectedEntry;
    private StoredEntry? _cachedAttrEntry;
    private Thing? _cachedAttrRep;
    private long _cachedAttrTotalCount = -1L;
    private double _cachedAttrUnitMarketValue = double.NaN;
    private float _cachedAttrRotPct = -1f;
    private List<KeyValuePair<string, string>>? _cachedAttrRows;
    private long _cachedQuantityNoticeMax = -1L;
    private string _cachedQuantityNoticeText = string.Empty;
    private string _quantityInput = string.Empty;

    private Vector2 _listScrollPos;
    private Vector2 _descScrollPos;
    private Vector2 _attrScrollPos;

    /// <summary>
    /// Initializes a new <see cref="Dialog_ArchoStorageSearch"/> inspecting <paramref name="buildings"/>.
    /// </summary>
    public Dialog_ArchoStorageSearch(
      List<Building_ArchoStorage> buildings,
      ISidearmBridge? sidearmBridge = null)
    {
      if (buildings == null)
      {
        throw new ArgumentNullException(nameof(buildings));
      }

      _buildings = new List<Building_ArchoStorage>(buildings);
      _refreshCoordinator = new SearchRefreshCoordinator(_buildings.Count);
      _sourceStatesBuffer = new CatalogSourceState[_buildings.Count];
      _sidearmBridge = sidearmBridge ?? ReflectionSidearmBridge.Instance;
      doCloseX = true;
      doCloseButton = false;
      resizeable = true;
      draggable = true;
      absorbInputAroundWindow = false;
      closeOnClickedOutside = false;
      forcePause = false;
      optionalTitle = "ArchoStorage_SearchWindow_Title".Translate();

      RebuildEntries();
    }

    /// <inheritdoc />
    public override Vector2 InitialSize => new(880f, 640f);

    /// <inheritdoc />
    public override void DoWindowContents(Rect inRect)
    {
      RefreshIfNeeded();

      // Top search & category filter bar
      Rect searchBarRect = new(inRect.x, inRect.y, inRect.width, HeaderHeight);
      DrawSearchAndFilterBar(searchBarRect);

      float bodyY = searchBarRect.yMax + 8f;
      float bodyHeight = inRect.height - bodyY - FooterHeight;
      float leftWidth = Mathf.Floor(inRect.width * 0.46f);
      float rightX = inRect.x + leftWidth + 12f;
      float rightWidth = inRect.xMax - rightX;

      Rect listPanelRect = new(inRect.x, bodyY, leftWidth, bodyHeight);
      Rect detailPanelRect = new(rightX, bodyY, rightWidth, bodyHeight);

      DrawItemList(listPanelRect);
      DrawDetailPane(detailPanelRect);
    }

    private void DrawSearchAndFilterBar(Rect rect)
    {
      float clearBtnWidth = 64f;
      float categoryWidth = 220f;
      float gap = 8f;
      float keywordWidth = rect.width - categoryWidth - clearBtnWidth - (gap * 2f);

      Rect keywordRect = new(rect.x, rect.y + 4f, keywordWidth, 32f);
      string nextKeyword = Widgets.TextField(keywordRect, _searchKeyword);
      if (!string.Equals(nextKeyword, _searchKeyword, StringComparison.Ordinal))
      {
        _searchKeyword = nextKeyword;
        ApplyFilter();
      }

      if (string.IsNullOrEmpty(_searchKeyword))
      {
        Color prevColor = GUI.color;
        GUI.color = Color.gray;
        Text.Anchor = TextAnchor.MiddleLeft;
        Widgets.Label(keywordRect.ContractedBy(6f, 0f), "ArchoStorage_SearchPlaceholder".Translate());
        Text.Anchor = TextAnchor.UpperLeft;
        GUI.color = prevColor;
      }

      Rect clearRect = new(keywordRect.xMax + gap, rect.y + 4f, clearBtnWidth, 32f);
      if (Widgets.ButtonText(clearRect, "ArchoStorage_ClearSearch".Translate()))
      {
        _searchKeyword = string.Empty;
        ApplyFilter();
      }

      Rect catRect = new(clearRect.xMax + gap, rect.y + 4f, categoryWidth, 32f);
      string catLabel = _selectedCategory == null
        ? "ArchoStorage_CategoryAll".Translate().ToString()
        : "ArchoStorage_CategoryLabel".Translate(_selectedCategory.LabelCap);
      if (Widgets.ButtonText(catRect, catLabel))
      {
        OpenCategoryMenu();
      }
    }

    private void OpenCategoryMenu()
    {
      var options = new List<FloatMenuOption>
      {
        new("ArchoStorage_CategoryAll".Translate(), () =>
        {
          _selectedCategory = null;
          ApplyFilter();
        })
      };

      for (int i = 0; i < _availableCategories.Count; i++)
      {
        ThingCategoryDef cat = _availableCategories[i];
        options.Add(new FloatMenuOption(cat.LabelCap, () =>
        {
          _selectedCategory = cat;
          ApplyFilter();
        }));
      }

      Find.WindowStack.Add(new FloatMenu(options));
    }

    private void DrawItemList(Rect rect)
    {
      Widgets.DrawMenuSection(rect);
      Rect inner = rect.ContractedBy(4f);

      if (_filteredEntries.Count == 0)
      {
        Text.Anchor = TextAnchor.MiddleCenter;
        GUI.color = Color.gray;
        Widgets.Label(inner, "ArchoStorage_NoItemsFound".Translate());
        GUI.color = Color.white;
        Text.Anchor = TextAnchor.UpperLeft;
        return;
      }

      Rect viewRect = new(0f, 0f, inner.width - 16f, _filteredEntries.Count * RowHeight);
      Widgets.BeginScrollView(inner, ref _listScrollPos, viewRect);

      int firstVisible = Mathf.Max(0, Mathf.FloorToInt(_listScrollPos.y / RowHeight));
      int lastVisible = Mathf.Min(
        _filteredEntries.Count - 1,
        Mathf.CeilToInt((_listScrollPos.y + inner.height) / RowHeight));

      for (int i = firstVisible; i <= lastVisible; i++)
      {
        StoredEntry entry = _filteredEntries[i];
        Rect rowRect = new(0f, i * RowHeight, viewRect.width, RowHeight);

        if (i % 2 == 1)
        {
          Widgets.DrawAltRect(rowRect);
        }

        if (ReferenceEquals(_selectedEntry, entry))
        {
          Widgets.DrawHighlightSelected(rowRect);
        }
        else if (Mouse.IsOver(rowRect))
        {
          Widgets.DrawHighlight(rowRect);
        }

        Rect iconRect = new(rowRect.x + 4f, rowRect.y + 4f, 24f, 24f);
        Widgets.ThingIcon(iconRect, entry.Snapshot.Representative);

        (string qtyText, float qtyWidth) = entry.GetQuantityDisplay();
        Rect qtyRect = new(rowRect.xMax - qtyWidth - 6f, rowRect.y, qtyWidth, rowRect.height);
        Rect labelRect = new(iconRect.xMax + 6f, rowRect.y, qtyRect.x - iconRect.xMax - 10f, rowRect.height);

        Text.Anchor = TextAnchor.MiddleLeft;
        Widgets.LabelEllipses(labelRect, entry.DisplayLabel);
        Text.Anchor = TextAnchor.MiddleRight;
        Widgets.Label(qtyRect, qtyText);
        Text.Anchor = TextAnchor.UpperLeft;

        if (Widgets.ButtonInvisible(rowRect))
        {
          if (!ReferenceEquals(_selectedEntry, entry))
          {
            _selectedEntry = entry;
            _descScrollPos = Vector2.zero;
            _attrScrollPos = Vector2.zero;
          }
        }
      }

      Widgets.EndScrollView();
    }

    private void DrawDetailPane(Rect rect)
    {
      Widgets.DrawMenuSection(rect);
      Rect inner = rect.ContractedBy(10f);

      if (_selectedEntry == null)
      {
        Text.Anchor = TextAnchor.MiddleCenter;
        GUI.color = Color.gray;
        Widgets.Label(inner, "ArchoStorage_SelectItemPrompt".Translate());
        GUI.color = Color.white;
        Text.Anchor = TextAnchor.UpperLeft;
        return;
      }

      Thing rep = _selectedEntry.Snapshot.Representative;
      Thing innerThing = rep.GetInnerIfMinified() ?? rep;

      // Header with Icon, Label, and "i" InfoCardButton
      Rect headerRect = new(inner.x, inner.y, inner.width, 36f);
      Rect iconRect = new(headerRect.x, headerRect.y + 2f, 32f, 32f);
      Widgets.ThingIcon(iconRect, rep);

      Rect infoBtnRect = new(headerRect.xMax - 28f, headerRect.y + 4f, 24f, 24f);
      Widgets.InfoCardButton(infoBtnRect.x, infoBtnRect.y, innerThing);
      TooltipHandler.TipRegion(infoBtnRect, "ArchoStorage_InfoButtonTooltip".Translate());

      Rect titleRect = new(iconRect.xMax + 8f, headerRect.y, infoBtnRect.x - iconRect.xMax - 12f, headerRect.height);
      Text.Font = GameFont.Medium;
      Text.Anchor = TextAnchor.MiddleLeft;
      Widgets.LabelEllipses(titleRect, _selectedEntry.DisplayLabelCap);
      Text.Font = GameFont.Small;
      Text.Anchor = TextAnchor.UpperLeft;

      float curY = headerRect.yMax + 8f;

      // Description area
      float descHeight = 110f;
      Rect descBox = new(inner.x, curY, inner.width, descHeight);
      Widgets.DrawBoxSolid(descBox, new Color(0.12f, 0.12f, 0.14f, 0.6f));
      Widgets.LabelScrollable(descBox.ContractedBy(6f), _selectedEntry.Description, ref _descScrollPos);
      curY = descBox.yMax + 10f;

      // Bottom action controls reserve fixed height
      float controlsHeight = 104f;
      float attrHeight = Mathf.Max(80f, inner.yMax - curY - controlsHeight - 10f);
      Rect attrBox = new(inner.x, curY, inner.width, attrHeight);
      DrawAttributeSummary(attrBox, _selectedEntry);

      Rect controlsRect = new(inner.x, inner.yMax - controlsHeight, inner.width, controlsHeight);
      DrawActionControls(controlsRect, _selectedEntry);
    }

    private void DrawAttributeSummary(Rect rect, StoredEntry entry)
    {
      List<KeyValuePair<string, string>> rows = GetCachedAttributeRows(entry);

      Widgets.DrawLineHorizontal(rect.x, rect.y, rect.width);
      Rect headerRect = new(rect.x, rect.y + 4f, rect.width, 24f);
      Text.Font = GameFont.Small;
      GUI.color = new Color(0.85f, 0.85f, 0.9f);
      Widgets.Label(headerRect, "ArchoStorage_AttributesHeader".Translate());
      GUI.color = Color.white;

      Rect scrollOut = new(rect.x, headerRect.yMax + 2f, rect.width, rect.height - 28f);
      float lineH = 22f;
      Rect viewRect = new(0f, 0f, scrollOut.width - 16f, rows.Count * lineH);
      Widgets.BeginScrollView(scrollOut, ref _attrScrollPos, viewRect);

      for (int i = 0; i < rows.Count; i++)
      {
        Rect r = new(0f, i * lineH, viewRect.width, lineH);
        if (i % 2 == 1)
        {
          Widgets.DrawAltRect(r);
        }

        Rect kRect = new(r.x + 4f, r.y, viewRect.width * 0.42f, lineH);
        Rect vRect = new(kRect.xMax + 4f, r.y, viewRect.width - kRect.width - 12f, lineH);
        GUI.color = new Color(0.75f, 0.78f, 0.82f);
        Widgets.Label(kRect, rows[i].Key);
        GUI.color = Color.white;
        Text.Anchor = TextAnchor.UpperRight;
        Widgets.Label(vRect, rows[i].Value);
        Text.Anchor = TextAnchor.UpperLeft;
      }

      Widgets.EndScrollView();
    }

    private void DrawActionControls(Rect rect, StoredEntry entry)
    {
      Thing rep = entry.Snapshot.Representative;
      long available = entry.Snapshot.AvailableCount;
      int stackLimit = Mathf.Max(1, rep.def.stackLimit);
      long maxOneStack = Math.Min(stackLimit, available);

      // Quantity row
      Rect qtyLabelRect = new(rect.x, rect.y, 78f, 30f);
      Text.Anchor = TextAnchor.MiddleLeft;
      Widgets.Label(qtyLabelRect, "ArchoStorage_QuantityLabel".Translate());
      Text.Anchor = TextAnchor.UpperLeft;

      bool prevGuiEnabled = GUI.enabled;
      Rect qtyFieldRect = new(qtyLabelRect.xMax + 6f, rect.y, 90f, 30f);
      if (stackLimit > 1)
      {
        string raw = Widgets.TextField(qtyFieldRect, _quantityInput);
        _quantityInput = QuantityResolver.SanitizeNumericInput(raw);
      }
      else
      {
        GUI.enabled = false;
        Widgets.TextField(qtyFieldRect, "1");
        GUI.enabled = prevGuiEnabled;
      }

      if (_cachedQuantityNoticeMax != maxOneStack)
      {
        _cachedQuantityNoticeMax = maxOneStack;
        _cachedQuantityNoticeText = "ArchoStorage_QuantityNotice".Translate(maxOneStack.ToString("N0"));
      }

      Rect noticeRect = new(qtyFieldRect.xMax + 10f, rect.y, rect.xMax - qtyFieldRect.xMax - 10f, 30f);
      Text.Font = GameFont.Tiny;
      Text.Anchor = TextAnchor.MiddleLeft;
      GUI.color = new Color(0.8f, 0.85f, 0.9f);
      Widgets.Label(noticeRect, _cachedQuantityNoticeText);
      GUI.color = Color.white;
      Text.Font = GameFont.Small;
      Text.Anchor = TextAnchor.UpperLeft;

      // Buttons row
      float btnY = rect.y + 42f;
      float btnH = 38f;
      float gap = 8f;
      float btnW = (rect.width - (gap * 2f)) / 3f;

      Rect retrieveRect = new(rect.x, btnY, btnW, btnH);
      Rect equipRect = new(retrieveRect.xMax + gap, btnY, btnW, btnH);
      Rect sidearmRect = new(equipRect.xMax + gap, btnY, btnW, btnH);

      bool ownerValid = !entry.Owner.Destroyed && entry.Owner.Spawned;
      bool canRetrieve = ownerValid && available > 0;
      bool canEquip = canRetrieve && IsEquippableItem(rep);
      bool canSidearm = canRetrieve && _sidearmBridge.IsValidSidearmItem(rep);

      GUI.enabled = prevGuiEnabled && canRetrieve;
      if (Widgets.ButtonText(retrieveRect, "ArchoStorage_ButtonRetrieve".Translate()))
      {
        long qty = QuantityResolver.ResolveRetrieveQuantity(_quantityInput, stackLimit, available);
        if (qty > 0)
        {
          string itemLabel = entry.DisplayLabel;
          long retrieved = entry.Owner.RetrieveAndSpawn(entry.Snapshot.Key, qty);
          if (retrieved > 0)
          {
            Messages.Message(
              "ArchoStorage_RetrievedMessage".Translate(itemLabel, retrieved.ToString("N0")),
              entry.Owner,
              MessageTypeDefOf.TaskCompletion,
              historical: false);
          }

          RebuildEntries();
        }
      }

      GUI.enabled = prevGuiEnabled && canEquip;
      if (Widgets.ButtonText(equipRect, "ArchoStorage_ButtonEquip".Translate()))
      {
        OpenColonistEquipMenu(entry, asSidearm: false);
      }

      GUI.enabled = prevGuiEnabled && canSidearm;
      if (Widgets.ButtonText(sidearmRect, "ArchoStorage_ButtonEquipSidearm".Translate()))
      {
        OpenColonistEquipMenu(entry, asSidearm: true);
      }

      GUI.enabled = prevGuiEnabled;
    }

    private void OpenColonistEquipMenu(StoredEntry entry, bool asSidearm)
    {
      Map? map = entry.Owner.Map;
      Thing rep = entry.Snapshot.Representative;
      var options = new List<FloatMenuOption>();

      if (map?.mapPawns != null)
      {
        foreach (Pawn pawn in map.mapPawns.FreeColonistsSpawned)
        {
          if (!IsPawnEligible(pawn, rep, asSidearm))
          {
            continue;
          }

          Pawn localPawn = pawn;
          options.Add(new FloatMenuOption(localPawn.LabelShortCap, () =>
          {
            OrderPawnEquip(localPawn, entry, asSidearm);
          }));
        }
      }

      if (options.Count == 0)
      {
        options.Add(new FloatMenuOption("ArchoStorage_NoEligibleColonists".Translate(), null));
      }

      Find.WindowStack.Add(new FloatMenu(options));
    }

    private void OrderPawnEquip(Pawn pawn, StoredEntry entry, bool asSidearm)
    {
      if (entry.Owner.Destroyed || !entry.Owner.Spawned)
      {
        RebuildEntries();
        return;
      }

      JobDef? jobDef = DefDatabase<JobDef>.GetNamedSilentFail(
        asSidearm ? "ArchoStorage_EquipSidearmFromStorage" : "ArchoStorage_EquipFromStorage");
      if (jobDef == null)
      {
        return;
      }

      Job job = JobMaker.MakeJob(jobDef, entry.Owner, entry.Snapshot.Representative);
      if (pawn.jobs != null && pawn.jobs.TryTakeOrderedJob(job, JobTag.Misc))
      {
        string msgKey = asSidearm ? "ArchoStorage_SidearmOrderedMessage" : "ArchoStorage_EquipOrderedMessage";
        Messages.Message(
          msgKey.Translate(pawn.LabelShortCap, entry.DisplayLabel),
          pawn,
          MessageTypeDefOf.TaskCompletion,
          historical: false);
        RebuildEntries();
      }
    }

    private static bool IsEquippableItem(Thing item)
    {
      return item.def.IsApparel || item.def.IsWeapon || item.TryGetComp<CompEquippable>() != null;
    }

    private bool IsPawnEligible(Pawn pawn, Thing item, bool asSidearm)
    {
      if (pawn == null || pawn.Dead || pawn.Downed || !pawn.IsColonistPlayerControlled)
      {
        return false;
      }

      if (asSidearm)
      {
        return _sidearmBridge.CanPawnEquipSidearm(pawn, item);
      }

      if (CompBiocodable.IsBiocoded(item) && !CompBiocodable.IsBiocodedFor(item, pawn))
      {
        return false;
      }

      if (item.def.IsApparel)
      {
        return pawn.apparel != null && ApparelUtility.HasPartsToWear(pawn, item.def);
      }

      if (item.def.IsWeapon && pawn.WorkTagIsDisabled(WorkTags.Violent))
      {
        return false;
      }

      return pawn.equipment != null;
    }

    private static List<KeyValuePair<string, string>> BuildAttributeRows(
      StorageBucketSnapshot<Thing> snap,
      Thing rep)
    {
      var rows = new List<KeyValuePair<string, string>>();
      Thing inner = rep.GetInnerIfMinified() ?? rep;
      bool isWrapped = !ReferenceEquals(inner, rep);

      string category = inner.def.FirstThingCategory?.LabelCap.ToString()
        ?? rep.def.FirstThingCategory?.LabelCap.ToString()
        ?? "ArchoStorage_AttrNone".Translate().ToString();
      rows.Add(new("ArchoStorage_AttrCategory".Translate(), category));

      ThingDef? stuff = inner.Stuff ?? rep.Stuff;
      if (stuff != null)
      {
        rows.Add(new("ArchoStorage_AttrStuff".Translate(), stuff.LabelCap));
      }

      if (inner.TryGetQuality(out QualityCategory qc) || rep.TryGetQuality(out qc))
      {
        rows.Add(new("ArchoStorage_AttrQuality".Translate(), qc.GetLabel()));
      }

      if (inner.def.useHitPoints)
      {
        rows.Add(new("ArchoStorage_AttrHitPoints".Translate(), $"{inner.HitPoints} / {inner.MaxHitPoints}"));
      }

      rows.Add(new(
        "ArchoStorage_AttrMarketValue".Translate(),
        "ArchoStorage_AttrMarketValueFormat".Translate(
          ((float)snap.UnitMarketValue).ToStringMoney(),
          ((float)snap.TotalMarketValue).ToStringMoney())));

      rows.Add(new("ArchoStorage_AttrMass".Translate(), $"{rep.GetStatValue(StatDefOf.Mass):0.##} kg"));
      rows.Add(new("ArchoStorage_AttrStackLimit".Translate(), snap.StackLimit.ToString("N0")));

      Apparel? ap = inner as Apparel ?? rep as Apparel;
      if (ap != null && ap.WornByCorpse)
      {
        rows.Add(new("ArchoStorage_AttrTainted".Translate(), "ArchoStorage_AttrYes".Translate()));
      }

      CompBiocodable? bio = ItemGroupKeyFactory.TryGetCompOnInnerOrOuter<CompBiocodable>(rep, inner, isWrapped);
      if (bio != null && bio.Biocoded)
      {
        rows.Add(new("ArchoStorage_AttrBiocoded".Translate(), bio.CodedPawnLabel ?? "ArchoStorage_AttrYes".Translate().ToString()));
      }

      CompRottable? rot = ItemGroupKeyFactory.TryGetCompOnInnerOrOuter<CompRottable>(rep, inner, isWrapped);
      if (rot != null)
      {
        rows.Add(new("ArchoStorage_AttrRotState".Translate(), $"{rot.Stage} ({rot.RotProgressPct:P0})"));
      }

      if (inner.def.IsIngestible)
      {
        float nutrition = inner.GetStatValue(StatDefOf.Nutrition);
        if (nutrition > 0f)
        {
          rows.Add(new("ArchoStorage_AttrNutrition".Translate(), nutrition.ToString("0.##")));
        }
      }

      if (inner.def.IsApparel)
      {
        float sharp = inner.GetStatValue(StatDefOf.ArmorRating_Sharp);
        float blunt = inner.GetStatValue(StatDefOf.ArmorRating_Blunt);
        float heat = inner.GetStatValue(StatDefOf.ArmorRating_Heat);
        rows.Add(new("ArchoStorage_AttrArmor".Translate(), $"{sharp:P0} / {blunt:P0} / {heat:P0}"));
      }

      return rows;
    }

    private List<KeyValuePair<string, string>> GetCachedAttributeRows(StoredEntry entry)
    {
      StorageBucketSnapshot<Thing> snap = entry.Snapshot;
      Thing rep = snap.Representative;
      float rotPct = snap.IsPerishable ? ReadRotProgressPct(rep) : -1f;

      if (ReferenceEquals(_cachedAttrEntry, entry)
        && _cachedAttrRows != null
        && ReferenceEquals(_cachedAttrRep, rep)
        && _cachedAttrTotalCount == snap.TotalCount
        && _cachedAttrUnitMarketValue == snap.UnitMarketValue
        && (!snap.IsPerishable || Mathf.Abs(rotPct - _cachedAttrRotPct) < 0.005f))
      {
        return _cachedAttrRows;
      }

      _cachedAttrEntry = entry;
      _cachedAttrRep = rep;
      _cachedAttrTotalCount = snap.TotalCount;
      _cachedAttrUnitMarketValue = snap.UnitMarketValue;
      _cachedAttrRotPct = rotPct;
      _cachedAttrRows = BuildAttributeRows(snap, rep);
      return _cachedAttrRows;
    }

    private static float ReadRotProgressPct(Thing rep)
    {
      CompRottable? rot = ItemGroupKeyFactory.TryGetCompOnItemOrInner<CompRottable>(rep);
      return rot?.RotProgressPct ?? -1f;
    }

    private void RefreshIfNeeded()
    {
      int currentTick = Find.TickManager?.TicksGame ?? 0;
      float currentRealtime = Time.realtimeSinceStartup;
      if (!_refreshCoordinator.IsCheckDue(currentTick, currentRealtime))
      {
        return;
      }

      PopulateCurrentSourceStates(_sourceStatesBuffer);
      SearchRefreshKind refreshKind = _refreshCoordinator.EvaluateChanges(
        currentTick,
        currentRealtime,
        _sourceStatesBuffer);

      if (refreshKind == SearchRefreshKind.CountsOnly)
      {
        if (!TryUpdateCountsOnly(currentTick, currentRealtime))
        {
          RebuildEntries(currentTick, currentRealtime);
        }
      }
      else if (refreshKind == SearchRefreshKind.FullRebuild)
      {
        RebuildEntries(currentTick, currentRealtime);
      }
    }

    private void PopulateCurrentSourceStates(CatalogSourceState[] buffer)
    {
      for (int i = 0; i < _buildings.Count; i++)
      {
        Building_ArchoStorage b = _buildings[i];
        if (b == null || b.Destroyed || !b.Spawned)
        {
          buffer[i] = CatalogSourceState.Invalid;
        }
        else
        {
          StorageCatalog<Thing> catalog = b.Catalog;
          buffer[i] = new CatalogSourceState(true, catalog.Version, catalog.StructureVersion);
        }
      }
    }

    private bool TryUpdateCountsOnly(int currentTick, float currentRealtime)
    {
      for (int i = 0; i < _buildings.Count; i++)
      {
        Building_ArchoStorage b = _buildings[i];
        if (b == null || b.Destroyed || !b.Spawned)
        {
          if (_sourceStatesBuffer[i].IsValid)
          {
            return false;
          }

          _sourceStatesBuffer[i] = CatalogSourceState.Invalid;
          continue;
        }

        long expectedStructVer = _sourceStatesBuffer[i].StructureVersion;
        IReadOnlyList<StorageBucketSnapshot<Thing>> snapshots = b.Catalog.GetSnapshots(
          out long actualVer,
          out long actualStructVer);

        if (actualStructVer != expectedStructVer)
        {
          return false;
        }

        _sourceStatesBuffer[i] = new CatalogSourceState(true, actualVer, actualStructVer);

        for (int j = 0; j < snapshots.Count; j++)
        {
          StorageBucketSnapshot<Thing> snapshot = snapshots[j];
          if (!_entryCache.TryGetValue(new EntryCacheKey(b, snapshot.Key), out StoredEntry? entry)
            || !ReferenceEquals(entry.Snapshot.Representative, snapshot.Representative))
          {
            return false;
          }

          entry.Snapshot = snapshot;
        }
      }

      _refreshCoordinator.RecordAppliedStates(currentTick, currentRealtime, _sourceStatesBuffer);
      return true;
    }

    private void RebuildEntries(int? currentTick = null, float? currentRealtime = null)
    {
      int tick = currentTick ?? (Find.TickManager?.TicksGame ?? 0);
      float realtime = currentRealtime ?? Time.realtimeSinceStartup;

      ItemGroupKey? prevKey = _selectedEntry?.Snapshot.Key;
      Building_ArchoStorage? prevOwner = _selectedEntry?.Owner;

      Dictionary<EntryCacheKey, StoredEntry> nextCache = _entryCacheScratch;
      nextCache.Clear();
      _allEntries.Clear();
      _categorySet.Clear();

      for (int i = 0; i < _buildings.Count; i++)
      {
        Building_ArchoStorage b = _buildings[i];
        if (b == null || b.Destroyed || !b.Spawned)
        {
          _sourceStatesBuffer[i] = CatalogSourceState.Invalid;
          continue;
        }

        IReadOnlyList<StorageBucketSnapshot<Thing>> snapshots = b.Catalog.GetSnapshots(
          out long actualVer,
          out long actualStructVer);
        _sourceStatesBuffer[i] = new CatalogSourceState(true, actualVer, actualStructVer);

        for (int j = 0; j < snapshots.Count; j++)
        {
          StorageBucketSnapshot<Thing> snapshot = snapshots[j];
          var cacheKey = new EntryCacheKey(b, snapshot.Key);
          if (_entryCache.TryGetValue(cacheKey, out StoredEntry? entry)
            && ReferenceEquals(entry.Snapshot.Representative, snapshot.Representative))
          {
            entry.Snapshot = snapshot;
          }
          else
          {
            entry = new StoredEntry(b, snapshot);
          }

          nextCache[cacheKey] = entry;
          _allEntries.Add(entry);
          for (int c = 0; c < entry.Categories.Count; c++)
          {
            _categorySet.Add(entry.Categories[c]);
          }
        }
      }

      _entryCacheScratch = _entryCache;
      _entryCache = nextCache;
      _entryCacheScratch.Clear();

      _allEntries.Sort(static (a, b) => string.Compare(a.DisplayLabel, b.DisplayLabel, StringComparison.OrdinalIgnoreCase));

      _availableCategories.Clear();
      foreach (ThingCategoryDef category in _categorySet)
      {
        _availableCategories.Add(category);
      }

      _availableCategories.Sort(static (a, b) => string.Compare(a.label, b.label, StringComparison.OrdinalIgnoreCase));

      if (_selectedCategory != null && !_categorySet.Contains(_selectedCategory))
      {
        _selectedCategory = null;
      }

      ApplyFilter(prevOwner, prevKey);
      if (_selectedEntry == null)
      {
        _cachedAttrEntry = null;
        _cachedAttrRep = null;
        _cachedAttrRows = null;
      }

      _refreshCoordinator.RecordAppliedStates(tick, realtime, _sourceStatesBuffer);
    }

    private void ApplyFilter(Building_ArchoStorage? preferredOwner = null, ItemGroupKey? preferredKey = null)
    {
      _filteredEntries.Clear();
      string kw = _searchKeyword.Trim();
      bool hasKw = kw.Length > 0;

      Building_ArchoStorage? targetOwner = preferredOwner ?? _selectedEntry?.Owner;
      ItemGroupKey? targetKey = preferredKey ?? _selectedEntry?.Snapshot.Key;
      StoredEntry? matchedSelection = null;

      for (int i = 0; i < _allEntries.Count; i++)
      {
        StoredEntry entry = _allEntries[i];
        if (_selectedCategory != null && !entry.HasCategory(_selectedCategory))
        {
          continue;
        }

        if (hasKw && entry.SearchCorpus.IndexOf(kw, StringComparison.OrdinalIgnoreCase) < 0)
        {
          continue;
        }

        _filteredEntries.Add(entry);
        if (matchedSelection == null
          && targetKey.HasValue
          && targetOwner != null
          && ReferenceEquals(entry.Owner, targetOwner)
          && entry.Snapshot.Key.Equals(targetKey.Value))
        {
          matchedSelection = entry;
        }
      }

      _selectedEntry = matchedSelection;
    }
  }
}
