# Assets de l'écran Cartes / Localisation

Dépose tes fichiers ici (PNG transparent de préférence, SVG accepté). Si un fichier manque, l'appli dessine une version provisoire.
Format de nom : minuscules, sans accent, mots séparés par `_`.

## Boutons et interface
- `btn_aide.png` — bouton « ? » (légende)
- `btn_recherche.png` — bouton loupe
- `btn_precedent.png`, `btn_suivant.png` — flèches lieu précédent / suivant
- `btn_pokemon_precedent.png`, `btn_pokemon_suivant.png` — flèches du sélecteur de Pokémon (bas gauche)
- `btn_fermer.png` — bouton rond Rotom (Quitter), bas centre
- `btn_zoom_pokemon.png`, `btn_zoom_arriere.png` — bouton de zoom (les deux états)
- `btn_actualiser.png` — bouton en haut (choix de jeu / carte)
- `boussole.png` — boussole (aiguille nord), `boussole_verrou.png`, `boussole_libre.png` (rotation déverrouillée / verrouillée)
- `bandeau_indisponible.png` — bandeau jaune « Indisponible » (optionnel)

## Jeux
- `jeu_soleil.png`, `jeu_lune.png`, `jeu_ultra_soleil.png`, `jeu_ultra_lune.png` — icônes de version (barre du haut)

## Repères sur la carte
- `repere_generique.png` — repère d'un lieu de rencontre (depuis le bouton Cartes)
- `repere_ville.png`, `repere_grotte.png`, `repere_route.png`, `repere_ruines.png` — repères optionnels par type de lieu

## Tableau des rencontres (nom de fichier = type de méthode)
- `methode_hautes_herbes.png`, `methode_surf.png`, `methode_canne.png`, `methode_grotte.png`, `methode_bulles.png`,
  `methode_cadeau.png`, `methode_statique.png`, `methode_echange.png`, `methode_baies.png`, `methode_scan.png`
- `icone_intrusion.png` — icône « Intrusion » / appel à l'aide (SOS)
- `icone_jour.png` (soleil), `icone_nuit.png` (lune), `icone_meteo_*.png` (plus tard : pluie, neige, brouillard…)

## Légende (« ? »)
- Une icône par élément spécifique au jeu : `legende_*.png`

Tu peux aussi laisser des maquettes dans `design/maps/maquettes/`.

## Tailles (en pixels, d'après le Figma « Maps », écran de 1080 × 2452)
| Fichier | Taille |
|---|---|
| `jeu_*.png` (icônes de version, barre du haut) | 64 × 64 |
| `btn_actualiser.png` | 70 × 70 |
| `btn_precedent.png`, `btn_suivant.png` | 74 × 74 |
| `btn_pokemon_precedent.png`, `btn_pokemon_suivant.png` | 89 × 89 |
| `btn_fermer.png` | 140 × 157 |
| `btn_zoom_pokemon.png`, `btn_zoom_arriere.png` | 118 × 118 |
| `btn_aide.png` (onglet gauche) | 115 × 155 |
| `btn_recherche.png` (onglet droit) | 136 × 159 |
| `bandeau_indisponible.png` | 863 × 112 |
| `bouton_switch.png` (fond du sélecteur de Pokémon) | 296 × 120 |
| `methode_*.png` (icône de la bande verte) | 69 × 50 |
| `icone_intrusion.png` | 44 × 44 |

Les fichiers de ce dossier sont ajoutés à l'appli automatiquement : dès qu'un `.png` du bon nom est là, il remplace le dessin provisoire.
