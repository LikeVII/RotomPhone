/* The phone's side of pokewalker_host.h, and the small C API the app calls.
 *
 * Milestone 1: standalone walker. No infrared (every IR call fails cleanly), no accelerometer (steps come from the phone's
 * pedometer through pwa_credit_steps), silent. The EEPROM image is a flat 64 KB file; a 56 byte runtime record and a small
 * device record sit beside it. Everything runs on the thread that calls pwa_tick(). */
#include "pokewalker_host.h"
#include "loopback.h"
#include "project.h"
#include "application/pw_power.h"
#include "save.h"
#include "records.h"
#include "eeprom_map.h"
#include <stddef.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <time.h>
#include <unistd.h>

#ifdef __ANDROID__
#include <android/log.h>
#define PWA_LOG(...) __android_log_print(ANDROID_LOG_WARN, "pokewalker", __VA_ARGS__)
#else
#define PWA_LOG(...) (fprintf(stderr, __VA_ARGS__), fputc('\n', stderr))
#endif

#define PWA_EXPORT __attribute__((visibility("default")))
#define IMAGE_SIZE 65536u

static uint8_t image[IMAGE_SIZE];
static char dir[512];
static bool image_dirty;
static PwRuntimeState runtime;
static bool runtime_present, runtime_dirty;
static uint64_t last_flush_us;

static uint8_t held, latched;
static uint8_t frame[PW_SCREEN_PIXELS];
static bool frame_new, asleep;
static uint8_t contrast_setting = 0x20;
static char fault_text[160];
static uint32_t pending_steps;

typedef struct {
  uint64_t magic;
  uint64_t calendar_origin_us;
  uint8_t id[40];
} Device;
static Device device;
#define DEVICE_MAGIC 0x50574144455631ULL

static uint64_t clock_us(clockid_t id)
{
  struct timespec t;
  clock_gettime(id, &t);
  return (uint64_t)t.tv_sec * 1000000ULL + (uint64_t)t.tv_nsec / 1000ULL;
}

uint64_t pw_host_now_us(void) { return clock_us(CLOCK_MONOTONIC); }
/* Elapsed calendar time since this walker was first started, so a fresh walker does not owe the game 56 years. */
uint64_t pw_host_calendar_us(void)
{
  uint64_t now = clock_us(CLOCK_REALTIME);
  return now > device.calendar_origin_us ? now - device.calendar_origin_us : 0;
}
uint64_t pw_host_acceleration_until(void) { return pw_host_now_us(); }
bool pw_host_acceleration(uint64_t sample_us, int8_t xyz[3])
{
  (void)sample_us;
  (void)xyz;
  return false;
}

uint8_t pw_host_buttons(void)
{
  uint8_t levels = held | latched;
  /* A tap shorter than one tick still counts once. */
  latched = 0;
  return levels;
}

void pw_host_present(const uint8_t pixels[PW_SCREEN_PIXELS])
{
  memcpy(frame, pixels, sizeof(frame));
  frame_new = true;
}
void pw_host_display_sleep(bool sleeping) { asleep = sleeping; frame_new = true; }
void pw_host_contrast(uint8_t setting) { contrast_setting = setting; frame_new = true; }
/* The buzzer is a square wave: the app's audio thread reads what is playing through pwa_tone(). */
static volatile uint32_t tone_millihz;
static volatile uint8_t tone_volume;
uint64_t pw_host_tone(uint32_t frequency_millihz, uint8_t volume)
{
  tone_volume = volume;
  tone_millihz = frequency_millihz;
  return pw_host_now_us();
}
bool pw_host_battery_low(void) { return false; }

void pw_host_eeprom_read(uint16_t address, void *out, size_t length)
{
  if ((size_t)address + length > IMAGE_SIZE) {
    memset(out, 0xff, length);
    return;
  }
  memcpy(out, image + address, length);
}

