#!/usr/bin/env python3
"""Reads the game's French walker pictures out of overlay 112 of the user's own French HGSS ROM (dumped by extract_walker_fr.html).
The overlay carries every language; the OpenWalker-Extractor only knows the US one, so this reuses its picture table (UI_MAP) with the
offsets of this overlay: pointers are 0xC higher and the real load address is 0x021E5920.
Usage: extract_fr_ui.py <extractor_source_dir> <overlay_112.bin> <extractor_output_dir_to_complete>
(blz.py decompresses the overlay: the dump holds it compressed.)"""
import struct, sys, os
sys.path.insert(0, sys.argv[1])
from openwalker_extractor import ui_theme as u

def blz(data):
    data = bytearray(data); inc = struct.unpack_from('<I', data, len(data) - 4)[0]; w = struct.unpack_from('<I', data, len(data) - 8)[0]
    hdr = w >> 24; enc = w & 0xffffff; n = len(data) + inc; out = bytearray(data) + bytearray(inc); src = len(data) - hdr; dst = n; end = len(data) - enc
    while src > end:
        src -= 1; fl = out[src]
        for _ in range(8):
            if src <= end: break
            if fl & 0x80:
                src -= 2; a = out[src + 1]; b = out[src]; ln = (a >> 4) + 3; disp = (((a & 15) << 8) | b) + 3
                for _ in range(ln): dst -= 1; out[dst] = out[dst + disp]
            else: src -= 1; dst -= 1; out[dst] = out[src]
            fl = (fl << 1) & 0xff
    return bytes(out)

d = blz(open(sys.argv[2], 'rb').read()); base, real = 0x021E5900, 0x021E5920
os.makedirs(os.path.join(sys.argv[3], 'ui'), exist_ok=True)
def save(name, px, w, h): open(os.path.join(sys.argv[3], 'ui', name + '.txt'), 'w').write('\n'.join(px[y * w:(y + 1) * w] for y in range(h)) + '\n')
for name, lit, src, w, h, tw, th, tr in u.UI_MAP:
    ptr = struct.unpack_from('<I', d, lit - base)[0]
    save(name, u.fit(u.decode_raster(d[ptr - real:ptr - real + w * h // 4], w, h), w, h, tw, th, tr), w, h)
for r in range(47):  # message directory: one 96x16 picture per row, pointer at 0x021E8764 + 8 * row
    ptr = struct.unpack_from('<I', d, 0x021E8764 + 8 * r - base)[0]
    save(f'msg-{r}', u.decode_raster(d[ptr - real:ptr - real + 384], 96, 16), 96, 16)
print('done')
