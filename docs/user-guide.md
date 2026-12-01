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
(plain, supported, headless, rescaled). **Show in folder** opens the file manager at that file.

In the 3D view: drag with the left button to turn the model, with the right or middle button to move it,
use the wheel to zoom, and double-click to frame it again.

## Builder

Press **Build** on a model, or switch to the **Builder** tab.

- If the model has a saved preset, it opens. A model with several loadouts (sub-folders that each hold a body,
  such as *Boltgun*, *Melta*, *Plasma gun*) asks which one to start from. Kits exported in their assembled pose
  are put together automatically; kits laid out for printing start with the loadout's body. When most of a
  loadout is in place but a few parts were exported elsewhere, the figure is built and the status line names the
  parts it left out: add them and move them in with **Slide**. Named alternatives (*CAPE A*, *CAPE B*, *CAPE C*)
  are one choice, so only the first goes in, and parts marked *(OPTIONAL)* stay out; both are named too.
- **Slide:** moves the selected part (with everything attached to it) along one axis to where it sits best against
  the other parts: most surface contact without sinking in. Use it for parts without matching sockets: a torso onto
  legs (−Z), a helmet onto a neck (−Z), a pauldron onto a shoulder (towards the body), a stray arm back to its
  shoulder. It keeps the part's orientation; **Turn 90°** turns the selected part a quarter turn about X, Y or Z
  first (a pauldron facing the wrong way, an arm lying flat for printing).
- **Add or swap parts:** search this model's parts or the whole library, then **Add** or **Swap selected**
  (replaces the selected part, keeping its socket). An added part snaps to a free joint that suits it: an arm to a
  shoulder (never by its wrist), a separate hand to a wrist, a weapon into a hand's grip, a head to a neck, a
  backpack to the back. Where one side of the joint is an *estimated* socket, the part is only moved there, not
  turned, and then seated (a torso drops onto the hips, a helmet sinks into its collar where it sits deepest, as
  long as that spot is close and the helmet stays over the torso; otherwise it is seated straight down). Legs
  whose top rises above small hip plates (for example the Primaris Builder legs) take the torso on their top, not on a
  plate; if the torso would end up floating above the legs instead of dropping onto them, it is
  set aside. Legs with no waist face take no torso by themselves. A part of an assembled kit that already sits
  where it belongs next to the kit's other parts stays where it is (parts set aside do not count as neighbours).
  A pauldron goes on a shoulder
  that has none (the side its name asks for, "Pad L", else the first free one): turned so its open side faces
  the body, started above the shoulder joint and slid in until it touches the torso,
  never more than a millimetre past the shoulder joint. If it faces the wrong way, press
  **Turn 90°** about Z twice. Only arms snapped to a shoulder count: on a figure started from an assembled kit the
  arms carry no joint, so put a new pauldron in place with **Slide**.
- **Attach:** pick a socket of another part (**To**) and one of the selected part (**With**), then **Snap**.
  **Turn** rotates the part around the joint. **Unsnap** leaves it where it is; **Remove part** deletes it
  from the build.
- **Teach:** for parts without usable sockets (modular xenos and vehicle kits have no flat cut faces). Put the
  selected part where it belongs by hand (gizmo, **Slide**, **Turn 90°**), then press **Teach**: the app
  remembers how it sits on the part it rests on (the closest part it touches; if it is still snapped to its
  parent and touches it, that parent), else on its parent in the part list, and
  hangs it there. From then on, adding the same two parts to any build puts them together the same way. A
  part added before its partner that waits beside the build (nothing else fitted) goes on when the partner
  arrives, as long as the build stays open: reopened, it counts as placed by hand. A part you placed by hand
  stays where you put it. Teaching the same pair again replaces the old
  placement. The joint shows as a *learned* socket on both parts; a part's other sockets stay as they were
  (proposals stay proposals). **Swap selected** on a part held by a learned joint uses the new part's own
  learned joint with that parent, else leaves it where it is, unsnapped. **Forget** drops the selected part's
  learned joints, and their other halves on the parts of this build; parts hung by them stay where they are.
- **Put on base:** add a base (a part of type Base) and press it: the base goes under the feet, its top at the
  figure's lowest point.
- **Split:** some files hold a whole print plate (five helmets in one file). Select such a part and press
  **Split**: it becomes one part per piece, each where it lay in the file, named "· 1", "· 2" … from left to
  right. A figure made of many touching pieces stays one part, and the button is off for a file with only one
  part. Each piece keeps its own sockets and paint regions; the whole file stays in the picker.
