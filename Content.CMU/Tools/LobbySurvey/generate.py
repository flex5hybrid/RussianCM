"""Regenerate the public lobby overviews from the CMU14 game maps.

Run with Python 3.10+ and Pillow. Input is the canonical, line-oriented Robust
map export. Extra levels are explicitly reviewed before inclusion. All
levels of a map share a one-pixel-per-tile coordinate frame.
No map or entity data is loaded at runtime by the lobby.
"""

import base64
import json
import math
from pathlib import Path
import re
import struct
from dataclasses import dataclass, field
from functools import lru_cache

from PIL import Image

RES = Path(__file__).resolve().parents[2] / "Resources"
MAPS = RES / "Prototypes/CMU14/Maps"
SURVEYS = RES / "Textures/CMU14/Lobby/Survey"

# Use a palette for broad terrain classes. No in-game textures or sprites.
PALETTE = {
    "space": (0, 0, 0, 0),
    "rock": (24, 52, 50, 255),
    "rock_edge": (60, 107, 89, 255),
    "cave": (42, 76, 66, 255),
    "lava": (218, 147, 73, 255),
    "snow": (90, 147, 139, 255),
    "water": (18, 79, 95, 255),
    "deep": (10, 47, 67, 255),
    "trees": (14, 58, 38, 255),
    "grass": (28, 98, 60, 255),
    "sand": (101, 124, 77, 255),
    "soil": (60, 97, 61, 255),
    "road": (68, 147, 116, 255),
    "sidewalk": (102, 171, 139, 255),
    "floor": (105, 181, 142, 255),
    "roof": (74, 141, 136, 255),
    "glass": (125, 207, 196, 255),
    "catwalk": (144, 198, 150, 255),
    "transit": (248, 217, 127, 255),
    "plate": (81, 146, 119, 255),
    "wall": (173, 246, 192, 255),
}


# Additional, surveyed, playable layers only. Review each *file*, not just a
# depth. Other files include inaccessible facilities, solid rock, empty borders,
# sky and hull masks. Never publish an unseen level just because it has tiles.
PUBLIC_LEVELS = {
    "banerjeescanal": {"BanerjeesCanalMultiZ1"},
    "CMULV376BarkersLament": {"BarkersLamentMultiZ1"},
    "BosenmoriBasho": {"BosenmoriBashoMultiZ-1", "BosenmoriBashoMultiZ1"},
    "CMUCharonsCrucible": {"charons_crucible_above"},
    "cmufortmcneil": {"FortMcNeilMultiZ1"},
    "hopesretreat": {"HopesRetreatMultiZ-1", "HopesRetreatMultiZ1"},
    "hybrisanew": {"hybrisa1", "hybrisa2", "hybrisa3"},
    "hybrisaprospera": {"HybrisaProsperaMultiZ1"},
    "portneroid": {"portneroidmultiz-1", "portneroidmultiz1", "portneroidmultiz2"},
    "Sheperds": {"SheperdsMultiZ-1", "SheperdsMultiZ1", "SheperdsMultiZ2"},
    "auShivas": {"ShivasSnowballMultiZ1", "ShivasSnowballMultiZ2"},
    "au14sorokyne": {"sorokyne-1", "sorokyne1"},
    "StableGarrisonRedux": {"StableGarrisonMultiZ-1", "StableGarrisonMultiZ1", "StableGarrisonMultiZ2"},
    "StableGarrisonReduxDistress": {"StableGarrisonDistressMultiZ1", "StableGarrisonDistressMultiZ2"},
    "CMUVaradero": {"VaraderoMultiZ1"},
}

# Restricted rooms are flattened into the surrounding schematic. Never publish
# their names, details or routes, even if a map labels a point inside one.
RESTRICTED = re.compile(
    r"hidden|private|restricted|secret|classified|armou?ry|spawn|panic ?room|secure ?storage|vault|"
    r"weapon|containment|arsenal|hive|AICore$|Weyland\d*$|FacilityCaverns|WYUnderground|WYFacility|"
    r"JBSMaints|unknown vessel|hover:", re.I,
)
Point = tuple[int, int]


