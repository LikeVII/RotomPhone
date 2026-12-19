#!/usr/bin/env python3
"""Boots the walker from a blank EEPROM on the computer: it draws, counts steps, and keeps them across a restart."""
import ctypes, os, sys, tempfile, time

PRESSES = int(os.environ.get('PRESSES', '2'))
lib = ctypes.CDLL(os.path.abspath(sys.argv[1]))
lib.pwa_start.argtypes = [ctypes.c_char_p]
lib.pwa_tick.restype = ctypes.c_uint64
lib.pwa_fault.restype = ctypes.c_char_p
lib.pwa_frame.argtypes = [ctypes.c_char_p, ctypes.POINTER(ctypes.c_uint8), ctypes.POINTER(ctypes.c_uint8)]
lib.pwa_set_button.argtypes = [ctypes.c_uint8, ctypes.c_int]
lib.pwa_credit_steps.argtypes = [ctypes.c_uint32]
folder = tempfile.mkdtemp()


def run(seconds):
    end = time.time() + seconds
    while time.time() < end:
        time.sleep(min(lib.pwa_tick(), 50000) / 1e6)


def frame():
    buffer = ctypes.create_string_buffer(96 * 64)
    flags, contrast = ctypes.c_uint8(), ctypes.c_uint8()
    return buffer.raw if lib.pwa_frame(buffer, ctypes.byref(flags), ctypes.byref(contrast)) else None


assert lib.pwa_start(folder.encode()) == 1
run(1.0)
picture = frame()
assert picture is not None and sum(1 for p in picture if p) > 100, 'the walker draws its home screen'
assert lib.pwa_registered() == 0 and not lib.pwa_fault(), 'a blank walker starts unpaired without a fault'
lib.pwa_credit_steps(1234)
run(0.4)
assert lib.pwa_total_steps() == 1234 and lib.pwa_watts() == 61, 'one watt per 20 steps'
lib.pwa_set_button(2, 1)
run(0.1)
lib.pwa_set_button(2, 0)
run(0.6)
assert lib.pwa_flush() == 1
assert lib.pwa_start(folder.encode()) == 1
run(0.4)
assert lib.pwa_total_steps() == 1234 and lib.pwa_watts() == 61, 'steps survive a restart'

# The virtual console: pair the walker and send a Pokémon on a walk.
course = bytearray(0x28be)
course[0] = 25      # species
course[12] = 12     # level
course[38] = 70     # friendship
lib.pwa_virtual_send.argtypes = [ctypes.c_uint32, ctypes.c_uint8, ctypes.c_char_p, ctypes.c_char_p, ctypes.c_char_p]
assert lib.pwa_virtual_send(0x78563412, 8, None, bytes(course), None) == 1
lib.pwa_set_button(2, 1)
run(0.1)
lib.pwa_set_button(2, 0)
run(3.0)
assert lib.pwa_virtual_result() == 15, 'the virtual console completes the walk start (result %d)' % lib.pwa_virtual_result()
assert lib.pwa_registered() == 1 and lib.pwa_has_pokemon() == 1, 'paired, with a Pokémon on the walk'
assert not lib.pwa_fault(), lib.pwa_fault()
assert lib.pwa_flush() == 1
assert lib.pwa_start(folder.encode()) == 1
run(0.4)
assert lib.pwa_registered() == 1 and lib.pwa_has_pokemon() == 1, 'pairing survives a restart'
# Walk a bit, then bring the Pokémon home.
lib.pwa_credit_steps(500)
run(0.4)
assert lib.pwa_virtual_return(0x78563412, 8) == 1
for _ in range(2):  # the first press opens the menu on "Connect", the second starts the link
    lib.pwa_set_button(2, 1)
    run(0.15)
    lib.pwa_set_button(2, 0)
    run(0.8)
run(3.0)
assert lib.pwa_virtual_result() == 15, 'the Pokémon comes home (result %d)' % lib.pwa_virtual_result()
assert lib.pwa_has_pokemon() == 0 and lib.pwa_registered() == 1, 'paired, no Pokémon out'
assert not lib.pwa_fault(), lib.pwa_fault()
assert os.path.getsize(os.path.join(folder, 'eeprom.bin')) == 65536
lib.pwa_tone.restype = ctypes.c_uint32
vol = ctypes.c_uint8()
lib.pwa_tone(ctypes.byref(vol))
found_mons = (ctypes.c_uint16 * 3)()
found_items = (ctypes.c_uint16 * 3)()
found_levels = (ctypes.c_uint8 * 3)()
assert lib.pwa_found(found_mons, found_items, found_levels) >= 0, 'the found list can be read'
# A paired walker without a Pokémon takes a new one by an update, not by a second pairing
lib.pwa_virtual_update.argtypes = lib.pwa_virtual_send.argtypes
run(12)  # the walker ignores the buttons while it plays the arrival of the returned Pokémon
assert lib.pwa_virtual_update(0x78563412, 8, None, bytes(course), None) == 1
for _ in range(PRESSES):
    lib.pwa_set_button(2, 1)
    run(0.15)
    lib.pwa_set_button(2, 0)
    run(0.8)
run(3.0)
assert lib.pwa_virtual_result() == 15, 'the update sends the new Pokémon (result %d)' % lib.pwa_virtual_result()
assert lib.pwa_has_pokemon() == 1 and not lib.pwa_fault(), 'a new Pokémon is out'
print('Pokéwalker native smoke test passed')
