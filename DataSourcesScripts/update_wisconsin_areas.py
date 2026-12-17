"""
Refreshes Coffeehouse.Api/BallotData/WisconsinSchoolDistricts.json: the state's number for each federal school district
code, from the NCES. It matches voters to their school referendums. Run it when school districts merge:

    python DataSourcesScripts/update_wisconsin_areas.py
"""

import json
import os
import urllib.request

SCHOOLS = "https://educationdata.urban.org/api/v1/school-districts/ccd/directory/2023/?fips=55"
OUTPUT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "Coffeehouse.Api", "BallotData", "WisconsinSchoolDistricts.json")


def main():
    with urllib.request.urlopen(SCHOOLS, timeout=300) as response:
        data = json.load(response)
    assert data["next"] is None, "The school district list has more pages"
    # Types 1 and 2 are regular districts, such as "WI-2450". The rest are charter schools and service agencies.
    schools = {d["leaid"]: d["state_leaid"][3:] for d in data["results"] if d["agency_type"] in (1, 2)}
    with open(OUTPUT, "w", encoding="utf-8", newline="\n") as f:
        json.dump(dict(sorted(schools.items())), f, indent=0)
        f.write("\n")
    print(f"Saved {len(schools)} school districts")


if __name__ == "__main__":
    main()
