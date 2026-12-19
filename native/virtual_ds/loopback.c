#include "loopback.h"
#include "hgss.h"
#include <string.h>

static HgssJob job;
static Hgss ds;
static bool armed;

static void fill_trainer(uint32_t trainer_id, uint8_t game_version)
{
  uint8_t *t = job.trainer;
  /* Same shape as the cartridge's own record: compatibility words, version, trainer name, trainer id. */
  t[0] = t[4] = 1;
  t[8] = t[10] = game_version;
  t[72] = 0x23;
  t[73] = 1;
  t[74] = t[75] = 0xff;
  for (unsigned i = 0; i < 4; ++i) t[96 + i] = (uint8_t)(trainer_id >> (8 * i));
}

static void arm_course(DsMode mode, uint32_t trainer_id, uint8_t game_version, const uint8_t *ui, const uint8_t *course, const uint8_t *record)
{
  memset(&job, 0, sizeof(job));
  job.mode = mode;
  fill_trainer(trainer_id, game_version);
  const uint8_t *t = job.trainer;
  if (ui) memcpy(job.resources, ui, sizeof(job.resources));
  if (course) memcpy(job.course, course, sizeof(job.course));
  job.record[0] = 1;
  job.record[4] = t[8];
  if (record) memcpy(job.record + 48, record + 48, sizeof(job.record) - 48);
  memset(&ds, 0, sizeof(ds));
  armed = true;
}

void vds_arm_send(uint32_t trainer_id, uint8_t game_version, const uint8_t *ui, const uint8_t *course, const uint8_t *record)
{
  arm_course(DS_SEND, trainer_id, game_version, ui, course, record);
}

/* A walker that is already paired and has no Pokémon takes a new one through an update, as the game does. */
void vds_arm_update(uint32_t trainer_id, uint8_t game_version, const uint8_t *ui, const uint8_t *course, const uint8_t *record)
{
  arm_course(DS_UPDATE, trainer_id, game_version, ui, course, record);
}

/* Bring the Pokémon home: the same trainer as at the send, the walker hands back its walk. */
void vds_arm_return(uint32_t trainer_id, uint8_t game_version)
{
  memset(&job, 0, sizeof(job));
  job.mode = DS_RETURN;
  fill_trainer(trainer_id, game_version);
  memset(&ds, 0, sizeof(ds));
  armed = true;
}

bool vds_armed(void) { return armed; }
void vds_disarm(void) { armed = false; }

static uint64_t ticks(uint64_t us) { return us * 33514 / 64000; }

void vds_begin(uint64_t now_us)
{
  ds = (Hgss){.job = &job, .token = 0x1f85d602u ^ (uint32_t)now_us};
  ds.last = ticks(now_us);
}

void vds_send(const uint8_t *wire, unsigned count, uint64_t now_us)
{
  if (!armed || ds.state > LINKED) return;
  uint64_t t = ticks(now_us);
  if (t < ds.last) t = ds.last;
  read_range(&ds, t, count, wire);
}

int vds_receive(uint8_t *out)
{
  if (!ds.writes) return 0;
  unsigned n = ds.size[0];
  memcpy(out, ds.wire[0], n);
  ds.writes = 0;
  return (int)n;
}

unsigned vds_result(void) { return ds.result; }
