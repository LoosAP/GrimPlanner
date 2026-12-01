using GrimPlanner.App.Army;
using GrimPlanner.App.Builder;
using GrimPlanner.App.Services;
using GrimPlanner.App.Ui;
using GrimPlanner.App.Viewer;
using GrimPlanner.Core.Cache;
using GrimPlanner.Core.Kitbash;
using GrimPlanner.Core.Library;
using GrimPlanner.Core.Search;
using GrimPlanner.Core.Settings;
using Godot;

namespace GrimPlanner.App;

/// <summary>
/// The main window: library tree | result tiles | details and 3D preview. Owns the settings,
/// the catalog and the search; the panels only raise events.
/// </summary>
public partial class Main : Control
{
    private AppSettings _settings = new();
    private Catalog _catalog = Catalog.Empty;
    private CatalogSearch _search = new(Catalog.Empty);
    private CatalogQuery _filter = new();
    private bool _bitMode;
    private PartType? _partType;
    private int _scanGeneration;

    private ThumbnailRenderer _thumbnails = null!;
    private ThumbnailCache _thumbnailCache = null!;
    private LineEdit _searchBox = null!;
    private OptionButton _mode = null!;
    private OptionButton _type = null!;
    private LibraryTree _tree = null!;
    private ResultsGrid _results = null!;
    private DetailsPanel _details = null!;
    private ModelViewer _viewer = null!;
    private Label _status = null!;
    private Control _emptyState = null!;
    private Control _workspace = null!;
    private SettingsDialog _settingsDialog = null!;
    private FileDialog _firstFolderDialog = null!;
    private KitbashStore? _store;
    private string? _storeError;
    private PartCache _partCache = null!;
    private BuilderView? _builder;
    private ArmyView? _army;
    private TabBar? _view;
    private bool _inBuilder;
    private bool _inArmy;

