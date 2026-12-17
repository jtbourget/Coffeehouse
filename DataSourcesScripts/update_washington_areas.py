"""
Refreshes the Washington data in Coffeehouse.Api/BallotData, which matches voters to their local races:

- WashingtonDistricts.json: the state's code for each local district, by county number and name.
- WashingtonPrecincts.json.gz: boundaries of every precinct piece, with the codes of the local districts it is in.

Both come from the Secretary of State. Counties split precincts so that everyone in a piece votes on the same races.

The state publishes a new list of districts after each primary and general election. Its site refuses automated downloads
from Python, so first save these two files with a browser:

- "Districts with Precinct Associations" from the election's page, under
  https://www.sos.wa.gov/elections/data-research/election-data-and-maps/election-results-and-voters-pamphlets
- The newest "Statewide Splits" map from
  https://www.sos.wa.gov/elections/data-research/election-data-and-maps/precinct-shapefiles

Then run:

    python DataSourcesScripts/update_washington_areas.py <districts.xlsx> <splits.zip>

The current data is from 2026-08-03_Districts-Precincts.xlsx and Statewide_Splits_2026General.zip.
"""

import collections
import gzip
import json
import math
import os
import struct
import sys
import zipfile

import openpyxl

OUTPUT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "Coffeehouse.Api", "BallotData")

# In the order of the state's county numbers: 01, 02 and so on.
COUNTIES = """Adams,Asotin,Benton,Chelan,Clallam,Clark,Columbia,Cowlitz,Douglas,Ferry,Franklin,Garfield,Grant,Grays Harbor,Island,
Jefferson,King,Kitsap,Kittitas,Klickitat,Lewis,Lincoln,Mason,Okanogan,Pacific,Pend Oreille,Pierce,San Juan,Skagit,Skamania,Thurston,
Spokane,Stevens,Snohomish,Wahkiakum,Walla Walla,Whatcom,Whitman,Yakima""".replace("\n", "").split(",")
NUMBERS = {name: f"{i:02d}" for i, name in enumerate(COUNTIES, 1)}

# Precincts, legislative, congressional, court and tax districts have no local races.
NOT_LOCAL = ("PRE", "LEG", "CON", "JUD", "TAX", "MI1")

SCALE = 100_000  # Five decimals, about one meter.
TOLERANCE = 2.0  # Meters. Boundary points closer than this to a straight line are dropped.
METERS_PER_DEGREE = 111_320
NARROWING = math.cos(math.radians(47.4))  # A degree of longitude is this much shorter than one of latitude.


def clean(text):
    return " ".join(str(text or "").upper().split())


def read_districts(file):
    """Returns the code of each district by county and name, and the districts each precinct piece is in."""
    rows = openpyxl.load_workbook(file, read_only=True).worksheets[0].iter_rows(values_only=True)
    header = list(next(rows))
    county, code, name, piece = (header.index(h) for h in ("County", "DistrictCode", "DistrictName", "PrecinctPart"))
    names, pieces = collections.defaultdict(set), collections.defaultdict(set)
    for row in rows:
        if row[county] in NUMBERS and row[code] and not row[code].startswith(NOT_LOCAL):
            number = NUMBERS[row[county]]
            names[number, clean(row[name])].add(row[code])
            pieces[number, clean(row[piece])].add(row[code])
    return names, pieces


def simplify(points):
    """Drops points that barely change the line (Douglas-Peucker)."""
    keep, stack = {0, len(points) - 1}, [(0, len(points) - 1)]
    while stack:
        first, last = stack.pop()
        (ax, ay), (bx, by) = points[first], points[last]
        dx, dy = bx - ax, by - ay
        length = dx * dx + dy * dy
        worst, at = TOLERANCE, None
        for i in range(first + 1, last):
            px, py = points[i][0] - ax, points[i][1] - ay
            along = max(0, min(1, (px * dx + py * dy) / length)) if length else 0
            distance = math.hypot(px - along * dx, py - along * dy)
            if distance > worst:
                worst, at = distance, i
        if at:
            keep.add(at)
            stack += [(first, at), (at, last)]
    return [points[i] for i in sorted(keep)]


