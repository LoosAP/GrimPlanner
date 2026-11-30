using System.Net.Http;
using GrimPlanner.Core.Army;

namespace GrimPlanner.App.Army;

/// <summary>
/// Downloads game data (a zip of BattleScribe .gst/.cat files) at the user's request and puts it in
/// the app's game data folder, in the folder of its game (<see cref="GameSystem.DataFolder"/>). Only
/// https, a size cap and a time limit; the zip is checked by <see cref="GameDataImport"/>. Nothing is
/// sent but the request itself.
/// </summary>
public static class GameDataService
{
    public const string ImportedFolder = "imported";

    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromMinutes(3) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("GrimPlanner");
        return client;
    }

    /// <summary>Downloads the zip at <paramref name="url"/> into <paramref name="target"/>; returns the number of data files.</summary>
    public static async Task<int> Download(string url, string target, CancellationToken cancel = default)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
        {
            throw new FormatException("game data can only be downloaded over https");
        }
        var temp = Path.Combine(Path.GetTempPath(), "grimplanner-gamedata-" + Guid.NewGuid().ToString("N") + ".zip");
        // HttpClient's timeout stops at the headers; the body gets a deadline of its own
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        deadline.CancelAfter(TimeSpan.FromMinutes(5));
        cancel = deadline.Token;
        try
        {
            using (var response = await Http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, cancel))
            {
                response.EnsureSuccessStatusCode();
                if (response.RequestMessage?.RequestUri is { } final && final.Scheme != Uri.UriSchemeHttps)
                {
                    throw new FormatException("the download was redirected away from https");
                }
                if (response.Content.Headers.ContentLength > GameDataImport.MaxArchiveBytes)
                {
                    throw new FormatException("the download is too large");
                }
                await using var source = await response.Content.ReadAsStreamAsync(cancel);
                await using var file = File.Create(temp);
                var buffer = new byte[81920];
                long total = 0;
                int read;
                while ((read = await source.ReadAsync(buffer, cancel)) > 0)
                {
                    total += read;
                    if (total > GameDataImport.MaxArchiveBytes)
                    {
                        throw new FormatException("the download is too large");
                    }
                    await file.WriteAsync(buffer.AsMemory(0, read), cancel);
                }
            }
            return await Task.Run(() =>
            {
                using var zip = File.OpenRead(temp);
                return GameDataImport.FromZip(zip, target);
            }, cancel);
        }
        finally
        {
            try
            {
                File.Delete(temp);
            }
            catch (IOException)
            {
            }
        }
    }

    /// <summary>
    /// Imports a folder or a zip the user picked. Each import has its own folder (named after the
    /// source), so importing a second game system keeps the first; importing the same source again
    /// replaces it.
    /// </summary>
    public static int Import(string path, string gameDataFolder)
    {
        var name = new string(Path.GetFileNameWithoutExtension(Path.TrimEndingDirectorySeparator(path)).Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' or ' ' ? c : '_').ToArray()).Trim();
        var target = Path.Combine(gameDataFolder, ImportedFolder, string.IsNullOrEmpty(name) ? "import" : name);
        if (Directory.Exists(path))
        {
            return GameDataImport.FromFolder(path, target);
        }
        if (new FileInfo(path).Length > GameDataImport.MaxArchiveBytes)
        {
            throw new FormatException("the archive is too large");
        }
        if (string.Equals(Path.GetExtension(path), ".zip", StringComparison.OrdinalIgnoreCase))
        {
            using var zip = File.OpenRead(path);
            return GameDataImport.FromZip(zip, target);
        }
        // a single .gst/.cat: import the folder it is in
        return GameDataImport.FromFolder(Path.GetDirectoryName(path)!, target);
    }

    /// <summary>The folder a game's data is downloaded to.</summary>
    public static string DownloadFolder(string gameDataFolder, GameSystem system) => Path.Combine(gameDataFolder, system.DataFolder);

    /// <summary>
    /// Every data file of every source: imported files first (so they win on equal ids), then each
    /// game's downloaded data.
    /// </summary>
    public static IReadOnlyList<GameDataFile> Files(string gameDataFolder)
    {
        var imported = Path.Combine(gameDataFolder, ImportedFolder);
        var folders = Directory.Exists(imported)
            ? Directory.GetDirectories(imported).Where(d => !Path.GetFileName(d).Contains(".new-") && !Path.GetFileName(d).Contains(".old-")).OrderBy(d => d, StringComparer.OrdinalIgnoreCase)
            : Enumerable.Empty<string>();
        return folders.Concat(GameSystems.All.Select(s => DownloadFolder(gameDataFolder, s)))
            .SelectMany(GameDataFiles.Scan)
            .GroupBy(f => (f.Id, f.IsGameSystem))
            .Select(g => g.First())
            .ToList();
    }
}
