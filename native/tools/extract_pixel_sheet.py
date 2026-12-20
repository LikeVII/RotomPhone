#!/usr/bin/env python3
"""Cuts the fan-made pixel sprite sheet (all_pokemon_sprites_by_me_1308...png, 130x145 cards, 50 per row, "#0001" in each header)
into one transparent PNG per card and writes index.json: [{file, number, section}].
Card numbers are read from the header by matching the digit pictures of cards #0001-#0010.
Usage: extract_pixel_sheet.py <sheet.png> <out_dir>"""
import json, os, sys
import numpy as np
from PIL import Image

PITCH_X, PITCH_Y, X0 = 130, 145, 1
# row starts found from the sheet (a row is 144 px high); sections: first the dex, then the form sections
SECTIONS = ["dex", "regional", "mega", "gmax", "alternate", "gender"]

def row_runs(nb):
    rows = nb.any(axis=1)
    out, s = [], None
    for i, x in enumerate(rows):
        if x and s is None: s = i
        if not x and s is not None: out.append((s, i)); s = None
    if s is not None: out.append((s, len(rows)))
    return out

def main():
    sheet, out = sys.argv[1:3]
    os.makedirs(out, exist_ok=True)
    im = Image.open(sheet).convert("RGB")
    a = np.array(im).astype(int)
    nb = a.sum(axis=2) > 30
    runs = row_runs(nb)
    # card rows: 144 px (a 289 px run is two rows); the 15-21 px runs are section titles
    rows, titles = [], []
    for s, e in runs:
        h = e - s
        if h >= 140:
            for k in range(round((h + 1) / PITCH_Y)): rows.append(s + k * PITCH_Y)
        else: titles.append(s)
    section_of = {}
    cur = 0
    cards = []   # (x, y, section)
    for y in rows:
        while cur < len(titles) and titles[cur] < y: cur += 1
        sec = SECTIONS[min(cur, len(SECTIONS) - 1)]
        cols = np.where(nb[y:y + 144].any(axis=0))[0]
        n = round((cols.max() - cols.min() + 1) / PITCH_X)
        cnt = 0
        for c in range(50):
            x = X0 + c * PITCH_X
            if nb[y + 60:y + 80, x:x + 100].any(): cards.append((x, y, sec))
    # digit templates from the header of the first ten cards
    def header(x, y):
        h = a[y + 5:y + 19, x + 12:x + 56].sum(axis=2) < 270   # dark pixels of "#0001"
        return h
    def body(x, y):
        """The outline of the header text, rows 3-8 of the band, columns counted from x+12."""
        return a[y + 5:y + 16, x + 12:x + 56].sum(axis=2) < 60
    # digit pictures: the fourth digit of cards #0001..#0009 starts at column 34; the one of #0010 (a '0') starts at 31
    templ = {}
    for n in range(9):
        templ[str(n + 1)] = body(*cards[n][:2])[:, 34:42]
    templ["0"] = body(*cards[9][:2])[:, 31:39]
    ADVANCE = {d: 8 for d in templ}
    ADVANCE["1"] = 5
    def cost_of(m, number, pens=None):
        """How badly the header picture m differs from the picture of "#" + number drawn with the learnt digits.
        Each digit may sit one column off its nominal place (the font is proportional); the best fit is kept."""
        pen, total = 10, 0.0
        for ch in f"{number:04d}":
            w = ADVANCE[ch] - 1
            best, bs = 1e9, 0
            for sh in (-1, 0, 1):
                p0 = pen + sh
                if p0 < 0: continue
                win = m[:, p0:p0 + w]
                c = int((win ^ templ[ch][:, :win.shape[1]]).sum()) / w
                if c < best: best, bs = c, sh
            total += best
            if pens is not None: pens.append(pen + bs)
            pen += bs + ADVANCE[ch]
        return total
    def read(x, y):
        m = body(x, y)
        return min(range(1, 1300), key=lambda n: cost_of(m, n))
    # The dex block: cards run in dex order, a few forms sit inline (same number again), so (card - number) only grows.
    # The digit pictures are first learnt from #0001-#0010 only; after each pass they are re-learnt from every card whose number
    # was found, which makes the next pass more exact.
    dex_cards = [c for c in cards if c[2] == "dex"]
    best_for, occ_of = {}, {}
    if dex_cards:
        K = len(dex_cards)
        OFF = 120
        INF = 1e18
        bodies = [body(x, y) for x, y, _ in dex_cards]
        for rounds in range(4):
            costs = np.full((K, OFF), INF)
            for k in range(K):
                for o in range(OFF):
                    n = k + 1 - o
                    if n >= 1: costs[k, o] = cost_of(bodies[k], n)
            dp = np.full((K, OFF), INF); back = np.zeros((K, OFF), int)
            dp[0] = costs[0]
            for k in range(1, K):
                run, arg = INF, 0
                for o in range(OFF):
                    if dp[k - 1, o] < run: run, arg = dp[k - 1, o], o
                    dp[k, o] = run + costs[k, o]; back[k, o] = arg
            o = int(np.argmin(dp[-1])); offs = [0] * K
            for k in range(K - 1, -1, -1):
                offs[k] = o; o = back[k, o]
            # re-learn the digits from the cards just numbered
            acc = {d: [] for d in templ}
            for k in range(K):
                pens = []
                cost_of(bodies[k], k + 1 - offs[k], pens)
                for ch, pen in zip(f"{k + 1 - offs[k]:04d}", pens):
                    acc[ch].append(bodies[k][:, pen:pen + 8].astype(float))
            for d, items in acc.items():
                if len(items) >= 3:
                    m = np.mean(items, axis=0)
                    templ[d] = m > 0.5
        seen_numbers = {}
        for k, (x, y, _) in enumerate(dex_cards):
            n = k + 1 - offs[k]
            best_for[(x, y)] = n
            occ_of[(x, y)] = seen_numbers.get(n, 0)
            seen_numbers[n] = occ_of[(x, y)] + 1
    # The 59 regional cards are in dex order; (species, game form number) of each, checked against the pictures.
    REGIONAL = [(19, 1), (20, 1), (26, 1), (27, 1), (28, 1), (37, 1), (38, 1), (50, 1), (51, 1), (52, 1), (52, 2), (53, 1), (58, 1), (59, 1),
                (74, 1), (75, 1), (76, 1), (77, 1), (78, 1), (79, 1), (80, 2), (83, 1), (88, 1), (89, 1), (100, 1), (101, 1), (103, 1), (105, 1),
                (110, 1), (122, 1), (128, 1), (128, 2), (128, 3), (144, 1), (145, 1), (146, 1), (157, 1), (194, 1), (199, 1), (211, 1), (215, 1),
                (222, 1), (263, 1), (264, 1), (503, 1), (549, 1), (550, 2), (554, 1), (555, 2), (555, 3), (562, 1), (570, 1), (571, 1), (618, 1),
                (628, 1), (705, 1), (706, 1), (713, 1), (724, 1)]
    reg_info = {}
    for k, (x, y, sec) in enumerate(c for c in cards if c[2] == "regional"):
        if k < len(REGIONAL): reg_info[(x, y)] = (REGIONAL[k][0], REGIONAL[k][1], k)
    # background colours of the card: taken from the empty interior of card #? (the colours found along the inner border)
    index = []
    for n, (x, y, sec) in enumerate(cards):
        inner = im.crop((x + 16, y + 21, x + 114, y + 127)).convert("RGBA")
        arr = np.array(inner)
        h, w = arr.shape[:2]
        # flood fill from the border over the background colours (white and the lavender ground)
        rgb = arr[..., :3].astype(int)
        def is_bg(p):
            r, g, b = p
            return min(r, g, b) >= 170 and (max(r, g, b) - min(r, g, b)) <= 45
        bgm = np.array([[is_bg(rgb[j, i]) for i in range(w)] for j in range(h)])
        seen = np.zeros((h, w), bool)
        stack = [(j, i) for j in range(h) for i in (0, w - 1)] + [(j, i) for i in range(w) for j in (0, h - 1)]
        while stack:
            j, i = stack.pop()
            if j < 0 or i < 0 or j >= h or i >= w or seen[j, i] or not bgm[j, i]: continue
            seen[j, i] = True
            stack += [(j + 1, i), (j - 1, i), (j, i + 1), (j, i - 1)]
        arr[seen, 3] = 0
        # keep the Pokémon only: drop thin lines and specks that are far from the main body (left over from the card's ground)
        solid = arr[..., 3] > 0
        lab = np.zeros((h, w), int); comps = []
        for j in range(h):
            for i in range(w):
                if solid[j, i] and not lab[j, i]:
                    cid = len(comps) + 1; stack = [(j, i)]; cells = []
                    while stack:
                        cj, ci = stack.pop()
                        if cj < 0 or ci < 0 or cj >= h or ci >= w or lab[cj, ci] or not solid[cj, ci]: continue
                        lab[cj, ci] = cid; cells.append((cj, ci))
                        stack += [(cj + dj, ci + di) for dj in (-1, 0, 1) for di in (-1, 0, 1) if dj or di]
                    comps.append(cells)
        if comps:
            biggest = max(len(c) for c in comps)
            for cid, cells in enumerate(comps, 1):
                js = [c[0] for c in cells]; is_ = [c[1] for c in cells]
                thin = (max(js) - min(js) + 1) <= 2 and (max(is_) - min(is_) + 1) >= 20
                if len(cells) < max(6, biggest * 0.04) or thin:
                    for cj, ci in cells: arr[cj, ci, 3] = 0
        if (arr[..., 3] > 0).sum() < 40: continue            # an empty card: no picture yet
        num = best_for.get((x, y)) or (reg_info[(x, y)][0] if (x, y) in reg_info else 0)
        name = f"{n:04d}.png"
        Image.fromarray(arr).save(os.path.join(out, name))
        index.append({"file": name, "number": int(num), "section": sec, "card": n, "occ": occ_of.get((x, y), 0), "series": reg_info.get((x, y), (0, -1, 0))[1], "k": reg_info.get((x, y), (0, -1, 0))[2]})
    json.dump(index, open(os.path.join(out, "index.json"), "w"))
    # (species, form) -> picture. Inline cards of the dex block: the n-th card of a number is form n. Regional cards come in series
    # (Alola, Galar, Hisui, Paldea), each in dex order: a new series starts when the number goes down.
    mapping = {}
    for item in index:
        if item["section"] == "dex": mapping[f"{item['number']}:{item['occ']}"] = item["file"]
    for item in (i for i in index if i["section"] == "regional"):
        info = reg_info.get(tuple(next((c[:2] for c in cards if c[2] == "regional" and False), (0, 0))))
    for (x, y), (n, form, _) in reg_info.items():
        card = next((i for i in index if i["card"] == cards.index((x, y, "regional"))), None)
        if card: mapping[f"{n}:{form}"] = card["file"]
    json.dump(mapping, open(os.path.join(out, "map.json"), "w"))
    json.dump(index, open(os.path.join(out, "index.json"), "w"))
    print(len(cards), "cards,", len(index), "with a picture")

main()
