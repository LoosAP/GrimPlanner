using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace GrimPlanner.Core.Library;

/// <summary>
/// Library models are known by their path inside the library, so re-sorting folders changes their
/// id: a preset, a collection status or a datasheet link saved under the old path would be lost.
/// A model counts as moved only when, between two scans, its id disappeared and a new id appeared
/// whose files are the same (names and sizes): a deleted model never hands its data to another
/// model that merely has the same name (two characters each have an "on Istvaan V" variant).
/// Measured on the real library re-sort of 2026-11-29: "Space Marines/Universal/Models/Primaris
/// Builder" became "Space Marines/Universal/Kits/Primaris Builder" with the same 40 files.
/// </summary>
public static class ModelMoves
{
    /// <summary>
    /// What a model's files look like, independent of where it lies: the file names and sizes,
    /// sorted and hashed.
    /// </summary>
    public static string Fingerprint(ModelEntry model)
    {
        var lines = model.Parts
            .SelectMany(p => p.Files)
            .Select(f => $"{Path.GetFileName(f.Path).ToLowerInvariant()}|{f.SizeBytes}")
            .Distinct(StringComparer.Ordinal)
            .OrderBy(l => l, StringComparer.Ordinal);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("\n", lines))));
    }

    /// <summary>The fingerprint of a model without part files: says nothing, never matched.</summary>
    private static readonly string Empty = Convert.ToHexString(SHA256.HashData(Array.Empty<byte>()));

    /// <summary>Id → fingerprint for every model of a catalog.</summary>
    public static Dictionary<string, string> Fingerprints(IEnumerable<ModelEntry> models) =>
        models.GroupBy(m => m.Id, StringComparer.Ordinal).ToDictionary(g => g.Key, g => Fingerprint(g.First()), StringComparer.Ordinal);

    /// <summary>
    /// Old id → new id for the saved ids that disappeared since the previous scan and match exactly
    /// one id that appeared since then with the same fingerprint. Ids compare exactly, as the store does.
    /// </summary>
    public static IReadOnlyDictionary<string, string> Find(IEnumerable<string> savedIds, IReadOnlyDictionary<string, string> previous, IReadOnlyDictionary<string, string> current)
    {
        var appeared = current.Where(kv => !previous.ContainsKey(kv.Key))
            .GroupBy(kv => kv.Value, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Select(kv => kv.Key).ToList(), StringComparer.Ordinal);
        var moves = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var id in savedIds.Distinct(StringComparer.Ordinal))
        {
            if (current.ContainsKey(id) || !previous.TryGetValue(id, out var fingerprint) || fingerprint == Empty)
            {
                continue; // still there, or not seen in the last scan (deleted long ago: never guessed)
            }
            if (appeared.TryGetValue(fingerprint, out var candidates) && candidates.Count == 1)
            {
                moves[id] = candidates[0];
            }
        }
        return moves;
    }

    /// <summary>Reads the fingerprints saved after the previous scan; empty when there are none or the file is unreadable.</summary>
    public static Dictionary<string, string> Load(string file)
    {
        try
        {
            var read = File.Exists(file) ? JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(file)) : null;
            return read is null ? new Dictionary<string, string>(StringComparer.Ordinal) : new Dictionary<string, string>(read, StringComparer.Ordinal);
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            return new Dictionary<string, string>(StringComparer.Ordinal);
        }
    }

    /// <summary>Saves the fingerprints of this scan for the next one (written to a temporary file first).</summary>
    public static void Save(string file, IReadOnlyDictionary<string, string> fingerprints)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var temporary = file + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(fingerprints));
        File.Move(temporary, file, overwrite: true);
    }
}
