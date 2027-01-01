"""
Refreshes the South Carolina data in Coffeehouse.Api/BallotData, which matches voters to their local races:

- SouthCarolinaAreas.json: each county's solicitor circuit, and the towns, town council districts, school districts and
  school board seats that races can be for, with their names.
- SouthCarolinaMap.json.gz: the boundaries of county council districts, towns, town council districts, school districts
  and school board seats.

Everything comes from the Revenue and Fiscal Affairs Office's statewide maps (gis.state.sc.us, Boundaries_Districts), which
it updates as counties, towns and the legislature redraw districts and towns annex land. Run it after redistricting, and
before each November's town elections:

    python DataSourcesScripts/update_south_carolina_areas.py
"""

import collections
import gzip
import json
import os
import re
import urllib.parse
import urllib.request

from update_washington_areas import compact

OUTPUT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "Coffeehouse.Api", "BallotData")
LAYERS = "https://gis.state.sc.us/arcgis/rest/services/Boundaries_Districts"

# School districts known by a town's name, as the candidate lists often call them.
SCHOOL_NAMES = {
    ("york", 1): ["York"],
    ("york", 2): ["Clover"],
    ("york", 3): ["Rock Hill"],
    ("york", 4): ["Fort Mill"],
    ("greenwood", 51): ["Ware Shoals"],
    ("greenwood", 52): ["Ninety Six"],
    ("lexington", 5): ["Lexington-Richland", "Lexington Richland"],
}

# School districts that reach into a second county, whose races that county's office can list.
SCHOOL_COUNTIES = {("lexington", 5): ["lexington", "richland"]}


def download(url):
    request = urllib.request.Request(url, headers={"User-Agent": "Coffeehouse ballot data refresh"})
    with urllib.request.urlopen(request, timeout=300) as response:
        return response.read()


def read_layer(service, fields, geometry=True):
    """Yields each feature's attributes and, if asked, rings in degrees."""
    offset = 0
    while True:
        query = urllib.parse.urlencode({
            "where": "1=1", "outFields": fields, "outSR": 4326, "geometryPrecision": 6, "returnGeometry": str(geometry).lower(),
            "orderByFields": "OBJECTID", "resultOffset": offset, "resultRecordCount": 500, "f": "json"})
        data = json.loads(download(f"{LAYERS}/{service}/FeatureServer/0/query?{query}"))
        assert "error" not in data, f"{service}: {data.get('error')}"
        features = data["features"]
        for feature in features:
            yield feature["attributes"], (feature.get("geometry") or {}).get("rings")
        if not data.get("exceededTransferLimit") and len(features) < 500:
            return
        offset += len(features)


def slug(name):
    """"St. George" becomes "stgeorge", like SouthCarolinaAreas.Slug in the API."""
    return re.sub("[^a-z]", "", (name or "").lower())


def county_slug(name):
    return slug(re.sub(r"\s+county$", "", (name or "").strip(), flags=re.I))


