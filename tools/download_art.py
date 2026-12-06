#!/usr/bin/env python3
"""
Rotom Phone - artwork downloader (personal / student project use).

What it does
  * Downloads Pokemon artwork from a SHORT, FIXED list of websites, one file at a time, slowly.
  * Saves everything inside ONE folder next to this script: ./rotomphone_art/
  * Names every file the way the app expects (see NAMING below).
  * Can be stopped and started again at any time: files already downloaded are skipped.

What it will NOT do (safety)
  * It uses only Python's standard library: nothing to install, no third-party code.
  * It only talks to the hosts in ALLOWED_HOSTS, over HTTPS, and refuses redirects to anywhere else.
  * It only writes files whose names it builds itself (never a name taken from a website),
    and only inside the output folder.
  * It only accepts real images (PNG / JPEG / WebP / GIF, checked by their first bytes) up to 8 MB.
  * It never runs, opens or unpacks anything it downloads.
  * One download at a time, with a pause between requests (low CPU, low network, polite to the sites).
  * It stops by itself after a few failures in a row.

NAMING (inside rotomphone_art/)
  official-artwork/0025.png            default artwork of species 25
  official-artwork/0006_mega-x.png     a form: <species number>_<form name from PokeAPI>
  official-artwork/shiny/0025.png      shiny version
  home/0025.png, home/shiny/0025.png   Pokemon HOME renders
  serebii-art/0025.png                 Serebii artwork (experimental)
  serebii-sv/0025.png                  Scarlet/Violet Pokedex picture (experimental)
  serebii-la/0025.png                  Legends Arceus Pokedex picture (experimental)
  spriters/<game>/<asset number>_<title>.png   The Spriters Resource assets (experimental)

USAGE
  python download_art.py --list                       show the available sets
  python download_art.py --set official-artwork --dry-run     show what would be downloaded
  python download_art.py --set official-artwork --limit 100   download up to 100 new files, then stop
  python download_art.py --set serebii-sv --test              try 3 files to check the address works
  python download_art.py --spriters-url https://www.spriters-resource.com/3ds/pokemonultrasunultramoon/ --test
                                                              The Spriters Resource: every asset of one game page (experimental)

Run it again and again with --limit to download in small batches (default 150 per run).
"""

import argparse
import csv
import hashlib
import io
import json
import re
import os
import random
import sys
import time
import urllib.error
import urllib.parse
import urllib.request
import urllib.robotparser
from pathlib import Path

ALLOWED_HOSTS = {"raw.githubusercontent.com", "www.serebii.net", "www.spriters-resource.com", "bulbapedia.bulbagarden.net", "archives.bulbagarden.net", "www.deviantart.com", "pokemon.fandom.com", "www.pokepedia.fr", "www.pokepedia.fr"}
MAX_BYTES = 8 * 1024 * 1024
OUT_DIR = Path(__file__).resolve().parent / "rotomphone_art"
USER_AGENT = "RotomPhone-student-project/1.0 (personal use; slow, one file at a time)"
MIN_DELAY = {"raw.githubusercontent.com": 1.0, "www.serebii.net": 3.0, "www.spriters-resource.com": 4.0}  # seconds between requests
MAX_FAILURES_IN_A_ROW = 8
MAX_SPECIES = 1025

PEEK = "https://raw.githubusercontent.com/PokeAPI/pokeapi/master/data/v2/csv/"
SPRITES = "https://raw.githubusercontent.com/PokeAPI/sprites/master/sprites/pokemon/"

