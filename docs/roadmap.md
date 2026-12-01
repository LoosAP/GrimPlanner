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
- STL export of a build: its parts in their print orientation, laid out on plates of the configured size, or
  the build assembled (the laid-out export used to be a 3MF).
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

## v0.4: Army planning (done)

- Game data in BattleScribe's format (`.gst`/`.cat`, plain or zipped). BSData's repositories were taken down
  in November 2026 after a DMCA notice, so the default source is the community 40kdc-data export for
  Warhammer 40,000, 11th edition (stat lines, points and its own ability summaries), downloaded and updated
  from inside the app and credited as "Powered by 40kdc-data". Other systems (Horus Heresy, Kill Team, ...) work by importing a folder or
  zip of their files.
- Lists per catalogue with points by unit size and wargear; datasheets with stats, weapons and abilities.
- Warnings, never blocks: over the points limit, a unit size the datasheet doesn't list, a unit taken more
  often than allowed, a unit no longer in the data, and a linked build whose weapons don't match the chosen
  wargear.
- Library models (named characters too) linked to a datasheet; the link is remembered and suggested again.
- Army planning can be switched off in Settings.

Known limits: points are worked out per unit size from the data's points modifiers whose conditions are
about the unit's size or the army's catalogue (allied units cost what they cost in that army); conditions
about the rest of the roster are not evaluated. Neither are detachments, enhancement restrictions by
detachment, leader attachments and limits that change with other choices. Wargear is chosen per unit, not per model. The loadout check compares weapon
words in part names with the wargear names, so it is a hint.

## v0.5: Extras (done, each optional)

- Collection status per model (in the library's details) and per unit of an army list (or following its
  library model): planned → printed → built → painted, with what each unit still needs.
- Paint inventory ("My paints"); the painting guide marks paints you have and lists what to buy; an army's
  shopping list covers the builds linked to its units.
- Pictures of builds: the builder's view saved 2048 pixels wide, painted in paint mode.
- Army list export as text, PDF (written by the app itself, no PDF library) and BattleScribe roster
  (`.rosz`).
- Each extra has its own switch in Settings.

Known limits: the roster carries the data's entry ids, unit sizes and chosen wargear, but it has not been
tried in BattleScribe or New Recruit yet; tools that evaluate all of the data's rules may ask for more. The
PDF uses the standard Helvetica font, so letters outside Latin-1 (ő, ű) are printed as their closest
Latin-1 letter. An army's shopping list uses the builds' saved regions; parts never opened in paint mode
count with their main role only.