- **Sockets of this part:** the discs on the selected part. Proposals are shown until you **Save** them for
  that part. Where a joint has no flat face (a ball joint at the neck or waist, a wrist without a cut), an
  *estimated* socket sits at the centre of the top or bottom of the part. Change a socket's **Kind**, **Delete** it, or press **Add** and click on the part to place one
  where you click. **Propose again** throws your edits away.
- **In the 3D view:** click a part to select it; drag the arrows to move it and the rings to turn it (hold
  Ctrl for 1 mm and 15° steps); drag elsewhere to orbit, right or middle drag to pan, wheel to zoom,
  double-click to frame the build.
- **Save** keeps the build; **Save as preset** makes it the model's default build. Both exports write one STL file.
  **Export STL (separate)** lays the parts out side by side in their print orientation, on plates of your
  printer's size (plates sit side by side in the file). **Export STL (assembled)** writes the whole build as it
  stands in the builder, standing on the bed; every part goes in, set-aside ones too, and the parts are
  gathered, not joined, so your slicer merges where they overlap. **Export unit** / **Import unit** share a
  build with its saved sockets as a `.grimunit` file. The file records part file names only, not your
  folders; on import (and when a saved build's files have moved) parts are found again in your library by
  their content, even if they were renamed or moved. Parts that aren't in your library are left out.

## Painting

In the builder, switch the drop-down left of the build name from **Assemble** to **Paint**.

- **Paint scheme:** the chapter palette the build is painted with. A model in a chapter folder (for example
  `Space Marines/Ultramarines`) gets that chapter's scheme; other models get the grey scheme. **Edit scheme…**
  opens the palette: per role a base coat, shade, layer and highlight. Changing a built-in scheme saves your
  own copy. Fill in **Chapters** to have the copy picked automatically for those library chapters.
- **Regions:** every part is split into regions along its creases (the grooves between plates, the edge of a
  trim band). Each region has a role, guessed from the part type and its shape: the biggest region takes the
  part's main role (armour, weapon casing, base), thin bands become trim, small round spots on a helmet's
  front become lenses, the badge on a pauldron becomes its icon. With the **Regions** tool, click a region of
  the selected part and pick its **Role**; roles are saved for that part file and apply in every build.
  **Find regions again** starts over from the guesses.
- **Fill** paints the clicked region with the chosen paint; **Brush** paints under the cursor (radius in mm);
  **Eraser** removes brush paint. Hand-picked paint always beats the scheme. Swapping a part drops its fills,
  brush paint and decals (they were placed on the old part), but keeps whether it is auto-painted.
- **Auto-paint this part:** switched off, the part keeps only what you filled or brushed.
  **Clear part paint** removes everything set by hand on the part.
- **Paint:** search the built-in paints by name, range or code, filter by brand; the scheme's paints are at
  the top. **Add own paint…** adds one with your own name, brand and colour.
- **Decals:** **Load image…** (PNG, JPEG or WebP), then click the selected part where the image should go.
  It is projected along the surface (for example a chapter badge on a plain pauldron). Up to four per part.
- **Painting guide:** for the whole build, which paints to use per role (and which by hand), and on which parts.
- Paint is saved with the build. **Export unit** carries the scheme, your own paints used and the region roles;
  decal images stay on your computer. A scheme that comes with an imported unit paints that build, but is
  never picked automatically for your own chapters. A unit file over 8 MB (very heavy brush work) is not
  written, because import would refuse it.
- Imported decal images are kept in the app's `decals` folder; removing a decal does not delete the image.

The preview shows each region's base coat. Metal paints are shaded as metal; shades and highlights appear only
in the guide.

## Army

The **Army** tab plans lists for three games: Warhammer 40,000, Epic Armageddon and Legions Imperialis
(the last two can be switched off in Settings). Each list belongs to one game; its name shows next to the
list's name and in the saved lists.

- **Game data…** first: pick the game, then **Download** fetches the zip at its source address into that
  game's own folder. The default sources are the community 40kdc-data export for Warhammer 40,000 (11th
  edition) ("Powered by 40kdc-data" links to its site) and the community BattleScribe data on GitHub for Epic
  Armageddon and for Legions Imperialis. Each game keeps its own address; **Default source** puts the
  game's default back. **Import folder…** / **Import zip…** take `.gst` and `.cat` files you already have
  (another game system, or a newer export); each import keeps its own folder, and importing the same folder
  again replaces it. Downloading again updates the data.
