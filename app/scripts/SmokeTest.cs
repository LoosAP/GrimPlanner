using GrimPlanner.App.Army;
using GrimPlanner.App.Builder;
using GrimPlanner.App.Services;
using GrimPlanner.App.Viewer;
using GrimPlanner.Core.Army;
using GrimPlanner.Core.Collection;
using GrimPlanner.Core.Kitbash;
using GrimPlanner.Core.Library;
using GrimPlanner.Core.Mesh;
using GrimPlanner.Core.Painting;
using GrimPlanner.Core.Search;
using Godot;

namespace GrimPlanner.App;

/// <summary>
/// Headless end-to-end check used by CI on every OS: builds a tiny library in a temp folder,
/// scans it, searches it, loads a mesh into a Godot ArrayMesh, starts a build, saves and reloads
/// it through SQLite (proving the native library ships with the export), exports it as STL, paints the
/// build from a chapter scheme (bundled paint and scheme data, regions, the paint shader), imports a
/// small game system, resolves an army, prices and checks a list and keeps it in SQLite, tracks
/// collection status and paints, exports the list as text, PDF and roster, and checks the translations.
/// Run: godot --headless --path app -- --smoke-test   (exit code 0 = passed)
/// </summary>
public static class SmokeTest
{
    public static int Run()
    {
        var root = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "grimplanner-smoke-" + Guid.NewGuid().ToString("N"));
        try
        {
            WriteStl(System.IO.Path.Combine(root, "Space Marines", "Raven Guard", "Weapons", "Test Swords", "sword.stl"));
            WriteStl(System.IO.Path.Combine(root, "Space Marines", "Raven Guard", "Named Characters", "Test Hero", "Neo", "head.stl"));

            var catalog = new LibraryScanner(LibraryLayout.Default()).Scan(new[] { root });
            Check(catalog.Models.Count == 2, $"expected 2 models, got {catalog.Models.Count}");

            var search = new CatalogSearch(catalog);
            Check(search.FindModels(new CatalogQuery { Section = Sections.Named }).Count == 1, "named section filter");
            Check(search.FindParts(new CatalogQuery { PartTypes = new HashSet<PartType> { PartType.Head } }).Count == 1, "head part filter");

            var part = catalog.Parts.First();
            var prepared = MeshLoader.Prepare(part.PreferredFile.Path, triangleLimit: null);
            var mesh = prepared.ToArrayMesh();
            Check(mesh.GetSurfaceCount() == 1 && prepared.Triangles == 4, "mesh upload");

            // builder: start, snap, save and reload through SQLite, export a plate
            var model = catalog.Models.Single(m => m.Section == Sections.Named);
            var cache = new PartCache();
            var started = BuildStarter.Start(model, cache.BoundsOf, cache.KeyOf);
            var build = started.Build;
            var sword = catalog.Parts.Single(p => p.Name == "sword").PreferredFile.Path;
            var swordNode = build.Add(cache.KeyOf(sword), sword, "sword", build.Root);
            var socket = new Socket(SocketKind.Hand, System.Numerics.Vector3.Zero, System.Numerics.Vector3.UnitZ, System.Numerics.Vector3.UnitY);
            build.Attach(swordNode, build.Root!, socket, socket with { Normal = -System.Numerics.Vector3.UnitZ });
            using (var store = new KitbashStore(System.IO.Path.Combine(root, "data", "kitbash.db")))
            {
                store.SaveSockets(swordNode.PartKey, sword, new[] { socket });
                store.SaveBuild(build);
                var loaded = store.GetBuild(build.Id);
                Check(loaded?.Nodes.Count == 2 && store.GetSockets(swordNode.PartKey)?.Count == 1, "kitbash store round trip");

                // learned joint: teach the head onto the sword, save both halves, a fresh build puts it back
                // (the two test files are the same tetrahedron, so they share a key: both halves go in one row)
                var headFile = catalog.Parts.Single(p => p.Type == PartType.Head).PreferredFile.Path;
                var taught = System.Numerics.Matrix4x4.CreateRotationZ(0.5f) * System.Numerics.Matrix4x4.CreateTranslation(3, 0, 5);
                var joint = JointMemory.Learn(cache.KeyOf(headFile), MeshFiles.Read(headFile), taught, cache.KeyOf(sword), MeshFiles.Read(sword), System.Numerics.Matrix4x4.Identity);
                store.SaveSockets(cache.KeyOf(sword), sword, JointMemory.Remember(store.GetSockets(cache.KeyOf(sword)), joint.Parent));
                store.SaveSockets(cache.KeyOf(headFile), headFile, JointMemory.Remember(store.GetSockets(cache.KeyOf(headFile)), joint.Child));
                var fresh = new Build();
                var freshSword = fresh.Add(cache.KeyOf(sword), sword, "sword");
                var freshHead = fresh.Add(cache.KeyOf(headFile), headFile, "head", freshSword);
                var learned = JointMemory.Choose(fresh, freshHead, n => store.GetSockets(n.PartKey));
                if (learned is not null)
                {
                    JointMemory.Apply(fresh, learned);
                }
                var back = fresh.WorldTransform(freshHead).Translation - taught.Translation;
                var swordSockets = store.GetSockets(cache.KeyOf(sword));
                Check(learned is not null && back.Length() < 1e-3f && JointMemory.IsSetUp(swordSockets) && swordSockets!.Count(JointMemory.IsJoint) == 2 && swordSockets!.Contains(socket),
                    "learned joint round trip");

                // painting: bundled catalogue and schemes, regions of a real part, a fill, colours on the mesh
                var paints = PaintCatalog.WithBuiltIn(store.ListPaints());
                Check(paints.All.Count > 3000 && paints.Find("citadel/macragge-blue-base") is not null, "paint catalogue");
                var scheme = SchemeLibrary.ForTags(SchemeLibrary.BuiltIn, model.Tags.Values);
                Check(scheme.Id == "raven-guard", $"chapter scheme for Raven Guard, got {scheme.Id}");
                var working = MeshFiles.Read(sword);
                var regions = RegionFinder.Find(working, PartType.Weapon);
                store.SaveRegions(swordNode.PartKey, sword, regions.WithRole(0, RegionRole.Metal));
                Check(store.GetRegions(swordNode.PartKey)?.Regions[0].Role == RegionRole.Metal, "regions round trip");
                swordNode.Paint = new NodePaint { Regions = { [0] = "citadel/mephiston-red-base" } };
                var colours = Painter.Colorize(regions, swordNode.Paint, scheme, paints);
                Check(colours.All(c => c.PaintId is not null), "every vertex painted");
                var map = Painter.MapToWorking(new VertexGrid(working.Vertices), prepared.Vertices.Select(SpaceGodot.ToFileSpace).ToArray());
                var painted = prepared.ToArrayMesh(map.Select(w => new Color(colours[w].Color.X, colours[w].Color.Y, colours[w].Color.Z)).ToArray(),
                    map.Select(_ => Vector2.Zero).ToArray());
                var material = GrimPlanner.App.Painting.PaintShader.Material();
                Check(painted.GetSurfaceCount() == 1 && material.Shader.Code.Contains("decal_u"), "painted mesh and shader");
                Check(PaintGuide.For(build, _ => regions, scheme).Count > 0, "painting guide");

                // army: import a zipped game system, resolve a catalogue, price and check a list
                var zip = System.IO.Path.Combine(root, "data.zip");
                using (var archive = System.IO.Compression.ZipFile.Open(zip, System.IO.Compression.ZipArchiveMode.Create))
                {
                    WriteEntry(archive, "Game.gst", SmokeGameSystem);
                    WriteEntry(archive, "Army.cat", SmokeCatalogue);
                }
                var imported = GameDataService.Import(zip, System.IO.Path.Combine(root, "gamedata"));
                var files = GameDataService.Files(System.IO.Path.Combine(root, "gamedata"));
                Check(imported == 2 && files.Count == 2, $"game data import ({imported} files, {files.Count} found)");
                var army = CatalogueResolver.Resolve(files, "smoke-cat");
                var list = new ArmyList { Name = "Smoke", CatalogueId = army.CatalogueId, CatalogueName = army.CatalogueName, PointsLimit = army.DefaultPointsLimit };
                var squad = list.Add(army.Datasheets.Single());
                squad.Models = 10;
                var report = ArmyCheck.Check(list, army);
                Check(report.Points == 200 && report.Warnings.Count == 0, $"army points {report.Points}, {report.Warnings.Count} warnings");
                store.SaveArmyList(list);
                Check(store.GetArmyList(list.Id)?.Units.Single().Models == 10, "army list round trip");

                // extras: collection status, paint inventory, list export
                squad.ModelId = model.Id;
                store.SetModelStatus(model.Id, CollectionStatus.Built);
                var progress = ArmyProgress.For(list, id => store.ModelStatuses().TryGetValue(id, out var s) ? s : null);
                Check(progress.Single().Next == "paint", "collection progress");
                store.SetOwned("citadel/macragge-blue-base", true);
                var toBuy = ShoppingList.For(new[] { "citadel/macragge-blue-base", "citadel/nuln-oil-shade" }, store.OwnedPaints(), paints);
                Check(toBuy.Single().PaintId == "citadel/nuln-oil-shade", "shopping list");
                var lines = ListExport.Lines(list, army, report);
                var pdf = ListExport.Pdf(list.Name, lines);
                var roster = System.Xml.Linq.XDocument.Parse(ListExport.Roster(list, army, report));
                Check(System.Text.Encoding.ASCII.GetString(pdf, 0, 4) == "%PDF" && roster.Root?.Name.LocalName == "roster"
                      && ListExport.Text(list.Name, lines).Contains("200 / "), "list export");
            }
            var plate = System.IO.Path.Combine(root, "plate.stl");
            var layout = StlWriter.WriteLaidOut(plate, build.Nodes.Select(n => (n.Name, MeshFiles.Read(n.FilePath))).ToList());
            Check(layout.PlateCount == 1 && MeshFiles.Read(plate).TriangleCount == 8, "laid-out STL export");
            var assembled = System.IO.Path.Combine(root, "assembled.stl");
            StlWriter.Write(assembled, build.Nodes.Select(n => (MeshFiles.Read(n.FilePath), build.WorldTransform(n))).ToList());
            Check(MeshFiles.Read(assembled) is { TriangleCount: 8 } stl && MathF.Abs(stl.Bounds().Min.Z) < 1e-3f, "assembled STL export");

            // splitting a plate of parts: two separate boxes are two pieces, and a piece survives a unit file
            var twoBoxes = TwoBoxes();
            Check(MeshSplitter.CountBodies(twoBoxes) == 2 && MeshSplitter.Body(twoBoxes, 1).Bounds().Min.X > 10, "mesh split");
            var pieces = build.Split(swordNode, 2);
            var unit = KitbashJson.ReadUnit(KitbashJson.WriteUnit(build, new Dictionary<string, IReadOnlyList<Socket>>()));
            var piece = unit.Build.Find(pieces[1].Id);
            Check(piece?.Body == 1 && piece.PartKey == PartIdentity.ForBody(cache.KeyOf(sword), 1), "split part round trip");

            foreach (var language in Localization.Languages)
            {
                Localization.Use(language);
                Check(Localization.T("toolbar.search") != "toolbar.search", $"translation '{language}' missing");
            }

            GD.Print("SMOKE TEST PASSED");
            return 0;
        }
        catch (Exception error)
        {
            GD.PrintErr($"SMOKE TEST FAILED: {error}");
            return 1;
        }
        finally
        {
            try
            {
                System.IO.Directory.Delete(root, recursive: true);
            }
            catch (Exception)
            {
            }
        }
    }

    private const string SmokeGameSystem = """
        <?xml version="1.0" encoding="UTF-8"?>
        <gameSystem xmlns="http://www.battlescribe.net/schema/gameSystemSchema" id="smoke-sys" name="Smoke Game" revision="1">
          <costTypes><costType id="pts" name="pts"/></costTypes>
        </gameSystem>
        """;

    private const string SmokeCatalogue = """
        <?xml version="1.0" encoding="UTF-8"?>
        <catalogue xmlns="http://www.battlescribe.net/schema/catalogueSchema" id="smoke-cat" name="Smoke Army" gameSystemId="smoke-sys" revision="1">
          <selectionEntries>
            <selectionEntry id="squad" name="Smoke Squad" type="unit">
              <modifiers><modifier field="pts" type="set" value="200"><conditions><condition childId="model" field="selections" scope="squad" type="atLeast" value="10"/></conditions></modifier></modifiers>
              <selectionEntries>
                <selectionEntry id="trooper" name="Trooper" type="model">
                  <constraints><constraint id="a" field="selections" scope="parent" type="min" value="5"/><constraint id="b" field="selections" scope="parent" type="max" value="10"/></constraints>
                </selectionEntry>
              </selectionEntries>
              <costs><cost name="pts" typeId="pts" value="100"/></costs>
            </selectionEntry>
          </selectionEntries>
        </catalogue>
        """;

    private static void WriteEntry(System.IO.Compression.ZipArchive archive, string name, string text)
    {
        using var writer = new System.IO.StreamWriter(archive.CreateEntry(name).Open());
        writer.Write(text);
    }

    private static void Check(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }

    /// <summary>Two closed 10 mm boxes 10 mm apart, in one mesh.</summary>
    private static MeshData TwoBoxes()
    {
        var vertices = new List<System.Numerics.Vector3>();
        var indices = new List<int>();
        foreach (var x in new[] { 0f, 20f })
        {
            var first = vertices.Count;
            for (var corner = 0; corner < 8; corner++)
            {
                vertices.Add(new System.Numerics.Vector3(x + (corner & 1) * 10, (corner >> 1 & 1) * 10, (corner >> 2) * 10));
            }
            foreach (var (a, b, c, d) in new[] { (0, 2, 3, 1), (4, 5, 7, 6), (0, 1, 5, 4), (2, 6, 7, 3), (0, 4, 6, 2), (1, 3, 7, 5) })
            {
                indices.AddRange(new[] { first + a, first + b, first + c, first + a, first + c, first + d });
            }
        }
        return new MeshData(vertices.ToArray(), indices.ToArray());
    }

    private static void WriteStl(string path)
    {
        System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
        var a = new System.Numerics.Vector3(0, 0, 0);
        var b = new System.Numerics.Vector3(10, 0, 0);
        var c = new System.Numerics.Vector3(0, 10, 0);
        var d = new System.Numerics.Vector3(0, 0, 10);
        var triangles = new[] { (a, c, b), (a, b, d), (a, d, c), (b, c, d) };
        using var writer = new System.IO.BinaryWriter(System.IO.File.Create(path));
        writer.Write(new byte[80]);
        writer.Write((uint)triangles.Length);
        foreach (var (p, q, r) in triangles)
        {
            foreach (var v in new[] { System.Numerics.Vector3.Zero, p, q, r })
            {
                writer.Write(v.X);
                writer.Write(v.Y);
                writer.Write(v.Z);
            }
            writer.Write((ushort)0);
        }
    }
}
