using GrimPlanner.App.Services;
using GrimPlanner.Core.Kitbash;
using GrimPlanner.Core.Painting;
using Godot;

namespace GrimPlanner.App.Painting;

/// <summary>The paints on the user's shelf: pick from the catalogue to add, remove from the list.</summary>
public partial class InventoryDialog : AcceptDialog
{
    private KitbashStore _store = null!;
    private PaintCatalog _catalog = PaintCatalog.WithBuiltIn();
    private PaintList _picker = null!;
    private ItemList _owned = null!;
    private readonly List<string> _ownedIds = new();

    public override void _Ready()
    {
        Title = Localization.T("inventory.title");
        Size = new Vector2I(820, 560);
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 12);
        var left = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        left.AddChild(new Label { Text = Localization.T("inventory.catalogue") });
        _picker = new PaintList { SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        _picker.Chosen += paint =>
        {
            _store.SetOwned(paint.Id, true);
            Fill();
        };
        left.AddChild(_picker);
        row.AddChild(left);
        var right = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        right.AddChild(new Label { Text = Localization.T("inventory.owned") });
        _owned = new ItemList { SizeFlagsVertical = Control.SizeFlags.ExpandFill, SelectMode = ItemList.SelectModeEnum.Single };
        right.AddChild(_owned);
        var remove = new Button { Text = Localization.T("inventory.remove"), SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin };
        remove.Pressed += () =>
        {
            var selected = _owned.GetSelectedItems();
            if (selected.Length > 0 && selected[0] < _ownedIds.Count)
            {
                _store.SetOwned(_ownedIds[selected[0]], false);
                Fill();
            }
        };
        right.AddChild(remove);
        row.AddChild(right);
        AddChild(row);
    }

    public void Open(KitbashStore store, PaintCatalog catalog)
    {
        _store = store;
        _catalog = catalog;
        _picker.SetCatalog(catalog);
        Fill();
        PopupCentered();
    }

    private void Fill()
    {
        _owned.Clear();
        _ownedIds.Clear();
        foreach (var id in _store.OwnedPaints().OrderBy(id => _catalog.Find(id)?.DisplayName ?? id, StringComparer.OrdinalIgnoreCase))
        {
            var paint = _catalog.Find(id);
            _ownedIds.Add(id);
            _owned.AddItem(paint?.DisplayName ?? id, PaintList.Swatch(paint));
        }
    }
}
