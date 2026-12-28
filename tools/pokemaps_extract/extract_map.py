#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
extract_map.py - offline mirror extractor for pokemaps.net map pages (RotomPhone).

WHAT IT DOES
    Downloads one pokemaps.net map page, the JSON tables and the images that
    belong to it, and writes them into a folder. It never writes anywhere else
    and never phones home except to pokemaps.net (and pokeapi.co for the French
    names).

AUDIT - every path this program writes to
    <out>/<scope>/manifest.json
    <out>/<scope>/data/*.json
    <out>/<scope>/tiles/<level>/<row>_<col>.<ext>
    <out>/<scope>/sprites/*            <out>/<scope>/sprites_index.json
    <out>/<scope>/icons/{objects,items,methods,ui}/*
    <out>/<scope>/names_fr.json
    <out>/<scope>/landmarks_derived.json
    <out>/<scope>/check_overlay.png
    <out>/<scope>/ATTRIBUTION.txt      <out>/<scope>/TODO_MISSING.md
    <out>/<scope>/validation_report.md
    <cache>/<sha1 of url>              (HTTP cache, raw bytes)
    <out> defaults to "out" next to the .exe / .py

    No registry, no AppData, no system folders, no executables installed.

USAGE
    double-click                guided mode, asks for the URL
    python extract_map.py <url> --out out/     scripted mode
    python extract_map.py --list               print every map URL

Requires python3, requests, Pillow (Pillow only for check_overlay.png).
Non-commercial use only. Map imagery (c) Nintendo / Creatures Inc. / GAME FREAK.
"""

import argparse
import atexit
import concurrent.futures as futures
import hashlib
import json
import os
import re
import sys
import threading
import time
from collections import Counter, defaultdict
from urllib.parse import urljoin, urlparse

try:
    import requests
    from requests.adapters import HTTPAdapter
except ImportError:
    sys.exit("FATAL: the 'requests' package is required (pip install requests)")

try:
    from PIL import Image, ImageDraw
    HAVE_PIL = True
except ImportError:
    HAVE_PIL = False


# --------------------------------------------------------------------------
# constants
# --------------------------------------------------------------------------

BASE = "https://pokemaps.net"
INDEX_URL = BASE + "/maps"
UA = ("RotomPhoneMapExtractor/1.0 (offline map mirror for a non-commercial "
      "Pokemon companion app; +contact via github issue)")
PROJECT = "RotomPhone"

POLITE_DELAY = 0.40
MIRROR_DIR = None      # set by main(): every file fetched is also kept here at its original address
OWN_HOSTS = ("pokemaps.net", "www.pokemaps.net")
EXTRA_HOSTS = ("fonts.googleapis.com", "fonts.gstatic.com", "cdn.jsdelivr.net", "unpkg.com", "cdnjs.cloudflare.com")
MAX_WORKERS = 8
GRID_PROBE_CAP = 64
PROBE_RING_STOP = 3

OUT_DIR = None          # set once the output folder is known

ATTRIBUTION = """\
MAP DATA AND IMAGERY - ATTRIBUTION
==================================

Source site : pokemaps.net
This folder was extracted automatically from {page_url}
Extraction date: {date}
Extractor: {project} (extract_map.py)

Map imagery, sprites and icon artwork originate from the Pokemon games and are
the property of Nintendo / Creatures Inc. / GAME FREAK.
Area outlines, encounter tables, object placement and the site's own naming
come from pokemaps.net and remain credited to it.

PERMITTED USE: non-commercial only. Do not sell this data or these images.
If you publish something built on this folder, credit pokemaps.net visibly.
"""


# --------------------------------------------------------------------------
# errors / TODO tracking
# --------------------------------------------------------------------------

class DiscoveryError(Exception):
    """A site-layout assumption no longer holds."""


TODO = []


def todo(what, where, detail=""):
    TODO.append({"what": what, "where_looked": where, "detail": detail})
    print("  [TODO] %s (looked in %s)" % (what, where))


# --------------------------------------------------------------------------
# HTTP layer: cache + politeness
# --------------------------------------------------------------------------

def _is_code_url(url):
    """A page, script or style of the site itself (these change with every new version of the site)."""
    parts = urlparse(url)
    if (parts.hostname or "").lower() not in ("pokemaps.net", "www.pokemaps.net"):
        return False
    last = parts.path.rsplit("/", 1)[-1]
    return "." not in last or last.lower().endswith((".js", ".mjs", ".css", ".html", ".map", ".webmanifest"))


class Fetcher:
    """GET/HEAD with an on-disk cache, a named User-Agent and a token bucket."""

    def __init__(self, cache_dir, refresh=False, workers=MAX_WORKERS, delay=POLITE_DELAY):
        self.cache_dir = cache_dir
        self.refresh = refresh
        self.workers = max(1, min(workers, MAX_WORKERS))
        self.delay = delay
        os.makedirs(cache_dir, exist_ok=True)

        self.session = requests.Session()
        self.session.headers.update({
            "User-Agent": UA,
            "Accept": "*/*",
            "Accept-Language": "en,fr;q=0.8",
        })
        try:
            from urllib3.util.retry import Retry
            retry = Retry(total=3, backoff_factor=0.7,
                          status_forcelist=(429, 500, 502, 503, 504),
                          allowed_methods=frozenset(["GET", "HEAD"]))
            adapter = HTTPAdapter(pool_connections=self.workers,
                                  pool_maxsize=self.workers, max_retries=retry)
            self.session.mount("https://", adapter)
            self.session.mount("http://", adapter)
        except Exception:
            pass

        self._lock = threading.Lock()
        self._next = 0.0
        self._probe_path = os.path.join(cache_dir, "probes.json")
        self.probes = {}
        self._probe_new = 0
        atexit.register(self.save_probes)
        try:
            with open(self._probe_path, encoding="utf-8") as fh:
                self.probes = json.load(fh)
        except (OSError, ValueError):
            pass
        self.stats = {"hits": 0, "bytes": 0, "requests": 0}
        self.offline = False         # when set: never contact the site, answer from the cache only
        self.fresh_after = None      # when set: pages, scripts and styles cached before this moment are asked again

    @staticmethod
    def _check_host(url):
        """Only the two documented hosts may ever be contacted."""
        parts = urlparse(url)
        host = (parts.hostname or "").lower()
        if host == "raw.githubusercontent.com" and parts.path.startswith("/PokeAPI/sprites/"):
            return      # the public PokeAPI sprite collection (item pictures)
        if host in EXTRA_HOSTS:
            return      # static font / library hosts the site's own pages load from
        if host not in ("pokemaps.net", "www.pokemaps.net", "pokeapi.co"):
            raise DiscoveryError("network error: refused to contact %s" % host)

    def _throttle(self):
        with self._lock:
            now = time.monotonic()
            if now < self._next:
                time.sleep(self._next - now)
            self._next = time.monotonic() + self.delay / self.workers

    def _path(self, url):
        return os.path.join(self.cache_dir, hashlib.sha1(url.encode()).hexdigest())

    def cached(self, url):
        p = self._path(url)
        if self.refresh or not os.path.exists(p):
            return None
        if self.fresh_after and _is_code_url(url):
            try:
                if os.path.getmtime(p) < self.fresh_after:
                    return None
            except OSError:
                return None
        with open(p, "rb") as fh:
            data = fh.read()
        self.stats["hits"] += 1
        return data

    def _store(self, url, data):
        p = self._path(url)
        tmp = p + ".part"
        with open(tmp, "wb") as fh:
            fh.write(data)
        os.replace(tmp, p)

    def _to_mirror(self, url, data):
        """Keep the file at its original address (hard link to the cache when possible, so no space is used twice)."""
        if not MIRROR_DIR or not data:
            return
        try:
            target = mirror_path(url)
            if os.path.exists(target):
                return
            os.makedirs(os.path.dirname(target), exist_ok=True)
            try:
                os.link(self._path(url), target)
            except OSError:
                with open(target, "wb") as fh:
                    fh.write(data)
        except OSError:
            pass

    def get(self, url, refresh=False, allow_404=True):
        hit = self.cached(url) if not refresh else None
        if hit is not None:
            self._to_mirror(url, hit)
            return hit
        if self.offline:
            return None
        self._check_host(url)
        self._throttle()
        self.stats["requests"] += 1
        try:
            r = self.session.get(url, timeout=45)
        except requests.RequestException as exc:
            raise DiscoveryError("network error on %s: %s" % (url, exc))
        if r.status_code == 404:
            if allow_404:
                self._store(url, b"")
                return None
            raise DiscoveryError("404 on %s" % url)
        if r.status_code >= 400:
            raise DiscoveryError("HTTP %d on %s" % (r.status_code, url))
        body = r.content
        self.stats["bytes"] += len(body)
        self._store(url, body)
        self._to_mirror(url, body)
        return body

    def get_text(self, url, refresh=False, allow_404=False):
        body = self.get(url, refresh=refresh, allow_404=allow_404)
        return None if body is None else body.decode("utf-8", "replace")

    def get_json(self, url, refresh=False):
        body = self.get(url, refresh=refresh, allow_404=False)
        try:
            return json.loads(body.decode("utf-8"))
        except ValueError as exc:
            raise DiscoveryError("invalid JSON at %s: %s" % (url, exc))

    def save_probes(self):
        with self._lock:
            tmp = self._probe_path + ".part"
            with open(tmp, "w", encoding="utf-8") as fh:
                json.dump(self.probes, fh)
            os.replace(tmp, self._probe_path)

    def probe(self, url):
        """Does this file exist? The answer is remembered on disk, so a second run asks nothing."""
        if url in self.probes:
            return self.probes[url]
        found = self._probe_remote(url)
        if found is not None:
            self.probes[url] = found
            self._probe_new += 1
            if self._probe_new % 200 == 0:
                self.save_probes()
        return bool(found)

    def _probe_remote(self, url):
        try:
            self._check_host(url)
        except DiscoveryError:
            return False
        self._throttle()
        self.stats["requests"] += 1
        try:
            r = self.session.head(url, timeout=30, allow_redirects=True)
            if r.status_code in (403, 405, 501):
                r = self.session.get(url, timeout=30, headers={"Range": "bytes=0-0"})
            return r.status_code < 400
        except requests.RequestException:
            return None        # network trouble: not an answer, do not remember it

    def probe_all(self, urls):
        with futures.ThreadPoolExecutor(max_workers=self.workers) as pool:
            return list(pool.map(self.probe, urls))

    def get_many(self, urls, refresh=False):
        def one(u):
            try:
                return u, self.get(u, refresh=refresh, allow_404=True)
            except DiscoveryError as exc:
                print("  ! %s" % exc)
                return u, None
        with futures.ThreadPoolExecutor(max_workers=self.workers) as pool:
            return list(pool.map(one, urls))


# --------------------------------------------------------------------------
# template parsing
# --------------------------------------------------------------------------

PAD_RE = re.compile(r"padStart\(\s*(\d+)\s*,\s*['\"]0['\"]\s*\)|\.slice\(\s*-\s*(\d+)\s*\)")

VAR_HINTS = [
    (("row", "tilerow", "tile_y", "ty"), "row"),
    (("col", "column", "tilecol", "tile_x", "tx"), "col"),
    (("quality", "size", "level", "resolution", "variant", "zoom"), "level"),
    (("scope", "mapscope", "mapslug"), "scope"),
    (("species", "pokedex", "dexid", "pokemonid", "pokemon_id", "dex"), "speciesId"),
    (("slug", "name"), "slug"),
    (("form", "formid", "form_id", "variantid"), "form"),
    (("ext", "extension", "format"), "ext"),
]


def classify(expr):
    low = expr.lower()
    for needles, name in VAR_HINTS:
        for n in needles:
            if n in low:
                return name
    return "extra"


class Template:
    """A URL template such as .../tiles/${size}/x_${r.padStart(3,'0')}_${c}.webp"""

    def __init__(self, raw, origin):
        self.raw = raw
        self.origin = origin
        self.parts = []
        self.names = set()
        pos = 0
        for m in re.finditer(r"\$\{([^{}]*)\}", raw):
            if m.start() > pos:
                self.parts.append(("lit", raw[pos:m.start()]))
            expr = m.group(1)
            pad = 0
            pm = PAD_RE.search(expr)
            if pm:
                pad = int(pm.group(1) or pm.group(2))
            name = classify(expr)
            self.names.add(name)
            self.parts.append(("var", (name, pad)))
            pos = m.end()
        if pos < len(raw):
            self.parts.append(("lit", raw[pos:]))
        self.parts = self._fold_suffix_pads(self.parts)

    @staticmethod
    def _fold_suffix_pads(parts):
        out = []
        for kind, val in parts:
            if kind == "lit" and out and out[-1][0] == "var":
                m = re.match(r"\s*\.padStart\(\s*(\d+)", val)
                if m:
                    name, _ = out[-1][1]
                    out[-1] = ("var", (name, int(m.group(1))))
                    out.append(("lit", val[m.end():]))
                    continue
            out.append((kind, val))
        return out

    def render(self, **kw):
        out = []
        for kind, val in self.parts:
            if kind == "lit":
                out.append(val)
            else:
                name, pad = val
                v = kw.get(name)
                v = "" if v is None else str(v)
                out.append(v.rjust(pad, "0") if pad else v)
        return "".join(out)

    def needs(self, *names):
        return bool(self.names & set(names))

    def __eq__(self, other):
        return isinstance(other, Template) and other.raw == self.raw

    def __hash__(self):
        return hash(self.raw)


# --------------------------------------------------------------------------
# discovery
# --------------------------------------------------------------------------

ASSET_JSON_RE = re.compile(r"assets/([\w.\-]+\.json)")
SCOPE_REF_RE = re.compile(r"/assets/maps/([\w\-]+)/")
SCOPE_NAME_RE = re.compile(r"\bgen\d+-[a-z0-9\-]+\b")
ANY_REF_RE = re.compile(r"['\"`]((?:/|\.\./)?[\w\-./${}]*(?:sprites|icons|items)/[\w\-./${}]*)['\"`]")
SPRITE_REF_RE = re.compile(r"['\"`](/sprites/[^'\"`\s$]*(?:\$\{[^}]*\}[^'\"`\s$]*)*)['\"`]")
ICON_REF_RE = re.compile(r"['\"`](/(?:icons|assets/icons)/[^'\"`\s$]*(?:\$\{[^}]*\}[^'\"`\s$]*)*)['\"`]")
TILE_URL_RE = re.compile(
    r"(?:https?://pokemaps\.net)?(/assets/maps/([\w\-]+)/tiles/([\w\-]+)/([\w\-]+)_(\d+)_(\d+)\.(webp|png|jpg|avif))")
