# Library conventions

GrimPlanner reads meaning from your folder names. This page describes how, and how to change the rules
without moving a single file.

## Terms

- **Library root**: a folder you add in Settings, e.g. `C:\Users\you\Documents\Prints\warhammer`.
- **Model**: one folder (or one loose file) that holds a kit, a character variant or a set of bits.
- **Part** (bit): a printable piece inside a model. Files that are versions of the same piece form one part.
- **Tags**: values taken from the path: `section`, `faction`, `chapter`, `category`, `character`, `variant`, `scale`.

## The built-in layout

The rules live in [`src/GrimPlanner.Core/Library/default-layout.json`](../src/GrimPlanner.Core/Library/default-layout.json).
They are tried from top to bottom; the first one that fits a path wins.

| Path below the root | Section | Example |
|---|---|---|
| `{faction}/{chapter}/Named Characters/{character}/{variant}` | named | `Space Marines/Raven Guard/Named Characters/Corvan Vael/Neo` |
| `{faction}/Universal/{category}/{model}` | universal | `Space Marines/Universal/Weapons & Shields/Chainaxes` |
| `Space Marines/{chapter}/{category}/{model}` | chapter | `Space Marines/Raven Guard/Heads/Steel Helmets` |
| `Space Marines/{chapter}/{model}` | chapter | `Space Marines/Ultramarines/Veteran Sergeant v1.1` |
| `Hobby Tools/{model}` | tools | `Hobby Tools/Paint Rack.3mf` |
| `{faction}/{model}` | faction | `Adeptus Custodes/Warden_builder` |

`{category}` only matches names from the lists in the same file (`chapterCategory`, `universalCategory`),
so `Raven Guard/Weapons` is a category while `Ultramarines/Veteran Sergeant v1.1` is a model. Chapter
categories are only read under `Space Marines`, so a kit of another faction can have its own `Heads/` or
`Weapons/` subfolders without being split up.

### Scale folders

Epic-scale (6 mm) models sit in a folder of their own above the faction: `Epic 6mm/Tyranids/Carnifex`.
Such a folder is not a faction. The model is `Carnifex` of the faction `Tyranids`, in the faction section like
any other Tyranid, and gets the tag `scale` = `epic`. Models outside a scale folder get no `scale` tag (normal
28-32 mm). The folder names come from `"scales"` in the layout file, matched in any case:

```json
"scales": {
  "epic": [ "Epic 6mm", "Epic", "Legions Imperialis", "Adeptus Titanicus", "Titanicus" ]
}
```

A scale folder may stand where a rule's faction folder starts: before `{faction}`, or before the literal folder
that names the rule's fixed faction (`Epic/Space Marines/Ultramarines/Rhino`). Rules without a faction
(`Hobby Tools/{model}`) take no scale folder.

A folder is a **model** when a rule fits it and nothing below it fits a deeper rule. Everything inside a
model folder, at any depth, belongs to that model. Model files outside every model (loose STLs in a
category folder that no rule describes) show up under **Unsorted**, one entry per folder.

## Parts and versions

Inside a model, files that differ only by version words are one part:

| Version | Recognised by |
|---|---|
| Supported | `supported`, `sup`, `presupported`, `PRS`, `PS`, `PRES` in the file name (`PRES_DA_shoulder_1.stl`), or a folder such as `Pre-supported files`, `Supported Parts`. Any word starting with `presup` counts, so the misspellings `Presuport`, `PRESUPORT` and `presupports` do too |
| Plain | everything else; `unsupported`, `unsup` and `Non-supported` folders or names mark the plain version and join it with its supported sibling. `no`/`non` before a supported word negates it: `Alts no presupports` holds plain files |
| Headless | `headless` or `Hless` in the file name |
| Rescaled | a copy at another size: `scaled`, `rescaled`, `reduced` or `resized` as the last word of the file name (not `Scaled Cloak`, nor a name of that word alone, `Resized.stl`), a percentage (`80%`, `80percent`) in it, or a folder with a size in it (`100%`, `Original 100%`, `Heads 80%`; the size words drop out, so `Heads 80%/helmet` joins `Heads/helmet`). It is a version only when a file of the same name exists without the mark; alone it is the part itself (`Legs_1A_RESIZED.stl`, `EPIC_CARNIFEX_REDUCED.stl`) |