bool pw_host_eeprom_write(uint16_t address, const void *bytes, size_t length)
{
  if ((size_t)address + length > IMAGE_SIZE) return false;
  bool changed = memcmp(image + address, bytes, length) != 0;
  if (changed) {
    memcpy(image + address, bytes, length);
    image_dirty = true;
  }
  return changed;
}

static bool write_file(const char *name, const void *bytes, size_t length)
{
  char path[600], temp[608];
  snprintf(path, sizeof(path), "%s/%s", dir, name);
  snprintf(temp, sizeof(temp), "%s.tmp", path);
  FILE *f = fopen(temp, "wb");
  if (!f) return false;
  bool ok = fwrite(bytes, 1, length, f) == length;
  ok = fflush(f) == 0 && ok;
  ok = fclose(f) == 0 && ok;
  return ok && rename(temp, path) == 0;
}

static size_t read_file(const char *name, void *out, size_t length)
{
  char path[600];
  snprintf(path, sizeof(path), "%s/%s", dir, name);
  FILE *f = fopen(path, "rb");
  if (!f) return 0;
  size_t got = fread(out, 1, length, f);
  fclose(f);
  return got;
}

static void flush_runtime(void)
{
  if (runtime_present && runtime_dirty && write_file("runtime.bin", &runtime, sizeof(runtime))) runtime_dirty = false;
}

bool pw_host_commit(void)
{
  bool ok = true;
  if (image_dirty) {
    ok = write_file("eeprom.bin", image, sizeof(image));
    if (ok) image_dirty = false;
  }
  flush_runtime();
  return ok;
}

/* The console side is played by the phone (virtual_ds/): the walker's firmware runs its normal infrared turns, and every
 * burst is answered in process. With nobody armed the beam finds no partner, exactly like a real walker with no DS. */
static uint8_t exchange_backup[IMAGE_SIZE];
static bool exchange_open;
static unsigned last_ir_result;

bool pw_host_exchange_begin(void)
{
  memcpy(exchange_backup, image, sizeof(image));
  exchange_open = true;
  return true;
}
bool pw_host_exchange_step(void) { return exchange_open; }
bool pw_host_exchange_end(bool publish)
{
  if (!exchange_open) return false;
  exchange_open = false;
  if (publish) {
    image_dirty = true;
    return pw_host_commit();
  }
  memcpy(image, exchange_backup, sizeof(image));
  return true;
}
bool pw_host_ir_start(bool storage_ready)
{
  (void)storage_ready;
  if (!vds_armed()) return false;
  vds_begin(pw_host_now_us());
  return true;
}
bool pw_host_ir_cancel(void) { return false; }
bool pw_host_ir_send(const uint8_t *wire, unsigned count, unsigned settle_ms)
{
  (void)settle_ms;
  vds_send(wire, count, pw_host_now_us());
  return true;
}
int pw_host_ir_receive(uint8_t wire[PW_IR_CAPACITY], uint32_t timeout_us)
{
  (void)timeout_us;
  return vds_receive(wire);
}
void pw_host_ir_stop(uint8_t result, PwIrOutcome outcome, bool save_error)
{
  (void)result;
  (void)save_error;
  if (!vds_armed()) return;
  last_ir_result = vds_result();
  /* Done, or refused by the console: either way this order is spent. */
  if (last_ir_result != 0 || outcome == PW_IR_SAVED) vds_disarm();
}

bool pw_host_runtime_load(PwRuntimeState *state)
{
  if (!runtime_present) return false;
  *state = runtime;
  return true;
}

void pw_host_runtime_checkpoint(const PwRuntimeState *state)
{
  if (runtime_present && memcmp(&runtime, state, sizeof(runtime)) == 0) return;
  runtime = *state;
  runtime_present = true;
  runtime_dirty = true;
}

void pw_host_device_id(uint8_t out[40]) { memcpy(out, device.id, 40); }

