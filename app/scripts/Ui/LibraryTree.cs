using GrimPlanner.App.Services;
using GrimPlanner.Core.Library;
using GrimPlanner.Core.Search;
using Godot;

namespace GrimPlanner.App.Ui;

/// <summary>
/// The library sidebar: Named Characters by character, chapters with their categories, the
/// Universal builder parts, other factions, hobby tools. Each entry is a filter for the search.
/// </summary>
public partial class LibraryTree : Tree
{
    private readonly List<CatalogQuery> _filters = new();

    public event Action<CatalogQuery>? FilterChosen;

    public override void _Ready()
    {
        HideRoot = true;
        SelectMode = SelectModeEnum.Single;
        CustomMinimumSize = new Vector2(230, 0);
        ItemSelected += () =>
        {
            if (GetSelected() is { } item && item.GetMetadata(0).VariantType == Variant.Type.Int)
            {
                FilterChosen?.Invoke(_filters[item.GetMetadata(0).AsInt32()]);
            }
        };
    }

    public void Build(Catalog catalog)
    {
        Clear();
        _filters.Clear();
        var root = CreateItem();

        var all = Add(root, Localization.T("tree.all"), catalog.Models.Count, new CatalogQuery());

        bool InSection(ModelEntry m, string section) => m.Section == section;

        var named = catalog.Models.Where(m => InSection(m, Sections.Named)).ToList();
        if (named.Count > 0)
        {
            var node = Add(root, Localization.T("tree.named"), named.Count, new CatalogQuery { Section = Sections.Named });
            foreach (var (character, count) in catalog.TagValues(TagKeys.Character, m => InSection(m, Sections.Named)))
            {
                Add(node, character, count, new CatalogQuery { Section = Sections.Named, Character = character });
            }
            node.Collapsed = true;
        }

        var chapters = catalog.TagValues(TagKeys.Chapter);
        if (chapters.Count > 0)
        {
            var node = AddHeading(root, Localization.T("tree.chapters"));
            foreach (var (chapter, count) in chapters)
            {
                var chapterNode = Add(node, chapter, count, new CatalogQuery { Chapter = chapter });
                var namedHere = catalog.Models.Count(m => InSection(m, Sections.Named) && m.Tag(TagKeys.Chapter) == chapter);
                if (namedHere > 0)
                {
                    Add(chapterNode, Localization.T("tree.named"), namedHere, new CatalogQuery { Section = Sections.Named, Chapter = chapter });
                }
                foreach (var (category, categoryCount) in catalog.TagValues(TagKeys.Category, m => InSection(m, Sections.Chapter) && m.Tag(TagKeys.Chapter) == chapter))
                {
                    Add(chapterNode, category, categoryCount, new CatalogQuery { Section = Sections.Chapter, Chapter = chapter, Category = category });
                }
                chapterNode.Collapsed = true;
            }
        }

        AddSection(root, catalog, Sections.Universal, "tree.universal", TagKeys.Category);

        var factions = catalog.TagValues(TagKeys.Faction, m => InSection(m, Sections.Faction));
        if (factions.Count > 0)
        {
            var node = AddHeading(root, Localization.T("tree.factions"));
            foreach (var (faction, count) in factions)
            {
                Add(node, faction, count, new CatalogQuery { Section = Sections.Faction, Faction = faction });
            }
        }

        AddSection(root, catalog, Sections.Tools, "tree.tools", null);
        AddSection(root, catalog, Sections.Unsorted, "tree.unsorted", null);
        all.Select(0);
    }

    private void AddSection(TreeItem root, Catalog catalog, string section, string labelKey, string? childTag)
    {
        var count = catalog.Models.Count(m => m.Section == section);
        if (count == 0)
        {
            return;
        }
        var node = Add(root, Localization.T(labelKey), count, new CatalogQuery { Section = section });
        if (childTag is null)
        {
            return;
        }
        foreach (var (value, valueCount) in catalog.TagValues(childTag, m => m.Section == section))
        {
            Add(node, value, valueCount, new CatalogQuery { Section = section, Category = value });
        }
    }

    private TreeItem Add(TreeItem parent, string text, int count, CatalogQuery filter)
    {
        var item = CreateItem(parent);
        item.SetText(0, $"{text}  ({count})");
        item.SetMetadata(0, _filters.Count);
        _filters.Add(filter);
        return item;
    }

    private TreeItem AddHeading(TreeItem parent, string text)
    {
        var item = CreateItem(parent);
        item.SetText(0, text);
        item.SetSelectable(0, false);
        item.SetCustomColor(0, AppTheme.Muted);
        return item;
    }
}
