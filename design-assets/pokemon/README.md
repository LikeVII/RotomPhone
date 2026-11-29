# pokemon - Pokémon screen (boxes)

Files used by the app (already copied into the app, converted to WebP to keep the APK small):

- `box_001.png` ... `box_253.png` - the box models, 1057 x 1009 (the box + a 10 px margin). Numbers still missing:
  115-123, 125-134, 136-145, 147-156, 158-167, 169-172 (the app only uses the models that exist).
- `glyph_lower_a.png`..., `glyph_upper_A.png`..., `glyph_digit_0.png`... - the letters used to write the box names.
  Accents: `glyph_lower_è.png`, `glyph_lower_é.png`, `glyph_lower_î.png`, `glyph_upper_É.png` (renamed in the app to egrave / eacute / icirc / Eacute).
  Still missing: space, hyphen (-), apostrophe ('), full stop, and the other accents (ê ë à â ô û ç ï ü ...).
  Until they exist, a space is a gap, an accented letter uses its plain letter, and the other signs use the app font.
- `pokemon_background.png` - 1080 x 2400, still green background.
- `menu_pokemon_recherche.png`, `menu_pokemon_boites.png`, `menu_pokemon_ajouter.png` - 280 x 280 menu buttons.
