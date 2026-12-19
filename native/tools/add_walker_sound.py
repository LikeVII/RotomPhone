#!/usr/bin/env python3
"""Writes the walker's 16 melodies (from the extractor's native-sound-scores.json) into the sound block at the end of walker_ui.bin.
Usage: add_walker_sound.py <walker_ui.bin> <scores.json>"""
import json, struct, sys
path, scores_path = sys.argv[1], sys.argv[2]
blob = bytearray(open(path, 'rb').read())
assert len(blob) == 0x8C50
scores = list(json.load(open(scores_path))['scores'].values())
assert len(scores) == 16
directory, data = bytearray(), bytearray()
for s in scores:
    directory += struct.pack('<HBB', len(data), len(s), sum(s) & 0xFF)
    data += bytes(s)
assert len(data) <= 480
blob[0x8A30:0x8A30 + len(directory)] = directory
blob[0x8A30 + 64:0x8A30 + 64 + len(data)] = data
open(path, 'wb').write(blob)
print('sound block written:', len(data), 'score bytes')
