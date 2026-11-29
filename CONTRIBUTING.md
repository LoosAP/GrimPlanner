# Contributing

Thanks for wanting to help. Issues and pull requests are welcome.

## Contributor licence agreement

GrimPlanner is licensed under the PolyForm Noncommercial License 1.0.0, and the author may also offer it
under other terms (for example a commercial licence). For that to stay possible, every contribution needs
this agreement:

> By submitting a contribution to this repository, I confirm that I wrote it or have the right to submit it,
> and I grant the GrimPlanner author (GitHub user LoosAP) a perpetual, worldwide, non-exclusive, royalty-free,
> irrevocable licence to use, copy, modify, sublicense and distribute my contribution under the PolyForm
> Noncommercial License 1.0.0 and under any other licence terms, including commercial ones. I keep the
> copyright in my contribution.

Tick the box in the pull request template to agree. Pull requests without it will not be merged.

## Project layout

| Path | What lives there |
|---|---|
| `src/GrimPlanner.Core` | All logic that doesn't need Godot: library scanning, part classification, search, STL/OBJ/3MF reading, 3MF writing, mesh reduction, kitbash sockets and builds (`Kitbash/`), settings. Plain .NET 8, fully unit-tested. |
| `tests/GrimPlanner.Core.Tests` | xUnit tests for Core. They generate their own tiny STL files; never commit real models (most are licensed for personal use only). |
| `app` | The Godot 4 project: UI, 3D viewer, thumbnails, builder. Thin layer over Core. |
| `docs` | Architecture, library conventions, user guide, roadmap. |

## Working on it

1. Install the .NET 8 SDK and Godot 4.7.2 (.NET edition). Building the whole `GrimPlanner.sln` also
   restores Godot.NET.Sdk from NuGet; the steps below build the projects one by one.
2. `dotnet test tests/GrimPlanner.Core.Tests` must pass.
3. `dotnet build app/GrimPlanner.csproj`, then `godot --headless --path app -- --smoke-test` must print
   `SMOKE TEST PASSED`.
4. Run the app (`godot --path app`) and try your change on a real library.

Put logic in Core with tests; keep Godot scripts about presentation. Code, identifiers, comments and commit
messages are in English. Every visible string goes through a key in `app/i18n/en.json` and `hu.json`
(a test checks that both files have the same keys).

## Style

- Follow the existing code; `.editorconfig` holds the basics.
- One concept, one name: reuse the name the neighbouring code already uses.
- No renames in a change about something else.
