using GrimPlanner.Core.Text;

namespace GrimPlanner.Core.Library;

/// <summary>
/// Guesses a part's type from its file name and the folders between the model root and the file.
/// Rules are keyword lists checked in priority order: a file called "left arm with knife" is an
/// arm (with the keyword "knife"), not a weapon, because arms carry weapons in most kits.
/// </summary>
public static class PartClassifier
{
    private static readonly (PartType Type, string[] Words)[] Priority =
    {
        (PartType.FullModel, new[] { "complete", "assembled", "whole", "fullmodel", "miniature" }),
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

    public static (PartType Type, IReadOnlyList<string> Keywords) Classify(string fileName, string subFolder)
    {
        var nameTokens = TextTokens.Split(Path.GetFileNameWithoutExtension(fileName));
        var folderTokens = TextTokens.Split(subFolder);
        var weapons = nameTokens.Concat(folderTokens).Where(WeaponWords.Contains).Distinct().ToList();

        // The file name decides first; the folders inside the model only break ties.
        var type = Decide(nameTokens, weapons.Count > 0 && nameTokens.Any(WeaponWords.Contains));
        if (type == PartType.Other)
        {
            type = Decide(folderTokens, weapons.Count > 0);
        }
        return (type, weapons);
    }

    private static PartType Decide(IReadOnlyCollection<string> tokens, bool hasWeaponWord)
    {
        if (tokens.Count == 0)
        {
            return PartType.Other;
        }
        var set = new HashSet<string>(tokens);
        // "jump pack" / "power pack" are two tokens
        if (set.Contains("pack") && (set.Contains("jump") || set.Contains("power") || set.Contains("back")))
        {
            set.Add("backpack");
        }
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

    // "storm", "power" and "combi" alone ("storm shield", "power pack") don't make something a weapon
    private static bool OnlyGenericWeaponWords(HashSet<string> tokens) =>
        tokens.Where(WeaponWords.Contains).All(t => t is "storm" or "power" or "combi");
}
