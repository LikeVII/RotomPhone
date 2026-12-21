"""Builds the encounter database of one game group from the PokeAPI CSV files.
Usage: build_encounters.py <pokeapi csv dir> <out.json> <version id>[,<version id>...] <group name>
Output (compact): species and forms use the game numbering of the app (form 0 = base, Alola = 1 ...)."""
import csv, json, sys, collections

src, out, versions, group = sys.argv[1].rstrip('/') + '/', sys.argv[2], sys.argv[3].split(','), sys.argv[4]


def rows(name):
    return list(csv.DictReader(open(src + name, encoding='utf-8')))


FR = '5'
version_ident = {r['id']: r['identifier'] for r in rows('versions.csv')}
loc = {r['id']: r for r in rows('locations.csv')}
loc_fr = {r['location_id']: r['name'] for r in rows('location_names.csv') if r['local_language_id'] == FR}
areas = {r['id']: r for r in rows('location_areas.csv')}
area_fr = {r['location_area_id']: r['name'] for r in rows('location_area_prose.csv') if r['local_language_id'] == FR}
methods = {r['id']: r['identifier'] for r in rows('encounter_methods.csv')}
slots = {r['id']: r for r in rows('encounter_slots.csv')}
cond_values = {r['id']: r['identifier'] for r in rows('encounter_condition_values.csv')}
pokemon = {r['id']: r for r in rows('pokemon.csv')}
forms = {'alola': 1, 'galar': 2, 'hisui': 3, 'paldea': 1, 'midnight': 1, 'dusk': 2}

enc = [r for r in rows('encounters.csv') if r['version_id'] in versions]
by_id = {r['id']: r for r in enc}
conditions = collections.defaultdict(list)
for r in rows('encounter_condition_value_map.csv'):
    if r['encounter_id'] in by_id:
        conditions[r['encounter_id']].append(cond_values[r['encounter_condition_value_id']])


def species_form(pokemon_id):
    p = pokemon[pokemon_id]
    ident = p['identifier']
    tail = ident.rsplit('-', 1)[-1]
    return int(p['species_id']), forms.get(tail, 0) if p['is_default'] == '0' else 0


location_ids = sorted({areas[r['location_area_id']]['location_id'] for r in enc}, key=int)
location_index = {lid: i for i, lid in enumerate(location_ids)}
area_ids = sorted({r['location_area_id'] for r in enc}, key=int)
area_index = {aid: i for i, aid in enumerate(area_ids)}
method_names = sorted({methods[slots[r['encounter_slot_id']]['encounter_method_id']] for r in enc})
cond_names = sorted({c for v in conditions.values() for c in v})
ver_order = versions

data = {
    'group': group,
    'versions': [version_ident[v] for v in ver_order],
    'locations': [{'id': loc[l]['identifier'], 'name': loc_fr.get(l, loc[l]['identifier'])} for l in location_ids],
    'areas': [{'location': location_index[areas[a]['location_id']], 'id': areas[a]['identifier'], 'name': area_fr.get(a, '')} for a in area_ids],
    'methods': method_names,
    'conditions': cond_names,
    # [version, area, species, form, method, min level, max level, rate, conditions]
    'encounters': [],
}
merged = collections.OrderedDict()
for r in sorted(enc, key=lambda r: (int(r['location_area_id']), int(r['version_id']), int(r['encounter_slot_id']), int(r['pokemon_id']))):
    slot = slots[r['encounter_slot_id']]
    sp, form = species_form(r['pokemon_id'])
    conds = sorted(cond_names.index(c) for c in conditions[r['id']])
    key = (ver_order.index(r['version_id']), area_index[r['location_area_id']], sp, form, method_names.index(methods[slot['encounter_method_id']]),
           int(r['min_level']), int(r['max_level']), tuple(conds))
    merged[key] = merged.get(key, 0) + int(slot['rarity'])  # the same Pokémon on several slots adds up
for key, rate in merged.items():
    data['encounters'].append([*key[:7], rate, list(key[7])])
json.dump(data, open(out, 'w', encoding='utf-8'), ensure_ascii=False, separators=(',', ':'))
print(group, len(data['locations']), 'locations', len(data['areas']), 'areas', len(data['encounters']), 'encounters')
