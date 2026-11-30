using GrimPlanner.App.Painting;
using GrimPlanner.App.Services;
using GrimPlanner.Core.Army;
using GrimPlanner.Core.Collection;
using GrimPlanner.Core.Painting;
using GrimPlanner.Core.Kitbash;
using GrimPlanner.Core.Library;
using GrimPlanner.Core.Settings;
using Godot;

namespace GrimPlanner.App.Army;

/// <summary>
/// The army tab: saved lists on the left; the open list in the middle (units, points, warnings);
/// on the right the catalogue's datasheets and the selected unit (size, wargear, the library model and
/// build that stand for it). Lists are never blocked: problems show as warnings. Each list belongs to
/// one game (Warhammer 40,000, Epic Armageddon, Legions Imperialis or an imported one) and offers
/// only that game's catalogues and library models of its scale.
/// </summary>
public partial class ArmyView : HSplitContainer
{
    private KitbashStore _store = null!;
    private Func<Catalog> _catalog = null!;
    private Func<AppSettings> _settings = null!;
    private Action<GameSystem, string> _saveGameDataUrl = null!;

    private IReadOnlyList<GameDataFile> _files = Array.Empty<GameDataFile>();
    private ArmyData? _data;
    private string? _dataFor;
    private ArmyList? _list;
    private ListUnit? _unit;
    private readonly List<Datasheet> _shownSheets = new();
    /// <summary>The catalogues of the open list's game.</summary>
    private readonly List<GameDataFile> _catalogues = new();
    /// <summary>The catalogues of every game that is switched on.</summary>
    private readonly List<GameDataFile> _allCatalogues = new();
    private readonly List<SystemChoice> _choices = new();
    /// <summary>A game the user was sent to get data for, to start a list in once it is there.</summary>
    private SystemChoice? _pending;
    private readonly List<ArmySummary> _savedLists = new();
    private readonly List<BuildSummary> _builds = new();
    private readonly List<ModelEntry> _models = new();
    private bool _filling;
    private int _loadGeneration;

    private ItemList _lists = null!;
    private LineEdit _name = null!;
    private Label _systemName = null!;
    private PopupMenu _newMenu = null!;
    private OptionButton _catalogue = null!;
    private SpinBox _limit = null!;
    private Tree _units = null!;
    private Label _total = null!;
    private ItemList _warnings = null!;
    private Label _status = null!;
    private LineEdit _sheetSearch = null!;
    private ItemList _sheets = null!;
    private RichTextLabel _sheetText = null!;
    private VBoxContainer _unitBox = null!;
    private OptionButton _size = null!;
    private VBoxContainer _wargear = null!;
    private OptionButton _model = null!;
    private OptionButton _build = null!;
    private LineEdit _notes = null!;
    private GameDataDialog _dataDialog = null!;
    private OptionButton? _unitStatus;
    private Label? _progress;
    private ItemList? _todo;
    private FileDialog? _exportDialog;
    private string _exportKind = "text";
    private AcceptDialog? _shopping;
    private InventoryDialog? _inventory;
    private RichTextLabel? _shoppingText;

    public void Setup(KitbashStore store, Func<Catalog> catalog, Func<AppSettings> settings, Action<GameSystem, string> saveGameDataUrl)
    {
        _store = store;
        _catalog = catalog;
        _settings = settings;
        _saveGameDataUrl = saveGameDataUrl;
    }

    /// <summary>The list being edited, so a rebuilt interface (language change) can carry it over.</summary>
    public ArmyList? CurrentList => _list;

    /// <summary>Opens this list as soon as the view is ready (used after the interface is rebuilt).</summary>
    public void Restore(ArmyList? list) => _list = list;

    /// <summary>A new list takes its points limit from the game data once that is read.</summary>
    private bool _limitFromData;

    public override void _Ready()
    {
        SizeFlagsVertical = SizeFlags.ExpandFill;
        SplitOffsets = new[] { 240 };
        AddChild(BuildLeft());
        var right = new HSplitContainer { SplitOffsets = new[] { -380 } };
        AddChild(right);
        right.AddChild(BuildMiddle());
        right.AddChild(BuildRight());
        if (_settings().ListExportEnabled)
        {
            _exportDialog = new FileDialog { FileMode = FileDialog.FileModeEnum.SaveFile, Access = FileDialog.AccessEnum.Filesystem, UseNativeDialog = true };
            _exportDialog.FileSelected += Export;
            AddChild(_exportDialog);
        }
        if (_settings().InventoryEnabled)
        {
            _shopping = new AcceptDialog { Title = Localization.T("collection.shopping_title") };
            _shoppingText = new RichTextLabel { BbcodeEnabled = true, CustomMinimumSize = new Vector2(560, 420), SelectionEnabled = true };
            _shopping.AddChild(_shoppingText);
            AddChild(_shopping);
            _inventory = new InventoryDialog();
            AddChild(_inventory);
        }
        _dataDialog = new GameDataDialog();
        _dataDialog.Changed += ReloadFiles;
        _dataDialog.VisibilityChanged += () =>
        {
            if (!_dataDialog.Visible)
            {
                _pending = null; // closed without getting the data
            }
        };
        AddChild(_dataDialog);
        _newMenu = new PopupMenu();
        _newMenu.IdPressed += id =>
        {
            if (id >= 0 && id < _choices.Count)
            {
                StartList(_choices[(int)id]);
            }
        };
        AddChild(_newMenu);
        ReloadFiles();
        RefreshLists();
        ShowList();
    }

