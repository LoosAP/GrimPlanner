using GrimPlanner.App.Services;
using GrimPlanner.Core.Settings;
using Godot;

namespace GrimPlanner.App.Ui;

/// <summary>Library folders, preview detail, language and cache size. Works on a copy until OK.</summary>
public partial class SettingsDialog : ConfirmationDialog
{
    private AppSettings _draft = new();
    private ItemList _roots = null!;
    private OptionButton _quality = null!;
    private SpinBox _reducedTriangles = null!;
    private OptionButton _language = null!;
    private SpinBox _cacheMegabytes = null!;
    private CheckBox _builderEnabled = null!;
    private CheckBox _paintingEnabled = null!;
    private CheckBox _armyEnabled = null!;
    private CheckBox _epicArmageddonEnabled = null!;
    private CheckBox _legionsImperialisEnabled = null!;
    private CheckBox _collectionEnabled = null!;
    private CheckBox _inventoryEnabled = null!;
    private CheckBox _rendersEnabled = null!;
    private CheckBox _assembledExportEnabled = null!;
    private CheckBox _listExportEnabled = null!;
    private CheckBox _learnedJointsEnabled = null!;
    private SpinBox _plateWidth = null!;
    private SpinBox _plateDepth = null!;
    private FileDialog _folderDialog = null!;

    /// <summary>OK was pressed; carries the edited settings.</summary>
    public event Action<AppSettings>? Applied;
    public event Action? ClearCacheRequested;

    public override void _Ready()
    {
        Title = Localization.T("settings.title");
        MinSize = new Vector2I(560, 600);
        Exclusive = true;

        var form = new VBoxContainer();
        form.AddThemeConstantOverride("separation", 8);
        AddChild(form);

        form.AddChild(Heading("settings.libraries"));
        _roots = new ItemList { CustomMinimumSize = new Vector2(0, 110), SelectMode = ItemList.SelectModeEnum.Single };
        form.AddChild(_roots);
        var rootButtons = new HBoxContainer();
        var add = new Button { Text = Localization.T("settings.add") };
        add.Pressed += () => _folderDialog.PopupCentered(new Vector2I(800, 560));
        var remove = new Button { Text = Localization.T("settings.remove") };
        remove.Pressed += RemoveSelectedRoot;
        rootButtons.AddChild(add);
        rootButtons.AddChild(remove);
        form.AddChild(rootButtons);

        form.AddChild(Heading("settings.quality"));
        _quality = new OptionButton();
        _quality.AddItem(Localization.T("settings.quality.auto"), (int)PreviewQuality.Auto);
        _quality.AddItem(Localization.T("settings.quality.reduced"), (int)PreviewQuality.Reduced);
        _quality.AddItem(Localization.T("settings.quality.full"), (int)PreviewQuality.Full);
        form.AddChild(_quality);
        form.AddChild(Row("settings.reduced_triangles", _reducedTriangles = new SpinBox { MinValue = 5_000, MaxValue = 5_000_000, Step = 5_000 }));

        _language = new OptionButton();
        foreach (var code in Localization.Languages)
        {
            _language.AddItem(Localization.T("language." + code));
        }
        form.AddChild(Row("settings.language", _language));

        form.AddChild(Row("settings.cache", _cacheMegabytes = new SpinBox { MinValue = 32, MaxValue = 100_000, Step = 32 }));
        var clear = new Button { Text = Localization.T("settings.clear_cache"), SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin };
        clear.Pressed += () => ClearCacheRequested?.Invoke();
        form.AddChild(clear);

        form.AddChild(Heading("settings.features"));
        _builderEnabled = new CheckBox { Text = Localization.T("settings.builder") };
        form.AddChild(_builderEnabled);
        _paintingEnabled = new CheckBox { Text = Localization.T("settings.painting") };
        form.AddChild(_paintingEnabled);
        _armyEnabled = new CheckBox { Text = Localization.T("settings.army") };
        form.AddChild(_armyEnabled);
        _epicArmageddonEnabled = new CheckBox { Text = Localization.T("settings.epic_armageddon") };
        form.AddChild(_epicArmageddonEnabled);
        _legionsImperialisEnabled = new CheckBox { Text = Localization.T("settings.legions_imperialis") };
        form.AddChild(_legionsImperialisEnabled);
        _collectionEnabled = new CheckBox { Text = Localization.T("settings.collection") };
        form.AddChild(_collectionEnabled);
        _inventoryEnabled = new CheckBox { Text = Localization.T("settings.inventory") };
        form.AddChild(_inventoryEnabled);
        _rendersEnabled = new CheckBox { Text = Localization.T("settings.renders") };
        form.AddChild(_rendersEnabled);
        _assembledExportEnabled = new CheckBox { Text = Localization.T("settings.assembled_export") };
        form.AddChild(_assembledExportEnabled);
        _listExportEnabled = new CheckBox { Text = Localization.T("settings.export") };
        form.AddChild(_listExportEnabled);
        _learnedJointsEnabled = new CheckBox { Text = Localization.T("settings.learned_joints") };
        form.AddChild(_learnedJointsEnabled);
        _builderEnabled.Toggled += on => _paintingEnabled.Disabled = _rendersEnabled.Disabled = _assembledExportEnabled.Disabled = _learnedJointsEnabled.Disabled = !on; // they live in the builder
        _armyEnabled.Toggled += on => _epicArmageddonEnabled.Disabled = _legionsImperialisEnabled.Disabled = !on; // games of the army tab
        form.AddChild(Row("settings.plate_width", _plateWidth = new SpinBox { MinValue = 50, MaxValue = 2000, Step = 1, Suffix = "mm" }));
        form.AddChild(Row("settings.plate_depth", _plateDepth = new SpinBox { MinValue = 50, MaxValue = 2000, Step = 1, Suffix = "mm" }));

        _folderDialog = new FileDialog
        {
            FileMode = FileDialog.FileModeEnum.OpenDir,
            Access = FileDialog.AccessEnum.Filesystem,
            UseNativeDialog = true,
        };
        _folderDialog.DirSelected += dir =>
        {
            if (!_draft.LibraryRoots.Contains(dir, StringComparer.OrdinalIgnoreCase))
            {
                _draft.LibraryRoots.Add(dir);
                FillRoots();
            }
        };
        AddChild(_folderDialog);

        Confirmed += () =>
        {
            _draft.Quality = (PreviewQuality)_quality.GetSelectedId();
            _draft.ReducedTriangles = (int)_reducedTriangles.Value;
            _draft.Language = Localization.Languages[Math.Max(0, _language.Selected)];
            _draft.ThumbnailCacheMegabytes = (int)_cacheMegabytes.Value;
            _draft.BuilderEnabled = _builderEnabled.ButtonPressed;
            _draft.PaintingEnabled = _paintingEnabled.ButtonPressed;
            _draft.ArmyEnabled = _armyEnabled.ButtonPressed;
            _draft.EpicArmageddonEnabled = _epicArmageddonEnabled.ButtonPressed;
            _draft.LegionsImperialisEnabled = _legionsImperialisEnabled.ButtonPressed;
            _draft.CollectionEnabled = _collectionEnabled.ButtonPressed;
            _draft.InventoryEnabled = _inventoryEnabled.ButtonPressed;
            _draft.RendersEnabled = _rendersEnabled.ButtonPressed;
            _draft.AssembledExportEnabled = _assembledExportEnabled.ButtonPressed;
            _draft.ListExportEnabled = _listExportEnabled.ButtonPressed;
            _draft.LearnedJointsEnabled = _learnedJointsEnabled.ButtonPressed;
            _draft.PlateWidthMm = (int)_plateWidth.Value;
            _draft.PlateDepthMm = (int)_plateDepth.Value;
            _draft.Normalize();
            Applied?.Invoke(_draft);
        };
    }