@dataclass
class Site:
    point: tuple[float, float]
    name: str
    landing: bool = False
    target_z: int | None = None


@dataclass
class Level:
    tiles: dict[Point, str]
    sites: list[Site] = field(default_factory=list)
    up: set[Point] = field(default_factory=set)
    down: set[Point] = field(default_factory=set)
    stairs: set[Point] = field(default_factory=set)
    blocked: set[Point] = field(default_factory=set)
    govfor: tuple[float, float] | None = None


def maps():
    for path in sorted((MAPS / "Planets").rglob("*.yml")):
        source = path.read_text(encoding="utf-8-sig")
        for block in re.findall(r"(?ms)^- type: gameMap\b(.*?)(?=^- type: |\Z)", source):
            fields = dict(re.findall(r"(?m)^  (id|mapPath): *([^#\n]*)", block))
            key = fields["id"].strip(" '\"")
            files = {0: fields["mapPath"].strip(" '\"")}
            # CMUZLevelsSystem.OnGameMapLoad counts *outwards* from zero. Some
            # filenames disagree with their actual depth. Never sort paths.
            for side, entries in re.findall(r"(?m)^  maps(Below|Above): *\n((?: +- [^\n]+\n?)+)", block):
                for distance, entry in enumerate(entries.splitlines(), 1):
                    depth = distance if side == "Above" else -distance
                    files[depth] = entry.split("#", 1)[0].strip(" -'\"")
            if not re.fullmatch(r"[\w-]+", key) or any(
                not file.startswith("/Maps/CMU14/Planets/") or ".." in file for file in files.values()
            ):
                raise ValueError(f"Unexpected planet entry in {path}")
            reviewed = PUBLIC_LEVELS.get(key, set())
            paths = {z: RES / file.lstrip("/") for z, file in files.items()
                     if z == 0 or Path(file).stem in reviewed}
            if {p.stem for z, p in paths.items() if z} != reviewed:
                raise ValueError(f"{key}: review changed level paths")
            yield key, paths


@lru_cache(maxsize=None)
def terrain(tile):
    name = tile.lower()
    for kind, pattern in (
        ("space", r"^space$|floorempty|voidspace|tileinvisible"),
        ("roof", r"^cmuroof|^cmfloorouterhull"),
        ("lava", "lava"),
        ("water", "water|river|ocean"),
        ("snow", "snow|glacier|planetice"),
        ("road", "asphalt|road|highway|runway"),
        ("sidewalk", "sidewalk|pavement|cement"),
        ("rock", "basalt|brock|bedrock|shale|desertrock|asteroidfloor"),
        ("cave", "cave|underground"),
        ("sand", "sand|desert|beach"),
        ("grass", "grass|jungle|moss|weedable"),
        ("soil", "dirt|mud|soil|gravel|ground"),
        ("catwalk", "grate|lattice|ramp"),
        ("plate", "plating|steelprisonplate"),
    ):
        if re.search(pattern, name):
            return kind
    return "floor"