def compact(ring):
    """Returns a ring as whole numbers: the first point, then the steps between points."""
    values, last = [], (0, 0)
    for x, y in simplify([(lng * METERS_PER_DEGREE * NARROWING, lat * METERS_PER_DEGREE) for lng, lat in ring]):
        point = (round(x / METERS_PER_DEGREE / NARROWING * SCALE), round(y / METERS_PER_DEGREE * SCALE))
        if values and point == last:
            continue
        values += [point[0] - last[0], point[1] - last[1]]
        last = point
    return values


def read_map(file):
    """Yields the county number, name and boundaries of each precinct piece."""
    with zipfile.ZipFile(file) as archive:
        files = {name[-4:].lower(): name for name in archive.namelist()}
        assert archive.read(files[".prj"]).startswith(b"GEOGCS"), "The map isn't in degrees"
        shapes, table = archive.read(files[".shp"]), archive.read(files[".dbf"])

    count, header, size = struct.unpack("<IHH", table[4:12])
    fields, offset, start = {}, 1, 32
    while table[start] != 13:
        name = table[start:start + 11].split(b"\0")[0].decode()
        fields[name] = (offset, offset + table[start + 16])
        offset, start = fields[name][1], start + 32

    position = 100
    for i in range(count):
        row = table[header + i * size:header + (i + 1) * size]
        piece, county = (row[slice(*fields[f])].decode("utf-8", "replace").strip() for f in ("PPartName", "CountyName"))
        length = 2 * struct.unpack(">i", shapes[position + 4:position + 8])[0]
        record = shapes[position + 8:position + 8 + length]
        position += 8 + length
        kind = struct.unpack("<i", record[:4])[0]
        if kind == 0:
            continue  # No boundaries.
        assert kind in (5, 15, 25), "Not a polygon"
        parts, points = struct.unpack("<2i", record[36:44])
        starts = [*struct.unpack(f"<{parts}i", record[44:44 + 4 * parts]), points]
        values = struct.unpack(f"<{2 * points}d", record[44 + 4 * parts:44 + 4 * parts + 16 * points])
        line = list(zip(values[::2], values[1::2]))
        rings = [compact(line[a:b]) for a, b in zip(starts, starts[1:])]
        yield NUMBERS[county], clean(piece), [r for r in rings if len(r) >= 8]


def main(districts, splits):
    names, pieces = read_districts(districts)
    rows, unknown = [], 0
    for county, piece, rings in read_map(splits):
        codes = pieces.get((county, piece))
        unknown += not codes
        # A piece that isn't in the list has no districts, so voters there see no local races instead of wrong ones.
        rows.append({"districts": [f"county:{county}", *sorted(codes)] if codes else [], "rings": rings})

    table = {number: {"name": name, "districts": {}} for name, number in NUMBERS.items()}
    for (county, name), codes in sorted(names.items()):
        if len(codes) == 1:  # Otherwise the name doesn't say which district it is.
            table[county]["districts"][name] = next(iter(codes))

    with open(os.path.join(OUTPUT, "WashingtonPrecincts.json.gz"), "wb") as f:
        f.write(gzip.compress(json.dumps(rows, separators=(",", ":")).encode(), 9, mtime=0))
    with open(os.path.join(OUTPUT, "WashingtonDistricts.json"), "w", encoding="utf-8", newline="\n") as f:
        json.dump(table, f, indent=0)
        f.write("\n")
    print(f"Saved {len(rows)} precinct pieces, {unknown} without districts, and {sum(len(c['districts']) for c in table.values())} district names")


if __name__ == "__main__":
    if len(sys.argv) != 3:
        sys.exit(__doc__)
    main(*sys.argv[1:])
