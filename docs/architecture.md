# Architecture

## Choices

- **Godot 4 + C#.** The hard parts of GrimPlanner are 3D: snapping parts together, gizmos, painting
  regions with shaders. Godot provides the scene graph, picking, gizmos and shaders, starts quickly, and
  runs on an OpenGL 3.3 renderer that old integrated GPUs handle. C# gives typed, testable
  logic. There is no web view anywhere.
- **Core without Godot.** Everything that can be plain .NET lives in `GrimPlanner.Core` and is unit-tested
  on Windows, Linux and macOS. The Godot project only presents it.
- **Read-only library.** The app never writes into a library root. Its own files (settings, thumbnail
  cache, user layout, the builder database `kitbash.db`) live in the user data folder. The database is
  opened only while the builder is switched on.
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
  Services/ Localization, AppTheme, AppPaths Cache/ThumbnailCache, ImageHeader
  Builder/                                   Kitbash/PartIdentity    file key that survives moves
   ├─ BuilderView   builds, parts, inspector Kitbash/Socket, Mating  sockets and the joint math
   ├─ BuilderScene  parts in 3D, picking     Kitbash/Build           part tree with transforms
   ├─ TransformGizmo move/rotate handles     Kitbash/SocketFinder    sockets from flat cut faces
                                             Kitbash/JointMemory     joints taught by hand
   ├─ PartCache     loaded parts, sockets    Kitbash/KitLayout, BuildStarter  auto-assembly per loadout
   └─ SpaceGodot    file space <-> Godot     Kitbash/KitbashStore    SQLite: sockets, builds, regions, schemes, paints
  Painting/                                  Kitbash/KitbashJson     .grimunit files
   ├─ PaintPanel    paint mode inspector     Mesh/ObjReader, ThreeMfReader, ThreeMfWriter, MeshFiles, MeshSplitter
   ├─ PaintList     paints with swatches     Painting/Paint, PaintCatalog  bundled + user paints
   ├─ SchemeDialogs scheme editor, own paint Painting/ChapterScheme  role → base/shade/layer/highlight
   └─ PaintShader   vertex colours + decals  Painting/RegionFinder   regions from creases, role guesses
  Army/                                      Painting/Painter, VertexGrid  colours per vertex, nearest vertex
   ├─ ArmyView      lists, datasheets, unit  Painting/PaintGuide     what to paint how
   ├─ GameDataDialog download / import       Army/GameDataFiles      safe .gst/.cat(z) reading
   └─ GameDataService https download, folders Army/CatalogueResolver catalogue → datasheets
  Painting/InventoryDialog  my paints        Army/ArmyList, ArmyCheck  lists, points, warnings
                                             Army/GameDataImport     zip/folder import with caps
                                             Army/ListExport         text, PDF, BattleScribe roster
                                             Army/GameSystems        known games, sources, scale
                                             Collection/             status, progress, shopping list
                                             Export/SimplePdf        text-only PDF writer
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
read STL, OBJ or 3MF → reduce if the preview budget says so → convert Z-up to Y-up → compute normals → flip the winding
for Godot. The main thread only uploads the arrays. A newer request cancels an older one.

**Preview budget.** `Auto` keeps full detail when the renderer reports a dedicated GPU and reduces to
`reducedTriangles` otherwise; `Reduced` and `Full` override that. Reduction is vertex clustering: fast,
predictable, the silhouette survives.

**Builder.** Builds and sockets are kept in file space (millimetres, Z up, the coordinates of the STL
files); only the display converts to Godot's Y-up space (`SpaceConversion`, `SpaceGodot`). A build is a tree:
each part has a transform relative to its parent, and a snapped part also records which sockets it uses, so a
swap can snap the new part to the same place.

*Starting a build.* `BuildStarter` groups a model's parts by loadout (top subfolder, skipping version folders
such as `Presuport` or `100%`), reads their bounds and
asks `KitLayoutDetector` whether a loadout is in assembled pose (parts touch and together are not much bigger
than the largest part). The first assembled loadout is placed as is; otherwise the build starts with the main
part and the rest is snapped on. A saved preset of the model wins over both.

*Sockets.* `SocketFinder` grows flat regions on a reduced copy of the part, keeps large, round ones on the
outside of the part, merges duplicates and names them by part type and direction. Saved sockets (by part key)
replace the proposals. Snapping uses `Mating.ChildTransform`: the child's socket lands on the parent's,
facing it, turned by the chosen angle.

