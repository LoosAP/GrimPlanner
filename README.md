# GrimPlanner

A desktop app for people who print their own tabletop miniatures. Point it at your STL folders and it
turns them into a searchable library: every model and every bit, sorted by chapter, faction and part type,
with thumbnails and a 3D preview. Later versions add kitbash assembly, virtual painting in chapter
colours and army planning.

GrimPlanner never changes, moves or deletes your model files. It only reads them.

**Status:** early development, version 0.1 (library, search, 3D preview). See the [roadmap](docs/roadmap.md).

## What it does today

- Reads one or more library folders and works out models, parts and versions from the folder structure
  (supported / unsupported / headless files become one part with versions).
- Sidebar by section: Named Characters (by character), chapters with their categories, universal parts,
  other factions, hobby tools.
- Search across models or single bits, filtered by part type (head, arm, weapon, pauldron, ...).
  Accents and case don't matter, and words match by their start: "raven sw" finds "Raven Swords".
- Thumbnails, rendered once and cached.
- 3D preview with orbit, pan and zoom; on weak machines it shows a lighter copy of the mesh.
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

Details: [CONTRIBUTING.md](CONTRIBUTING.md) · [architecture](docs/architecture.md) ·
[library conventions](docs/library-conventions.md) · [user guide](docs/user-guide.md)

## Licence

GrimPlanner is **source-available, not open source**: the code is public under the
[PolyForm Noncommercial License 1.0.0](LICENSE.md). You may use, change and share it for any
noncommercial purpose (personal, hobby, research, education, charities). Commercial use needs a separate
licence from the author. Third-party components are listed in [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).

GrimPlanner is an unofficial fan project. It is not affiliated with or endorsed by Games Workshop, and it
ships no Games Workshop artwork or rules text. Game data is downloaded by the user from community sources.
