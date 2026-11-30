# Library conventions

GrimPlanner reads meaning from your folder names. This page describes how, and how to change the rules
without moving a single file.

## Terms

- **Library root**: a folder you add in Settings, e.g. `C:\Users\you\Documents\Prints\warhammer`.
- **Model**: one folder (or one loose file) that holds a kit, a character variant or a set of bits.
- **Part** (bit): a printable piece inside a model. Files that are versions of the same piece form one part.
- **Tags**: values taken from the path: `section`, `faction`, `chapter`, `category`, `character`, `variant`.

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

A folder is a **model** when a rule fits it and nothing below it fits a deeper rule. Everything inside a
model folder, at any depth, belongs to that model. Model files outside every model (loose STLs in a
category folder that no rule describes) show up under **Unsorted**, one entry per folder.

## Parts and versions

Inside a model, files that differ only by version words are one part:

| Version | Recognised by |
|---|---|
| Supported | `supported`, `sup`, `presupported`, `PRS`, `PS` in the file name, or a folder such as `Pre-supported files`, `Supported Parts` |
| Plain | everything else; `unsupported`, `unsup` and `Non-supported` folders or names mark the plain version and join it with its supported sibling |
| Headless | `headless` or `Hless` in the file name |

Slicer files (`.lys`, `.chitubox`, `.ctb`, ...) and documents are kept as attachments of the model,
pictures (`.jpg`, `.png`) are used as its thumbnail.

The part type (head, arm, weapon, pauldron, ...) is guessed from the file name and, if that says nothing,
from the folders inside the model, then from the model's name (`bases-all-sizes` → base). A category that
names one kind of part (`Heads`, `Pauldrons`) decides for files whose names only say other, decoration or
shield, so `RG Beaky prime era/RGhead/h-plain-top1-skull1.stl` in `Heads` is a head. The "RG" that RGandALL
glues to words (`RGhead`) is read as the word. Arms that hold weapons stay arms; the weapon words become keywords.
A lone "pack" in a file name (`mk6 pack`, `comms pack`) is a backpack when nothing else names a type: not the rest
of the name (`pack banner` is a banner), the folders, the model or the category.

## Your own layout

Create `layout.json` in the app's data folder and GrimPlanner uses it instead of the built-in rules:

| OS | Data folder |
|---|---|
| Windows | `%APPDATA%\GrimPlanner` |
| Linux | `~/.local/share/GrimPlanner` |
| macOS | `~/Library/Application Support/GrimPlanner` |

Start from a copy of `default-layout.json`. Example for a library sorted as `Minis/<faction>/<model>`:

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
