#!/usr/bin/env python3
"""Builds src/PKForge.App/Resources/Shiny/walker_ui.bin: the 0x8c50-byte block of screen graphics a console sends to the walker.
Inputs: the unzipped OpenWalker-Extractor output (ui/*.txt) from the user's own ROM. Offsets come from tools/ui_offsets.txt.
Usage: build_walker_ui.py <extractor_output_dir> <NDS12.ttf> <out.bin>"""
import sys, os
from PIL import Image, ImageDraw, ImageFont

src, ttf, out = sys.argv[1:4]
off = {l.split()[0]: (int(l.split()[1]), int(l.split()[2])) for l in open(os.path.join(os.path.dirname(__file__), 'ui_offsets.txt')) if len(l.split()) == 3}
blob = bytearray(0x8c50)

def slot(name):
    rows = [r.strip() for r in open(os.path.join(src, 'ui', name + '.txt')) if r.strip()]
    return [[int(c) if c.isdigit() else 0 for c in r] for r in rows]

def raster(px):
    h, w = len(px), len(px[0]); o = bytearray()
    for page in range(h // 8):
        for x in range(w):
            hi = lo = 0
            for b in range(8):
                v = px[page * 8 + b][x] & 3
                hi |= (v >> 1) << b; lo |= (v & 1) << b
            o += bytes((hi, lo))
    return bytes(o)

def put(field, px, index=0, count=1):
    start, size = off[field]; data = raster(px); each = size // count
    assert len(data) <= each, (field, len(data), each)
    s = start + index * each; blob[s:s + len(data)] = data

def flip_v(px): return px[::-1]
def flip_h(px): return [r[::-1] for r in px]
def rot_ccw(px):  # right arrow -> up arrow
    h, w = len(px), len(px[0]); return [[px[y][w - 1 - x] for y in range(h)] for x in range(w)]

for d in range(10): put('digits', slot(f'lcd.digit-{d}'), d, 10)
for f, n in (('colon', 'lcd.colon'), ('hyphen', 'lcd.hyphen'), ('slash', 'lcd.slash'), ('watts', 'lcd.watts'), ('ball', 'inventory.pokeball'),
             ('treasure', 'inventory.item'), ('battery', 'status.battery-low'), ('trainerIcon', 'trainer.icon'), ('courseIcon', 'trainer.course-icon'),
             ('steps', 'lcd.steps'), ('timeLabel', 'lcd.time'), ('daysLabel', 'lcd.days'), ('totalDays', 'lcd.total-days'),
             ('volume', 'settings.sound-label'), ('contrast', 'settings.shade-label'), ('contrastSample', 'settings.contrast-sample'),
             ('itemTreasure', 'inventory.item-detail'), ('itemMap', 'inventory.item-detail'), ('itemPresent', 'inventory.gift-detail'),
             ('grass', 'dowsing.grass'), ('litGrass', 'dowsing.grass-empty'), ('attemptsLabel', 'dowsing.attempt-label'),
             ('attemptsSuffix', 'dowsing.attempt-suffix'), ('radarGrass', 'radar.grass'), ('hitEffect', 'battle.hit-effect'),
             ('criticalHitEffect', 'battle.critical-effect'), ('cloud', 'battle.cloud'), ('hpSegment', 'battle.hp-segment'),
             ('star', 'battle.star'), ('battleMenu', 'battle.actions'), ('note', 'peer.note-full'),
             ('leftArrow', 'menu.navigation-left'), ('rightArrow', 'menu.navigation-right'), ('returnArrow', 'navigation.return-full')):
    put(f, slot(n))
# cursor arrows: directions up, down, left, right; variants filled, inset, outline
right = [slot(f'cursor.right-{v}') for v in ('filled', 'inset', 'outline')]
up = [slot('cursor.up-filled'), slot('cursor.up-inset'), rot_ccw(right[2])]
for v in range(3):
    put('cursorArrows', up[v], 0 * 3 + v, 12); put('cursorArrows', flip_v(up[v]), 1 * 3 + v, 12)
    put('cursorArrows', flip_h(right[v]), 2 * 3 + v, 12); put('cursorArrows', right[v], 3 * 3 + v, 12)
for i, n in enumerate(('radar', 'dowsing', 'connect', 'trainer', 'inventory', 'settings')):
    put('menuLabels', slot(f'menu.label-{n}'), i, 6); put('menuIcons', slot(f'menu.{n}'), i, 6)
for i, n in enumerate(('item', 'watts-50', 'watts-20', 'watts-10', 'bored', 'join', 'reserved')): put('feelings', slot(f'feeling.{n}'), i, 7)
for i, n in enumerate(('off', 'low', 'high')): put('soundLevels', slot(f'settings.volume-{n}'), i, 3)
bubbles = ('one', 'two', 'three')
for i, n in enumerate(bubbles): put('radarIndicators', slot(f'radar.bubble-{n}-full'), i, 4)
put('radarIndicators', slot('radar.reveal'), 3, 4)

# messages (index from upstream/include/messages.h) taken from the game
real = {23: 'dowsing-search', 24: 'dowsing-found', 25: 'dowsing-empty', 26: 'dowsing-near', 27: 'dowsing-far', 28: 'radar-search',
        29: 'radar-response', 30: 'radar-escape', 31: 'battle-encounter', 32: 'battle-caught', 33: 'battle-escape', 34: 'battle-defeat',
        35: 'battle-attack', 36: 'battle-dodge', 37: 'battle-critical', 38: 'battle-hit', 39: 'battle-throw', 40: 'battle-almost', 41: 'battle-stare'}
for i, n in real.items(): put('messages', slot('message.' + n), i, 68)
# the rest the cartridge draws itself; here a pixel face, in French
text = {0: 'Connexion...', 1: 'Pas de lien', 2: 'Connexion', 3: 'refusée', 4: 'Échec', 13: 'Pokémon reçu !', 14: 'Pokémon de retour', 15: 'Reçu !',
        16: 'Terminé !', 20: 'Pas assez de W', 21: 'Pas de Pokémon', 22: 'Pas d\'objet', 66: 'À bientôt !', 67: 'Bonne balade !'}
font = ImageFont.truetype(ttf, 16)
for i, t in text.items():
    im = Image.new('1', (96, 16), 0); d = ImageDraw.Draw(im); d.fontmode = '1'
    f = font
    for size in (16, 14, 12, 10):
        f = ImageFont.truetype(ttf, size)
        if d.textlength(t, font=f) <= 94: break
    w = d.textlength(t, font=f); d.text(((96 - w) / 2, (16 - size) / 2 - 1), t, font=f, fill=1)
    put('messages', [[3 if im.getpixel((x, y)) else 0 for x in range(96)] for y in range(16)], i, 68)
# labels the cartridge draws itself
for field, t, w in (('hoursLabel', 'h', 40), ('trainerName', 'Rotom', 80), ('confirmationPrompt', 'OK ?', 80)):
    im = Image.new('1', (w, 16), 0); d = ImageDraw.Draw(im); d.fontmode = '1'; d.text((0, 0), t, font=font, fill=1)
    put(field, [[3 if im.getpixel((x, y)) else 0 for x in range(w)] for y in range(16)])
open(out, 'wb').write(blob); print('wrote', out, len(blob))

# the first route's background picture (32x24), for the walk
rows = [r.strip() for r in open(os.path.join(src, 'routes', 'background-1.txt')) if r.strip()]
open(os.path.join(os.path.dirname(out), 'walker_route_bg.bin'), 'wb').write(raster([[int(c) if c.isdigit() else 0 for c in r] for r in rows]))
