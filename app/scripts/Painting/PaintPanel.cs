using GrimPlanner.App.Builder;
using GrimPlanner.App.Services;
using GrimPlanner.App.Viewer;
using GrimPlanner.Core.Kitbash;
using GrimPlanner.Core.Library;
using GrimPlanner.Core.Mesh;
using GrimPlanner.Core.Painting;
using Godot;
using Decal = GrimPlanner.Core.Painting.Decal;
using NVector3 = System.Numerics.Vector3;

namespace GrimPlanner.App.Painting;

public enum PaintTool
{
    Regions,
    Fill,
    Brush,
    Erase,
    Decal,
}

/// <summary>
/// The builder's paint mode, shown in place of the assembly inspector: the build's chapter scheme,
/// auto-paint per part, tools (regions and their roles, fill, brush, erase, decals), the current
/// paint, and the painting guide. Parts are coloured on their working mesh and the colours carried
/// to the display mesh by nearest vertex.
/// </summary>
public partial class PaintPanel : ScrollContainer
{
    /// <summary>What painting needs about one part file, computed once.</summary>
    private sealed class PaintPart
    {
        public required PartAssets Assets { get; init; }
        public required PartRegions Regions { get; set; }
        public required int[] DisplayToWorking { get; init; }
        public required VertexGrid Grid { get; init; }
    }

    private KitbashStore _store = null!;
    private PartCache _cache = null!;
    private BuilderScene _scene = null!;
    private Func<Catalog> _catalog = null!;
    private Func<Build?> _build = null!;
    private Func<BuildNode?> _selected = null!;
    private Action<string> _status = null!;

    private PaintCatalog _paints = PaintCatalog.WithBuiltIn();
    private List<ChapterScheme> _schemes = new();
    private readonly Dictionary<string, Task<PaintPart>> _parts = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Texture2D?> _decalImages = new(StringComparer.Ordinal);
    private PaintTool _tool = PaintTool.Regions;
    private int _region = -1;
    private string? _paintId;
    private string? _pendingDecal;
    private bool _brushing;
    private ulong _lastBrushRepaint;

    private OptionButton _scheme = null!;
    private CheckBox _auto = null!;
    private OptionButton _toolPicker = null!;
    private HSlider _brushSize = null!;
    private Label _regionLabel = null!;
    private OptionButton _role = null!;
    private Label _current = null!;
    private PaintList _paintList = null!;
    private ItemList _decals = null!;
    private HSlider _decalSize = null!;
    private SchemeEditor _schemeEditor = null!;
    private CustomPaintDialog _customPaint = null!;
    private AcceptDialog _guide = null!;
    private RichTextLabel _guideText = null!;
    private FileDialog _decalDialog = null!;

    private InventoryDialog? _inventory;
    private bool _inventoryEnabled;

    public void Setup(KitbashStore store, PartCache cache, BuilderScene scene, Func<Catalog> catalog,
        Func<Build?> build, Func<BuildNode?> selected, Action<string> status, bool inventoryEnabled = false)
    {
        _inventoryEnabled = inventoryEnabled;
        _store = store;
        _cache = cache;
        _scene = scene;
        _catalog = catalog;
        _build = build;
        _selected = selected;
        _status = status;
        _scene.PartLoaded += id =>
        {
            if (IsVisibleInTree() && _build() is { } b && b.Find(id) is { } node)
            {
                _ = Repaint(node);
            }
        };
        LoadCatalogs();
    }

    /// <summary>The scheme the open build is painted with.</summary>
    public ChapterScheme CurrentScheme
    {
        get
        {
            var build = _build();
            return build is null
                ? SchemeLibrary.ForTags(_schemes, Enumerable.Empty<string>())
                : SchemeLibrary.ForBuild(build, _schemes, TagsOfModel);
        }
    }

    public PaintCatalog Paints => _paints;

    /// <summary>Regions of the parts of the open build that are known so far, by part key (for unit export).</summary>
    public IReadOnlyDictionary<string, PartRegions> KnownRegions()
    {
        var found = new Dictionary<string, PartRegions>(StringComparer.Ordinal);
        foreach (var task in _parts.Values.Where(t => t.IsCompletedSuccessfully))
        {
            found[task.Result.Assets.Key] = task.Result.Regions;
        }
        return found;
    }

