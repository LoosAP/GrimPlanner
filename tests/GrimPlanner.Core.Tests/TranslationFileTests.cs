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
        foreach (var role in Enum.GetNames<Painting.RegionRole>())
        {
            Assert.True(english.ContainsKey("role." + role), $"missing role.{role}");
        }
        foreach (var status in Enum.GetNames<Collection.CollectionStatus>())
        {
            Assert.True(english.ContainsKey("collection." + status), $"missing collection.{status}");
        }
        foreach (var next in new[] { "model", "print", "build", "paint" })
        {
            Assert.True(english.ContainsKey("collection.next." + next), $"missing collection.next.{next}");
        }
    }

    /// <summary>The game data dialog builds "army.credit." + key for every game but 40k (which uses "army.credit").</summary>
    [Fact]
    public void Every_game_has_a_credit_text_in_every_language()
    {
        foreach (var language in new[] { "en", "hu" })
        {
            var texts = Load(language);
            Assert.True(texts.ContainsKey("army.credit"), $"{language}: missing army.credit");
            foreach (var system in Army.GameSystems.All.Where(s => s != Army.GameSystems.Warhammer40k))
            {
                Assert.True(texts.ContainsKey("army.credit." + system.Key), $"{language}: missing army.credit.{system.Key}");
            }
        }
    }

    /// <summary>Every literal key the app looks up (Localization.T("...")) has a text.</summary>
    [Fact]
    public void Every_key_used_in_the_app_exists()
    {
        var english = Load("en");
        var scripts = Path.Combine(RepoRoot(), "app", "scripts");
        var literal = new System.Text.RegularExpressions.Regex("""Localization\.T\("([a-z0-9_.]+)"[,)]""");
        var missing = Directory.EnumerateFiles(scripts, "*.cs", SearchOption.AllDirectories)
            .SelectMany(file => literal.Matches(File.ReadAllText(file)).Select(m => (File: Path.GetFileName(file), Key: m.Groups[1].Value)))
            .Where(use => !english.ContainsKey(use.Key))
            .Select(use => $"{use.File}: {use.Key}")
            .Distinct()
            .ToList();

        Assert.Empty(missing);

        // warning codes of army list checks
        foreach (var code in new[] { "over_limit", "unknown_unit", "size", "too_many", "too_few", "loadout_extra", "loadout_missing" })
        {
            Assert.True(english.ContainsKey("army.warn." + code), $"missing army.warn.{code}");
        }
        var armySource = File.ReadAllText(Path.Combine(RepoRoot(), "src", "GrimPlanner.Core", "Army", "ArmyList.cs"));
        foreach (System.Text.RegularExpressions.Match code in new System.Text.RegularExpressions.Regex("new ListWarning\\([^,]+, \"([a-z_]+)\"").Matches(armySource))
        {
            Assert.True(english.ContainsKey("army.warn." + code.Groups[1].Value), $"missing army.warn.{code.Groups[1].Value}");
        }

        // keys built from an enum name in the app: paint tools
        var tools = new System.Text.RegularExpressions.Regex(@"enum PaintTool\s*\{([^}]*)\}").Match(File.ReadAllText(Path.Combine(scripts, "Painting", "PaintPanel.cs")));
        Assert.True(tools.Success);
        foreach (var tool in tools.Groups[1].Value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            Assert.True(english.ContainsKey("paint.tool." + tool), $"missing paint.tool.{tool}");
        }
    }
}
