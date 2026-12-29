"""Build the RUS domain inventory. Python 3.11+, standard library only."""
import argparse
import csv
import hashlib
import io
import re
import urllib.request
from pathlib import Path
from zipfile import ZipFile

ROOT = Path(__file__).resolve().parents[1] / "Rus"
COMMIT = "5343d81a067f804973486eb9986977b298959363"
DLC_URL = f"https://codeload.github.com/v2fly/domain-list-community/zip/{COMMIT}"
DLC_SHA256 = "b10c5bfb56d0d1db25084a1d9c0098235472718f178bffc77dd07ef0afecba3b"
MILLION_URL = "https://downloads.majestic.com/majestic_million.csv"
MILLION_SHA256 = "86689a617f5ba21a2965ebf1bb98bafaf43a828cb63cb34704091a7b89ccd084"
# No generic .онлайн, .сайт or .орг and no unreviewed domains in foreign zones.
ZONES = set("ru su xn--p1ai xn--p1acf moscow xn--80adxhks tatar yandex".split())


def source(path, url, expected, limit):
    if path:
        data = path.read_bytes()
    else:
        with urllib.request.urlopen(url, timeout=90) as response:
            data = response.read(limit + 1)
    if len(data) > limit:
        raise ValueError(f"Oversize source {url}")
    digest = hashlib.sha256(data).hexdigest()
    print(url, digest)
    if expected and digest != expected:
        raise ValueError("Source changed. Review the new snapshot and pin its digest before rebuilding.")
    return data


def normalize(value):
    ascii_name = value.lower().encode("idna").decode("ascii")
    labels = ascii_name.split(".")
    if len(labels) < 2 or len(ascii_name) > 253 or not all(
        re.fullmatch(r"[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?", label)
        for label in labels
    ):
        raise ValueError(f"Bad domain {value!r}")
    return ascii_name


def service_names():
    for line in (ROOT / "services.txt").read_text(encoding="utf-8").splitlines():
        for item in line.split("#")[0].split():
            if item.startswith("full:"):
                yield "full:" + normalize(item[5:])
            else:
                yield normalize(item)


def dlc_names(archive):
    seen = set()

    def read(group):
        if group in seen:
            return
        seen.add(group)
        src = archive.read(f"domain-list-community-{COMMIT}/data/{group}").decode("utf-8")
        for line in src.splitlines():
            fields = line.split("#")[0].split()
            if not fields or "@ads" in fields:
                continue
            name = fields[0]
            if name.startswith("include:"):
                yield from read(name[8:])
                continue
            name = name.removeprefix("domain:").removeprefix("full:")
            if ":" in name or "." not in name:
                continue
            # Keep the more specific records as an audit inventory. The client
            # reduces these to suffix rules before handing them to the core.
            if name.rsplit(".", 1)[-1] in ZONES:
                yield normalize(name)
            elif group == "category-gov-ru" and not fields[0].startswith("full:"):
                yield normalize(name)

    yield from read("category-ru")


def ranked_names(data):
    rows = csv.reader(io.TextIOWrapper(io.BytesIO(data), encoding="utf-8-sig"))
    if next(rows)[2:4] != ["Domain", "TLD"]:
        raise ValueError("Unexpected Majestic headers")
    count = 0
    for row in rows:
        count += 1
        if row[3].lower() in ZONES and row[2].lower().rsplit(".", 1)[-1] == row[3].lower():
            yield normalize(row[2])
    if count != 1_000_000:
        raise ValueError(f"Incomplete ranking ({count})")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--dlc", type=Path, help="Cached GitHub source ZIP")
    parser.add_argument("--million", type=Path, help="Cached Majestic Million CSV")
    parser.add_argument("--refresh-ranking", action="store_true", help="Opt into a newer daily ranking. Review and pin its hash.")
    args = parser.parse_args()
    services = set(service_names())
    with ZipFile(io.BytesIO(source(args.dlc, DLC_URL, DLC_SHA256, 20 << 20))) as archive:
        dlc = set(dlc_names(archive))
        license_text = archive.read(f"domain-list-community-{COMMIT}/LICENSE")
    ranked = set(ranked_names(source(args.million, MILLION_URL,
                                     None if args.refresh_ranking else MILLION_SHA256, 150 << 20)))
    sites = services | dlc | ranked
    if len(ranked) < 5000 or len(dlc) < 1000 or len(services) < 200:
        raise ValueError("Suspiciously short input")
    print(f"{len(ranked)} ranked, {len(dlc)} community, {len(services)} reviewed, "
          f"{len(sites)} distinct site names, {len(ZONES)} zones")
    (ROOT / "V2Fly-LICENSE.txt").write_bytes(license_text)
    with (ROOT / "domains.txt").open("w", encoding="ascii", newline="\n") as out:
        for name in sorted(ZONES) + sorted(sites):
            print(name, file=out)


if __name__ == "__main__":
    main()