A **version folder** names nothing but a version (`Presuport`, `Supported`, `Pre-supported STLs`, `Non-supported STLs`,
`100%`). It drops out of the part's name, so its files join the files of the same name next to it, and it is never a
loadout. A supported folder with more words (`PRESUPPORT free`, `PRESUPORT Angels HELMETS-HEADS`) first looks for
the plain file under those words (`Angels HELMETS-HEADS/...`) and otherwise beside the folder (`PRESUPPORT free/PRES_torso.stl`
joins `torso.stl`). A supported file without a plain partner stays a part of its own, shown in its supported version.

Slicer files (`.lys`, `.chitubox`, `.ctb`, ...) and documents are kept as attachments of the model,
pictures (`.jpg`, `.png`) are used as its thumbnail.

The part type (head, arm, weapon, pauldron, ...) is guessed from the file name and, if that says nothing,
from the folders inside the model, then from the model's name (`bases-all-sizes` → base). The model's name
counts only when the head of its name names the type: the head ends at the first preposition (`with`, `for`,
`of`, `on`, ...), and bracketed creator names, numbers and packing words (`pack`, `set`, `all sizes`) at its end are
skipped. Its last word decides, or else a plural type word in it. So `Shoulder pads`, `Heads 2`, `Set of heads` and
`Gravis Heads (marta_PunkGirl)` type their files, while `Angry Dinosaur with Guns` (a dinosaur) and
`Gun Shaker Bottle` (a bottle) do not. Bike words count only in a file's own name, not in its folders or the model's name. A category that
names one kind of part (`Heads`, `Pauldrons`) decides for files whose names only say other, decoration or
shield, so `RG Beaky prime era/RGhead/h-plain-top1-skull1.stl` in `Heads` is a head. The "RG" that RGandALL
glues to words (`RGhead`) is read as the word. Arms that hold weapons stay arms; the weapon words become keywords.
A lone "pack" in a file name (`mk6 pack`, `comms pack`) is a backpack when nothing else names a type: not the rest
of the name (`pack banner` is a banner), the folders, the model or the category.

Some words worth knowing: `shin` is legs; `hunter killer`, `missile`, `multimelta`, `combiplasma` and the Tyranid
guns (`fleshborer`, `devourer`, `spikerifle`, ...) are weapons, and so is a `handless` piece that nothing else types
(a weapon without the hand that holds it; `Torso_handless` stays a body); `bike`, `jet bike` and `jetbike` in a file
name are vehicle parts, though a body-part word wins (`Jet_bike_Helm` is a head, `Jet_bike_R_Arm` an arm).

Complete figures:

- A folder inside the model called `Whole`, `Assembled` or `Complete` holds the assembled figure: its files are
  full models, whatever their names (except a base), and the folder is offered as a loadout.
- A file whose name, folders, model and category give no type, and that is at least twice the size of every figure
  part (head, body, legs, arm, weapon, backpack, pauldron) whose own name gives its type, is a full model: the
  dinosaur's `1.stl` .. `8.stl` (23-27 MB) next to `fleshborer2.stl` (8 MB) and `torso2.stl`. Bases and vehicle parts
  are no yardstick, and without a named figure part the rule does not apply. Nor does it in a model with a part
  whose own name says vehicle: next to `AB_Bike_r` and its rider, `Build Plates/Sidecar_And_HB.stl` is no figure.
- The only file of a model is a full model when nothing gives it a type (`Tyranids/Term SpaceBug/Term_SpaceBug.stl`).

Models in the tools section (`Hobby Tools`) are not miniatures: their files get no part type and are never full models.
Files listed under Unsorted get part types as usual; only the two size rules above (twice the size, only file) skip them.

## Your own layout

Create `layout.json` in the app's data folder and GrimPlanner uses it instead of the built-in rules:

| OS | Data folder |
|---|---|
| Windows | `%APPDATA%\GrimPlanner` |
| Linux | `~/.local/share/GrimPlanner` |
| macOS | `~/Library/Application Support/GrimPlanner` |

Start from a copy of `default-layout.json`; leave out `"scales"` if you have no scale folders. Example for a library sorted as `Minis/<faction>/<model>`:

```json
{
  "rules": [
    { "pattern": "Minis/{faction}/{model}", "tags": { "section": "faction" } }
  ]
}
```

Pattern segments are literal names, `{tag}` captures, or `{tag:listName}` captures limited to a list in
`"lists"`. Fixed values in `"tags"` are added to every model the rule matches. Press **Rescan** after
editing. A broken file is ignored (the built-in rules are used) and the reason is shown in the status bar.