    public override void _Ready()
    {
        var userArgs = OS.GetCmdlineUserArgs();
        if (userArgs.Contains("--smoke-test"))
        {
            CallDeferred(MethodName.RunSmokeTest);
            return;
        }

        _settings = AppSettings.Load(AppPaths.SettingsFile);
        Localization.Use(_settings.Language);
        Theme = AppTheme.Build();
        _thumbnailCache = new ThumbnailCache(AppPaths.ThumbnailFolder);
        _partCache = new PartCache();
        OpenStoreIfNeeded();
        BuildUi();
        StartScan();

        var timeout = Array.IndexOf(userArgs, "--timeout");
        if (timeout >= 0 && timeout + 1 < userArgs.Length && double.TryParse(userArgs[timeout + 1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var seconds) && seconds > 0)
        {
            // developer aid: a stuck scripted run ends with exit code 3 instead of waiting for ever
            GetTree().CreateTimer(seconds).Timeout += () => GetTree().Quit(3);
        }

        var capture = Array.IndexOf(userArgs, "--capture");
        if (capture >= 0 && capture + 2 < userArgs.Length)
        {
            var select = Array.IndexOf(userArgs, "--select");
            var index = select >= 0 && select + 1 < userArgs.Length && int.TryParse(userArgs[select + 1], out var i) ? i : -1;
            var build = Array.IndexOf(userArgs, "--build-model");
            var buildModel = build >= 0 && build + 1 < userArgs.Length ? userArgs[build + 1] : null;
            var render = Array.IndexOf(userArgs, "--render");
            _renderTo = render >= 0 && render + 1 < userArgs.Length ? userArgs[render + 1] : null;
            var armyDemo = Array.IndexOf(userArgs, "--army-demo");
            _armyDemo = armyDemo >= 0 && armyDemo + 1 < userArgs.Length ? userArgs[armyDemo + 1] : null;
            var add = Array.IndexOf(userArgs, "--add-part");
            var addPart = add >= 0 && add + 1 < userArgs.Length ? userArgs[add + 1] : null;
            var openBuild = Array.IndexOf(userArgs, "--open-build");
            _openBuild = openBuild >= 0 && openBuild + 1 < userArgs.Length ? userArgs[openBuild + 1] : null;
            var loadout = Array.IndexOf(userArgs, "--loadout");
            _loadout = loadout >= 0 && loadout + 1 < userArgs.Length ? userArgs[loadout + 1] : null;
            CaptureLater(userArgs[capture + 1], int.Parse(userArgs[capture + 2]), index, buildModel, addPart, userArgs.Contains("--paint"));
        }
    }

    private void RunSmokeTest() => GetTree().Quit(SmokeTest.Run());

    public override void _ExitTree() => _store?.Dispose();

    private bool BuilderAvailable => _settings.BuilderEnabled && _store is not null;

    private bool ArmyAvailable => _settings.ArmyEnabled && _store is not null;

    /// <summary>The database (builds, paint, army lists, collection) is opened only while a feature that needs it is on.</summary>
    private void OpenStoreIfNeeded()
    {
        // the paint inventory lives in paint mode and the army tab, so it needs one of those, not the store on its own
        if (!(_settings.BuilderEnabled || _settings.ArmyEnabled || _settings.CollectionEnabled) || _store is not null)
        {
            return;
        }
        try
        {
            _store = new KitbashStore(AppPaths.KitbashDatabase);
            _storeError = null;
        }
        catch (Exception error)
        {
            _storeError = error.Message; // the library still works; the builder stays off
        }
    }

    /// <summary>
    /// Developer aid for docs and checks without a desktop screenshot tool:
    /// "-- --capture shot.png 4000 [--select 3] [--build-model "Name" [--loadout "Sub"] | --open-build "Saved name"] [--paint] [--split "Part"]
    /// [--timeout 120]" waits for the scan, optionally selects a result or opens a model or a saved
    /// build in the builder, waits the given milliseconds, saves the window as PNG and quits.
    /// </summary>
    private string? _armyDemo;
    private string? _renderTo;
    private string? _openBuild;
    private string? _loadout;

    private async void CaptureLater(string path, int milliseconds, int selectIndex, string? buildModel, string? addPart, bool paint)
    {
        while (_catalog.Models.Count == 0 && _settings.LibraryRoots.Count > 0)
        {
            await ToSignal(GetTree().CreateTimer(0.2), SceneTreeTimer.SignalName.Timeout);
        }
        if (_armyDemo is not null && _army is not null && _view is not null)
        {
            _inArmy = true;
            _view.CurrentTab = ArmyTab;
            UpdateEmptyState();
            _army.Demo(_armyDemo);
        }
        if (selectIndex >= 0)
        {
            _results.Activate(selectIndex);
        }
        var saved = _openBuild is not null && _store is not null ? _store.ListBuilds().FirstOrDefault(b => b.Name == _openBuild) : null;
        if (saved is not null && _builder is not null && _store!.GetBuild(saved.Id) is { } savedBuild)
        {
            _inBuilder = true;
            if (_view is not null)
            {
                _view.CurrentTab = 1;
            }
            UpdateEmptyState();
            _builder.OpenNow(savedBuild);
            if (paint)
            {
                _builder.StartPainting();
            }
            var slide = Array.IndexOf(OS.GetCmdlineUserArgs(), "--slide");
            if (slide >= 0 && slide + 2 < OS.GetCmdlineUserArgs().Length)
            {
                await ToSignal(GetTree().CreateTimer(milliseconds / 2000.0), SceneTreeTimer.SignalName.Timeout);
                _builder.SlideDemo(OS.GetCmdlineUserArgs()[slide + 1], OS.GetCmdlineUserArgs()[slide + 2]);
            }
            if (addPart is not null)
            {
                await ToSignal(GetTree().CreateTimer(milliseconds / 2000.0), SceneTreeTimer.SignalName.Timeout);
                _builder.AddPartByName(addPart);
            }
            await SplitLater(milliseconds);
        }
        if (buildModel is not null && _builder is not null && _catalog.Models.FirstOrDefault(m => m.Name == buildModel) is { } model)
        {
            _inBuilder = true;
            if (_view is not null)
            {
                _view.CurrentTab = 1;
            }
            UpdateEmptyState();
            _builder.StartFromModel(model, _loadout == "?" ? null : _loadout ?? BuildStarter.Loadouts(model).FirstOrDefault()); // "?" shows the chooser
            if (paint)
            {
                _builder.StartPainting();
                if (OS.GetCmdlineUserArgs().Contains("--paint-demo"))
                {
                    await ToSignal(GetTree().CreateTimer(milliseconds / 2000.0), SceneTreeTimer.SignalName.Timeout);
                    _builder.PaintDemo();
                }
            }
            if (addPart is not null)
            {
                await ToSignal(GetTree().CreateTimer(milliseconds / 2000.0), SceneTreeTimer.SignalName.Timeout);
                _builder.AddPartByName(addPart);
            }
            await SplitLater(milliseconds);
        }
        await ToSignal(GetTree().CreateTimer(milliseconds / 1000.0), SceneTreeTimer.SignalName.Timeout);
        if (_renderTo is not null && _builder is not null)
        {
            _builder.RenderTo(_renderTo);
            await ToSignal(GetTree().CreateTimer(1.0), SceneTreeTimer.SignalName.Timeout);
        }
        QueueRedraw(); // low-processor mode only draws when something changed
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        GetViewport().GetTexture().GetImage().SavePng(path);
        GetTree().Quit();
    }

    /// <summary>Developer aid (--split "part" with --capture): splits a part of the open build halfway through the wait.</summary>
    private async Task SplitLater(int milliseconds)
    {
        var split = Array.IndexOf(OS.GetCmdlineUserArgs(), "--split");
        if (split >= 0 && split + 1 < OS.GetCmdlineUserArgs().Length && _builder is not null)
        {
            await ToSignal(GetTree().CreateTimer(milliseconds / 2000.0), SceneTreeTimer.SignalName.Timeout);
            _builder.SplitDemo(OS.GetCmdlineUserArgs()[split + 1]);
        }
    }

    private void BuildUi()
    {
        foreach (var child in GetChildren())
        {
            child.QueueFree();
        }

        var background = new Panel { MouseFilter = MouseFilterEnum.Ignore };
        background.SetAnchorsPreset(LayoutPreset.FullRect);
        background.AddThemeStyleboxOverride("panel", new StyleBoxFlat { BgColor = AppTheme.Background });
        AddChild(background);

        _thumbnails = new ThumbnailRenderer();
        AddChild(_thumbnails);
        _thumbnails.Configure(_thumbnailCache, _settings.ThumbnailSize, _settings.ThumbnailTriangles, _settings.ThumbnailMaxFileMegabytes * 1024L * 1024L);

        var layout = new VBoxContainer();
        layout.SetAnchorsPreset(LayoutPreset.FullRect);
        layout.AddThemeConstantOverride("separation", 0);
        AddChild(layout);

        layout.AddChild(BuildToolbar());

        _workspace = BuildWorkspace();
        layout.AddChild(_workspace);

        var carried = _builder?.CurrentBuild;
        _builder = null;
        _partCache.DisplayLimit = PreviewBudget.TriangleLimit(_settings, RenderingServer.GetVideoAdapterName());
        if (BuilderAvailable)
        {
            _builder = new BuilderView();
            _builder.Setup(_store!, _partCache, () => _catalog, () => _search, () => _settings);
            _builder.Restore(carried); // a language change keeps the build being edited
            layout.AddChild(_builder);
        }
        var carriedList = _army?.CurrentList;
        _army = null;
        if (ArmyAvailable)
        {
            _army = new ArmyView();
            _army.Setup(_store!, () => _catalog, () => _settings, (system, url) =>
            {
                _settings.SetGameDataUrl(system, url);
                SaveSettings();
            });
            _army.Restore(carriedList); // a language change keeps the list being edited
            layout.AddChild(_army);
        }

        _emptyState = BuildEmptyState();
        layout.AddChild(_emptyState);

        var statusBar = new PanelContainer();
        statusBar.AddThemeStyleboxOverride("panel", Padded(AppTheme.Panel, 4, 10));
        _status = new Label();
        _status.AddThemeColorOverride("font_color", AppTheme.Muted);
        statusBar.AddChild(_status);
        layout.AddChild(statusBar);

        _settingsDialog = new SettingsDialog();
        AddChild(_settingsDialog);
        _settingsDialog.Applied += ApplySettings;
        _settingsDialog.ClearCacheRequested += () => Task.Run(() => _thumbnailCache.Trim(0));

        _firstFolderDialog = new FileDialog
        {
            FileMode = FileDialog.FileModeEnum.OpenDir,
            Access = FileDialog.AccessEnum.Filesystem,
            UseNativeDialog = true,
        };
        _firstFolderDialog.DirSelected += dir =>
        {
            _settings.LibraryRoots.Add(dir);
            _settings.Normalize();
            SaveSettings();
            StartScan();
        };
        AddChild(_firstFolderDialog);

        UpdateEmptyState();
    }

    private Control BuildToolbar()
    {
        var bar = new PanelContainer();
        bar.AddThemeStyleboxOverride("panel", Padded(AppTheme.Panel, 8, 10));
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 8);
        bar.AddChild(row);

        var title = new Label { Text = Localization.T("app.title") };
        title.AddThemeFontSizeOverride("font_size", 17);
        title.AddThemeColorOverride("font_color", AppTheme.Accent);
        row.AddChild(title);
        row.AddChild(new VSeparator());

        _view = null;
        if (BuilderAvailable || ArmyAvailable)
        {
            _view = new TabBar { ClipTabs = false };
            _view.AddTab(Localization.T("view.library"));
            if (BuilderAvailable)
            {
                _view.AddTab(Localization.T("view.builder"));
            }
            if (ArmyAvailable)
            {
                _view.AddTab(Localization.T("view.army"));
            }
            _view.CurrentTab = _inBuilder && BuilderAvailable ? BuilderTab : _inArmy && ArmyAvailable ? ArmyTab : 0;
            _view.TabChanged += tab =>
            {
                _inBuilder = BuilderAvailable && tab == BuilderTab;
                _inArmy = ArmyAvailable && tab == ArmyTab;
                UpdateEmptyState();
            };
            row.AddChild(_view);
            row.AddChild(new VSeparator());
        }

        _searchBox = new LineEdit
        {
            PlaceholderText = Localization.T("toolbar.search"),
            ClearButtonEnabled = true,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
        };
        _searchBox.TextChanged += _ => Refresh();
        row.AddChild(_searchBox);

        _mode = new OptionButton();
        _mode.AddItem(Localization.T("toolbar.mode.models"));
        _mode.AddItem(Localization.T("toolbar.mode.bits"));
        _mode.Select(_bitMode ? 1 : 0);
        _mode.ItemSelected += index =>
        {
            _bitMode = index == 1;
            Refresh();
        };
        row.AddChild(_mode);

        _type = new OptionButton();
        _type.AddItem(Localization.T("toolbar.type.all"), -1);
        foreach (var type in Enum.GetValues<PartType>())
        {
            _type.AddItem(Localization.T("part." + type), (int)type);
        }
        _type.Select(_partType is { } current ? _type.GetItemIndex((int)current) : 0);
        _type.ItemSelected += index =>
        {
            var id = _type.GetItemId((int)index);
            _partType = id < 0 ? null : (PartType)id;
            Refresh();
        };
        row.AddChild(_type);

        var rescan = new Button { Text = Localization.T("toolbar.rescan") };
        rescan.Pressed += StartScan;
        row.AddChild(rescan);
        var settings = new Button { Text = Localization.T("toolbar.settings") };
        settings.Pressed += () => _settingsDialog.Open(_settings);
        row.AddChild(settings);
        return bar;
    }

