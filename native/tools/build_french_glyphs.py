"""Builds the accented French letters of the box-name alphabet (glyph_*.png in
Resources/RotomPhone/pokemon) by copying the accents of the letters that already exist
(é, É, i) onto the plain English letters. Usage: build_french_glyphs.py <pokemon_dir>"""
import sys
import numpy as np
from PIL import Image

D = sys.argv[1].rstrip('/') + '/'
LOW_ACC, UP_ACC, DESC = 10, 7, 10


def load(n):
    return Image.open(f'{D}glyph_{n}.png').convert('RGBA')


def bottom_paste(canvas, img, dx=0, dy=0):
    canvas.alpha_composite(img, (dx, canvas.height - img.height - dy))


def accent_from(accented, plain):
    """The pixels the accented letter has and the plain letter hasn't: (layer, centre offset)."""
    a, p = np.array(accented), np.array(plain)
    best = None
    for ox in range(0, accented.width - plain.width + 1):
        pad = np.zeros_like(a)
        pad[accented.height - plain.height:, ox:ox + plain.width] = p
        score = np.abs(a[..., 3].astype(int) - pad[..., 3].astype(int)).sum()
        if best is None or score < best[0]:
            best = (score, ox, pad)
    _, ox, pad = best
    mask = (a[..., 3].astype(int) - pad[..., 3].astype(int)) > 30
    mask[accented.height - plain.height + 2:] = False  # only above the letter
    layer = np.zeros_like(a)
    layer[mask] = a[mask]
    rows = np.where(mask.any(1))[0]
    cols = np.where(mask.any(0))[0]
    layer = layer[rows.min():rows.max() + 1, cols.min():cols.max() + 1]
    cx = (cols.min() + cols.max() + 1) / 2 - (ox + plain.width / 2)
    return Image.fromarray(layer), cx


def crop(img):
    return img.crop(img.getbbox())


acute_l, acute_l_dx = accent_from(load('lower_eacute'), load('lower_e'))
acute_u, acute_u_dx = accent_from(load('upper_Eacute'), load('upper_E'))
print('acute', acute_l.size, acute_l_dx, acute_u.size, acute_u_dx)


def scaled(img, w=None, h=None):
    return img.resize((w or img.width, h or img.height), Image.LANCZOS)


def grave(a):
    return a.transpose(Image.FLIP_LEFT_RIGHT)


def circumflex(height):
    """The roof of the existing î, without its stem."""
    i = load('lower_icirc')
    roof = crop(i.crop((0, 0, i.width, 16)))
    return scaled(roof, int(round(roof.width * height / roof.height * 0.9)), height)


def dots(height):
    i = load('lower_i')
    ring = crop(i.crop((0, 0, i.width, 10)))
    d = scaled(ring, int(round(height * ring.width / ring.height * 0.8)), height)
    out = Image.new('RGBA', (d.width * 2 - 2, height))
    out.alpha_composite(d, (0, 0))
    out.alpha_composite(d, (d.width - 2, 0))
    return out


def centred_accent(acc, shift=0):
    return acc, shift


def with_accent(base_name, acc, extra, shift=0, rise=0):
    base = load(base_name)
    out = Image.new('RGBA', (max(base.width, acc.width + 2), base.height + extra))
    bx = (out.width - base.width) // 2
    bottom_paste(out, base, bx)
    ax = int(round(bx + base.width / 2 + shift - acc.width / 2))
    out.alpha_composite(acc, (max(0, ax), max(0, 0 + (extra - acc.height) + rise)))
    return out


def save(img, n):
    img.save(f'{D}glyph_{n}.png')


lg = grave(acute_l)
ug = grave(acute_u)
lc = circumflex(11)
uc = circumflex(9)
ld = dots(9)
ud = dots(7)

# The real è, to see how well the mirrored acute matches.
for base, lows in {'a': 'agrave acirc auml', 'e': 'egrave ecirc euml', 'u': 'ugrave ucirc uuml', 'o': 'ocirc ouml',
                   'i': 'iuml', 'y': 'yuml'}.items():
    pass

jobs = []
for ch, name in [('a', 'agrave'), ('u', 'ugrave')]:  # è already exists
    jobs.append((f'lower_{name}', f'lower_{ch}', lg, 0 - acute_l_dx))
