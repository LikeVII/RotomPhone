#!/usr/bin/env python3
"""Builds the Pokéwalker pictures of every species the game's own tables lack (generation 5 to 9) and of the alternate forms
(regional and others; no Mega, Primal, Gigantamax, Totem or event forms), from PokeAPI/sprites and the PokeAPI csv tables.

Sources: other/showdown/<id>.gif (animated; other/home/<id>.png when the newest ones have none), versions/generation-vii/icons/<id>.png (menu icons, up to Ultra Sun/Moon).
Size rule, measured on the game's own 493 pictures: a Pokémon is drawn at about 0.75 of its animated sprite, never bigger than 0.8,
and a big one fills the 64x48 screen (up to 12% more, the screen cuts the rest), bottom-centred.
Output (one slot per line of walker_extra.txt, "species form"):
  walker_extra_small.bin  n x 384  = 2 frames of 32x24 (icon: whole picture kept, 1px margin, bobs by 1px up)
  walker_extra_large.bin  n x 1536 = 2 frames of 64x48 (walking animation)
Hand-made pixel art (extract_pixel_sheet.py output, map.json) is used first when a (species, form) has one; PokeAPI sprites fill the gaps.
Usage: build_walker_extra.py <sprites>/sprites/pokemon <pokeapi>/data/v2/csv/pokemon.csv <out_dir> [<pixel_dir>]"""
import csv, os, sys
import numpy as np
from PIL import Image, ImageSequence

# PokeAPI identifier -> form number in the games (PKHeX). Forms not listed here are not drawn.
ALOLA = "rattata raticate raichu sandshrew sandslash vulpix ninetales diglett dugtrio persian geodude graveler golem grimer muk exeggutor marowak".split()
HISUI = "growlithe arcanine voltorb electrode typhlosion qwilfish sneasel samurott lilligant zorua zoroark braviary sliggoo goodra avalugg decidueye".split()
GALAR1 = "ponyta rapidash slowpoke farfetchd weezing mr-mime articuno zapdos moltres slowking corsola zigzagoon linoone darumaka yamask stunfisk".split()
FORMS = {"slowbro-galar": 2, "meowth-alola": 1, "meowth-galar": 2, "darmanitan-galar-standard": 2, "darmanitan-galar-zen": 3,
    "basculin-white-striped": 2, "dialga-origin": 1, "palkia-origin": 1, "enamorus-therian": 1,
    "tauros-paldea-combat-breed": 1, "tauros-paldea-blaze-breed": 2, "tauros-paldea-aqua-breed": 3, "wooper-paldea": 1,
    "deoxys-attack": 1, "deoxys-defense": 2, "deoxys-speed": 3, "wormadam-sandy": 1, "wormadam-trash": 2, "shaymin-sky": 1,
    "giratina-origin": 1, "rotom-heat": 1, "rotom-wash": 2, "rotom-frost": 3, "rotom-fan": 4, "rotom-mow": 5,
    "castform-sunny": 1, "castform-rainy": 2, "castform-snowy": 3, "basculin-blue-striped": 1, "darmanitan-zen": 1,
    "meloetta-pirouette": 1, "tornadus-therian": 1, "thundurus-therian": 1, "landorus-therian": 1, "kyurem-black": 1, "kyurem-white": 2,
    "keldeo-resolute": 1, "aegislash-blade": 1, "pumpkaboo-small": 1, "pumpkaboo-large": 2, "pumpkaboo-super": 3,
    "gourgeist-small": 1, "gourgeist-large": 2, "gourgeist-super": 3, "floette-eternal": 5, "hoopa-unbound": 1,
    "oricorio-pom-pom": 1, "oricorio-pau": 2, "oricorio-sensu": 3, "lycanroc-midnight": 1, "lycanroc-dusk": 2, "wishiwashi-school": 1,
    "mimikyu-busted": 1, "necrozma-dusk": 1, "necrozma-dawn": 2, "magearna-original": 1, "rockruff-own-tempo": 1,
    "cramorant-gulping": 1, "cramorant-gorging": 2, "toxtricity-low-key": 1, "eiscue-noice": 1, "morpeko-hangry": 1,
    "zacian-crowned": 1, "zamazenta-crowned": 1, "urshifu-rapid-strike": 1, "zarude-dada": 1, "calyrex-ice": 1, "calyrex-shadow": 2,
    "dudunsparce-three-segment": 1, "palafin-hero": 1, "maushold-family-of-three": 1, "tatsugiri-droopy": 1, "tatsugiri-stretchy": 2,
    "squawkabilly-blue-plumage": 1, "squawkabilly-yellow-plumage": 2, "squawkabilly-white-plumage": 3, "gimmighoul-roaming": 1,
    "ursaluna-bloodmoon": 1, "ogerpon-wellspring-mask": 1, "ogerpon-hearthflame-mask": 2, "ogerpon-cornerstone-mask": 3,
    "terapagos-terastal": 1, "terapagos-stellar": 2}