    private int BuilderTab => 1;

    private int ArmyTab => BuilderAvailable ? 2 : 1;

    private Control BuildWorkspace()
    {
        var outer = new HSplitContainer { SizeFlagsVertical = SizeFlags.ExpandFill, SplitOffsets = new[] { 250 } };

        _tree = new LibraryTree();
        _tree.FilterChosen += filter =>
        {
            _filter = filter;
            Refresh();
        };
        outer.AddChild(_tree);

        var inner = new HSplitContainer { SplitOffsets = new[] { -420 } };
        outer.AddChild(inner);

        _results = new ResultsGrid();
        inner.AddChild(_results);
        _results.Setup(_thumbnails, _settings.ThumbnailSize);
        _results.ModelChosen += model => _details.ShowModel(model);
        _results.PartChosen += part => _details.ShowPart(part);

        var side = new VSplitContainer { CustomMinimumSize = new Vector2(380, 0), SplitOffsets = new[] { 260 } };
        inner.AddChild(side);

        var detailsBox = new PanelContainer();
        detailsBox.AddThemeStyleboxOverride("panel", Padded(AppTheme.Panel, 10, 12));
        _details = new DetailsPanel();
        detailsBox.AddChild(_details);
        side.AddChild(detailsBox);

        _viewer = new ModelViewer
        {
            TriangleLimit = () => PreviewBudget.TriangleLimit(_settings, RenderingServer.GetVideoAdapterName()),
        };
        side.AddChild(_viewer);
        _details.FileChosen += path => _viewer.ShowFile(path);
        _details.BuildRequested += model =>
        {
            if (_builder is null)
            {
                return;
            }
            _inBuilder = true;
            _inArmy = false;
            if (_view is not null)
            {
                _view.CurrentTab = BuilderTab;
            }
            UpdateEmptyState();
            _builder.StartFromModel(model);
        };
        _details.CanBuild = () => BuilderAvailable;
        if (_settings.CollectionEnabled && _store is not null)
        {
            var store = _store;
            _details.StatusOf = id => store.ModelStatuses().TryGetValue(id, out var status) ? status : null;
            _details.StatusChanged += (model, status) =>
            {
                store.SetModelStatus(model.Id, status);
                _army?.CollectionChanged();
            };
        }
        return outer;
    }