SETS = {
    # key: (description, kind, url template, folder)
    "official-artwork": ("Official artwork, all forms (PokeAPI)", "pokeapi", SPRITES + "other/official-artwork/{id}.png", "official-artwork"),
    "official-artwork-shiny": ("Official artwork, shiny (PokeAPI)", "pokeapi", SPRITES + "other/official-artwork/shiny/{id}.png", "official-artwork/shiny"),
    "home": ("Pokemon HOME renders (PokeAPI)", "pokeapi", SPRITES + "other/home/{id}.png", "home"),
    "home-shiny": ("Pokemon HOME renders, shiny (PokeAPI)", "pokeapi", SPRITES + "other/home/shiny/{id}.png", "home/shiny"),
    # Experimental: the address patterns below are from memory. Use --test first.
    "serebii-art": ("Serebii artwork, default forms (experimental)", "dex", "https://www.serebii.net/pokemon/art/{n:03d}.png", "serebii-art"),
    "serebii-sv": ("Scarlet/Violet Pokedex pictures (experimental)", "dex", "https://www.serebii.net/scarletviolet/pokemon/new/{n:03d}.png", "serebii-sv"),
    "serebii-la": ("Legends Arceus Pokedex pictures (experimental)", "dex", "https://www.serebii.net/legendsarceus/pokemon/{n:03d}.png", "serebii-la"),
}


# ---------------------------------------------------------------- safety helpers

class OnlyAllowedRedirects(urllib.request.HTTPRedirectHandler):
    def redirect_request(self, req, fp, code, msg, headers, newurl):
        parts = urllib.parse.urlparse(newurl)
        if parts.scheme != "https" or parts.hostname not in ALLOWED_HOSTS:
            raise urllib.error.URLError(f"redirect to a host that is not allowed: {parts.hostname}")
        return super().redirect_request(req, fp, code, msg, headers, newurl)


OPENER = urllib.request.build_opener(OnlyAllowedRedirects())
OPENER.addheaders = [("User-Agent", USER_AGENT)]


def check_url(url):
    parts = urllib.parse.urlparse(url)
    if parts.scheme != "https" or parts.hostname not in ALLOWED_HOSTS:
        raise ValueError(f"address not allowed: {url}")


def image_kind(data):
    if data.startswith(b"\x89PNG\r\n\x1a\n"):
        return "png"
    if data.startswith(b"\xff\xd8\xff"):
        return "jpg"
    if data[:4] == b"RIFF" and data[8:12] == b"WEBP":
        return "webp"
    if data[:6] in (b"GIF87a", b"GIF89a"):
        return "gif"
    return None


_last_request = {}
_robots = {}


def polite_wait(host):
    gap = MIN_DELAY.get(host, 3.0)
    wait = _last_request.get(host, 0) + gap + random.uniform(0.0, 0.6) - time.time()
    if wait > 0:
        time.sleep(wait)
    _last_request[host] = time.time()


def robots_allows(url):
    host = urllib.parse.urlparse(url).hostname
    if host == "raw.githubusercontent.com":
        return True
    if host not in _robots:
        parser = urllib.robotparser.RobotFileParser()
        try:
            polite_wait(host)
            with OPENER.open(f"https://{host}/robots.txt", timeout=20) as r:
                parser.parse(r.read(200_000).decode("utf-8", "replace").splitlines())
        except Exception:
            parser = None  # no robots.txt readable: stay slow, carry on
        _robots[host] = parser
    parser = _robots[host]
    return True if parser is None else parser.can_fetch(USER_AGENT, url)


def fetch(url, max_bytes=MAX_BYTES):
    """Returns the bytes, or None for 'not found'. Raises on other errors."""
    check_url(url)
    host = urllib.parse.urlparse(url).hostname
    polite_wait(host)
    try:
        with OPENER.open(url, timeout=30) as response:
            data = response.read(max_bytes + 1)
    except urllib.error.HTTPError as error:
        if error.code == 404:
            return None
        raise
    if len(data) > max_bytes:
        raise ValueError("file too big, skipped")
    return data


# ---------------------------------------------------------------- the lists of files

def load_csv(name):
    data = fetch(PEEK + name, max_bytes=4 * 1024 * 1024)
    if data is None:
        raise RuntimeError(f"cannot read {name} from PokeAPI")
    return list(csv.DictReader(io.StringIO(data.decode("utf-8"))))