    /// <summary>
    /// Developer aid (--army-demo "catalogue"): a new list for the first catalogue whose name contains
    /// the text, with a few units added through the same code as the buttons.
    /// </summary>
    public async void Demo(string catalogue)
    {
        var found = _allCatalogues.FirstOrDefault(c => c.Name.Contains(catalogue, StringComparison.OrdinalIgnoreCase));
        if (found is null)
        {
            _status.Text = $"no catalogue matching {catalogue}";
            return;
        }
        StartList(ChoiceOf(found));
        var index = _catalogues.FindIndex(c => c.Id == found.Id);
        _catalogue.Select(index);
        ChooseCatalogue(index);
        for (var wait = 0; wait < 100 && _data is null; wait++)
        {
            await ToSignal(GetTree().CreateTimer(0.1), SceneTreeTimer.SignalName.Timeout);
        }
        foreach (var name in new[] { "Captain", "Intercessor Squad", "Intercessor Squad", "Terminator Squad" })
        {
            _sheetSearch.Text = name;
            FillSheets();
            var exact = _shownSheets.FindIndex(s => s.Name == name);
            if (exact >= 0)
            {
                AddSheet(exact);
            }
        }
        if (_list?.Units.Count > 1)
        {
            _list.Units[1].Models = 10;
            _unit = _list.Units[1];
            Changed();
            FillUnitEditor();
        }
        _sheetSearch.Text = "Intercessor";
        FillSheets();
        ShowSheet(Math.Max(0, _shownSheets.FindIndex(s => s.Name == "Intercessor Squad")));
    }

    /// <summary>A model's collection status changed in the library: progress follows.</summary>
    public void CollectionChanged() => ShowReport();

    private void ShowProgress()
    {
        if (_progress is null || _todo is null)
        {
            return;
        }
        _todo.Clear();
        if (_list is null)
        {
            _progress.Text = string.Empty;
            return;
        }
        var statuses = _store.ModelStatuses();
        var buildModels = _store.ListBuilds().ToDictionary(b => b.Id, b => b.ModelId);
        var progress = ArmyProgress.For(_list, id => statuses.TryGetValue(id, out var status) ? status : null,
            build => buildModels.TryGetValue(build, out var model) ? model : null);
        var (painted, total) = ArmyProgress.Summary(progress);
        _progress.Text = Localization.T("collection.progress", painted, total);
        foreach (var item in progress.Where(p => p.Next is not null))
        {
            _todo.AddItem(Localization.T("collection.next." + item.Next, item.Unit));
        }
    }

    private void AskExport(string kind, string filter)
    {
        if (_exportDialog is null)
        {
            return;
        }
        if (_list is null)
        {
            _status.Text = Localization.T("army.no_list");
            return;
        }
        if (kind == "rosz" && _data is null)
        {
            _status.Text = Localization.T("army.no_data");
            return;
        }
        _exportKind = kind;
        _exportDialog.Filters = new[] { filter };
        _exportDialog.CurrentFile = ListExport.SafeFileName(_list.Name) + (kind == "text" ? ".txt" : "." + kind);
        _exportDialog.PopupCentered(new Vector2I(800, 560));
    }

    private async void Export(string file)
    {
        if (_list is null)
        {
            return;
        }
        var list = _list;
        var data = _data;
        var report = ArmyCheck.Check(list, data, id => _store.GetBuild(id));
        var lines = ListExport.Lines(list, data, report, w => Localization.T("army.warn." + w.Code, w.Args.ToArray()));
        var kind = _exportKind;
        try
        {
            // the roster reads the live list: built here on the main thread, only written on a worker
            var roster = kind == "rosz" && data is not null ? ListExport.Rosz(list, data, report) : null;
            await Task.Run(() =>
            {
                switch (kind)
                {
                    case "pdf":
                        System.IO.File.WriteAllBytes(file, ListExport.Pdf(list.Name, lines));
                        break;
                    case "rosz":
                        System.IO.File.WriteAllBytes(file, roster!);
                        break;
                    default:
                        System.IO.File.WriteAllText(file, ListExport.Text(list.Name, lines));
                        break;
                }
            });
            if (IsInstanceValid(this))
            {
                _status.Text = Localization.T("army.exported", System.IO.Path.GetFileName(file));
            }
        }
        catch (Exception error)
        {
            if (IsInstanceValid(this))
            {
                _status.Text = Localization.T("status.warning", error.Message);
            }
        }
    }