    private Control BuildEmptyState()
    {
        var center = new CenterContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        var column = new VBoxContainer();
        column.AddThemeConstantOverride("separation", 10);
        var heading = new Label { Text = Localization.T("empty.title"), HorizontalAlignment = HorizontalAlignment.Center };
        heading.AddThemeFontSizeOverride("font_size", 22);
        var body = new Label { Text = Localization.T("empty.body"), HorizontalAlignment = HorizontalAlignment.Center };
        body.AddThemeColorOverride("font_color", AppTheme.Muted);
        var choose = new Button { Text = Localization.T("empty.choose"), SizeFlagsHorizontal = SizeFlags.ShrinkCenter };
        choose.Pressed += () => _firstFolderDialog.PopupCentered(new Vector2I(800, 560));
        column.AddChild(heading);
        column.AddChild(body);
        column.AddChild(choose);
        center.AddChild(column);
        return center;
    }

    private void UpdateEmptyState()
    {
        var empty = _settings.LibraryRoots.Count == 0;
        var builder = _inBuilder && _builder is not null;
        var army = !builder && _inArmy && _army is not null;
        _emptyState.Visible = empty && !builder && !army;
        _workspace.Visible = !empty && !builder && !army;
        if (_builder is not null)
        {
            _builder.Visible = builder;
        }
        if (_army is not null)
        {
            _army.Visible = army;
        }
        // the library's search and filters mean nothing in the builder or the army tab
        foreach (var control in new Control?[] { _searchBox, _mode, _type })
        {
            if (control is not null)
            {
                control.Visible = !builder && !army;
            }
        }
    }