    public override void _Ready()
    {
        HorizontalScrollMode = ScrollMode.Disabled;
        var box = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        box.AddThemeConstantOverride("separation", 6);
        AddChild(box);

        box.AddChild(Heading("paint.scheme"));
        _scheme = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill, ClipText = true };
        _scheme.ItemSelected += index => ChooseScheme((int)index);
        box.AddChild(_scheme);
        var schemeRow = new HBoxContainer();
        schemeRow.AddChild(SmallButton("paint.edit_scheme", () => _schemeEditor.Open(CurrentScheme, _paints, SaveScheme)));
        schemeRow.AddChild(SmallButton("paint.guide", ShowGuide));
        box.AddChild(schemeRow);

        box.AddChild(new HSeparator());
        _auto = new CheckBox { Text = Localization.T("paint.auto") };
        _auto.Toggled += SetAuto;
        box.AddChild(_auto);
        box.AddChild(Row("paint.tool", _toolPicker = new OptionButton()));
        foreach (var tool in Enum.GetValues<PaintTool>())
        {
            _toolPicker.AddItem(Localization.T("paint.tool." + tool), (int)tool);
        }
        _toolPicker.ItemSelected += index => SetTool((PaintTool)_toolPicker.GetItemId((int)index));
        _brushSize = new HSlider { MinValue = 0.5, MaxValue = 10, Step = 0.5, Value = 2 };
        box.AddChild(Row("paint.brush_size", _brushSize));

        box.AddChild(new HSeparator());
        box.AddChild(Heading("paint.region"));
        _regionLabel = new Label { Text = "–" };
        box.AddChild(_regionLabel);
        box.AddChild(Row("paint.role", _role = new OptionButton()));
        foreach (var role in Enum.GetValues<RegionRole>())
        {
            _role.AddItem(Localization.T("role." + role), (int)role);
        }
        _role.ItemSelected += index => SetRole((RegionRole)_role.GetItemId((int)index));
        var regionRow = new HBoxContainer();
        regionRow.AddChild(SmallButton("paint.find_regions", FindRegionsAgain));
        regionRow.AddChild(SmallButton("paint.clear_part", ClearPart));
        box.AddChild(regionRow);

        box.AddChild(new HSeparator());
        box.AddChild(Heading("paint.paint"));
        _current = new Label { ClipText = true };
        box.AddChild(_current);
        _paintList = new PaintList { CustomMinimumSize = new Vector2(0, 220) };
        _paintList.Chosen += paint =>
        {
            _paintId = paint.Id;
            ShowCurrentPaint();
        };
        box.AddChild(_paintList);
        box.AddChild(SmallButton("paint.add_paint", () => _customPaint.Open(AddCustomPaint)));
        if (_inventoryEnabled)
        {
            box.AddChild(SmallButton("paint.my_paints", () => _inventory!.Open(_store, _paints)));
            _inventory = new InventoryDialog();
            AddChild(_inventory);
        }

        box.AddChild(new HSeparator());
        box.AddChild(Heading("paint.decals"));
        _decals = new ItemList { CustomMinimumSize = new Vector2(0, 60), SelectMode = ItemList.SelectModeEnum.Single };
        box.AddChild(_decals);
        var decalRow = new HBoxContainer();
        decalRow.AddChild(SmallButton("paint.load_decal", () => _decalDialog.PopupCentered(new Vector2I(800, 560))));
        decalRow.AddChild(SmallButton("paint.remove_decal", RemoveDecal));
        box.AddChild(decalRow);
        _decalSize = new HSlider { MinValue = 2, MaxValue = 40, Step = 0.5, Value = 8 };
        box.AddChild(Row("paint.decal_size", _decalSize));

