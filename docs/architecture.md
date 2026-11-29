# Architecture

## Choices

- **Godot 4 + C#.** The hard parts of GrimPlanner are 3D: snapping parts together, gizmos, painting
  regions with shaders. Godot provides the scene graph, picking, gizmos and shaders, starts quickly, and
  runs on an OpenGL 3.3 renderer that old integrated GPUs handle. C# gives typed, testable
  logic. There is no web view anywhere.
- **Core without Godot.** Everything that can be plain .NET lives in `GrimPlanner.Core` and is unit-tested
  on Windows, Linux and macOS. The Godot project only presents it.
- **Read-only library.** The app never writes into a library root. Its own files (settings, thumbnail
  cache, user layout) live in the user data folder.
- **Low-processor mode.** Godot only redraws when something changed, so an idle window costs nothing.

## Components

```
app/ (Godot)                                src/GrimPlanner.Core/
  Main ─────────── owns settings, catalog ──▶ Settings/AppSettings, PreviewBudget
   ├─ LibraryTree   sidebar filters          Library/LibraryLayout   folder rules → tags
   ├─ ResultsGrid   tiles, lazy thumbnails   Library/LibraryScanner  roots → Catalog
   ├─ DetailsPanel  parts, versions          Library/VariantGrouper  files → parts + versions
   ├─ ModelViewer   interactive 3D           Library/PartClassifier  name → part type
   ├─ ThumbnailRenderer  hidden viewport     Search/CatalogSearch    text + tag filters
   └─ SettingsDialog                         Mesh/StlReader, MeshReducer, MeshData
  Services/ Localization, AppTheme, AppPaths Cache/ThumbnailCache
```

## Flows

**Start-up.** `Main` loads `settings.json`, applies the language, builds the UI and starts a scan on a
worker thread. The scanner walks each root once (only directory listings and file sizes), applies the
layout rules and returns a `Catalog`. On the main thread the tree, the search index and the grid are built.
On the author's library (121 models, about 2,700 parts) the scan took about 130 ms.

**Search.** Every change of text, mode, part type or tree selection runs `CatalogSearch` over the in-memory
catalog (a few milliseconds) and refills the grid.

**Thumbnails.** The grid asks for thumbnails only for tiles on screen plus two rows. `ThumbnailRenderer`
checks the disk cache (file name = hash of path, size, modification time, thumbnail size). On a miss it
loads the mesh on a worker thread, reduced to `thumbnailTriangles`, renders it in a hidden 160 px viewport,
saves the PNG and hands back the texture. One render at a time; changing the list drops queued requests.
Files over `thumbnailMaxFileMegabytes` (300 MB by default, settings file only) get no rendered thumbnail,
because reading them takes seconds; pictures shipped with a model are decoded on a worker thread.
The cache is trimmed to its size limit, least recently used first.

**3D preview.** Choosing a part loads its preferred file (the plain version) on a worker thread:
read STL → reduce if the preview budget says so → convert Z-up to Y-up → compute normals → flip the winding
for Godot. The main thread only uploads the arrays. A newer request cancels an older one.

**Preview budget.** `Auto` keeps full detail when the renderer reports a dedicated GPU and reduces to
`reducedTriangles` otherwise; `Reduced` and `Full` override that. Reduction is vertex clustering: fast,
predictable, the silhouette survives.

## Testing

- `tests/GrimPlanner.Core.Tests`: unit tests for all Core logic, with generated STL files.
- `godot --headless --path app -- --smoke-test`: builds a temporary library, scans, searches, loads a mesh
  into Godot and checks both translations. CI runs it on all three operating systems.
- `godot --path app -- --capture shot.png 4000 --select 2`: starts the app on the configured library,
  selects a result, saves a screenshot and quits. A developer aid for checking the UI without clicking.
