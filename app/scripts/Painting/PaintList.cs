using GrimPlanner.App.Services;
using GrimPlanner.Core.Painting;
using Godot;

namespace GrimPlanner.App.Painting;

/// <summary>
/// A searchable list of paints with colour swatches: brand filter, search box, list. Used for the
/// current paint in the paint panel and in the paint chooser of the scheme editor.
/// </summary>
public partial class PaintList : VBoxContainer
{
    private static readonly Dictionary<string, ImageTexture> Swatches = new(StringComparer.Ordinal);
    private PaintCatalog _catalog = PaintCatalog.WithBuiltIn();
    private IReadOnlyList<string> _pinned = Array.Empty<string>();
    private readonly List<Paint> _shown = new();
    private OptionButton _brand = null!;
    private LineEdit _search = null!;
    private ItemList _list = null!;

    public event Action<Paint>? Chosen;

    public override void _Ready()
    {
        AddThemeConstantOverride("separation", 4);
        var bar = new HBoxContainer();
        _search = new LineEdit { PlaceholderText = Localization.T("paint.search"), ClearButtonEnabled = true, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _search.TextChanged += _ => Fill();
        bar.AddChild(_search);
        _brand = new OptionButton();
        _brand.ItemSelected += _ => Fill();
        bar.AddChild(_brand);
        AddChild(bar);
        _list = new ItemList { SizeFlagsVertical = SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(0, 150), SelectMode = ItemList.SelectModeEnum.Single };
        _list.ItemSelected += index =>
        {
            if (index >= 0 && index < _shown.Count)
            {
                Chosen?.Invoke(_shown[(int)index]);
            }
        };
        AddChild(_list);
        FillBrands();
        Fill();
    }

    /// <summary>Shows this catalogue; <paramref name="pinned"/> paints (the scheme's) come first while the search is empty.</summary>
    public void SetCatalog(PaintCatalog catalog, IReadOnlyList<string>? pinned = null)
    {
        _catalog = catalog;
        _pinned = pinned ?? Array.Empty<string>();
        if (IsNodeReady())
        {
            FillBrands();
            Fill();
        }
    }

    public static ImageTexture Swatch(Paint? paint)
    {
        var hex = paint?.Hex ?? Core.Painting.Paint.ToHex(Painter.Bare);
        if (!Swatches.TryGetValue(hex, out var texture))
        {
            var image = Image.CreateEmpty(14, 14, false, Image.Format.Rgba8);
            var c = paint?.Color ?? Painter.Bare;
            image.Fill(new Color(c.X, c.Y, c.Z));
            Swatches[hex] = texture = ImageTexture.CreateFromImage(image);
        }
        return texture;
    }

    private void FillBrands()
    {
        var previous = _brand.Selected > 0 ? _brand.GetItemText(_brand.Selected) : null;
        _brand.Clear();
        _brand.AddItem(Localization.T("paint.brand_all"));
        foreach (var brand in _catalog.Brands)
        {
            _brand.AddItem(brand);
        }
        var index = previous is null ? 0 : Enumerable.Range(0, _brand.ItemCount).FirstOrDefault(i => _brand.GetItemText(i) == previous);
        _brand.Select(index);
    }

    private void Fill()
    {
        _list.Clear();
        _shown.Clear();
        var brand = _brand.Selected > 0 ? _brand.GetItemText(_brand.Selected) : null;
        IEnumerable<Paint> paints;
        if (string.IsNullOrWhiteSpace(_search.Text) && brand is null)
        {
            // the scheme's paints first, then the rest
            var pinned = _pinned.Select(_catalog.Find).Where(p => p is not null).Select(p => p!).Distinct().ToList();
            paints = pinned.Concat(_catalog.All.Where(p => !pinned.Contains(p)).Take(300));
        }
        else
        {
            paints = _catalog.Search(_search.Text, brand, limit: 400);
        }
        foreach (var paint in paints)
        {
            _shown.Add(paint);
            var index = _list.AddItem(paint.DisplayName, Swatch(paint));
            _list.SetItemTooltip(index, paint.Code is null ? paint.Hex : $"{paint.Code} · {paint.Hex}");
        }
    }
}

/// <summary>A dialog around a <see cref="PaintList"/>: pick one paint, or clear the slot.</summary>
public partial class PaintChooser : ConfirmationDialog
{
    private PaintList _list = null!;
    private Paint? _choice;
    private Action<Paint?>? _done;

    public override void _Ready()
    {
        Title = Localization.T("paint.choose");
        Size = new Vector2I(520, 560);
        _list = new PaintList { SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        _list.Chosen += paint => _choice = paint;
        AddChild(_list);
        AddButton(Localization.T("paint.clear"), right: false, action: "clear");
        Confirmed += () =>
        {
            if (_choice is not null)
            {
                _done?.Invoke(_choice); // clearing a slot is the Clear button's job
            }
        };
        CustomAction += action =>
        {
            if (action == "clear")
            {
                _done?.Invoke(null);
                Hide();
            }
        };
    }

    public void Open(PaintCatalog catalog, IReadOnlyList<string> pinned, Action<Paint?> done)
    {
        _choice = null;
        _done = done;
        _list.SetCatalog(catalog, pinned);
        PopupCentered();
    }
}
