"""
Refreshes HawaiiCouncils.json.gz in Coffeehouse.Api/BallotData, which matches voters to their county council district.

Only the City and County of Honolulu and the County of Hawaii elect council members by district. Maui County's members
must live in their residency area but are elected by the whole county, and Kauai's are all elected at large, so neither
needs a map. The boundaries come from the Hawaii Statewide GIS Program, which publishes each county's districts as the
county adopted them.

Run it when districts are redrawn (after each census, by the counties' reapportionment commissions):

    python DataSourcesScripts/update_hawaii_areas.py
"""

import gzip
import json
import os
import urllib.request

from update_washington_areas import compact

OUTPUT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "Coffeehouse.Api", "BallotData")

LAYERS = "https://geodata.hawaii.gov/arcgis/rest/services/AdminBnd/MapServer"
# The layer for each county, and the field with its district number. HawaiiAreas.cs reads the same county names.
COUNCILS = {"honolulu": (11, "distnumber"), "hawaii": (10, "shortname")}


def download(url):
    request = urllib.request.Request(url, headers={"User-Agent": "Coffeehouse ballot data refresh"})
    with urllib.request.urlopen(request, timeout=300) as response:
        return response.read()


def read_layer(layer, field):
    """Yields each district's number and rings, in degrees."""
    url = (f"{LAYERS}/{layer}/query?where=1%3D1&outFields={field}&outSR=4326&geometryPrecision=6"
           "&returnGeometry=true&f=json")
    data = json.loads(download(url))
    assert not data.get("exceededTransferLimit"), f"Layer {layer} has more features than one request returns"
    for feature in data["features"]:
        # Honolulu numbers its districts; Hawaii County names them "C1" to "C9".
        number = int(str(feature["attributes"][field]).lstrip("Cc"))
        yield number, feature["geometry"]["rings"]


def main():
    pieces = []
    for county, (layer, field) in COUNCILS.items():
        districts = sorted(read_layer(layer, field), key=lambda d: d[0])
        numbers = [number for number, _ in districts]
        assert numbers == list(range(1, 10)), f"{county} should have districts 1 to 9, not {numbers}"
        for number, rings in districts:
            pieces.append(([f"county:{county}:district:{number}"], rings))
        print(f"{county}: {len(districts)} districts")

    path = os.path.join(OUTPUT, "HawaiiCouncils.json.gz")
    with gzip.open(path, "wt", encoding="utf-8") as file:
        json.dump([{"areas": areas, "rings": [compact(r) for r in rings]} for areas, rings in pieces], file, separators=(",", ":"))
    print(f"HawaiiCouncils.json.gz: {len(pieces)} shapes, {os.path.getsize(path) // 1024} KB")


if __name__ == "__main__":
    main()
