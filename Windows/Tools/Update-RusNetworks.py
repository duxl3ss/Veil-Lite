"""Rebuild the embedded RUS country list from DB-IP Lite. Python 3.11+."""

import argparse
import gzip
import hashlib
import ipaddress
import re
import tempfile
import urllib.request
from pathlib import Path


MONTH = "2026-12"
CSV_SHA256 = "e6737dffa9fa0b5586ae25ccfebfd8fcc3d81bcc85e842735d414495a1c50fa0"
OUTPUT = Path(__file__).resolve().parents[1] / "Rus" / "networks.txt"


def build(csv: bytes) -> bytes:
    # Preserve both inclusive endpoints. Joining non-adjacent ranges would
    # send intervening addresses outside the tunnel without the user's consent.
    ranges = {4: [], 6: []}
    for row in csv.splitlines():
        if not row.endswith(b",RU"):
            continue
        start, end, _ = row.decode("ascii").split(",")
        first, last = map(ipaddress.ip_address, (start, end))
        if first.version != last.version or first > last:
            raise ValueError(f"Bad DB-IP range {first}–{last}")
        items = ranges[first.version]
        if items and items[-1][1] >= first:
            raise ValueError(f"Unsorted or overlapping DB-IP range at {first}")
        if items and int(items[-1][1]) + 1 == int(first):
            items[-1] = (items[-1][0], last)
        else:
            items.append((first, last))

    networks = []
    for family, items in ranges.items():
        if not items:
            raise ValueError(f"No IPv{family} ranges for RU")
        index = len(networks)
        for first, last in items:
            for block in ipaddress.summarize_address_range(first, last):
                if not block.is_global or block.is_multicast:
                    raise ValueError(f"Non-public network {block}")
                networks.append(block)
        print(f"IPv{family}: {len(items)} intervals, {len(networks) - index} CIDRs")
    return "".join(f"{n}\n" for n in networks).encode("ascii")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--month", default=MONTH)
    parser.add_argument("--archive", type=Path, help="Local .csv.gz instead of downloading")
    parser.add_argument("--csv-sha1", help="DB-IP published checksum of the uncompressed CSV")
    parser.add_argument("--check", action="store_true", help="Compare with the embedded file without overwriting it")
    args = parser.parse_args()
    if not re.fullmatch(r"[0-9]{4}-(0[1-9]|1[0-2])", args.month):
        parser.error("Expected --month YYYY-MM")
    if args.month != MONTH and not args.csv_sha1:
        parser.error("Another release requires --csv-sha1 from the DB-IP download page")

    url = f"https://download.db-ip.com/free/dbip-country-lite-{args.month}.csv.gz"
    request = urllib.request.Request(url, headers={"User-Agent": "Veil-Windows-GeoData/1.0"})
    source = args.archive.open("rb") if args.archive else urllib.request.urlopen(request, timeout=60)
    with source, gzip.GzipFile(fileobj=source) as archive:
        csv = archive.read(64 * 1024 * 1024 + 1)
        if len(csv) > 64 * 1024 * 1024:
            raise ValueError("CSV exceeds the 64 MiB limit")
    digest = hashlib.sha256(csv).hexdigest()
    if args.month == MONTH and digest != CSV_SHA256:
        raise ValueError("CSV differs from the pinned release")
    if args.csv_sha1 and hashlib.sha1(csv, usedforsecurity=False).hexdigest() != args.csv_sha1.lower():
        raise ValueError("DB-IP CSV checksum mismatch")
    print(f"DB-IP {args.month}, CSV SHA-256 {digest}")
    data = build(csv)
    print(f"CIDR SHA-256 {hashlib.sha256(data).hexdigest()}")
    if args.check:
        if OUTPUT.read_text(encoding="ascii").encode("ascii") != data:
            raise SystemExit("networks.txt is out of date")
        return
    OUTPUT.parent.mkdir(exist_ok=True)
    with tempfile.NamedTemporaryFile(dir=OUTPUT.parent, delete=False) as file:
        tmp = Path(file.name)
    try:
        tmp.write_bytes(data)
        tmp.replace(OUTPUT)
    finally:
        tmp.unlink(missing_ok=True)


if __name__ == "__main__":
    main()
