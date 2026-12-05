# Profile screen: assets to upload (folder `design-assets/profile`)

Frame in Figma: "Profile" (1080 wide). Names: lowercase, no accents, no spaces, PNG at the Figma size (x1 or x2, like the summary).
Everything that is only text in Figma (names, numbers, "Equipe", "Nom :") is drawn by the app, so it must NOT be inside the images unless said.

## Backgrounds and shapes
| File | What |
|---|---|
| `profile_background.png` | the whole wavy background with the tubes (frame "Background" + "Tubes"), exported full length |
| `profile_card_shape.png` | the trainer card without text and without the picture window (frame "Carte Dresseur sans text": notebook with the spiral rings, "Nom :", "Titre :", "Pokedex National :" lines and the "Equipe" bar, if the words are inside leave them) |
| `profile_trainer_default.png` | the trainer render (the 3D model picture shown in the card) |
| `profile_progress_shape.png` | the blue panel "Avancement des Pokedex" (title bar included, empty inside) |
| `profile_socle_kanto.png` `profile_socle_johto.png` `profile_socle_hoenn.png` `profile_socle_sinnoh.png` `profile_socle_unys.png` `profile_socle_kalos.png` `profile_socle_alola.png` `profile_socle_galar.png` `profile_socle_paldea.png` `profile_socle_go.png` | the ten light-blue "Socle" blocks, empty (no games, no stats, no badges) |
| `profile_stat_bar.png` | the white rounded bar that holds "Pokedex de Kanto ... 151/151" (empty), and `profile_stat_fill.png` the red line under it if it is a picture |
| `profile_badge_window.png` | the square description window that opens when a badge is tapped (the "Badge Roche / Bla bla bla" one), empty |

## Game icons (the little game boxes), all the same size
`profile_game_rouge.png` `profile_game_bleu.png` `profile_game_vert.png` `profile_game_jaune.png` `profile_game_rouge_feu.png` `profile_game_vert_feuille.png` `profile_game_letsgo_pikachu.png` `profile_game_letsgo_evoli.png`
`profile_game_or.png` `profile_game_argent.png` `profile_game_cristal.png` `profile_game_heartgold.png` `profile_game_soulsilver.png`
`profile_game_rubis.png` `profile_game_saphir.png` `profile_game_emeraude.png` `profile_game_rubis_omega.png` `profile_game_saphir_alpha.png`
`profile_game_diamant.png` `profile_game_perle.png` `profile_game_platine.png` `profile_game_diamant_etincelant.png` `profile_game_perle_scintillante.png` `profile_game_legendes_arceus.png`
`profile_game_noir.png` `profile_game_blanc.png` `profile_game_noir2.png` `profile_game_blanc2.png`
`profile_game_x.png` `profile_game_y.png` `profile_game_legendes_za.png`
`profile_game_soleil.png` `profile_game_lune.png` `profile_game_ultrasoleil.png` `profile_game_ultralune.png`
`profile_game_epee.png` `profile_game_bouclier.png` `profile_game_ecarlate.png` `profile_game_violet.png` `profile_game_go.png`

(If a name above is wrong for a game in your Figma, keep my name and tell me which layer it is.)

## Badges (one picture per badge, in colour: the app makes the grey version itself)
Number them from left to right, as in Figma: `profile_badge_kanto_1.png` ... `profile_badge_kanto_8.png`, same for `johto`, `hoenn`, `sinnoh`, `unys`, `kalos`, `alola` (the diamonds), `galar` (the coins), `paldea` (the 18 round ones).
For each badge tell me its name (for the description window) in the message, for example `kanto_1 = Badge Roche`.
Gym leader pictures from Pokemon Masters EX: `profile_leader_kanto_1.png` ... same numbering (only needed for the window).

## What I will do without pictures
Type background of the chosen team Pokemon behind the trainer, the HOME model of that Pokemon next to the trainer, the six team Pokemon icons, percentages, the Prime save logic, the grey filter on badges not obtained.
