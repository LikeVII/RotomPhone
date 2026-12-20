/* The console side of the infrared link, played by the phone. The walker's own firmware talks to it exactly as it would
 * to a HeartGold/SoulSilver cartridge; only the beam is replaced by function calls. */
#pragma once
#include <stdbool.h>
#include <stddef.h>
#include <stdint.h>

enum { VDS_UI_BYTES = 0x8c50, VDS_COURSE_BYTES = 0x28be, VDS_RECORD_BYTES = 548 };

/* Prepare "send this Pokémon on a walk" (also pairs an unpaired walker). Null ui / course keep zeros. */
void vds_arm_send(uint32_t trainer_id, uint8_t game_version, const uint8_t *ui, const uint8_t *course, const uint8_t *record);
void vds_arm_update(uint32_t trainer_id, uint8_t game_version, const uint8_t *ui, const uint8_t *course, const uint8_t *record);
void vds_arm_return(uint32_t trainer_id, uint8_t game_version);
bool vds_armed(void);
void vds_disarm(void);
/* One attempt: begin, hand over what the walker sent, take what the console answers (0 = silence). */
void vds_begin(uint64_t now_us);
void vds_send(const uint8_t *wire, unsigned count, uint64_t now_us);
int vds_receive(uint8_t *out);
/* 15 = done, 0 = nothing happened yet, other values are the console's refusal codes. */
unsigned vds_result(void);
