#!/usr/bin/env python3
"""Builds src/PKForge.App/Resources/Shiny/walker_ui.bin: the 0x8c50-byte block of screen graphics a console sends to the walker.
Inputs: the unzipped OpenWalker-Extractor output (ui/*.txt) from the user's own ROM. Offsets come from tools/ui_offsets.txt.
Usage: build_walker_ui.py <extractor_output_dir> <NDS12.ttf> <out.bin>
If the folder was made from a French ROM's overlay 112 (tools/extract_fr_ui.py), ui/msg-N.txt holds the game's own French messages and
every label is the game's picture: nothing is drawn then, except the few texts the game builds at run time."""
import sys, os
from PIL import Image, ImageDraw, ImageFont

src, ttf, out = sys.argv[1:4]
off = {l.split()[0]: (int(l.split()[1]), int(l.split()[2])) for l in open(os.path.join(os.path.dirname(__file__), 'ui_offsets.txt')) if len(l.split()) == 3}
blob = bytearray(0x8c50)
GAME_TEXT = os.path.exists(os.path.join(src, 'ui', 'msg-0.txt'))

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
for i, n in enumerate(('item', 'watts-50', 'watts-20', 'watts-10', 'bored', 'reserved', 'join')): put('feelings', slot(f'feeling.{n}'), i, 7)
for i, n in enumerate(('off', 'low', 'high')): put('soundLevels', slot(f'settings.volume-{n}'), i, 3)
bubbles = ('one', 'two', 'three')
for i, n in enumerate(bubbles): put('radarIndicators', slot(f'radar.bubble-{n}-full'), i, 4)
put('radarIndicators', slot('radar.reveal'), 3, 4)

# Everything the walker says is French here. Pictures come from the game; words are drawn with the NDS12 pixel face.
def face(size): return ImageFont.truetype(ttf, size)

def text_px(t, w, h, align='left', box=False, size=10, pad=2):
    im = Image.new('1', (w, h), 0); d = ImageDraw.Draw(im); d.fontmode = '1'
    for size in range(size, 6, -1):
        f = face(size)
        if d.textlength(t, font=f) <= w - 2 * pad - (4 if box else 0): break
    tw = d.textlength(t, font=f)
    x = {'left': pad, 'center': (w - tw) / 2, 'right': w - pad - tw}[align]
    d.text((x, (h - size) / 2 - 1 + (1 if box else 0)), t, font=f, fill=1)
    px = [[3 if im.getpixel((xx, yy)) else 0 for xx in range(w)] for yy in range(h)]
    if box:
        for xx in range(1, w - 1): px[0][xx] = px[h - 1][xx] = 3
        for yy in range(1, h - 1): px[yy][0] = px[yy][w - 1] = 3
    return px

def put_text(field, t, w, h, index=0, count=1, **k): put(field, text_px(t, w, h, **k), index, count)

if not GAME_TEXT:
  for i, t in enumerate(('POKÉRADAR', 'DÉTECTION', 'CONNEXION', 'CARTE DRESSEUR', 'INVENTAIRE', 'RÉGLAGES')):
    put_text('menuLabels', t, 80, 16, i, 6, align='center', box=True)
if not GAME_TEXT:
 for field, t, w in (('steps', 'PAS', 40), ('timeLabel', 'HEURE', 32), ('daysLabel', 'JOURS', 40), ('totalDays', 'TOTAL:', 64), ('contrast', 'TON', 40), ('volume', 'SON', 40)):
    put_text(field, t, w, 16, align='center', box=True)
if not GAME_TEXT: put_text('attemptsLabel', 'RESTE:', 32, 16)
put_text('hoursLabel', 'h', 40, 16)
put_text('trainerName', 'Rotom', 80, 16)
put_text('confirmationPrompt', 'OK ?', 80, 16)

# the battle menu keeps the game's frame and arrows; its three words are redrawn (unless the game's French picture is used)
battle = [row[:] for row in slot('battle.actions')]
for y in range(2, 30):
    for x in range(9, 87): battle[y][x] = 0
def paste(px, ox, oy):
    for y, row in enumerate(px):
        for x, v in enumerate(row):
            if v: battle[oy + y][ox + x] = v
paste(text_px('ATTAQUE', 38, 14, pad=0), 11, 2); paste(text_px('ESQUIVE', 38, 14, align='right', pad=0), 44, 2)
paste(text_px('CAPTURE', 40, 14, pad=0), 36, 16)
for dy in range(6):
    for dx in range(6):
        if (dx - 2.5) ** 2 + (dy - 2.5) ** 2 <= 7: battle[20 + dy][27 + dx] = 3
if not GAME_TEXT: put('battleMenu', battle)

# messages, numbered as in upstream/include/messages.h
msgs = {0: 'Connexion...', 1: 'Pas de lien', 2: 'Connexion', 3: 'refusée', 4: 'Échec', 7: 'Événement déjà', 8: 'reçu.', 9: 'Déjà rencontré', 10: 'aujourd\'hui.',
        11: 'Événement non', 12: 'reçu.', 13: 'Pokémon reçu !', 14: 'Pokémon de retour', 15: 'Reçu !', 16: 'Terminé !', 17: 'Carte spéciale !',
        18: 'Tampon obtenu !', 19: 'Route spéciale !', 20: 'Pas assez de W', 21: 'Pas de Pokémon', 22: 'Pas d\'objet',
        23: 'Trouve un objet !', 24: 'trouvé !', 25: 'Rien trouvé.', 26: 'C\'est près !', 27: 'C\'est loin...', 28: 'Trouve un Pokémon !',
        29: 'Quelque chose !', 30: 'Il s\'est enfui...', 31: 'est apparu !', 32: 'a été capturé !', 33: 'a fui...', 34: 'était trop fort.',
        35: 'a attaqué !', 36: 'a esquivé !', 37: 'Coup critique !', 38: '', 39: 'Poké Ball lancée.', 40: 'Presque !', 41: 'Face à face !',
        43: 'Salut !', 49: 'Un cadeau !', 66: 'À bientôt !', 67: 'Bonne balade !'}
for i, t in msgs.items():
    if t and not (GAME_TEXT and i <= 46): put_text('messages', t, 96, 16, i, 68)
if GAME_TEXT:
    for i in range(47):
        if i != 38: put('messages', slot(f'msg-{i}'), i, 68)

# the eight route backgrounds (32x24 each), for the walk
bgs = b''
for n in range(1, 9):
    rows = [r.strip() for r in open(os.path.join(src, 'routes', f'background-{n}.txt')) if r.strip()]
    bgs += raster([[int(c) if c.isdigit() else 0 for c in r] for r in rows])
open(os.path.join(os.path.dirname(out), 'walker_route_bg.bin'), 'wb').write(bgs)
open(out, 'wb').write(blob); print('wrote', out, len(blob))
# Then run add_walker_sound.py <out> walker_sound_scores.json to fill the melodies.
