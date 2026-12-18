# libpokewalker.so: the Pokéwalker firmware plus the phone's host, for the app. Separate from the ESP-IDF build of the original.
cmake_minimum_required(VERSION 3.18)
project(pokewalker C)
set(PW "${CMAKE_CURRENT_LIST_DIR}/pokewalker")
set(native "${CMAKE_CURRENT_BINARY_DIR}/pw")
set(artwork "${CMAKE_CURRENT_BINARY_DIR}/artwork")

find_package(Python3 REQUIRED COMPONENTS Interpreter)
execute_process(COMMAND ${Python3_EXECUTABLE} "${PW}/port.py" prepare "${native}" COMMAND_ERROR_IS_FATAL ANY)
configure_file("${PW}/port/include/rom_assets.h" "${artwork}/rom_assets.h" COPYONLY)

file(STRINGS "${PW}/game.txt" game)
list(TRANSFORM game PREPEND "${native}/")
add_library(pokewalker SHARED
  ${game}
  ${PW}/port/drivers/boot.c
  ${PW}/port/drivers/pw_battery.c
  ${PW}/port/drivers/pw_buzzer.c
  ${PW}/port/drivers/pw_eeprom_m95512_io.c
  ${PW}/port/drivers/pw_nt7508.c
  ${PW}/port/drivers/pw_player_input.c
  ${PW}/port/connect.c
  ${PW}/port/eeprom.c
  ${PW}/port/lifecycle.c
  ${PW}/port/android_host.c
  ${CMAKE_CURRENT_LIST_DIR}/virtual_ds/hgss.c
  ${CMAKE_CURRENT_LIST_DIR}/virtual_ds/loopback.c)
set_source_files_properties(${CMAKE_CURRENT_LIST_DIR}/virtual_ds/hgss.c PROPERTIES COMPILE_OPTIONS "-DNDEBUG")
target_include_directories(pokewalker PUBLIC "${PW}/include")
target_include_directories(pokewalker PRIVATE "${artwork}" "${PW}/port/include" "${native}/include" "${PW}/port" "${CMAKE_CURRENT_LIST_DIR}/virtual_ds")
set_target_properties(pokewalker PROPERTIES C_STANDARD 11 C_VISIBILITY_PRESET hidden)
target_compile_options(pokewalker PRIVATE -fno-strict-aliasing -fwrapv -fpack-struct=2
  -ffunction-sections -fdata-sections -Wno-unknown-pragmas -Wno-pointer-to-int-cast -Wno-int-to-pointer-cast)
# H8-only code (sleep, reset) touches registers that do not exist here; with every other function stripped it is unreachable.
target_link_options(pokewalker PRIVATE -Wl,--gc-sections -Wl,--no-undefined)
if(ANDROID)
  target_link_libraries(pokewalker PRIVATE log)
  target_link_options(pokewalker PRIVATE -Wl,-z,max-page-size=16384)
endif()
