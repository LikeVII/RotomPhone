# summary - checklist (Pokémon summary screen)

All names: lowercase, no spaces, no accents, only letters, digits and `_`. PNG with transparent background unless stated. Size = size in the Figma frame (send at 2x if you like, I scale it).

## 1. Backgrounds behind the model (18) - 1080 x 800 px
`summary_bg_<type>.png` with type = `normal`, `fighting`, `flying`, `poison`, `ground`, `rock`, `bug`, `ghost`, `steel`, `fire`, `water`, `grass`, `electric`, `psychic`, `ice`, `dragon`, `dark`, `fairy` (the type of the Pokémon's first type).

## 2. Page background
- `summary_page_background.png` - the light blue notebook/triangle pattern of the page, 1080 px wide, seamless vertically (it repeats down the page).

## 3. Header
- `summary_star_on.png`, `summary_star_off.png` - favourite star (99 x 99)
- `summary_lang_fra.png`, `summary_lang_eng.png`, `summary_lang_jpn.png`, `summary_lang_ger.png`, `summary_lang_ita.png`, `summary_lang_spa.png`, `summary_lang_kor.png`, `summary_lang_chs.png`, `summary_lang_cht.png`, `summary_lang_unknown.png` - language labels (120 x 50; the 10 pictures of the frame "Langues")
- `summary_form_mega_on.png`, `summary_form_mega_off.png`, `summary_form_gmax_on.png`, `summary_form_gmax_off.png` - the two round buttons under the model (70 x 70, on = form known, off = greyed)
- `summary_gimmick_none.png`, `summary_gimmick_zmove.png`, `summary_gimmick_tera.png`, `summary_gimmick_dynamax.png`, `summary_gimmick_mega.png` - gimmick symbols (frame "Symbole Gimmicks", 70 x 70)

## 4. Markings, Pokérus, size
- `summary_mark_circle_on.png`, `summary_mark_circle_off.png`, same for `triangle`, `square`, `heart`, `star`, `diamond` (the 6 marking shapes, on = dark blue, off = light blue; frame "Forms")
- `summary_color_<n>.png` for n = 1 to 10 - the 10 colour boxes of the second marking row (49 x 49; frame "Marquage", send them in the order of the Figma, left to right)
- `summary_pkrs_infected.png`, `summary_pkrs_cured.png` (50 x 50), `summary_pkrs_label_sick.png`, `summary_pkrs_label_cured.png` (72 x 31) - frame "PKRS"
- `summary_size_xxl.png`, `summary_size_xxs.png` (211 x 40)

## 5. Small type icons
- `summary_typeicon_<type>.png` (60 x 60), 18 of them, frame "Icones Types", same type names as section 1
- `summary_tera_<type>.png` (60 x 60), 18 of them, frame "Icones Types Teracristalisation"
- `summary_movetype_<type>.png` (148 x 30), 18 of them, the small type label inside the move buttons (frame "Type Attaques")
- `summary_movebutton_<type>.png` (378 x 97), 18 of them, the coloured move button of each type (same frame)

## 6. Region symbols (frame "Symbols Region")
`summary_region_kanto.png`, `summary_region_johto.png`, `summary_region_hoenn.png`, `summary_region_sinnoh.png`, `summary_region_unys.png`, `summary_region_kalos.png`, `summary_region_alola.png`, `summary_region_galar.png`, `summary_region_hisui.png`, `summary_region_paldea.png`, `summary_region_go.png` (50 x 50, the 11 pictures in the frame)

## 7. Games visited stamps (frame "Stamps", 128 x 128)
The game stamps `stamp_*.png` of the Pokédex are already in the app and will be reused. Missing ones to send, with these names:
`summary_stamp_bank.png`, `summary_stamp_home.png`, `summary_stamp_go.png`, `summary_stamp_champion.png`

## 8. Map behind the trainer memo (frame "Map Description")
One map per region, 964 x 548 (or the size of your frames): `summary_map_kanto.png`, `summary_map_johto.png`, `summary_map_hoenn.png`, `summary_map_sinnoh.png`, `summary_map_unys.png`, `summary_map_kalos.png`, `summary_map_alola.png`, `summary_map_galar.png`, `summary_map_paldea.png`, `summary_map_hisui.png`, `summary_map_septentria.png`, `summary_map_myrtille.png`. Plus `summary_map_unknown.png` for a Pokémon with no known place. If your frame has a map not in this list, keep your name starting with `summary_map_` and tell me.

## 9. Trainer memo and happiness
- `summary_memo_corner_tl.png` (top-left corner bracket; I mirror it for the three others) - send `summary_memo_corner_tr.png`, `_bl`, `_br` as well if they are not mirrored copies
- `summary_egg_badge.png` - the egg badge on the right edge of the memo (286 x 162)
- `summary_happy_star_empty.png`, `summary_happy_star_full.png` - the happiness stars (frame "Etoiles")

## 10. Ribbons and marks (frame "Ribbons & Marks")
One file per ribbon / mark, 128 px square, named `summary_ribbon_<english name in lowercase with underscores>.png` (for example `summary_ribbon_hisui.png`, `summary_ribbon_partner.png`, `summary_ribbon_paldea_champion.png`, `summary_ribbon_once_in_a_lifetime.png`, `summary_ribbon_twinkling_star.png`) and `summary_mark_<name>.png` for the marks (the names in the Figma: `summary_mark_cloudy.png`, `summary_mark_lunchtime.png`, `summary_mark_rainy.png`, `summary_mark_stormy.png`, `summary_mark_snowy.png`, `summary_mark_blizzard.png`, `summary_mark_dry.png`, `summary_mark_sandstorm.png`, `summary_mark_misty.png`, `summary_mark_destiny.png`, `summary_mark_fishing.png`, `summary_mark_curry.png`, `summary_mark_uncommon.png`, `summary_mark_rare.png`, `summary_mark_rowdy.png`, `summary_mark_absent_minded.png`, `summary_mark_jittery.png`, `summary_mark_excited.png`, `summary_mark_charismatic.png`, `summary_mark_calmness.png`, `summary_mark_intense.png`, `summary_mark_zoned_out.png`, `summary_mark_joyful.png`, `summary_mark_angry.png`, `summary_mark_smiley.png`, `summary_mark_teary.png`, `summary_mark_upbeat.png`, `summary_mark_peeved.png`, `summary_mark_intellectual.png`, `summary_mark_ferocious.png`, `summary_mark_crafty.png`, `summary_mark_scowling.png`, `summary_mark_kindly.png`, `summary_mark_flustered.png`, `summary_mark_pumped_up.png`, `summary_mark_zero_energy.png`, `summary_mark_prideful.png`, `summary_mark_unsure.png`, `summary_mark_humble.png`, `summary_mark_thorny.png`, `summary_mark_vigor.png`, `summary_mark_slump.png`, `summary_mark_jumbo.png`, `summary_mark_mini.png`, `summary_mark_itemfinder.png`, `summary_mark_partner.png`, `summary_mark_gourmand.png`, `summary_mark_alpha.png`, `summary_mark_mightiest.png`, `summary_mark_titan.png`, `summary_mark_sleepy_time.png`, `summary_mark_dusk.png`, `summary_mark_dawn.png`).
The 58 older ribbons of the Figma have no layer name: name each with its English name (Bulbapedia / Serebii), same pattern, and send me the list of the names you used.

## 11. Models
For now the screen uses the HOME renders from the internet; the 3D models will replace them later.