    public void Open(AppSettings current)
    {
        _draft = AppSettings.FromJson(current.ToJson());
        FillRoots();
        _quality.Select(_quality.GetItemIndex((int)_draft.Quality));
        _reducedTriangles.Value = _draft.ReducedTriangles;
        _language.Select(Math.Max(0, Array.IndexOf(Localization.Languages, _draft.Language)));
        _cacheMegabytes.Value = _draft.ThumbnailCacheMegabytes;
        _builderEnabled.ButtonPressed = _draft.BuilderEnabled;
        _paintingEnabled.ButtonPressed = _draft.PaintingEnabled;
        _armyEnabled.ButtonPressed = _draft.ArmyEnabled;
        _epicArmageddonEnabled.ButtonPressed = _draft.EpicArmageddonEnabled;
        _legionsImperialisEnabled.ButtonPressed = _draft.LegionsImperialisEnabled;
        _collectionEnabled.ButtonPressed = _draft.CollectionEnabled;
        _inventoryEnabled.ButtonPressed = _draft.InventoryEnabled;
        _rendersEnabled.ButtonPressed = _draft.RendersEnabled;
        _assembledExportEnabled.ButtonPressed = _draft.AssembledExportEnabled;
        _listExportEnabled.ButtonPressed = _draft.ListExportEnabled;
        _learnedJointsEnabled.ButtonPressed = _draft.LearnedJointsEnabled;
        _paintingEnabled.Disabled = !_draft.BuilderEnabled;
        _rendersEnabled.Disabled = !_draft.BuilderEnabled;
        _assembledExportEnabled.Disabled = !_draft.BuilderEnabled;
        _learnedJointsEnabled.Disabled = !_draft.BuilderEnabled;
        _epicArmageddonEnabled.Disabled = !_draft.ArmyEnabled;
        _legionsImperialisEnabled.Disabled = !_draft.ArmyEnabled;
        _plateWidth.Value = _draft.PlateWidthMm;
        _plateDepth.Value = _draft.PlateDepthMm;
        PopupCentered();
    }

    private void FillRoots()
    {
        _roots.Clear();
        foreach (var root in _draft.LibraryRoots)
        {
            _roots.AddItem(root);
        }
    }

    private void RemoveSelectedRoot()
    {
        var selected = _roots.GetSelectedItems();
        if (selected.Length == 0)
        {
            return;
        }
        _draft.LibraryRoots.RemoveAt(selected[0]);
        FillRoots();
    }

    private static Label Heading(string key)
    {
        var label = new Label { Text = Localization.T(key) };
        label.AddThemeColorOverride("font_color", AppTheme.Muted);
        return label;
    }

    private static HBoxContainer Row(string key, Control field)
    {
        var row = new HBoxContainer();
        row.AddChild(new Label { Text = Localization.T(key), SizeFlagsHorizontal = Control.SizeFlags.ExpandFill });
        field.CustomMinimumSize = new Vector2(180, 0);
        row.AddChild(field);
        return row;
    }
}
