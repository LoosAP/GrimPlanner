using GrimPlanner.Core.Cache;
using GrimPlanner.Core.Library;
using GrimPlanner.Core.Search;
using GrimPlanner.Core.Settings;

namespace GrimPlanner.Core.Tests;

public sealed class CatalogSearchTests : IDisposable
{
    private readonly TempFolder _library = new();
    private readonly CatalogSearch _search;

    public CatalogSearchTests()
    {
        _library.File("Space Marines/Raven Guard/Named Characters/Corvan Vael/Neo/head.stl");
        _library.File("Space Marines/Raven Guard/Weapons/Raven Swords/sword 1.stl");
        _library.File("Space Marines/Raven Guard/Heads/Steel Helmets/helmet a.stl");
        _library.File("Space Marines/Ultramarines/Veteran Sergeant v1.1/Boltgun/BeakyHelm.stl");
        _library.File("Space Marines/Universal/Weapons & Shields/Chainaxes/chainaxe 1.stl");
        _library.File("Adeptus Custodes/Warden Kés/kés.stl");
        var catalog = new LibraryScanner(LibraryLayout.Default()).Scan(new[] { _library.Path });
        _search = new CatalogSearch(catalog);
    }

    public void Dispose() => _library.Dispose();

    [Fact]
    public void Every_word_must_match_the_start_of_a_word()
    {
        Assert.Single(_search.FindModels(new CatalogQuery { Text = "raven sw" }));
        Assert.Empty(_search.FindModels(new CatalogQuery { Text = "raven xyz" }));
        Assert.Empty(_search.FindModels(new CatalogQuery { Text = "words" }));
    }

    [Fact]
    public void Accents_and_case_are_ignored()
    {
        Assert.Single(_search.FindModels(new CatalogQuery { Text = "KES" }));
    }

    [Fact]
    public void Chapter_filter_with_part_type_finds_every_head_of_that_chapter()
    {
        var heads = _search.FindParts(new CatalogQuery { Chapter = "Raven Guard", PartTypes = new HashSet<PartType> { PartType.Head } });

        Assert.Equal(2, heads.Count);
        Assert.All(heads, h => Assert.Equal("Raven Guard", h.Model.Tag(TagKeys.Chapter)));
    }

    [Fact]
    public void Section_filter_separates_named_characters_and_universal_bits()
    {
        Assert.Equal("Corvan Vael · Neo", Assert.Single(_search.FindModels(new CatalogQuery { Section = Sections.Named })).Name);
        Assert.Equal("Chainaxes", Assert.Single(_search.FindModels(new CatalogQuery { Section = Sections.Universal })).Name);
    }

    [Fact]
    public void Name_hits_rank_above_folder_hits()
    {
        var results = _search.FindModels(new CatalogQuery { Text = "raven" });

        Assert.Equal("Raven Swords", results[0].Name);
    }
}

public sealed class AppSettingsTests
{
    [Fact]
    public void Round_trips_through_json()
    {
        var settings = new AppSettings { LibraryRoots = { @"C:\Prints\warhammer" }, Quality = PreviewQuality.Reduced, Language = "hu" };

        var loaded = AppSettings.FromJson(settings.ToJson());

        Assert.Equal(settings.LibraryRoots, loaded.LibraryRoots);
        Assert.Equal(PreviewQuality.Reduced, loaded.Quality);
        Assert.Equal("hu", loaded.Language);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("{ not json")]
    public void Missing_or_broken_file_gives_defaults(string? json)
    {
        var settings = AppSettings.FromJson(json);

        Assert.Empty(settings.LibraryRoots);
        Assert.Equal(PreviewQuality.Auto, settings.Quality);
    }

    [Fact]
    public void Null_lists_in_a_hand_edited_file_become_empty()
    {
        var settings = AppSettings.FromJson("""{ "libraryRoots": null, "language": null }""");

        Assert.Empty(settings.LibraryRoots);
        Assert.Equal("en", settings.Language);
    }

    [Fact]
    public void Out_of_range_values_are_clamped()
    {
        var settings = AppSettings.FromJson("""{ "thumbnailSize": 5, "language": "xx", "libraryRoots": ["a", "A", " "] }""");

        Assert.Equal(64, settings.ThumbnailSize);
        Assert.Equal("en", settings.Language);
        Assert.Single(settings.LibraryRoots);
    }
}

public sealed class PreviewBudgetTests
{
    [Theory]
    [InlineData("NVIDIA GeForce RTX 4050 Laptop GPU/PCIe/SSE2", true)]
    [InlineData("AMD Radeon RX 6600", true)]
    [InlineData("Intel(R) Arc(TM) A770 Graphics", true)]
    [InlineData("Intel(R) UHD Graphics", false)]
    [InlineData("AMD Radeon(TM) Graphics", false)]
    [InlineData("llvmpipe (LLVM 15.0.7, 256 bits)", false)]
    public void Recognises_dedicated_gpus(string name, bool dedicated)
    {
        Assert.Equal(dedicated, PreviewBudget.IsDedicatedGpu(name));
    }

    [Fact]
    public void Auto_limits_only_integrated_gpus_and_explicit_settings_win()
    {
        var auto = new AppSettings { ReducedTriangles = 50_000 };
        Assert.Null(PreviewBudget.TriangleLimit(auto, "NVIDIA GeForce RTX 4050"));
        Assert.Equal(50_000, PreviewBudget.TriangleLimit(auto, "Intel(R) UHD Graphics"));
        Assert.Equal(50_000, PreviewBudget.TriangleLimit(new AppSettings { Quality = PreviewQuality.Reduced, ReducedTriangles = 50_000 }, "NVIDIA"));
        Assert.Null(PreviewBudget.TriangleLimit(new AppSettings { Quality = PreviewQuality.Full }, "Intel(R) UHD Graphics"));
    }
}

public sealed class ThumbnailCacheTests : IDisposable
{
    private readonly TempFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    [Fact]
    public void Changed_source_gets_a_new_thumbnail_path()
    {
        var source = _folder.File("model.stl");
        var cache = new ThumbnailCache(Path.Combine(_folder.Path, "thumbs"));
        var before = cache.PathFor(source, 160);

        File.SetLastWriteTimeUtc(source, DateTime.UtcNow.AddMinutes(5));

        Assert.NotEqual(before, cache.PathFor(source, 160));
        Assert.NotEqual(before, cache.PathFor(source, 256));
    }

    [Fact]
    public void Trim_removes_least_recently_used_first()
    {
        var cache = new ThumbnailCache(Path.Combine(_folder.Path, "thumbs"));
        var old = Path.Combine(cache.Folder, "aa", "old.png");
        var recent = Path.Combine(cache.Folder, "bb", "recent.png");
        Directory.CreateDirectory(Path.GetDirectoryName(old)!);
        Directory.CreateDirectory(Path.GetDirectoryName(recent)!);
        File.WriteAllBytes(old, new byte[100]);
        File.WriteAllBytes(recent, new byte[100]);
        File.SetLastAccessTimeUtc(old, DateTime.UtcNow.AddDays(-3));

        var removed = cache.Trim(150);

        Assert.Equal(1, removed);
        Assert.False(File.Exists(old));
        Assert.True(File.Exists(recent));
    }
}
