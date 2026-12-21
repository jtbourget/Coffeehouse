"""
Refreshes Coffeehouse.Api/BallotData/ConnecticutTowns.json, which matches voters to their town's local races: the census
code (county subdivision) of each of Connecticut's 169 towns, by the name the Secretary of the State's election site uses.

Geocodio gives the census code for an address, and the election site gives the town's name for each race. The script
checks that every town the site names has a code.

Run it when the Census Bureau publishes a new list:

    python DataSourcesScripts/update_connecticut_towns.py
"""

import json
import os
import re
import urllib.request

OUTPUT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "Coffeehouse.Api", "BallotData", "ConnecticutTowns.json")

TOWNS = "https://www2.census.gov/geo/docs/maps-data/data/gazetteer/2025_Gazetteer/2025_gaz_cousubs_09.txt"
SITE = "https://ctemspublic.pcctg.net/ng-app/data"


def download(url):
    with urllib.request.urlopen(urllib.request.Request(url, headers={"User-Agent": "Mozilla/5.0"}), timeout=300) as response:
        return response.read()


def read_towns():
    """Census code by town name. "Andover town" is called "Andover" on the election site."""
    lines = download(TOWNS).decode("utf-8").splitlines()
    header = lines[0].split("|")
    towns = {}
    for line in lines[1:]:
        row = dict(zip(header, line.split("|")))
        # Cities joined with their town are "C". "F" is water outside every town.
        if row["FUNCSTAT"] not in ("A", "C"):
            continue
        name = re.sub(r" (town|city|borough)$", "", row["NAME"])
        if name in towns:
            raise ValueError(f"Two towns are called {name}.")
        towns[name] = row["GEOID"][-5:]
    return towns


def site_towns():
    """The towns of the election site's latest election."""
    elections = json.loads(download(f"{SITE}/Elections.json").decode("utf-8-sig"))
    latest = max(elections, key=lambda e: int(e["ID"]))
    version = json.loads(download(f"{SITE}/election/{latest['ID']}/Version.json").decode("utf-8-sig"))["Version"]
    lookup = json.loads(download(f"{SITE}/election/{latest['ID']}/{version}/Lookupdata.json").decode("utf-8-sig"))
    return set(lookup["townIds"].values())


def main():
    towns = read_towns()
    missing = sorted(site_towns() - towns.keys())
    if missing:
        raise ValueError(f"No census code for {', '.join(missing)}.")
    with open(OUTPUT, "w", encoding="utf-8", newline="\n") as file:
        json.dump(dict(sorted(towns.items())), file, indent=0)
        file.write("\n")
    print(f"{len(towns)} towns")


if __name__ == "__main__":
    main()
