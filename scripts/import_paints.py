"""Builds src/GrimPlanner.Core/Painting/paints.json from the miniature-paints lists.

Source: https://github.com/Arcturus5404/miniature-paints (MIT, (c) 2022 Rick Fleuren), the
Markdown tables under paints/. Download Citadel_Colour.md, Vallejo.md, Army_Painter.md and AK.md
into one folder and run:

    python scripts/import_paints.py <folder with the .md files>

Only names, product codes, ranges and colours are kept. Paints whose name says they are metal
(gold, silver, brass, ...) are marked metallic so the preview can shade them as metal.
"""

import json
import pathlib
import re
import sys

BRANDS = [
    ("Citadel_Colour.md", "citadel", "Citadel"),
    ("Vallejo.md", "vallejo", "Vallejo"),
    ("Army_Painter.md", "army-painter", "The Army Painter"),
    ("AK.md", "ak", "AK Interactive"),
]

METAL_WORDS = re.compile(
    r"\b(metal|metallic|gold|golden|silver|brass|bronze|copper|steel|iron|chrome|aluminium|aluminum|"
    r"gunmetal|pewter|tin|titanium|leadbelcher|ironbreaker|retributor|runefang|stormhost|balthasar|"
    r"gehenna|hashut|sycorax|auric|liberator|warplock|canoptek|fulgurite|necron compound|"
    r"plate mail|shining|platinum|nickel|zinc|magnesium|cobalt|duraluminium)\b",
    re.IGNORECASE,
)
# "Golden Yellow", "Chrome Yellow", "Gold Brown" are colours, not metals
COLOUR_AFTER_METAL = re.compile(
    r"\b(gold|golden|chrome|silver|copper|bronze|brass|steel|iron)\s+(yellow|brown|ochre|olive|sand|flesh|griffon|orange|"
    r"green|grey|gray|blue|red|beige|tan|leaf|wheat|straw|skin)\b",
    re.IGNORECASE,
)


def is_metal(name):
    """A metal word in the name, unless it only names a colour (\"Golden Yellow\")."""
    return bool(METAL_WORDS.search(COLOUR_AFTER_METAL.sub(" ", name)))


HEX = re.compile(r"`(#[0-9A-Fa-f]{6})`")


def slug(text):
    return re.sub(r"[^a-z0-9]+", "-", text.lower()).strip("-")


def rows(path):
    header = None
    for line in path.read_text(encoding="utf-8").splitlines():
        if not line.startswith("|") or line.startswith("|---"):
            continue
        cells = [c.strip() for c in line.strip().strip("|").split("|")]
        if header is None:
            header = cells
            continue
        if len(cells) != len(header):
            continue
        yield dict(zip(header, cells))


def main(folder):
    paints = []
    seen = set()
    for file_name, brand_key, brand in BRANDS:
        for row in rows(pathlib.Path(folder) / file_name):
            name = row["Name"].strip()
            match = HEX.search(row.get("Hex", ""))
            if not name or not match:
                continue
            code = row.get("Code", "")
            code = "" if code in ("", "null") else code
            paint_range = row.get("Set", "").strip()
            # the range is part of the id: "Abaddon Black" exists as Base, Air and Spray
            base = "-".join(p for p in (f"{brand_key}/{slug(name)}", slug(paint_range)) if p)
            paint_id = base if base not in seen else f"{base}-{slug(code)}" if code else base
            suffix = 2
            while paint_id in seen:
                paint_id = f"{base}-{suffix}"
                suffix += 1
            seen.add(paint_id)
            entry = {"id": paint_id, "brand": brand, "name": name, "range": paint_range, "hex": match.group(1).upper()}
            if code:
                entry["code"] = code
            if is_metal(name):
                entry["metallic"] = True
            paints.append(entry)
    out = pathlib.Path(__file__).resolve().parent.parent / "src" / "GrimPlanner.Core" / "Painting" / "paints.json"
    out.parent.mkdir(parents=True, exist_ok=True)
    out.write_text(json.dumps(paints, ensure_ascii=False, indent=0) + "\n", encoding="utf-8")
    print(f"{len(paints)} paints -> {out}")


if __name__ == "__main__":
    main(sys.argv[1])
