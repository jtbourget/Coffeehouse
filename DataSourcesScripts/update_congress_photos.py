"""
Refreshes the Congress portraits in Coffeehouse.Api/BallotData/CandidatePhotos.json.

Members are matched by FEC candidate ID using the public domain data from github.com/unitedstates, so nobody is matched
by name. The hand-checked photos in the same file are kept. Run it after members of Congress change:

    python DataSourcesScripts/update_congress_photos.py
"""

import json
import os
import urllib.error
import urllib.request
from concurrent.futures import ThreadPoolExecutor

LEGISLATORS = "https://unitedstates.github.io/congress-legislators/legislators-current.json"
PORTRAIT = "https://unitedstates.github.io/images/congress/225x275/{}.jpg"
OUTPUT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "Coffeehouse.Api", "BallotData", "CandidatePhotos.json")


def has_portrait(bioguide):
    try:
        with urllib.request.urlopen(urllib.request.Request(PORTRAIT.format(bioguide), method="HEAD"), timeout=30) as response:
            return response.headers.get_content_type() == "image/jpeg"
    except urllib.error.HTTPError as error:
        if error.code == 404:
            return False
        raise


def main():
    with urllib.request.urlopen(LEGISLATORS, timeout=60) as response:
        members = [m["id"] for m in json.load(response)]
    with ThreadPoolExecutor(8) as pool:
        found = list(pool.map(has_portrait, [m["bioguide"] for m in members]))

    checked = []
    if os.path.exists(OUTPUT):
        with open(OUTPUT, encoding="utf-8") as f:
            checked = json.load(f)["checked"]

    congress = {fec: m["bioguide"] for m, ok in zip(members, found) if ok for fec in m.get("fec", [])}
    with open(OUTPUT, "w", encoding="utf-8", newline="\n") as f:
        json.dump({"checked": checked, "congress": dict(sorted(congress.items()))}, f, indent=2, ensure_ascii=False)
        f.write("\n")
    print(f"{sum(found)} of {len(members)} members have a portrait; {len(checked)} hand-checked photos kept")


if __name__ == "__main__":
    main()
