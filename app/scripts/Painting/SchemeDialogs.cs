using GrimPlanner.App.Services;
using GrimPlanner.Core.Painting;
using Godot;

namespace GrimPlanner.App.Painting;

/// <summary>
/// Edits a chapter palette: its name, the library chapters it is picked for, and per role the base,
/// shade, layer and highlight paints. A built-in scheme is saved as the user's own copy.
/// </summary>
public partial class SchemeEditor : ConfirmationDialog
{
    private static readonly string[] Steps = { "base", "shade", "layer", "highlight" };
    private LineEdit _name = null!;
    private LineEdit _chapters = null!;
    private GridContainer _grid = null!;
    private PaintChooser _chooser = null!;
    private PaintCatalog _catalog = PaintCatalog.WithBuiltIn();
    private ChapterScheme _draft = null!;
    private Action<ChapterScheme>? _done;

    public override void _Ready()
    {
        Title = Localization.T("paint.edit_scheme");
        Size = new Vector2I(760, 640);
        var column = new VBoxContainer();
        column.AddThemeConstantOverride("separation", 6);
        var nameRow = new HBoxContainer();
        nameRow.AddChild(new Label { Text = Localization.T("paint.scheme_name"), CustomMinimumSize = new Vector2(110, 0) });
        _name = new LineEdit { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, MaxLength = ChapterScheme.MaxNameLength };
        nameRow.AddChild(_name);
        column.AddChild(nameRow);
        var chapterRow = new HBoxContainer();
        chapterRow.AddChild(new Label { Text = Localization.T("paint.scheme_chapters"), CustomMinimumSize = new Vector2(110, 0) });
        _chapters = new LineEdit { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        chapterRow.AddChild(_chapters);
        column.AddChild(chapterRow);

        var scroll = new ScrollContainer { SizeFlagsVertical = Control.SizeFlags.ExpandFill, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        _grid = new GridContainer { Columns = 5, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _grid.AddThemeConstantOverride("h_separation", 6);
        scroll.AddChild(_grid);
        column.AddChild(scroll);
        AddChild(column);

        _chooser = new PaintChooser();
        AddChild(_chooser);
        Confirmed += () =>
        {
            _draft.Name = string.IsNullOrWhiteSpace(_name.Text) ? _draft.Name : _name.Text.Trim();
            _draft.Chapters = _chapters.Text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Take(50).ToList();
            _done?.Invoke(_draft);
        };
    }

    /// <summary>Opens a copy of <paramref name="scheme"/>; <paramref name="done"/> gets the edited user scheme.</summary>
    public void Open(ChapterScheme scheme, PaintCatalog catalog, Action<ChapterScheme> done)
    {
        _catalog = catalog;
        _done = done;
        _draft = scheme.BuiltIn || !scheme.Id.StartsWith(Paint.CustomPrefix, StringComparison.Ordinal)
            ? scheme.CopyAs(Paint.CustomPrefix + Guid.NewGuid().ToString("N"), scheme.Name + " *")
            : scheme.CopyAs(scheme.Id, scheme.Name);
        _name.Text = _draft.Name;
        _chapters.Text = string.Join(", ", _draft.Chapters);
        FillGrid();
        PopupCentered();
    }

    private void FillGrid()
    {
        foreach (var child in _grid.GetChildren())
        {
            child.QueueFree();
        }
        _grid.AddChild(new Label());
        foreach (var step in Steps)
        {
            _grid.AddChild(new Label { Text = Localization.T("paint." + step) });
        }
        foreach (var role in Enum.GetValues<RegionRole>())
        {
            _grid.AddChild(new Label { Text = Localization.T("role." + role) });
            var recipe = _draft.For(role) ?? new RoleRecipe(null);
            for (var s = 0; s < Steps.Length; s++)
            {
                var step = s;
                var id = Step(recipe, step);
                var paint = _catalog.Find(id);
                var button = new Button
                {
                    Text = paint?.Name ?? Localization.T("paint.none"),
                    Icon = paint is null ? null : PaintList.Swatch(paint),
                    TooltipText = paint?.DisplayName ?? string.Empty,
                    SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
                    ClipText = true,
                    CustomMinimumSize = new Vector2(130, 0),
                };
                button.Pressed += () => _chooser.Open(_catalog, _draft.Roles.Values.SelectMany(r => r.PaintIds).Distinct().ToList(), chosen =>
                {
                    var current = _draft.For(role) ?? new RoleRecipe(null);
                    _draft.Roles[role] = WithStep(current, step, chosen?.Id);
                    FillGrid();
                });
                _grid.AddChild(button);
            }
        }
    }

    private static string? Step(RoleRecipe recipe, int step) => step switch
    {
        0 => recipe.Base,
        1 => recipe.Shade,
        2 => recipe.Layer,
        _ => recipe.Highlight,
    };

    private static RoleRecipe WithStep(RoleRecipe recipe, int step, string? id) => step switch
    {
        0 => recipe with { Base = id },
        1 => recipe with { Shade = id },
        2 => recipe with { Layer = id },
        _ => recipe with { Highlight = id },
    };
}

/// <summary>Adds a paint of the user's own (another brand, a mix) to the catalogue.</summary>
public partial class CustomPaintDialog : ConfirmationDialog
{
    private LineEdit _brand = null!;
    private LineEdit _name = null!;
    private ColorPickerButton _colour = null!;
    private CheckBox _metallic = null!;
    private Action<Paint>? _done;

    public override void _Ready()
    {
        Title = Localization.T("paint.custom_title");
        var column = new VBoxContainer();
        column.AddThemeConstantOverride("separation", 6);
        column.AddChild(Row("paint.custom_brand", _brand = new LineEdit { MaxLength = 60 }));
        column.AddChild(Row("paint.custom_name", _name = new LineEdit { MaxLength = 80 }));
        column.AddChild(Row("paint.custom_colour", _colour = new ColorPickerButton { EditAlpha = false, CustomMinimumSize = new Vector2(80, 28) }));
        _metallic = new CheckBox { Text = Localization.T("paint.custom_metallic") };
        column.AddChild(_metallic);
        AddChild(column);
        Confirmed += () =>
        {
            if (string.IsNullOrWhiteSpace(_name.Text))
            {
                return;
            }
            var c = _colour.Color;
            _done?.Invoke(new Paint
            {
                Id = Paint.CustomPrefix + Guid.NewGuid().ToString("N"),
                Brand = string.IsNullOrWhiteSpace(_brand.Text) ? Localization.T("paint.custom_default_brand") : _brand.Text.Trim(),
                Name = _name.Text.Trim(),
                Hex = Paint.ToHex(new System.Numerics.Vector3(c.R, c.G, c.B)),
                Metallic = _metallic.ButtonPressed,
            });
        };
    }

    public void Open(Action<Paint> done)
    {
        _done = done;
        _name.Text = string.Empty;
        _colour.Color = new Color(0.5f, 0.5f, 0.5f);
        _metallic.ButtonPressed = false;
        PopupCentered(new Vector2I(420, 220));
    }

    private static HBoxContainer Row(string key, Control field)
    {
        var row = new HBoxContainer();
        row.AddChild(new Label { Text = Localization.T(key), CustomMinimumSize = new Vector2(100, 0) });
        field.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        row.AddChild(field);
        return row;
    }
}
