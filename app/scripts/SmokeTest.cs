using GrimPlanner.App.Services;
using GrimPlanner.App.Viewer;
using GrimPlanner.Core.Library;
using GrimPlanner.Core.Search;
using Godot;

namespace GrimPlanner.App;

/// <summary>
/// Headless end-to-end check used by CI on every OS: builds a tiny library in a temp folder,
/// scans it, searches it, loads a mesh into a Godot ArrayMesh and checks the translations.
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
            catch (System.IO.IOException)
            {
            }
        }
    }

    private static void Check(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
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
