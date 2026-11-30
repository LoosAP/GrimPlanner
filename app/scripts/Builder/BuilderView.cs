using GrimPlanner.App.Painting;
using GrimPlanner.App.Services;
using GrimPlanner.App.Viewer;
using GrimPlanner.Core.Kitbash;
using GrimPlanner.Core.Library;
using GrimPlanner.Core.Mesh;
using GrimPlanner.Core.Search;
using GrimPlanner.Core.Settings;
using Godot;
using NVector3 = System.Numerics.Vector3;

namespace GrimPlanner.App.Builder;

/// <summary>
/// The builder workspace: saved builds and the part tree on the left, the 3D view in the middle,
/// and on the right the selected part (snap to a socket, turn, unsnap, remove), its sockets
/// (proposed or saved, editable) and a part picker to add or swap parts. In paint mode the right
/// side is the <see cref="PaintPanel"/> instead.
/// </summary>
public partial class BuilderView : HSplitContainer
{
    private KitbashStore _store = null!;
    private PartCache _cache = null!;
    private Func<Catalog> _catalog = null!;
    private Func<CatalogSearch> _search = null!;
    private Func<AppSettings> _settings = null!;

    private Build? _build;
    private BuildNode? _selected;
    /// <summary>Sockets per piece (<see cref="PieceOf"/>): a file, or one split part of it.</summary>
    private readonly Dictionary<string, (List<Socket> Sockets, bool Saved)> _sockets = new(StringComparer.OrdinalIgnoreCase);
    private bool _placingSocket;
    private int _socketIndex = -1;
    private Transform3D _dragStart;
    private bool _orbiting;
    private bool _fillingTree; // selecting a row while rebuilding the tree must not select again
    private readonly List<(BuildNode Node, Socket Socket)> _parentChoices = new();
    private readonly List<PartEntry> _pickerParts = new();

    private ItemList _builds = null!;
    private Tree _tree = null!;
    private SubViewportContainer _viewport = null!;
    private BuilderScene _scene = null!;
    private LineEdit _name = null!;
    private Label _status = null!;
    private Label _partTitle = null!;
    private OptionButton _parentSocket = null!;
    private OptionButton _ownSocket = null!;
    private HSlider _roll = null!;
    private ItemList _socketList = null!;
    private OptionButton _socketKind = null!;
    private LineEdit _pickerSearch = null!;
    private OptionButton _pickerScope = null!;
    private ItemList _picker = null!;
    private Button _savePreset = null!;
    private Button _split = null!;
    private FileDialog _exportDialog = null!;
    private FileDialog _unitSaveDialog = null!;
    private FileDialog _unitOpenDialog = null!;
    private Control _assembly = null!;
    private FileDialog? _renderDialog;
    private PaintPanel? _paint;
    private OptionButton? _mode;
    private bool _painting;

    /// <summary>The build being edited, so a rebuilt interface (language change) can carry it over.</summary>
    public Build? CurrentBuild => _build;

    private Build? _restore;

    /// <summary>Opens this build as soon as the view is ready (used after the interface is rebuilt).</summary>
    public void Restore(Build? build) => _restore = build;

    public void Setup(KitbashStore store, PartCache cache, Func<Catalog> catalog, Func<CatalogSearch> search, Func<AppSettings> settings)
    {
        _store = store;
        _cache = cache;
        _catalog = catalog;
        _search = search;
        _settings = settings;
    }

    public override void _Ready()
    {
        SizeFlagsVertical = SizeFlags.ExpandFill;
        SplitOffsets = new[] { 240 };

        AddChild(BuildLeft());
        var right = new HSplitContainer { SplitOffsets = new[] { -360 } };
        AddChild(right);
        right.AddChild(BuildViewport());
        var side = new VBoxContainer { CustomMinimumSize = new Vector2(340, 0) };
        right.AddChild(side);
        _assembly = BuildInspector();
        _assembly.SizeFlagsVertical = SizeFlags.ExpandFill;
        side.AddChild(_assembly);
        if (_settings().PaintingEnabled)
        {
            _paint = new PaintPanel { SizeFlagsVertical = SizeFlags.ExpandFill };
            _paint.Setup(_store, _cache, _scene, _catalog, () => _build, () => _selected, SetStatusText, _settings().InventoryEnabled);
            var paintBox = Wrap(_paint);
            paintBox.SizeFlagsVertical = SizeFlags.ExpandFill;
            paintBox.Visible = false;
            side.AddChild(paintBox);
        }
        RefreshBuildList();
        ShowSelection();
        if (_restore is { } restore)
        {
            _restore = null;
            CallDeferred(MethodName.OpenDeferred);
            _pendingOpen = restore;
        }
    }

    private Build? _pendingOpen;

    /// <summary>Parts put beside the build this session because nothing fitted: new parts don't snap onto them.</summary>
    private readonly HashSet<Guid> _setAside = new();

    /// <summary>Whether a model's loadout ("model id|loadout") lies in assembled pose; measured once per session.</summary>
    private readonly Dictionary<string, bool> _assembledLoadouts = new();

    private void OpenDeferred()
    {
        if (_pendingOpen is { } build)
        {
            _pendingOpen = null;
            Open(build);
        }
    }

    // ---------- layout ----------

    private Control BuildLeft()
    {
        var box = Column(240);
        box.AddChild(Heading("builder.builds"));
        _builds = new ItemList { CustomMinimumSize = new Vector2(0, 160), SelectMode = ItemList.SelectModeEnum.Single };
        _builds.ItemActivated += index => OpenSaved((int)index);
        box.AddChild(_builds);
        var row = new HBoxContainer();
        row.AddChild(SmallButton("builder.open", () => OpenSaved(Selected(_builds))));
        row.AddChild(SmallButton("builder.delete", DeleteSaved));
        row.AddChild(SmallButton("builder.new", NewBuild));
        box.AddChild(row);
        box.AddChild(new HSeparator());
        box.AddChild(Heading("builder.parts"));
        _tree = new Tree { HideRoot = true, SizeFlagsVertical = SizeFlags.ExpandFill };
        _tree.ItemSelected += () =>
        {
            if (!_fillingTree && _tree.GetSelected() is { } item && Guid.TryParse(item.GetMetadata(0).AsString(), out var id))
            {
                Select(_build?.Find(id));
            }
        };
        box.AddChild(_tree);
        return Wrap(box);
    }

