"""
Refreshes the Minnesota area data in Coffeehouse.Api/BallotData, which matches voters to their local races:

- MinnesotaPrecincts.json.gz: precinct boundaries with each precinct's ward and districts, from the Secretary of State.
- MinnesotaSchoolDistricts.json: the state's number for each federal school district code, from the NCES.

Run it before each election, because cities and counties move their boundaries:

    python DataSourcesScripts/update_minnesota_areas.py
"""

import gzip
import json
import os
import urllib.parse
import urllib.request

PRECINCTS = "https://enterprise.gisdata.mn.gov/aghost/rest/services/us_mn_state_sos/bdry_votingdistricts/FeatureServer/0/query"
SCHOOLS = "https://educationdata.urban.org/api/v1/school-districts/ccd/directory/2023/?fips=27"
OUTPUT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "Coffeehouse.Api", "BallotData")

# Output name: field in the state's data.
FIELDS = {
    "county": "countycode", "city": "mcdfips", "ward": "ward", "commissioner": "ctycomdist", "soil": "swcdist_n",
    "hospital": "hospdist_n", "park": "parkdist", "parkName": "parkdist_n",
}
SCALE = 100_000  # Five decimals, about one meter.


def get(url, **query):
    with urllib.request.urlopen(url + ("?" + urllib.parse.urlencode(query) if query else ""), timeout=300) as response:
        return json.load(response)


def compact(ring):
    """Returns a ring as whole numbers: the first point, then the steps between points."""
    values, last = [], (0, 0)
    for lng, lat in ring:
        point = (round(lng * SCALE), round(lat * SCALE))
        if values and point == last:
            continue
        values += [point[0] - last[0], point[1] - last[1]]
        last = point
    return values


def precincts():
    total = get(PRECINCTS, where="1=1", returnCountOnly="true", f="json")["count"]
    found = []
    while len(found) < total:
        page = get(PRECINCTS, where="1=1", outFields=",".join(FIELDS.values()), outSR=4326, geometryPrecision=6,
                   orderByFields="objectid", resultOffset=len(found), resultRecordCount=1000, f="geojson")["features"]
        assert page, f"Only {len(found)} of {total} precincts were returned"
        for feature in page:
            row = {name: (feature["properties"][field] or "").strip() for name, field in FIELDS.items()}
            shape = feature["geometry"]
            polygons = shape["coordinates"] if shape["type"] == "MultiPolygon" else [shape["coordinates"]]
            row = {name: value for name, value in row.items() if value}
            row["rings"] = [compact(ring) for polygon in polygons for ring in polygon]
            found.append(row)
    return found


def school_districts():
    data = get(SCHOOLS)
    assert data["next"] is None, "The school district list has more pages"
    # "MN-030001" is type 03, number 0001. Types 01 to 03 are the districts with elected boards.
    numbers = {d["leaid"]: d["state_leaid"][3:] for d in data["results"]}
    return {lea: number for lea, number in sorted(numbers.items()) if number[:2] in ("01", "02", "03")}


def main():
    rows, schools = precincts(), school_districts()
    with open(os.path.join(OUTPUT, "MinnesotaPrecincts.json.gz"), "wb") as f:
        f.write(gzip.compress(json.dumps(rows, separators=(",", ":")).encode(), 9, mtime=0))
    with open(os.path.join(OUTPUT, "MinnesotaSchoolDistricts.json"), "w", encoding="utf-8", newline="\n") as f:
        json.dump(schools, f, indent=0)
        f.write("\n")
    print(f"Saved {len(rows)} precincts and {len(schools)} school districts")


if __name__ == "__main__":
    main()
