using GrimPlanner.App.Services;
using GrimPlanner.App.Ui;
using GrimPlanner.App.Viewer;
using GrimPlanner.Core.Cache;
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
        BuildUi();
        StartScan();

        var capture = Array.IndexOf(userArgs, "--capture");
        if (capture >= 0 && capture + 2 < userArgs.Length)
        {
            var select = Array.IndexOf(userArgs, "--select");
            var index = select >= 0 && select + 1 < userArgs.Length && int.TryParse(userArgs[select + 1], out var i) ? i : -1;
            CaptureLater(userArgs[capture + 1], int.Parse(userArgs[capture + 2]), index);
        }
    }

    private void RunSmokeTest() => GetTree().Quit(SmokeTest.Run());

    /// <summary>
    /// Developer aid for docs and checks without a desktop screenshot tool:
    /// "-- --capture shot.png 4000 [--select 3]" waits for the scan, optionally selects a result,
    /// waits the given milliseconds, saves the window as PNG and quits.
    /// </summary>
    private async void CaptureLater(string path, int milliseconds, int selectIndex)
    {
        while (_catalog.Models.Count == 0 && _settings.LibraryRoots.Count > 0)
        {
            await ToSignal(GetTree().CreateTimer(0.2), SceneTreeTimer.SignalName.Timeout);
        }
        if (selectIndex >= 0)
        {
            _results.Activate(selectIndex);
        }
        await ToSignal(GetTree().CreateTimer(milliseconds / 1000.0), SceneTreeTimer.SignalName.Timeout);
        QueueRedraw(); // low-processor mode only draws when something changed
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        GetViewport().GetTexture().GetImage().SavePng(path);
        GetTree().Quit();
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
        _emptyState.Visible = empty;
        _workspace.Visible = !empty;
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
        _search = new CatalogSearch(catalog);
        _filter = new CatalogQuery();
        _tree.Build(catalog);
        _details.ShowNothing();
        Refresh();
        TrimThumbnailCache();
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
        _settings = updated;
        SaveSettings();
        if (languageChanged)
        {
            Localization.Use(_settings.Language);
            BuildUi();          // every label is rebuilt in the new language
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