    private async void StartScan()
    {
        UpdateEmptyState();
        if (_settings.LibraryRoots.Count == 0)
        {
            _status.Text = string.Empty;
            return;
        }
        var generation = ++_scanGeneration;
        _status.Text = Localization.T("status.scanning");
        var roots = _settings.LibraryRoots.ToList();
        var (layout, layoutWarning) = LoadLayout();
        Catalog catalog;
        try
        {
            catalog = await Task.Run(() => new LibraryScanner(layout).Scan(roots));
        }
        catch (Exception error)
        {
            if (generation == _scanGeneration && IsInstanceValid(_status))
            {
                _status.Text = Localization.T("status.warning", error.Message);
            }
            return;
        }
        if (layoutWarning is not null)
        {
            catalog = new Catalog(catalog.Models, catalog.Warnings.Prepend(layoutWarning).ToList());
        }
        if (generation != _scanGeneration)
        {
            return;
        }
        _catalog = catalog;
        var moved = FollowMovedModels(catalog); // before the views read presets, statuses and links
        _search = new CatalogSearch(catalog);
        _filter = new CatalogQuery();
        _tree.Build(catalog);
        _details.ShowNothing();
        Refresh();
        _army?.LibraryChanged();
        TrimThumbnailCache();
        if (moved > 0)
        {
            _status.Text = Localization.T("status.models_moved", moved); // after Refresh, which writes the model count
        }
    }

