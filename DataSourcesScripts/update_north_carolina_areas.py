"""
Refreshes the North Carolina data in Coffeehouse.Api/BallotData, which matches voters to their local races:

- NorthCarolinaContests.json: codes for each county, city and school board named in the state's lists, and who votes on each
  numbered or named seat. Some boards have districts but let the whole county or city vote on every seat.
- NorthCarolinaPrecincts.json.gz: precinct boundaries with the wards and districts each precinct belongs to.

Both come from the State Board of Elections. Its Voting Information Project (VIP) files list every race on every ballot, so
who votes on a seat is read from past ballots and not guessed from its name. Seats that are unclear are left out.

Run it after each primary and each general election, because legislators often change districts and voting rules:

    python DataSourcesScripts/update_north_carolina_areas.py

It downloads about 200 MB and takes a few minutes.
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
import urllib.parse
import urllib.request
import xml.etree.ElementTree as ET
import zipfile

BUCKET = "https://s3.amazonaws.com/dl.ncsbe.gov"
PLACES = "https://www2.census.gov/geo/docs/maps-data/data/gazetteer/2025_Gazetteer/2025_gaz_place_37.txt"
SCHOOLS = "https://educationdata.urban.org/api/v1/school-districts/ccd/directory/2023/?fips=37"
OUTPUT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "Coffeehouse.Api", "BallotData")

# The May 2022 primary was the first election with districts drawn from the 2020 census.
FIRST_ELECTION = "2022-05"
SCALE = 100_000  # Five decimals, about one meter.
TOLERANCE = 6.5  # Feet. Boundary points closer than this to a straight line are dropped.

# In the order of their census codes: 001, 003, 005 and so on.
COUNTIES = """ALAMANCE,ALEXANDER,ALLEGHANY,ANSON,ASHE,AVERY,BEAUFORT,BERTIE,BLADEN,BRUNSWICK,BUNCOMBE,BURKE,CABARRUS,CALDWELL,
CAMDEN,CARTERET,CASWELL,CATAWBA,CHATHAM,CHEROKEE,CHOWAN,CLAY,CLEVELAND,COLUMBUS,CRAVEN,CUMBERLAND,CURRITUCK,DARE,DAVIDSON,DAVIE,
DUPLIN,DURHAM,EDGECOMBE,FORSYTH,FRANKLIN,GASTON,GATES,GRAHAM,GRANVILLE,GREENE,GUILFORD,HALIFAX,HARNETT,HAYWOOD,HENDERSON,HERTFORD,
HOKE,HYDE,IREDELL,JACKSON,JOHNSTON,JONES,LEE,LENOIR,LINCOLN,MCDOWELL,MACON,MADISON,MARTIN,MECKLENBURG,MITCHELL,MONTGOMERY,MOORE,
NASH,NEW HANOVER,NORTHAMPTON,ONSLOW,ORANGE,PAMLICO,PASQUOTANK,PENDER,PERQUIMANS,PERSON,PITT,POLK,RANDOLPH,RICHMOND,ROBESON,
ROCKINGHAM,ROWAN,RUTHERFORD,SAMPSON,SCOTLAND,STANLY,STOKES,SURRY,SWAIN,TRANSYLVANIA,TYRRELL,UNION,VANCE,WAKE,WARREN,WASHINGTON,
WATAUGA,WAYNE,WILKES,WILSON,YADKIN,YANCEY""".replace("\n", "").split(",")
COUNTY_CODES = {name: f"{2 * i + 1:03d}" for i, name in enumerate(COUNTIES)}

# Seats elected by the whole city, county or school district. NorthCarolinaContests.cs has the same list.
WHOLE = {"", "AT-LARGE", "MAYOR", "CHAIRMAN", "COUNTY-WIDE", "SHERIFF", "CLERK SUPERIOR COURT", "REGISTER DEEDS", "CORONER", "TAX COLLECTOR"}
REFERENDUM = re.compile("REFERENDUM|ELECTION$| TAX$|BONDS?$|AMENDMENT")


def get(url):
    with urllib.request.urlopen(url, timeout=300) as response:
        return response.read()


def keys(prefix):
    root = ET.fromstring(get(f"{BUCKET}?max-keys=1000&prefix={urllib.parse.quote(prefix)}"))
    return sorted(e.text for e in root.iter() if e.tag.endswith("}Key"))


def download(key):
    return get(f"{BUCKET}/{urllib.parse.quote(key)}")


# --- Names. NorthCarolinaContests.cs reads contests the same way, so change both together. ---

def clean(text):
    return " ".join(re.sub(r"[.']", "", text.upper()).split())


def label(text):
    """Returns the part of an office that tells seats apart: "CITY COUNCIL DISTRICT 04" becomes "DISTRICT 4"."""
    text = re.sub(r"\b(TOWN|CITY|VILLAGE|COUNCIL|COUNCILM[AE]N|COUNCILMEMBER|MEMBERS?|COMMISSIONERS?|ALDERM[AE]N|BOARD|BD|OF)\b", " ", text)
    text = re.sub(r"\bDIST\b", "DISTRICT", text)
    text = re.sub(r"\b0+(?=\d)", "", text)
    return " ".join(re.sub(r"[^A-Z0-9 -]", " ", text).split())


def district(seat):
    """Two seats in one district cover the same area."""
    return re.sub(r" SEAT \w+$", "", seat) if re.search("DISTRICT|WARD", seat) else seat


class Names:
    def __init__(self):
        self.places = {}
        for row in csv.DictReader(io.StringIO(get(PLACES).decode("utf-8-sig")), delimiter="|"):
            name = row["NAME"].strip()
            if not name.endswith(" CDP"):  # Not a city or town.
                name = clean(re.sub(" (city|town|village)$", "", name))
                self.places[re.sub("^MT ", "MOUNT ", name)] = row["GEOID"].strip()[2:]

        data = json.loads(get(SCHOOLS))
        assert data["next"] is None, "The school district list has more pages"
        self.districts, self.county_districts, self.boards = [], {}, {}
        for d in data["results"]:
            number = d["state_leaid"][3:]
            if d["agency_type"] not in (1, 2) or number.endswith("Z"):
                continue  # Charter and university schools have no elected board.
            # The numbers of city districts don't end in 0. Yancey County is 995.
            if int(number) % 10 == 0 or number == "995":
                self.county_districts[d["county_code"][2:]] = d["leaid"]
            self.districts.append((self.school_words(d["lea_name"]), d["leaid"]))

    @staticmethod
    def school_words(name):
        name = re.sub(r"\b(SCHOOLS?|SYSTEM|PUBLIC|COUNTY|CITY|GRADED|DISTRICT|BOARD OF EDUCATION|OF)\b", "", clean(name))
        return frozenset(name.replace("-", " ").split())

    def school(self, board, county):
        words = self.school_words(board.replace("ROW-SAL", "ROWAN-SALISBURY"))
        found = [lea for name, lea in self.districts if name == words]
        own = set(self.county_districts.values())
        if len(found) > 1:
            found = [lea for lea in found if (lea in own) == ("COUNTY" in board)]
        if not found and COUNTY_CODES.get(board.replace(" COUNTY", "")) == COUNTY_CODES[county]:
            found = [self.county_districts[COUNTY_CODES[county]]]
        return found[0] if len(found) == 1 else None

    def parse(self, contest, county):
        """Returns the body and seat a local contest is for, such as ("city:12000", "DISTRICT 4"), or None."""
        text = clean(re.sub(r"\((UNEXPIRED|VOTE)[^)]*\)", "", contest))
        if REFERENDUM.search(text) or re.match("(US|NC) |DISTRICT ATTORNEY|PRESIDENT|CONST", text) \
                or re.search("SANITARY|WATER AND SEWER|WATER BOARD|HOSPITAL|SOIL AND WATER", text):
            return None
        match = re.match(r"(.*?) ?(?:SCHOOLS |CO )?(?:BOARD OF EDUCATION|BD OF EDUCATION|BD OF EDU|SCHOOL BOARD(?! OF))(.*)", text)
        if match:
            lea = self.school(match[1], county)
            if not lea:
                return None
            assert self.boards.setdefault(match[1], lea) == lea, f"Two school districts are called {match[1]}"
            return f"school:{lea}", label(match[2])
        match = re.match("(?:CITY|TOWN|VILLAGE) OF (.*)", text)
        rest = re.sub("^MT ", "MOUNT ", match[1]) if match else text
        match_county = re.match(r"(.+?) (?:COUNTY|BD OF|BOARD OF)\b(.*)", text)
        if not match and match_county and match_county[1] in COUNTY_CODES:
            return f"county:{COUNTY_CODES[match_county[1]]}", label(match_county[2])
        if match or re.match("(MOREHEAD CITY|GRANDFATHER VILLAGE|FOXFIRE VILLAGE|CHIMNEY ROCK VILLAGE) ", text):
            place = max((p for p in self.places if rest == p or rest.startswith(p + " ")), key=len, default=None)
            return (f"city:{self.places[place]}", label(rest[len(place):])) if place else None
        return None


# --- Past ballots ---

Split = collections.namedtuple("Split", "county precinct contests")


def read_feed(key):
    """Returns the races on the ballot in each precinct or part of a precinct."""
    with zipfile.ZipFile(io.BytesIO(download(key))) as archive:
        def rows(name):
            return csv.DictReader(io.StringIO(archive.read(f"data/{name}.txt").decode("utf-8-sig", "replace"), newline=""))

        counties = {r["id"]: r["name"].replace(" COUNTY BOARD OF ELECTIONS", "").strip() for r in rows("locality")}
        contests = {r["electoral_district_id"]: r["ballot_title"].strip() for r in rows("candidate_contest")}
        return {r["id"]: Split(counties[r["locality_id"]], r["number"].strip(),
                               {contests[e] for e in r["electoral_district_ids"].split() if e in contests})
                for r in rows("precinct")}


def primary_contests():
    """Returns the (contest, date) pairs that were primaries."""
    found = set()
    for year in range(int(FIRST_ELECTION[:4]), 2100):
        files = [k for k in keys(f"Elections/{year}/Candidate Filing/Candidate_Listing_{year}") if k.endswith(".csv")]
        if not files:
            return found
        for row in csv.DictReader(io.StringIO(download(files[0]).decode("cp1252"), newline="")):
            month, day, _ = row["election_dt"].split("/")
            if row["has_primary"] == "TRUE":
                found.add((clean(row["contest_name"]), f"{year}-{month}-{day}"))


def observe(day, splits, names, primaries):
    """Works out who voted on each seat in one election, and which districts each precinct was in."""
    by_seat, by_county, by_precinct, by_body = (collections.defaultdict(set) for _ in range(4))
    for split, (county, precinct, contests) in splits.items():
        by_county[county].add(split)
        by_precinct[county, precinct].add(split)
        for contest in contests:
            if parsed := names.parse(contest, county):
                body, seat = parsed
                by_seat[body, seat, (clean(contest), day) in primaries].add(split)
                by_body[body].add(split)

    # In even years every precinct votes, so a missing race means the precinct doesn't vote on it.
    complete = int(day[:4]) % 2 == 0 and day[5:7] in ("03", "05", "11") and len(by_county) == 100
    voters, districts = {}, collections.defaultdict(lambda: collections.defaultdict(set))
    for (body, seat, primary), area in by_seat.items():
        if seat in WHOLE:
            continue
        others = {s: a for (b, s, p), a in by_seat.items() if (b, p) == (body, primary) and s != seat}
        at_large = set().union(*(a for s, a in others.items() if s in WHOLE))
        rivals = [a for s, a in others.items() if s not in WHOLE and district(s) != district(seat)]
        if complete and area == set().union(*(by_county[splits[s].county] for s in area)):
            rule = "county"
        elif at_large and area == at_large:
            rule = "whole"
        elif at_large and area < at_large:
            rule = "district"
        elif area in rivals:
            rule = "whole"
        elif rivals and not any(a & area for a in rivals) or complete and not body.startswith("city"):
            rule = "district"
        else:
            continue
        voters[body, seat, primary] = rule
        if rule == "district":
            districts[body][district(seat)] |= area

    precincts = collections.defaultdict(dict)
    for body, areas in districts.items():
        for precinct in {splits[s][:2] for area in areas.values() for s in area}:
            found = set()
            for split in by_precinct[precinct]:
                own = {name for name, area in areas.items() if split in area}
                if own:
                    found |= own
                elif split in by_body[body] if body.startswith("city") else complete:
                    found.add(None)  # Part of the precinct is in some other district.
            precincts[body][precinct] = found
    shapes = {(body, name): {splits[s][:2] for s in area} for body, areas in districts.items() for name, area in areas.items()}
    return voters, precincts, shapes


def rule_changed(history, primary, day, is_district):
    """Returns true if the board's other seats show that its voting rule changed after this seat's last election."""
    same = collections.defaultdict(set)
    other_before, other_after = set(), set()
    for other_day, other_primary, value in history:
        if other_primary == primary:
            same[other_day].add(value)
        else:
            (other_after if other_day > day else other_before).add(value)
    if len(same[day]) == 1 and any(d > day and values == {not is_district} for d, values in same.items()):
        return True
    # A primary can show a change first. Some boards always nominate by district and elect at large, which isn't a change.
    return other_after == {not is_district} and (not is_district) not in other_before


def seat_rules(observations):
    history = collections.defaultdict(list)
    seats = {}
    for day, (voters, _, _) in observations.items():
        for (body, seat, primary), rule in voters.items():
            history[body].append((day, primary, rule == "district"))
            seats[body, seat, primary] = (day, rule)  # The latest one wins.
    return {f"{body}|{seat}|{'primary' if primary else 'general'}": rule
            for (body, seat, primary), (day, rule) in sorted(seats.items())
            if not rule_changed(history[body], primary, day, rule == "district")}


def precinct_districts(observations):
    """Returns the one district each precinct is in, for each body. Precincts in more than one are left out."""
    result = collections.defaultdict(list)
    for body in sorted({b for _, precincts, _ in observations.values() for b in precincts}):
        used, found = [], collections.defaultdict(set)
        for day in sorted((d for d, o in observations.items() if body in o[1]), reverse=True):
            _, precincts, shapes = observations[day]
            mine = {name: area for (b, name), area in shapes.items() if b == body}
            # Once the districts were drawn differently, older elections no longer count.
            if any(len(area & newer[name]) < .9 * len(area | newer[name]) for newer in used for name, area in mine.items() if name in newer):
                break
            used.append(mine)
            for precinct, names in precincts[body].items():
                found[precinct] |= names
        for precinct, names in found.items():
            if len(names) == 1 and None not in names:
                result[precinct].append(f"{body}:{next(iter(names))}")
    return result


# --- Precinct map ---

def to_degrees(x, y):
    """Converts North Carolina State Plane feet (Lambert conformal conic, NAD 83) to longitude and latitude."""
    a, e = 6378137 * 3937 / 1200, math.sqrt(0.00669438002290)
    south, north, origin = (math.radians(d) for d in (34 + 1 / 3, 36 + 1 / 6, 33.75))

    def t(lat):
        return math.tan(math.pi / 4 - lat / 2) / ((1 - e * math.sin(lat)) / (1 + e * math.sin(lat))) ** (e / 2)

    def m(lat):
        return math.cos(lat) / math.sqrt(1 - (e * math.sin(lat)) ** 2)

    n = math.log(m(south) / m(north)) / math.log(t(south) / t(north))
    f = m(south) / (n * t(south) ** n)
    rho0 = a * f * t(origin) ** n
    x, y = x - 2_000_000, rho0 - y
    ratio = (math.hypot(x, y) / (a * f)) ** (1 / n)
    lat = math.pi / 2 - 2 * math.atan(ratio)
    for _ in range(5):
        lat = math.pi / 2 - 2 * math.atan(ratio * ((1 - e * math.sin(lat)) / (1 + e * math.sin(lat))) ** (e / 2))
    return -79 + math.degrees(math.atan2(x, y) / n), math.degrees(lat)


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
    for point in simplify(ring):
        lng, lat = to_degrees(*point)
        point = (round(lng * SCALE), round(lat * SCALE))
        if values and point == last:
            continue
        values += [point[0] - last[0], point[1] - last[1]]
        last = point
    return values


def precinct_map():
    """Yields the county, number and boundaries of each precinct on the newest map."""
    key = [k for k in keys("ShapeFiles/Precinct/SBE_PRECINCTS_") if re.search(r"PRECINCTS_\d{8}\.zip$", k)][-1]
    print(f"Map: {key}")
    with zipfile.ZipFile(io.BytesIO(download(key))) as archive:
        files = {name[-3:].lower(): name for name in archive.namelist()}
        projection = archive.read(files["prj"]).decode()
        assert "North_Carolina_FIPS_3200_Feet" in projection, "The map uses a different projection"
        shapes, table = archive.read(files["shp"]), archive.read(files["dbf"])

    count, header, size = struct.unpack("<IHH", table[4:12])
    fields, offset, start = {}, 1, 32
    while table[start] != 13:
        name = table[start:start + 11].split(b"\0")[0].decode()
        fields[name] = (offset, offset + table[start + 16])
        offset, start = fields[name][1], start + 32

    position = 100
    for i in range(count):
        row = table[header + i * size:header + (i + 1) * size]
        county, number = (row[slice(*fields[f])].decode("latin1").strip() for f in ("county_nam", "prec_id"))
        length = 2 * struct.unpack(">i", shapes[position + 4:position + 8])[0]
        record = shapes[position + 8:position + 8 + length]
        position += 8 + length
        assert struct.unpack("<i", record[:4])[0] == 5, "Not a polygon"
        parts, points = struct.unpack("<2i", record[36:44])
        starts = [*struct.unpack(f"<{parts}i", record[44:44 + 4 * parts]), points]
        values = struct.unpack(f"<{2 * points}d", record[44 + 4 * parts:44 + 4 * parts + 16 * points])
        line = list(zip(values[::2], values[1::2]))
        yield county.upper(), number, [compact(line[a:b]) for a, b in zip(starts, starts[1:])]


def main():
    names, primaries = Names(), primary_contests()
    observations = {}
    for key in keys("data/vipFeed/vipFeed-37-"):
        day = key[-14:-4]
        if day >= FIRST_ELECTION:
            observations[day] = observe(day, read_feed(key), names, primaries)
            print(f"Read {day}")

    districts = precinct_districts(observations)
    rows = [{"districts": districts.get((county, number), []), "rings": rings} for county, number, rings in precinct_map()]
    contests = {"counties": COUNTY_CODES, "cities": names.places, "schools": names.boards, "seats": seat_rules(observations)}

    with open(os.path.join(OUTPUT, "NorthCarolinaPrecincts.json.gz"), "wb") as f:
        f.write(gzip.compress(json.dumps(rows, separators=(",", ":")).encode(), 9, mtime=0))
    with open(os.path.join(OUTPUT, "NorthCarolinaContests.json"), "w", encoding="utf-8", newline="\n") as f:
        json.dump({name: dict(sorted(values.items())) for name, values in contests.items()}, f, indent=0)
        f.write("\n")
    print(f"Saved {len(rows)} precincts, {sum(bool(r['districts']) for r in rows)} with districts, and {len(contests['seats'])} seats")


if __name__ == "__main__":
    main()
