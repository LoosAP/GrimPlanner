using System.Text.Json;

namespace GrimPlanner.Core.Tests;

/// <summary>The app's UI strings live in app/i18n/*.json; every language must have every key.</summary>
public sealed class TranslationFileTests
{
    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "GrimPlanner.sln")))
        {
            dir = dir.Parent;
        }
        return dir?.FullName ?? throw new InvalidOperationException("repository root not found");
    }

    private static Dictionary<string, string> Load(string language) =>
        JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(Path.Combine(RepoRoot(), "app", "i18n", language + ".json")))!;

    [Fact]
    public void Hungarian_and_english_have_the_same_keys_and_no_empty_texts()
    {
        var english = Load("en");
        var hungarian = Load("hu");

        Assert.Empty(english.Keys.Except(hungarian.Keys));
        Assert.Empty(hungarian.Keys.Except(english.Keys));
        Assert.All(english.Concat(hungarian), pair => Assert.False(string.IsNullOrWhiteSpace(pair.Value), pair.Key));
    }

    [Fact]
    public void Every_part_type_has_a_label()
    {
        var english = Load("en");

        foreach (var type in Enum.GetNames<Library.PartType>())
        {
            Assert.True(english.ContainsKey("part." + type), $"missing part.{type}");
        }
        foreach (var kind in Enum.GetNames<Kitbash.SocketKind>())
        {
            Assert.True(english.ContainsKey("socket." + kind), $"missing socket.{kind}");
        }
    }
}