*Learned joints.* Teach (`JointMemory.Learn`) turns a placement made by hand into two `Custom` sockets,
one saved with each part, labelled `joint:<id>:parent` and `joint:<id>:child`; the id is a hash of the
two part keys, so teaching a pair again replaces it and a part taught onto a copy of itself keeps both
halves apart. The child socket sits where the parts meet (`Contact`: closest point pairs through
`VertexGrid`), up along build +Z; the parent socket is that frame carried into the parent's space with
the normal turned round. With child frame Fc, taught placement T and `Mating`'s half turn H, the parent
frame is H·Fc·T, so `Mating.ChildTransform` gives Fc⁻¹·H·H·Fc·T = T: the placement comes back exactly,
whatever the contact point. A part whose saved row holds only learned joints counts as not set up
(`JointMemory.IsSetUp`): `PartCache.SocketsFor` still proposes its sockets and adds the joints, so
teaching never freezes or drops proposals, and a row the user saved keeps its sockets with the joints
added. `AutoSnap` never picks a `Custom` socket; when a part is added, `JointMemory.Choose` looks first
for a free learned joint (the new part as child, or as parent of the build's root, which then hangs
under it and stays where it is), then the usual snapping runs, then `FreeChildren` hangs parts that were
taught onto the new one and wait beside the build (the builder's set-aside list; parts placed by hand
stay). A swap of a part held by a learned joint (`JointMemory.Swap`) uses the new part's joint with the
same parent part, else keeps the place without a joint: it never mates two unrelated `Custom` sockets.
Switched off in Settings, the builder hides learned sockets (saving sockets keeps them in the store).

*Picking.* Clicks are ray-cast against each part's reduced working mesh in file space (`MeshPicking`).

*Finding parts again.* A part key is the file size plus a hash of its first and last megabyte
(`PartIdentity`): fast for 500 MB files, but two same-size files with identical first and last megabytes
would share a key. `PartLocator` finds moved or renamed files by key among same-size library files, and
never opens a path from a unit file unless it lies inside a library folder. Unit files record file names
only. A build node may show one split part of its file (`Body`, see `MeshSplitter`); its key is the file key
plus ":" and the body index (`PartIdentity.ForBody`), so sockets and regions are kept per piece.

*Export.* The builder exports one binary STL through `StlWriter`, either laid out or assembled.
`StlWriter.WriteLaidOut` takes the layout of `ThreeMfWriter.Arrange`: each part in its file orientation,
dropped to z = 0 and packed on plates of the configured size, plates side by side. `StlWriter.Write` places
each part by its world transform (winding turned for a mirroring one), all lifted to z = 0; the shells are
gathered, not joined. `ThreeMfWriter.Write` (a 3MF of the laid-out parts) is no longer called by the app.
`ThreeMfReader` checks sizes and expands
components only after counting the triangles they would produce.

**Painting.** Paint lives on each part's working mesh (the reduced copy the builder clicks on).
`RegionFinder` joins faces across edges bent less than 35° and splits at creases, then merges regions smaller
than 0.4 % of the part into the neighbour they share the longest border with (at most 96 regions). Regions
and their roles are saved per part key, like sockets. `Painter` gives every working vertex a paint: a brush
stroke, else a region fill, else (with auto on) the scheme's base coat for the region's role. The display
mesh is reduced differently, so each display vertex takes the paint of the nearest working vertex
(`VertexGrid`, computed once per part file). The paint shader reads linear vertex colours and a metal flag
from UV2, and projects up to four decal images along their normal with plain uniforms (the Compatibility
renderer has no decal nodes). The bundled paints come from the MIT-licensed miniature-paints lists
(`scripts/import_paints.py`); chapter schemes are `Painting/schemes.json`, where each chapter lists only what
differs from the default scheme.

**Army planning.** Game data stays in BattleScribe's XML format on disk: each known game downloads
into its own folder (`gamedata/downloaded` for Warhammer 40,000, where it always was, so existing data and
lists need no move; `gamedata/epic-armageddon`, `gamedata/legions-imperialis`), imports go to
`gamedata/imported/<name>`. `GameSystems` (Core/Army) lists the known games: key, default source,
data folder, the model scale (`""` or `epic`, matched against the models' `scale` tag) and the ids and
full names of their `.gst` files (a name counts only whole: Kill Team is not 40k). A catalogue belongs
to the game of its game system file; a list to the game
of the `SystemId`/`SystemName` in its JSON body (no schema change), and a list saved before v0.7 without
one to the game of its catalogue, or else Warhammer 40,000. Settings hold one switch and one source address
per extra game (`EpicArmageddonEnabled`, `EpicArmageddonDataUrl`, ...; 40k keeps `GameDataUrl`).
`GameDataFiles` reads only the root element to list systems and catalogues;
DTDs and external entities are refused and sizes are capped (zipped files are copied out with a hard cap).
When a list opens, `CatalogueResolver` loads its catalogue, the catalogues it links to and the game system,
indexes every entry, group, profile and rule by id, and walks the units offered at the root (including roots
imported from linked catalogues).

- *Points* are worked out for every unit size: the cost of the type named "pts" or "points" (invisible
  direction marks in the name are ignored; Legions Imperialis has them), then each points modifier in order
  (set, increment, decrement, repeats per so many models) whose conditions hold. A condition is evaluated
  when it is about the unit's number of models (by "model", by the id of one of its model entries, or by the
  bounded group they are chosen in) or about the army's catalogue ("the primary catalogue is X", true for the
  army's catalogue and those it imports), so allied units cost what they cost in that army; conditions about
  the rest of the roster count as not met. On top come the models and units the unit must take, at their
  minimum (a group by its default or cheapest choice), and required upgrades: Epic formations are priced by
  their contents. Each model past the smallest size adds the cheapest addable model's cost (Legions
  Imperialis knights); models bought in bundles ("2 Legion Terminators" for 20) count each model and cost
  their share. In 40k data models cost nothing and units are priced themselves, so this adds nothing there.
