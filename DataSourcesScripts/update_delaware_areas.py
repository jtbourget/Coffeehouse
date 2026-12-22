"""
Refreshes the Delaware maps in Coffeehouse.Api/BallotData, which match voters to their local races:

- DelawareCounties.json.gz: every election district (Delaware's precincts), with its county and its New Castle County
  Council, Kent County Levy Court or Sussex County Council district.
- DelawareSchools.json.gz: school districts, and Indian River's representative districts (the only board elected by district).
- DelawareWilmington.json.gz: City of Wilmington council districts.

The boundaries come from FirstMap, the state's map service. Which council district an election district votes in comes from
the state's council district map, unless the official results by election district (in RESULTS) show its voters were given
another district's race: what was on their ballot wins. Each such change is printed, so it can be looked at. Every race in
those results is then checked: it must have been voted on in the election districts the maps put it in, and nowhere else.

Run it when districts are redrawn (after each census) and after each November election:

    python DataSourcesScripts/update_delaware_areas.py
"""

import collections
import gzip
import json
import os
import urllib.error
import urllib.request

from update_washington_areas import compact

OUTPUT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "Coffeehouse.Api", "BallotData")

LAYERS = "https://enterprise.firstmap.delaware.gov/arcgis/rest/services/Boundaries/DE_Political_Boundaries/FeatureServer"
ELECTION_DISTRICTS, COUNTIES, SCHOOLS, WILMINGTON = 0, 3, 4, 5
# Results move from the first folder (the live results) to the second (the archive) some time after an election.
RESULTS_URLS = ["https://elections.delaware.gov/results/enr/Election_ByElectionDistrict_ID_{}.json",
                "https://elections.delaware.gov/reports/json/Election_ByElectionDistrict_ID_{}.json"]
# Oldest first. Together they have a race in every county district and every Wilmington district. Add each new election,
# and drop those from before districts are redrawn.
RESULTS = ["PR2024", "GE2024", "PR2026", "GE2026"]

# Census county codes, which Geocodio and the app use.
COUNTY_CODES = {"New Castle": "003", "Kent": "001", "Sussex": "005"}

# How the results and candidate lists name each county's district races. DelawareAreas.cs reads the same names.
COUNTY_RACE_NAMES = {"New Castle": "New Castle County Council District", "Kent": "Kent County Levy Court District",
                     "Sussex": "Sussex County Council District"}
WILMINGTON_DISTRICT = "City of Wilmington City Council District"
WILMINGTON_CITYWIDE = ["City of Wilmington Mayor", "City of Wilmington City Council Member At-Large"]


def download(url):
    request = urllib.request.Request(url, headers={"User-Agent": "Coffeehouse ballot data refresh"})
    with urllib.request.urlopen(request, timeout=300) as response:
        return response.read()


def download_first(urls):
    """Returns the first of the files that exists."""
    for url in urls:
        try:
            return download(url)
        except urllib.error.HTTPError as error:
            if error.code != 404:
                raise
    raise FileNotFoundError("None of the files exist")


def read_layer(layer, fields):
    """Yields each feature's fields and rings, in degrees."""
    url = (f"{LAYERS}/{layer}/query?where=1%3D1&outFields={','.join(fields)}&outSR=4326&geometryPrecision=6"
           "&returnGeometry=true&f=json")
    data = json.loads(download(url))
    assert not data.get("exceededTransferLimit"), f"Layer {layer} has more features than one request returns"
    for feature in data["features"]:
        yield feature["attributes"], feature["geometry"]["rings"]


def slug(name):
    """'Red Clay Consolidated School District' becomes 'red-clay'. DelawareAreas.cs makes the same names."""
    words = name.lower().replace("school district", "").replace("consolidated", "").split()
    return "-".join("".join(c for c in w if c.isalnum()) for w in words if any(c.isalnum() for c in w))


def save(name, pieces):
    path = os.path.join(OUTPUT, name)
    with gzip.open(path, "wt", encoding="utf-8") as file:
        json.dump([{"areas": areas, "rings": [compact(r) for r in rings]} for areas, rings in pieces], file, separators=(",", ":"))
    print(f"{name}: {len(pieces)} shapes, {os.path.getsize(path) // 1024} KB")


def inside(rings, x, y):
    found = False
    for ring in rings:
        for (ax, ay), (bx, by) in zip(ring, ring[1:]):
            if (ay > y) != (by > y) and x < (bx - ax) * (y - ay) / (by - ay) + ax:
                found = not found
    return found


def points_in(rings, count=7):
    """Points spread over a shape: a grid over its bounds, keeping those inside."""
    xs = [x for r in rings for x, _ in r]
    ys = [y for r in rings for _, y in r]
    grid = [(min(xs) + (max(xs) - min(xs)) * (i + 0.5) / count, min(ys) + (max(ys) - min(ys)) * (j + 0.5) / count)
            for i in range(count) for j in range(count)]
    return [p for p in grid if inside(rings, *p)] or [(xs[0], ys[0])]