    /// <summary>
    /// After a scan: saved presets, statuses and links of models whose folder was moved since the
    /// last scan follow them to the new place (see <see cref="ModelMoves"/>). Skipped, and the last
    /// scan kept, while a library folder is missing, so an unplugged drive changes nothing.
    /// </summary>
    /// <returns>How many models moved (0 when nothing was saved under an old place).</returns>
    private int FollowMovedModels(Catalog catalog)
    {
        if (catalog.Models.Count == 0 || _settings.LibraryRoots.Any(root => !System.IO.Directory.Exists(root)))
        {
            return 0;
        }
        try
        {
            var previous = ModelMoves.Load(AppPaths.KnownModelsFile);
            var current = ModelMoves.Fingerprints(catalog.Models);
            var moved = 0;
            if (_store is not null && previous.Count > 0)
            {
                var moves = ModelMoves.Find(_store.SavedModelIds(), previous, current);
                if (moves.Count > 0 && _store.RemapModelIds(moves) > 0)
                {
                    moved = moves.Count;
                    // the build open in the builder is a copy: give it the new id too, or saving would write the old one back
                    if (_builder?.CurrentBuild is { ModelId: { } open } build && moves.TryGetValue(open, out var now))
                    {
                        build.ModelId = now;
                        build.IsPreset = _store.GetBuild(build.Id)?.IsPreset ?? build.IsPreset; // it may have given way to the new id's own preset
                    }
                    _army?.FollowMovedModels(moves);
                }
            }
            ModelMoves.Save(AppPaths.KnownModelsFile, current);
            return moved;
        }
        catch (Exception error)
        {
            GD.PushWarning($"following moved models failed: {error.Message}");
            return 0;
        }
    }

    /// <summary>The user's layout.json if there is a valid one, else the built-in rules.</summary>
    private static (LibraryLayout Layout, string? Warning) LoadLayout()
    {
        if (!System.IO.File.Exists(AppPaths.LayoutFile))
        {
            return (LibraryLayout.Default(), null);
        }
        try
        {
            return (LibraryLayout.Parse(System.IO.File.ReadAllText(AppPaths.LayoutFile)), null);
        }
        catch (Exception error)
        {
            return (LibraryLayout.Default(), $"layout.json ignored: {error.Message}");
        }
    }

