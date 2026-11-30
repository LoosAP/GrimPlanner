using GrimPlanner.App.Services;
using GrimPlanner.Core.Collection;
using GrimPlanner.Core.Library;
using Godot;

namespace GrimPlanner.App.Ui;

/// <summary>What is selected: its tags, its parts (for a model) and the versions of the chosen part.</summary>
public partial class DetailsPanel : VBoxContainer
{
    private Label _title = null!;
    private Label _meta = null!;
    private Label _size = null!;
    private Button _showInFolder = null!;
    private Button _build = null!;
    private OptionButton _statusPicker = null!;
    private bool _fillingStatus;
    private Label _partsHeading = null!;
    private ItemList _parts = null!;
    private OptionButton _versions = null!;
    private ModelEntry? _model;
    private PartEntry? _part;

    /// <summary>A file to preview was chosen (a part, or another version of it).</summary>
    public event Action<string?>? FileChosen;

    /// <summary>The user wants to assemble the shown model in the builder.</summary>
    public event Action<ModelEntry>? BuildRequested;

    /// <summary>Whether the builder is switched on (the Build button is hidden otherwise).</summary>
    public Func<bool> CanBuild { get; set; } = () => false;

    /// <summary>A model's collection status; null hides the status picker (collection switched off).</summary>
    public Func<string, CollectionStatus?>? StatusOf { get; set; }

    /// <summary>The user set a model's collection status (null = not tracked).</summary>
    public event Action<ModelEntry, CollectionStatus?>? StatusChanged;

    public override void _Ready()
    {
        AddThemeConstantOverride("separation", 6);
        CustomMinimumSize = new Vector2(320, 0);

        _title = new Label { AutowrapMode = TextServer.AutowrapMode.WordSmart };
        _title.AddThemeFontSizeOverride("font_size", 19);
        _meta = new Label { AutowrapMode = TextServer.AutowrapMode.WordSmart };
        _meta.AddThemeColorOverride("font_color", AppTheme.Muted);
        _size = new Label();
        _size.AddThemeColorOverride("font_color", AppTheme.Muted);
        _showInFolder = new Button { Text = Localization.T("details.show_in_folder"), SizeFlagsHorizontal = SizeFlags.ShrinkBegin };
        _showInFolder.Pressed += ShowInFolder;
        _build = new Button { Text = Localization.T("details.build"), SizeFlagsHorizontal = SizeFlags.ShrinkBegin };
        _build.Pressed += () =>
        {
            if (_model is not null)
            {
                BuildRequested?.Invoke(_model);
            }
        };
        _statusPicker = new OptionButton { TooltipText = Localization.T("collection.status") };
        _statusPicker.AddItem(Localization.T("collection.none"), 0);
        foreach (var status in Enum.GetValues<CollectionStatus>())
        {
            _statusPicker.AddItem(Localization.T("collection." + status), (int)status + 1);
        }
        _statusPicker.ItemSelected += index =>
        {
            if (_model is not null && !_fillingStatus)
            {
                var id = _statusPicker.GetItemId((int)index);
                StatusChanged?.Invoke(_model, id == 0 ? null : (CollectionStatus)(id - 1));
            }
        };
        var actions = new HBoxContainer();
        actions.AddChild(_showInFolder);
        actions.AddChild(_build);
        actions.AddChild(_statusPicker);

        _partsHeading = new Label();
        _parts = new ItemList { CustomMinimumSize = new Vector2(0, 150), SizeFlagsVertical = SizeFlags.ExpandFill, SelectMode = ItemList.SelectModeEnum.Single };
        _parts.ItemSelected += index => ChoosePart(_model!.Parts[(int)index]);

        var versionsRow = new HBoxContainer();
        versionsRow.AddChild(new Label { Text = Localization.T("details.versions") });
        _versions = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _versions.ItemSelected += index => FileChosen?.Invoke(_part?.Files[(int)index].Path);
        versionsRow.AddChild(_versions);

        foreach (var control in new Control[] { _title, _meta, _size, actions, new HSeparator(), _partsHeading, _parts, versionsRow })
        {
            AddChild(control);
        }
        ShowNothing();
    }