def pokeapi_jobs(template, folder):
    """(url, relative path) for every Pokemon and form of PokeAPI, named <species>[_<form>].png"""
    species_names = {int(r["id"]): r["identifier"] for r in load_csv("pokemon_species.csv")}
    jobs = []
    for row in load_csv("pokemon.csv"):
        pokemon_id = int(row["id"])
        species = int(row["species_id"])
        if species > MAX_SPECIES:
            continue
        name = f"{species:04d}"
        if row["is_default"] != "1":
            base = species_names.get(species, "")
            suffix = row["identifier"]
            if base and suffix.startswith(base + "-"):
                suffix = suffix[len(base) + 1:]
            suffix = "".join(ch for ch in suffix if ch.isalnum() or ch in "-_")
            name = f"{name}_{suffix}"
        jobs.append((template.format(id=pokemon_id), f"{folder}/{name}.png"))
    return jobs


def slug(text):
    text = re.sub(r"[^A-Za-z0-9]+", "-", text).strip("-").lower()
    return text[:60] or "asset"


def spriters_jobs(game_url):
    """Every asset linked from one game page of The Spriters Resource, as (download address, name)."""
    parts = urllib.parse.urlparse(game_url)
    if parts.scheme != "https" or parts.hostname != "www.spriters-resource.com":
        raise ValueError("--spriters-url must be an https://www.spriters-resource.com/... address")
    path = parts.path if parts.path.endswith("/") else parts.path + "/"
    pieces = [p for p in path.split("/") if p]
    if len(pieces) != 2 or not all(re.fullmatch(r"[A-Za-z0-9_\-]+", p) for p in pieces):
        raise ValueError("expected a game page like https://www.spriters-resource.com/3ds/pokemonultrasunultramoon/")
    page = fetch(f"https://www.spriters-resource.com{path}", max_bytes=3 * 1024 * 1024)
    if page is None:
        raise RuntimeError("game page not found")
    html = page.decode("utf-8", "replace")
    game = f"{pieces[0]}-{pieces[1]}"
    seen = {}
    for match in re.finditer(r'<a[^>]+href="[^"]*/asset/(\d+)/?"[^>]*>(.*?)</a>', html, re.S | re.I):
        asset_id = match.group(1)
        title = re.sub(r"<[^>]+>", " ", match.group(2))
        title = re.sub(r"\s+", " ", title).strip()
        if asset_id not in seen or (title and not seen[asset_id]):
            seen[asset_id] = title
    jobs = []
    for asset_id, title in seen.items():
        jobs.append((f"https://www.spriters-resource.com/download/{asset_id}/", f"spriters/{game}/{asset_id}_{slug(title)}.img"))
    return jobs


def dex_jobs(template, folder, numbers=None):
    chosen = numbers or range(1, MAX_SPECIES + 1)
    return [(template.format(n=n), f"{folder}/{n:04d}.png") for n in chosen]


# ---------------------------------------------------------------- main