for ch, name in [('a', 'acirc'), ('e', 'ecirc'), ('o', 'ocirc'), ('u', 'ucirc')]:
    jobs.append((f'lower_{name}', f'lower_{ch}', lc, 0))
for ch, name in [('a', 'auml'), ('e', 'euml'), ('o', 'ouml'), ('u', 'uuml')]:
    jobs.append((f'lower_{name}', f'lower_{ch}', ld, 0))
for ch, name in [('A', 'Agrave'), ('E', 'Egrave'), ('U', 'Ugrave')]:
    jobs.append((f'upper_{name}', f'upper_{ch}', ug, 0 - acute_u_dx))
for ch, name in [('A', 'Acirc'), ('E', 'Ecirc'), ('O', 'Ocirc'), ('U', 'Ucirc'), ('I', 'Icirc')]:
    jobs.append((f'upper_{name}', f'upper_{ch}', uc, 0))
for ch, name in [('A', 'Auml'), ('E', 'Euml'), ('O', 'Ouml'), ('U', 'Uuml'), ('I', 'Iuml'), ('Y', 'Yuml')]:
    jobs.append((f'upper_{name}', f'upper_{ch}', ud, 0))

for out_name, base, acc, shift in jobs:
    low = out_name.startswith('lower_')
    img = with_accent(base, acc, LOW_ACC if low else UP_ACC, shift)
    save(img, out_name)

# ï: the dotless stem of i (below its dot) under the two dots; ÿ: y plus the dots.
i = load('lower_i')
stem = i.crop((0, 10, i.width, i.height))
canvas = Image.new('RGBA', (i.width, stem.height + LOW_ACC))
bottom_paste(canvas, stem)
canvas.alpha_composite(ld, ((canvas.width - ld.width) // 2, 0))
save(canvas, 'lower_iuml')
save(with_accent('lower_y', ld, LOW_ACC), 'lower_yuml')

# ç / Ç: the letter on top, a small hook under it in the descender room.
def hook(h=DESC):
    S = 6
    from PIL import ImageDraw, ImageFilter
    w = 14
    big = Image.new('L', (w * S, h * S), 0)
    dr = ImageDraw.Draw(big)
    dr.line([(w * S // 2, 0), (w * S // 2, 4 * S)], fill=255, width=3 * S)
    dr.arc([w * S // 2 - 3 * S, 2 * S, w * S // 2 + 4 * S, h * S - 1], 270, 180 + 90 + 90, fill=255, width=3 * S)
    body = big.resize((w, h), Image.LANCZOS)
    glow = body.filter(ImageFilter.MaxFilter(3)).filter(ImageFilter.GaussianBlur(0.8))
    out = Image.new('RGBA', (w, h), (0, 0, 0, 0))
    out.putalpha(glow)
    for x in range(w):
        for y in range(h):
            g = glow.getpixel((x, y))
            b = body.getpixel((x, y))
            out.putpixel((x, y), (int(255 - (255 - 150) * (1 - b / 255) * (g > 0)), int(255 - (255 - 150) * (1 - b / 255) * (g > 0)), int(255 - (255 - 150) * (1 - b / 255) * (g > 0)), g))
    return out

for ch, name in [('c', 'lower_ccedil'), ('C', 'upper_Ccedil')]:
    base = load(f'lower_c' if ch == 'c' else 'upper_C')
    out = Image.new('RGBA', (base.width, base.height + DESC))
    out.alpha_composite(base, (0, 0))
    hk = hook()
    out.alpha_composite(hk, ((base.width - hk.width) // 2, base.height - 2))
    save(out, name)

# œ æ Œ Æ: the two letters side by side, as the name drawing already overlaps neighbours.
for left, right, name in [('lower_o', 'lower_e', 'lower_oe'), ('lower_a', 'lower_e', 'lower_ae'),
                          ('upper_O', 'upper_E', 'upper_OE'), ('upper_A', 'upper_E', 'upper_AE')]:
    a, b = load(left), load(right)
    ov = 5
    out = Image.new('RGBA', (a.width + b.width - ov, max(a.height, b.height)))
    bottom_paste(out, a)
    bottom_paste(out, b, a.width - ov)
    save(out, name)
