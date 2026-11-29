using GrimPlanner.App.Services;
using GrimPlanner.App.Viewer;
using GrimPlanner.Core.Library;
using Godot;

namespace GrimPlanner.App.Ui;

/// <summary>
/// Tiles of models or bits. Thumbnails are requested only for tiles on screen (plus a margin),
/// so a list of thousands of bits costs nothing until you scroll to it.
/// </summary>
public partial class ResultsGrid : ItemList
{
    private readonly List<object> _items = new();
    private readonly HashSet<int> _requested = new();
    private ThumbnailRenderer _thumbnails = null!;
    private Texture2D? _placeholder;

    public event Action<ModelEntry>? ModelChosen;
    public event Action<PartEntry>? PartChosen;

    public void Setup(ThumbnailRenderer thumbnails, int tileSize)
    {
        _thumbnails = thumbnails;
        FixedIconSize = new Vector2I(tileSize, tileSize);
        FixedColumnWidth = tileSize + 12;
        _placeholder = Placeholder(tileSize);
    }

    public override void _Ready()
    {
        IconMode = IconModeEnum.Top;
        MaxColumns = 0;
        SameColumnWidth = true;
        MaxTextLines = 2;
        TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        SelectMode = SelectModeEnum.Single;
        SizeFlagsHorizontal = SizeFlags.ExpandFill;
        SizeFlagsVertical = SizeFlags.ExpandFill;
        ItemSelected += index =>
        {
            switch (_items[(int)index])
            {
                case ModelEntry model:
                    ModelChosen?.Invoke(model);
                    break;
                case PartEntry part:
                    PartChosen?.Invoke(part);
                    break;
            }
        };
        GetVScrollBar().ValueChanged += _ => RequestVisible();
        Resized += RequestVisible;
    }

    /// <summary>Selects a tile as if it was clicked.</summary>
    public void Activate(int index)
    {
        if (index < 0 || index >= ItemCount)
        {
            return;
        }
        Select(index);
        EnsureCurrentIsVisible();
        EmitSignal(ItemList.SignalName.ItemSelected, index);
    }

    public void ShowModels(IReadOnlyList<ModelEntry> models) => Fill(models.Cast<object>().ToList());

    public void ShowParts(IReadOnlyList<PartEntry> parts) => Fill(parts.Cast<object>().ToList());

    private void Fill(List<object> items)
    {
        _thumbnails.NewGeneration();
        _requested.Clear();
        Clear();
        _items.Clear();
        _items.AddRange(items);
        foreach (var item in items)
        {
            var (text, tooltip) = item switch
            {
                ModelEntry m => (m.Name, m.RelativePath),
                PartEntry p => (p.Name, $"{Localization.T("part." + p.Type)} · {p.Model.Name}"),
                _ => (item.ToString() ?? string.Empty, string.Empty),
            };
            var index = AddItem(text, _placeholder);
            SetItemTooltip(index, tooltip);
        }
        GetVScrollBar().Value = 0;
        CallDeferred(MethodName.RequestVisible);
    }

    private void RequestVisible()
    {
        if (ItemCount == 0 || _thumbnails is null)
        {
            return;
        }
        var first = Math.Max(0, GetItemAtPosition(new Vector2(4, 4), exact: false));
        var last = GetItemAtPosition(Size - new Vector2(4, 4), exact: false);
        if (last < 0)
        {
            last = ItemCount - 1;
        }
        var columns = Math.Max(1, (int)(Size.X / FixedColumnWidth));
        last = Math.Min(ItemCount - 1, last + columns * 2); // one more screen row or two
        for (var index = first; index <= last; index++)
        {
            if (!_requested.Add(index))
            {
                continue;
            }
            var source = SourceFor(_items[index]);
            if (source is null)
            {
                continue;
            }
            var captured = index;
            var item = _items[index];
            _thumbnails.Request(source, texture =>
            {
                if (captured < ItemCount && ReferenceEquals(_items[captured], item))
                {
                    SetItemIcon(captured, texture);
                }
            });
        }
    }

    private static string? SourceFor(object item) => item switch
    {
        ModelEntry m => m.Images.FirstOrDefault(ThumbnailRenderer.IsLoadableImage) ?? m.MainPart?.PreferredFile.Path,
        PartEntry p => p.PreferredFile.Path,
        _ => null,
    };

    private static Texture2D Placeholder(int size)
    {
        var image = Image.CreateEmpty(size, size, false, Image.Format.Rgba8);
        image.Fill(new Color(0.13f, 0.135f, 0.15f));
        return ImageTexture.CreateFromImage(image);
    }
}