def tiles(source):
    # Robust.Shared/EntitySerialization/MapChunkSerializer.cs. Slots are local
    # to the file, and the Space slot is not necessarily 0.
    table = source.split("tilemap:\n", 1)[1].split("entities:\n", 1)[0]
    indices = {int(i): terrain(t.strip("'\"")) for i, t in re.findall(r"(?m)^  (\d+): (\S+)", table)}
    grid = source.split("- type: MapGrid\n", 1)[1].split("\n    - type:", 1)[0]
    chunks = re.findall(r"(?m)^        (-?\d+),(-?\d+):\n((?: {10}[^\n]*\n?)+)", grid)
    if not chunks or len(chunks) != grid.count("          tiles:"):
        raise ValueError("Unexpected MapGrid chunk layout")
    for x, y, chunk in chunks:
        meta = dict(re.findall(r"(?m)^          (\w+): (\S+)", chunk))
        side = int(meta.get("size", 16))
        version = int(meta.get("version", 1))
        encoding = "<I3x" if version >= 7 else "<I2x" if version >= 6 else "<H2x"
        data = base64.b64decode(meta["tiles"].strip("'\""), validate=True)
        if len(data) != side * side * struct.calcsize(encoding) or meta["ind"] != f"{x},{y}":
            raise ValueError(f"Invalid grid chunk {x},{y}")
        x0, y0 = int(x) * side, int(y) * side
        for i, (index,) in enumerate(struct.iter_unpack(encoding, data)):
            kind = indices[index]
            if kind != "space":
                yield (x0 + i % side, y0 + i // side), kind


def layer(proto):
    # Public terrain overlays. Many colonies put rivers and ridges on metal
    # plating. Ignore doors, containers, occupants, triggers and gameplay POIs.
    if proto == "CMWallShuttleOrange" or proto.startswith(("RMCFogWall", "CMUFogWall")):
        return "space"
    if proto.startswith(("CMWall", "RMCWall", "RCMWall", "CMUWall", "WallRock", "mineablesolarisrock")):
        return "rock" if re.search("Rock|Mineable|Jungle|Cave|StrataIce|ShivaIce", proto, re.I) else "wall"
    if proto.startswith(("CMWindow", "RMCWindow", "CMUWindow")):
        return "glass"
    if proto == "CMUOverlayWater":
        return "deep"
    if proto.startswith(("RMCCatwalk", "CMCatwalk")):
        return "catwalk"
    # Only actual inter-floor infrastructure. Decorative stairs, service
    # elevators, removable ladders, doors and machinery are not destinations.
    if re.fullmatch(r"CMUZLevelLadderThrough(?:Up[123])?|RUMCPitLadderUp", proto):
        return "up"
    if re.fullmatch(r"CMUZLevel(?:LadderThroughDown[123]?|HatchThroughDown)|RUMCPitLadderDown", proto):
        return "down"
    if re.fullmatch(r"CMUMultiZStairs(?:NoPreview|Solo|KutjevoSolo|Flight|AlmayerTop|Ramptop)?|AU14ZStairUp", proto):
        return "stairs"
    if proto == "CMUShepTreeLarge":
        return "trees"
    if re.fullmatch(r"(?:CMUEntityShep|RMCEntity)DesertWater\w*|(?:CM)?Floor(?:Shallow|Deep)?WaterEntity", proto):
        return "deep" if "Deep" in proto else "water"
    if re.fullmatch(r"RMCMarkerAreaLabel(?:Red|Green|Blue|Cyan|Purple|Orange)?", proto):
        return "label"
    if proto == "CMDropshipDestination":
        return "pad"
    return None


def overlays(source, root):
    for block in re.finditer(r"(?m)^- proto: (\w+)$", source):
        kind = layer(block[1])
        if not kind:
            continue
        end = source.find("\n- proto:", block.end())
        data = source[block.end():end if end >= 0 else None]
        for entity in data.split("  - uid: ")[1:]:
            transform = entity.partition("    - type: Transform\n")[2].split("\n    - type:", 1)[0]
            if not re.search(rf"(?m)^      parent: {root}$", transform):
                continue
            pos = re.search(r"(?m)^      pos: ([\d.eE+-]+),([\d.eE+-]+)$", transform)
            xy = tuple(math.floor(float(n)) for n in pos.groups()) if pos else (0, 0)
            if "type: CMUTacticalMapHidden" in entity:
                yield xy, "space", None
                continue
            if kind in ("up", "down", "stairs") and re.search(
                r"access|whitelist|type: CMUZLevelLadder|locked: true|anchored: false", entity, re.I
            ):
                continue
            if kind not in ("pad", "label"):
                yield xy, kind, None
                continue
            label = re.search(r"(?m)^      name: (.+)$", entity)
            if not label or re.search(r"(?i)whitelist|forceOnForceFaction: thirdparty", entity):
                continue
            text = label[1].strip()
            if text.startswith(("'", '"')):
                text = text[1:-1].replace("''", "'").strip()
            if not text or RESTRICTED.search(text):
                continue
            yield xy, kind, text


def neighbours(point):
    x, y = point
    return (x - 1, y), (x + 1, y), (x, y - 1), (x, y + 1)


def centroid(points):
    return tuple(sum(axis) / len(axis) for axis in zip(*points))


def read_level(key, z, path):
    source = path.read_text(encoding="utf-8-sig")
    grids = re.findall(r"(?m)^grids:\n- (\d+)\n(?!- )", source)
    if len(grids) != 1 or source.count("- type: MapGrid\n") != 1:
        raise ValueError(f"{key}/{z}: verify the source grid before exporting")
    # Authored planetary grids use the same world coordinates on every level.
    root = source.split(f"  - uid: {grids[0]}\n", 1)[1].split("  - uid: ", 1)[0].split("\n- proto:", 1)[0]
    transform = root.partition("    - type: Transform\n")[2].split("\n    - type:", 1)[0]
    if "pos:" in transform or "rot:" in transform:
        raise ValueError(f"{key}/{z}: transformed grid needs alignment")
    area_grid = root.partition("    - type: AreaGrid\n")[2].split("\n    - type:", 1)[0]
    areas = {(int(x), int(y)): name for x, y, name in
             re.findall(r"(?m)^        (-?\d+),(-?\d+): ([A-Za-z]\w+)$", area_grid)}
    level = Level(dict(tiles(source)))
    hidden = set()
    labels, pads = [], []
    for point, kind, text in overlays(source, grids[0]):
        if kind == "space":
            hidden.add(point)
        elif kind == "label":
            labels.append((point, text))
        elif kind == "pad" and z == 0:
            pads.append((point, text))
        elif kind in ("up", "down", "stairs"):
            getattr(level, kind).add(point)
        elif point in level.tiles and kind in PALETTE:
            level.tiles[point] = kind

    # Avoid outlining a sensitive room with an empty hole. Merge its walls
    # into the generic floor or bedrock and omit any transit markers nearby.
    private = {pt for pt, area in areas.items() if RESTRICTED.search(area)}
    margin = private | {n for p in private for n in neighbours(p)}
    for pt in margin & level.tiles.keys():
        level.tiles[pt] = "rock" if z < 0 else "floor"
    for pt in hidden:
        level.tiles.pop(pt, None)
    level.blocked = margin | hidden | {pt for pt, name in areas.items() if re.search("Oob|OutofBounds", name, re.I)}

    # Use authored public landmarks, never infer points of interest from the
    # objects inside a building. A named unrestricted beacon can fill in an LZ.
    for pt, name in labels:
        # This general administration label is misplaced over a private room.
        # Place it on the public offices instead, without naming individual rooms.
        if key == "hopesretreat" and z == 0 and name == "OC Administration":
            office = [p for p, area in areas.items() if area == "CMUAreaRetreatOCAdminAdminOffices"
                      and p in level.tiles and p not in level.blocked]
            if not office:
                continue
            middle = centroid(office)
            pt = min(office, key=lambda p: math.dist(p, middle))
        if pt in level.tiles and pt not in margin:
            landing = z == 0 and bool(re.search(r"(?i)\bLZ(?:-?\d+)?\b(?! Tunnels)|Landing Zone", name))
            level.sites.append(Site(pt, name, landing))
    for pt, name in pads:
        if pt in level.tiles and pt not in margin and not any(
            s.landing and math.dist(pt, s.point) < 12 for s in level.sites
        ):
            level.sites.append(Site(pt, name, True))

    # Only explicitly public ground bases. A centroid represents the entire
    # compound, independent of internal room details and individual spawns.
    bases = {
        "stablegarrison": ["Joint Base Schaefer - LZ1", "Joint Base Schaefer - LZ2"],
        "StableGarrisonRedux": ["Joint Base Schaefer - LZ1", "Joint Base Schaefer - LZ2"],
        "hybrisametro": ["GOVFOR - Space Port"],
    }
    if z == 0 and key in bases:
        points = {s.name: s.point for s in level.sites}
        level.govfor = centroid([points[label] for label in bases[key]])
    elif z == 0 and key == "CMULV376BarkersLament":
        cells = [pt for pt, area in areas.items() if area.startswith("CMUAreaLV376Military")]
        if not cells:
            raise ValueError(f"{key}: missing base footprint")
        level.govfor = centroid(cells)
        level.sites.append(Site(level.govfor, "Military Base"))
    return level


def stair_centres(points):
    # One symbol per flight across its width. Long banks and terrain ramps
    # are not stairs. Pick a real tile, even for a two-wide flight.
    remaining = set(points)
    while remaining:
        first = min(remaining)
        group, pending = [], [first]
        remaining.remove(first)
        while pending:
            pt = pending.pop()
            group.append(pt)
            for other in neighbours(pt):
                if other in remaining:
                    remaining.remove(other)
                    pending.append(other)
        if len(group) <= 8:
            mid = centroid(group)
            yield min(group, key=lambda p: (math.dist(p, mid), p))


def connect(levels):
    def clear(level, point):
        return point not in level.blocked and level.tiles.get(point) not in ("rock", "wall", "glass")

    number = 0
    for z, lower in sorted(levels.items()):
        upper = levels.get(z + 1)
        if not upper:
            continue
        # CMUZLevelLadderSystem moves to the same world position one floor
        # away. Down ladders can stand over an open shaft supported from below.
        paired = lower.up & upper.down
        stairways = {p for p in lower.stairs if p in lower.tiles and clear(upper, p)
                     and any(n in upper.tiles and clear(upper, n) for n in neighbours(p))}
        for pt in sorted(paired | set(stair_centres(stairways))):
            if pt not in lower.tiles or not clear(lower, pt) or not clear(upper, pt):
                continue
            if pt not in upper.tiles and not any(n in upper.tiles and clear(upper, n) for n in neighbours(pt)):
                continue
            number += 1
            for level, dest in ((lower, z + 1), (upper, z)):
                label = f"L-{number:02d} / Z{dest:+d}" if dest else f"L-{number:02d} / Z0"
                level.sites.append(Site(pt, label, target_z=dest))
                level.tiles[pt] = "transit"


# Categorise only the wording of labels that the mapper already published.
# Manual exceptions handle local names, abbreviations and mixed-use sites.
CATEGORIES = {
    "Medical": r"medbay|medic|hospital|clinic|morgue|virology",
    "Security": r"security|precinct|presinct|marshal|nspa|^cmb\b|^(north|south) gate",
    "Command": r"admin|operations|affairs|city hall|embassy|ambassador|cic\b|comm(s|unications)|military base",
    "Logistics": r"cargo|logistics|depot|storage|shipping|loading|ware ?house|hang[ae]r|garage|car park|"
                 r"arrivals|departures|dock |space ?port|starport|freight|monorail|gas station",
    "Industrial": r"engine|reactor|mine|shaft|ming?\b|mining|hydro|power|atmos|generator|coolant|refin|factory|"
                  r"solar|geothermal|construction|maintenance|filtration|disposal|waste|treatment|dam\b|"
                  r"research|lab\b|laboratory|robotics|workshop|dig site|excavation|lumbermill|data center",
    "Civil": r"school|academy|bar\b|grill|kitchen|pizza|casino|canteen|dorm|restaurant|apartments|hotel|breakroom|"
             r"mansion|condos|mess\b|housing|habitation|living|residen|store|mart|mall|chapel|church|theatre|"
             r"library|b-ball|bathrooms|pool\b|fitness|office|community|farm|fishery|botan|greenhouse|journalist",
}
CORRECTIONS = {
    "Medical": {"Nova Medica"},
    "Security": {"Crisis Center", "ERO"},
    "Command": {"Records", "Corporate Dome", "Weyland-Yutani Corporate Dome", "Core Monitoring"},
    "Logistics": {"Junk Yard", "EVA"},
    "Industrial": {"We-Yu Dynagrid", "Seegson - Synthetic Control"},
    "Civil": {"Bank", "The Drunk Carp", "The Lava Lamp", "WeYBurger", "Researcher Quarters", "Research Habitation",
              "Research Hab Interior", "Old Seegson - Habitation Complex", "Cave Camp"},
}


def category(site):
    if site.landing:
        return None
    if site.target_z is not None:
        return "Transit"
    for kind, names in CORRECTIONS.items():
        if site.name in names:
            return kind
    for kind, pattern in CATEGORIES.items():
        if re.search(pattern, site.name, re.I):
            return kind
    return None


def render(key, paths):
    levels = {z: read_level(key, z, path) for z, path in paths.items()}
    connect(levels)
    # Keep a single extent and pixel origin. A mouse position, marker or ruler
    # does not move when switching levels. Tile Y increases towards screen top.
    points = set().union(*(level.tiles.keys() for level in levels.values()))
    xs, ys = zip(*points)
    west, north = min(xs), max(ys)
    width, height = max(xs) - west + 1, north - min(ys) + 1
    if min(width, height) < 8 or max(width, height) > 2048:
        raise ValueError(f"{key}: check survey bounds")

    def position(point):
        x, y = point
        return f'"{(x - west + 0.5) / width:.6f},{(north - y + 0.5) / height:.6f}"'

    images = {}
    lines = ["- type: cmuLobbySurvey", f"  id: {key}"]
    for z in [0, *sorted(levels.keys() - {0})]:
        level = levels[z]
        if not level.tiles or (z and not any(site.target_z is not None for site in level.sites)):
            raise ValueError(f"{key}/{z}: review empty or unreachable public level")
        name = f"{key}_z{z}.png" if z else f"{key}.png"
        image = Image.new("RGBA", (width, height))
        pixels = image.load()
        for (x, y), material in level.tiles.items():
            if material == "rock" and any(level.tiles.get(n) != material for n in neighbours((x, y))):
                material = "rock_edge"
            pixels[x - west, north - y] = PALETTE[material]
        images[name] = image
        indent = "    " if z else "  "
        if z:
            lines.append(f"  - z: {z}")
        lines.append(f"{indent}texture: /Textures/CMU14/Lobby/Survey/{name}")
        if level.govfor:
            lines.append(indent + "govfor: " + position(level.govfor))
        lines.append(indent + ("sites:" if level.sites else "sites: []"))
        for site in sorted(level.sites, key=lambda s: (not s.landing, s.target_z is not None, s.name, s.point)):
            lines.extend([indent + "- name: " + json.dumps(site.name, ensure_ascii=False),
                          indent + "  position: " + position(site.point),
                          indent + "  landing: " + str(site.landing).lower()])
            if kind := category(site):
                lines.append(indent + "  kind: " + kind)
            if site.target_z is not None:
                lines.append(indent + f"  targetZ: {site.target_z}")
        if z == 0 and len(levels) > 1:
            lines.append("  levels:")
    print(f"{key}: {width}x{height}", *(f"z{z}={len(level.sites)}" for z, level in sorted(levels.items())))
    return images, "\n".join(lines)


def main():
    data = {}
    images = {}
    for key, paths in maps():
        if key in data:
            raise ValueError(f"Duplicate gameMap: {key}")
        textures, data[key] = render(key, paths)
        if images.keys() & textures.keys():
            raise ValueError(f"{key}: duplicate survey texture")
        images.update(textures)
    if not data:
        raise ValueError("No planet gameMap prototypes")
    SURVEYS.mkdir(parents=True, exist_ok=True)
    stale = {file.name for file in SURVEYS.glob("*.png")} - images.keys()
    if stale:
        raise ValueError(f"Remove obsolete survey textures after reviewing changed paths: {sorted(stale)}")
    for name, image in images.items():
        image.save(SURVEYS / name, compress_level=9)
    header = "# Generated by Content.CMU/Tools/LobbySurvey/generate.py from CMU14 maps.\n"
    (MAPS / "lobby_survey.yml").write_text(
        header + "\n\n".join(data.values()) + "\n", encoding="utf-8", newline="\n")
    names = list(images)
    (SURVEYS / "attributions.yml").write_text(
        f"- files: {json.dumps(names)}\n"
        '  license: "CC-BY-SA-3.0"\n'
        '  copyright: "RussianCM contributors. Generated overviews of CMU14 planet layouts by the RussianCM, AU14 and RMC14 map contributors."\n'
        '  source: "https://github.com/flex5hybrid/RussianCM/tree/master/Content.CMU/Resources/Maps/CMU14/Planets"\n',
        encoding="utf-8", newline="\n")


if __name__ == "__main__":
    main()
