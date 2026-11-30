using System.Text.RegularExpressions;
using GrimPlanner.Core.Text;

namespace GrimPlanner.Core.Library;

/// <summary>
/// Guesses a part's type from its file name, the folders between the model root and the file, the
/// model's name and its library category.
/// Rules are keyword lists checked in priority order: a file called "left arm with knife" is an
/// arm (with the keyword "knife"), not a weapon, because arms carry weapons in most kits.
/// </summary>
public static class PartClassifier
{
    private static readonly (PartType Type, string[] Words)[] Priority =
    {
        (PartType.FullModel, new[] { "complete", "assembled", "fullmodel", "miniature" }),
        (PartType.Head, new[] { "head", "heads", "helmet", "helmets", "helm", "beaky", "beakies", "beakie", "mask", "face" }),
        (PartType.Backpack, new[] { "backpack", "backpacks", "jumppack", "jetpack", "powerpack" }),
        (PartType.Pauldron, new[] { "pauldron", "pauldrons", "pad", "pads", "shoulder", "shoulders" }),
        (PartType.Shield, new[] { "shield", "shields" }),
        (PartType.Arm, new[] { "arm", "arms", "hand", "hands", "fist", "gauntlet" }),
        (PartType.Weapon, Array.Empty<string>()),
        (PartType.Body, new[] { "torso", "torsos", "body", "bodies", "chest", "trunk", "breastplate", "carapace" }),
        (PartType.Legs, new[] { "leg", "legs", "foot", "feet", "greaves", "hip", "hips", "waist", "shin", "shins" }),
        (PartType.Base, new[] { "base", "bases", "plinth", "topper", "toppers" }),
        (PartType.Decoration, new[] { "icon", "icons", "banner", "standard", "seal", "seals", "purity", "deco", "decoration", "cape", "capes", "cloak", "skull", "skulls", "cable", "cables", "oath", "scroll", "plume", "plumes", "aquila", "pipe", "pipes", "exhaust" }),
        (PartType.Vehicle, new[] { "hull", "door", "doors", "track", "tracks", "turret", "sponson", "chassis", "hatch", "rhino", "dreadnought", "jetbike", "jetbikes", "bike", "bikes" }),
    };

    /// <summary>Weapon words; a part whose name contains one is a weapon unless a higher rule matched.</summary>
    public static readonly IReadOnlySet<string> WeaponWords = new HashSet<string>(StringComparer.Ordinal)
    {
        "bolter", "bolters", "boltgun", "bolt", "sword", "swords", "chainsword", "axe", "axes", "chainaxe", "chainaxes",
        "hammer", "hammers", "thunderhammer", "mace", "maces", "claw", "claws", "spear", "spears", "halberd", "halberds",
        "polearm", "polearms", "glaive", "gun", "guns", "pistol", "pistols", "rifle", "rifles", "carbine", "carbines",
        "cannon", "cannons", "launcher", "launchers", "melta", "plasma", "flamer", "flamers", "knife", "knives",
        "dagger", "daggers", "blade", "blades", "sabre", "sabres", "cutlass", "sickle", "staff", "stave", "lance",
        "needler", "needlers", "shotgun", "shotguns", "grenade", "grenades", "bomb", "bombs", "charge", "weapon",
        "weapons", "falchion", "talon", "talons", "scythe", "flail", "lascannon", "autocannon", "volkite", "graviton",
        "missile", "missiles", "turbolaser", "laser", "lasgun", "megabolter", "combi", "storm", "power",
        "hunterkiller", "multimelta", "multimeltas", "combiplasma", "combimelta", "combiflamer", "combibolter",
        "stormbolter", "heavybolter", "fleshborer", "fleshborers", "devourer", "devourers", "deathspitter",
        "deathspitters", "spinefist", "spinefists", "spikerifle", "spikerifles", "bonesword", "boneswords", "strangler",
    };

    /// <summary>Two-word names read as one word: "hunter killer" is a missile, "jet bike" a vehicle.</summary>
    private static readonly Dictionary<(string, string), string> Compounds = new()
    {
        [("hunter", "killer")] = "hunterkiller",
        [("jet", "bike")] = "jetbike",
        [("jet", "bikes")] = "jetbikes",
    };

    /// <summary>
    /// Vehicle words that only count in the file's own name: in "Soukhounou Bike Collected" the folder
    /// holds the rider's land mine and studs, not bike parts.
    /// </summary>
    private static readonly HashSet<string> OwnNameOnlyWords = new(StringComparer.Ordinal) { "bike", "bikes", "jetbike", "jetbikes" };

    /// <summary>Words that make "pack" a backpack: "jump pack", "power pack", "back pack".</summary>
    private static readonly HashSet<string> BackpackPackWords = new(StringComparer.Ordinal) { "jump", "power", "back" };

    /// <summary>Folders inside a model that hold the assembled figure ("Malum-Caedo-v1.1/Whole").</summary>
    private static readonly HashSet<string> WholeFigureFolders = new(StringComparer.OrdinalIgnoreCase) { "whole", "assembled", "complete" };

