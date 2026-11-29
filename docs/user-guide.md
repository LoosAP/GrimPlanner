# User guide

## First start

GrimPlanner asks for a library folder. Pick the folder that holds your STL collection. You can add more
folders later in **Settings → Library folders**. Nothing in those folders is changed.

How folders turn into chapters, categories and characters is described in
[library conventions](library-conventions.md).

## Finding things

- **Sidebar.** Whole library; Named Characters by character; each chapter with its categories (and its
  named characters); Universal parts by category; other factions; hobby tools; unsorted files.
- **Search box** (Ctrl+F, Cmd+F on macOS). Every word has to match the start of a word in the name, the tags or the folder
  path. Case and accents are ignored.
- **Models / Bits.** Models shows kits and character variants; Bits shows every single part, so you can
  ask for "all Raven Guard heads" by choosing the chapter in the sidebar, Bits, and the Head type.
- **Part type.** Limits results to heads, arms, weapons, pauldrons and so on. In Models mode it keeps the
  models that contain such a part.

## Details and preview

Selecting a tile shows the model's tags, size and parts. The model starts on its main part (a complete
miniature if there is one, otherwise its body). Pick another part from the list, or another version of it
(plain, supported, headless). **Show in folder** opens the file manager at that file.

In the 3D view: drag with the left button to turn the model, with the right or middle button to move it,
use the wheel to zoom, and double-click to frame it again.

## Settings

| Setting | Effect |
|---|---|
| Library folders | Folders that are scanned. |
| 3D preview detail | Automatic: full detail on dedicated graphics cards, reduced otherwise. Reduced: always the lighter copy. Full detail: always the original mesh. |
| Reduced preview triangle limit | Size of the lighter copy (default 120,000 triangles). |
| Language | English or Hungarian. |
| Thumbnail cache limit | Disk space for thumbnails; oldest ones are removed first. |

Settings, the thumbnail cache and an optional `layout.json` are kept in the app's data folder
(`%APPDATA%\GrimPlanner` on Windows, `~/.local/share/GrimPlanner` on Linux,
`~/Library/Application Support/GrimPlanner` on macOS).
