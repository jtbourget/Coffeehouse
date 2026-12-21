"""
Refreshes the Virginia data in Coffeehouse.Api/BallotData, which matches voters to their local races:

- VirginiaAreas.json: census codes of counties, independent cities and towns, and the names of each one's districts.
- VirginiaPrecincts.json.gz: boundaries of every precinct, with the districts it votes in.

The boundaries come from the Department of Elections. Its map names districts differently than its candidate lists do, so
which districts a precinct votes in comes from the official results of past elections instead.

Run it when the state changes its maps, and after each November election:

    python DataSourcesScripts/update_virginia_areas.py
"""

import collections
import csv
import gzip
import io
import json
import math
import os
import re
import struct
import time
import urllib.parse
import urllib.request
import zipfile

from update_washington_areas import compact

OUTPUT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "Coffeehouse.Api", "BallotData")

SITE = "https://www.elections.virginia.gov"
MAPS = SITE + "/casting-a-ballot/redistricting/gis/"
RESULTS = "https://enr.elections.virginia.gov"
PLACES = "https://www2.census.gov/geo/docs/maps-data/data/gazetteer/2025_Gazetteer/2025_gaz_place_51.txt"

EARTH_RADIUS = 6_378_137  # Of the map's projection (Web Mercator).


def download(url):
    with urllib.request.urlopen(urllib.parse.quote(url, safe=":/?&=%"), timeout=300) as response:
        return response.read()


def clean(text):
    """VirginiaAreas.cs cleans names the same way, so change both together."""
    return " ".join(re.sub(r"[.']", "", text.upper().replace("&", " AND ")).split())


def read_results():
    """Yields each November election's results since the districts were redrawn in 2021, oldest first."""
    state = json.loads(download(f"{RESULTS}/results/public/api/jurisdictions/virginia"))
    for election in sorted(state["elections"], key=lambda e: e["electionDate"]):
        if not election["electionDate"][5:7] == "11":
            continue
        details = json.loads(download(f"{RESULTS}/results/public/api/elections/virginia/{election['publicElectionId']}"))
        file = next(r["blobName"] for c in details["publicReportCategories"] for r in c["reports"] if r["reportName"] == "Election Results")
        # Some candidates' names aren't valid UTF-8. They aren't used.
        text = download(f"{RESULTS}/cdn/results/{state['id']}/{file}").decode("utf-8-sig", "replace")
        yield election["electionDate"], csv.DictReader(io.StringIO(text))


def read_districts():
    """Returns the localities' codes, and the precincts that last voted in each district, by locality and name."""
    codes, districts = {}, {}
    for day, rows in read_results():
        voted = collections.defaultdict(set)
        for row in rows:
            locality, code = clean(row["LocalityName"]), row["LocalityCode"]
            assert codes.setdefault(locality, code) == code, locality
            # "Galax City, Grayson County" is an office shared by two localities. Wards of towns don't follow precincts.
            if row["DistrictType"] != "other" or "," in row["DistrictName"] or re.search("Town Council|Mayor|Recorder", row["OfficeTitle"]):
                continue
            if row["PrecinctId"].isdigit() and int(row["TOTAL_VOTES"] or 0) > 0:
                voted[code, clean(row["DistrictName"])].add(row["PrecinctId"].zfill(4))
        districts.update(voted)
        print(day, len(voted), "districts")
    return codes, districts


def read_map(file):
    """Yields the locality, number, district number and boundaries of each precinct."""
    with zipfile.ZipFile(io.BytesIO(file)) as archive:
        files = {name[-4:].lower(): name for name in archive.namelist()}
        assert b"Web_Mercator" in archive.read(files[".prj"]), "The map has another projection"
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
        # The state uses two sets of column names.
        locality, precinct, district = (row[slice(*(fields.get(a) or fields[b]))].decode("utf-8", "replace").strip()
                                        for a, b in (("LocalityFI", "LocFIPS"), ("PrecinctFI", "PrecinctFI"), ("Election_1", "ElDistNum")))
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
        line = [(math.degrees(x / EARTH_RADIUS), math.degrees(2 * math.atan(math.exp(y / EARTH_RADIUS)) - math.pi / 2))
                for x, y in zip(values[::2], values[1::2])]
        rings = [compact(line[a:b]) for a, b in zip(starts, starts[1:])]
        yield locality, precinct[-4:], district, [r for r in rings if len(r) >= 8]


def read_precincts():
    page = download(MAPS).decode()
    for path in sorted(set(re.findall(r'"(/media/redistricting/gis/[^"]+\.zip)"', page))):
        yield from read_map(download(SITE + path))
        time.sleep(0.5)


def main():
    codes, districts = read_districts()
    precincts = list(read_precincts())
    assert {p[0] for p in precincts} == set(codes.values()), "A locality's map is missing"

    numbers = {(locality, precinct): district for locality, precinct, district, _ in precincts}
    everywhere = {(code, precinct) for (code, _), members in districts.items() for precinct in members}
    rows, added = [], []
    for locality, precinct, number, rings in precincts:
        own = sorted(name for (code, name), members in districts.items() if code == locality and precinct in members)
        if (locality, precinct) not in everywhere:
            # A new precinct votes in the districts shared by every other precinct with its district number.
            others = [{name for (code, name), members in districts.items() if code == locality and other in members}
                      for (code, other), n in numbers.items() if code == locality and n == number and (code, other) in everywhere]
            own = sorted(set.intersection(*others)) if others else []
            added += [(locality, precinct, own)] if own else []
        rows.append({"districts": [f"county:{locality}", *(f"county:{locality}:{name}" for name in own)], "rings": rings})

    used = {d for row in rows for d in row["districts"]}
    towns = {}
    for line in download(PLACES).decode("utf-8-sig").splitlines()[1:]:
        columns = [c.strip() for c in line.split("|" if "|" in line else "\t")]
        name = next(c for c in columns if re.search(r" (town|city|CDP)$", c))
        if name.endswith(" town"):
            towns[clean(name[:-5])] = next(c for c in columns if re.fullmatch(r"51\d{5}", c))[2:]

    table = {
        "localities": codes,
        "towns": towns,
        "districts": {code: sorted(name for (c, name) in districts if c == code and f"county:{code}:{name}" in used)
                      for code in sorted(codes.values())},
    }
    with open(os.path.join(OUTPUT, "VirginiaPrecincts.json.gz"), "wb") as f:
        f.write(gzip.compress(json.dumps(rows, separators=(",", ":")).encode(), 9, mtime=0))
    with open(os.path.join(OUTPUT, "VirginiaAreas.json"), "w", encoding="utf-8", newline="\n") as f:
        json.dump(table, f, indent=0)
        f.write("\n")
    print(f"Saved {len(rows)} precincts, {len(added)} of them new, {sum(map(len, table['districts'].values()))} districts and {len(towns)} towns")
    print("New precincts:", added)


if __name__ == "__main__":
    main()
