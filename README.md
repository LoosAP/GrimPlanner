# GrimPlanner

A desktop app for people who print their own tabletop miniatures. Point it at your STL folders and it
turns them into a searchable library: every model and every bit, sorted by chapter, faction and part type,
with thumbnails and a 3D preview, lets you assemble kitbashed models from those bits, paint them
virtually in chapter colours and plan armies with points.

GrimPlanner never changes, moves or deletes your model files. It only reads them.

**Status:** early development, version 0.5 (library, search, 3D preview, assembly, painting, army planning, collection and extras). See the [roadmap](docs/roadmap.md).

## What it does today

- Reads one or more library folders and works out models, parts and versions from the folder structure
  (supported / unsupported / headless files become one part with versions).
- Sidebar by section: Named Characters (by character), chapters with their categories, universal parts,
  other factions, hobby tools.
- Search across models or single bits, filtered by part type (head, arm, weapon, pauldron, ...).
  Accents and case don't matter, and words match by their start: "raven sw" finds "Raven Swords".
- Thumbnails, rendered once and cached.
- 3D preview of STL, OBJ and 3MF files with orbit, pan and zoom; on weak machines it shows a lighter copy
  of the mesh.
- Builder: assemble a model from parts. Kits exported in their assembled pose come together on their own;
  for kits laid out for printing, GrimPlanner proposes sockets (neck, shoulders, hands, waist, back) from the
  flat cut faces, parts snap onto them, and you can turn, move and swap parts. Sockets and builds are saved;
  a named character's build can be its default preset.
- Export a build as one STL file, its parts laid out on plates or the build assembled, and share builds as
  `.grimunit` files.
- Painting: a build is painted automatically from its chapter's scheme (picked from the library folder),
  part by part and region by region. Fix a region's role once (armour, trim, lens, ...), fill regions or brush
  by hand, switch auto-paint off for single parts, put your own images on pauldrons as decals, and get a
  painting guide (base, shade, layer, highlight per role). Over 3,000 Citadel, Vallejo, The Army Painter and
  AK Interactive paints are built in, and you can add your own.
- Army planning: lists with points for any game system in BattleScribe's data format. The app downloads the
  community 40kdc-data export for Warhammer 40,000 (11th edition) when you ask, or imports `.gst`/`.cat`
  files you have (Horus Heresy, Kill Team, ...). Datasheets with stats, weapons and abilities; unit sizes and
  wargear; warnings, never blocks, for the points limit, unit sizes, how often a unit is taken, and a linked
  build whose weapons don't match the chosen wargear. Library models (named characters too) can stand for a
  datasheet.
- Extras, each with its own switch: collection status per model and unit (planned, printed, built,
  painted) and what an army still needs; the paints on your shelf and shopping lists from painting guides;
  pictures of builds; army lists as text, PDF or BattleScribe roster.
- English and Hungarian interface.
- Windows, Linux and macOS.

## Getting it

There are no releases yet. Each CI run on `main` produces Windows, Linux and macOS builds as artifacts of
the "Export builds" job (downloading them needs a GitHub login; they expire after 90 days). The macOS build
is experimental and only ad-hoc signed: it has not been tried on a Mac yet, and the first start needs
right-click → Open.

## Building from source

You need the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) and
[Godot 4.7.2, .NET edition](https://godotengine.org/download).

```sh
dotnet test tests/GrimPlanner.Core.Tests        # unit tests
dotnet build app/GrimPlanner.csproj             # app scripts
godot --path app                                # run (or open app/project.godot in the editor)
godot --headless --path app -- --smoke-test     # end-to-end check, exit code 0 = passed
```

On Windows, if Godot was installed with WinGet, run the `.exe` inside the package folder
(`%LOCALAPPDATA%\Microsoft\WinGet\Packages\GodotEngine.GodotEngine.Mono_*\Godot_v4.7.2-stable_mono_win64\`).
Started through the WinGet `godot` link, the .NET edition can't find its own assemblies and stops with
".NET assemblies not found".

Scripted screenshots for docs and checks: `godot --path app -- --capture shot.png 8000` with
`--build-model "Name"` (plus `--loadout "Sub-folder"`, or `"?"` for the chooser) or `--open-build "Saved build"`,
`--paint`, `--render picture.png`, and `--timeout 120` to quit with exit code 3 if a run gets stuck. A model with a
saved preset opens the preset, whatever `--loadout` says.

Details: [CONTRIBUTING.md](CONTRIBUTING.md) · [architecture](docs/architecture.md) ·
[library conventions](docs/library-conventions.md) · [user guide](docs/user-guide.md)

## Licence

GrimPlanner is **source-available, not open source**: the code is public under the
[PolyForm Noncommercial License 1.0.0](LICENSE.md). You may use, change and share it for any
noncommercial purpose (personal, hobby, research, education, charities). Commercial use needs a separate
licence from the author. Third-party components are listed in [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).

GrimPlanner is an unofficial fan project. It is not affiliated with or endorsed by Games Workshop, and it
ships no Games Workshop artwork or rules text. Game data is downloaded by the user, on request, from
community sources.