void pw_host_fault(const char *message)
{
  snprintf(fault_text, sizeof(fault_text), "%s", message ? message : "fault");
  PWA_LOG("%s", fault_text);
}

/* ── The C API of the app ─────────────────────────────────────────────────── */

PWA_EXPORT int pwa_start(const char *folder)
{
  if (!folder || strlen(folder) >= sizeof(dir) - 1) return 0;
  snprintf(dir, sizeof(dir), "%s", folder);
  memset(image, 0xff, sizeof(image));
  if (read_file("eeprom.bin", image, sizeof(image)) != sizeof(image)) memset(image, 0xff, sizeof(image));
  runtime_present = read_file("runtime.bin", &runtime, sizeof(runtime)) == sizeof(runtime) && runtime.present == 1;
  runtime_dirty = false;
  if (read_file("device.bin", &device, sizeof(device)) != sizeof(device) || device.magic != DEVICE_MAGIC) {
    memset(&device, 0, sizeof(device));
    device.magic = DEVICE_MAGIC;
    device.calendar_origin_us = clock_us(CLOCK_REALTIME);
    uint64_t state = device.calendar_origin_us ^ 0x535449434b574b52ULL;
    for (unsigned i = 0; i < 40; ++i) {
      state ^= state >> 30;
      state *= 0xbf58476d1ce4e5b9ULL;
      state ^= state >> 27;
      device.id[i] = (uint8_t)(state >> 24);
    }
    write_file("device.bin", &device, sizeof(device));
  }
  held = latched = 0;
  frame_new = true;
  fault_text[0] = 0;
  image_dirty = false;
  pw_init();
  last_flush_us = pw_host_now_us();
  return 1;
}

/* Everything the game owes by now. Returns the microseconds until it wants to run again. */
PWA_EXPORT uint64_t pwa_tick(void)
{
  uint32_t steps = __atomic_exchange_n(&pending_steps, 0, __ATOMIC_RELAXED);
  while (steps) {
    uint32_t n = steps > 5000 ? 5000 : steps;
    steps -= n;
    /* The same credit MotionProcess gives an accepted batch of steps. */
    g_state.hourSteps += n;
    if (g_state.hourSteps > HOURLY_STEPS_MAX) g_state.hourSteps = HOURLY_STEPS_MAX;
    g_state.dailySteps += n;
    if (g_state.dailySteps > DAILY_STEPS_MAX) g_state.dailySteps = DAILY_STEPS_MAX;
    StoreTotalSteps(g_state.save.totalSteps + n);
    uint32_t toward = g_state.save.stepsTowardNextWatt + n;
    uint32_t watts = g_state.save.watts + toward / STEPS_PER_WATT;
    g_state.save.stepsTowardNextWatt = (typeof(g_state.save.stepsTowardNextWatt))(toward % STEPS_PER_WATT);
    g_state.save.watts = (typeof(g_state.save.watts))(watts > WATTS_MAX ? WATTS_MAX : watts);
    g_state.idleSeconds[IDLE_MOTION] = ACTIVITY_MOTION_SECONDS;
  }
  uint64_t deadline = pw_tick();
  uint64_t now = pw_host_now_us();
  if (now - last_flush_us > 10000000ULL) {
    flush_runtime();
    last_flush_us = now;
  }
  return deadline > now ? deadline - now : 0;
}

/* Steps the phone's pedometer counted. Safe to call from any thread. */
PWA_EXPORT void pwa_credit_steps(uint32_t steps) { __atomic_add_fetch(&pending_steps, steps, __ATOMIC_RELAXED); }

/* Left = 4, centre = 2, right = 8; pressed or released. */
PWA_EXPORT void pwa_set_button(uint8_t button, int down)
{
  if (down) {
    held |= button;
    latched |= button;
  } else {
    held &= (uint8_t)~button;
  }
}

