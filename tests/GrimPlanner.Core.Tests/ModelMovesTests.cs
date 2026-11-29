using GrimPlanner.Core.Army;
using GrimPlanner.Core.Collection;
using GrimPlanner.Core.Kitbash;
using GrimPlanner.Core.Library;

namespace GrimPlanner.Core.Tests;

public sealed class ModelMovesTests : IDisposable
{
    private readonly TempFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    private static Dictionary<string, string> Scan(params (string Id, string Fingerprint)[] models) =>
        models.ToDictionary(m => m.Id, m => m.Fingerprint);

    [Fact]
    public void A_model_moved_between_two_scans_is_followed()
    {
        var before = Scan(("Space Marines/Universal/Models/Primaris Builder", "kit"), ("Space Marines/Ultramarines/Malum-Caedo-v1.1", "malum"));
        var after = Scan(("Space Marines/Universal/Kits/Primaris Builder", "kit"), ("Space Marines/Ultramarines/Malum-Caedo-v1.1", "malum"));

        var moves = ModelMoves.Find(new[] { "Space Marines/Universal/Models/Primaris Builder", "Space Marines/Ultramarines/Malum-Caedo-v1.1" }, before, after);

        Assert.Equal("Space Marines/Universal/Kits/Primaris Builder", Assert.Single(moves).Value);
    }

    [Fact]
    public void A_deleted_model_never_hands_its_data_to_a_namesake()
    {
        // Agapito's "on Istvaan V" is deleted; Gherith's was there all along, with other files
        const string agapito = "Space Marines/Raven Guard/Named Characters/Agapito Nev/on Istvaan V";
        const string gherith = "Space Marines/Raven Guard/Named Characters/Gherith Arendi/on Istvaan V";
        var before = Scan((agapito, "a"), (gherith, "g"));
        var after = Scan((gherith, "g"));

        Assert.Empty(ModelMoves.Find(new[] { agapito }, before, after));
    }

    [Fact]
    public void A_new_model_never_inherits_from_one_deleted_long_ago()
    {
        // the old id was not in the previous scan any more; a new "Captain" with the same files arrives later
        var before = Scan(("Other/Something", "s"));
        var after = Scan(("Other/Something", "s"), ("Space Marines/Universal/Models/Captain", "c"));

        Assert.Empty(ModelMoves.Find(new[] { "Space Marines/Old/Captain" }, before, after));
    }

    [Fact]
    public void Same_files_appearing_twice_is_too_unsure_to_follow()
    {
        var before = Scan(("A/Old/Kit", "k"));
        var after = Scan(("A/New/Kit", "k"), ("A/Copy/Kit", "k"));

        Assert.Empty(ModelMoves.Find(new[] { "A/Old/Kit" }, before, after));
    }

    [Fact]
    public void Models_without_files_are_never_matched()
    {
        var empty = ModelMoves.Fingerprint(new ModelEntry
        {
            Id = "A/Old/Empty", Name = "Empty", RootPath = "r", RelativePath = "A/Old/Empty", FullPath = "r/A/Old/Empty",
            IsSingleFile = false, Tags = new Dictionary<string, string>(), Parts = Array.Empty<PartEntry>(),
        });

        Assert.Empty(ModelMoves.Find(new[] { "A/Old/Empty" }, Scan(("A/Old/Empty", empty)), Scan(("A/New/Empty", empty))));
    }

    [Fact]
    public void A_rename_that_only_changes_letter_case_is_followed()
    {
        var before = Scan(("space marines/universal/kits/primaris builder", "kit"));
        var after = Scan(("Space Marines/Universal/Kits/Primaris Builder", "kit"));

        Assert.Single(ModelMoves.Find(new[] { "space marines/universal/kits/primaris builder" }, before, after));
    }

