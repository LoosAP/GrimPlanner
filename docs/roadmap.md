# Roadmap

Each stage ships something usable. Every feature beyond the library will have a switch in Settings; a
switched-off feature will disappear from the interface and do no work in the background.

## v0.1: Library (done)

Folder-based library with sections (Named Characters, chapters, Universal, factions, tools), model and bit
search with part-type filters, version grouping, cached thumbnails, 3D preview with a quality setting,
English and Hungarian UI, user layout file. CI on every push to main and on pull requests: unit tests and smoke tests on Windows,
Linux and macOS, and exported builds for all three (the exported Linux build runs its smoke test; the
macOS build has not been tried on a Mac yet).

## v0.2: Assembly (done)

- Sockets (neck, left/right shoulder, hand, waist, back, base) per part, proposed from the flat cut faces;
  you correct them once (change the kind, delete, place new ones by clicking) and they are saved.
- Parts snap to sockets and can be turned around the joint; move/rotate gizmo for free placement (Ctrl snaps
  to 1 mm / 15°).
- Swap a part for another; it snaps to the same socket when it has one of the same kind.
- Kits exported in their assembled pose are put together automatically, loadout by loadout; complete
  figures are used as they are. Kits laid out for printing are
  assembled once by hand and saved as the model's preset, which opens next time.
- Builds and sockets in a local SQLite database; `.grimunit` files to share a build with its sockets.
- 3MF export of a build's parts in their print orientation, laid out on plates of the configured size.
- OBJ and 3MF preview.
- The builder can be switched off in Settings.

Known limits: socket proposals are a starting point, not always right (hollow necks get an estimated neck
under the head, some shoulders are missed); left and right are judged from a front view facing -Y.
Auto-assembly treats a kit whose parts are all centred on the origin as a print layout, so such a kit
that is actually stacked in place has to be assembled by hand.

## v0.3: Painting (done)

- Regions on each part, split along creases; a first guess at each region's role (armour, trim, lens,
  metal, weapon casing, cloth, leather, skin, hair, gem, icon, base, detail) that you correct once per part.
- Automatic painting from the chapter scheme of the model's library folder, with per-part opt-out.
- Chapter palette editor; over 3,000 paints from Citadel, Vallejo, The Army Painter and AK Interactive, plus
  your own.
- Fill, brush and eraser for corrections.
- The raised badge in the middle of a pauldron is guessed as its icon region; images you import can be
  projected as decals (up to four per part).
- Painting guide: base, shade, layer and highlight per role, and which parts use them.
- Painting can be switched off in Settings.

Known limits: region guesses are a starting point (a helmet's lenses are found only when they are separate
regions on the reduced mesh; a bare head is guessed as armour). The preview shows base coats only.
After v0.3 has opened the builder database, v0.2 can no longer open it (newer schema). Region
borders follow the reduced working mesh, so they are soft on full-detail previews. Paint colours are the
dataset's approximations. Decal images are not included in exported unit files.

## v0.4: Army planning

- Game system chosen per army: Warhammer 40,000 (10th), Horus Heresy, Kill Team.
- Unit data from BSData, downloaded and updated from inside the app.
- Lists with points; warnings (not blocks) for invalid lists and for models whose built loadout doesn't
  match the datasheet.
- Named Characters linked to a datasheet of your choice (they are fan characters).

## v0.5: Extras (each optional)

- Collection status per model and unit: planned → printed → built → painted, and what an army list is
  still missing.
- Paint inventory and shopping list from the painting guide.
- Renders of painted units.
- Army list export (text, PDF, New Recruit / BattleScribe formats).
