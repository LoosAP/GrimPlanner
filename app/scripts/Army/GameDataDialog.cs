using GrimPlanner.App.Services;
using GrimPlanner.Core.Army;
using Godot;

namespace GrimPlanner.App.Army;

/// <summary>
/// Gets game data for one game at a time: downloads the zip at the game's source address (its
/// community data by default) into the game's own folder, or imports a folder or zip of .gst/.cat
/// files the user already has.
/// </summary>
public partial class GameDataDialog : AcceptDialog
{
    private OptionButton _system = null!;
    private LineEdit _url = null!;
    private Label _state = null!;
    private Button _download = null!;
    private Label _credit = null!;
    private LinkButton _creditLink = null!;
    private FileDialog _folderDialog = null!;
    private FileDialog _zipDialog = null!;
    private readonly List<GameSystem> _systems = new();
    private GameSystem _shown = GameSystems.Warhammer40k;
    private Func<GameSystem, string>? _currentUrl;
    private Action<GameSystem, string>? _saveUrl;
    private bool _busy;

    /// <summary>The game data on disk changed.</summary>
    public event Action? Changed;

    public override void _Ready()
    {
        Title = Localization.T("army.game_data");
        MinSize = new Vector2I(620, 340);
        var column = new VBoxContainer();
        column.AddThemeConstantOverride("separation", 8);
        var systemRow = new HBoxContainer();
        systemRow.AddChild(new Label { Text = Localization.T("army.game_system") });
        _system = new OptionButton { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _system.ItemSelected += index => ShowSystem((int)index);
        systemRow.AddChild(_system);
        column.AddChild(systemRow);
        column.AddChild(new Label { Text = Localization.T("army.source") });
        var row = new HBoxContainer();
        _url = new LineEdit { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        row.AddChild(_url);
        _download = new Button { Text = Localization.T("army.download") };
        _download.Pressed += Download;
        row.AddChild(_download);
        column.AddChild(row);
        var defaults = new Button { Text = Localization.T("army.default_source"), SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin };
        defaults.Pressed += () => _url.Text = _shown.DefaultSourceUrl;
        column.AddChild(defaults);
        column.AddChild(new HSeparator());
        var imports = new HBoxContainer();
        var folder = new Button { Text = Localization.T("army.import_folder") };
        folder.Pressed += () => _folderDialog.PopupCentered(new Vector2I(800, 560));
        imports.AddChild(folder);
        var zip = new Button { Text = Localization.T("army.import_zip") };
        zip.Pressed += () => _zipDialog.PopupCentered(new Vector2I(800, 560));
        imports.AddChild(zip);
        column.AddChild(imports);
        _state = new Label { AutowrapMode = TextServer.AutowrapMode.WordSmart };
        column.AddChild(_state);
        _credit = new Label { AutowrapMode = TextServer.AutowrapMode.WordSmart };
        _credit.AddThemeColorOverride("font_color", AppTheme.Muted);
        column.AddChild(_credit);
        _creditLink = new LinkButton();
        column.AddChild(_creditLink);
        AddChild(column);

        _folderDialog = new FileDialog { FileMode = FileDialog.FileModeEnum.OpenDir, Access = FileDialog.AccessEnum.Filesystem, UseNativeDialog = true };
        _folderDialog.DirSelected += Import;
        AddChild(_folderDialog);
        _zipDialog = new FileDialog { FileMode = FileDialog.FileModeEnum.OpenFile, Access = FileDialog.AccessEnum.Filesystem, UseNativeDialog = true, Filters = new[] { "*.zip ; Zip" } };
        _zipDialog.FileSelected += Import;
        AddChild(_zipDialog);
    }

    /// <param name="systems">The games whose army lists are switched on.</param>
    /// <param name="shown">The game to show first.</param>
    public void Open(IReadOnlyList<GameSystem> systems, GameSystem shown, Func<GameSystem, string> currentUrl, Action<GameSystem, string> saveUrl)
    {
        _currentUrl = currentUrl;
        _saveUrl = saveUrl;
        _systems.Clear();
        _systems.AddRange(systems.Count > 0 ? systems : new[] { GameSystems.Warhammer40k });
        _system.Clear();
        foreach (var system in _systems)
        {
            _system.AddItem(system.Name);
        }
        var index = Math.Max(0, _systems.IndexOf(shown));
        _system.Select(index);
        ShowSystem(index);
        PopupCentered();
    }

    private void ShowSystem(int index)
    {
        if (index < 0 || index >= _systems.Count)
        {
            return;
        }
        _shown = _systems[index];
        var url = _currentUrl?.Invoke(_shown);
        _url.Text = string.IsNullOrWhiteSpace(url) ? _shown.DefaultSourceUrl : url;
        _credit.Text = Localization.T(_shown == GameSystems.Warhammer40k ? "army.credit" : "army.credit." + _shown.Key);
        _creditLink.Text = _shown.CreditName;
        _creditLink.Uri = _shown.CreditUrl;
        ShowState();
    }

    /// <summary>The shown game's system files and armies (or that it has none), then any imported game GrimPlanner doesn't know.</summary>
    private void ShowState()
    {
        var files = GameDataService.Files(AppPaths.GameDataFolder);
        var mine = files.Where(f => GameSystems.For(f, files) == _shown).ToList();
        var systems = mine.Where(f => f.IsGameSystem).Select(f => f.Name).ToList();
        _state.Text = systems.Count == 0
            ? Localization.T("army.no_data")
            : Localization.T("army.data_state", string.Join(", ", systems), mine.Count(f => !f.IsGameSystem && !f.IsLibrary));
        // imported games GrimPlanner doesn't know are listed on a line of their own
        var others = files.Where(f => GameSystems.For(f, files) is null).ToList();
        var otherSystems = others.Where(f => f.IsGameSystem).Select(f => f.Name).ToList();
        if (otherSystems.Count > 0)
        {
            _state.Text += "\n" + Localization.T("army.other_games", string.Join(", ", otherSystems), others.Count(f => !f.IsGameSystem && !f.IsLibrary));
        }
    }

    private async void Download()
    {
        if (_busy)
        {
            return;
        }
        _busy = true;
        _download.Disabled = true;
        _system.Disabled = true;
        _state.Text = Localization.T("army.downloading");
        var url = _url.Text.Trim();
        var system = _shown;
        try
        {
            var count = await GameDataService.Download(url, GameDataService.DownloadFolder(AppPaths.GameDataFolder, system));
            if (!IsInstanceValid(this))
            {
                return;
            }
            _saveUrl?.Invoke(system, url);
            ShowState();
            _state.Text += "  " + Localization.T("army.downloaded", count);
            Changed?.Invoke();
        }
        catch (Exception error)
        {
            if (IsInstanceValid(this))
            {
                _state.Text = Localization.T("status.warning", error.Message);
            }
        }
        finally
        {
            _busy = false;
            if (IsInstanceValid(_download))
            {
                _download.Disabled = false;
            }
            if (IsInstanceValid(_system))
            {
                _system.Disabled = false;
            }
        }
    }

    private async void Import(string path)
    {
        try
        {
            var count = await Task.Run(() => GameDataService.Import(path, AppPaths.GameDataFolder));
            if (!IsInstanceValid(this))
            {
                return;
            }
            ShowState();
            _state.Text += "  " + Localization.T("army.imported", count);
            Changed?.Invoke();
        }
        catch (Exception error)
        {
            if (IsInstanceValid(this))
            {
                _state.Text = Localization.T("status.warning", error.Message);
            }
        }
    }
}