    [Fact]
    public void The_fingerprint_follows_the_files_not_the_folder()
    {
        var root = _folder.Path;
        var kit = Path.Combine(root, "Hobby Tools", "Kit");
        Directory.CreateDirectory(Path.Combine(kit, "Arms"));
        File.WriteAllBytes(Path.Combine(kit, "torso.stl"), new byte[100]);
        File.WriteAllBytes(Path.Combine(kit, "Arms", "arm left.stl"), new byte[50]);
        var first = Assert.Single(new LibraryScanner(LibraryLayout.Default()).Scan(new[] { root }).Models);
        var elsewhere = Path.Combine(root, "Hobby Tools", "Kit moved");
        Directory.Move(kit, elsewhere);
        var moved = Assert.Single(new LibraryScanner(LibraryLayout.Default()).Scan(new[] { root }).Models);

        Assert.NotEqual(first.Id, moved.Id);
        Assert.Equal(ModelMoves.Fingerprint(first), ModelMoves.Fingerprint(moved));
        File.WriteAllBytes(Path.Combine(elsewhere, "torso.stl"), new byte[101]);
        var changed = Assert.Single(new LibraryScanner(LibraryLayout.Default()).Scan(new[] { root }).Models);
        Assert.NotEqual(ModelMoves.Fingerprint(first), ModelMoves.Fingerprint(changed));
    }

    [Fact]
    public void Fingerprints_survive_a_save_and_a_bad_file_reads_as_none()
    {
        var file = Path.Combine(_folder.Path, "known-models.json");
        Assert.Empty(ModelMoves.Load(file));
        ModelMoves.Save(file, Scan(("A/Kit", "k")));
        Assert.Equal("k", ModelMoves.Load(file)["A/Kit"]);
        File.WriteAllText(file, "{ not json");
        Assert.Empty(ModelMoves.Load(file));
    }

    [Fact]
    public void Everything_saved_under_the_old_id_follows_the_move()
    {
        const string from = "Space Marines/Universal/Models/Primaris Builder";
        const string to = "Space Marines/Universal/Kits/Primaris Builder";
        using var store = new KitbashStore(Path.Combine(_folder.Path, "kitbash.db"));
        var build = new Build { Name = "RG", ModelId = from, IsPreset = true };
        store.SaveBuild(build);
        store.SetModelStatus(from, CollectionStatus.Built);
        store.LinkModel(from, "cat", "sheet");
        var list = new ArmyList { Name = "x", CatalogueId = "cat", CatalogueName = "Cat" };
        list.Units.Add(new ListUnit { DatasheetId = "sheet", Name = "Unit", ModelId = from });
        store.SaveArmyList(list);

        Assert.Contains(from, store.SavedModelIds());
        var changed = store.RemapModelIds(new Dictionary<string, string> { [from] = to });

        Assert.True(changed >= 4, $"changed {changed}");
        Assert.Equal(to, store.GetBuild(build.Id)!.ModelId);
        Assert.Equal(build.Id, store.GetPreset(to)!.Id);
        Assert.Equal(CollectionStatus.Built, store.ModelStatuses()[to]);
        Assert.False(store.ModelStatuses().ContainsKey(from));
        Assert.Equal("sheet", store.DatasheetForModel(to, "cat"));
        Assert.Equal(to, store.GetArmyList(list.Id)!.Units.Single().ModelId);
        Assert.DoesNotContain(from, store.SavedModelIds());
    }

    [Fact]
    public void What_the_new_id_already_has_is_kept()
    {
        const string from = "A/Old/Kit";
        const string to = "A/New/Kit";
        using var store = new KitbashStore(Path.Combine(_folder.Path, "kitbash.db"));
        var oldPreset = new Build { Name = "old", ModelId = from, IsPreset = true };
        var newPreset = new Build { Name = "new", ModelId = to, IsPreset = true };
        store.SaveBuild(oldPreset);
        store.SaveBuild(newPreset);
        store.SetModelStatus(from, CollectionStatus.Planned);
        store.SetModelStatus(to, CollectionStatus.Painted);

        store.RemapModelIds(new Dictionary<string, string> { [from] = to });

        Assert.Equal(newPreset.Id, store.GetPreset(to)!.Id);
        Assert.False(store.GetBuild(oldPreset.Id)!.IsPreset);
        Assert.Equal(to, store.GetBuild(oldPreset.Id)!.ModelId);
        Assert.Equal(CollectionStatus.Painted, store.ModelStatuses()[to]);
        Assert.Single(store.ModelStatuses());
        // the leftover row that gave way still counts as a change, so the move is reported
        store.SetModelStatus(from, CollectionStatus.Planned);
        Assert.Equal(1, store.RemapModelIds(new Dictionary<string, string> { [from] = to }));
        Assert.Equal(0, store.RemapModelIds(new Dictionary<string, string>()));
    }
}