def read_results():
    """Returns the races each election district voted in, for each election in RESULTS."""
    elections = []
    for election in RESULTS:
        voted = collections.defaultdict(set)
        for row in json.loads(download_first(u.format(election) for u in RESULTS_URLS).decode("utf-8-sig")):
            if int(str(row["Total Votes"] or 0).replace(",", "")) > 0:
                voted[row["Election District"].replace("Election District ", "")].add(row["Contest Title"])
        elections.append((election, voted))
    return elections


def county_districts(election_districts, counties, elections):
    """Returns each election district's county and council district, from the map and then from the results."""
    found = {}
    for number, (_, rings) in election_districts.items():
        counts = collections.Counter((county, district) for x, y in points_in(rings)
                                     for county, district, shape in counties if inside(shape, x, y))
        (county, district), _ = counts.most_common(1)[0]
        found[number] = [county, district]
    # What the voters were given, newest election last so it wins.
    for election, voted in elections:
        for number, races in voted.items():
            if number not in found:
                continue
            county = found[number][0]
            given = {int(r.rsplit(" ", 1)[1]) for r in races if r.startswith(COUNTY_RACE_NAMES[county] + " ")}
            if len(given) > 1:
                print(f"   {number} voted in {county} districts {sorted(given)} in {election}: it is left without one")
                found[number][1] = None
            elif given and given != {found[number][1]}:
                (district,) = given
                print(f"   {number}: the map says {county} district {found[number][1]}, "
                      f"but its voters had district {district} in {election}")
                found[number][1] = district
    return found


def check(where, elections):
    """Every race must have been voted on in the election districts the maps put it in, and nowhere else."""
    for election, voted in elections:
        races = {r for found in voted.values() for r in found}
        wrong = []
        for number, mapped in where.items():
            mapped = mapped & races
            found = voted.get(number, set()) & {r for names in where.values() for r in names}
            # A race the map puts in an election district may have had no voters there, if nobody lives there.
            if found - mapped or (found and mapped - found):
                wrong.append((number, sorted(found - mapped), sorted(mapped - found)))
        checked = races & {r for names in where.values() for r in names}
        print(f"{election}: {len(checked)} local races match in every election district" if not wrong else
              f"{election}: {len(wrong)} election districts don't match")
        for item in wrong[:25]:
            print("   ", *item)
        assert not wrong, "The maps don't match the results"


def main():
    election_districts = {a["RDED"]: (a, rings) for a, rings in read_layer(ELECTION_DISTRICTS, ["RDED"])}
    counties = [(a["COUNTY"], int(a["DISTRICT"]), rings) for a, rings in read_layer(COUNTIES, ["COUNTY", "DISTRICT"])]
    assert len(counties) == 23, "Delaware has 12 New Castle, 6 Kent and 5 Sussex districts"
    city = [(int(a["NAME"].split()[-1]), rings) for a, rings in read_layer(WILMINGTON, ["NAME"])]
    assert len(city) == 8, "Wilmington has 8 council districts"
    elections = read_results()

    districts = county_districts(election_districts, counties, elections)
    county_pieces = []
    for number, (county, district) in sorted(districts.items()):
        code = COUNTY_CODES[county]
        areas = [f"county:{code}"] + ([f"county:{code}:district:{district}"] if district else [])
        county_pieces.append((areas, election_districts[number][1]))

    # The races each election district is put in, by the names the results use.
    where = {}
    for number, (county, district) in districts.items():
        races = {f"{COUNTY_RACE_NAMES[county]} {district}"} if district else set()
        for x, y in points_in(election_districts[number][1]):
            for council, shape in city:
                if inside(shape, x, y):
                    races |= {f"{WILMINGTON_DISTRICT} {council}", *WILMINGTON_CITYWIDE}
        where[number] = races
    check(where, elections)

    school_pieces = []
    for attributes, rings in read_layer(SCHOOLS, ["NAME", "NOM_DIST"]):
        areas = [f"school:{slug(attributes['NAME'])}"]
        # Indian River's members are elected by the voters of their representative district (14 Del. C. § 1068).
        # Elsewhere every voter in the school district votes for every seat.
        if areas[0] == "school:indian-river":
            areas.append(f"school:indian-river:district:{int(attributes['NOM_DIST'])}")
        school_pieces.append((areas, rings))
    assert len({a[0] for a, _ in school_pieces}) == 16, "Delaware has 16 school districts that elect boards"

    save("DelawareCounties.json.gz", county_pieces)
    save("DelawareSchools.json.gz", school_pieces)
    save("DelawareWilmington.json.gz", [([f"city:wilmington:district:{n}"], rings) for n, rings in city])


if __name__ == "__main__":
    main()
