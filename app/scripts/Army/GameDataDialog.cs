using GrimPlanner.App.Services;
using Godot;

namespace GrimPlanner.App.Army;

/// <summary>
/// Gets game data: downloads the zip at the source address (the community 40kdc-data export by
/// default) or imports a folder or zip of .gst/.cat files the user already has.
/// </summary>
public partial class GameDataDialog : AcceptDialog
{
    private LineEdit _url = null!;
    private Label _state = null!;
    private Button _download = null!;
    private FileDialog _folderDialog = null!;
    private FileDialog _zipDialog = null!;
    private Action<string>? _saveUrl;
    private bool _busy;

    /// <summary>The game data on disk changed.</summary>
    public event Action? Changed;

    public override void _Ready()
    {
        Title = Localization.T("army.game_data");
        MinSize = new Vector2I(620, 300);
        var column = new VBoxContainer();
        column.AddThemeConstantOverride("separation", 8);
        column.AddChild(new Label { Text = Localization.T("army.source") });
        var row = new HBoxContainer();
        _url = new LineEdit { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        row.AddChild(_url);
        _download = new Button { Text = Localization.T("army.download") };
        _download.Pressed += Download;
        row.AddChild(_download);
        column.AddChild(row);
        var defaults = new Button { Text = Localization.T("army.default_source"), SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin };
        defaults.Pressed += () => _url.Text = GameDataService.DefaultSourceUrl;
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
        var credit = new Label { Text = Localization.T("army.credit"), AutowrapMode = TextServer.AutowrapMode.WordSmart };
        credit.AddThemeColorOverride("font_color", AppTheme.Muted);
        column.AddChild(credit);
        column.AddChild(new LinkButton { Text = "Powered by 40kdc-data", Uri = "https://40kdc.alpacasoft.dev" });
        AddChild(column);

        _folderDialog = new FileDialog { FileMode = FileDialog.FileModeEnum.OpenDir, Access = FileDialog.AccessEnum.Filesystem, UseNativeDialog = true };
        _folderDialog.DirSelected += Import;
        AddChild(_folderDialog);
        _zipDialog = new FileDialog { FileMode = FileDialog.FileModeEnum.OpenFile, Access = FileDialog.AccessEnum.Filesystem, UseNativeDialog = true, Filters = new[] { "*.zip ; Zip" } };
        _zipDialog.FileSelected += Import;
        AddChild(_zipDialog);
    }

    public void Open(string currentUrl, Action<string> saveUrl)
    {
        _saveUrl = saveUrl;
        _url.Text = string.IsNullOrWhiteSpace(currentUrl) ? GameDataService.DefaultSourceUrl : currentUrl;
        ShowState();
        PopupCentered();
    }

    private void ShowState()
    {
        var files = GameDataService.Files(AppPaths.GameDataFolder);
        var systems = files.Where(f => f.IsGameSystem).Select(f => f.Name).ToList();
        _state.Text = files.Count == 0
            ? Localization.T("army.no_data")
            : Localization.T("army.data_state", string.Join(", ", systems), files.Count(f => !f.IsGameSystem && !f.IsLibrary));
    }

    private async void Download()
    {
        if (_busy)
        {
            return;
        }
        _busy = true;
        _download.Disabled = true;
        _state.Text = Localization.T("army.downloading");
        var url = _url.Text.Trim();
        try
        {
            var count = await GameDataService.Download(url, System.IO.Path.Combine(AppPaths.GameDataFolder, GameDataService.DownloadedFolder));
            if (!IsInstanceValid(this))
            {
                return;
            }
            _saveUrl?.Invoke(url);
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