def main():
    ap = argparse.ArgumentParser(description="Slow, safe artwork downloader for Rotom Phone.")
    ap.add_argument("--list", action="store_true", help="show the available sets and exit")
    ap.add_argument("--set", dest="chosen", choices=sorted(SETS), help="which set to download")
    ap.add_argument("--numbers", help="only these species numbers, e.g. 722,155,899 (for the Serebii sets)")
    ap.add_argument("--spriters-url", dest="spriters", help="a game page of The Spriters Resource")
    ap.add_argument("--limit", type=int, default=150, help="most new files per run (default 150)")
    ap.add_argument("--dry-run", action="store_true", help="only show what would be downloaded")
    ap.add_argument("--probe", nargs="+", help="only look at these pages and report what is reachable (no download)")
    ap.add_argument("--test", action="store_true", help="try only 3 files, to check an address works")
    args = ap.parse_args()

    if args.probe:
        for url in args.probe:
            try:
                data = fetch(url, max_bytes=3 * 1024 * 1024)
            except Exception as error:
                print(f"PROBE {url}\n  FAILED: {error}")
                continue
            if data is None:
                print(f"PROBE {url}\n  404")
                continue
            html = data.decode("utf-8", "replace")
            imgs = re.findall(r'(?:src|href|data-src)="([^"]+\.(?:png|jpg|jpeg|webp))"', html, re.I)
            assets = re.findall(r'/asset/(\d+)/', html)
            print(f"PROBE {url}\n  OK {len(data)} bytes, {len(imgs)} image links, {len(set(assets))} spriters assets")
            for i in imgs[:8]:
                print("   ", i)
        return 0

    if args.list or not (args.chosen or args.spriters):
        for key, (description, *_rest) in SETS.items():
            print(f"  {key:24s} {description}")
        return 0

    # Be gentle with the computer: lowest priority, one thread.
    if hasattr(os, "nice"):
        try:
            os.nice(15)
        except OSError:
            pass

    numbers = None
    if args.numbers:
        try:
            numbers = [int(x) for x in args.numbers.split(",") if x.strip()]
        except ValueError:
            print("--numbers must look like 722,155,899")
            return 2
        if any(n < 1 or n > MAX_SPECIES for n in numbers):
            print(f"--numbers must be between 1 and {MAX_SPECIES}")
            return 2
    try:
        if args.spriters:
            print(f"The Spriters Resource: {args.spriters}")
            jobs = spriters_jobs(args.spriters)
        else:
            description, kind, template, folder = SETS[args.chosen]
            print(f"Set: {description}")
            jobs = pokeapi_jobs(template, folder) if kind == "pokeapi" else dex_jobs(template, folder, numbers)
    except urllib.error.HTTPError as error:
        print(f"The website refused the request (HTTP {error.code}). It probably blocks automatic downloads: nothing was downloaded.")
        return 1
    except Exception as error:
        print(f"Could not get the list of files: {error}")
        return 1

    def already(rel):
        target = OUT_DIR / rel
        if rel.endswith(".img"):
            return any(target.parent.glob(target.stem + ".*")) if target.parent.exists() else False
        return target.exists()

    todo = [(url, rel) for url, rel in jobs if not already(rel)]
    print(f"{len(jobs)} files in the set, {len(jobs) - len(todo)} already here, {len(todo)} to go.")
    limit = 3 if args.test else max(0, args.limit)
    todo = todo[:limit]

    if args.dry_run:
        for url, rel in todo:
            print(f"  {rel}  <-  {url}")
        return 0

    manifest_path = OUT_DIR / "manifest.json"
    OUT_DIR.mkdir(parents=True, exist_ok=True)
    manifest = {}
    if manifest_path.exists():
        try:
            manifest = json.loads(manifest_path.read_text(encoding="utf-8"))
        except ValueError:
            manifest = {}

    done = missing = failures = 0
    for url, rel in todo:
        target = (OUT_DIR / rel).resolve()
        if OUT_DIR.resolve() not in target.parents:  # never write outside the folder
            print(f"  skipped (unsafe path): {rel}")
            continue
        try:
            if not robots_allows(url):
                print(f"  not allowed by the site's robots.txt: {url}")
                missing += 1
                continue
            data = fetch(url)
        except Exception as error:  # network trouble, refused redirect, too big...
            failures += 1
            print(f"  FAILED {rel}: {error}")
            if failures >= MAX_FAILURES_IN_A_ROW:
                print("Too many failures in a row: stopping. Try again later.")
                break
            continue
        failures = 0
        if data is None:
            missing += 1
            print(f"  not found (404): {url}")
            continue
        kind_found = image_kind(data)
        if kind_found is None:
            missing += 1
            print(f"  not an image, skipped: {url}")
            continue
        if rel.endswith(".img"):
            rel = rel[:-4] + "." + kind_found
            target = (OUT_DIR / rel).resolve()
        target.parent.mkdir(parents=True, exist_ok=True)
        temporary = target.with_suffix(".part")
        temporary.write_bytes(data)
        temporary.replace(target)
        manifest[rel] = {"url": url, "sha256": hashlib.sha256(data).hexdigest(), "bytes": len(data)}
        done += 1
        print(f"  saved {rel}")

    manifest_path.write_text(json.dumps(manifest, indent=1, sort_keys=True), encoding="utf-8")
    print(f"Done: {done} saved, {missing} missing or refused. Files are in {OUT_DIR}")
    if args.test and done == 0:
        print("Nothing worked: the address pattern may be wrong. Do not use this set yet.")
    return 0


if __name__ == "__main__":
    sys.exit(main())