TILE_CTX_RE = re.compile(r"tiles/")
TILE_LEVEL_WORDS = {"small", "large", "medium", "max", "maximum", "huge", "hd",
                    "full", "2k", "4k", "uhd", "thumb", "big"}
TILE_TPL_RE = re.compile(r"['\"`]([^'\"`\s]*tiles/[^'\"`]*?)['\"`]")
IMPORT_RE = re.compile(r"(?:from\s*|import\s*\(\s*)['\"]([^'\"]+\.m?js)['\"]")
EXT_RE = re.compile(r"\.(webp|png|svg|avif|jpg)\b")
LOCALE_RE = re.compile(r"['\"`]((?:/|\.\./)?(?:locales|i18n|lang)/[^'\"`\s]+)['\"`]")
ITEM_SLUG_RE = re.compile(r"itemSlug")
ICON_URL_IN_CTX_RE = re.compile(
    r"['\"`]([^'\"`\s]*(?:icons|items|sprites)[^'\"`\s]*\.(?:png|svg|webp|avif))['\"`]")


class Discovery:
    def __init__(self, fetcher, page_url):
        self.f = fetcher
        self.page_url = page_url
        self.html = ""
        self.bundles = {}
        self.assets = set()
        self.scopes = set()
        self.sprite_templates = []
        self.icon_templates = []
        self.item_icon_templates = []
        self.tile_templates = []
        self.tile_partials = []
        self.probe_log = []
        self.literal_tiles = []
        self.refs = set()
        self.tile_levels = set()
        self.tile_exts = []
        self.locale_refs = set()
        self.grid = {}
        self.levels = []
        self.colours = {}
        self.og_image = None

    def fetch_page(self):
        body = self.f.get_text(self.page_url, allow_404=False)
        if not body:
            raise DiscoveryError("empty page at %s" % self.page_url)
        self.html = body

    def collect_page_refs(self):
        html = self.html
        refs = []
        for pat in (r'<script[^>]+type=["\']module["\'][^>]*src=["\']([^"\']+)',
                    r'<link[^>]+rel=["\']modulepreload["\'][^>]*href=["\']([^"\']+)',
                    r'<link[^>]+rel=["\']preload["\'][^>]*href=["\']([^"\']+\.m?js)',
                    r'<link[^>]+rel=["\']modulepreload["\'][^>]*href=["\']([^"\']+)'):
            refs += re.findall(pat, html)
        og = re.search(r'<meta[^>]+property=["\']og:image["\'][^>]+content=["\']([^"\']+)', html)
        if og:
            self.og_image = og.group(1)
            m = SCOPE_REF_RE.search(og.group(1))
            if m:
                self.scopes.add(m.group(1))
        return [urljoin(self.page_url, r) for r in dict.fromkeys(refs)]

    def crawl_bundles(self, entry_urls, max_depth=3):
        queue = [(u, 0) for u in entry_urls]
        seen = set()
        while queue:
            batch = []
            while queue and len(batch) < self.f.workers:
                url, depth = queue.pop(0)
                if url in seen:
                    continue
                seen.add(url)
                batch.append((url, depth))
            if not batch:
                break
            for (url, depth), (_fetched_url, body) in zip(
                    batch, self.f.get_many([b[0] for b in batch])):
                if not body:
                    continue
                src = body.decode("utf-8", "replace")
                self.bundles[url] = src
                if depth >= max_depth:
                    continue
                for rel in IMPORT_RE.findall(src):
                    nxt = urljoin(url, rel)
                    if nxt not in seen and urlparse(nxt).netloc == urlparse(BASE).netloc:
                        queue.append((nxt, depth + 1))

    def scan(self):
        for url, src in self.bundles.items():
            for name in ASSET_JSON_RE.findall(src):
                self.assets.add(name)
            for scope in SCOPE_REF_RE.findall(src):
                self.scopes.add(scope)
            for scope in SCOPE_NAME_RE.findall(src):
                self.scopes.add(scope)
            for tpl in TILE_TPL_RE.findall(src):
                t = Template(tpl, url)
                if "tiles" not in tpl:
                    continue
                self.tile_partials.append(t)
                if t.needs("row", "col"):
                    self.tile_templates.append(t)
            self._scan_tile_context(src)
            self._scan_literal_tiles(src)
            if len(self.refs) < 3000:
                self.refs.update(ANY_REF_RE.findall(src))
            for tpl in SPRITE_REF_RE.findall(src):
                self.sprite_templates.append(Template(tpl, url))
            for tpl in ICON_REF_RE.findall(src):
                self.icon_templates.append(Template(tpl, url))
            self.locale_refs.update(LOCALE_RE.findall(src))
            self._scan_item_icons(src, url)
            self._scan_grid(src)
            self._scan_levels(src)
            self._scan_colours(src)

        self._scan_tile_context(self.html)
        self._scan_literal_tiles(self.html)
        self.scopes = {s for s in self.scopes if re.match(r"^(gen\d+-)?[a-z0-9\-]+$", s)}

    def _scan_item_icons(self, src, origin):
        """Item icon builder: literals in the neighbourhood of an itemSlug use."""
        for m in ITEM_SLUG_RE.finditer(src):
            ctx = src[max(0, m.start() - 400): m.end() + 400]
            for tpl in ICON_URL_IN_CTX_RE.findall(ctx):
                t = Template(tpl, origin)
                if t.needs("slug") and t not in self.item_icon_templates:
                    self.item_icon_templates.append(t)

    def _scan_grid(self, src):
        for key, pat in (("cols", r"\b(?:cols|columns|tileCols|mapCols)\s*[:=]\s*(\d{1,3})"),
                         ("rows", r"\b(?:rows|tileRows|mapRows)\s*[:=]\s*(\d{1,3})"),
                         ("tile", r"\b(?:tileSize|tile_size|TILE)\s*[:=]\s*(\d{2,4})")):
            for m in re.finditer(pat, src):
                self.grid.setdefault(key, int(m.group(1)))

    def _scan_levels(self, src):
        found = []
        m = re.search(r"Maximum resolution(.{0,600})", src, re.S)
        if m:
            found += re.findall(r"['\"]([a-z0-9_\-]{2,16})['\"]\s*(?:,|:)", m.group(1))
        for arr in re.findall(r"\b(?:levels|resolutions|qualities|zoomLevels)\s*[:=]\s*\[([^\]]{0,400})\]", src):
            found += re.findall(r"['\"]([a-z0-9_\-]{2,16})['\"]", arr)
        for name in found:
            if name not in self.levels and not name.isdigit():
                self.levels.append(name)

    def _scan_colours(self, src):
        for kind, hexcol in re.findall(
                r"['\"]([a-z][a-z0-9_\-]{2,24})['\"]\s*:\s*['\"](#[0-9a-fA-F]{3,8})['\"]", src):
            self.colours.setdefault(kind, hexcol)

    def code_hints(self):
        """Pieces of the site's code that talk about interiors / floors / map file paths (to read by hand)."""
        out, seen = [], set()
        for pat, cap in ((r"interior", 60), (r"levelId", 20), (r"interiors/", 40), (r"preview\.png|group-\d|\.png[`'\"]", 40), (r"/assets/maps/[^'\"`\s]{0,140}", 120)):
            n = 0
            for url, src in self.bundles.items():
                for m in re.finditer(pat, src, re.I):
                    lo = max(0, m.start() - 280)
                    key = (url, lo // 300)
                    if key in seen:
                        continue
                    seen.add(key)
                    out.append("### %s @%d (%s)\n%s\n" % (pat, m.start(), url.rsplit("/", 1)[-1], src[lo: m.end() + 280]))
                    n += 1
                    if n >= cap:
                        break
                if n >= cap:
                    break
        return "\n".join(out)

    def valid_scopes(self):
        """The real maps: those the site ships an 'areas' table for (the rest of what looks like a scope is noise)."""
        out = set()
        for name in self.assets:
            m = re.match(r"^([\w\-]+?)\.areas-[\w\-]+\.json$", name)
            if m:
                out.add(m.group(1))
        return sorted(out)

    def _nearness(self, scope, tokens):
        """How many words of the page address appear close to this scope name in the site's code."""
        best = 0
        for src in self.bundles.values():
            for m in re.finditer(re.escape(scope), src):
                window = src[max(0, m.start() - 300): m.end() + 300]
                best = max(best, sum(1 for t in tokens if t in window))
        return best

    def pick_scope(self, page_url, forced=None, interactive=False):
        valid = self.valid_scopes() or sorted(self.scopes)
        if forced:
            if forced not in valid:
                raise DiscoveryError("scope %r is not one of: %s" % (forced, ", ".join(valid)))
            return forced
        if len(valid) == 1:
            return valid[0]
        tokens = [t.lower() for t in urlparse(page_url).path.strip("/").split("/") if t and t not in ("maps", "map")]
        tail = tokens[-1] if tokens else ""
        cands = [s for s in valid if s.endswith("-" + tail) or s == tail]
        if len(cands) == 1:
            return cands[0]
        pool = cands or valid
        ranked = sorted(((self._nearness(c, tokens), c) for c in pool), reverse=True)
        if ranked and ranked[0][0] > 0 and (len(ranked) == 1 or ranked[0][0] > ranked[1][0]):
            return ranked[0][1]
        shortlist = [c for _, c in ranked[:12]]
        if interactive:
            print("  Which map is this? Type the number:")
            for i, c in enumerate(shortlist, 1):
                print("    %d) %s" % (i, c))
            while True:
                choice = input("  Number: ").strip()
                if choice.isdigit() and 1 <= int(choice) <= len(shortlist):
                    return shortlist[int(choice) - 1]
        raise DiscoveryError("could not tell which map %s is. Candidates: %s. Rerun with --scope <name>."
                             % (page_url, ", ".join(shortlist)))

    def _scan_tile_context(self, src):
        """Fragments near 'tiles/': the suffix literal, level words, extensions."""
        for m in TILE_CTX_RE.finditer(src):
            ctx = src[max(0, m.start() - 250): m.end() + 350]
            for lit in re.findall(r"['\"`]([^'\"`\n]{2,200})['\"`]", ctx):
                if "${" not in lit:
                    continue
                t = Template(lit, "context")
                if (t.needs("row") or t.needs("col")) and t not in self.tile_partials:
                    self.tile_partials.append(t)
            for lit in re.findall(r"['\"]([a-z0-9_\-]{2,12})['\"]", ctx):
                if lit in TILE_LEVEL_WORDS:
                    self.tile_levels.add(lit)
            for e in re.findall(r"['\"]\.?(webp|png|avif|jpg)['\"]", ctx):
                self.tile_exts.append(e)

    def _scan_literal_tiles(self, text):
        """Complete tile URLs sitting in the page: exact shape, no guessing."""
        for m in TILE_URL_RE.finditer(text):
            scopedir, leveldir, stem, row, col, ext = (m.group(2), m.group(3), m.group(4),
                                                       m.group(5), m.group(6), m.group(7))
            self.literal_tiles.append((scopedir, leveldir, stem, ext, row, col))
            if leveldir in TILE_LEVEL_WORDS:
                self.tile_levels.add(leveldir)

    def expand_levels(self, tpl, scope, extra):
        """The quality levels that really exist (checked on the server, not read from the JS)."""
        cands = set(self.tile_levels) | {"small", "large", "medium", "max", "thumb"}
        ok = []
        for lv in sorted(cands):
            for row, col in self.PROBE_CELLS[:4]:
                url = urljoin(BASE + "/", tpl.render(scope=scope.replace("-", "_"), level=lv,
                                                     row=row, col=col, extra=extra, ext="webp"))
                if self.f.probe(url):
                    ok.append(lv)
                    break
        return sorted(ok, key=lambda l: (0 if l == "large" else 1, l)) or ["large"]

    def synth_tile_builder(self, scope):
        """Reassemble a full builder from the discovered fragments."""
        pref = [t for t in self.tile_partials if t.raw.endswith("/") and "tiles/" in t.raw]
        suf = [t for t in self.tile_partials if t.needs("row", "col") and "tiles/" not in t.raw]
        if pref and suf:
            raw = pref[0].raw + suf[0].raw
            if not EXT_RE.search(raw):
                raw += "." + (self.tile_exts[0] if self.tile_exts else "webp")
            return Template(raw, "merged")
        pad = 3
        ext = self.tile_exts[0] if self.tile_exts else "webp"
        return Template(
            "/assets/maps/%s/tiles/${level}/%s_${level}_${String(row).padStart(%d,'0')}"
            "_${String(col).padStart(%d,'0')}.%s"
            % (scope, scope.replace("-", "_"), pad, pad, ext), "synthesised")

    def _extra_candidates(self):
        toks = set()
        for src in self.bundles.values():
            toks.update(re.findall(r"\b(?:v|version|build|rev)\s*[:=]\s*['\"]([a-z0-9]{1,8})['\"]", src))
        return [""] + sorted(t for t in toks if t)[:12]

    # Cells probed to recognise a working tile URL: spread over the grid, the middle first
    # (the corners of a region map are often open sea, so their tiles do not exist).
    PROBE_CELLS = sorted(((r, c) for r in range(0, 20) for c in range(0, 20) if (r + c) % 3 == 0),
                         key=lambda rc: (rc[0] - 7) ** 2 + (rc[1] - 8) ** 2)[:16]

    ALL_CELLS = sorted(((r, c) for r in range(0, 26) for c in range(0, 26)),
                       key=lambda rc: (rc[0] - 7) ** 2 + (rc[1] - 8) ** 2)

    def _score_template(self, tpl, scope, extra, stop_at=3, deep=False):
        hits = 0
        for row, col in (self.ALL_CELLS if deep else self.PROBE_CELLS):
            url = urljoin(BASE + "/", tpl.render(scope=scope.replace("-", "_"),
                                                 level="large",
                                                 row=row, col=col, extra=extra, ext="webp"))
            if len(self.probe_log) < 4000:
                self.probe_log.append(url)
            if self.f.probe(url):
                hits += 1
                if hits >= stop_at:
                    break
        return hits

    def _layout_candidates(self, scope):
        s = scope.replace("-", "_")
        p = "${String(row).padStart(3,'0')}_${String(col).padStart(3,'0')}"
        raws = []
        for base in ("/assets/maps/%s/tiles/${level}" % scope, "/%s/tiles/${level}" % scope):
            raws.append("%s/%s_${level}_%s.webp" % (base, s, p))   # the layout seen on pokemaps.net
            raws.append("%s/%s_${level}_%s.png" % (base, s, p))
            raws.append("%s/%s_%s.webp" % (base, s, p))
        raws.append("/assets/maps/%s/${level}/%s_${level}_%s.webp" % (scope, s, p))
        out = []
        for raw in raws:
            t = Template(raw, "layout")
            if t not in out:
                out.append(t)
        return out

    def pick_tile_builder(self, scope):
        mine = [t for t in self.literal_tiles if t[0] == scope]
        if mine:
            leveldir, stem, ext = Counter((l, s, e) for _, l, s, e, _, _ in mine).most_common(1)[0][0]
            same = [t for t in mine if (t[1], t[2], t[3]) == (leveldir, stem, ext)]
            rw = max(len(t[4]) for t in same)
            cw = max(len(t[5]) for t in same)
            stem_tpl = stem[:-len(leveldir)] + "${level}" if stem.endswith(leveldir) else stem
            raw = ("/assets/maps/%s/tiles/${level}/%s_${String(row).padStart(%d,'0')}"
                   "_${String(col).padStart(%d,'0')}.%s" % (scope, stem_tpl, rw, cw, ext))
            tpl = Template(raw, "literal")
            print("      %d literal tile URLs in page, shape taken from them" % len(mine))
            if self._score_template(tpl, scope, "", stop_at=1):
                return tpl, ""
            todo("literal tile shape", "page HTML",
                 "derived %r from %d URLs but it 404s" % (raw, len(mine)))
        if self.tile_levels:
            self.levels = sorted(self.tile_levels, key=lambda l: (0 if l == "large" else 1, l))
        cands = [t for t in self.tile_templates
                 if scope.replace("-", "_") in t.raw or scope in t.raw] or list(self.tile_templates)
        extras = self._extra_candidates()
        if not cands:
            cands = [self.synth_tile_builder(scope)]
            for t in self._layout_candidates(scope):
                if t not in cands:
                    cands.append(t)
            todo("tile URL builder", "bundles + page HTML",
                 "no complete 'tiles/' literal; probing %d known layouts" % len(cands))
        for tpl in cands:
            for extra in (extras if tpl.needs("extra") else [""]):
                if self._score_template(tpl, scope, extra, stop_at=1):
                    print("      tile builder: %s" % tpl.raw)
                    return tpl, extra
        # Small maps: the middle cells may be sea. Look at every cell of the first layouts before giving up.
        for tpl in cands[:3]:
            for extra in (extras if tpl.needs("extra") else [""]):
                if self._score_template(tpl, scope, extra, stop_at=1, deep=True):
                    print("      tile builder (deep probe): %s" % tpl.raw)
                    return tpl, extra
        tried = "\n  ".join(self.probe_log[:6]) or "  (nothing probed)"
        raise DiscoveryError(
            "no tile URL worked (%d layouts). First attempts:\n  %s\n"
            "Next step: open the map page, press F12, tab Network, filter 'webp', reload, "
            "click any tile, right-click the request, Copy -> Copy link address. Rerun with "
            "--tile-template \"<that address>\" and replace the two numbers with ${row} and "
            "${col} (keep any leading zeros as padStart)." % (len(cands), tried))

    def sprite_template(self):
        for tpl in self.sprite_templates:
            if tpl.needs("speciesId") or tpl.needs("slug"):
                return tpl
        if self.sprite_templates:
            todo("sprite URL builder", "JS bundles",
                 "found %d /sprites/ refs but none had an id/slug placeholder"
                 % len(self.sprite_templates))
            return self.sprite_templates[0]
        todo("sprite URL builder", "JS bundles", "regex SPRITE_REF_RE matched nothing")
        return None

    def item_icon_template(self):
        for tpl in self.item_icon_templates:
            if tpl.needs("slug"):
                return tpl
        return None


# --------------------------------------------------------------------------
# output helpers
# --------------------------------------------------------------------------

def write_bytes(path, data):
    if os.path.exists(path):
        return False
    os.makedirs(os.path.dirname(path) or ".", exist_ok=True)
    tmp = path + ".part"
    with open(tmp, "wb") as fh:
        fh.write(data)
    os.replace(tmp, path)
    return True


def write_text(path, text):
    os.makedirs(os.path.dirname(path) or ".", exist_ok=True)
    with open(path, "w", encoding="utf-8") as fh:
        fh.write(text)


def write_json(path, obj, indent=1):
    write_text(path, json.dumps(obj, ensure_ascii=False, indent=indent))


def sanitize(name):
    return re.sub(r"[^\w.\-]", "_", name)


# --------------------------------------------------------------------------
# French names
# --------------------------------------------------------------------------

METHODS_FR = {
    "Walk": "En marchant", "Surf": "Surf", "Old Rod": "Canne", "Good Rod": "Super Canne",
    "Super Rod": "Mega Canne", "Fishing": "Peche", "SOS Encounter": "Appel SOS",
    "Bubbling Spot": "Point bouillonnant", "Static": "Statique", "Gift": "Cadeau",
    "Trade": "Echange", "Egg": "Oeuf", "Rock Smash": "Eclate-Roc", "Headbutt": "Coup d'Boule",
    "Sweet Scent": "Doux Parfum", "Honey": "Miel", "Scan": "Scan", "Island Scan": "Scan de l'ile",
    "Pokeradar": "Poke Radar", "DexNav": "Navi-Dex", "Hidden Grotto": "Grotte cachee",
    "Shaking Grass": "Herbe tremblante", "Rustling Bush": "Buisson fremissant",
    "Overworld": "Sur le terrain", "Swarm": "Invasion", "Phenomenon": "Phenomene",
    "Weather": "Meteo", "Raid": "Raid", "Max Raid": "Raid Dynamax",
    "Tera Raid": "Raid Teracristal", "Mass Outbreak": "Apparition massive",
}

CONDITIONS_FR = {
    "Bubbling fishing spot": "Point de peche bouillonnant",
    "SOS caller": "Appelant SOS", "SOS call": "Appel SOS",
    "Time of day": "Moment de la journee", "Day": "Jour", "Night": "Nuit",
    "Morning": "Matin", "Evening": "Soir", "Weather": "Meteo",
    "Sun": "Soleil", "Rain": "Pluie", "Thunderstorm": "Orage", "Snow": "Neige",
    "Sandstorm": "Tempete de sable", "Fog": "Brouillard", "Harsh sunlight": "Fort soleil",
    "Overcast": "Ciel couvert", "Clear": "Ciel degage", "Blizzard": "Blizzard",
    "Intense sun": "Soleil intense", "Rainstorm": "Averse",
}

KINDS_FR = {
    "trainer": "Dresseur", "item": "Objet", "hidden-item": "Objet cache",
    "tm": "CT", "berry": "Baie", "pokecenter": "Centre Pokemon",
    "shop": "Boutique", "service": "Service", "npc": "PNJ", "sign": "Panneau",
    "gift": "Cadeau", "egg": "Oeuf", "move-tutor": "Maitre des capacites",
    "fossil": "Fossile", "z-crystal": "Cristal Z", "key-item": "Objet cle",
    "legendary": "Legendaire", "static": "Statique", "raid": "Raid",
    "heal": "Soin", "warp": "Teleporteur", "honey": "Miel", "rock": "Rocher",
}

TRAINER_CLASSES_FR = {
    "Youngster": "Gamin", "Lass": "Fillette", "Bug Catcher": "Scout",
    "Hiker": "Montagnard", "Fisherman": "Pecheur", "Sailor": "Marin",
    "Swimmer": "Nageur", "Swimmer F": "Nageuse", "Beauty": "Canon",
    "Picnicker": "Campeuse", "Camper": "Campeur", "Super Nerd": "Intello",
    "Psychic": "Kirlia", "Blackbelt": "Karakteka", "Cooltrainer": "Topdresseur",
    "Ace Trainer": "Topdresseur", "Rival": "Rival", "Champion": "Maitre",
    "Elite Four": "Conseil 4", "Gym Leader": "Champion d'Arene",
    "Team Rocket": "Team Rocket", "Team Aqua": "Team Aqua", "Team Magma": "Team Magma",
    "Team Galactic": "Team Galaxie", "Team Plasma": "Team Plasma",
    "Team Flare": "Team Flare", "Team Skull": "Team Skull", "Aether": "Ether",
    "Team Yell": "Team Yell", "Macro Cosmos": "Macro Cosmos",
    "Scientist": "Scientifique", "Breeder": "Eleveur", "Ranger": "Ranger",
    "Collector": "Collectionneur", "Gentleman": "Gentleman", "Rich Boy": "Fils de riche",
    "Lady": "Mademoiselle", "Pokemon Trainer": "Dresseur", "Veteran": "Veteran",
    "Dragon Tamer": "Dracologue", "Bird Keeper": "Ornithologue",
    "Hex Maniac": "Mystimaniac", "Medium": "Medium", "Channeler": "Exorciste",
    "Skier": "Skieur", "Boarder": "Snowboarder", "Ninja Boy": "Ninja",
    "Punk Guy": "Punk", "Punk Girl": "Punkette", "Dancer": "Danseur",
    "Chef": "Cuisinier", "Worker": "Ouvrier", "Office Worker": "Employe",
    "Model": "Mannequin", "Musician": "Musicien", "Artist": "Artiste",
}

POKEAPI = "https://pokeapi.co/api/v2"


def pokeapi_name(fetcher, kind, ident):
    if ident is None:
        return None
    try:
        data = fetcher.get_json("%s/%s/%s" % (POKEAPI, kind, str(ident).lower()))
    except DiscoveryError:
        return None
    for row in data.get("names", []):
        if row.get("language", {}).get("name") == "fr":
            return row.get("name")
    return None


def parse_sos(conditions_raw):
    if not conditions_raw:
        return []
    return re.findall(r"SOS caller:\s*([^,;]+)", conditions_raw)


def build_names_fr(fetcher, data):
    out = {k: {} for k in ("pokemon", "items", "moves", "trainerClasses",
                           "locations", "areas", "methods", "conditions")}
    untranslated = []

    species = {}
    for rows in data["floorEncounters"].values():
        for r in rows:
            species[r.get("pokemonId")] = r.get("pokemonSlug")
    for rows in data["areaEncounters"].values():
        for r in rows:
            species[r.get("pokemonId")] = r.get("pokemonSlug")

    for sid, slug in sorted((k, v) for k, v in species.items() if k is not None):
        fr = pokeapi_name(fetcher, "pokemon-species", sid)
        if fr:
            out["pokemon"][str(sid)] = fr
        else:
            untranslated.append({"kind": "pokemon", "key": sid, "slug": slug})

    item_slugs, move_slugs, class_slugs = set(), set(), set()
    for obj in data["objects"].get("objects", []):
        if obj.get("itemSlug"):
            item_slugs.add(obj["itemSlug"])
        for s in obj.get("sells") or []:
            if isinstance(s, str):
                item_slugs.add(s)
            elif isinstance(s, dict) and s.get("itemSlug"):
                item_slugs.add(s["itemSlug"])
        if obj.get("spriteId"):
            class_slugs.add(obj["spriteId"])
        if obj.get("trainerClass"):
            class_slugs.add(obj["trainerClass"])
        for mon in (obj.get("party") or []):
            for mv in (mon.get("moves") or []):
                move_slugs.add(mv if isinstance(mv, str) else mv.get("slug"))
        for extra in obj.get("alsoHere") or []:
            if extra.get("itemSlug"):
                item_slugs.add(extra["itemSlug"])

    for slug in sorted(s for s in item_slugs if s):
        fr = pokeapi_name(fetcher, "item", slug)
        if fr:
            out["items"][slug] = fr
        else:
            untranslated.append({"kind": "item", "key": slug})

    for slug in sorted(s for s in move_slugs if s):
        fr = pokeapi_name(fetcher, "move", slug)
        if fr:
            out["moves"][slug] = fr
        else:
            untranslated.append({"kind": "move", "key": slug})

    for slug in sorted(s for s in class_slugs if s):
        fr = TRAINER_CLASSES_FR.get(slug) or TRAINER_CLASSES_FR.get(slug.replace("-", " ").title())
        if fr:
            out["trainerClasses"][slug] = fr
        else:
            untranslated.append({"kind": "trainerClass", "key": slug})

    for zone in data["areas"]:
        if zone.get("locationSlug"):
            fr = pokeapi_name(fetcher, "location", zone["locationSlug"])
            if fr:
                out["locations"][zone["locationSlug"]] = fr
            else:
                untranslated.append({"kind": "location", "key": zone["locationSlug"]})
        if zone.get("label"):
            out["areas"][zone.get("slug") or zone.get("id")] = zone["label"]

    methods = set()
    for rows in data["floorEncounters"].values():
        for r in rows:
            if r.get("obtainMethod"):
                methods.add(r["obtainMethod"])
    for rows in data["areaEncounters"].values():
        for r in rows:
            if r.get("obtainMethod"):
                methods.add(r["obtainMethod"])
    for m in sorted(methods):
        if m in METHODS_FR:
            out["methods"][m] = METHODS_FR[m]
        else:
            untranslated.append({"kind": "method", "key": m})

    for c in sorted(CONDITIONS_FR):
        out["conditions"][c] = CONDITIONS_FR[c]

    out["_untranslated"] = untranslated
    out["_kinds"] = KINDS_FR
    return out


# --------------------------------------------------------------------------
# data helpers
# --------------------------------------------------------------------------

def find_asset(assets, kind, scope):
    """The table of THIS map only: the site's code lists the files of every map."""
    pat = re.compile(r"^%s\.%s-[\w\-]+\.json$" % (re.escape(scope), re.escape(kind)))
    hits = sorted(a for a in assets if pat.search(a))
    return hits[0] if hits else None


def load_asset(fetcher, filename, label):
    if not filename:
        todo(label + " JSON filename", "JS bundles", "no name matched for this table")
        return None
    url = "%s/assets/%s" % (BASE, filename)
    try:
        return fetcher.get_json(url)
    except DiscoveryError as exc:
        todo(label + " JSON", url, str(exc))
        return None


# --------------------------------------------------------------------------
# probing
# --------------------------------------------------------------------------

def bounds_of(cells):
    rs = [r for r, _ in cells]
    cs = [c for _, c in cells]
    return {"min_row": min(rs), "min_col": min(cs), "max_row": max(rs), "max_col": max(cs)}


def grid_from_data(data):
    """The tile grid is at least as big as the farthest outline or outdoor object (1 unit = 1 tile)."""
    max_x = max_y = 0.0
    for table in (data["areas"], data["coarse"], data["preview"]):
        for zone in table:
            for poly in (zone.get("shape") or {}).get("polygons", []):
                for x, y in poly:
                    max_x, max_y = max(max_x, x), max(max_y, y)
    for obj in data["objects"].get("objects", []):
        if obj.get("interiorId") or obj.get("x") is None or obj.get("y") is None:
            continue
        max_x, max_y = max(max_x, obj["x"]), max(max_y, obj["y"])
    return (min(GRID_PROBE_CAP, max(6, int(max_x) + 3)), min(GRID_PROBE_CAP, max(6, int(max_y) + 3)))


def probe_cells(fetcher, tile_url, level, cells):
    urls = [tile_url(level, r, c) for r, c in cells]
    return [cell for cell, ok in zip(cells, fetcher.probe_all(urls)) if ok]


def probe_grid(fetcher, builder, scope, extra, ext):
    cols = rows = 8
    while cols < GRID_PROBE_CAP or rows < GRID_PROBE_CAP:
        cells = [(r, c) for r in range(rows) for c in range(cols)]
        hit = probe_cells(fetcher,
                          lambda l, r, c, e=ext: urljoin(BASE + "/", builder.render(
                              scope=scope.replace("-", "_"), level=l, row=r, col=c,
                              extra=extra, ext=e)),
                          "large", cells)
        if not hit:
            raise DiscoveryError("grid probe found no existing cell at %dx%d" % (cols, rows))
        b = bounds_of(hit)
        need_more = False
        for ring in range(1, PROBE_RING_STOP + 1):
            if b["min_row"] - ring < 0 or b["min_col"] - ring < 0:
                need_more = True
            if b["max_row"] + ring >= rows or b["max_col"] + ring >= cols:
                need_more = True
        if not need_more:
            return cols, rows, "probe"
        cols = min(GRID_PROBE_CAP, cols + 4)
        rows = min(GRID_PROBE_CAP, rows + 4)
    return cols, rows, "probe"


# --------------------------------------------------------------------------
# sprites / icons
# --------------------------------------------------------------------------

def collect_species_forms(data):
    out = set()
    for table in (data["floorEncounters"], data["areaEncounters"]):
        for rows in table.values():
            for r in rows:
                out.add((r.get("pokemonId"), r.get("pokemonSlug") or "",
                         r.get("regionalForm") or "default"))
    return out


def _key(kind, sid, slug):
    return {"slug": slug, "id": str(sid), "id3": "%03d" % int(sid), "id4": "%04d" % int(sid)}[kind]


def resolve_sprite_pattern(fetcher, prefix, forms):
    """Find how files are named under the sprite folder (by slug or by number, which extension, how a
    regional form is spelled) by asking the server, using one base species and one regional one."""
    base = next(((i, sl) for i, sl, f in sorted(forms) if f == "default" and i and sl), None)
    if base is None:
        return None
    found = None
    for kind in ("slug", "id", "id3", "id4"):
        for ext in ("png", "webp", "gif", "svg"):
            if fetcher.probe(urljoin(BASE + "/", prefix + _key(kind, *base) + "." + ext)):
                found = (kind, ext)
                break
        if found:
            break
    if not found:
        return None
    kind, ext = found
    regional = next(((i, sl, f) for i, sl, f in sorted(forms) if f != "default" and i and sl), None)
    fmt = None
    if regional:
        i, sl, f = regional
        for cand in ("{k}-{f}", "{k}_{f}", "{f}-{k}", "{f}_{k}", "{f}/{k}", "{k}-{n}", "{k}_{n}"):
            name = cand.format(k=_key(kind, i, sl), f=str(f).lower(), n=1)
            if fetcher.probe(urljoin(BASE + "/", prefix + name + "." + ext)):
                fmt = cand
                break
        if fmt is None:
            todo("regional sprite naming", prefix, "no spelling of %s/%s worked" % (sl, f))
    return kind, ext, fmt


def fetch_sprites(fetcher, out, tpl, species_forms, index):
    forms = sorted(species_forms, key=lambda t: (str(t[0]), str(t[2])))
    if tpl.needs("speciesId", "slug"):
        ext = next(iter(EXT_RE.findall(tpl.raw)), "png")
        names = [(sid, slug, form, urljoin(BASE + "/", tpl.render(speciesId=sid, form=form, slug=slug, extra="", ext=ext)), ext)
                 for sid, slug, form in forms if sid is not None]
    else:
        prefix = tpl.raw
        pattern = resolve_sprite_pattern(fetcher, prefix, species_forms)
        if pattern is None:
            todo("sprite file naming", prefix, "none of slug / number names with png, webp, gif, svg answered")
            return [{"speciesId": s, "form": f} for s, _, f in forms]
        kind, ext, fmt = pattern
        names = []
        for sid, slug, form in forms:
            if sid is None:
                continue
            key = _key(kind, sid, slug)
            if form != "default":
                if fmt is None:
                    continue
                key = fmt.format(k=key, f=str(form).lower(), n=1)
            names.append((sid, slug, form, urljoin(BASE + "/", prefix + key + "." + ext), ext))
    missing = []
    for (sid, slug, form, url, ext), (_, body) in zip(names, fetcher.get_many([n[3] for n in names])):
        if not body:
            missing.append({"speciesId": sid, "form": form})
            continue
        name = "%s_%s.%s" % (sid, sanitize(str(form)), ext)
        write_bytes(os.path.join(out, "sprites", name), body)
        index["%s|%s" % (sid, form)] = "sprites/" + name
    write_json(os.path.join(out, "sprites_index.json"), index)
    return missing


def fetch_icons(fetcher, out, disc, data):
    report = {"objects": 0, "items": 0, "methods": 0, "ui": 0, "itemRoute": "none"}

    def grab(rel, dest, name):
        for ext in ("svg", "png", "webp"):
            url = urljoin(BASE + "/", re.sub(r"\.(svg|png|webp)$", "." + ext, rel))
            body = fetcher.get(url, allow_404=True)
            if body:
                write_bytes(os.path.join(out, dest, "%s.%s" % (sanitize(name), ext)), body)
                return True
        return False

    for tpl in disc.icon_templates:
        m = re.search(r"icons/(objects|kinds|items|methods|ui)/([^/]*)$", tpl.raw)
        if not m or "${" not in m.group(2):
            continue
        folder, base = m.group(1), m.group(2)
        ph = re.search(r"\$\{[^}]*\}", base).group(0)
        kinds = set(KINDS_FR) | {o.get("kind") for o in data["objects"].get("objects", [])}
        for kind in kinds:
            if kind and grab(base.replace(ph, kind), "icons/" + folder, kind):
                report[folder if folder in report else "objects"] += 1

    slugs = set()
    for obj in data["objects"].get("objects", []):
        for src in [obj] + list(obj.get("alsoHere") or []):
            if src.get("itemSlug"):
                slugs.add(src["itemSlug"])
        for s in obj.get("sells") or []:
            if isinstance(s, str):
                slugs.add(s)
            elif isinstance(s, dict) and s.get("itemSlug"):
                slugs.add(s["itemSlug"])

    item_missing = []
    item_tpl = disc.item_icon_template()
    if item_tpl:
        report["itemRoute"] = "bundle: " + item_tpl.raw
        for slug in sorted(slugs):
            url = urljoin(BASE + "/", item_tpl.render(slug=slug, itemSlug=slug, name=slug,
                                                      extra="", ext="png"))
            body = fetcher.get(url, allow_404=True)
            if body:
                ext = os.path.splitext(urlsplit_path(url))[1].lstrip(".") or "png"
                write_bytes(os.path.join(out, "icons", "items",
                                         "%s.%s" % (sanitize(slug), ext)), body)
                report["items"] += 1
            else:
                item_missing.append(slug)
    else:
        report["itemRoute"] = "probe fallback"
        prefixes = sorted({(r if r.startswith("/") else "/" + r.lstrip("./")) for r in disc.refs
                           if "item" in r.lower() and r.endswith("/") and "${" not in r})
        prefixes += [x for x in ("/sprites/items/", "/sprites/item/", "/icons/items/",
                                 "/assets/items/", "/sprites/items/regular/") if x not in prefixes]
        test = sorted(slugs)[0] if slugs else "poke-ball"
        route = None
        for prefix in prefixes:
            for ext in ("png", "webp", "svg"):
                if fetcher.probe(urljoin(BASE + "/", "%s%s.%s" % (prefix, test, ext))):
                    route = (prefix, ext)
                    break
            if route:
                break
        if route is None:
            # The site does not serve item pictures from its own folders: use the public PokeAPI collection.
            pokeapi = "https://raw.githubusercontent.com/PokeAPI/sprites/master/sprites/items/"
            report["itemRoute"] = "PokeAPI sprites (fallback): " + pokeapi
            urls = [pokeapi + sl + ".png" for sl in sorted(slugs)]
            for sl, (_, body) in zip(sorted(slugs), fetcher.get_many(urls)):
                if body:
                    write_bytes(os.path.join(out, "icons", "items", "%s.png" % sanitize(sl)), body)
                    report["items"] += 1
                else:
                    item_missing.append(sl)
        else:
            report["itemRoute"] = "probed: %s*.%s" % route
            urls = [urljoin(BASE + "/", "%s%s.%s" % (route[0], sl, route[1])) for sl in sorted(slugs)]
            for sl, (_, body) in zip(sorted(slugs), fetcher.get_many(urls)):
                if body:
                    write_bytes(os.path.join(out, "icons", "items", "%s.%s" % (sanitize(sl), route[1])), body)
                    report["items"] += 1
                else:
                    item_missing.append(sl)
    write_json(os.path.join(out, "discovered_refs.json"), sorted(disc.refs))
    inline = data["objects"].get("itemIcons") or {}
    if isinstance(inline, dict):
        import base64
        for slug, uri in inline.items():
            if isinstance(uri, str) and uri.startswith("data:image/") and ";base64," in uri:
                write_bytes(os.path.join(out, "icons", "items_site", "%s.png" % sanitize(slug)),
                            base64.b64decode(uri.split(";base64,", 1)[1]))

    methods = {r.get("obtainMethod") for rows in data["floorEncounters"].values()
               for r in rows if r.get("obtainMethod")}
    method_missing = []
    for m in sorted(methods):
        key = sanitize(m.lower().replace(" ", "-"))
        if not grab("icons/methods/%s.png" % key, "icons/methods", key):
            method_missing.append(m)

    for ui in ("compass", "legend", "day", "night", "dawn", "dusk", "zoom", "reset", "filter"):
        for ext in ("svg", "png"):
            if grab("icons/ui/%s.%s" % (ui, ext), "icons/ui", ui):
                report["ui"] += 1
                break

    if item_missing:
        todo("item icons", report["itemRoute"], "%d unresolved: %s"
             % (len(item_missing), ", ".join(item_missing[:20])))
    if method_missing:
        todo("encounter-method icons", "icons/methods/<method>.png",
             "%d missing" % len(method_missing))
    return report


def fetch_interiors(fetcher, out, scope):
    """Download the interior plan images listed in the interiorConnections table."""
    folder = os.path.join(out, "data", "extra")
    table = None
    if os.path.isdir(folder):
        for n in sorted(os.listdir(folder)):
            if "interiorConnections" in n:
                with open(os.path.join(folder, n), encoding="utf-8") as fh:
                    table = json.load(fh)
    if not table:
        return {"count": 0}
    rels = []
    for it in table.get("interiors", []):
        if it.get("image"):
            rels.append(it["image"])
    for it in table.get("assets", []):
        if it.get("image"):
            rels.append(it["image"])
    rels = sorted(set(rels))
    if not rels:
        return {"count": 0}
    bases = ["/assets/maps/%s/interiors/" % scope, "/assets/maps/%s/" % scope,
             "/assets/interiors/%s/" % scope, "/assets/interiors/", "/assets/maps/interiors/%s/" % scope,
             "/interiors/%s/" % scope, "/assets/maps/%s/interior/" % scope]
    exts = ["", ".webp"]
    probe_rels = [rels[0], rels[len(rels) // 2], rels[-1]]
    found = None
    for base in bases:
        for ext in exts:
            ok = 0
            for rel in probe_rels:
                r = rel if not ext else rel.rsplit(".", 1)[0] + ext
                if fetcher.probe(urljoin(BASE + "/", base + r)):
                    ok += 1
            if ok:
                found = (base, ext)
                break
        if found:
            break
    if not found:
        todo("interior plan images", "probed %d folders" % len(bases),
             "none answered; read hints_site_code.txt (search 'interiors/')")
        return {"count": 0, "tried": bases}
    base, ext = found
    print("      interior images: %s%s (%d files)" % (base, "<file>" + (ext or ""), len(rels)))
    urls = [urljoin(BASE + "/", base + (r if not ext else r.rsplit(".", 1)[0] + ext)) for r in rels]
    got = 0
    for (url, body), rel in zip(fetcher.get_many(urls), rels):
        if body:
            write_bytes(os.path.join(out, "interiors", rel), body)
            got += 1
    print("      interior images downloaded: %d/%d" % (got, len(rels)))
    return {"count": got, "wanted": len(rels), "base": base, "ext": ext}


def fetch_object_sprites(fetcher, disc, out, scope):
    """Overworld sprites of trainers and people (spriteId like 'ow/woman-2'): the site maps each id to a hashed file name."""
    path = os.path.join(out, "data", "objects.json")
    if not os.path.exists(path):
        return {"count": 0}
    with open(path, encoding="utf-8") as fh:
        data = json.load(fh)
    ids = set()

    def walk(o):
        if isinstance(o, dict):
            sid = o.get("spriteId")
            if isinstance(sid, str) and sid:
                ids.add(sid)
            for v in o.values():
                walk(v)
        elif isinstance(o, list):
            for v in o:
                walk(v)
    walk(data)
    if not ids:
        return {"count": 0}
    mapping = {}
    pat = re.compile(r"""["'`]([^"'`]*?/ow/([\w\-]+)\.(?:png|webp|gif))["'`]\s*:\s*["'`]([^"'`]+?\.(?:png|webp|gif))["'`]""")
    for src in disc.bundles.values():
        for m in pat.finditer(src):
            mapping["ow/" + m.group(2)] = m.group(3)
    for sid in ids:
        if sid in mapping:
            continue
        name = sid.split("/")[-1]
        rx = re.compile(r"""(?:/assets/|["'`])(%s-[\w\-]{6,14}\.(?:png|webp|gif))""" % re.escape(name))
        for src in disc.bundles.values():
            m = rx.search(src)
            if m:
                mapping[sid] = "/assets/" + m.group(1)
                break
    if not mapping:
        snippets = []
        for src in disc.bundles.values():
            for m in re.finditer(r"ow/[\w\-]+", src):
                snippets.append(src[max(0, m.start() - 200): m.end() + 200])
                if len(snippets) >= 40:
                    break
            if len(snippets) >= 40:
                break
        write_text(os.path.join(out, "hints_object_sprites.txt"), "\n\n".join(snippets))
        todo("object sprites", "looked for ow/<name> in %d bundles" % len(disc.bundles), "see hints_object_sprites.txt")
        return {"count": 0, "wanted": len(ids)}
    wanted = sorted(mapping)
    urls = []
    for sid in wanted:
        v = mapping[sid]
        urls.append(urljoin(BASE + "/", v if v.startswith("/") else "/assets/" + v.rsplit("/", 1)[-1]))
    got = 0
    for (url, body), sid in zip(fetcher.get_many(urls), wanted):
        if body:
            ext = url.rsplit(".", 1)[-1]
            write_bytes(os.path.join(out, "sprites_ow", sid.split("/")[-1] + "." + ext), body)
            got += 1
    print("      object sprites: %d/%d ids found, %d downloaded" % (len(mapping), len(ids), got))
    return {"count": got, "wanted": len(ids)}


def urlsplit_path(url):
    return urlparse(url).path


# --------------------------------------------------------------------------
# landmarks (derived from the site's own object data)
# --------------------------------------------------------------------------

CENTRE_KINDS = {"pokecenter", "pokemon-center", "pokemoncenter", "nurse", "heal"}
SHOP_KINDS = {"shop", "mart", "pokemart", "department-store", "berry-shop"}


def point_in_polygon(x, y, poly):
    inside = False
    n = len(poly)
    for i in range(n):
        x1, y1 = poly[i]
        x2, y2 = poly[(i + 1) % n]
        if (y1 > y) != (y2 > y):
            if x1 + (y - y1) * (x2 - x1) / (y2 - y1) > x:
                inside = not inside
    return inside


def point_in_zone(x, y, zone):
    return any(point_in_polygon(x, y, p) for p in (zone.get("shape") or {}).get("polygons", []))


def derive_landmarks(data, manual):
    zones = {}
    for z in data["areas"]:
        if z.get("type") == "AREA":
            if z.get("slug"):
                zones[z["slug"]] = z
            if z.get("locationSlug"):
                zones.setdefault(z["locationSlug"], z)

    found, problems = [], []
    for obj in data["objects"].get("objects", []):
        if obj.get("interiorId"):
            continue            # inside a building or cave: its coordinates belong to that place's own plan
        kind = obj.get("kind") or obj.get("type")
        if kind not in CENTRE_KINDS and kind not in SHOP_KINDS:
            continue
        if obj.get("x") is None or obj.get("y") is None:
            continue
        lm = {"name": obj.get("label") or obj.get("name") or kind,
              "x": float(obj["x"]), "y": float(obj["y"]),
              "kind": kind, "source": "derived", "areaSlug": obj.get("areaSlug")}
        if kind in CENTRE_KINDS:
            zone = zones.get(obj.get("areaSlug"))
            if zone is None:
                lm["inside"] = None
                problems.append("centre %r: no AREA zone with slug %r"
                                % (lm["name"], obj.get("areaSlug")))
            else:
                lm["inside"] = point_in_zone(lm["x"], lm["y"], zone)
                lm["zoneSlug"] = zone.get("slug")
                if not lm["inside"]:
                    problems.append("centre %r (%.2f,%.2f) outside its own area %r"
                                    % (lm["name"], lm["x"], lm["y"], zone.get("slug")))
        found.append(lm)

    for spec in manual:
        try:
            name, coords = spec.rsplit("=", 1)
            x, y = (float(v) for v in coords.split(","))
        except ValueError:
            problems.append("bad --landmark %r (want name=x,y)" % spec)
            continue
        found.append({"name": name, "x": x, "y": y, "kind": "manual",
                      "source": "manual", "inside": None})

    if OUT_DIR:
        write_json(os.path.join(OUT_DIR, "landmarks_derived.json"),
                   {"landmarks": found, "problems": problems})
    return found, problems


def check_formula(landmarks, cells, tile_size):
    hits = {"xy": 0, "yx": 0}
    for lm in landmarks:
        for mode in ("xy", "yx"):
            px, py = (lm["x"], lm["y"]) if mode == "xy" else (lm["y"], lm["x"])
            if (int(py), int(px)) in cells:
                hits[mode] += 1
    chosen = "yx" if hits["yx"] > hits["xy"] else "xy"
    note = ("pixel_x = x * tileSize, pixel_y = y * tileSize" if chosen == "xy"
            else "pixel_x = y * tileSize, pixel_y = x * tileSize (axes swapped)")
    if chosen == "yx":
        todo("coordinate formula", "landmark tile probe",
             "swapped axes fit better (%d vs %d)" % (hits["yx"], hits["xy"]))
    return {"chosen": chosen, "hits": hits, "note": note,
            "agreeing": hits[chosen], "total": len(landmarks)}


# --------------------------------------------------------------------------
# validation
# --------------------------------------------------------------------------

def validate(out, data, bounds, tile_size, landmarks, levels, lm_problems, formula):
    problems = list(lm_problems)
    counts = defaultdict(int)

    floor = data["floorEncounters"]
    area_enc = data["areaEncounters"]
    area_slugs = ({z.get("slug") for z in data["areas"]} | {z.get("locationSlug") for z in data["areas"]}
                  | {z.get("slug") for z in data["coarse"]} | {z.get("locationSlug") for z in data["coarse"]}
                  | set(data["areaEncounters"]))

    for zone in data["areas"]:
        if zone.get("type") == "HABITAT":
            key = zone.get("encounterAreaSlug")
            if key and key not in floor:
                problems.append("patch %s -> missing floorEncounters key %s"
                                % (zone.get("slug"), key))
                counts["orphanPatches"] += 1
        elif zone.get("type") == "AREA":
            key = zone.get("locationSlug")
            if key and key not in area_enc:
                problems.append("area %s -> missing areaEncounters key %s"
                                % (zone.get("slug"), key))
                counts["orphanAreas"] += 1
    for obj in data["objects"].get("objects", []):
        if obj.get("areaSlug") and not obj.get("interiorId") and obj["areaSlug"] not in area_slugs:
            problems.append("object %s -> missing area %s"
                            % (obj.get("label") or obj.get("id"), obj["areaSlug"]))
            counts["orphanObjects"] += 1

    idx_path = os.path.join(out, "sprites_index.json")
    sprite_missing = []
    if os.path.exists(idx_path):
        with open(idx_path, encoding="utf-8") as fh:
            for k, v in json.load(fh).items():
                if not os.path.exists(os.path.join(out, v)):
                    sprite_missing.append(k)
    else:
        sprite_missing.append("sprites_index.json absent")

    names = {}
    names_path = os.path.join(out, "names_fr.json")
    if os.path.exists(names_path):
        with open(names_path, encoding="utf-8") as fh:
            names = json.load(fh)
    no_fr = names.get("_untranslated", [])
    fr_missing_pokemon = [u["key"] for u in no_fr if u["kind"] == "pokemon"]
    fr_missing_items = [u["key"] for u in no_fr if u["kind"] == "item"]

    max_x = (bounds["max_col"] + 1) * tile_size
    max_y = (bounds["max_row"] + 1) * tile_size
    for zone in data["areas"]:
        for poly in (zone.get("shape") or {}).get("polygons", []):
            for x, y in poly:
                if not (0 <= x * tile_size <= max_x and 0 <= y * tile_size <= max_y):
                    problems.append("polygon point outside bounds: %s (%s,%s)"
                                    % (zone.get("slug"), x, y))
                    counts["polyOutOfBounds"] += 1
                    break

    lm_rows = []
    for lm in landmarks:
        px, py = ((lm["x"], lm["y"]) if formula["chosen"] == "xy" else (lm["y"], lm["x"]))
        px, py = int(px * tile_size), int(py * tile_size)
        inside = 0 <= px <= max_x and 0 <= py <= max_y
        mark = "inside" if inside else "OUTSIDE"
        if lm.get("inside") is False:
            mark += ", outside its own area"
        lm_rows.append("| %s | %s | %d,%d | %s |"
                       % (lm["name"], "%.2f,%.2f" % (lm["x"], lm["y"]), px, py, mark))
        if not inside:
            problems.append("landmark %r outside tile bounds" % lm["name"])
    if not landmarks:
        lm_rows.append("| _(none)_ | | | |")

    overlay = make_overlay(out, data, bounds, tile_size)
    total_mb = dir_size(out) / 1e6

    verdict = "PASS" if not problems else "FAIL (%d)" % len(problems)
    md = ["# Validation - %s" % os.path.basename(out), "",
          "Verdict: **%s**" % verdict, "",
          "## Joins", "",
          "- orphan habitat patches: %d" % counts["orphanPatches"],
          "- orphan AREA locations: %d" % counts["orphanAreas"],
          "- orphan objects: %d" % counts["orphanObjects"], "",
          "## Assets", "",
          "- sprites unresolved: %d" % len(sprite_missing),
          "- pokemon without FR name: %d" % len(fr_missing_pokemon),
          "- items without FR name: %d" % len(fr_missing_items), "",
          "## Geometry", "",
          "- polygon points outside tile bounds: %d" % counts["polyOutOfBounds"],
          "- check_overlay.png: %s" % ("written" if overlay else "NOT written"), "",
          "## Landmarks (derived from objects.json + manual)", "",
          "Formula used: `%s` - fits %d/%d landmarks (xy=%d, yx=%d)."
          % (formula["note"], formula["agreeing"], formula["total"],
             formula["hits"]["xy"], formula["hits"]["yx"]), "",
          "| name | map units | pixel | status |", "|---|---|---|---|"] + lm_rows + [
          "", "## Volume", "",
          "- tiles per level: %s" % ", ".join("%s=%d" % (l["name"], l["cells"]) for l in levels),
          "- total folder size: %.2f MB" % total_mb, "",
          "## Problems", ""] + (["- " + p for p in problems[:400]] or ["- none"])

    summary = ("validation: %s | orphans p/a/o=%d/%d/%d | sprites missing=%d | "
               "no-FR pokemon=%d items=%d | %.1f MB"
               % (verdict, counts["orphanPatches"], counts["orphanAreas"],
                  counts["orphanObjects"], len(sprite_missing),
                  len(fr_missing_pokemon), len(fr_missing_items), total_mb))
    return {"md": "\n".join(md), "summary": summary}


def dir_size(path):
    total = 0
    for root, _, files in os.walk(path):
        for f in files:
            try:
                total += os.path.getsize(os.path.join(root, f))
            except OSError:
                pass
    return total


def make_overlay(out, data, bounds, tile_size):
    if not HAVE_PIL:
        todo("check_overlay.png", "Pillow", "Pillow not installed")
        return False
    tiles_root = os.path.join(out, "tiles")
    if not os.path.isdir(tiles_root):
        return False
    levels = [d for d in os.listdir(tiles_root) if os.path.isdir(os.path.join(tiles_root, d))]
    if not levels:
        return False
    src_dir = os.path.join(tiles_root, "small" if "small" in levels else levels[0])

    cols = bounds["max_col"] - bounds["min_col"] + 1
    rows = bounds["max_row"] - bounds["min_row"] + 1
    if cols <= 0 or rows <= 0:
        return False
    cell = max(8, min(64, 1800 // max(cols, rows) if max(cols, rows) else 32))
    img = Image.new("RGB", (cols * cell, rows * cell), (18, 24, 32))
    for name in os.listdir(src_dir):
        m = re.match(r"(\d+)_(\d+)\.\w+$", name)
        if not m:
            continue
        r, c = int(m.group(1)) - bounds["min_row"], int(m.group(2)) - bounds["min_col"]
        if not (0 <= r < rows and 0 <= c < cols):
            continue
        try:
            tile = Image.open(os.path.join(src_dir, name)).convert("RGB")
            img.paste(tile.resize((cell, cell)), (c * cell, r * cell))
        except Exception:
            pass

    draw = ImageDraw.Draw(img)
    per_px = cell / tile_size
    for zone in data["areas"]:
        colour = (90, 200, 255) if zone.get("type") == "AREA" else (120, 255, 140)
        for poly in (zone.get("shape") or {}).get("polygons", []):
            pts = [((x * tile_size - bounds["min_col"] * tile_size) * per_px,
                    (y * tile_size - bounds["min_row"] * tile_size) * per_px) for x, y in poly]
            if len(pts) > 1:
                draw.line(pts + [pts[0]], fill=colour, width=1)
    for obj in data["objects"].get("objects", []):
        x, y = obj.get("x"), obj.get("y")
        if x is None or y is None or obj.get("interiorId"):
            continue
        px = (x * tile_size - bounds["min_col"] * tile_size) * per_px
        py = (y * tile_size - bounds["min_row"] * tile_size) * per_px
        draw.ellipse([px - 2, py - 2, px + 2, py + 2], fill=(255, 90, 90))

    img.save(os.path.join(out, "check_overlay.png"))
    return True


# --------------------------------------------------------------------------
# TODO file
# --------------------------------------------------------------------------

def write_todo(out):
    lines = ["# TODO_MISSING", "",
             "Things the tool looked for and did not find. Fix the regex or add the",
             "asset by hand; the manifest still lists them.", ""]
    if not TODO:
        lines.append("Nothing missing.")
    for i, item in enumerate(TODO, 1):
        lines += ["## %d. %s" % (i, item["what"]), "",
                  "- looked in: `%s`" % item["where_looked"]]
        if item["detail"]:
            lines.append("- detail: %s" % item["detail"])
        lines.append("")
    write_text(os.path.join(out, "TODO_MISSING.md"), "\n".join(lines))


# --------------------------------------------------------------------------
# extraction
# --------------------------------------------------------------------------

# --------------------------------------------------------------------------
# full site mirror
# --------------------------------------------------------------------------

def mirror_path(url):
    parts = urlparse(url)
    host = (parts.hostname or "").lower()
    path = parts.path or "/"
    if path.endswith("/") or "." not in path.rsplit("/", 1)[-1]:
        path = path.rstrip("/") + "/index.html"
    segs = [re.sub(r'[<>:"|?*\\]', "_", x) for x in path.split("/") if x not in ("", ".", "..")]
    if parts.query and host not in OWN_HOSTS:
        segs[-1] += "__" + hashlib.sha1(parts.query.encode()).hexdigest()[:8]
    if host not in OWN_HOSTS:
        segs = ["_external", host] + segs
    return os.path.join(MIRROR_DIR, *segs)


_FILE_EXT = r"js|mjs|css|json|webp|png|jpe?g|gif|svg|ico|avif|woff2?|ttf|otf|eot|mp3|ogg|wav|mp4|webm|wasm|txt|xml|webmanifest|map|html|pdf"
REF_RX = re.compile(r"""["'`(=]\s*((?:https?:)?//[^\s"'`)<>\\]+|[\w\-@%+.~/]*[\w\-@%+~/]\.(?:@EXT@)(?:\?[^\s"'`)<>\\]*)?)\s*["'`)>]""".replace("@EXT@", _FILE_EXT), re.I)
CSS_URL_RX = re.compile(r"""url\(\s*["']?([^"')\s]+)["']?\s*\)""", re.I)


def _allowed_host(url):
    host = (urlparse(url).hostname or "").lower()
    return host in OWN_HOSTS or host in EXTRA_HOSTS


def _refs_in(url, text, kind):
    """Addresses of other files mentioned in a file."""
    found = set()
    cands = [m.group(1) for m in REF_RX.finditer(text)]
    cands += [m.group(1) for m in CSS_URL_RX.finditer(text)]
    if kind == "html":
        cands += re.findall(r"""(?:src|href|content|poster|data-src)\s*=\s*["']([^"']+)["']""", text, re.I)
        for ss in re.findall(r"""srcset\s*=\s*["']([^"']+)["']""", text, re.I):
            cands += [x.strip().split(" ")[0] for x in ss.split(",")]
    if kind == "xml":
        cands += re.findall(r"<loc>\s*([^<\s]+)\s*</loc>", text)
    for c in cands:
        c = c.strip()
        if not c or c.startswith(("data:", "blob:", "mailto:", "javascript:", "#")) or "${" in c or "{" in c:
            continue
        c = c.split("#")[0]
        if re.search(r"[\s,;=]", c.split("?")[0]) or c.startswith(("width", "text/", "application/")):
            continue    # a setting such as "width=device-width, initial-scale=1", not an address
        if c.startswith("//"):
            c = "https:" + c
        try:
            opts = [urljoin(url, c)]
            if not c.startswith(("/", ".", "http")) and kind == "js":
                opts.append(urljoin(BASE + "/", c))      # Vite lists chunks as "assets/x.js" relative to the site root
            for u in opts:
                if u.startswith("http") and _allowed_host(u):
                    found.add(u.split("?")[0] if urlparse(u).hostname in OWN_HOSTS else u)
        except ValueError:
            continue
    return found


def _kind_of(url):
    last = urlparse(url).path.rsplit("/", 1)[-1].lower()
    ext = last.rsplit(".", 1)[-1] if "." in last else ""
    if ext in ("js", "mjs"):
        return "js"
    if ext == "css":
        return "css"
    if ext in ("json", "webmanifest", "map"):
        return "json"
    if ext in ("xml", "txt"):
        return "xml"
    if ext in ("html", "htm", ""):
        return "html"
    return None


_HREFLANG_RX = re.compile(r"""<link[^>]+hreflang=["']fr[^"']*["'][^>]*href=["']([^"']+)["']|<link[^>]+href=["']([^"']+)["'][^>]*hreflang=["']fr[^"']*["']""", re.I)


def mirror_site(fetcher, out, scopes=()):
    """Copy the whole site: pages, every script, style, font, picture and data file reachable from it, to out/_site."""
    global MIRROR_DIR
    MIRROR_DIR = os.path.join(out, "_site")
    os.makedirs(MIRROR_DIR, exist_ok=True)
    print("[mirror] copying the whole site into %s" % MIRROR_DIR)
    seeds = ["/", "/index.html", "/robots.txt", "/sitemap.xml", "/manifest.webmanifest", "/manifest.json", "/site.webmanifest",
             "/sw.js", "/service-worker.js", "/registerSW.js", "/favicon.ico", "/favicon.svg", "/apple-touch-icon.png", "/maps", "/404.html"]
    seeds += ["/maps/%s" % x for x in scopes]
    # the French version of the site: its pages, plus any French address the pages announce (hreflang links)
    seeds += ["/fr", "/fr/", "/fr/maps"] + ["/fr/maps/%s" % x for x in scopes]
    queue = [BASE + x for x in seeds]
    for page in ("/", "/maps"):
        try:
            body = fetcher.get(BASE + page)
        except Exception:
            body = None
        if body:
            for m in _HREFLANG_RX.finditer(body.decode("utf-8", "replace")):
                href = m.group(1) or m.group(2)
                if href and "/fr" in href.lower():
                    queue.append(urljoin(BASE + page, href).split("#")[0])
    seen, missing, errors = set(), [], []
    files = 0
    pending = list(dict.fromkeys(queue))
    try:
        _crawl(fetcher, pending, seen, missing, errors)
    except KeyboardInterrupt:
        raise
    except Exception as exc:
        errors.append("crawl stopped: %s: %s" % (type(exc).__name__, exc))
        print("  ! the crawl stopped (%s); the report is still written" % exc)
    files = len(seen) - len(missing)
    return _finish_mirror(fetcher, seen, missing, errors, files)


def _crawl(fetcher, pending, seen, missing, errors):
    files = 0
    while pending and files < 200000:
        batch, pending = pending[:96], pending[96:]
        batch = [u for u in batch if u not in seen]
        for u in batch:
            seen.add(u)
        if not batch:
            continue
        for url, body in fetcher.get_many(batch):
            if not body:
                missing.append(url)
                continue
            files += 1
            kind = _kind_of(url)
            if kind is None:
                continue
            text = body.decode("utf-8", "replace")
            try:
                refs = _refs_in(url, text, kind)
            except Exception as exc:        # a strange string in a script must never stop the copy
                errors.append("%s: %s" % (url, exc))
                refs = set()
            for ref in refs:
                if ref not in seen:
                    pending.append(ref)
            if kind == "js" and urlparse(url).hostname in OWN_HOSTS:
                pending.append(url + ".map")      # the original source code, when the site publishes it
        if files and files % 500 < 96:
            print("      %d files, %d still to look at" % (files, len(pending)))


def _finish_mirror(fetcher, seen, missing, errors, files):
    # every Pokémon picture of the site (names are probed once, then the whole range is taken)
    for folder in ("/sprites/pokemon/regular/", "/sprites/pokemon/shiny/", "/sprites/pokemon/icons/"):
        try:
            if not fetcher.get(BASE + folder + "25_default.png"):
                continue
        except Exception:
            continue
        urls = [BASE + folder + "%d_default.png" % i for i in range(1, 1130)]
        got = sum(1 for _, b in fetcher.get_many(urls) if b)
        print("      %s: %d pictures" % (folder, got))
    report = {"files": files, "missing": len(missing), "seen": len(seen), "errors": len(errors)}
    write_json(os.path.join(MIRROR_DIR, "_mirror_report.json"), dict(report, missingSample=missing[:300], errorSample=errors[:50]))
    print("      mirror: %d files kept, %d addresses had nothing" % (files, len(missing)))
    return report


def discover(fetcher, page_url):
    disc = Discovery(fetcher, page_url)
    disc.fetch_page()
    entry = disc.collect_page_refs()
    if not entry:
        raise DiscoveryError('no <script type="module" src> or modulepreload on the page')
    disc.crawl_bundles(entry)
    disc.scan()
    return disc


def list_maps(fetcher):
    scopes = discover(fetcher, BASE + "/maps").valid_scopes()
    for sc in scopes:
        print(sc)
    print("\n%d map(s). Use: --scope <name>" % len(scopes))


def is_root(url):
    return urlparse(url).path.strip("/") in ("", "maps")



PACK_MB = 300


# Files the offline copy was seen asking for and not finding (reported by the app's journal).
KNOWN_MISSING = (
    '/assets/ci/maps-square/lumiose/dark/rest.webp',
    '/assets/y-Bf0hwaV1.svg',
    '/assets/x-K68P4j4r.svg',
    '/assets/pearl-I1OnfjeM.svg',
    '/assets/diamond-BVDBvZJd.svg',
    '/assets/platinum-CIemoc9e.svg',
    '/assets/ci/maps-square/paldea/dark/rest.webp',
    '/assets/ci/cartridges/legends-za.webp',
    '/assets/ci/cartridges/violet.webp',
    '/assets/ci/cartridges/scarlet.webp',
    '/assets/ci/maps-square/blueberry/dark/rest.webp',
    '/assets/ci/maps-square/galar/dark/rest.webp',
    '/assets/ci/cartridges/legends-arceus.webp',
    '/assets/ci/maps-square/sinnoh-bdsp/dark/rest.webp',
    '/assets/ci/maps-square/kitakami/dark/rest.webp',
    '/assets/ci/maps-square/hisui/dark/rest.webp',
    '/assets/ci/maps-square/unova-b2w2/dark/rest.webp',
    '/assets/ci/cartridges/pearl.webp',
    '/assets/ci/maps-square/alola/dark/rest.webp',
    '/assets/ci/cartridges/diamond.webp',
    '/assets/ci/maps-square/kalos/dark/rest.webp',
    '/assets/ci/maps-square/sinnoh/dark/rest.webp',
    '/assets/ci/cartridges/heartgold.webp',
    '/assets/ci/maps-square/johto-hgss/dark/rest.webp',
    '/assets/ci/cartridges/platinum.webp',
    '/assets/ci/cartridges/sapphire.webp',
    '/assets/ci/cartridges/ruby.webp',
    '/assets/ci/cartridges/soulsilver.webp',
    '/assets/ci/maps-square/hoenn/dark/rest.webp',
    '/assets/ci/maps-square/kanto-frlg/dark/rest.webp',
    '/assets/ci/cartridges/firered.webp',
    '/assets/ci/cartridges/leafgreen.webp',
    '/assets/ci/cartridges/emerald.webp',
    '/assets/ci/cartridges/silver.webp',
    '/assets/ci/cartridges/gold.webp',
    '/assets/ci/maps-square/sevii/dark/rest.webp',
    '/assets/ci/maps-square/kanto-rby/dark/rest.webp',
    '/assets/ci/cartridges/red.webp',
    '/assets/ci/cartridges/blue.webp',
    '/assets/ci/cartridges/crystal.webp',
    '/assets/ci/maps-square/winds-waves/dark/rest.webp',
    '/assets/ci/maps-square/johto-gsc/dark/rest.webp',
    '/assets/ci/cartridges/yellow.webp',
    '/assets/maps/gen9-lumiose/preview.webp',
    '/assets/maps/gen9-paldea/preview.webp',
    '/assets/maps/gen8-hisui/preview-card.webp',
    '/assets/maps/gen8-sinnoh/preview-card.webp',
    '/assets/maps/gen9-lumiose/preview.png',
    '/assets/maps/gen9-kitakami/preview.webp',
    '/assets/maps/gen8-galar/preview-card.webp',
    '/assets/maps/gen9-paldea/preview.png',
    '/assets/maps/gen9-blueberry/preview.webp',
    '/assets/maps/gen6-kalos/preview-card.webp',
    '/assets/maps/gen5-unova/preview-card.webp',
    '/assets/maps/gen4-johto/preview-card.webp',
    '/assets/maps/gen4-sinnoh/preview-card.webp',
    '/assets/maps/gen3-kanto/preview-card.webp',
    '/assets/maps/gen2-johto/preview-card.webp',
    '/assets/maps/gen7-alola/preview.webp',
    '/assets/maps/gen1-kanto/preview-card.webp',
    '/assets/maps/gen3-hoenn/preview-card.webp',
    '/assets/ci/maps-square/winds-waves/light/rest.webp',
    '/assets/ci/maps-square/unova-b2w2/light/rest.webp',
    '/assets/ci/maps-square/kanto-frlg/light/rest.webp',
    '/assets/maps/gen3-sevii/preview-card.webp',
    '/assets/maps/gen9-kitakami/preview.png',
    '/assets/maps/gen8-sinnoh/preview-card.png',
    '/assets/maps/gen8-hisui/preview-card.png',
    '/assets/maps/gen9-blueberry/preview.png',
    '/assets/maps/gen4-johto/preview-card.png',
    '/assets/maps/gen4-sinnoh/preview-card.png',
    '/assets/maps/gen8-galar/preview-card.png',
    '/assets/maps/gen6-kalos/preview-card.png',
    '/assets/maps/gen2-johto/preview-card.png',
    '/assets/maps/gen7-alola/preview.png',
    '/assets/ci/maps-square/unova-b2w2/light/rest.png',
    '/assets/maps/gen1-kanto/preview-card.png',
    '/assets/maps/gen3-sevii/preview-card.png',
    '/assets/ci/maps-square/winds-waves/light/rest.png',
    '/assets/ci/maps-square/kanto-frlg/light/rest.png',
    '/assets/maps/gen3-hoenn/preview-card.png',
    '/assets/maps/gen5-unova/preview-card.png',
    '/assets/maps/gen3-kanto/preview-card.png',
    '/assets/encounter-catch-link-DLrGNiga.js',
    '/assets/celadon-prizes-DDGbN-lG.js',
    '/assets/feature-detail-content-CHZp-bL0.css',
    '/assets/mart-employee-2QmL0YN9.png',
    '/assets/pokefan-m-BTQIPteJ.png',
)


_NAME_RX = re.compile(r"[A-Za-z0-9_.\-]+-[A-Za-z0-9_\-]{8}\.(?:js|css|png|svg|webp|jpe?g|woff2?|json)")


def _drop_empty(fetcher, url):
    """A 404 is remembered as an empty cache file; forget it so the address is asked again."""
    p = fetcher._path(url)
    try:
        if os.path.exists(p) and os.path.getsize(p) == 0:
            os.remove(p)
    except OSError:
        pass


def resync_site(fetcher, out, scopes):
    """The site was rebuilt since the first copy: take the pages, scripts and styles of the CURRENT version, so that every
    chunk, picture and data file they name is the one the site has now. Pictures, tiles and sprites already kept stay."""
    root = os.path.join(out, "_site")
    gone = 0
    fetcher.fresh_after = time.time()
    if not fetcher.get(BASE + "/"):        # never throw the old pages away unless the current ones can be taken
        print("  ! the site's home page cannot be read right now; nothing was removed, try again later")
        fetcher.fresh_after = None
        return
    if os.path.isdir(root):
        for dp, _, names in os.walk(root):
            for n in names:
                if n.lower().endswith((".js", ".mjs", ".css", ".html", ".map")) or "." not in n:
                    try:
                        os.remove(os.path.join(dp, n))
                        gone += 1
                    except OSError:
                        pass
    print("[resync] %d old pages/scripts/styles removed from the copy; taking the current ones" % gone)
    fetcher.fresh_after = time.time()
    mirror_site(fetcher, out, scopes)
    repair_site(fetcher, out, scopes)
    pack_site(out, scopes)


def finish_site(fetcher, out, scopes):
    """One command for everything: the current pages and scripts when the site answers (else the ones already kept), the French
    version, the files still missing, and the zips."""
    try:
        reachable = bool(fetcher.get(BASE + "/", refresh=True))     # a real request, not the cache
    except Exception:
        reachable = False
    if reachable:
        resync_site(fetcher, out, scopes)
        return
    print("  ! the site refuses or does not answer: nothing is asked of it, the copy is rebuilt from what was already kept")
    global MIRROR_DIR
    MIRROR_DIR = os.path.join(out, "_site")
    fetcher.offline = True
    mirror_site(fetcher, out, scopes)
    pack_site(out, scopes)


def repair_site(fetcher, out, scopes=()):
    """Second pass: ask again for what the pages still reference but the copy lacks (hashed pictures and chunks, the other tile
    formats, the 'overview' tile level, and the files the app reported)."""
    root = os.path.join(out, "_site")
    if not os.path.isdir(root):
        return
    print("[repair] looking for files the site needs and the copy lacks")
    wanted = set(BASE + u for u in KNOWN_MISSING)
    extra = os.path.join(out, "missing_urls.txt")
    if os.path.isfile(extra):
        for line in open(extra, encoding="utf-8", errors="replace"):
            m = re.search(r"pokemaps\.net(/\S+)", line)
            if m:
                wanted.add(BASE + m.group(1))
    # hashed names written inside the site's own scripts and styles
    have = set()
    assets = os.path.join(root, "assets")
    if os.path.isdir(assets):
        for dp, _, names in os.walk(assets):
            have.update(names)
    mentioned = set()
    for dp, _, names in os.walk(root):
        if "_external" in dp:
            continue
        for n in names:
            if n.lower().endswith((".js", ".css", ".html")):
                try:
                    with open(os.path.join(dp, n), encoding="utf-8", errors="replace") as fh:
                        mentioned.update(_NAME_RX.findall(fh.read()))
                except OSError:
                    pass
    lacking = sorted(x for x in mentioned if x not in have)
    for x in lacking:
        wanted.add(BASE + "/assets/" + x)
    # the other picture format of every tile, and the overview level
    tile_dirs = {}
    for dp, _, names in os.walk(root):
        if os.sep + "tiles" + os.sep in dp + os.sep or dp.endswith(os.sep + "tiles"):
            tile_dirs[dp] = names
    for dp, names in tile_dirs.items():
        rel = os.path.relpath(dp, root).replace(os.sep, "/")
        for n in names:
            stem, ext = os.path.splitext(n)
            if ext.lower() == ".webp":
                wanted.add("%s/%s/%s.png" % (BASE, rel, stem))
    for sc in scopes:
        base = "%s/assets/maps/%s/tiles/overview/%s_overview_" % (BASE, sc, sc.replace("-", "_"))
        for r in range(10):
            for c in range(14):
                for ext in (".png", ".webp"):
                    wanted.add("%s%03d_%03d%s" % (base, r, c, ext))
    todo = [u for u in sorted(wanted) if not os.path.exists(mirror_path(u))]
    print("      %d addresses to ask again (%d hashed names found in the code)" % (len(todo), len(lacking)))
    for u in todo:
        _drop_empty(fetcher, u)
    got = 0
    for _, body in fetcher.get_many(todo):
        if body:
            got += 1
    print("      repair: %d files found" % got)

def pack_site(out, scopes=()):
    """Cut out/_site into zips of at most PACK_MB each: the code and data (core), one set of pictures per map, and one set per
    picture folder (Pokémon sprites, guides...). The app unpacks any of them into the same place, in any order."""
    import zipfile
    root = os.path.join(out, "_site")
    if not os.path.isdir(root):
        print("  ! no _site folder to pack (run once without --pack-only)")
        return
    dest = os.path.join(out, "_packs")
    os.makedirs(dest, exist_ok=True)
    for old in os.listdir(dest):
        if old.startswith("site-") and old.endswith(".zip"):
            os.remove(os.path.join(dest, old))
    if not scopes:
        scopes = sorted(d for d in os.listdir(out) if os.path.isfile(os.path.join(out, d, "manifest.json")))
    scopes = list(scopes)
    img = (".webp", ".png", ".jpg", ".jpeg", ".avif", ".gif")
    limit = PACK_MB * 1048576
    groups, folders = {}, {}
    for dirpath, _, names in os.walk(root):
        for name in names:
            if name == "_mirror_report.json":
                continue
            full = os.path.join(dirpath, name)
            rel = os.path.relpath(full, root).replace(os.sep, "/")
            segs = rel.split("/")[:-1]
            size = os.path.getsize(full)
            top = "/".join(segs[:2]) or "(root)"
            folders[top] = folders.get(top, 0) + size
            g = "core"
            if name.lower().endswith(img):
                g = "img-" + (re.sub(r"[^A-Za-z0-9\-]+", "_", "_".join(segs[:3])) or "root")
                for sc in scopes:
                    if sc in segs:
                        g = "map-" + sc
                        break
            groups.setdefault(g, []).append((full, rel, size))
    print("      heaviest folders of the copy:")
    for k, v in sorted(folders.items(), key=lambda kv: -kv[1])[:12]:
        print("        %8.1f MB  %s" % (v / 1048576.0, k))
    info = {}
    for g in sorted(groups, key=lambda x: (x != "core", x)):
        parts, cur, acc = [], [], 0
        for item in sorted(groups[g], key=lambda t: t[1]):
            if cur and acc + item[2] > limit:
                parts.append(cur)
                cur, acc = [], 0
            cur.append(item)
            acc += item[2]
        if cur:
            parts.append(cur)
        for n, part in enumerate(parts, 1):
            label = g if len(parts) == 1 else "%s-%d" % (g, n)
            path = os.path.join(dest, "site-%s.zip" % label)
            with zipfile.ZipFile(path, "w", allowZip64=True) as z:
                for full, rel, _ in part:
                    packed = zipfile.ZIP_STORED if rel.lower().endswith(img + (".woff2", ".mp3", ".ogg")) else zipfile.ZIP_DEFLATED
                    z.write(full, rel, compress_type=packed)
            with zipfile.ZipFile(path) as z:        # read it back: a broken zip is found here, not on the phone
                if len(z.namelist()) != len(part):
                    raise RuntimeError("zip check failed for " + path)
            mb = os.path.getsize(path) / 1048576.0
            info[label] = {"files": len(part), "mb": round(mb, 1)}
            print("      %-34s %6d files %9.1f MB" % (label, len(part), mb))
    write_json(os.path.join(dest, "packs.json"), info)
    print("      packs written to %s" % dest)


def extract_all(args):
    """Every map of the site, one after the other. A failing map does not stop the others."""
    fetcher = Fetcher(args.cache, refresh=args.refresh, workers=args.workers)
    scopes = discover(fetcher, args.url).valid_scopes()
    if not scopes:
        raise DiscoveryError("no map found in the site's code (no '<scope>.areas-<hash>.json' name)")
    print("%d maps found: %s\n" % (len(scopes), ", ".join(scopes)))
    if getattr(args, "mirror", True):
        try:
            mirror_site(fetcher, args.out, scopes)
        except KeyboardInterrupt:
            raise
        except Exception as exc:
            print("  ! the site mirror stopped: %s" % exc)
        try:
            repair_site(fetcher, args.out, scopes)
        except KeyboardInterrupt:
            raise
        except Exception as exc:
            print("  ! the repair pass stopped: %s" % exc)
        try:
            pack_site(args.out, scopes)
        except Exception as exc:
            print("  ! packing the site failed: %s" % exc)
    done, failed = [], []
    for i, scope in enumerate(scopes, 1):
        print("=" * 62)
        print("MAP %d/%d  %s" % (i, len(scopes), scope))
        print("=" * 62)
        one = argparse.Namespace(**vars(args))
        one.url = BASE + "/maps"
        one.interactive = False
        try:
            if extract(one, scope=scope) == 0:
                done.append(scope)
        except KeyboardInterrupt:
            raise
        except Exception as exc:
            failed.append((scope, "%s: %s" % (type(exc).__name__, exc)))
            print("  ! skipped: %s" % exc)
    lines = ["# All maps", "", "Done: %d, failed: %d" % (len(done), len(failed)), ""]
    lines += ["- OK  " + u for u in done] + ["- FAILED  %s  (%s)" % f for f in failed]
    os.makedirs(args.out, exist_ok=True)
    write_text(os.path.join(args.out, "_all_maps_report.md"), "\n".join(lines))
    print("\n%d maps done, %d failed. See _all_maps_report.md" % (len(done), len(failed)))
    return 0 if not failed else 2


def extract(args, scope=None):
    global OUT_DIR
    TODO.clear()
    global MIRROR_DIR
    if getattr(args, "mirror", True) and MIRROR_DIR is None:
        MIRROR_DIR = os.path.join(args.out, "_site")
    page_url = args.url.rstrip("/")
    fetcher = Fetcher(args.cache, refresh=args.refresh, workers=args.workers)
    disc = Discovery(fetcher, page_url)

    print("[1/9] page")
    disc.fetch_page()
    entry = disc.collect_page_refs()
    if not entry:
        raise DiscoveryError('no <script type="module" src> or modulepreload on the page')

    print("[2/9] bundles (%d entry points)" % len(entry))
    disc.crawl_bundles(entry)
    disc.scan()
    print("      %d bundles, %d asset names, %d scopes, %d tile templates"
          % (len(disc.bundles), len(disc.assets), len(disc.scopes), len(disc.tile_templates)))

    scope = disc.pick_scope(page_url, forced=scope or args.scope, interactive=getattr(args, "interactive", False))
    out = os.path.join(args.out, scope)
    OUT_DIR = out
    os.makedirs(out, exist_ok=True)
    print("      scope = %s -> %s" % (scope, out))

    if not disc.assets:
        raise DiscoveryError("no hashed JSON names found. Regex assets/([\\w.\\-]+\\.json) "
                             "over %d bundles matched nothing." % len(disc.bundles))

    print("[3/9] data tables")
    tables = {
        "areas": find_asset(disc.assets, "areas", scope),
        "preview": find_asset(disc.assets, "previewAreas", scope),
        "coarse": find_asset(disc.assets, "coarseAreas", scope),
        "areaEnc": find_asset(disc.assets, "areaEncounters", scope),
        "floorEnc": find_asset(disc.assets, "floorEncounters", scope),
        "objects": find_asset(disc.assets, "ingameObjects", scope),
    }
    for k, v in tables.items():
        if not v:
            todo("%s table" % k, "bundle asset names")

    data = {
        "areas": load_asset(fetcher, tables["areas"], "areas") or [],
        "preview": load_asset(fetcher, tables["preview"], "previewAreas") or [],
        "coarse": load_asset(fetcher, tables["coarse"], "coarseAreas") or [],
        "areaEncounters": load_asset(fetcher, tables["areaEnc"], "areaEncounters") or {},
        "floorEncounters": load_asset(fetcher, tables["floorEnc"], "floorEncounters") or {},
        "objects": load_asset(fetcher, tables["objects"], "ingameObjects") or {},
    }
    if not data["areas"]:
        raise DiscoveryError("areas table empty or missing - cannot continue")

    scope_names = sorted(a for a in disc.assets if a.startswith(scope + "."))
    write_json(os.path.join(out, "all_asset_names.json"), scope_names)
    known_files = {v for v in tables.values() if v}
    for name in [n for n in scope_names if n not in known_files and n.endswith(".json")]:
        try:
            body = fetcher.get("%s/assets/%s" % (BASE, name), allow_404=True)
        except DiscoveryError as exc:
            todo("extra table " + name, "assets", str(exc))
            continue
        if body:
            write_bytes(os.path.join(out, "data", "extra", name), body)
            print("      extra table: %s" % name)
    write_text(os.path.join(out, "hints_site_code.txt"), disc.code_hints())
    interior_info = fetch_interiors(fetcher, out, scope)
    write_json(os.path.join(out, "data", "areas.json"), data["areas"])
    if data["preview"]:
        write_json(os.path.join(out, "data", "areasPreview.json"), data["preview"])
    if data["coarse"]:
        write_json(os.path.join(out, "data", "coarseAreas.json"), data["coarse"])
    write_json(os.path.join(out, "data", "areaEncounters.json"), data["areaEncounters"])
    write_json(os.path.join(out, "data", "floorEncounters.json"), data["floorEncounters"])
    write_json(os.path.join(out, "data", "objects.json"), data["objects"])
    sprite_info = fetch_object_sprites(fetcher, disc, out, scope)

    print("[4/9] tiles")
    if args.tile_template:
        builder, extra_val = Template(args.tile_template, "cli"), ""
        print("      tile builder from --tile-template")
    else:
        builder, extra_val = disc.pick_tile_builder(scope)
    disc.levels = disc.expand_levels(builder, scope, extra_val)
    print("      levels: %s" % ", ".join(disc.levels))

    tile_ext = "webp"
    for e in EXT_RE.findall(builder.raw):
        tile_ext = e
        break

    cols, rows = grid_from_data(data)
    grid_source = "data extents"
    tile_size = 512

    def tile_url(level, row, col, ext=tile_ext):
        return urljoin(BASE + "/", builder.render(
            scope=scope.replace("-", "_"), level=level, row=row, col=col,
            extra=extra_val, ext=ext))

    levels_downloaded = []
    existing_cells = set()
    bounds = None
    if not args.no_tiles:
        wanted = disc.levels if args.levels == "all" else [l.strip() for l in args.levels.split(",")]
        for level in [w for w in wanted if w]:
            existing = set()

            def pull(todo_cells, level=level, existing=existing):
                urls = [tile_url(level, r, c) for r, c in todo_cells]
                for (url, body), (r, c) in zip(fetcher.get_many(urls), todo_cells):
                    if body:
                        write_bytes(os.path.join(out, "tiles", level, "%03d_%03d.%s" % (r, c, tile_ext)), body)
                        existing.add((r, c))

            pull([(r, c) for r in range(rows) for c in range(cols)])
            while True:          # tiles touching the edge of the grid: look further out
                grow_r = any(r >= rows - 1 for r, c in existing)
                grow_c = any(c >= cols - 1 for r, c in existing)
                new_rows = min(GRID_PROBE_CAP, rows + (6 if grow_r else 0))
                new_cols = min(GRID_PROBE_CAP, cols + (6 if grow_c else 0))
                if (new_rows, new_cols) == (rows, cols):
                    break
                pull([(r, c) for r in range(new_rows) for c in range(new_cols) if r >= rows or c >= cols])
                rows, cols = new_rows, new_cols
            if not existing:
                todo("tile level %r" % level, "grid of %dx%d" % (cols, rows), "no cell answered")
                continue
            bounds = bounds_of(existing)
            existing_cells.update(existing)
            print("      level %-6s %d/%d cells, bounds %s" % (level, len(existing), rows * cols, bounds))
            levels_downloaded.append({"name": level, "cells": len(existing), "bounds": bounds})
    else:
        levels_downloaded = [{"name": l, "cells": 0, "bounds": None} for l in disc.levels]

    sizes = {}
    if HAVE_PIL:
        for lv in levels_downloaded:
            folder = os.path.join(out, "tiles", lv["name"])
            files = sorted(os.listdir(folder)) if os.path.isdir(folder) else []
            if files:
                try:
                    sizes[lv["name"]] = Image.open(os.path.join(folder, files[0])).size[0]
                except Exception:
                    pass
    tile_size = sizes.get("large") or max(sizes.values(), default=512)
    print("      tile sizes: %s" % (sizes or "unknown"))

    if bounds is None:
        bounds = {"min_row": 0, "min_col": 0, "max_row": rows - 1, "max_col": cols - 1}

    print("[5/9] sprites")
    sprite_tpl = disc.sprite_template()
    sprites_index = {}
    if sprite_tpl and not args.no_sprites:
        missing = fetch_sprites(fetcher, out, sprite_tpl, collect_species_forms(data),
                                sprites_index)
        if missing:
            todo("sprites", sprite_tpl.raw, "%d species/forms unresolved" % len(missing))
    elif not sprite_tpl:
        todo("sprites", "JS bundles", "no sprite URL builder")

    print("[6/9] icons")
    icon_report = fetch_icons(fetcher, out, disc, data)
    print("      items via %s" % icon_report["itemRoute"])

    print("[7/9] names_fr.json")
    write_json(os.path.join(out, "names_fr.json"), build_names_fr(fetcher, data))

    write_text(os.path.join(out, "ATTRIBUTION.txt"),
               ATTRIBUTION.format(page_url=page_url, date=time.strftime("%Y-%m-%d"),
                                  project=PROJECT))

    print("[8/9] landmarks")
    landmarks, lm_problems = derive_landmarks(data, args.landmark)
    formula = check_formula(landmarks, existing_cells, tile_size)
    print("      %d landmarks, formula %s (fit %d/%d)"
          % (len(landmarks), formula["chosen"], formula["agreeing"], formula["total"]))

    versions = sorted({v for rows in data["areaEncounters"].values() for r in rows
                       for v in (r.get("versions") or [])} |
                      {v for rows in data["floorEncounters"].values() for r in rows
                       for v in (r.get("versions") or [])})
    kinds = sorted({o.get("kind") or o.get("type") for o in data["objects"].get("objects", [])
                    if o.get("kind") or o.get("type")})

    manifest = {
        "scope": scope,
        "sourceUrl": page_url,
        "buildDate": time.strftime("%Y-%m-%dT%H:%M:%SZ", time.gmtime()),
        "extractor": {"name": PROJECT, "version": "1.0"},
        "assets": {k: v for k, v in tables.items() if v},
        "grid": {"cols": cols, "rows": rows,
                 "tileSizes": {l: sizes.get(l, tile_size) for l in disc.levels},
                 "levels": levels_downloaded, "tileExtension": tile_ext,
                 "tileUrlBuilder": builder.raw, "gridSource": grid_source},
        "bounds": bounds,
        "coordinateFormula": formula["note"],
        "formulaCheck": formula,
        "landmarkCount": len(landmarks),
        "versions": versions,
        "layerKinds": kinds,
        "colours": disc.colours,
        "counts": {
            "areas": len(data["areas"]),
            "areaZones": sum(1 for z in data["areas"] if z.get("type") == "AREA"),
            "habitatPatches": sum(1 for z in data["areas"] if z.get("type") == "HABITAT"),
            "areaEncounterLocations": len(data["areaEncounters"]),
            "floorEncounterPatches": len(data["floorEncounters"]),
            "objects": len(data["objects"].get("objects", [])),
            "sprites": len(sprites_index),
            "tiles": sum(l["cells"] for l in levels_downloaded),
        },
        "interiors": interior_info,
        "objectSprites": sprite_info,
        "spriteTemplate": sprite_tpl.raw if sprite_tpl else None,
        "iconTemplates": [t.raw for t in disc.icon_templates][:20],
        "itemIconRoute": icon_report["itemRoute"],
        "attribution": ("pokemaps.net; imagery (c) Nintendo / Creatures Inc. / GAME FREAK; "
                        "non-commercial"),
        "todoCount": len(TODO),
    }
    write_json(os.path.join(out, "manifest.json"), manifest)

    print("[9/9] validation")
    report = validate(out, data, bounds, tile_size, landmarks, levels_downloaded,
                      lm_problems, formula)
    write_text(os.path.join(out, "validation_report.md"), report["md"])
    print(report["summary"])

    write_todo(out)
    fetcher.save_probes()
    print("\nWritten to: %s" % out)
    print("requests=%d cacheHits=%d newBytes=%.1f MB"
          % (fetcher.stats["requests"], fetcher.stats["hits"], fetcher.stats["bytes"] / 1e6))
    return 0


# --------------------------------------------------------------------------
# CLI / guided mode
# --------------------------------------------------------------------------

def app_dir():
    """Folder of the .exe when frozen, of the .py otherwise."""
    if getattr(sys, "frozen", False):
        return os.path.dirname(sys.executable)
    return os.path.dirname(os.path.abspath(__file__))


def build_parser():
    p = argparse.ArgumentParser(
        description="Extract a pokemaps.net map for offline use. "
                    "Start without arguments for the guided mode.")
    p.add_argument("url", nargs="?")
    p.add_argument("--out", default=os.path.join(app_dir(), "out"),
                   help="output root (default: out next to the program)")
    p.add_argument("--cache", default=os.path.join(app_dir(), ".cache"))
    p.add_argument("--levels", default="all", help="'all' or comma list")
    p.add_argument("--no-tiles", action="store_true")
    p.add_argument("--no-mirror", dest="mirror", action="store_false", help="do not copy the whole site")
    p.add_argument("--no-sprites", action="store_true")
    p.add_argument("--finish", action="store_true", help="one command: current site + French version + missing files + zips")
    p.add_argument("--resync", action="store_true", help="the site was rebuilt: take its current pages and scripts again, then repair and cut the zips")
    p.add_argument("--repair-only", action="store_true", help="ask again for the files the copy lacks, then cut the zips")
    p.add_argument("--pack-only", action="store_true", help="only cut out/_site into the small zips of out/_packs")
    p.add_argument("--refresh", action="store_true")
    p.add_argument("--workers", type=int, default=MAX_WORKERS)
    p.add_argument("--landmark", action="append", default=[], metavar="NAME=X,Y",
                   help="extra landmark in map units; derived ones are automatic")
    p.add_argument("--list", action="store_true", help="print the maps the site has")
    p.add_argument("--scope", default=None, help="map name as printed by --list (when the address is ambiguous)")
    p.add_argument("--tile-template", default=None,
                   help="exact tile URL with ${row}/${col}/${level}; skips discovery")
    return p


def ask_interactively(parser):
    print("=" * 62)
    print("  Pokemaps extractor - offline map mirror for RotomPhone")
    print("=" * 62)
    print("  Paste the address of a map page, for example:")
    print("    https://pokemaps.net/maps/sm/alola")
    print("  or the site address (https://pokemaps.net) to take EVERY map.")
    print()
    url = ""
    while not url:
        url = input("Paste the map URL: ").strip().strip('"').strip("'")
        if url and not re.match(r"^https?://", url, re.I):
            print("  That is not a web address - it must start with https://")
            url = ""
    out = os.path.join(app_dir(), "out")
    print()
    print("  Output folder: %s" % out)
    alt = input("  Press Enter to accept, or paste another folder: ").strip().strip('"')
    if alt:
        out = alt
    print()
    return parser.parse_args([url, "--out", out])


def fail(exc):
    print()
    print("!" * 62)
    if isinstance(exc, PermissionError):
        print(" NO WRITE PERMISSION")
        print(" The folder is read-only or protected by Windows.")
        print(" Move the .exe to Documents and run it again.")
    elif isinstance(exc, OSError) and getattr(exc, "errno", None) == 28:
        print(" NOT ENOUGH DISK SPACE")
        print(" Free a few hundred MB and run it again. Files already")
        print(" downloaded are kept, so you will not start over.")
    elif isinstance(exc, DiscoveryError) and (
            "network error" in str(exc) or "Max retries" in str(exc)
            or "Connection" in str(exc) or "timed out" in str(exc)):
        print(" NO INTERNET CONNECTION")
        print(" Open pokemaps.net in your browser to confirm you are online,")
        print(" then run again. Everything already downloaded is reused.")
    elif isinstance(exc, DiscoveryError):
        print(" THE WEBSITE HAS CHANGED")
        print(" Something the extractor needs is no longer where it was:")
        print("   %s" % exc)
        print(" Send that line to the developer - the tool needs an update.")
    else:
        print(" UNEXPECTED PROBLEM")
        print(" %s: %s" % (type(exc).__name__, exc))
        print(" Send this text to the developer if it happens again.")
    print("!" * 62)
    return 1


def main(argv=None):
    parser = build_parser()
    args = parser.parse_args(argv)

    guided = args.url is None and not args.list and not args.pack_only and not args.repair_only and not args.resync and not args.finish
    if guided:
        args = ask_interactively(parser)
        args.interactive = True
        print("Starting. Do not close this window.\n")

    rc = 0
    try:
        if args.finish:
            fetcher = Fetcher(args.cache, refresh=args.refresh, workers=args.workers)
            scopes = sorted(d for d in os.listdir(args.out) if os.path.isfile(os.path.join(args.out, d, "manifest.json")))
            finish_site(fetcher, args.out, scopes)
        elif args.resync:
            fetcher = Fetcher(args.cache, refresh=args.refresh, workers=args.workers)
            scopes = sorted(d for d in os.listdir(args.out) if os.path.isfile(os.path.join(args.out, d, "manifest.json")))
            resync_site(fetcher, args.out, scopes)
        elif args.repair_only:
            fetcher = Fetcher(args.cache, refresh=args.refresh, workers=args.workers)
            global MIRROR_DIR
            MIRROR_DIR = os.path.join(args.out, "_site")
            scopes = sorted(d for d in os.listdir(args.out) if os.path.isfile(os.path.join(args.out, d, "manifest.json")))
            repair_site(fetcher, args.out, scopes)
            pack_site(args.out, scopes)
        elif args.pack_only:
            pack_site(args.out)
        elif args.list:
            list_maps(Fetcher(args.cache, refresh=args.refresh, workers=args.workers))
        elif is_root(args.url):
            rc = extract_all(args)
        else:
            rc = extract(args)
    except KeyboardInterrupt:
        print("\nStopped. Run again to continue where it left off.")
        rc = 130
    except Exception as exc:
        rc = fail(exc)

    if guided or getattr(sys, "frozen", False):
        print()
        input("Done, press Enter")
    return rc


if __name__ == "__main__":
    sys.exit(main())