for n in ALOLA: FORMS.setdefault(f"{n}-alola", 1)
for n in HISUI: FORMS.setdefault(f"{n}-hisui", 1)
for n in GALAR1: FORMS.setdefault(f"{n}-galar", 1)

def frames_of(path):
    gif = Image.open(path)
    return [np.array(f.convert("RGBA")) for f in ImageSequence.Iterator(gif)]

def bbox(a):
    ys, xs = np.where(a[..., 3] >= 128)
    return (xs.min(), ys.min(), xs.max() + 1, ys.max() + 1) if len(xs) else None

def values(img):
    """RGBA PIL image -> 2D array of 0..3; transparent = 0, outline of the shape = 3.
    The inside is shaded by rank, like the game's pictures (about 45% white, 25% light, 25% dark, a little black),
    so a dark Pokémon keeps a readable inside instead of turning into a black patch."""
    a = np.array(img)
    solid = a[..., 3] >= 128
    pad = np.pad(solid, 1)
    edge = solid & ~(pad[:-2, 1:-1] & pad[2:, 1:-1] & pad[1:-1, :-2] & pad[1:-1, 2:])
    inside = solid & ~edge
    lum = 0.299 * a[..., 0] + 0.587 * a[..., 1] + 0.114 * a[..., 2]
    out = np.zeros(solid.shape, dtype=np.uint8)
    if inside.any():
        t1, t2, t3 = np.quantile(lum[inside], [0.06, 0.30, 0.55])
        shade = np.where(lum <= t1, 3, np.where(lum <= t2, 2, np.where(lum <= t3, 1, 0)))
        out[inside] = shade[inside]
    out[edge] = 3
    return out

