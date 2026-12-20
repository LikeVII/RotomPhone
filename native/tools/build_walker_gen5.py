#!/usr/bin/env python3
"""Builds the Pokéwalker pictures of generation 5 species from PokeAPI/sprites (Black/White animated sprites and menu icons).
Output (species 494..649, one slot each, blank slots are all zero):
  walker_gen5_small.bin  156 x 384   = 2 frames of 32x24 (the icon)
  walker_gen5_large.bin  156 x 1536  = 2 frames of 64x48 (the walking animation)
Same layout as the generation 4 files: pages of eight rows, per column a high-bit byte then a low-bit byte.
Usage: build_walker_gen5.py <PokeAPI-sprites>/sprites/pokemon/versions <out_dir> <species> [<species> ...]"""
import sys, os
from PIL import Image, ImageSequence

FIRST, COUNT = 494, 156

def shade(r, g, b):
    lum = 0.299 * r + 0.587 * g + 0.114 * b
    return 0 if lum > 205 else 1 if lum > 145 else 2 if lum > 85 else 3

def to_values(img, w, h):
    """RGBA image of exactly w x h -> list of values 0..3; the outline of the shape is always the darkest."""
    px = img.load()
    out = [[0] * w for _ in range(h)]
    for y in range(h):
        for x in range(w):
            r, g, b, a = px[x, y]
            if a < 128: continue
            edge = any(not (0 <= x + dx < w and 0 <= y + dy < h) or px[x + dx, y + dy][3] < 128
                       for dx, dy in ((1, 0), (-1, 0), (0, 1), (0, -1)))
            out[y][x] = 3 if edge else shade(r, g, b)
    return out

def fit(frame, w, h, bbox):
    """Crops to the shared box, scales to fit w x h (nearest), bottom-centres it on a transparent w x h sheet."""
    frame = frame.crop(bbox)
    k = min(w / frame.width, h / frame.height)
    nw, nh = max(1, round(frame.width * k)), max(1, round(frame.height * k))
    frame = frame.resize((nw, nh), Image.NEAREST if k >= 1 else Image.BOX)
    sheet = Image.new("RGBA", (w, h), (0, 0, 0, 0))
    sheet.paste(frame, ((w - nw) // 2, h - nh))
    return sheet

def pack(values, w, h):
    out = bytearray()
    for page in range(h // 8):
        for x in range(w):
            hi = lo = 0
            for bit in range(8):
                v = values[page * 8 + bit][x]
                hi |= (v >> 1) << bit
                lo |= (v & 1) << bit
            out += bytes((hi, lo))
    return bytes(out)

def union_box(frames):
    boxes = [f.getchannel("A").point(lambda a: 255 if a >= 128 else 0).getbbox() for f in frames]
    boxes = [b for b in boxes if b]
    return (min(b[0] for b in boxes), min(b[1] for b in boxes), max(b[2] for b in boxes), max(b[3] for b in boxes))

def build(root, species):
    gif = Image.open(os.path.join(root, f"generation-v/black-white/animated/{species}.gif"))
    frames = [f.convert("RGBA") for f in ImageSequence.Iterator(gif)]
    # two poses: the first frame and the frame farthest from it
    first = frames[0]
    def diff(f):
        return sum(abs(a - b) for pa, pb in zip(first.getdata(), f.getdata()) for a, b in zip(pa, pb))
    second = max(frames[1:], key=diff) if len(frames) > 1 else first
    box = union_box([first, second])
    large = b"".join(pack(to_values(fit(f, 64, 48, box), 64, 48), 64, 48) for f in (first, second))
    icon = Image.open(os.path.join(root, f"generation-vii/icons/{species}.png")).convert("RGBA")
    ibox = union_box([icon])
    pose = fit(icon, 32, 24, ibox)
    bob = Image.new("RGBA", (32, 24), (0, 0, 0, 0))
    bob.paste(pose, (0, -1))
    small = pack(to_values(pose, 32, 24), 32, 24) + pack(to_values(bob, 32, 24), 32, 24)
    return small, large

def main():
    root, out = sys.argv[1], sys.argv[2]
    small = bytearray(COUNT * 384)
    large = bytearray(COUNT * 1536)
    for s in map(int, sys.argv[3:]):
        sm, lg = build(root, s)
        small[(s - FIRST) * 384:(s - FIRST + 1) * 384] = sm
        large[(s - FIRST) * 1536:(s - FIRST + 1) * 1536] = lg
    open(os.path.join(out, "walker_gen5_small.bin"), "wb").write(small)
    open(os.path.join(out, "walker_gen5_large.bin"), "wb").write(large)
    print("species ready:", ", ".join(sys.argv[3:]))

main()