    /// <summary>Bracketed asides in a model name, usually the creator: "Gravis Heads (marta_PunkGirl)".</summary>
    private static readonly Regex Brackets = new(@"\([^)]*\)|\[[^\]]*\]|\{[^}]*\}", RegexOptions.CultureInvariant);

    /// <summary>Words that end a model name's head phrase: "Dinosaur with Guns" is a dinosaur.</summary>
    private static readonly HashSet<string> Prepositions = new(StringComparer.Ordinal)
        { "with", "without", "for", "of", "on", "in", "by", "from", "to", "vs" };

    /// <summary>
    /// Words that say how a model is packed, not what it is; skipped at the end of a name
    /// ("Helmet Pack", "RG Accessories Set", "bases-all-sizes") and before "of" ("Set of heads").
    /// </summary>
    private static readonly HashSet<string> PackingWords = new(StringComparer.Ordinal)
    {
        "set", "sets", "pack", "packs", "kit", "kits", "bits", "bit", "collection", "bundle", "lot", "box", "vol", "volume",
        "part", "parts", "all", "size", "sizes", "various", "misc", "assorted", "free", "stl", "stls", "files",
        "update", "upd", "fixed", "fix", "final", "new", "alt", "alts", "version", "ver", "v", "upgrade", "upgrades",
    };

    /// <summary>Every word the rules above know, for un-gluing prefixed tokens.</summary>
    private static readonly HashSet<string> KnownWords = new(Priority.SelectMany(p => p.Words).Concat(WeaponWords), StringComparer.Ordinal);

    /// <summary>Results a category hint may replace: unknown, or types a stray word easily causes.</summary>
    private static readonly HashSet<PartType> WeakTypes = new() { PartType.Other, PartType.Decoration, PartType.Shield };

    /// <summary>
    /// Guesses the type from, in order, the file name, the folders inside the model, the model's
    /// name and the library category the model sits in. Each step only fills a result that is still
    /// Other, except the category, which also replaces a weak result (a helmet called "skull" in
    /// "Heads" is a head). The model name and the category only count when their words point at
    /// exactly one type: "wolf-head-power-pack" says head and backpack, so it says nothing. The model
    /// name also has to end in that type ("Heads 2", not "Dinosaur with Guns"), see <see cref="HeadType"/>.
    /// A Base category is never a hint: "Bases &amp; Bits" also holds seals, feathers and keys.
    /// A folder called "Whole", "Assembled" or "Complete" holds the assembled figure, whatever its
    /// files are called, except its base. Bike words only count in the file's own name. A "handless"
    /// piece that nothing else types is a weapon without its hand. Hobby tools (section "tools") are
    /// no miniature parts: always Other.
    /// </summary>
    public static (PartType Type, IReadOnlyList<string> Keywords) Classify(string fileName, string subFolder, string modelName = "", string category = "", string section = "")
    {
        if (section == Sections.Tools)
        {
            return (PartType.Other, Array.Empty<string>());
        }
        var nameTokens = Words(Path.GetFileNameWithoutExtension(fileName));
        var folderTokens = Words(subFolder).Where(t => !OwnNameOnlyWords.Contains(t)).ToList();
        var weapons = nameTokens.Concat(folderTokens).Where(WeaponWords.Contains).Distinct().ToList();

        // The file name decides first; the folders inside the model only break ties.
        var type = Decide(nameTokens, weapons.Count > 0 && nameTokens.Any(WeaponWords.Contains));
        if (type != PartType.Base && subFolder.Split('/').Any(f => WholeFigureFolders.Contains(f.Trim())))
        {
            return (PartType.FullModel, weapons);
        }
        if (type == PartType.Other)
        {
            type = Decide(folderTokens, weapons.Count > 0);
        }
        if (type == PartType.Other && OnlyType(modelName) is { } modelType && HeadType(modelName) == modelType)
        {
            type = modelType;
        }
        if (OnlyType(category) is { } hint && hint != PartType.Base && WeakTypes.Contains(type))
        {
            type = hint;
        }
        // "The Teeth of Terra - Handless": a held item without the hand, when nothing else named a type
        if (type == PartType.Other && nameTokens.Contains("handless"))
        {
            type = PartType.Weapon;
        }
        // last of all, a lone "pack" in the file name is a backpack ("mk6 pack", "neo kill pack", "nun_pack1":
        // all 40 in the test library), but only when nothing else spoke: not the name ("pack banner" is a
        // banner), not the folders, the model or the category. A folder called "Bonus pack" is a bundle.
        if (type == PartType.Other && (nameTokens.Contains("pack") || nameTokens.Contains("packs")))
        {
            type = PartType.Backpack;
        }
        return (type, weapons);
    }

    /// <summary>The one type a name's words point at, or null when they point at none or several.</summary>
    private static PartType? OnlyType(string text)
    {
        var set = WithPackWords(Words(text).Where(t => !OwnNameOnlyWords.Contains(t)));
        if (set.Count == 0)
        {
            return null;
        }
        var types = Priority
            .Where(p => p.Type == PartType.Weapon ? set.Any(WeaponWords.Contains) && !OnlyGenericWeaponWords(set) : p.Words.Any(set.Contains))
            .Select(p => p.Type)
            .ToList();
        return types.Count == 1 ? types[0] : null;
    }

