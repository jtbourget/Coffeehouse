"""
Refreshes OklahomaAreas.json and OklahomaWards.json.gz in Coffeehouse.Api/BallotData, which match Oklahoma's local races to
voters.

- School districts and cities come from the Census Bureau's TIGERweb, by the same codes Geocodio gives for an address.
  The State Election Board's lists name them ("HINTON PUBLIC SCHOOLS", "CITY OF YUKON"), so the names are kept too.
- Wards come from the University of Oklahoma Center for Spatial Analysis, which keeps them with the State Election Board
  and the State Department of Education. A school district whose board is elected by the voters of each zone ("Office")
  gets its zones on the map; one whose zones only say where members live ("At-Large"), and districts without zones, are
  voted on by the whole district. Cities are the same: "By Ward" cities get their wards on the map, "At Large" ones
  don't, and ward races in cities not on the list are left out.

Run it after cities and school districts redraw their wards, and when school districts merge:

    python DataSourcesScripts/update_oklahoma_areas.py
"""

import gzip
import json
import os
import re
import urllib.parse
import urllib.request

from update_washington_areas import compact

OUTPUT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "Coffeehouse.Api", "BallotData")

TIGER = "https://tigerweb.geo.census.gov/arcgis/rest/services/TIGERweb"
# Unified and elementary school districts, and incorporated places, in the current vintage.
SCHOOL_LAYERS = [f"{TIGER}/School/MapServer/0", f"{TIGER}/School/MapServer/2"]
PLACES = f"{TIGER}/Places_CouSub_ConCity_SubMCD/MapServer/4"

OU = "https://services.arcgis.com/3xOwF6p0r7IHIjfn/arcgis/rest/services"
SCHOOL_WARDS = f"{OU}/School_District_Wards/FeatureServer/0"
CITY_WARDS = f"{OU}/Municipal_Wards/FeatureServer/0"

# OU's names for the districts whose TIGER names differ.
SCHOOL_ALIASES = {"Mid-Del City": "Midwest City-Del City Schools"}


def download(url):
    request = urllib.request.Request(url, headers={"User-Agent": "Coffeehouse ballot data refresh"})
    with urllib.request.urlopen(request, timeout=300) as response:
        return json.loads(response.read())


def query(layer, where, fields, geometry=False):
    """Returns every feature of a layer, a page at a time."""
    features, offset = [], 0
    while True:
        params = {"where": where, "outFields": fields, "returnGeometry": str(geometry).lower(), "f": "json",
                  "resultOffset": offset, "resultRecordCount": 1000, "orderByFields": fields.split(",")[0]}
        if geometry:
            params.update(outSR=4326, geometryPrecision=6)
        data = download(f"{layer}/query?{urllib.parse.urlencode(params)}")
        assert "error" not in data, data
        features += data["features"]
        if not data.get("exceededTransferLimit"):
            return features
        offset += len(data["features"])


def school_key(name):
    """The same key OklahomaAreas.cs makes: "HINTON PUBLIC SCHOOLS" and "Hinton Public Schools" are "HINTON"."""
    name = name.upper().replace("&", " AND ")
    name = re.sub(r"\b(PUBLIC SCHOOLS?|SCHOOLS?|SCHOOL DISTRICT|PS|UNIFIED DIST(RICT)?|UNIFIED)\b", " ", name)
    return re.sub(r"[^A-Z0-9]", "", name)


def main():
    schools = {}
    for layer in SCHOOL_LAYERS:
        for feature in query(layer, "STATE='40'", "GEOID,NAME"):
            schools[feature["attributes"]["NAME"]] = feature["attributes"]["GEOID"]
    print(f"{len(schools)} school districts")

    # BASENAME is "Yukon", where NAME is "Yukon city".
    places = {f["attributes"]["BASENAME"]: f["attributes"]["PLACE"] for f in query(PLACES, "STATE='40'", "PLACE,BASENAME")}
    assert len(places) == len(query(PLACES, "STATE='40'", "PLACE")), "Two cities or towns have the same name"
    print(f"{len(places)} cities and towns")

    by_key = {}
    for name, geoid in schools.items():
        by_key.setdefault(school_key(name), set()).add(geoid)

    shapes, zoned = [], set()
    for feature in query(SCHOOL_WARDS, "VOTE_BY='Office'", "SD_NAME,SD_SUB", geometry=True):
        name = feature["attributes"]["SD_NAME"]
        matches = by_key.get(school_key(SCHOOL_ALIASES.get(name, name)), set())
        assert len(matches) == 1, f"School district {name} matches {matches}"
        geoid = next(iter(matches))
        zone = int(feature["attributes"]["SD_SUB"])
        zoned.add(geoid)
        shapes.append(([f"school:{geoid}:{zone}"], feature["geometry"]["rings"]))
    print(f"{len(zoned)} school districts elected by zone")

    cities = {}
    for feature in query(CITY_WARDS, "1=1", "MUNI_CODE,WARD_CODE,VOTING_TYPE,MUNI_NAME", geometry=True):
        a = feature["attributes"]
        code, voting = a["MUNI_CODE"], (a["VOTING_TYPE"] or "").strip()
        if voting not in ("By Ward", "At Large"):
            print(f"Skipped {a['MUNI_NAME']}: voting type {voting!r}")
            continue
        assert cities.get(code, voting) == voting, f"{a['MUNI_NAME']} has two voting types"
        cities[code] = voting
        if voting == "By Ward":
            shapes.append(([f"city:{code}:ward:{int(a['WARD_CODE'])}"], feature["geometry"]["rings"]))
    print(f"{sum(v == 'By Ward' for v in cities.values())} cities elected by ward, "
          f"{sum(v == 'At Large' for v in cities.values())} at large")

    with open(os.path.join(OUTPUT, "OklahomaAreas.json"), "w", encoding="utf-8", newline="\n") as file:
        json.dump({
            "schools": dict(sorted(schools.items())),
            "places": dict(sorted(places.items())),
            "zonedSchools": sorted(zoned),
            "wardCities": {code: voting == "By Ward" for code, voting in sorted(cities.items())},
        }, file, indent=0)
        file.write("\n")

    path = os.path.join(OUTPUT, "OklahomaWards.json.gz")
    with gzip.open(path, "wt", encoding="utf-8") as file:
        json.dump([{"areas": areas, "rings": [compact(r) for r in rings]} for areas, rings in shapes], file, separators=(",", ":"))
    print(f"OklahomaWards.json.gz: {len(shapes)} shapes, {os.path.getsize(path) // 1024} KB")


if __name__ == "__main__":
    main()
