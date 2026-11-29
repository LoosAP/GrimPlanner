using System.Reflection;
using System.Text.Json;
using Godot;

namespace GrimPlanner.App.Services;

/// <summary>
/// Loads the UI strings (embedded i18n/*.json, key -> text) into Godot's TranslationServer.
/// Every visible string goes through <see cref="T"/> with a key, never a literal.
/// </summary>
public static class Localization
{
    public static readonly string[] Languages = { "en", "hu" };

    private static bool _loaded;

    public static void Use(string language)
    {
        if (!_loaded)
        {
            foreach (var code in Languages)
            {
                TranslationServer.AddTranslation(Load(code));
            }
            _loaded = true;
        }
        TranslationServer.SetLocale(Array.IndexOf(Languages, language) >= 0 ? language : "en");
    }

    public static string T(string key) => TranslationServer.Translate(key).ToString();

    public static string T(string key, params object[] args) => string.Format(T(key), args);

    private static Translation Load(string code)
    {
        var name = $"GrimPlanner.App.i18n.{code}.json";
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"missing translation resource {name}");
        var strings = JsonSerializer.Deserialize<Dictionary<string, string>>(stream) ?? new();
        var translation = new Translation { Locale = code };
        foreach (var (key, text) in strings)
        {
            translation.AddMessage(key, text);
        }
        return translation;
    }
}