- **New** asks which game the list is for (when more than one is on) and starts a list; pick the army
  (catalogue) and the points limit next to the name. A game without data opens **Game data…** for it, and the
  list starts once the data is there. **Save** keeps it.
- Epic Armageddon datasheets are formations: their points are the formation's own cost plus the units it
  must take (at their minimum, a choice at its default or cheapest). Larger sizes add the cheapest model the
  formation may take, so upgrades beyond the minimum are an estimate; check totals against the army list.
- **Datasheets:** search by name or keyword (Battleline, Character, ...); the text below shows points by
  unit size, stats, weapons and abilities. **Add** puts the unit in the list at its smallest size with its
  default wargear.
- **Selected unit:** unit size, wargear choices, the **Library model** that stands for it (pick a named
  character for its datasheet; the link is remembered and suggested next time), a saved **Build**, notes.
  The library model list offers models of the game's scale only: Epic Armageddon and Legions Imperialis
  lists offer Epic-scale models (those in a scale folder such as `Epic 6mm/Tyranids/Carnifex`, which the
  scan tags `scale` = `epic`; see library-conventions.md), Warhammer 40,000 lists only models without a
  scale tag.
  **Duplicate** copies the unit, **Remove unit** takes it out.
- Warnings list what is off: points over the limit, a unit size the datasheet doesn't have, a unit taken more
  often than allowed, a unit no longer in the data, and a linked build whose weapons differ from the chosen
  wargear (compared by weapon words in the part names, so treat it as a hint). Nothing is ever blocked.

## Collection, paints, pictures, export

- **Collection status:** in the library's details, the drop-down next to **Build** sets a model's status
  (planned, printed, built, painted, or not tracked). In the army tab, a unit follows its library model (or
  the model its linked build came from) or takes a status of its own; under the warnings, "Painted: x of y units" and a line per unit with what it
  still needs (a library model, printing, building, painting).
- **My paints:** in paint mode, **My paints…** lists the paints on your shelf; click a paint in the
  catalogue to add it (the army tab has the same button). The painting guide marks paints you have with ✓ and
  ends with **To buy**. In the army tab, **Shopping list** collects the paints of the builds linked to the
  list's units that you don't have.
- **Picture…** in the builder saves the 3D view as a PNG, 2048 pixels wide, as it looks (painted in paint
  mode), without the gizmo, the socket markers and the selection highlight.
- **Text… / PDF… / BattleScribe roster…** in the army tab save the open list. The roster (`.rosz`) carries
  the data's ids (units, models, chosen wargear and its group) and each selection's own points, so other list
  builders can read it; it has not been tried in BattleScribe or New Recruit yet.

## Settings

| Setting | Effect |
|---|---|
| Library folders | Folders that are scanned. |
| 3D preview detail | Automatic: full detail on dedicated graphics cards, reduced otherwise. Reduced: always the lighter copy. Full detail: always the original mesh. |
| Reduced preview triangle limit | Size of the lighter copy (default 120,000 triangles). |
| Language | English or Hungarian. |
| Thumbnail cache limit | Disk space for thumbnails; oldest ones are removed first. |
| Builder | Switches the assembly feature on or off; off, its tab and buttons disappear. |
| Painting | Switches paint mode in the builder on or off. |
| Army planning | Switches the army tab on or off. |
| Epic Armageddon / Legions Imperialis army lists | Switches lists for that game on or off; off, its lists, catalogues and data source are hidden (nothing is deleted). |
| Collection status | Model and unit status, and what an army still needs. |
| Paint inventory | My paints, "To buy" in the painting guide, the army's shopping list. |
| Pictures of builds | The builder's **Picture…** button. |
| Assembled STL export of builds | The builder's **Export STL (assembled)** button. |
| Army list export | The army tab's text, PDF and roster buttons. |
| Learned joints | The builder's **Teach** and **Forget** buttons; off, the builder works as before: added parts no longer go to taught places and learned sockets are hidden (but kept). |
| Printer plate width / depth | Plate size used by **Export STL (separate)**. |

Settings, the thumbnail cache, the builder database (`kitbash.db`: sockets, builds, region roles, your
schemes and paints, army lists, collection status, your paints), imported decal images (`decals/`), game data (`gamedata/`) and an optional
`layout.json` are kept in the app's data folder
(`%APPDATA%\GrimPlanner` on Windows, `~/.local/share/GrimPlanner` on Linux,
`~/Library/Application Support/GrimPlanner` on macOS).