def main():
    shapes, counties, towns, schools = [], {}, {}, {}

    # Counties and their solicitor circuits, which are whole counties.
    for attributes, _ in read_layer("Circuit_Court_Districts", "County,Circuit_Num", geometry=False):
        name = attributes["County"].strip().title().replace("Mccormick", "McCormick")
        counties[county_slug(name)] = {"name": name, "circuit": int(attributes["Circuit_Num"])}
    assert len(counties) == 46, f"South Carolina has 46 counties, not {len(counties)}"

    councils = collections.defaultdict(set)
    for attributes, rings in read_layer("County_Council_Districts", "County,District"):
        county, district = county_slug(attributes["County"]), str(attributes["District"]).strip()
        assert county in counties and district.isdigit(), attributes
        councils[county].add(int(district))
        shapes.append(([f"county:{county}:council:{int(district)}"], rings))

    # Towns, then the districts of towns that elect council members by district.
    for attributes, rings in read_layer("Municipalities", "CITY_NAME,CNAME,COUNTY_NAM"):
        town = slug(attributes["CITY_NAME"])
        name = (attributes["CNAME"] or attributes["CITY_NAME"].title()).strip()
        entry = towns.setdefault(town, {"id": f"city:{town}", "name": name, "county": county_slug(attributes["COUNTY_NAM"]), "districts": set()})
        shapes.append(([entry["id"]], rings))
    for attributes, rings in read_layer("Municipal_Council_Districts", "Municipali,DISTRICT,County"):
        name, county = slug(attributes["Municipali"]), county_slug(attributes["County"])
        # "HILTON HEAD" is the Town of Hilton Head Island, and "FORTMILL" is Fort Mill.
        matches = [t for t in towns if t == name] or [t for t in towns if t.startswith(name) and towns[t]["county"] == county]
        assert len(matches) == 1, f"No single town for {attributes}"
        district = str(attributes["DISTRICT"]).strip()
        assert district.isdigit(), attributes
        towns[matches[0]]["districts"].add(int(district))
        shapes.append(([f"{towns[matches[0]]['id']}:district:{int(district)}"], rings))

    # School districts, numbered as the state numbers them within a county.
    def school_key(name, county=None):
        """("anderson", 1) for "Anderson School District 1"; the number is None in a county with one district."""
        county = county or next(c for c in sorted(counties, key=len, reverse=True) if slug(name).startswith(c))
        number = re.findall(r"\d+", name)
        if number:
            return county, int(number[-1])
        # "Ware Shoals School District" is Greenwood 51.
        for key, names in SCHOOL_NAMES.items():
            if key[0] == county and any(n.lower() in name.lower() for n in names):
                return key
        return county, None

    districts = []
    for attributes, rings in read_layer("School_Districts", "SD_Name"):
        districts.append((school_key(attributes["SD_Name"]), attributes["SD_Name"].strip(), rings))
    per_county = collections.Counter(county for (county, _), _, _ in districts)
    for (county, number), name, rings in districts:
        school = f"school:{county}" if per_county[county] == 1 else f"school:{county}:{number}"
        schools[school] = {"id": school, "name": name, "county": county, "counties": SCHOOL_COUNTIES.get((county, number), [county]), "number": number,
                           "names": SCHOOL_NAMES.get((county, number), []), "seats": {}}
        shapes.append(([school], rings))

    for attributes, rings in read_layer("School_Board_Districts", "County,SchoolDist,SchoolBoar"):
        board = re.sub(r"\s+", " ", attributes["SchoolBoar"] or "").strip()
        if re.search(r"at[ -]large", board, re.I):
            continue  # Elected by the whole school district, whose boundary is already on the map.
        county = county_slug(attributes["County"])
        key = school_key(attributes["SchoolDist"], county)
        school = f"school:{county}" if per_county[county] == 1 else f"school:{county}:{key[1]}"
        assert school in schools, f"No school district for {attributes}"
        seat = int(re.findall(r"\d+", board)[-1])
        schools[school]["seats"][str(seat)] = f"{'Area' if 'Area' in board else 'District'} {seat}"
        shapes.append(([f"{school}:seat:{seat}"], rings))

    areas = {
        "counties": counties,
        "councils": {county: sorted(numbers) for county, numbers in sorted(councils.items())},
        "towns": sorted(({**t, "districts": sorted(t["districts"])} for t in towns.values()), key=lambda t: t["id"]),
        "schools": sorted(({**s, "seats": dict(sorted(s["seats"].items(), key=lambda x: int(x[0])))} for s in schools.values()), key=lambda s: s["id"]),
    }
    with open(os.path.join(OUTPUT, "SouthCarolinaAreas.json"), "w", encoding="utf-8") as file:
        json.dump(areas, file, indent=1, ensure_ascii=False)
        file.write("\n")

    path = os.path.join(OUTPUT, "SouthCarolinaMap.json.gz")
    with gzip.open(path, "wt", encoding="utf-8") as file:
        json.dump([{"areas": a, "rings": [compact(r) for r in rings]} for a, rings in shapes if rings], file, separators=(",", ":"))
    print(f"{len(counties)} counties, {sum(len(v) for v in councils.values())} council districts, {len(towns)} towns "
          f"({sum(len(t['districts']) for t in towns.values())} town districts), {len(schools)} school districts "
          f"({sum(len(s['seats']) for s in schools.values())} seats)")
    print(f"SouthCarolinaMap.json.gz: {len(shapes)} shapes, {os.path.getsize(path) // 1024} KB")


if __name__ == "__main__":
    main()
