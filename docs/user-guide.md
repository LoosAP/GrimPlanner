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

## Builder

Press **Build** on a model, or switch to the **Builder** tab.

- If the model has a saved preset, it opens. Otherwise kits exported in their assembled pose are put together
  automatically; kits laid out for printing start with their main part (usually the body).
- **Add or swap parts:** search this model's parts or the whole library, then **Add** (the part snaps to a
  free socket of a kind it has) or **Swap selected** (replaces the selected part, keeping its socket).
- **Attach:** pick a socket of another part (**To**) and one of the selected part (**With**), then **Snap**.
  **Turn** rotates the part around the joint. **Unsnap** leaves it where it is; **Remove part** deletes it
  from the build.
- **Sockets of this part:** the discs on the selected part. Proposals are shown until you **Save** them for
  that part. Change a socket's **Kind**, **Delete** it, or press **Add** and click on the part to place one
  where you click. **Propose again** throws your edits away.
- **In the 3D view:** click a part to select it; drag the arrows to move it and the rings to turn it (hold
  Ctrl for 1 mm and 15° steps); drag elsewhere to orbit, right or middle drag to pan, wheel to zoom,
  double-click to frame the build.
- **Save** keeps the build; **Save as preset** makes it the model's default build. **Export 3MF** writes the
  parts in their print orientation on plates of your printer's size. **Export unit** / **Import unit** share a
  build with its saved sockets as a `.grimunit` file. The file records part file names only, not your
  folders; on import (and when a saved build's files have moved) parts are found again in your library by
  their content, even if they were renamed or moved. Parts that aren't in your library are left out.

## Settings

| Setting | Effect |
|---|---|
| Library folders | Folders that are scanned. |
| 3D preview detail | Automatic: full detail on dedicated graphics cards, reduced otherwise. Reduced: always the lighter copy. Full detail: always the original mesh. |
| Reduced preview triangle limit | Size of the lighter copy (default 120,000 triangles). |
| Language | English or Hungarian. |
| Thumbnail cache limit | Disk space for thumbnails; oldest ones are removed first. |
| Builder | Switches the assembly feature on or off; off, its tab and buttons disappear. |
| Printer plate width / depth | Plate size used by 3MF export. |

Settings, the thumbnail cache, the builder database (`kitbash.db`) and an optional `layout.json` are kept in
the app's data folder
(`%APPDATA%\GrimPlanner` on Windows, `~/.local/share/GrimPlanner` on Linux,
`~/Library/Application Support/GrimPlanner` on macOS).
