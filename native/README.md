# Native Pokéwalker

`pokewalker/` is the Pokéwalker firmware reconstruction from [lumirth/stickwalker](https://github.com/lumirth/stickwalker)
(MIT) which carries the [lumirth/pw](https://github.com/lumirth/pw) reconstruction (CC0, `pokewalker/LICENSE`).

* `pokewalker/upstream/` is a byte-for-byte copy of upstream. Never edit it: changes live in `pokewalker/patches/`.
* `pokewalker/port/android_host.c` is the phone's side of `pokewalker/include/pokewalker_host.h`.
* `CMakeLists.txt` builds `libpokewalker.so` (a separate target from the original ESP-IDF one).
* Check at the end of every session: `python3 native/pokewalker/port.py check`
* Build and test on the computer: `python3 native/build.py host` (Android: CI builds it with the NDK).