def pack(v):
    h, w = v.shape
    out = bytearray()
    for page in range(h // 8):
        for x in range(w):
            hi = lo = 0
            for bit in range(8):
                p = int(v[page * 8 + bit, x])
                hi |= (p >> 1) << bit
                lo |= (p & 1) << bit
            out += bytes((hi, lo))
    return bytes(out)

def place(frame, box, k, w, h, dy=0):
    """Crops, scales by k (box filter down, nearest up), centres it on a w x h sheet. Bottom-aligned, but a picture taller than the
    sheet keeps its top (the head and chest, as in the game's own pictures of big Pokémon) and loses its lower part."""
    im = Image.fromarray(frame).crop(box)
    return compose(im, k, w, h, dy)

def compose(im, k, w, h, dy=0):
    nw, nh = max(1, round(im.width * k)), max(1, round(im.height * k))
    im = im.resize((nw, nh), Image.NEAREST if k >= 1 else Image.BOX)
    sheet = Image.new("RGBA", (w, h), (0, 0, 0, 0))
    sheet.paste(im, ((w - nw) // 2, (0 if nh > h else h - nh) + dy))
    return sheet

def large_and_icon(base, icon_path, pid):
    gif = os.path.join(base, "other/showdown", f"{pid}.gif")
    frames = frames_of(gif) if os.path.exists(gif) else [np.array(Image.open(os.path.join(base, "other/home", f"{pid}.png")).convert("RGBA"))]
    first = frames[0]
    second = max(frames[1:], key=lambda f: int(np.abs(f.astype(int) - first.astype(int)).sum())) if len(frames) > 1 else None
    boxes = [b for b in (bbox(first), bbox(second) if second is not None else None) if b]
    box = (min(b[0] for b in boxes), min(b[1] for b in boxes), max(b[2] for b in boxes), max(b[3] for b in boxes))
    bw, bh = box[2] - box[0], box[3] - box[1]
    k = min(0.8, 64 / bw)   # small ones keep their size; a big one gets the width of the screen and loses its lower part
    f1 = place(first, box, k, 64, 48)
    f2 = place(second, box, k, 64, 48) if second is not None else place(first, box, k, 64, 48, dy=-1)
    large = pack(values(f1)) + pack(values(f2))
    if os.path.exists(icon_path):
        ic = Image.open(icon_path).convert("RGBA")
        pose = ic.resize((30, 22), Image.BOX)           # the whole 40x30 picture at 0.75: its own margins stay
    else:
        pose = place(first, box, min(28 / bw, 20 / bh), 30, 22)   # drawn from the big picture, never touching the edge
    a = Image.new("RGBA", (32, 24), (0, 0, 0, 0)); a.paste(pose, (1, 1))
    b = Image.new("RGBA", (32, 24), (0, 0, 0, 0)); b.paste(pose, (1, 0))
    small = pack(values(a)) + pack(values(b))
    return small, large

PIXEL = {}   # "species:form" -> RGBA image of the hand-made pixel art
RATIO = 1.0  # pixel-art picture size / PokeAPI animated sprite size

def crop_solid(img):
    box = img.getchannel("A").point(lambda a: 255 if a >= 128 else 0).getbbox()
    return img.crop(box)

def solid_ratio(img):
    a = np.array(img)[..., 3] >= 128
    ys, xs = np.where(a)
    return a.sum() / ((xs.max() - xs.min() + 1) * (ys.max() - ys.min() + 1)) if len(xs) else 0

def from_pixel(img):
    """Walker pictures from one still pixel-art picture: the big one (second frame breathes) and the icon."""
    img = crop_solid(img)
    bw, bh = img.width / RATIO, img.height / RATIO
    k = min(0.8, 64 / bw) / RATIO
    f1 = compose(img, k, 64, 48)
    squashed = img.resize((img.width, max(1, round(img.height * 0.94))), Image.NEAREST)
    f2 = compose(squashed, k, 64, 48)
    large = pack(values(f1)) + pack(values(f2))
    ik = min(30 / img.width, 22 / img.height)
    pose = compose(img, ik, 30, 22)
    a = Image.new("RGBA", (32, 24), (0, 0, 0, 0)); a.paste(pose, (1, 1))
    b = Image.new("RGBA", (32, 24), (0, 0, 0, 0)); b.paste(pose, (1, 0))
    return pack(values(a)) + pack(values(b)), large

def main():
    global RATIO
    base, table, out = sys.argv[1:4]
    rows = list(csv.DictReader(open(table)))
    if len(sys.argv) > 4:
        import json
        pix = sys.argv[4]
        for key, file in json.load(open(os.path.join(pix, "map.json"))).items():
            PIXEL[key] = Image.open(os.path.join(pix, file)).convert("RGBA")
        # the pixel art is smaller than the animated sprites: measure by how much on the generation 5 Pokémon that have both
        ratios = []
        for sp in range(494, 650):
            gif = os.path.join(base, "other/showdown", f"{sp}.gif")
            if f"{sp}:0" in PIXEL and os.path.exists(gif):
                g = bbox(frames_of(gif)[0])
                if g: ratios.append(crop_solid(PIXEL[f"{sp}:0"]).width / (g[2] - g[0]))
        RATIO = float(np.median(ratios)) if ratios else 1.0
        print("pixel art / animated sprite size:", round(RATIO, 3), "from", len(ratios), "Pokémon")
    wanted = []
    for r in rows:
        i, ident, sp = int(r["id"]), r["identifier"], int(r["species_id"])
        if sp > 1025: continue
        if i == sp and sp > 493: wanted.append((i, sp, 0))
        elif i > 10000 and ident in FORMS: wanted.append((i, sp, FORMS[ident]))
    small, large, lines = bytearray(), bytearray(), []
    used = 0
    for pid, sp, form in wanted:
        if f"{sp}:{form}" in PIXEL and solid_ratio(PIXEL[f"{sp}:{form}"]) < 0.24:
            print("pixel art looks hollow (white body lost to the background), using the animated sprite:", sp, form)
        elif f"{sp}:{form}" in PIXEL:
            s, l = from_pixel(PIXEL[f"{sp}:{form}"])
            small += s; large += l; lines.append(f"{sp} {form}")
            used += 1
            continue
        try:
            s, l = large_and_icon(base, os.path.join(base, "versions/generation-vii/icons", f"{pid}.png"), pid)
        except (FileNotFoundError, ValueError) as e:
            print("skipped", pid, sp, form, e)
            continue
        small += s; large += l; lines.append(f"{sp} {form}")
    open(os.path.join(out, "walker_extra_small.bin"), "wb").write(small)
    open(os.path.join(out, "walker_extra_large.bin"), "wb").write(large)
    open(os.path.join(out, "walker_extra.txt"), "w").write("\n".join(lines) + "\n")
    print(len(lines), "pictures,", used, "from pixel art")

main()