        _schemeEditor = new SchemeEditor();
        AddChild(_schemeEditor);
        _customPaint = new CustomPaintDialog();
        AddChild(_customPaint);
        _guide = new AcceptDialog { Title = Localization.T("paint.guide") };
        _guideText = new RichTextLabel { BbcodeEnabled = true, CustomMinimumSize = new Vector2(620, 480), SelectionEnabled = true };
        _guide.AddChild(_guideText);
        AddChild(_guide);
        _decalDialog = new FileDialog
        {
            FileMode = FileDialog.FileModeEnum.OpenFile,
            Access = FileDialog.AccessEnum.Filesystem,
            UseNativeDialog = true,
            Filters = new[] { "*.png, *.jpg, *.jpeg, *.webp ; Images" },
        };
        _decalDialog.FileSelected += LoadDecal;
        AddChild(_decalDialog);

        FillSchemes();
        _paintList.SetCatalog(_paints, CurrentScheme.Roles.Values.SelectMany(r => r.PaintIds).Distinct().ToList());
        ShowCurrentPaint();
    }

    // ---------- called by the builder ----------

    /// <summary>A build was opened or paint mode switched on: colour every part.</summary>
    public void RepaintAll()
    {
        if (_build() is not { } build)
        {
            return;
        }
        FillSchemes();
        foreach (var node in build.Nodes.ToList())
        {
            _ = Repaint(node);
        }
    }

    public void OnSelectionChanged()
    {
        _region = -1;
        ShowNode();
        RepaintAll();
    }

    /// <summary>A click on the 3D view in paint mode; true when a tool used it (no orbit then).</summary>
    public bool HandlePress(Vector2 screen)
    {
        if (_build() is not { } build || _scene.Pick(build, screen) is not { } hit || build.Find(hit.Node) is not { } node)
        {
            return false;
        }
        if (node != _selected())
        {
            return false; // the builder selects it; the next click paints
        }
        _ = UseTool(node, hit.Hit, pressed: true);
        return true;
    }

    public void HandleDrag(Vector2 screen)
    {
        if (!_brushing || _build() is not { } build || _scene.Pick(build, screen) is not { } hit || build.Find(hit.Node) is not { } node || node != _selected())
        {
            return;
        }
        _ = UseTool(node, hit.Hit, pressed: false);
    }

    public void HandleRelease()
    {
        if (_brushing && _selected() is { } node)
        {
            _ = Repaint(node);
        }
        _brushing = false;
    }

    public bool Brushing => _brushing;

    /// <summary>After a unit file import: its scheme, user paints and region roles join this machine's.</summary>
    public void Adopt(KitbashJson.UnitFile unit, Build build)
    {
        foreach (var paint in unit.Paints.Where(p => _paints.Find(p.Id) is null))
        {
            _store.SavePaint(paint);
        }
        if (unit.Scheme is { } scheme && scheme.Id.StartsWith(Paint.CustomPrefix, StringComparison.Ordinal)
            && !_schemes.Any(s => s.Id == scheme.Id))
        {
            // someone else's palette paints the build it came with, but must not take over the
            // automatic choice for this library's chapters; roles it leaves out come from the default
            var adopted = scheme.CopyAs(scheme.Id, scheme.Name);
            adopted.Chapters = new List<string>();
            foreach (var role in Enum.GetValues<RegionRole>())
            {
                if (adopted.For(role) is null && SchemeLibrary.BuiltIn[0].For(role) is { } fallback)
                {
                    adopted.Roles[role] = fallback;
                }
            }
            _store.SaveScheme(adopted);
        }
        LoadCatalogs();
        _pinnedFor = null; // the list shows the paints the unit brought
        foreach (var (key, roles) in unit.Roles)
        {
            if (_store.GetRegions(key) is null && build.Nodes.FirstOrDefault(n => n.PartKey == key) is { } node)
            {
                _ = AdoptRoles(node, roles);
            }
        }
    }

    // ---------- tools ----------

    private async Task UseTool(BuildNode node, MeshHit hit, bool pressed)
    {
        var part = await PartFor(node);
        if (part is null || !IsInstanceValid(this))
        {
            return;
        }
        var working = part.Assets.Working;
        var vertex = NearestCorner(working, hit);
        var region = vertex >= 0 && vertex < part.Regions.VertexRegion.Length ? part.Regions.VertexRegion[vertex] : -1;
        switch (_tool)
        {
            case PaintTool.Regions when pressed:
                _region = region;
                ShowNode();
                await Repaint(node);
                break;
            case PaintTool.Fill when pressed:
                if (!HavePaint() || region < 0)
                {
                    return;
                }
                PaintOf(node).Regions[region] = _paintId!;
                _region = region;
                Changed(node);
                await Repaint(node);
                break;
            case PaintTool.Brush:
            case PaintTool.Erase:
                if (_tool == PaintTool.Brush && !HavePaint())
                {
                    return;
                }
                _brushing = true;
                var paint = PaintOf(node);
                foreach (var v in part.Grid.Within(hit.Point, (float)_brushSize.Value))
                {
                    if (_tool == PaintTool.Erase)
                    {
                        paint.Vertices.Remove(v);
                    }
                    else if (paint.Vertices.Count < NodePaint.MaxVertexPaints || paint.Vertices.ContainsKey(v))
                    {
                        paint.Vertices[v] = _paintId!;
                    }
                    else
                    {
                        _status(Localization.T("paint.too_many"));
                        break;
                    }
                }
                Changed(node);
                // repaint while dragging, but not on every mouse event
                var now = Time.GetTicksMsec();
                if (pressed || now - _lastBrushRepaint > 80)
                {
                    _lastBrushRepaint = now;
                    await Repaint(node);
                }
                break;
            case PaintTool.Decal when pressed:
                PlaceDecal(node, hit);
                await Repaint(node);
                break;
        }
    }

    private bool HavePaint()
    {
        if (_paintId is not null && _paints.Find(_paintId) is not null)
        {
            return true;
        }
        _status(Localization.T("paint.no_paint"));
        return false;
    }

    private static int NearestCorner(MeshData working, MeshHit hit)
    {
        if (hit.Triangle < 0 || hit.Triangle * 3 + 2 >= working.Indices.Length)
        {
            return -1;
        }
        var best = -1;
        var bestDistance = float.MaxValue;
        for (var c = 0; c < 3; c++)
        {
            var v = working.Indices[hit.Triangle * 3 + c];
            var d = NVector3.DistanceSquared(working.Vertices[v], hit.Point);
            if (d < bestDistance)
            {
                bestDistance = d;
                best = v;
            }
        }
        return best;
    }

    private void SetTool(PaintTool tool)
    {
        _tool = tool;
        if (_selected() is { } node)
        {
            _ = Repaint(node); // the region highlight shows only with the regions tool
        }
    }

    private void SetAuto(bool on)
    {
        if (_selected() is not { } node)
        {
            return;
        }
        PaintOf(node).Auto = on;
        Changed(node);
        _ = Repaint(node);
    }

    private async void SetRole(RegionRole role)
    {
        if (_selected() is not { } node || _region < 0)
        {
            return;
        }
        var part = await PartFor(node);
        if (part is null || _region >= part.Regions.Regions.Count || !IsInstanceValid(this))
        {
            return;
        }
        part.Regions = part.Regions.WithRole(_region, role);
        _store.SaveRegions(part.Assets.Key, node.FilePath, part.Regions);
        ShareRegions(part);
        _status(Localization.T("paint.saved_roles"));
        RepaintAll();
    }

    private async void FindRegionsAgain()
    {
        if (_selected() is not { } node)
        {
            return;
        }
        var part = await PartFor(node);
        if (part is null || !IsInstanceValid(this))
        {
            return;
        }
        var type = TypeOf(node);
        var regions = await Task.Run(() => RegionFinder.Find(part.Assets.Working, type));
        if (!IsInstanceValid(this))
        {
            return;
        }
        part.Regions = regions;
        _store.SaveRegions(part.Assets.Key, node.FilePath, part.Regions);
        ShareRegions(part);
        _region = -1;
        ShowNode();
        RepaintAll();
    }

    private void ClearPart()
    {
        if (_selected() is { } node)
        {
            node.Paint = null;
            Changed(node);
            ShowNode();
            _ = Repaint(node);
        }
    }

    /// <summary>Other files with the same content (same key) take the new roles too.</summary>
    private void ShareRegions(PaintPart changed)
    {
        foreach (var task in _parts.Values.Where(t => t.IsCompletedSuccessfully))
        {
            if (task.Result != changed && task.Result.Assets.Key == changed.Assets.Key)
            {
                task.Result.Regions = changed.Regions;
            }
        }
    }

    private async Task AdoptRoles(BuildNode node, List<RegionRole> roles)
    {
        var part = await PartFor(node);
        if (part is null || part.Regions.Regions.Count != roles.Count || !IsInstanceValid(this))
        {
            return; // the regions came out differently here: keep the guesses
        }
        for (var r = 0; r < roles.Count; r++)
        {
            part.Regions = part.Regions.WithRole(r, roles[r]);
        }
        _store.SaveRegions(part.Assets.Key, node.FilePath, part.Regions);
        ShareRegions(part);
        RepaintAll();
    }

    // ---------- decals ----------

    private void LoadDecal(string file)
    {
        // checked and decoded like model pictures, then re-encoded: only plain pixels are kept
        var image = ThumbnailRenderer.Decode(file, maxSide: 1024);
        if (image is null)
        {
            _status(Localization.T("paint.decal_bad"));
            return;
        }
        try
        {
            System.IO.Directory.CreateDirectory(AppPaths.DecalFolder);
            var name = Guid.NewGuid().ToString("N") + ".png";
            if (image.SavePng(System.IO.Path.Combine(AppPaths.DecalFolder, name)) != Error.Ok)
            {
                throw new System.IO.IOException("could not save the image");
            }
            _decalImages[name] = Texture(image);
            _pendingDecal = name;
            _toolPicker.Select(_toolPicker.GetItemIndex((int)PaintTool.Decal));
            _tool = PaintTool.Decal;
            _status(Localization.T("paint.decal_ready"));
        }
        catch (Exception error)
        {
            _status(Localization.T("status.warning", error.Message));
        }
    }

    private void PlaceDecal(BuildNode node, MeshHit hit)
    {
        var name = _pendingDecal ?? node.Paint?.Decals.LastOrDefault()?.Image;
        if (name is null)
        {
            _status(Localization.T("paint.decal_bad"));
            return;
        }
        var paint = PaintOf(node);
        if (paint.Decals.Count >= NodePaint.MaxDecals)
        {
            _status(Localization.T("paint.decal_full", NodePaint.MaxDecals));
            return;
        }
        // the decal faces the camera even when the part's triangles wind the other way
        var normal = hit.Normal;
        if (_build() is { } build)
        {
            var toFile = SpaceGodot.ToGodot(build.WorldTransform(node)).AffineInverse();
            var eye = SpaceGodot.ToFileSpace(toFile * _scene.Camera.GlobalPosition);
            if (NVector3.Dot(normal, eye - hit.Point) < 0)
            {
                normal = -normal;
            }
        }
        // the image stands upright: file +Z projected onto the surface, or the front for flat-lying faces
        var up = MathF.Abs(normal.Z) > 0.9f ? -NVector3.UnitY : NVector3.UnitZ;
        paint.Decals.Add(new Decal(name, hit.Point, normal, up, (float)_decalSize.Value));
        _pendingDecal = null;
        Changed(node);
        ShowNode();
        _status(Localization.T("paint.decal_placed"));
    }

    private void RemoveDecal()
    {
        if (_selected() is not { } node || node.Paint is not { } paint)
        {
            return;
        }
        var selected = _decals.GetSelectedItems();
        var index = selected.Length > 0 ? selected[0] : paint.Decals.Count - 1;
        if (index >= 0 && index < paint.Decals.Count)
        {
            paint.Decals.RemoveAt(index);
            Changed(node);
            ShowNode();
            _ = Repaint(node);
        }
    }

    private Texture2D? DecalImage(string name)
    {
        if (_decalImages.TryGetValue(name, out var cached))
        {
            return cached;
        }
        Texture2D? texture = null;
        if (NodePaint.IsPlainFileName(name))
        {
            var image = ThumbnailRenderer.Decode(System.IO.Path.Combine(AppPaths.DecalFolder, name), maxSide: 1024);
            texture = image is null ? null : Texture(image);
        }
        _decalImages[name] = texture; // a missing image (unit from another computer) is just not drawn
        return texture;
    }

    private static ImageTexture Texture(Image image)
    {
        image.GenerateMipmaps();
        return ImageTexture.CreateFromImage(image);
    }

    // ---------- schemes and paints ----------

    private void LoadCatalogs()
    {
        _paints = _store.LoadPaintCatalog();
        _schemes = _store.LoadSchemes().ToList();
    }

    private void FillSchemes()
    {
        if (_scheme is null)
        {
            return;
        }
        var current = CurrentScheme;
        _scheme.Clear();
        for (var i = 0; i < _schemes.Count; i++)
        {
            _scheme.AddItem(_schemes[i].Name, i);
        }
        _scheme.Select(Math.Max(0, _schemes.FindIndex(s => s.Id == current.Id)));
        if (_pinnedFor != current.Id)
        {
            _pinnedFor = current.Id;
            _paintList.SetCatalog(_paints, current.Roles.Values.SelectMany(r => r.PaintIds).Distinct().ToList());
        }
    }

    private string? _pinnedFor;

    /// <summary>
    /// Developer aid (--paint-demo): clicks a region, fills one and brushes a stroke through the
    /// same code paths as the mouse, so the tools can be checked in a screenshot.
    /// </summary>
    public async void Demo(Vector2 center)
    {
        SetTool(PaintTool.Regions);
        HandlePress(center);
        await ToSignal(GetTree().CreateTimer(1.0), SceneTreeTimer.SignalName.Timeout);
        _paintId = "citadel/mephiston-red-base";
        ShowCurrentPaint();
        SetTool(PaintTool.Fill);
        HandlePress(center + new Vector2(0, 90));
        await ToSignal(GetTree().CreateTimer(1.0), SceneTreeTimer.SignalName.Timeout);
        _paintId = "citadel/white-scar-layer";
        _brushSize.Value = 4;
        SetTool(PaintTool.Brush);
        HandlePress(center + new Vector2(-30, -120));
        for (var x = -30; x <= 40; x += 5)
        {
            HandleDrag(center + new Vector2(x, -120 + x / 3));
            await ToSignal(GetTree().CreateTimer(0.05), SceneTreeTimer.SignalName.Timeout);
        }
        HandleRelease();
        var badge = Image.CreateEmpty(64, 64, false, Image.Format.Rgba8);
        badge.Fill(new Color(0, 0, 0, 0));
        badge.FillRect(new Rect2I(8, 8, 48, 48), new Color(0.95f, 0.85f, 0.1f));
        badge.FillRect(new Rect2I(24, 14, 16, 36), new Color(0.75f, 0.05f, 0.05f));
        var file = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "grimplanner-demo-badge.png");
        badge.SavePng(file);
        _decalSize.Value = 14;
        LoadDecal(file);
        HandlePress(center + new Vector2(10, -40));
        await ToSignal(GetTree().CreateTimer(0.5), SceneTreeTimer.SignalName.Timeout);
        SetTool(PaintTool.Regions);
        HandlePress(center);
    }

    private void ChooseScheme(int index)
    {
        if (_build() is not { } build || index < 0 || index >= _schemes.Count)
        {
            return;
        }
        build.SchemeId = _schemes[index].Id;
        build.Touch();
        _pinnedFor = null;
        RepaintAll();
    }

    private void SaveScheme(ChapterScheme scheme)
    {
        try
        {
            scheme.Validate();
            _store.SaveScheme(scheme);
            LoadCatalogs();
            _pinnedFor = null;
            if (_build() is { } build)
            {
                build.SchemeId = scheme.Id;
                build.Touch();
            }
            _status(Localization.T("paint.scheme_saved"));
            RepaintAll();
        }
        catch (Exception error)
        {
            _status(Localization.T("status.warning", error.Message));
        }
    }

    private void AddCustomPaint(Paint paint)
    {
        _store.SavePaint(paint);
        LoadCatalogs();
        _paintId = paint.Id;
        _paintList.SetCatalog(_paints, CurrentScheme.Roles.Values.SelectMany(r => r.PaintIds).Prepend(paint.Id).Distinct().ToList());
        ShowCurrentPaint();
    }

    private void ShowGuide()
    {
        if (_build() is not { } build)
        {
            return;
        }
        var scheme = CurrentScheme;
        var regions = KnownRegions();
        // parts not opened in paint mode yet: their saved regions, else their main role
        var guide = PaintGuide.ForKnown(build, scheme, key => regions.TryGetValue(key, out var r) ? r : _store.GetRegions(key), TypeOf);
        var owned = _inventoryEnabled ? _store.OwnedPaints() : null;
        _owned = owned;
        var text = new System.Text.StringBuilder();
        text.AppendLine($"[b]{Escape(build.Name)}[/b] · {Escape(scheme.Name)}\n");
        foreach (var entry in guide)
        {
            if (entry.Role is { } role && entry.Recipe is { } recipe)
            {
                text.AppendLine($"[b]{Localization.T("role." + role)}[/b]");
                Step(text, "paint.base", recipe.Base);
                Step(text, "paint.shade", recipe.Shade);
                Step(text, "paint.layer", recipe.Layer);
                Step(text, "paint.highlight", recipe.Highlight);
            }
            else if (entry.PaintId is { } id)
            {
                text.AppendLine($"[b]{Localization.T("paint.guide_hand")}[/b]");
                Step(text, null, id);
            }
            text.AppendLine($"[color=#8a8f98]{Localization.T("paint.guide_parts", string.Join(", ", entry.Parts.Select(Escape)))}[/color]\n");
        }
        if (owned is not null)
        {
            var toBuy = GrimPlanner.Core.Collection.ShoppingList.For(PaintGuide.PaintsUsed(guide), owned, _paints);
            text.AppendLine($"[b]{Localization.T("paint.guide_to_buy")}[/b]");
            foreach (var item in toBuy)
            {
                text.AppendLine($"  [color={item.Paint?.Hex ?? "#808080"}]■[/color] {Escape(item.Paint?.DisplayName ?? item.PaintId)}");
            }
            if (toBuy.Count == 0)
            {
                text.AppendLine("  –");
            }
        }
        _guideText.Text = text.ToString();
        _guide.PopupCentered();
    }

    private void Step(System.Text.StringBuilder text, string? key, string? paintId)
    {
        if (paintId is null)
        {
            return;
        }
        var paint = _paints.Find(paintId);
        var label = key is null ? string.Empty : Localization.T(key) + ": ";
        var hex = paint?.Hex ?? "#808080";
        var have = _owned?.Contains(paintId) == true ? "  ✓" : string.Empty;
        text.AppendLine($"  [color={hex}]■[/color] {label}{Escape(paint?.DisplayName ?? paintId)}{have}");
    }

    private static string Escape(string text) => text.Replace("[", "[lb]");

    /// <summary>Paints on the shelf while a guide is being written (null when the inventory is off).</summary>
    private IReadOnlySet<string>? _owned;

    // ---------- showing ----------

    private void ShowNode()
    {
        var node = _selected();
        _auto.SetPressedNoSignal(node?.Paint?.Auto ?? true);
        _auto.Disabled = node is null;
        _decals.Clear();
        foreach (var decal in node?.Paint?.Decals ?? new List<Decal>())
        {
            _decals.AddItem($"{decal.Image[..Math.Min(8, decal.Image.Length)]}…  ·  {decal.Size:0.#} mm");
        }
        if (node is null || _region < 0 || !_parts.TryGetValue(PartCache.PieceKey(node.FilePath, node.Body), out var task) || !task.IsCompletedSuccessfully
            || _region >= task.Result.Regions.Regions.Count)
        {
            _regionLabel.Text = "–";
            _role.Disabled = true;
            return;
        }
        var regions = task.Result.Regions;
        _regionLabel.Text = Localization.T("paint.region_of", _region + 1, regions.Regions.Count);
        _role.Disabled = false;
        _role.Select(_role.GetItemIndex((int)regions.Regions[_region].Role));
    }

    private void ShowCurrentPaint()
    {
        var paint = _paints.Find(_paintId);
        _current.Text = paint is null ? "–" : paint.DisplayName;
        _current.TooltipText = paint?.Hex ?? string.Empty;
    }

    private async Task Repaint(BuildNode node)
    {
        var part = await PartFor(node);
        var build = _build();
        if (part is null || build is null || build.Find(node.Id) is null || !IsInstanceValid(this) || !IsInstanceValid(_scene))
        {
            return;
        }
        var colours = Painter.Colorize(part.Regions, node.Paint, CurrentScheme, _paints);
        var highlight = node == _selected() && _tool == PaintTool.Regions ? _region : -1;
        var map = part.DisplayToWorking;
        var display = new Color[map.Length];
        var metal = new Vector2[map.Length];
        for (var i = 0; i < map.Length; i++)
        {
            var w = map[i];
            var paint = colours[w];
            var marked = highlight >= 0 && part.Regions.VertexRegion[w] == highlight ? 1f : 0f;
            display[i] = new Color(paint.Color.X, paint.Color.Y, paint.Color.Z, marked); // sRGB; the shader converts
            metal[i] = new Vector2(paint.Metallic ? 1f : 0f, 0f);
        }
        var decals = (node.Paint?.Decals ?? new List<Decal>())
            .Select(d => (Decal: d, Image: DecalImage(d.Image)))
            .Where(d => d.Image is not null)
            .Select(d => (d.Decal, d.Image!))
            .ToList();
        _scene.SetPaint(node.Id, display, metal, decals, highlight >= 0);
    }

    /// <summary>Regions and the display-to-working map of a part file (or split part), computed off the main thread once.</summary>
    private async Task<PaintPart?> PartFor(BuildNode node)
    {
        var piece = PartCache.PieceKey(node.FilePath, node.Body);
        if (!_parts.TryGetValue(piece, out var task) || task.IsFaulted)
        {
            var type = TypeOf(node);
            _parts[piece] = task = Load(node.FilePath, node.Body, type);
        }
        try
        {
            return await task;
        }
        catch (Exception error)
        {
            _status(Localization.T("status.warning", error.Message));
            return null;
        }
    }

    private async Task<PaintPart> Load(string path, int? body, PartType type)
    {
        var assets = await _cache.Get(path, body);
        var saved = _store.GetRegions(assets.Key);
        return await Task.Run(() =>
        {
            var regions = saved is not null && saved.Fits(assets.Working.Vertices.Length) ? saved : RegionFinder.Find(assets.Working, type);
            var grid = new VertexGrid(assets.Working.Vertices);
            var display = assets.Display.Vertices.Select(SpaceGodot.ToFileSpace).ToArray();
            return new PaintPart { Assets = assets, Regions = regions, Grid = grid, DisplayToWorking = Painter.MapToWorking(grid, display) };
        });
    }

    private PartType TypeOf(BuildNode node) => _catalog().FindPart(node.FilePath)?.Type ?? PartType.Other;

    private IEnumerable<string?> TagsOfModel(string modelId) =>
        _catalog().Models.FirstOrDefault(m => m.Id == modelId)?.Tags.Values ?? Enumerable.Empty<string>();

    private static NodePaint PaintOf(BuildNode node) => node.Paint ??= new NodePaint();

    private void Changed(BuildNode node)
    {
        if (node.Paint?.IsEmpty == true)
        {
            node.Paint = null; // nothing set by hand: keep the saved build small
        }
        _build()?.Touch();
    }

    // ---------- layout helpers ----------

    private static Label Heading(string key)
    {
        var label = new Label { Text = Localization.T(key) };
        label.AddThemeColorOverride("font_color", AppTheme.Muted);
        return label;
    }

    private static Button SmallButton(string key, Action pressed)
    {
        var button = new Button { Text = Localization.T(key) };
        button.Pressed += pressed;
        return button;
    }

    private static HBoxContainer Row(string key, Control field)
    {
        var row = new HBoxContainer();
        row.AddChild(new Label { Text = Localization.T(key), CustomMinimumSize = new Vector2(110, 0) });
        field.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        row.AddChild(field);
        return row;
    }
}