    private Control BuildViewport()
    {
        var column = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        var bar = new HBoxContainer();
        _name = new LineEdit { PlaceholderText = Localization.T("builder.name"), SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _name.TextChanged += text =>
        {
            if (_build is not null)
            {
                _build.Name = text;
            }
        };
        if (_settings().PaintingEnabled)
        {
            _mode = new OptionButton();
            _mode.AddItem(Localization.T("builder.mode_assemble"));
            _mode.AddItem(Localization.T("builder.mode_paint"));
            _mode.ItemSelected += index => SetPainting(index == 1);
            bar.AddChild(_mode);
        }
        bar.AddChild(_name);
        bar.AddChild(SmallButton("builder.save", () => Save(preset: false)));
        _savePreset = SmallButton("builder.save_preset", () => Save(preset: true));
        bar.AddChild(_savePreset);
        bar.AddChild(SmallButton("builder.export_3mf", () => _exportDialog.PopupCentered(new Vector2I(800, 560))));
        bar.AddChild(SmallButton("builder.export_unit", () => _unitSaveDialog.PopupCentered(new Vector2I(800, 560))));
        bar.AddChild(SmallButton("builder.import_unit", () => _unitOpenDialog.PopupCentered(new Vector2I(800, 560))));
        if (_settings().RendersEnabled)
        {
            bar.AddChild(SmallButton("builder.render", () => _renderDialog!.PopupCentered(new Vector2I(800, 560))));
        }
        column.AddChild(bar);

        _viewport = new SubViewportContainer { Stretch = true, SizeFlagsVertical = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Stop };
        var subViewport = new SubViewport { OwnWorld3D = true, Msaa3D = Viewport.Msaa.Msaa4X, RenderTargetUpdateMode = SubViewport.UpdateMode.WhenVisible };
        _viewport.AddChild(subViewport);
        _scene = new BuilderScene();
        subViewport.AddChild(_scene);
        _viewport.GuiInput += OnViewportInput;
        column.AddChild(_viewport);

        _status = new Label { AutowrapMode = TextServer.AutowrapMode.WordSmart }; // a long hint wraps instead of widening the window
        _status.AddThemeColorOverride("font_color", AppTheme.Muted);
        column.AddChild(_status);

        _exportDialog = SaveDialog("*.3mf ; 3MF", file => ExportThreeMf(file));
        if (_settings().RendersEnabled)
        {
            _renderDialog = SaveDialog("*.png ; PNG", file => Render(file));
        }
        _unitSaveDialog = SaveDialog("*.grimunit ; GrimPlanner unit", file => ExportUnit(file));
        _unitOpenDialog = new FileDialog { FileMode = FileDialog.FileModeEnum.OpenFile, Access = FileDialog.AccessEnum.Filesystem, UseNativeDialog = true, Filters = new[] { "*.grimunit ; GrimPlanner unit" } };
        _unitOpenDialog.FileSelected += file => ImportUnit(file);
        AddChild(_unitOpenDialog);
        return column;
    }

    private Control BuildInspector()
    {
        var box = Column(340);
        _partTitle = new Label { AutowrapMode = TextServer.AutowrapMode.WordSmart };
        _partTitle.AddThemeFontSizeOverride("font_size", 17);
        box.AddChild(_partTitle);

        box.AddChild(Heading("builder.attach"));
        box.AddChild(Row("builder.parent_socket", _parentSocket = new OptionButton()));
        _parentSocket.ItemSelected += _ => FillOwnSockets();
        box.AddChild(Row("builder.own_socket", _ownSocket = new OptionButton()));
        var attachRow = new HBoxContainer();
        attachRow.AddChild(SmallButton("builder.snap", Snap));
        attachRow.AddChild(SmallButton("builder.detach", Detach));
        attachRow.AddChild(SmallButton("builder.remove", RemoveSelected));
        box.AddChild(attachRow);
        var placeRow = new HBoxContainer();
        placeRow.AddChild(SmallButton("builder.put_on_base", PutOnBase));
        placeRow.AddChild(_split = SmallButton("builder.split", SplitSelected));
        box.AddChild(placeRow);
        var slideRow = new HBoxContainer();
        slideRow.AddChild(new Label { Text = Localization.T("builder.slide"), TooltipText = Localization.T("builder.slide_tip") });
        foreach (var (label, axis) in new[] { ("−X", -NVector3.UnitX), ("+X", NVector3.UnitX), ("−Y", -NVector3.UnitY), ("+Y", NVector3.UnitY), ("−Z", -NVector3.UnitZ), ("+Z", NVector3.UnitZ) })
        {
            var button = new Button { Text = label, TooltipText = Localization.T("builder.slide_tip") };
            button.Pressed += () => SlideSelected(axis);
            slideRow.AddChild(button);
        }
        box.AddChild(slideRow);
        var turnRow = new HBoxContainer();
        turnRow.AddChild(new Label { Text = Localization.T("builder.turn90") });
        foreach (var (label, axis) in new[] { ("X", NVector3.UnitX), ("Y", NVector3.UnitY), ("Z", NVector3.UnitZ) })
        {
            var button = new Button { Text = label };
            button.Pressed += () => TurnSelected(axis);
            turnRow.AddChild(button);
        }
        box.AddChild(turnRow);
        _roll = new HSlider { MinValue = -180, MaxValue = 180, Step = 5, TooltipText = Localization.T("builder.roll") };
        _roll.ValueChanged += _ => Reroll();
        box.AddChild(Row("builder.roll", _roll));

        box.AddChild(new HSeparator());
        box.AddChild(Heading("builder.sockets"));
        _socketList = new ItemList { CustomMinimumSize = new Vector2(0, 110), SelectMode = ItemList.SelectModeEnum.Single };
        _socketList.ItemSelected += index =>
        {
            _socketIndex = (int)index;
            if (CurrentSockets() is { } list && _socketIndex < list.Count)
            {
                _socketKind.Select((int)list[_socketIndex].Kind);
            }
            ShowSockets();
        };
        box.AddChild(_socketList);
        _socketKind = new OptionButton();
        foreach (var kind in Enum.GetValues<SocketKind>())
        {
            _socketKind.AddItem(Localization.T("socket." + kind), (int)kind);
        }
        _socketKind.ItemSelected += index => SetSocketKind((SocketKind)_socketKind.GetItemId((int)index));
        box.AddChild(Row("builder.socket_kind", _socketKind));
        var socketRow = new HBoxContainer();
        socketRow.AddChild(SmallButton("builder.add_socket", () =>
        {
            _placingSocket = _selected is not null;
            SetStatus("builder.click_to_place");
        }));
        socketRow.AddChild(SmallButton("builder.delete_socket", DeleteSocket));
        socketRow.AddChild(SmallButton("builder.save_sockets", SaveSockets));
        socketRow.AddChild(SmallButton("builder.propose", ProposeAgain));
        box.AddChild(socketRow);

        box.AddChild(new HSeparator());
        box.AddChild(Heading("builder.picker"));
        var pickerBar = new HBoxContainer();
        _pickerSearch = new LineEdit { PlaceholderText = Localization.T("toolbar.search"), SizeFlagsHorizontal = SizeFlags.ExpandFill, ClearButtonEnabled = true };
        _pickerSearch.TextChanged += _ => FillPicker();
        pickerBar.AddChild(_pickerSearch);
        _pickerScope = new OptionButton();
        _pickerScope.AddItem(Localization.T("builder.scope_model"));
        _pickerScope.AddItem(Localization.T("builder.scope_library"));
        _pickerScope.ItemSelected += _ => FillPicker();
        pickerBar.AddChild(_pickerScope);
        box.AddChild(pickerBar);
        _picker = new ItemList { SizeFlagsVertical = SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(0, 140), SelectMode = ItemList.SelectModeEnum.Single };
        _picker.ItemActivated += index => AddPart((int)index);
        box.AddChild(_picker);
        var pickRow = new HBoxContainer();
        pickRow.AddChild(SmallButton("builder.add", () => AddPart(Selected(_picker))));
        pickRow.AddChild(SmallButton("builder.swap", () => SwapPart(Selected(_picker))));
        box.AddChild(pickRow);
        return Wrap(box);
    }

    // ---------- opening and saving ----------

    /// <summary>
    /// Opens a library model: its preset if there is one, else a new build. A model with several
    /// loadouts asks which one to start from, unless <paramref name="loadout"/> names it.
    /// </summary>
    public async void StartFromModel(ModelEntry model, string? loadout = null)
    {
        SetStatus("builder.starting");
        try
        {
            if (_store.GetPreset(model.Id) is { } preset)
            {
                Open(preset);
                SetStatus("builder.opened_preset");
                return;
            }
            var loadouts = BuildStarter.Loadouts(model);
            if (loadout is null && loadouts.Count > 1)
            {
                AskLoadout(model, loadouts);
                return;
            }
            var result = await Task.Run(() => BuildStarter.Start(model, _cache.BoundsOf, _cache.KeyOf, default, loadout));
            if (!IsInstanceValid(this))
            {
                return;
            }
            Open(result.Build);
            var loadoutName = string.IsNullOrEmpty(result.Loadout) ? model.Name : result.Loadout;
            _status.Text = result.Layout != KitLayout.AssembledPose
                ? Localization.T("builder.print_layout")
                : result.LeftOut.Count > 0
                    ? Localization.T("builder.auto_assembled_partly", result.Build.Nodes.Count, loadoutName, string.Join(", ", result.LeftOut))
                    : Localization.T("builder.auto_assembled", result.Build.Nodes.Count, loadoutName);
        }
        catch (Exception error)
        {
            _status.Text = Localization.T("status.warning", error.Message);
        }
    }

    /// <summary>The loadout chooser: one line per loadout, double-click or OK starts it.</summary>
    private void AskLoadout(ModelEntry model, IReadOnlyList<string> loadouts)
    {
        var list = new ItemList { CustomMinimumSize = new Vector2(360, 200), SelectMode = ItemList.SelectModeEnum.Single };
        foreach (var name in loadouts)
        {
            list.AddItem(name.Length == 0 ? model.Name : name);
        }
        list.Select(0);
        var dialog = new ConfirmationDialog { Title = Localization.T("builder.choose_loadout", model.Name) };
        dialog.AddChild(list);
        void Start()
        {
            var index = Selected(list);
            dialog.QueueFree();
            if (index >= 0)
            {
                StartFromModel(model, loadouts[index]);
            }
        }
        dialog.Confirmed += Start;
        dialog.Canceled += () => { dialog.QueueFree(); SetStatusText(string.Empty); };
        list.ItemActivated += _ => { dialog.Hide(); Start(); };
        AddChild(dialog);
        dialog.PopupCentered();
    }

    /// <summary>
    /// Moves the selected part (with everything attached to it) along a build axis to where it sits
    /// best against the other parts: see <see cref="KitFitter"/>.
    /// </summary>
    private async void SlideSelected(NVector3 axis)
    {
        if (_build is not { } build || _selected is not { } node)
        {
            SetStatus("builder.select_first");
            return;
        }
        try
        {
            var moving = Subtree(node);
            var points = new List<NVector3>();
            var targets = new List<(MeshData, System.Numerics.Matrix4x4)>();
            foreach (var n in build.Nodes.ToList())
            {
                var assets = await _cache.Get(n.FilePath, n.Body);
                if (!IsInstanceValid(this) || _build != build)
                {
                    return;
                }
                var world = build.WorldTransform(n);
                if (moving.Contains(n))
                {
                    points.AddRange(KitFitter.Sample(assets.Working, world, 3000 / moving.Count + 200));
                }
                else
                {
                    targets.Add((assets.Working, world));
                }
            }
            if (targets.Count == 0)
            {
                SetStatus("builder.slide_nothing");
                return;
            }
            var result = await Task.Run(() => KitFitter.Slide(points, targets, axis));
            if (!IsInstanceValid(this) || _build != build || _selected != node)
            {
                return;
            }
            if (result is null)
            {
                SetStatus("builder.slide_nothing");
                return;
            }
            build.SetWorldTransform(node, build.WorldTransform(node) * System.Numerics.Matrix4x4.CreateTranslation(axis * result.Distance));
            _setAside.Remove(node.Id); // slid against the figure now
            Refresh();
            _scene.PlaceGizmo(_build);
            SetStatusText(Localization.T("builder.slid", result.Distance.ToString("0.0", System.Globalization.CultureInfo.CurrentCulture), result.Touched));
        }
        catch (Exception error)
        {
            SetStatusText(Localization.T("status.warning", error.Message));
        }
    }

    /// <summary>Turns the selected part a quarter turn about a build axis through its own centre.</summary>
    private async void TurnSelected(NVector3 axis)
    {
        if (_build is null || _selected is not { } node)
        {
            SetStatus("builder.select_first");
            return;
        }
        try
        {
            var assets = await _cache.Get(node.FilePath, node.Body);
            if (!IsInstanceValid(this) || _build is null || _selected != node)
            {
                return;
            }
            var world = _build.WorldTransform(node);
            var box = BasePlacement.WorldBounds(assets.Bounds(node.Name), world);
            var centre = (box.Min + box.Max) / 2;
            var turn = System.Numerics.Matrix4x4.CreateTranslation(-centre)
                * System.Numerics.Matrix4x4.CreateFromAxisAngle(axis, MathF.PI / 2)
                * System.Numerics.Matrix4x4.CreateTranslation(centre);
            _build.SetWorldTransform(node, world * turn);
            Refresh();
            _scene.PlaceGizmo(_build);
        }
        catch (Exception error)
        {
            SetStatusText(Localization.T("status.warning", error.Message));
        }
    }

    /// <summary>
    /// Replaces the selected whole file by its separate parts (a plate of helmets becomes one part
    /// per helmet), each where it lay in the file; see <see cref="Build.Split"/>. The whole file
    /// stays in the picker.
    /// </summary>
    private async void SplitSelected()
    {
        if (_build is not { } build || _selected is not { Body: null } node)
        {
            SetStatus("builder.select_first");
            return;
        }
        try
        {
            var count = await _cache.BodiesOf(node.FilePath);
            if (!IsInstanceValid(this) || _build != build || _selected != node || !build.Nodes.Contains(node))
            {
                return;
            }
            if (count < 2)
            {
                SetStatusText(Localization.T("builder.split_single", node.Name));
                return;
            }
            var paint = node.Paint;
            var pieces = build.Split(node, count);
            foreach (var piece in pieces)
            {
                // fills, strokes and decals were placed on the whole file's mesh; only auto carries over
                piece.Paint = paint is null || paint.Auto ? null : new GrimPlanner.Core.Painting.NodePaint { Auto = false };
                if (_setAside.Contains(node.Id))
                {
                    _setAside.Add(piece.Id);
                }
            }
            _setAside.Remove(node.Id);
            Select(pieces[0]);
            Refresh();
            SetStatusText(Localization.T("builder.split_done", node.Name, count));
        }
        catch (Exception error)
        {
            SetStatusText(Localization.T("status.warning", error.Message));
        }
    }

    /// <summary>The Split button works on a whole file with more than one part; the parts are counted off the main thread.</summary>
    private async Task ShowSplit(BuildNode? node)
    {
        _split.Disabled = true;
        if (node is not { Body: null } || !System.IO.File.Exists(node.FilePath))
        {
            return;
        }
        try
        {
            var count = await _cache.BodiesOf(node.FilePath);
            if (IsInstanceValid(this) && _selected == node && node.Body is null)
            {
                _split.Disabled = count < 2;
            }
        }
        catch (Exception)
        {
            // an unreadable file can't be split; the button stays off (loading it reports the error)
        }
    }

    /// <summary>Developer aid (--split "part"): selects a part by name and splits it.</summary>
    public void SplitDemo(string partName)
    {
        if (_build?.Nodes.FirstOrDefault(n => n.Name == partName) is not { } node)
        {
            SetStatusText($"no part '{partName}'");
            return;
        }
        Select(node);
        SplitSelected();
    }

    /// <summary>A node and everything attached below it.</summary>
    private HashSet<BuildNode> Subtree(BuildNode node)
    {
        var result = new HashSet<BuildNode> { node };
        var queue = new Queue<BuildNode>();
        queue.Enqueue(node);
        while (queue.Count > 0)
        {
            foreach (var child in _build!.Children(queue.Dequeue()))
            {
                if (result.Add(child))
                {
                    queue.Enqueue(child);
                }
            }
        }
        return result;
    }

    /// <summary>
    /// Moves the build's base part under the figure: its top at the figure's lowest point, centred
    /// under what touches the ground (the parts of the figure within a few millimetres of its
    /// lowest point), so a spear or a banner doesn't pull the base off the feet.
    /// </summary>
    private async void PutOnBase()
    {
        if (_build is not { } build)
        {
            return;
        }
        var baseNode = build.Nodes.LastOrDefault(n => FindPart(n.FilePath)?.Type == PartType.Base);
        if (baseNode is null)
        {
            SetStatus("builder.no_base");
            return;
        }
        try
        {
            var figure = new List<NVector3>();
            PartBounds? baseBox = null;
            foreach (var node in build.Nodes.ToList())
            {
                var assets = await _cache.Get(node.FilePath, node.Body);
                if (!IsInstanceValid(this) || _build != build)
                {
                    return;
                }
                var world = build.WorldTransform(node);
                if (node == baseNode)
                {
                    baseBox = BasePlacement.WorldBounds(assets.Bounds(node.Name), world);
                }
                else
                {
                    figure.AddRange(assets.Working.Vertices.Select(v => NVector3.Transform(v, world)));
                }
            }
            if (baseBox is null || figure.Count == 0)
            {
                SetStatus("builder.no_base");
                return;
            }
            var shift = BasePlacement.ShiftFor(BasePlacement.Footprint(figure), baseBox);
            // parts hanging from the base keep their place in the build
            var children = build.Children(baseNode).ToDictionary(c => c, build.WorldTransform);
            build.SetWorldTransform(baseNode, build.WorldTransform(baseNode) * System.Numerics.Matrix4x4.CreateTranslation(shift));
            foreach (var (child, world) in children)
            {
                build.SetWorldTransform(child, world);
            }
            Refresh();
            SetStatus("builder.on_base");
        }
        catch (Exception error)
        {
            SetStatusText(Localization.T("status.warning", error.Message));
        }
    }

    private void Open(Build build)
    {
        _build = build;
        _setAside.Clear();
        _name.Text = build.Name;
        _savePreset.Disabled = build.ModelId is null;
        _scene.Clear();
        _scene.Sync(build, _cache, frame: true);
        Select(build.Root);
        _pickerScope.Select(build.ModelId is null ? 1 : 0);
        FillPicker();
        _ = RelocateThenLoadSockets(build);
        if (_painting)
        {
            _paint?.RepaintAll();
        }
    }

    /// <summary>Switches the right side and the 3D view between assembling and painting.</summary>
    private void SetPainting(bool on)
    {
        _painting = on && _paint is not null;
        _mode?.Select(_painting ? 1 : 0);
        _assembly.Visible = !_painting;
        if (_paint?.GetParent() is Control paintBox)
        {
            paintBox.Visible = _painting;
        }
        _scene.PaintMode = _painting;
        if (_painting)
        {
            _paint!.OnSelectionChanged();
        }
        if (_build is not null)
        {
            ShowSockets();
            _scene.PlaceGizmo(_build);
        }
    }

    /// <summary>Developer aid (--slide "part" axis): selects a part by name and slides it along "-X", "+Z", ...</summary>
    public void SlideDemo(string partName, string axis)
    {
        if (_build?.Nodes.FirstOrDefault(n => n.Name == partName) is not { } node)
        {
            SetStatusText($"no part '{partName}'");
            return;
        }
        Select(node);
        var sign = axis.StartsWith('-') ? -1f : 1f;
        var direction = axis.TrimStart('+', '-').ToUpperInvariant() switch
        {
            "X" => NVector3.UnitX,
            "Y" => NVector3.UnitY,
            _ => NVector3.UnitZ,
        };
        SlideSelected(direction * sign);
    }

    /// <summary>Developer aid (--open-build): opens a saved build right away.</summary>
    public void OpenNow(Build build) => Open(build);

    /// <summary>Developer aid (--paint): opens paint mode.</summary>
    public void StartPainting() => SetPainting(true);

    /// <summary>Developer aid (--paint-demo): uses the paint tools in the middle of the 3D view.</summary>
    public void PaintDemo() => _paint?.Demo(_viewport.Size / 2);

    /// <summary>Finds moved part files first, so their sockets load from the right place.</summary>
    private async Task RelocateThenLoadSockets(Build build)
    {
        try
        {
            await RelocateMissing(build);
            if (IsInstanceValid(this) && _build == build)
            {
                await LoadAllSockets();
            }
        }
        catch (Exception error)
        {
            SetStatusText(Localization.T("status.warning", error.Message));
        }
    }

    /// <summary>Parts of a saved build whose files moved are found again by content.</summary>
    private async Task RelocateMissing(Build build)
    {
        var missing = build.Nodes.Where(n => !System.IO.File.Exists(n.FilePath)).ToList();
        if (missing.Count == 0)
        {
            return;
        }
        var roots = _settings().LibraryRoots.ToList(); // read on the main thread, used on a worker
        foreach (var node in missing)
        {
            if (await Task.Run(() => Locate(node, roots)) is { } found)
            {
                node.FilePath = found;
            }
        }
        if (IsInstanceValid(this) && _build == build)
        {
            Refresh();
            if (_painting)
            {
                _paint?.RepaintAll(); // paint mode read the parts from their old places
            }
        }
    }

    private void NewBuild() => Open(new Build { Name = Localization.T("builder.untitled") });

    private void Save(bool preset)
    {
        if (_build is null)
        {
            return;
        }
        _build.IsPreset = preset && _build.ModelId is not null;
        _store.SaveBuild(_build);
        RefreshBuildList();
        SetStatus(preset ? "builder.saved_preset" : "builder.saved");
    }

    private void OpenSaved(int index)
    {
        var builds = _store.ListBuilds();
        if (index >= 0 && index < builds.Count && _store.GetBuild(builds[index].Id) is { } build)
        {
            Open(build);
        }
    }

    private void DeleteSaved()
    {
        var builds = _store.ListBuilds();
        var index = Selected(_builds);
        if (index < 0 || index >= builds.Count)
        {
            return;
        }
        var confirm = new ConfirmationDialog { DialogText = Localization.T("builder.confirm_delete", builds[index].Name) };
        confirm.Confirmed += () =>
        {
            _store.DeleteBuild(builds[index].Id);
            RefreshBuildList();
            confirm.QueueFree();
        };
        confirm.Canceled += () => confirm.QueueFree();
        AddChild(confirm);
        confirm.PopupCentered();
    }

    private void RefreshBuildList()
    {
        if (_store is null)
        {
            return;
        }
        _builds.Clear();
        foreach (var summary in _store.ListBuilds())
        {
            var label = summary.IsPreset ? $"{summary.Name}  ·  {Localization.T("builder.preset")}" : summary.Name;
            _builds.AddItem(label);
        }
    }

    // ---------- selection and part tree ----------

    private void Select(BuildNode? node)
    {
        _selected = node;
        _socketIndex = -1;
        _placingSocket = false;
        if (_build is not null)
        {
            _scene.Select(_build, node?.Id);
        }
        ShowSelection();
        _ = EnsureSockets(node);
        if (_painting)
        {
            _paint?.OnSelectionChanged();
        }
    }

    private void ShowSelection()
    {
        FillTree();
        _partTitle.Text = _selected?.Name ?? Localization.T(_build is null ? "builder.empty" : "details.none");
        FillParentChoices();
        FillOwnSockets();
        FillSocketList();
        _roll.SetValueNoSignal(_selected?.Attachment is { } a ? Mathf.RadToDeg(a.RollRadians) : 0);
        _roll.Editable = _selected?.Attachment is { Loose: false };
        ShowSockets();
        _ = ShowSplit(_selected);
    }

    private void FillTree()
    {
        _fillingTree = true;
        try
        {
            FillTreeRows();
        }
        finally
        {
            _fillingTree = false;
        }
    }

    private void FillTreeRows()
    {
        _tree.Clear();
        if (_build is null)
        {
            return;
        }
        var root = _tree.CreateItem();
        void AddNode(BuildNode node, TreeItem parent)
        {
            var item = _tree.CreateItem(parent);
            var socket = node.Attachment is { } a ? $"  ·  {Localization.T("socket." + a.ParentKind)}" : string.Empty;
            item.SetText(0, node.Name + socket);
            item.SetMetadata(0, node.Id.ToString());
            if (node == _selected)
            {
                item.Select(0);
            }
            foreach (var child in _build.Children(node))
            {
                AddNode(child, item);
            }
        }
        foreach (var top in _build.Nodes.Where(n => n.ParentId is null))
        {
            AddNode(top, root);
        }
    }

    // ---------- sockets ----------

    private async Task LoadAllSockets()
    {
        if (_build is null)
        {
            return;
        }
        foreach (var node in _build.Nodes.Where(n => System.IO.File.Exists(n.FilePath)).ToList())
        {
            await EnsureSockets(node, refresh: false);
        }
        if (IsInstanceValid(this))
        {
            ShowSelection();
        }
    }

    private async Task EnsureSockets(BuildNode? node, bool refresh = true)
    {
        if (node is null || _sockets.ContainsKey(PieceOf(node)))
        {
            return;
        }
        try
        {
            var part = FindPart(node.FilePath);
            var (sockets, saved) = await _cache.SocketsFor(node.FilePath, _store, part?.Type ?? PartType.Other, node.Name, node.Body);
            _sockets[PieceOf(node)] = (sockets.ToList(), saved);
            if (refresh && IsInstanceValid(this))
            {
                ShowSelection();
            }
        }
        catch (Exception error)
        {
            SetStatusText(Localization.T("status.warning", error.Message));
        }
    }

    private List<Socket>? CurrentSockets() =>
        _selected is not null && _sockets.TryGetValue(PieceOf(_selected), out var entry) ? entry.Sockets : null;

    private void FillSocketList()
    {
        _socketList.Clear();
        var list = CurrentSockets();
        if (list is null)
        {
            return;
        }
        var saved = _sockets[PieceOf(_selected!)].Saved;
        for (var i = 0; i < list.Count; i++)
        {
            var label = list[i].Label switch
            {
                null => string.Empty,
                "estimated" => $" ({Localization.T("builder.estimated")})",
                var other => $" ({other})",
            };
            _socketList.AddItem(Localization.T("socket." + list[i].Kind) + label);
        }
        if (_socketIndex >= 0 && _socketIndex < list.Count)
        {
            _socketList.Select(_socketIndex);
        }
        _socketList.TooltipText = Localization.T(saved ? "builder.sockets_saved" : "builder.sockets_proposed");
    }

    private void ShowSockets()
    {
        if (_build is not null)
        {
            // socket discs would hide the paint
            _scene.ShowSockets(_build, _painting ? null : _selected, CurrentSockets() ?? new List<Socket>(), _socketIndex);
        }
    }

    private void SetSocketKind(SocketKind kind)
    {
        if (CurrentSockets() is { } list && _socketIndex >= 0 && _socketIndex < list.Count)
        {
            list[_socketIndex] = list[_socketIndex] with { Kind = kind };
            MarkUnsaved();
            ShowSelection();
        }
    }

    private void DeleteSocket()
    {
        if (CurrentSockets() is { } list && _socketIndex >= 0 && _socketIndex < list.Count)
        {
            list.RemoveAt(_socketIndex);
            _socketIndex = -1;
            MarkUnsaved();
            ShowSelection();
        }
    }

    private async void SaveSockets()
    {
        if (_selected is null || CurrentSockets() is not { } list)
        {
            return;
        }
        var node = _selected;
        var key = (await _cache.Get(node.FilePath, node.Body)).Key;
        if (!IsInstanceValid(this))
        {
            return;
        }
        _store.SaveSockets(key, node.FilePath, list);
        _sockets[PieceOf(node)] = (list, true);
        SetStatus("builder.sockets_saved");
        ShowSelection();
    }

    private async void ProposeAgain()
    {
        if (_selected is null)
        {
            return;
        }
        var node = _selected;
        var assets = await _cache.Get(node.FilePath, node.Body);
        var part = FindPart(node.FilePath);
        var proposals = await Task.Run(() => SocketFinder.Propose(assets.Working, part?.Type ?? PartType.Other, node.Name));
        if (!IsInstanceValid(this))
        {
            return;
        }
        _sockets[PieceOf(node)] = (proposals.Select(p => p.Socket).ToList(), false);
        _socketIndex = -1;
        ShowSelection();
    }

    private void MarkUnsaved()
    {
        if (_selected is not null && _sockets.TryGetValue(PieceOf(_selected), out var entry))
        {
            _sockets[PieceOf(_selected)] = (entry.Sockets, false);
        }
    }

    private void PlaceSocket(MeshHit hit)
    {
        if (CurrentSockets() is not { } list)
        {
            return;
        }
        var up = MathF.Abs(hit.Normal.Z) > 0.9f ? -NVector3.UnitY : NVector3.UnitZ;
        list.Add(new Socket(SocketKind.Custom, hit.Point, hit.Normal, up).Normalized());
        _socketIndex = list.Count - 1;
        _placingSocket = false;
        MarkUnsaved();
        SetStatus("builder.socket_placed");
        ShowSelection();
    }

    // ---------- snapping ----------

    private void FillParentChoices()
    {
        _parentSocket.Clear();
        _parentChoices.Clear();
        if (_build is null || _selected is null)
        {
            return;
        }
        var descendants = Descendants(_selected).ToHashSet();
        foreach (var node in _build.Nodes.Where(n => n != _selected && !descendants.Contains(n)))
        {
            if (!_sockets.TryGetValue(PieceOf(node), out var entry))
            {
                continue;
            }
            foreach (var socket in entry.Sockets)
            {
                _parentChoices.Add((node, socket));
                _parentSocket.AddItem($"{node.Name}  ·  {Localization.T("socket." + socket.Kind)}");
            }
        }
        // pre-select the socket the part is snapped to, or the first one of a kind it has itself
        var own = CurrentSockets() ?? new List<Socket>();
        var current = _selected.Attachment is { } a
            ? _parentChoices.FindIndex(c => c.Node.Id == _selected.ParentId && c.Socket.Kind == a.ParentKind && c.Socket.Label == a.ParentLabel)
            : _parentChoices.FindIndex(c => c.Socket.Kind != SocketKind.Custom && own.Any(s => s.Kind == c.Socket.Kind));
        if (current >= 0)
        {
            _parentSocket.Select(current);
        }
    }

    private void FillOwnSockets()
    {
        _ownSocket.Clear();
        var own = CurrentSockets();
        if (own is null)
        {
            return;
        }
        foreach (var socket in own)
        {
            _ownSocket.AddItem(Localization.T("socket." + socket.Kind));
        }
        var parentKind = _parentSocket.Selected >= 0 && _parentSocket.Selected < _parentChoices.Count ? _parentChoices[_parentSocket.Selected].Socket.Kind : SocketKind.Custom;
        var match = own.FindIndex(s => s.Kind == parentKind);
        if (match >= 0)
        {
            _ownSocket.Select(match);
        }
    }

    private void Snap()
    {
        if (_build is null || _selected is null || CurrentSockets() is not { } own
            || _parentSocket.Selected < 0 || _parentSocket.Selected >= _parentChoices.Count
            || _ownSocket.Selected < 0 || _ownSocket.Selected >= own.Count)
        {
            SetStatus("builder.choose_sockets");
            return;
        }
        var (parent, parentSocket) = _parentChoices[_parentSocket.Selected];
        try
        {
            _build.Attach(_selected, parent, parentSocket, own[_ownSocket.Selected], Mathf.DegToRad((float)_roll.Value));
            _setAside.Remove(_selected.Id); // joined to the figure now
            Refresh();
        }
        catch (InvalidOperationException error)
        {
            SetStatusText(error.Message);
        }
    }

    private void Reroll()
    {
        if (_build is null || _selected?.Attachment is not { Loose: false } a || _selected.ParentId is not { } parentId || _build.Find(parentId) is not { } parent)
        {
            return;
        }
        var parentSocket = _sockets.TryGetValue(PieceOf(parent), out var pe) ? pe.Sockets.FirstOrDefault(s => s.Kind == a.ParentKind && s.Label == a.ParentLabel) : null;
        var ownSocket = CurrentSockets()?.FirstOrDefault(s => s.Kind == a.ChildKind && s.Label == a.ChildLabel);
        if (parentSocket is null || ownSocket is null)
        {
            return;
        }
        _build.Attach(_selected, parent, parentSocket, ownSocket, Mathf.DegToRad((float)_roll.Value));
        _scene.Sync(_build, _cache, frame: false);
        ShowSockets();
    }

    private void Detach()
    {
        if (_build is not null && _selected is not null && _selected.ParentId is not null)
        {
            _build.Detach(_selected);
            Refresh();
        }
    }

    private void RemoveSelected()
    {
        if (_build is not null && _selected is not null)
        {
            _build.Remove(_selected);
            Select(_build.Root);
            Refresh();
        }
    }

    private IEnumerable<BuildNode> Descendants(BuildNode node)
    {
        if (_build is null)
        {
            yield break;
        }
        foreach (var child in _build.Children(node))
        {
            yield return child;
            foreach (var deeper in Descendants(child))
            {
                yield return deeper;
            }
        }
    }

    // ---------- adding and swapping parts ----------

    private void FillPicker()
    {
        _picker.Clear();
        _pickerParts.Clear();
        if (_catalog is null)
        {
            return;
        }
        var text = _pickerSearch.Text;
        IEnumerable<PartEntry> parts;
        if (_pickerScope.Selected == 0 && _build?.ModelId is { } modelId && _catalog().Models.FirstOrDefault(m => m.Id == modelId) is { } model)
        {
            var words = GrimPlanner.Core.Text.TextTokens.Split(text);
            parts = model.Parts.Where(p => words.All(w => GrimPlanner.Core.Text.TextTokens.Split(p.Name + " " + p.SubFolder).Any(t => t.StartsWith(w, StringComparison.Ordinal))));
        }
        else
        {
            parts = string.IsNullOrWhiteSpace(text) ? Array.Empty<PartEntry>() : _search().FindParts(new CatalogQuery { Text = text }).Take(300);
        }
        foreach (var part in parts.Where(p => VariantGrouper.IsPreviewable(p.PreferredFile.Path)))
        {
            _pickerParts.Add(part);
            var index = _picker.AddItem($"{Localization.T("part." + part.Type)}  ·  {part.Name}");
            _picker.SetItemTooltip(index, $"{part.Model.Name} / {part.SubFolder}");
        }
    }

    /// <summary>Developer aid (--add-part): adds the part with this name from the picker, this model's parts first, else the library's.</summary>
    public void AddPartByName(string name)
    {
        for (var scope = 0; scope < _pickerScope.ItemCount; scope++)
        {
            _pickerScope.Select(scope);
            _pickerSearch.Text = scope == 0 ? string.Empty : name; // the library list shows only search results
            FillPicker();
            var index = _pickerParts.FindIndex(p => p.Name == name);
            if (index >= 0)
            {
                AddPart(index);
                return;
            }
        }
    }

    private async void AddPart(int index)
    {
        if (index < 0 || index >= _pickerParts.Count)
        {
            return;
        }
        _build ??= new Build { Name = Localization.T("builder.untitled") };
        var part = _pickerParts[index];
        var path = part.PreferredFile.Path;
        SetStatus("builder.loading_part");
        try
        {
            var assets = await _cache.Get(path);
            if (!IsInstanceValid(this) || _build is null)
            {
                return;
            }
            _scene.Retry(path);
            var build = _build;
            var node = build.Add(assets.Key, path, part.Name, build.Root);
            await EnsureSockets(node, refresh: false);
            if (!IsInstanceValid(this) || _build != build)
            {
                return;
            }
            var status = Localization.T("builder.added", part.Name);
            var inPlace = await InPlaceAlready(build, node, part, assets);
            if (!IsInstanceValid(this) || _build != build)
            {
                return;
            }
            if (inPlace)
            {
                status = Localization.T("builder.kept_in_place", part.Name); // an assembled kit's part, exported where it belongs
            }
            else if (AutoSnap.Choose(build, node, part.Type, n => CurrentSocketsOf(n), n => _setAside.Contains(n.Id)) is { } choice)
            {
                await SnapChosen(build, node, choice);
            }
            else if (part.Type == PartType.Pauldron && await PlacePauldron(build, node, part, assets) is { } placed)
            {
                status = Localization.T(placed, part.Name);
            }
            else if (build.Root is { } root && root != node)
            {
                _setAside.Add(node.Id);
                // nothing to snap to: put it beside the build so it doesn't hide inside
                var size = assets.Max - assets.Min;
                build.SetWorldTransform(node, System.Numerics.Matrix4x4.CreateTranslation(-assets.Min + new NVector3(BuildWidth() + 10f, 0, 0) - new NVector3(0, size.Y / 2, 0)));
            }
            if (!IsInstanceValid(this) || _build != build)
            {
                return;
            }
            Select(node);
            Refresh();
            SetStatusText(status);
        }
        catch (Exception error)
        {
            SetStatusText(Localization.T("status.warning", error.Message));
        }
    }

    /// <summary>
    /// True when the new part comes from the same model as parts of the build and already touches
    /// one of them where it lies (assembled kits are exported in place): it stays put.
    /// </summary>
    private async Task<bool> InPlaceAlready(Build build, BuildNode node, PartEntry part, PartAssets assets)
    {
        var assembled = await LoadoutAssembled(part);
        var added = BasePlacement.WorldBounds(assets.Bounds(node.Name), build.WorldTransform(node));
        var same = new List<PartBounds>();
        foreach (var other in build.Nodes.Where(n => n != node && FindPart(n.FilePath)?.Model == part.Model).ToList())
        {
            var otherAssets = await _cache.Get(other.FilePath, other.Body);
            same.Add(BasePlacement.WorldBounds(otherAssets.Bounds(other.Name), build.WorldTransform(other)));
            // the kit already in the build may be the assembled one (CaptainFinal's body), even when
            // the new part's own folder, full of alternatives, is not
            if (!assembled && FindPart(other.FilePath) is { } otherPart)
            {
                assembled = await LoadoutAssembled(otherPart);
            }
        }
        return assembled && AutoSnap.AlreadyInPlace(added, same);
    }

    /// <summary>A file's bounds, or null when it can't be read (a broken file in a kit doesn't stop adding its other parts).</summary>
    private PartBounds? ReadableBounds(string path)
    {
        try
        {
            return _cache.BoundsOf(path);
        }
        catch (Exception e) when (e is System.IO.IOException or FormatException or UnauthorizedAccessException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>
    /// Puts a new pauldron on a shoulder that has none: the arm on the side its name asks for, else the
    /// first free one; turned so its open side faces the body (<see cref="PauldronFit"/>), started above
    /// and outside the arm's shoulder, slid in until it sits, and hung on the arm. Returns the status key that
    /// says how it went, or null when there is no free arm (or the build changed meanwhile).
    /// </summary>
    private async Task<string?> PlacePauldron(Build build, BuildNode node, PartEntry part, PartAssets assets)
    {
        var wanted = SocketFinder.SideFromName(part.Name);
        var arms = build.Nodes
            .Where(n => n != node && n.Attachment is { ParentKind: SocketKind.ShoulderLeft or SocketKind.ShoulderRight } && n.ParentId is not null
                && !build.Children(n).Any(c => FindPart(c.FilePath)?.Type == PartType.Pauldron))
            .OrderByDescending(n => n.Attachment!.ParentKind == wanted)
            .ToList();
        if (arms.FirstOrDefault() is not { } arm || build.Find(arm.ParentId!.Value) is not { } body)
        {
            return null;
        }
        var armAssets = await _cache.Get(arm.FilePath, arm.Body);
        var bodyAssets = await _cache.Get(body.FilePath, body.Body);
        if (!IsInstanceValid(this) || _build != build)
        {
            return null;
        }
        var armBox = BasePlacement.WorldBounds(armAssets.Bounds(arm.Name), build.WorldTransform(arm));
        var bodyBox = BasePlacement.WorldBounds(bodyAssets.Bounds(body.Name), build.WorldTransform(body));
        var towardsBody = (bodyBox.Min.X + bodyBox.Max.X) / 2 < (armBox.Min.X + armBox.Max.X) / 2 ? -NVector3.UnitX : NVector3.UnitX;
        var open = await Task.Run(() => PauldronFit.OpenSide(assets.Working));
        if (!IsInstanceValid(this) || _build != build)
        {
            return null;
        }
        var joint = CurrentSocketsOf(body)?.FirstOrDefault(s => s.Kind == arm.Attachment!.ParentKind && s.Label == arm.Attachment.ParentLabel);
        NVector3? jointAt = joint is null ? null : Mating.Transform(joint, build.WorldTransform(body)).Position;
        var shoulder = jointAt is { } at ? PauldronFit.ShoulderBox(armAssets.Working, build.WorldTransform(arm), at) : null;
        build.SetWorldTransform(node, PauldronFit.StartPose(build.WorldTransform(node), assets.Bounds(node.Name), open, shoulder ?? armBox, towardsBody));
        // never past the joint: a pad over a raised arm would otherwise glide along the torso's top into the chest
        float? limit = jointAt is { } j
            ? MathF.Min(25f, PauldronFit.SlideLimit(BasePlacement.WorldBounds(assets.Bounds(node.Name), build.WorldTransform(node)), j, towardsBody))
            : null;
        var points = KitFitter.Sample(assets.Working, build.WorldTransform(node));
        var targets = new List<(MeshData, System.Numerics.Matrix4x4)>();
        // the arm it covers (and the hand and weapon on it) is not in the way: a pad sits against the torso,
        // and a raised arm's elbow would stop it beside the shoulder
        var covered = Subtree(arm);
        foreach (var n in build.Nodes.Where(n => n != node && !covered.Contains(n)).ToList())
        {
            var a = await _cache.Get(n.FilePath, n.Body);
            targets.Add((a.Working, build.WorldTransform(n)));
        }
        var seat = await Task.Run(() => KitFitter.Slide(points, targets, towardsBody, limit ?? 25f));
        // the user may have removed the arm or the pad while it was worked out
        if (!IsInstanceValid(this) || _build != build || !build.Nodes.Contains(arm) || !build.Nodes.Contains(node))
        {
            return null;
        }
        // touching nothing before the joint, it still goes to the joint: that is where pads sit
        if ((seat?.Distance ?? limit) is { } travel)
        {
            build.SetWorldTransform(node, build.WorldTransform(node) * System.Numerics.Matrix4x4.CreateTranslation(towardsBody * travel));
        }
        build.MoveUnder(node, arm);
        return seat is null && limit is null ? "builder.pauldron_not_seated" : open is null ? "builder.pauldron_unturned" : "builder.pauldron_placed";
    }

    /// <summary>Whether the loadout a part belongs to lies in assembled pose (measured once per session).</summary>
    private async Task<bool> LoadoutAssembled(PartEntry part)
    {
        var loadout = BuildStarter.LoadoutOf(part);
        var key = part.Model.Id + "|" + loadout;
        if (!_assembledLoadouts.TryGetValue(key, out var assembled))
        {
            var files = part.Model.Parts.Where(p => BuildStarter.LoadoutOf(p) == loadout && VariantGrouper.IsPreviewable(p.PreferredFile.Path)).Select(p => p.PreferredFile.Path).ToList();
            assembled = await Task.Run(() => AutoSnap.LoadoutIsAssembled(files.Select(ReadableBounds).OfType<PartBounds>().ToList()));
            _assembledLoadouts[key] = assembled;
        }
        return assembled;
    }

    /// <summary>
    /// Snaps a part onto the joint <see cref="AutoSnap"/> chose. A joint with an estimated socket
    /// only moves the part there (its turn is kept) and then seats it with <see cref="KitFitter"/>
    /// along the parent socket's direction: a ball-jointed torso drops onto the hips, a helmet into
    /// its collar.
    /// </summary>
    private async Task SnapChosen(Build build, BuildNode node, SnapChoice choice)
    {
        if (!choice.Loose)
        {
            build.Attach(node, choice.Parent, choice.ParentSocket, choice.Own);
            return;
        }
        var parentInBuild = Mating.Transform(choice.ParentSocket, build.WorldTransform(choice.Parent));
        build.SetWorldTransform(node, AutoSnap.LooseTransform(build.WorldTransform(node), choice.Own, parentInBuild));
        var points = new List<NVector3>();
        var targets = new List<(MeshData, System.Numerics.Matrix4x4)>();
        foreach (var n in build.Nodes.ToList())
        {
            var assets = await _cache.Get(n.FilePath, n.Body);
            if (n == node)
            {
                points.AddRange(KitFitter.Sample(assets.Working, build.WorldTransform(n)));
            }
            else
            {
                targets.Add((assets.Working, build.WorldTransform(n)));
            }
        }
        var down = -NVector3.Normalize(parentInBuild.Normal);
        // start a little before the joint, so a part that already sinks in can come back out
        var back = -down * 3f;
        var lifted = points.Select(p => p + back).ToList();
        var seat = await Task.Run(() => KitFitter.Slide(lifted, targets, down, 12f));
        if (IsInstanceValid(this) && _build == build)
        {
            var world = build.WorldTransform(node);
            if (seat is not null)
            {
                world *= System.Numerics.Matrix4x4.CreateTranslation(back + down * seat.Distance);
            }
            build.AttachLoose(node, choice.Parent, choice.ParentSocket, choice.Own, world);
        }
    }

    private async void SwapPart(int index)
    {
        if (_build is null || _selected is null || index < 0 || index >= _pickerParts.Count)
        {
            return;
        }
        var part = _pickerParts[index];
        var path = part.PreferredFile.Path;
        try
        {
            var assets = await _cache.Get(path);
            var (sockets, saved) = await _cache.SocketsFor(path, _store, part.Type, part.Name);
            if (!IsInstanceValid(this) || _build is null || _selected is null)
            {
                return;
            }
            _sockets[path] = (sockets.ToList(), saved);
            _scene.Retry(path);
            Socket? parentSocket = null;
            Socket? newOwn = null;
            if (_selected.Attachment is { } a && _selected.ParentId is { } pid && _build.Find(pid) is { } parent
                && _sockets.TryGetValue(PieceOf(parent), out var pe))
            {
                parentSocket = pe.Sockets.FirstOrDefault(s => s.Kind == a.ParentKind && s.Label == a.ParentLabel);
                newOwn = sockets.FirstOrDefault(s => s.Kind == a.ChildKind) ?? sockets.FirstOrDefault(s => s.Kind == a.ParentKind);
            }
            _build.Swap(_selected, assets.Key, path, part.Name, parentSocket, newOwn);
            if (_selected.Paint is { } oldPaint)
            {
                // fills, strokes and decals were placed on the old part's mesh; only auto carries over
                _selected.Paint = oldPaint.Auto ? null : new GrimPlanner.Core.Painting.NodePaint { Auto = false };
            }
            _scene.Sync(_build, _cache, frame: false);
            Select(_selected);
            Refresh();
            SetStatusText(Localization.T(newOwn is null && _selected.Attachment is not null ? "builder.swapped_unsnapped" : "builder.swapped", part.Name));
        }
        catch (Exception error)
        {
            SetStatusText(Localization.T("status.warning", error.Message));
        }
    }

    private List<Socket>? CurrentSocketsOf(BuildNode node) =>
        _sockets.TryGetValue(PieceOf(node), out var entry) ? entry.Sockets : null;

    private float BuildWidth()
    {
        if (_build?.Root is not { } root)
        {
            return 0;
        }
        var bounds = _cache.Get(root.FilePath, root.Body);
        return bounds.IsCompletedSuccessfully ? bounds.Result.Max.X : 30f;
    }

    // ---------- export and import ----------

    private async void ExportThreeMf(string file)
    {
        if (_build is null || _build.Nodes.Count == 0)
        {
            return;
        }
        SetStatus("builder.exporting");
        var settings = _settings();
        var nodes = _build.Nodes.Select(n => (n.Name, n.FilePath, n.Body)).ToList();
        try
        {
            var layout = await Task.Run(() =>
            {
                // full-detail meshes in their own print orientation, laid out on plates; a file
                // with several split parts in the build is read and split once
                var files = new Dictionary<string, MeshData>(StringComparer.OrdinalIgnoreCase);
                var splits = new Dictionary<string, IReadOnlyList<MeshData>>(StringComparer.OrdinalIgnoreCase);
                MeshData Piece(string path, int? body)
                {
                    if (!files.TryGetValue(path, out var mesh))
                    {
                        files[path] = mesh = MeshFiles.Read(path);
                    }
                    if (body is not { } index)
                    {
                        return mesh;
                    }
                    if (!splits.TryGetValue(path, out var bodies))
                    {
                        splits[path] = bodies = MeshSplitter.Split(mesh);
                    }
                    return index < bodies.Count ? bodies[index] : throw new FormatException($"{System.IO.Path.GetFileName(path)} has no part {index + 1}");
                }
                var parts = nodes.Select(n => (n.Name, Piece(n.FilePath, n.Body))).ToList();
                return ThreeMfWriter.Write(file, parts, settings.PlateWidthMm, settings.PlateDepthMm);
            });
            SetStatusText(Localization.T("builder.exported", nodes.Count, layout.PlateCount)
                          + (layout.Parts.Any(p => p.Oversize) ? "  " + Localization.T("builder.oversize") : string.Empty));
        }
        catch (Exception error)
        {
            SetStatusText(Localization.T("status.warning", error.Message));
        }
    }

    private async void ExportUnit(string file)
    {
        if (_build is null)
        {
            return;
        }
        var sockets = new Dictionary<string, IReadOnlyList<Socket>>();
        foreach (var node in _build.Nodes)
        {
            if (_sockets.TryGetValue(PieceOf(node), out var entry) && entry.Saved)
            {
                sockets[node.PartKey] = entry.Sockets;
            }
        }
        var scheme = _paint?.CurrentScheme;
        var used = _build.Nodes.SelectMany(n => n.Paint is { } p ? p.Regions.Values.Concat(p.Vertices.Values) : Enumerable.Empty<string>())
            .Concat(scheme?.Roles.Values.SelectMany(r => r.PaintIds) ?? Enumerable.Empty<string>())
            .ToHashSet(StringComparer.Ordinal);
        var customPaints = _paint?.Paints.All.Where(p => p.IsCustom && used.Contains(p.Id)).ToList();
        Dictionary<string, GrimPlanner.Core.Painting.PartRegions>? regions = null;
        if (_paint is not null)
        {
            // roles fixed in this session, else the ones saved earlier
            var known = _paint.KnownRegions();
            regions = new Dictionary<string, GrimPlanner.Core.Painting.PartRegions>(StringComparer.Ordinal);
            foreach (var key in _build.Nodes.Select(n => n.PartKey).Distinct())
            {
                var found = known.TryGetValue(key, out var loaded) ? loaded : _store.GetRegions(key);
                if (found is not null)
                {
                    regions[key] = found;
                }
            }
        }
        try
        {
            var json = KitbashJson.WriteUnit(_build, sockets, scheme, customPaints, regions);
            if (System.Text.Encoding.UTF8.GetByteCount(json) > KitbashJson.MaxUnitFileBytes)
            {
                SetStatus("builder.unit_too_large");
                return;
            }
            await System.IO.File.WriteAllTextAsync(file, json);
            SetStatus("builder.unit_exported");
        }
        catch (Exception error)
        {
            SetStatusText(Localization.T("status.warning", error.Message));
        }
    }

    /// <summary>Opens a unit file; parts are found again by key (path first, then same file name in the library).</summary>
    private async void ImportUnit(string file)
    {
        try
        {
            if (new System.IO.FileInfo(file).Length > KitbashJson.MaxUnitFileBytes)
            {
                throw new FormatException("not a unit file (too large)");
            }
            var unit = KitbashJson.ReadUnit(await System.IO.File.ReadAllTextAsync(file));
            var lost = new List<BuildNode>();
            var roots = _settings().LibraryRoots.ToList();
            foreach (var node in unit.Build.Nodes.ToList())
            {
                var found = await Task.Run(() => Locate(node, roots));
                if (found is null)
                {
                    lost.Add(node);
                    continue;
                }
                node.FilePath = found;
                if (_store.GetSockets(node.PartKey) is null && unit.Sockets.TryGetValue(node.PartKey, out var sockets))
                {
                    _store.SaveSockets(node.PartKey, found, sockets);
                }
            }
            if (!IsInstanceValid(this))
            {
                return;
            }
            foreach (var node in lost)
            {
                unit.Build.Remove(node);
            }
            var missing = lost.Count;
            // a fresh id: saving must not overwrite a build already stored under the sender's id
            var imported = new Build { Name = unit.Build.Name, ModelId = unit.Build.ModelId, Nodes = unit.Build.Nodes, SchemeId = unit.Build.SchemeId };
            _paint?.Adopt(unit, imported);
            Open(imported);
            SetStatusText(missing == 0 ? Localization.T("builder.unit_imported") : Localization.T("builder.unit_missing", missing));
        }
        catch (Exception error)
        {
            SetStatusText(Localization.T("status.warning", error.Message));
        }
    }

    /// <summary>Finds a part file in the library by its content key (see <see cref="PartLocator"/>).</summary>
    /// <remarks>A split part's key is its file's key plus the body (<see cref="PartIdentity.ForBody"/>); the file is what moves.</remarks>
    private string? Locate(BuildNode node, IReadOnlyList<string> roots) =>
        PartLocator.Locate(node.PartKey, node.FilePath, roots,
            _catalog().Parts.SelectMany(p => p.Files).Select(f => (f.Path, f.SizeBytes)), path => PartIdentity.ForBody(_cache.KeyOf(path), node.Body));

    // ---------- viewport input ----------

    private void OnViewportInput(InputEvent @event)
    {
        if (_build is null)
        {
            return;
        }
        var camera = _scene.Camera;
        if (_painting && _paint is not null && HandlePaintInput(@event))
        {
            _viewport.AcceptEvent();
            return;
        }
        switch (@event)
        {
            case InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true } press:
                if (_scene.Gizmo.TryBegin(camera, press.Position) && _selected is not null)
                {
                    _dragStart = SpaceGodot.ToGodot(_build.WorldTransform(_selected));
                    _scene.ShowSockets(_build, null, Array.Empty<Socket>()); // shown again when the drag ends
                }
                else if (_placingSocket && _selected is not null && _scene.Pick(_build, press.Position) is { } placeHit && placeHit.Node == _selected.Id)
                {
                    PlaceSocket(placeHit.Hit);
                }
                else if (_scene.Pick(_build, press.Position) is { } hit)
                {
                    Select(_build.Find(hit.Node));
                    _orbiting = true;
                }
                else
                {
                    _orbiting = true;
                }
                if (press.DoubleClick)
                {
                    _scene.FrameAll(_build);
                }
                _viewport.AcceptEvent();
                break;
            case InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: false }:
                if (_scene.Gizmo.Dragging)
                {
                    _scene.Gizmo.End();
                    Refresh();
                }
                _orbiting = false;
                break;
            case InputEventMouseMotion motion when (motion.ButtonMask & MouseButtonMask.Left) != 0 && _scene.Gizmo.Dragging && _selected is not null:
                if (_scene.Gizmo.Drag(camera, motion.Position, Input.IsKeyPressed(Key.Ctrl)) is { } delta)
                {
                    _build.SetWorldTransform(_selected, SpaceGodot.ToFileSpace(delta * _dragStart));
                    _scene.Sync(_build, _cache, frame: false);
                }
                _viewport.AcceptEvent();
                break;
            default:
                var leftOrbits = _orbiting || @event is not InputEventMouseMotion;
                if (OrbitInput.Handle(_scene, @event, orbitWithLeft: leftOrbits))
                {
                    _scene.PlaceGizmo(_build);
                    _viewport.AcceptEvent();
                }
                break;
        }
    }

    /// <summary>
    /// Saves the 3D view as a picture, 2048 pixels wide, as it looks now (painted in paint mode):
    /// the view is rendered once at that size and then given back its own size.
    /// </summary>
    private async void Render(string file)
    {
        if (_build is null || _viewport.GetChildOrNull<SubViewport>(0) is not { } view)
        {
            return;
        }
        var size = view.Size;
        _scene.ShowSockets(_build, null, Array.Empty<Socket>());
        _scene.Gizmo.Visible = false;
        _scene.HideHighlights(true); // the picture shows the model, not what is selected
        _viewport.Stretch = false;
        // 2048 wide, never taller than 8192 (textures stop at 16384 and the view renders with 4x MSAA)
        var height = 2048f * size.Y / Math.Max(size.X, 1);
        var scale = Math.Min(1f, 8192f / Math.Max(height, 1f));
        view.Size = new Vector2I(Math.Max(1, (int)(2048 * scale)), Math.Max(1, (int)(height * scale)));
        view.RenderTargetUpdateMode = SubViewport.UpdateMode.Always;
        try
        {
            for (var frame = 0; frame < 2; frame++)
            {
                QueueRedraw(); // low-processor mode only draws when something changed
                await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            }
            if (!IsInstanceValid(this))
            {
                return;
            }
            var error = view.GetTexture().GetImage().SavePng(file);
            SetStatusText(error == Error.Ok ? Localization.T("builder.rendered", System.IO.Path.GetFileName(file)) : Localization.T("status.warning", error.ToString()));
        }
        finally
        {
            if (IsInstanceValid(this))
            {
                view.RenderTargetUpdateMode = SubViewport.UpdateMode.WhenVisible;
                view.Size = size;
                _viewport.Stretch = true;
                _scene.HideHighlights(false);
                ShowSockets();
                if (_build is not null)
                {
                    _scene.PlaceGizmo(_build);
                }
            }
        }
    }

    /// <summary>Developer aid (--render): saves a picture of the open build.</summary>
    public void RenderTo(string file) => Render(file);

    /// <summary>Paint tools take clicks on the selected part; clicks elsewhere select or orbit as usual.</summary>
    private bool HandlePaintInput(InputEvent @event)
    {
        switch (@event)
        {
            case InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true } press when !press.DoubleClick:
                if (_paint!.HandlePress(press.Position))
                {
                    return true;
                }
                if (_scene.Pick(_build!, press.Position) is { } hit && hit.Node != _selected?.Id)
                {
                    Select(_build!.Find(hit.Node));
                    return true;
                }
                return false;
            case InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: false } when _paint!.Brushing:
                _paint.HandleRelease();
                return true;
            case InputEventMouseMotion motion when (motion.ButtonMask & MouseButtonMask.Left) != 0 && _paint!.Brushing:
                _paint.HandleDrag(motion.Position);
                return true;
            default:
                return false;
        }
    }

    // ---------- helpers ----------

    private void Refresh()
    {
        if (_build is null)
        {
            return;
        }
        _scene.Sync(_build, _cache, frame: false);
        ShowSelection();
    }

    private PartEntry? FindPart(string path) => _catalog().FindPart(path);

    /// <summary>The node's file, or the split part of it it shows: what its mesh and sockets belong to.</summary>
    private static string PieceOf(BuildNode node) => PartCache.PieceKey(node.FilePath, node.Body);

    private void SetStatus(string key) => SetStatusText(Localization.T(key));

    private void SetStatusText(string text)
    {
        if (IsInstanceValid(_status))
        {
            _status.Text = text;
        }
    }

    private static int Selected(ItemList list) => list.GetSelectedItems() is { Length: > 0 } selected ? selected[0] : -1;

    private FileDialog SaveDialog(string filter, Action<string> chosen)
    {
        var dialog = new FileDialog { FileMode = FileDialog.FileModeEnum.SaveFile, Access = FileDialog.AccessEnum.Filesystem, UseNativeDialog = true, Filters = new[] { filter } };
        dialog.FileSelected += file => chosen(file);
        AddChild(dialog);
        return dialog;
    }

    private static VBoxContainer Column(int width)
    {
        var box = new VBoxContainer { CustomMinimumSize = new Vector2(width, 0) };
        box.AddThemeConstantOverride("separation", 6);
        return box;
    }

    private static PanelContainer Wrap(Control content)
    {
        var panel = new PanelContainer();
        var style = new StyleBoxFlat { BgColor = AppTheme.Panel };
        style.SetContentMarginAll(10);
        panel.AddThemeStyleboxOverride("panel", style);
        panel.AddChild(content);
        return panel;
    }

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
