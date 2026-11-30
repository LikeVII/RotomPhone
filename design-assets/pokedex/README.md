# pokedex - Pokédex part (all the screens of the Bible "Pokédex" block)

Put the files in this folder (`design-assets/pokedex/`). Use only lowercase letters, digits and `_`, no accent, no space.
Sizes are the Figma sizes (2x files are fine, just say so). Plain shapes (cards, pills, bars, circles, lists) are drawn
by the app from the Figma measures, so they are NOT in this list unless you want a picture instead (marked "option").

## 1. Pokédex screen (grid, 4 per row)
- `pokedex_background.png` - 1080 x 2400, the red background with the big Poké Balls.
- `menu_pokedex_rechercher.png`, `menu_pokedex_trier.png`, `menu_pokedex_autres.png`, `menu_pokedex_par_jeu.png` - 280 x 280 menu buttons.
- option: `pokedex_card.png` (the red/pink card with its white square) if you do not want it drawn by the app.

## 2. Pattern background (menus, detail page, comparison, other Pokédex)
- `pokedex_pattern_background.png` - 1080 x 2400, the pink/red diamond pattern. If the detail page uses another one (taller), `pokedex_pattern_detail.png`.

## 3. Pokémon Pokédex page
- `icon_shiny_off.png`, `icon_shiny_on.png` - the star button (grey / cyan), 80 x 80.
- `icon_model_3d.png` - the 3D model button (top right of the picture).
- `arrow_left.png`, `arrow_right.png` - the form arrows (64 x 64).
- `icon_language_swap.png`, `icon_game_swap.png` - the two round buttons under the description.
- `icon_height.png`, `icon_weight.png`, `icon_location.png`, `icon_moves.png` - pencil / scale / pin / moves icons.
- `evo_arrow_right.png`, `evo_arrow_down.png`, `evo_arrow_corner.png` - the dotted evolution arrows.
- `type_pill_<type>.png` x 18 (235 x 47, the coloured name pill: Feu, Eau...) with the English type name:
  normal fighting flying poison ground rock bug ghost steel fire water grass electric psychic ice dragon dark fairy.
  (The round type icons already exist: `home_type_<type>.png`.)
- The gender symbols already exist (`icon_gender_male.png`, `icon_gender_female.png`); send `icon_gender_male_big.png` / `_female_big` only if the big ones are different.
- `game_icon_<name>.png` - the little game logos of the grey game picker (see the list in section 6).

## 4. Pokédex by game
- `dex_logo_<name>.png` for each Pokédex button (list in section 6) and the two small icons shown in the title pill (version logos).
- `icon_switch_dex.png` - the round button at the top right.
- `icon_dex_close.png` - the small return arrow of the Rotom exit button, if it is not the usual `menu_close_button`.

## 5. Other screens
- Comparison: `icon_man_140.png` (the 1.40 m reference silhouette), `icon_height_marker.png`.
- Moves / abilities lists: `move_category_physical.png`, `move_category_special.png`, `move_category_status.png` (165 x 79 or the small ones),
  `icon_move_row.png`, `icon_ability_row.png` (the pink icons at the start of a row), `icon_eye.png` (the blue button at the end of a row).
- Search panel: `icon_funnel.png`, `icon_close_red.png`.
- Sort panel: one icon per sort criterion if there are any (`sort_<name>.png`).

## 6. Names
Pokédex of the games (25): kanto_original, kanto_remake, kanto_letsgo, johto_original, johto_remake, hoenn_original, hoenn_remake,
sinnoh_original, sinnoh_platine, sinnoh_remake, unys, unys_2, kalos, alola, alola_ultra, illumis, galar, isolarmure, couronneige,
hisui, paldea, septentria, myrtille, extra_dex, go.
Game icons (17 in the grey picker): tell me their names or send them as `game_icon_01.png` ... `game_icon_17.png` in the order of the picker.