    private void Refresh()
    {
        if (_settings.LibraryRoots.Count == 0)
        {
            return;
        }
        var query = _filter with
        {
            Text = _searchBox.Text,
            PartTypes = _partType is { } type ? new HashSet<PartType> { type } : null,
        };
        int shown;
        if (_bitMode)
        {
            var parts = _search.FindParts(query);
            _results.ShowParts(parts);
            shown = parts.Count;
        }
        else
        {
            var models = _search.FindModels(query);
            _results.ShowModels(models);
            shown = models.Count;
        }
        var summary = Localization.T("status.ready", _catalog.Models.Count, _catalog.Parts.Count) + "    " + Localization.T("status.results", shown);
        if (_storeError is not null && (_settings.BuilderEnabled || _settings.ArmyEnabled || _settings.CollectionEnabled))
        {
            summary += "    " + Localization.T(_settings.BuilderEnabled ? "status.builder_off" : "status.store_off", _storeError);
        }
        if (_catalog.Warnings.Count > 0)
        {
            summary += "    " + Localization.T("status.warning", _catalog.Warnings[0]);
        }
        _status.Text = summary;
    }

    private void ApplySettings(AppSettings updated)
    {
        var rootsChanged = !updated.LibraryRoots.SequenceEqual(_settings.LibraryRoots, StringComparer.OrdinalIgnoreCase);
        var languageChanged = updated.Language != _settings.Language;
        var builderChanged = updated.BuilderEnabled != _settings.BuilderEnabled || updated.PaintingEnabled != _settings.PaintingEnabled
            || updated.ArmyEnabled != _settings.ArmyEnabled || updated.CollectionEnabled != _settings.CollectionEnabled
            || updated.InventoryEnabled != _settings.InventoryEnabled || updated.RendersEnabled != _settings.RendersEnabled
            || updated.AssembledExportEnabled != _settings.AssembledExportEnabled
            || updated.ListExportEnabled != _settings.ListExportEnabled || updated.LearnedJointsEnabled != _settings.LearnedJointsEnabled
            || updated.EpicArmageddonEnabled != _settings.EpicArmageddonEnabled || updated.LegionsImperialisEnabled != _settings.LegionsImperialisEnabled;
        _settings = updated;
        SaveSettings();
        _partCache.DisplayLimit = PreviewBudget.TriangleLimit(_settings, RenderingServer.GetVideoAdapterName());
        if (languageChanged || builderChanged)
        {
            Localization.Use(_settings.Language);
            _inBuilder &= _settings.BuilderEnabled;
            _inArmy &= _settings.ArmyEnabled;
            OpenStoreIfNeeded();
            BuildUi();          // every label is rebuilt in the new language, the builder added or removed
            if (_catalog.Models.Count > 0 && !rootsChanged)
            {
                _tree.Build(_catalog);
                Refresh();
            }
        }
        if (rootsChanged || languageChanged && _catalog.Models.Count == 0)
        {
            StartScan();
        }
        TrimThumbnailCache();
    }

    private void SaveSettings()
    {
        try
        {
            _settings.Save(AppPaths.SettingsFile);
        }
        catch (Exception error)
        {
            GD.PushError($"Could not save settings: {error.Message}");
        }
    }

    private void TrimThumbnailCache()
    {
        var limit = _settings.ThumbnailCacheMegabytes * 1024L * 1024L;
        Task.Run(() => _thumbnailCache.Trim(limit));
    }

    public override void _UnhandledKeyInput(InputEvent @event)
    {
        // Ctrl+F, or Cmd+F on macOS
        if (@event is InputEventKey { Pressed: true, Keycode: Key.F } key && (key.CtrlPressed || key.MetaPressed) && _searchBox is not null)
        {
            _searchBox.GrabFocus();
            GetViewport().SetInputAsHandled();
        }
    }

    private static StyleBoxFlat Padded(Color color, int vertical, int horizontal)
    {
        var box = new StyleBoxFlat { BgColor = color };
        box.ContentMarginTop = box.ContentMarginBottom = vertical;
        box.ContentMarginLeft = box.ContentMarginRight = horizontal;
        return box;
    }
}