/* Copies the 96 x 64 picture (one byte per pixel, 0 = lightest, 3 = darkest) when it changed. flags: bit 0 asleep. */
PWA_EXPORT int pwa_frame(uint8_t *out, uint8_t *flags, uint8_t *contrast)
{
  if (!frame_new) return 0;
  frame_new = false;
  memcpy(out, frame, sizeof(frame));
  *flags = asleep ? 1 : 0;
  *contrast = contrast_setting;
  return 1;
}

/* Saves what is pending (the app is going away). */
PWA_EXPORT int pwa_flush(void)
{
  if (!runtime_present) return 1;
  (void)pw_save_changes();
  return pw_host_commit() ? 1 : 0;
}

PWA_EXPORT const char *pwa_fault(void) { return fault_text; }
PWA_EXPORT uint32_t pwa_total_steps(void) { return g_state.save.totalSteps; }
PWA_EXPORT uint32_t pwa_watts(void) { return g_state.save.watts; }
PWA_EXPORT int pwa_registered(void) { return g_state.flags.bits.registered ? 1 : 0; }

/* The virtual console. Arm it, then press the walker's centre button (the app does): the walker pairs and leaves with the Pokémon.
 * ui / course / record may be null. Returns 0 when the arguments are unusable. */
PWA_EXPORT int pwa_virtual_send(uint32_t trainer_id, uint8_t game_version, const uint8_t *ui, const uint8_t *course, const uint8_t *record)
{
  last_ir_result = 0;
  vds_arm_send(trainer_id, game_version, ui, course, record);
  return 1;
}
PWA_EXPORT int pwa_virtual_update(uint32_t trainer_id, uint8_t game_version, const uint8_t *ui, const uint8_t *course, const uint8_t *record)
{
  last_ir_result = 0;
  vds_arm_update(trainer_id, game_version, ui, course, record);
  return 1;
}
PWA_EXPORT int pwa_virtual_return(uint32_t trainer_id, uint8_t game_version)
{
  last_ir_result = 0;
  vds_arm_return(trainer_id, game_version);
  return 1;
}
PWA_EXPORT void pwa_virtual_cancel(void) { vds_disarm(); }
PWA_EXPORT int pwa_virtual_armed(void) { return vds_armed() ? 1 : 0; }
/* 15 = the walk started, 0 = nothing happened (yet), 4 = already paired, others = refusals of the console. */
PWA_EXPORT int pwa_virtual_result(void) { return (int)last_ir_result; }
PWA_EXPORT int pwa_has_pokemon(void) { return g_state.flags.bits.hasPokemon ? 1 : 0; }

/* What the walk brought home, as it sits in the walker's memory: up to 3 Pokemon (species ids and levels) and 3 items (item ids).
 * Empty slots read 0. The Pokemon/items are still there after the return; the walker clears them when they are taken. */
PWA_EXPORT int pwa_found(uint16_t *pokemon, uint16_t *items, uint8_t *levels)
{
  int count = 0;
  for (int i = 0; i < INVENTORY_SLOTS; i++) {
    uint16_t id = 0, item = 0;
    memcpy(&id, image + EEPROM_WALK + offsetof(WalkData, pokemon) + (size_t)i * sizeof(Pokemon), 2);
    memcpy(&item, image + EEPROM_WALK + offsetof(WalkData, items) + (size_t)i * sizeof(Item), 2);
    if (id == 0xffff || id > 1100) id = 0;
    if (item == 0xffff || item > 1000) item = 0;
    pokemon[i] = id;
    items[i] = item;
    levels[i] = image[EEPROM_WALK + offsetof(WalkData, pokemon) + (size_t)i * sizeof(Pokemon) + offsetof(Pokemon, level)];
    if (id) count++;
    if (item) count++;
  }
  return count;
}

/* The note playing now: frequency in millihertz (0 = silence) and the walker's volume mode (0 off, 1 low, 2 loud). */
PWA_EXPORT uint32_t pwa_tone(uint8_t *volume)
{
  *volume = tone_volume;
  return tone_millihz;
}