    /// <summary>
    /// The type a model name's head phrase names, or null. The head phrase ends at the first
    /// preposition ("Angry Dinosaur with Guns" → "Angry Dinosaur"); bracketed asides, numbers, single
    /// letters and packing words ("pack", "set", "all sizes") at its end are skipped. "Set of heads"
    /// reads the phrase after "of". "Jump pack" and "power pack" are backpacks. The type is the one
    /// of the phrase's last word, else of its plural type words ("purity-seals-brexit"). So
    /// "Shoulder pads", "Heads 2" and "Gravis Heads (marta_PunkGirl)" name a type, while
    /// "Gun Shaker Bottle" names a bottle.
    /// </summary>
    internal static PartType? HeadType(string modelName)
    {
        var tokens = Words(Brackets.Replace(modelName, " ")).Where(t => !OwnNameOnlyWords.Contains(t)).ToList();
        var cut = tokens.FindIndex(Prepositions.Contains);
        var head = cut < 0 ? tokens : tokens.Take(cut).ToList();
        if (cut >= 0 && tokens[cut] == "of" && Trimmed(head).All(PackingWords.Contains))
        {
            // "Set of heads", "Box of bits": the packing word is the head, the contents say what it is
            var rest = tokens.Skip(cut + 1).ToList();
            var next = rest.FindIndex(Prepositions.Contains);
            head = next < 0 ? rest : rest.Take(next).ToList();
        }
        head = Trimmed(head);
        if (head.Count == 0)
        {
            return null;
        }
        var last = TypeOf(head[^1]);
        if (last != PartType.Other)
        {
            return last;
        }
        // a plural names what a set holds even with a label after it ("purity-seals-brexit"); English
        // uses the singular for a word that only describes the next one ("Gun Shaker Bottle")
        var plurals = head.Where(IsPlural).Select(TypeOf).Where(t => t != PartType.Other).Distinct().ToList();
        return plurals.Count == 1 ? plurals[0] : null;

        static PartType TypeOf(string token) => Decide(new[] { token }, WeaponWords.Contains(token));

        static bool IsPlural(string token) =>
            token.Length > 3 && token.EndsWith('s') && (KnownWords.Contains(token[..^1]) || (token.EndsWith("ies", StringComparison.Ordinal) && KnownWords.Contains(token[..^3] + "y")));

        static List<string> Trimmed(List<string> phrase)
        {
            var end = phrase.Count;
            while (end > 0)
            {
                var token = phrase[end - 1];
                if (token is "pack" or "packs" && end > 1 && BackpackPackWords.Contains(phrase[end - 2]))
                {
                    return phrase.Take(end - 2).Append("backpack").ToList();
                }
                if (token.Length == 1 || token.All(char.IsDigit) || PackingWords.Contains(token))
                {
                    end--;
                    continue;
                }
                break;
            }
            return phrase.Take(end).ToList();
        }
    }

    /// <summary>
    /// Name tokens with RGandALL's glued prefix taken off: "RGhead" is one token, "rghead", that
    /// means "head". Only "rg", and only when the rest is a known word and the whole is not.
    /// Two-word names ("hunter killer", "jet bike") are joined into one token.
    /// </summary>
    private static List<string> Words(string text)
    {
        var tokens = TextTokens.Split(text)
            .Select(t => t.Length > 2 && t.StartsWith("rg", StringComparison.Ordinal) && !KnownWords.Contains(t) && KnownWords.Contains(t[2..]) ? t[2..] : t)
            .ToList();
        for (var i = tokens.Count - 2; i >= 0; i--)
        {
            if (Compounds.TryGetValue((tokens[i], tokens[i + 1]), out var joined))
            {
                tokens[i] = joined;
                tokens.RemoveAt(i + 1);
            }
        }
        return tokens;
    }

    private static PartType Decide(IReadOnlyCollection<string> tokens, bool hasWeaponWord)
    {
        if (tokens.Count == 0)
        {
            return PartType.Other;
        }
        var set = WithPackWords(tokens);
        foreach (var (type, words) in Priority)
        {
            if (type == PartType.Weapon)
            {
                if (hasWeaponWord && !OnlyGenericWeaponWords(set))
                {
                    return PartType.Weapon;
                }
                continue;
            }
            if (words.Any(set.Contains))
            {
                return type;
            }
        }
        return PartType.Other;
    }

    private static HashSet<string> WithPackWords(IEnumerable<string> tokens)
    {
        var set = new HashSet<string>(tokens);
        // "jump pack" / "power pack" are two tokens
        if (set.Contains("pack") && set.Overlaps(BackpackPackWords))
        {
            set.Add("backpack");
        }
        return set;
    }

    // "storm", "power" and "combi" alone ("storm shield", "power pack") don't make something a weapon
    private static bool OnlyGenericWeaponWords(HashSet<string> tokens) =>
        tokens.Where(WeaponWords.Contains).All(t => t is "storm" or "power" or "combi");
}
