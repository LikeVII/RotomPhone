# pokedex - Pokédex part (all the screens of the Bible "Pokédex" block)

Put the files in this folder (`design-assets/pokedex/`). Use only lowercase letters, digits and `_`, no accent, no space.
Sizes are the Figma sizes (2x files are fine, just say so). Plain shapes (cards, pills, bars, circles, lists) are drawn
by the app from the Figma measures, so they are NOT in this list unless you want a picture instead (marked "option").

## 1. Pokédex screen (grid, 4 per row)
- `pokedex_grid_background.png` - 1080 x 2400, the red background with the Poké Ball pattern (grid screen and "Pokédex par jeu").
- `menu_pokedex_rechercher.png`, `menu_pokedex_trier.png`, `menu_pokedex_autres.png`, `menu_pokedex_par_jeu.png` - the 4 ROUND BUTTONS of the Rotom circular menu on the Pokédex screen (not the screens), 280 x 280 like the other menu buttons.
- option: `pokedex_card.png` (the red/pink card with its white square) if you do not want it drawn by the app.

## 2. Pattern background (menus, detail page, comparison, other Pokédex)
- `pokedex_pattern_background.png` - 1080 x 2400, the pink/red DIAMOND pattern used by the screens inside the Pokédex part (menus, comparison, other Pokédex). If the Pokémon page has a taller one, `pokedex_pattern_detail.png`.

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

## 4. Game stamps (the small square game logos)
In Figma they are the layers called "<Game> Stamps" (the grey game picker of the Pokémon page, the Pokédex buttons, the title of a game Pokédex...).
Export each one ONCE, 128 x 128, and name it from the Figma layer name, lowercase, no accent: `stamp_<name>.png`. The app resizes it everywhere.
The names found in the Bible: rouge, bleu, jaune, rouge_feu, vert_feuille, or, argent, cristal, hg, ss, rubis, saphir, emeraude,
diamant, perle, diamant_etincelant, perle_scintillante, noir, blanc, x, y, ro, sa, soleil, lune, us, ul, letsgo_pikachu, letsgo_evoli,
epee, bouclier, legends_arceus, ecarlate, violet, legends_za, go.
(If a game Pokédex needs a stamp that is not in this list, for example Platine, tell me.)

## 5. Other screens
- Pokédex by game: `icon_switch_dex.png` (the round button at the top right).
- Comparison: `icon_man_140.png` (the 1.40 m reference silhouette), `icon_height_marker.png`.
- Moves / abilities lists: `move_category_physical.png`, `move_category_special.png`, `move_category_status.png`,
  `icon_move_row.png`, `icon_ability_row.png` (the pink icons at the start of a row), `icon_eye.png` (the blue button at the end of a row).
- Search panel: `icon_funnel.png`, `icon_close_red.png`.
- Sort panel: one icon per sort criterion if there are any (`sort_<name>.png`).

## 6. Animated backgrounds
Export each animated background as a Rive file (`.riv`), like the Home background: `pokedex_grid_background.riv`,
`pokedex_pattern_background.riv`. A still `.png` of each is still needed as a fallback.
