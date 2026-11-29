# Roadmap

Each stage ships something usable. Every feature beyond the library will have a switch in Settings; a
switched-off feature will disappear from the interface and do no work in the background.

## v0.1: Library (done)

Folder-based library with sections (Named Characters, chapters, Universal, factions, tools), model and bit
search with part-type filters, version grouping, cached thumbnails, 3D preview with a quality setting,
English and Hungarian UI, user layout file. CI on every push to main and on pull requests: unit tests and smoke tests on Windows,
Linux and macOS, and exported builds for all three (the exported Linux build runs its smoke test; the
macOS build has not been tried on a Mac yet).

## v0.2: Assembly

- Named attachment points (neck, left/right shoulder, hand, waist, backpack) per part. GrimPlanner proposes
  them from the cut surfaces; you correct them once and they are saved.
- Parts snap to points; fine-tune with move/rotate gizmos; good fits are remembered.
- Interchangeable weapons: swap any arm or weapon that fits the socket.
- Named Characters open pre-assembled with a variant picker; their weapons can be swapped too.
- Saved assemblies ("unit recipes") in a local database (SQLite).
- Export the parts of a unit, oriented and laid out on a plate, as 3MF for Bambu Studio / OrcaSlicer.
- 3MF and OBJ preview.

## v0.3: Painting

- Region detection on each part (by edges and curvature); you fix the role of a region (armour, trim,
  lens, weapon, cloth, metal, ...) and it is saved per part.
- Automatic painting from a chapter scheme, with per-part opt-out.
- Chapter palette editor; paints from Citadel, Vallejo, Army Painter and AK Interactive, extendable.
- Brush and fill tools for corrections.
- Embossed chapter icons on pauldrons detected as their own region; decal projection for plain pauldrons
  with images you import.
- Painting guide: paint recipe per region.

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
