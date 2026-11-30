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
        (PartType.Legs, new[] { "leg", "legs", "foot", "feet", "greaves", "hip", "hips", "waist" }),
        (PartType.Base, new[] { "base", "bases", "plinth", "topper", "toppers" }),
        (PartType.Decoration, new[] { "icon", "icons", "banner", "standard", "seal", "seals", "purity", "deco", "decoration", "cape", "capes", "cloak", "skull", "skulls", "cable", "cables", "oath", "scroll", "plume", "plumes", "aquila", "pipe", "pipes", "exhaust" }),
        (PartType.Vehicle, new[] { "hull", "door", "doors", "track", "tracks", "turret", "sponson", "chassis", "hatch", "rhino", "dreadnought" }),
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
    /// exactly one type: "wolf-head-power-pack" says head and backpack, so it says nothing. A Base
    /// category is never a hint: "Bases &amp; Bits" also holds seals, feathers and keys.
    /// </summary>
    public static (PartType Type, IReadOnlyList<string> Keywords) Classify(string fileName, string subFolder, string modelName = "", string category = "")
    {
        var nameTokens = Words(Path.GetFileNameWithoutExtension(fileName));
        var folderTokens = Words(subFolder);
        var weapons = nameTokens.Concat(folderTokens).Where(WeaponWords.Contains).Distinct().ToList();

        // The file name decides first; the folders inside the model only break ties.
        var type = Decide(nameTokens, weapons.Count > 0 && nameTokens.Any(WeaponWords.Contains));
        if (type == PartType.Other)
        {
            type = Decide(folderTokens, weapons.Count > 0);
        }
        if (type == PartType.Other && OnlyType(modelName) is { } modelType)
        {
            type = modelType;
        }
        if (OnlyType(category) is { } hint && hint != PartType.Base && WeakTypes.Contains(type))
        {
            type = hint;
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
        var set = WithPackWords(Words(text));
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
    /// Name tokens with RGandALL's glued prefix taken off: "RGhead" is one token, "rghead", that
    /// means "head". Only "rg", and only when the rest is a known word and the whole is not.
    /// </summary>
    private static List<string> Words(string text) =>
        TextTokens.Split(text)
            .Select(t => t.Length > 2 && t.StartsWith("rg", StringComparison.Ordinal) && !KnownWords.Contains(t) && KnownWords.Contains(t[2..]) ? t[2..] : t)
            .ToList();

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
        if (set.Contains("pack") && (set.Contains("jump") || set.Contains("power") || set.Contains("back")))
        {
            set.Add("backpack");
        }
        return set;
    }

    // "storm", "power" and "combi" alone ("storm shield", "power pack") don't make something a weapon
    private static bool OnlyGenericWeaponWords(HashSet<string> tokens) =>
        tokens.Where(WeaponWords.Contains).All(t => t is "storm" or "power" or "combi");
}