    /// <summary>The paints the list's linked builds use that are not on the user's shelf.</summary>
    private void ShowShopping()
    {
        if (_list is null || _shopping is null || _shoppingText is null)
        {
            return;
        }
        var catalog = _store.LoadPaintCatalog();
        var schemes = _store.LoadSchemes();
        var regions = new Dictionary<string, PartRegions?>(StringComparer.Ordinal); // each part decoded once
        PartRegions? RegionsOf(string key) => regions.TryGetValue(key, out var known) ? known : regions[key] = _store.GetRegions(key);
        var needed = new List<string>();
        var builds = 0;
        foreach (var buildId in _list.Units.Select(u => u.BuildId).Where(b => b is not null).Select(b => b!.Value).Distinct())
        {
            if (_store.GetBuild(buildId) is not { } build)
            {
                continue;
            }
            builds++;
            var scheme = SchemeLibrary.ForBuild(build, schemes, id => _catalog().Models.FirstOrDefault(m => m.Id == id)?.Tags.Values ?? Enumerable.Empty<string>());
            var guide = PaintGuide.ForKnown(build, scheme, RegionsOf, node => _catalog().FindPart(node.FilePath)?.Type ?? GrimPlanner.Core.Library.PartType.Other);
            needed.AddRange(PaintGuide.PaintsUsed(guide));
        }
        var text = new System.Text.StringBuilder();
        if (builds == 0)
        {
            text.AppendLine(Localization.T("collection.no_builds"));
        }
        else
        {
            var items = ShoppingList.For(needed, _store.OwnedPaints(), catalog);
            if (items.Count == 0)
            {
                text.AppendLine(Localization.T("collection.nothing_to_buy"));
            }
            foreach (var brand in items.GroupBy(i => i.Paint?.Brand ?? "?"))
            {
                text.AppendLine($"[b]{brand.Key.Replace("[", "[lb]")}[/b]");
                foreach (var item in brand)
                {
                    var name = item.Paint?.DisplayName ?? Localization.T("collection.unknown_paint", item.PaintId);
                    text.AppendLine($"  [color={item.Paint?.Hex ?? "#808080"}]■[/color] {name.Replace("[", "[lb]")}");
                }
            }
        }
        _shoppingText.Text = text.ToString();
        _shopping.PopupCentered();
    }

    /// <summary>Called when the library was scanned again: the model picker follows.</summary>
    public void LibraryChanged() => FillUnitEditor();

    /// <summary>The open list is a copy: give its units the new ids of moved models, or saving it would write the old ones back.</summary>
    public void FollowMovedModels(IReadOnlyDictionary<string, string> moves)
    {
        foreach (var unit in _list?.Units ?? Enumerable.Empty<ListUnit>())
        {
            if (unit.ModelId is { } old && moves.TryGetValue(old, out var now))
            {
                unit.ModelId = now;
            }
        }
    }

    // ---------- layout ----------

    private Control BuildLeft()
    {
        var box = Column(240);
        box.AddChild(Heading("army.lists"));
        _lists = new ItemList { SizeFlagsVertical = SizeFlags.ExpandFill, SelectMode = ItemList.SelectModeEnum.Single };
        _lists.ItemActivated += index => OpenSaved((int)index);
        box.AddChild(_lists);
        var row = new HBoxContainer();
        row.AddChild(SmallButton("builder.open", () => OpenSaved(Selected(_lists))));
        row.AddChild(SmallButton("builder.delete", DeleteSaved));
        row.AddChild(SmallButton("builder.new", NewList));
        box.AddChild(row);
        box.AddChild(new HSeparator());
        box.AddChild(SmallButton("army.game_data", () => OpenGameData(_list is null ? GameSystems.Warhammer40k : ChoiceOf(_list).Known ?? GameSystems.Warhammer40k)));
        var credit = new LinkButton { Text = GameSystems.Warhammer40k.CreditName, Uri = GameSystems.Warhammer40k.CreditUrl };
        box.AddChild(credit);
        return Wrap(box);
    }

    private Control BuildMiddle()
    {
        var column = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        var bar = new HBoxContainer();
        _name = new LineEdit { PlaceholderText = Localization.T("army.name"), SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _name.TextChanged += text =>
        {
            if (_list is not null && !_filling)
            {
                _list.Name = text;
                _list.Touch();
            }
        };
        bar.AddChild(_name);
        _systemName = new Label();
        _systemName.AddThemeColorOverride("font_color", AppTheme.Muted);
        bar.AddChild(_systemName);
        _catalogue = new OptionButton { CustomMinimumSize = new Vector2(220, 0), ClipText = true };
        _catalogue.ItemSelected += index => ChooseCatalogue((int)index);
        bar.AddChild(_catalogue);
        _limit = new SpinBox { MinValue = 0, MaxValue = 100_000, Step = 25, Suffix = Localization.T("army.pts") };
        _limit.ValueChanged += value =>
        {
            if (_list is not null && !_filling)
            {
                _list.PointsLimit = (int)value;
                _limitFromData = false; // the user's own limit stays
                _list.Touch();
                ShowReport();
            }
        };
        bar.AddChild(_limit);
        bar.AddChild(SmallButton("builder.save", Save));
        column.AddChild(bar);

        _units = new Tree { Columns = 4, HideRoot = true, SizeFlagsVertical = SizeFlags.ExpandFill, ColumnTitlesVisible = true, SelectMode = Tree.SelectModeEnum.Row };
        _units.SetColumnTitle(0, Localization.T("army.unit"));
        _units.SetColumnTitle(1, Localization.T("army.models"));
        _units.SetColumnTitle(2, Localization.T("army.points"));
        _units.SetColumnTitle(3, Localization.T("army.represented_by"));
        _units.SetColumnExpand(1, false);
        _units.SetColumnExpand(2, false);
        _units.SetColumnCustomMinimumWidth(1, 70);
        _units.SetColumnCustomMinimumWidth(2, 80);
        _units.ItemSelected += () =>
        {
            if (!_filling && _units.GetSelected() is { } item && Guid.TryParse(item.GetMetadata(0).AsString(), out var id))
            {
                _unit = _list?.Units.FirstOrDefault(u => u.Id == id);
                FillUnitEditor();
            }
        };
        column.AddChild(_units);
        _total = new Label();
        _total.AddThemeFontSizeOverride("font_size", 16);
        column.AddChild(_total);
        _warnings = new ItemList { CustomMinimumSize = new Vector2(0, 110), SelectMode = ItemList.SelectModeEnum.Single };
        _warnings.AddThemeColorOverride("font_color", AppTheme.Accent);
        column.AddChild(_warnings);
        var tools = new HBoxContainer();
        if (_settings().ListExportEnabled)
        {
            tools.AddChild(SmallButton("army.export_text", () => AskExport("text", "*.txt ; Text")));
            tools.AddChild(SmallButton("army.export_pdf", () => AskExport("pdf", "*.pdf ; PDF")));
            tools.AddChild(SmallButton("army.export_roster", () => AskExport("rosz", "*.rosz ; BattleScribe roster")));
        }
        if (_settings().InventoryEnabled)
        {
            tools.AddChild(SmallButton("army.shopping", ShowShopping));
            tools.AddChild(SmallButton("paint.my_paints", () => _inventory!.Open(_store, _store.LoadPaintCatalog())));
        }
        if (tools.GetChildCount() > 0)
        {
            column.AddChild(tools);
        }
        if (_settings().CollectionEnabled)
        {
            _progress = new Label();
            column.AddChild(_progress);
            _todo = new ItemList { CustomMinimumSize = new Vector2(0, 90), SelectMode = ItemList.SelectModeEnum.Single };
            column.AddChild(_todo);
        }
        _status = new Label();
        _status.AddThemeColorOverride("font_color", AppTheme.Muted);
        column.AddChild(_status);
        return column;
    }

    private Control BuildRight()
    {
        var split = new VSplitContainer { CustomMinimumSize = new Vector2(380, 0), SplitOffsets = new[] { 330 } };
        var sheets = Column(360);
        sheets.AddChild(Heading("army.datasheets"));
        _sheetSearch = new LineEdit { PlaceholderText = Localization.T("army.search"), ClearButtonEnabled = true };
        _sheetSearch.TextChanged += _ => FillSheets();
        sheets.AddChild(_sheetSearch);
        _sheets = new ItemList { SizeFlagsVertical = SizeFlags.ExpandFill, SelectMode = ItemList.SelectModeEnum.Single };
        _sheets.ItemSelected += index => ShowSheet((int)index);
        _sheets.ItemActivated += index => AddSheet((int)index);
        sheets.AddChild(_sheets);
        sheets.AddChild(SmallButton("builder.add", () => AddSheet(Selected(_sheets))));
        _sheetText = new RichTextLabel { BbcodeEnabled = true, SizeFlagsVertical = SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(0, 120), SelectionEnabled = true };
        sheets.AddChild(_sheetText);
        split.AddChild(Wrap(sheets));

        _unitBox = Column(360);
        _unitBox.AddChild(Heading("army.selected_unit"));
        _unitBox.AddChild(Row("army.models", _size = new OptionButton()));
        _size.ItemSelected += index =>
        {
            if (_unit is not null && !_filling)
            {
                _unit.Models = _size.GetItemId((int)index);
                Changed();
            }
        };
        _wargear = new VBoxContainer();
        _unitBox.AddChild(_wargear);
        _unitBox.AddChild(Row("army.model", _model = new OptionButton { ClipText = true }));
        _model.ItemSelected += index => SetModel((int)index);
        _unitBox.AddChild(Row("army.build", _build = new OptionButton { ClipText = true }));
        _build.ItemSelected += index =>
        {
            if (_unit is not null && !_filling)
            {
                var i = (int)index - 1;
                _unit.BuildId = i >= 0 && i < _builds.Count ? _builds[i].Id : null;
                Changed();
            }
        };
        if (_settings().CollectionEnabled)
        {
            _unitStatus = new OptionButton();
            _unitStatus.AddItem(Localization.T("collection.follow"), 0);
            foreach (var status in Enum.GetValues<CollectionStatus>())
            {
                _unitStatus.AddItem(Localization.T("collection." + status), (int)status + 1);
            }
            _unitStatus.ItemSelected += index =>
            {
                if (_unit is not null && !_filling)
                {
                    var id = _unitStatus.GetItemId((int)index);
                    _unit.Status = id == 0 ? null : (CollectionStatus)(id - 1);
                    Changed();
                }
            };
            _unitBox.AddChild(Row("collection.status", _unitStatus));
        }
        _unitBox.AddChild(Row("army.notes", _notes = new LineEdit()));
        _notes.TextChanged += text =>
        {
            if (_unit is not null && !_filling)
            {
                _unit.Notes = string.IsNullOrWhiteSpace(text) ? null : text;
                _list?.Touch();
            }
        };
        var unitRow = new HBoxContainer();
        unitRow.AddChild(SmallButton("army.duplicate", DuplicateUnit));
        unitRow.AddChild(SmallButton("army.remove", RemoveUnit));
        _unitBox.AddChild(unitRow);
        var scroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        scroll.AddChild(_unitBox);
        split.AddChild(Wrap(scroll));
        return split;
    }

    // ---------- lists ----------

    /// <summary>The saved lists of the games that are switched on, each with its game.</summary>
    private void RefreshLists()
    {
        _savedLists.Clear();
        _lists.Clear();
        foreach (var summary in _store.ListArmyLists())
        {
            // the summary row has no game; the list itself records it
            var choice = _store.GetArmyList(summary.Id) is { } list ? ChoiceOf(list) : null;
            if (choice is not null && !Enabled(choice))
            {
                continue;
            }
            _savedLists.Add(summary);
            _lists.AddItem(choice is null ? $"{summary.Name}  ·  {summary.CatalogueName}" : $"{summary.Name}  ·  {summary.CatalogueName}  ·  {choice.DisplayName}");
        }
    }

    /// <summary>A new list: for the only game there is, or for the game the user picks.</summary>
    private void NewList()
    {
        var choices = Choices();
        if (choices.Count == 1)
        {
            StartList(choices[0]);
            return;
        }
        _choices.Clear();
        _choices.AddRange(choices);
        _newMenu.Clear();
        for (var i = 0; i < _choices.Count; i++)
        {
            var hasData = CataloguesOf(_choices[i]).Any();
            _newMenu.AddItem(hasData ? _choices[i].DisplayName : $"{_choices[i].DisplayName}  ({Localization.T("army.download")})", i);
        }
        _newMenu.Popup(new Rect2I(DisplayServer.MouseGetPosition(), Vector2I.Zero));
    }

    /// <summary>Starts a list for a game; without its data, the game data dialog opens for it first.</summary>
    private void StartList(SystemChoice choice)
    {
        var catalogues = CataloguesOf(choice).ToList();
        if (catalogues.Count == 0 && choice.Known is { } known)
        {
            OpenGameData(known);
            _pending = choice;
            _status.Text = Localization.T("army.get_data_first", known.Name);
            return;
        }
        var catalogue = catalogues.FirstOrDefault();
        _list = new ArmyList
        {
            Name = Localization.T("army.untitled"),
            SystemId = choice.SystemId,
            SystemName = choice.Name,
            CatalogueId = catalogue?.Id ?? string.Empty,
            CatalogueName = catalogue?.Name ?? string.Empty,
        };
        _unit = null;
        _limitFromData = true;
        ShowList();
    }

    private void OpenGameData(GameSystem shown) =>
        _dataDialog.Open(GameSystems.All.Where(s => _settings().GameSystemEnabled(s)).ToList(), shown, s => _settings().GameDataUrlFor(s), _saveGameDataUrl);

    private void OpenSaved(int index)
    {
        if (index < 0 || index >= _savedLists.Count)
        {
            return;
        }
        if (_store.GetArmyList(_savedLists[index].Id) is { } list)
        {
            _list = list;
            _unit = null;
            _limitFromData = false;
            ShowList();
        }
        else
        {
            _status.Text = Localization.T("army.unreadable");
        }
    }

    private void DeleteSaved()
    {
        var index = Selected(_lists);
        if (index < 0 || index >= _savedLists.Count)
        {
            return;
        }
        var summary = _savedLists[index];
        var confirm = new ConfirmationDialog { DialogText = Localization.T("builder.confirm_delete", summary.Name) };
        confirm.Confirmed += () =>
        {
            _store.DeleteArmyList(summary.Id);
            if (_list?.Id == summary.Id)
            {
                _list = null;
                _unit = null;
                _data = null;
                _dataFor = null;
                ShowList();
                FillSheets();
            }
            RefreshLists();
            confirm.QueueFree();
        };
        confirm.Canceled += () => confirm.QueueFree();
        AddChild(confirm);
        confirm.PopupCentered();
    }

    private void Save()
    {
        if (_list is null)
        {
            return;
        }
        if (_data is not null)
        {
            _list.SystemId = _data.SystemId;
            _list.SystemName = _data.SystemName;
        }
        _store.SaveArmyList(_list);
        RefreshLists();
        _status.Text = Localization.T("army.saved");
    }

    private void ChooseCatalogue(int index)
    {
        if (_list is null || _filling || index < 0 || index >= _catalogues.Count)
        {
            return;
        }
        _list.CatalogueId = _catalogues[index].Id;
        _list.CatalogueName = _catalogues[index].Name;
        _list.Touch();
        LoadData();
    }

    // ---------- game data ----------

    private void ReloadFiles()
    {
        _files = GameDataService.Files(AppPaths.GameDataFolder);
        _allCatalogues.Clear();
        _allCatalogues.AddRange(_files.Where(f => !f.IsGameSystem && !f.IsLibrary && Enabled(ChoiceOf(f))).OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase));
        _dataFor = null;
        _data = null;
        if (_pending is { } pending && CataloguesOf(pending).Any())
        {
            _pending = null;
            StartList(pending); // the data the new list waited for is here
            return;
        }
        ShowList();
    }

    // ---------- games ----------

    /// <summary>A game a list can be for: a known one (<see cref="GameSystems"/>) or one the user imported.</summary>
    private sealed record SystemChoice(GameSystem? Known, string SystemId, string Name)
    {
        public string Key => Known is null ? "imported:" + SystemId : Known.Key;
        public string DisplayName => Known?.Name ?? Name;
    }

    /// <summary>The game a game data file belongs to.</summary>
    private SystemChoice ChoiceOf(GameDataFile file)
    {
        var systemId = file.IsGameSystem ? file.Id : file.GameSystemId ?? string.Empty;
        var system = _files.FirstOrDefault(f => f.IsGameSystem && f.Id == systemId);
        var known = GameSystems.For(file, _files);
        return known is null
            ? new SystemChoice(null, systemId, system?.Name ?? systemId)
            : new SystemChoice(known, system?.Id ?? known.SystemIds[0], system?.Name ?? known.Name);
    }

    /// <summary>The game of a list; one saved before its data was read is placed by its catalogue.</summary>
    private SystemChoice ChoiceOf(ArmyList list)
    {
        if (string.IsNullOrEmpty(list.SystemId) && _files.FirstOrDefault(f => !f.IsGameSystem && f.Id == list.CatalogueId) is { } catalogue)
        {
            return ChoiceOf(catalogue);
        }
        var known = GameSystems.Of(list);
        return new SystemChoice(known, list.SystemId, string.IsNullOrEmpty(list.SystemName) ? known?.Name ?? string.Empty : list.SystemName);
    }

    private bool Enabled(SystemChoice choice) => choice.Known is null || _settings().GameSystemEnabled(choice.Known);

    private IEnumerable<GameDataFile> CataloguesOf(SystemChoice choice) => _allCatalogues.Where(c => ChoiceOf(c).Key == choice.Key);

    /// <summary>The games a new list can be for: every known game that is switched on, then imported ones.</summary>
    private List<SystemChoice> Choices()
    {
        var choices = GameSystems.All.Where(s => _settings().GameSystemEnabled(s))
            .Select(s => _files.FirstOrDefault(f => f.IsGameSystem && GameSystems.For(f.Id, f.Name) == s) is { } file
                ? new SystemChoice(s, file.Id, file.Name)
                : new SystemChoice(s, s.SystemIds[0], s.Name))
            .ToList();
        foreach (var imported in _allCatalogues.Select(ChoiceOf).Where(c => c.Known is null))
        {
            if (choices.All(c => c.Key != imported.Key))
            {
                choices.Add(imported);
            }
        }
        return choices;
    }

    /// <summary>The model scale of the open list's game ("" for normal scale).</summary>
    private string ListScale() => _list is null ? GameSystems.NormalScale : ChoiceOf(_list).Known?.Scale ?? GameSystems.NormalScale;

    private async void LoadData()
    {
        if (_list is null || string.IsNullOrEmpty(_list.CatalogueId))
        {
            _data = null;
            ShowReport();
            return;
        }
        var generation = ++_loadGeneration; // a load still running for another catalogue must not land here
        if (_dataFor == _list.CatalogueId && _data is not null)
        {
            ApplyDefaultLimit(_data);
            FillSheets();
            ShowReport();
            return;
        }
        var catalogueId = _list.CatalogueId;
        var files = _files;
        _status.Text = Localization.T("army.loading");
        try
        {
            var data = await Task.Run(() => CatalogueResolver.Resolve(files, catalogueId));
            if (!IsInstanceValid(this) || generation != _loadGeneration)
            {
                return;
            }
            _data = data;
            _dataFor = catalogueId;
            ApplyDefaultLimit(data);
            _status.Text = Localization.T("army.loaded", data.Datasheets.Count, data.CatalogueName);
        }
        catch (Exception error)
        {
            if (!IsInstanceValid(this) || generation != _loadGeneration)
            {
                return;
            }
            _data = null;
            _dataFor = null;
            _status.Text = Localization.T("status.warning", error.Message);
        }
        FillSheets();
        ShowReport();
        FillUnitEditor();
    }

    private void ApplyDefaultLimit(ArmyData data)
    {
        if (_limitFromData && _list is not null)
        {
            _limitFromData = false;
            _list.PointsLimit = data.DefaultPointsLimit;
            _filling = true;
            _limit.Value = _list.PointsLimit;
            _filling = false;
        }
    }

    // ---------- showing ----------

    private void ShowList()
    {
        _filling = true;
        try
        {
            _name.Text = _list?.Name ?? string.Empty;
            _name.Editable = _list is not null;
            _limit.Value = _list?.PointsLimit ?? 0;
            _limit.Editable = _list is not null;
            _catalogues.Clear();
            if (_list is not null)
            {
                var choice = ChoiceOf(_list);
                _catalogues.AddRange(CataloguesOf(choice));
                _systemName.Text = choice.DisplayName;
            }
            else
            {
                _systemName.Text = string.Empty;
            }
            _catalogue.Clear();
            for (var i = 0; i < _catalogues.Count; i++)
            {
                _catalogue.AddItem(_catalogues[i].Name, i);
            }
            var selected = _list is null ? -1 : _catalogues.FindIndex(c => c.Id == _list.CatalogueId);
            if (selected < 0 && _list is not null && !string.IsNullOrEmpty(_list.CatalogueName))
            {
                // the list's catalogue is not in the game data now: keep showing its name
                _catalogue.AddItem(_list.CatalogueName + " ?", _catalogues.Count);
                selected = _catalogue.ItemCount - 1;
            }
            _catalogue.Select(selected);
            _catalogue.Disabled = _list is null;
        }
        finally
        {
            _filling = false;
        }
        if (_list is null ? _allCatalogues.Count == 0 : _catalogues.Count == 0)
        {
            _status.Text = Localization.T("army.no_data");
        }
        LoadData();
        FillUnitEditor();
    }

    private void ShowReport()
    {
        _filling = true;
        try
        {
            _units.Clear();
            _warnings.Clear();
            if (_list is null)
            {
                _total.Text = string.Empty;
                ShowProgress(); // clears what the last list showed
                return;
            }
            var report = ArmyCheck.Check(_list, _data, id => _store.GetBuild(id));
            _builds.Clear();
            _builds.AddRange(_store.ListBuilds()); // the names column needs them before any unit is chosen
            var root = _units.CreateItem();
            var catalog = _catalog();
            foreach (var unit in _list.Units)
            {
                var item = _units.CreateItem(root);
                item.SetText(0, unit.Name);
                item.SetMetadata(0, unit.Id.ToString());
                item.SetText(1, unit.Models.ToString(System.Globalization.CultureInfo.InvariantCulture));
                item.SetText(2, report.UnitPoints.TryGetValue(unit.Id, out var points) ? points.ToString(System.Globalization.CultureInfo.InvariantCulture) : "?");
                var model = unit.ModelId is null ? null : catalog.Models.FirstOrDefault(m => m.Id == unit.ModelId)?.Name;
                var build = unit.BuildId is { } buildId ? _builds.FirstOrDefault(b => b.Id == buildId)?.Name : null;
                item.SetText(3, string.Join("  ·  ", new[] { model, build }.Where(s => s is not null)));
                if (report.Warnings.Any(w => w.UnitId == unit.Id))
                {
                    item.SetCustomColor(0, AppTheme.Accent);
                }
                if (unit == _unit)
                {
                    item.Select(0);
                }
            }
            _total.Text = Localization.T("army.total", report.Points, _list.PointsLimit);
            foreach (var warning in report.Warnings)
            {
                _warnings.AddItem(Localization.T("army.warn." + warning.Code, warning.Args.ToArray()));
            }
            ShowProgress();
        }
        finally
        {
            _filling = false;
        }
    }

    private void FillSheets()
    {
        _sheets.Clear();
        _shownSheets.Clear();
        if (_data is null)
        {
            return;
        }
        var words = GrimPlanner.Core.Text.TextTokens.Split(_sheetSearch.Text);
        foreach (var sheet in _data.Datasheets)
        {
            var tokens = GrimPlanner.Core.Text.TextTokens.Split(sheet.Name + " " + string.Join(" ", sheet.Categories));
            if (!words.All(w => tokens.Any(t => t.StartsWith(w, StringComparison.Ordinal))))
            {
                continue;
            }
            _shownSheets.Add(sheet);
            _sheets.AddItem($"{sheet.Name}  ·  {sheet.PointsFor(sheet.MinModels)} {Localization.T("army.pts")}");
        }
    }

    private void ShowSheet(int index)
    {
        if (index >= 0 && index < _shownSheets.Count)
        {
            _sheetText.Text = SheetText(_shownSheets[index]);
        }
    }

    private static string SheetText(Datasheet sheet)
    {
        static string E(string text) => text.Replace("[", "[lb]");
        var text = new System.Text.StringBuilder();
        text.AppendLine($"[b]{E(sheet.Name)}[/b]");
        var sizes = sheet.Sizes.Select(s => $"{s}: {sheet.PointsFor(s)}");
        text.AppendLine($"{Localization.T("army.models")}: {string.Join(", ", sizes)} {Localization.T("army.pts")}");
        if (sheet.Categories.Count > 0)
        {
            text.AppendLine($"[color=#8a8f98]{E(string.Join(", ", sheet.Categories))}[/color]");
        }
        foreach (var stats in sheet.Stats)
        {
            text.AppendLine($"[b]{E(stats.Name)}[/b]  " + string.Join("  ", stats.Values.Where(v => v.Value.Length > 0).Select(v => $"{E(v.Name)} {E(v.Value)}")));
        }
        if (sheet.Weapons.Count > 0)
        {
            text.AppendLine($"\n[b]{Localization.T("army.weapons")}[/b]");
            foreach (var weapon in sheet.Weapons)
            {
                text.AppendLine($"{E(weapon.Name)}: " + string.Join("  ", weapon.Values.Where(v => v.Value.Length > 0).Select(v => $"{E(v.Name)} {E(v.Value)}")));
            }
        }
        if (sheet.Abilities.Count > 0)
        {
            text.AppendLine($"\n[b]{Localization.T("army.abilities")}[/b]");
            foreach (var ability in sheet.Abilities)
            {
                text.AppendLine($"[i]{E(ability.Name)}[/i]: {E(ability.Text)}");
            }
        }
        return text.ToString();
    }

    private void FillUnitEditor()
    {
        _filling = true;
        try
        {
            foreach (var child in _wargear.GetChildren())
            {
                child.QueueFree();
            }
            var sheet = _unit is null ? null : _data?.Find(_unit.DatasheetId);
            _unitBox.Visible = _unit is not null;
            if (_unit is null)
            {
                return;
            }
            _size.Clear();
            var sizes = sheet?.Sizes ?? new[] { _unit.Models };
            foreach (var size in sizes.Union(new[] { _unit.Models }).OrderBy(s => s))
            {
                _size.AddItem(size.ToString(System.Globalization.CultureInfo.InvariantCulture), size);
            }
            _size.Select(_size.GetItemIndex(_unit.Models));
            foreach (var group in sheet?.Wargear ?? Array.Empty<WargearGroup>())
            {
                var picker = new OptionButton { ClipText = true };
                if (group.Min == 0)
                {
                    picker.AddItem(Localization.T("army.none"), 0);
                }
                for (var i = 0; i < group.Options.Count; i++)
                {
                    var option = group.Options[i];
                    picker.AddItem(option.Points > 0 ? $"{option.Name} (+{option.Points})" : option.Name, i + 1);
                }
                var chosen = _unit.Wargear.TryGetValue(group.Id, out var id) ? group.Options.ToList().FindIndex(o => o.Id == id) + 1 : 0;
                picker.Select(Math.Max(0, picker.GetItemIndex(chosen)));
                var g = group;
                picker.ItemSelected += index =>
                {
                    if (_unit is null || _filling)
                    {
                        return;
                    }
                    var option = picker.GetItemId((int)index) - 1;
                    if (option >= 0 && option < g.Options.Count)
                    {
                        _unit.Wargear[g.Id] = g.Options[option].Id;
                    }
                    else
                    {
                        _unit.Wargear.Remove(g.Id);
                    }
                    Changed();
                };
                // long owner and group names get their own line above the choice
                var label = new Label { Text = g.Owner == sheet?.Name ? g.Name : $"{g.Owner} · {g.Name}", ClipText = true };
                label.AddThemeColorOverride("font_color", AppTheme.Muted);
                picker.SizeFlagsHorizontal = SizeFlags.ExpandFill;
                _wargear.AddChild(label);
                _wargear.AddChild(picker);
            }

            _models.Clear();
            // only models of the list's scale (the one already linked stays, whatever its scale)
            var scale = ListScale();
            _models.AddRange(_catalog().Models
                .Where(m => m.Id == _unit.ModelId || GameSystems.ModelsAtScale(new[] { m }, scale).Any())
                .OrderBy(m => m.Name, StringComparer.OrdinalIgnoreCase));
            _model.Clear();
            _model.AddItem(Localization.T("army.none"), 0);
            for (var i = 0; i < _models.Count; i++)
            {
                _model.AddItem(_models[i].Name, i + 1);
            }
            _model.Select(_unit.ModelId is { } modelId ? Math.Max(0, _models.FindIndex(m => m.Id == modelId) + 1) : 0);

            _builds.Clear();
            _builds.AddRange(_store.ListBuilds());
            _build.Clear();
            _build.AddItem(Localization.T("army.none"), 0);
            for (var i = 0; i < _builds.Count; i++)
            {
                _build.AddItem(_builds[i].Name, i + 1);
            }
            _build.Select(_unit.BuildId is { } buildId ? Math.Max(0, _builds.FindIndex(b => b.Id == buildId) + 1) : 0);
            _notes.Text = _unit.Notes ?? string.Empty;
            _unitStatus?.Select(_unitStatus.GetItemIndex(_unit.Status is { } status ? (int)status + 1 : 0));
        }
        finally
        {
            _filling = false;
        }
    }

    // ---------- editing ----------

    private void AddSheet(int index)
    {
        if (index < 0 || index >= _shownSheets.Count)
        {
            return;
        }
        if (_list is null)
        {
            NewList();
        }
        if (_list is null || _list.Units.Count >= ArmyList.MaxUnits)
        {
            return;
        }
        var sheet = _shownSheets[index];
        _unit = _list.Add(sheet);
        // a library model linked to this datasheet before (a named character) is suggested again, if it is of the list's scale
        if (_store.ModelForDatasheet(_list.CatalogueId, sheet.Id) is { } modelId
            && (_catalog().Models.FirstOrDefault(m => m.Id == modelId) is not { } model || GameSystems.ModelsAtScale(new[] { model }, ListScale()).Any()))
        {
            _unit.ModelId = modelId;
        }
        Changed();
        FillUnitEditor();
    }

    private void SetModel(int index)
    {
        if (_unit is null || _filling || _list is null)
        {
            return;
        }
        var i = index - 1;
        _unit.ModelId = i >= 0 && i < _models.Count ? _models[i].Id : null;
        if (_unit.ModelId is { } modelId)
        {
            _store.LinkModel(modelId, _list.CatalogueId, _unit.DatasheetId);
        }
        Changed();
    }

    /// <summary>A copy of the unit: another squad of the same kind, so its collection status starts over.</summary>
    private void DuplicateUnit()
    {
        if (_list is null || _unit is null || _list.Units.Count >= ArmyList.MaxUnits)
        {
            return;
        }
        var copy = new ListUnit
        {
            DatasheetId = _unit.DatasheetId,
            Name = _unit.Name,
            Models = _unit.Models,
            Wargear = new Dictionary<string, string>(_unit.Wargear),
            ModelId = _unit.ModelId,
            BuildId = _unit.BuildId,
            Notes = _unit.Notes,
        };
        _list.Units.Insert(_list.Units.IndexOf(_unit) + 1, copy);
        _unit = copy;
        Changed();
        FillUnitEditor();
    }

    private void RemoveUnit()
    {
        if (_list is null || _unit is null)
        {
            return;
        }
        _list.Units.Remove(_unit);
        _unit = null;
        Changed();
        FillUnitEditor();
    }

    private void Changed()
    {
        _list?.Touch();
        ShowReport();
    }

    // ---------- helpers ----------

    private static int Selected(ItemList list) => list.GetSelectedItems() is { Length: > 0 } selected ? selected[0] : -1;

    private static VBoxContainer Column(int width)
    {
        var box = new VBoxContainer { CustomMinimumSize = new Vector2(width, 0), SizeFlagsHorizontal = SizeFlags.ExpandFill };
        box.AddThemeConstantOverride("separation", 6);
        return box;
    }

    private static PanelContainer Wrap(Control content)
    {
        var panel = new PanelContainer();
        var style = new StyleBoxFlat { BgColor = AppTheme.Panel };
        style.SetContentMarginAll(10);
        panel.AddThemeStyleboxOverride("panel", style);
        panel.AddChild(content);
        return panel;
    }

    private static Label Heading(string key)
    {
        var label = new Label { Text = Localization.T(key) };
        label.AddThemeColorOverride("font_color", AppTheme.Muted);
        return label;
    }

    private static Button SmallButton(string key, Action pressed)
    {
        var button = new Button { Text = Localization.T(key) };
        button.Pressed += pressed;
        return button;
    }

    private static HBoxContainer Row(string key, Control field)
    {
        var row = new HBoxContainer();
        row.AddChild(new Label { Text = Localization.T(key), CustomMinimumSize = new Vector2(120, 0), ClipText = true });
        field.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        row.AddChild(field);
        return row;
    }
}