- *Older files* (BattleScribe 2.00, the Epic Armageddon data): costs by `costTypeId`, profiles by
  `profileTypeId` (the name comes from the profile types), characteristic values in a `value` attribute and
  the category in `categoryEntryId` are read like the current forms. `<BR>` in values becomes " / " and
  simple HTML tags are dropped. A "max -1" selection limit is no limit.
- *Points limit:* the limit of the first force entry (the one a list is built in), else the cost type's
  `defaultCostLimit` (Legions Imperialis: 3000), else 2000.
- *Sizes* run from the model lines' min/max, clamped by the bounds of the group the models are chosen in
  (also when they sit in a group inside it); models in a group hidden by a modifier (Legions Imperialis
  "Dedicated Transports") are not the unit's own and are not counted;
  the sizes offered are where the price changes (a change written as "previous size + 1" stands for the top
  of its band: 10 or 20 Necron Warriors).
- *Wargear* groups with their defaults, profiles by type (Unit, War Engine, Structure, Detachment for
  stats; weapons; abilities and special rules) and selection limits
  per force or roster. Entries marked hidden are left out; "hidden" modifiers whose conditions are only
  about the unit's own categories or entry are evaluated (enhancements appear on characters only).
- *Hostile data:* XML deeper than 64 levels is refused before it is parsed; condition nesting is capped;
  each placement is walked once per model and a unit gets at most 20,000 visits, so links that fan out or
  loop can't make loading slow. The Ultramarines catalogue of the 40kdc export (132 datasheets, with
the Space Marines catalogue it links to) resolves in about 0.2 s. `ArmyCheck` prices a list and produces
warnings; lists and model-to-datasheet links are rows in `kitbash.db` (schema 3).

**Extras.** Collection status is a row per library model (`collection_status`); a list unit can carry its
own status, otherwise it follows its model. Owned paints are rows in `owned_paints` (schema 4). A shopping
list is the painting guides' paints minus the owned ones; for parts without saved regions the guide uses a
stand-in region with the part's main role (`PartRegions.Single`). `SimplePdf` writes A4 pages with the
standard Helvetica fonts (WinAnsi text, wrapped lines, page numbers) and a correct cross-reference table.
`ListExport.Roster` writes BattleScribe's roster XML: the force from the game system's force entry, a
selection per unit (entry id, or "link::entry" when the catalogue offers it through a link) with model
selections by their entry ids and counts, chosen wargear by entry id with the group as `entryGroupId`, and
costs per selection in the "pts" cost type (the unit's own, the wargear's on its selection). A picture is the builder's viewport rendered once at 2048 pixels wide (at most 8192 tall, both scaled down
together), without the gizmo, socket markers and highlights. The resolver also caps unit sizes from the data
and the work one catalogue may cause: every condition, points or hidden modifier and repeat it evaluates.

## Testing

- `tests/GrimPlanner.Core.Tests`: unit tests for all Core logic, with generated STL files.
- `godot --headless --path app -- --smoke-test`: builds a temporary library, scans, searches, loads a mesh
  into Godot, starts and snaps a build, saves and reloads it through SQLite, exports it as STL, paints the build
  from its chapter scheme (bundled paints and schemes, regions, the paint shader), imports a small game
  system, prices and checks an army list and keeps it in SQLite, tracks collection status and paints,
  exports the list as text, PDF and roster, and checks both translations. CI runs it on all three operating systems and again with the exported Linux build.
- `godot --path app -- --capture shot.png 4000 --select 2`: starts the app on the configured library,
  selects a result, saves a screenshot and quits. With `--build-model "Name"` it opens that model in the
  builder, and `--add-part "Part"` then adds a part of the model; `--paint` opens paint mode and
  `--paint-demo` then clicks a region, fills one, brushes a stroke and places a decal; `--render
  picture.png` saves a picture of the build; `--army-demo "Ultramarines"` opens the army tab with a small
  list for that catalogue. A developer aid for checking the
  UI without clicking.