    public void ShowNothing()
    {
        _model = null;
        _part = null;
        _title.Text = Localization.T("details.none");
        _meta.Text = _size.Text = _partsHeading.Text = string.Empty;
        _parts.Clear();
        _versions.Clear();
        _showInFolder.Disabled = true;
        _build.Visible = false;
        _statusPicker.Visible = false;
        _versions.Disabled = true;
        FileChosen?.Invoke(null);
    }

    public void ShowModel(ModelEntry model) => Show(model, model.MainPart);

    /// <summary>A bit chosen from the bit search: show it in the context of its model.</summary>
    public void ShowPart(PartEntry part) => Show(part.Model, part);

    private void Show(ModelEntry model, PartEntry? focus)
    {
        _model = model;
        _title.Text = model.Name;
        _meta.Text = Describe(model);
        var files = model.Parts.Sum(p => p.Files.Count);
        _size.Text = Localization.T("details.size", files, FormatBytes(model.TotalBytes))
                     + (model.Attachments.Count > 0 ? "\n" + Localization.T("details.attachments", model.Attachments.Count) : string.Empty);
        _showInFolder.Disabled = false;
        _build.Visible = CanBuild() && model.Parts.Any(p => VariantGrouper.IsPreviewable(p.PreferredFile.Path));
        _statusPicker.Visible = StatusOf is not null;
        if (StatusOf is not null)
        {
            _fillingStatus = true;
            _statusPicker.Select(_statusPicker.GetItemIndex(StatusOf(model.Id) is { } status ? (int)status + 1 : 0));
            _fillingStatus = false;
        }
        _partsHeading.Text = Localization.T("details.parts", model.Parts.Count);
        _parts.Clear();
        foreach (var part in model.Parts)
        {
            var index = _parts.AddItem($"{Localization.T("part." + part.Type)}  ·  {part.Name}");
            _parts.SetItemTooltip(index, string.IsNullOrEmpty(part.SubFolder) ? part.Name : $"{part.SubFolder}/{part.Name}");
        }
        if (focus is not null)
        {
            _parts.Select(model.Parts.ToList().IndexOf(focus));
            _parts.EnsureCurrentIsVisible();
            ChoosePart(focus);
        }
        else
        {
            _part = null;
            _versions.Clear();
            FileChosen?.Invoke(null);
        }
    }

    private void ChoosePart(PartEntry part)
    {
        _part = part;
        _versions.Clear();
        foreach (var file in part.Files)
        {
            _versions.AddItem($"{Localization.T("variant." + file.Kind)} · {System.IO.Path.GetFileName(file.Path)}");
        }
        _versions.Disabled = part.Files.Count < 2;
        var preferred = part.Files.ToList().IndexOf(part.PreferredFile);
        _versions.Select(preferred);
        FileChosen?.Invoke(part.PreferredFile.Path);
    }

    private void ShowInFolder()
    {
        var target = _part?.PreferredFile.Path ?? _model?.FullPath;
        if (target is not null)
        {
            OS.ShellShowInFileManager(target);
        }
    }

    private static string Describe(ModelEntry model)
    {
        var bits = new List<string> { Localization.T("section." + model.Section) };
        foreach (var key in new[] { TagKeys.Faction, TagKeys.Chapter, TagKeys.Category })
        {
            if (model.Tag(key) is { Length: > 0 } value && !bits.Contains(value))
            {
                bits.Add(value);
            }
        }
        if (model.Tag(TagKeys.Scale) is { Length: > 0 } scale)
        {
            bits.Add(Localization.T("details.scale", char.ToUpperInvariant(scale[0]) + scale[1..]));
        }
        return string.Join("  ·  ", bits);
    }

    public static string FormatBytes(long bytes) => bytes switch
    {
        >= 1L << 30 => $"{bytes / (double)(1L << 30):0.0} GB",
        >= 1L << 20 => $"{bytes / (double)(1L << 20):0.0} MB",
        >= 1L << 10 => $"{bytes / (double)(1L << 10):0} KB",
        _ => $"{bytes} B",
    };
}
