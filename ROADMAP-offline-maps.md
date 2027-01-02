# Offline maps site — roadmap (set by the owner, 2026-12-27)

State: the whole pokemaps.net site runs inside the app (Cartes button → `OfflineSitePage`, web view answered from `AppData/site`,
missing files are taken once from the live site and kept). Working as intended; offline behaviour still to be verified.

Rules: user-facing text in French; keep the user's effort low (no repeated exe downloads, no repeated back-and-forth).
Nothing from the site (tiles, sprites, pages, data) goes into this public repo.

## Next steps, in order
1. **Translation** of the site part into French: Pokémon names, locations, objects, texts, UI. (First check whether the site has a
   French version of its own; otherwise inject names_fr.json-style data / a small script.)
2. **Decide what to keep / remove** among the site's features (hide first, delete only when safe).
3. **Restyle** the screen to match the rest of the app (the old native map design is dropped; the site is adapted).
4. **Independence from the site**: no connection needed, even if the site closes. Includes an app-side backup/export of `AppData/site`
   and a switch to turn the live fill off, to prove nothing is still fetched.
5. **Make it lighter**: only keep what is used (og/ and search-preview/ share images are already excluded from the zips).

## Safe vs risky
- Safe: hiding things with injected CSS/JS, French texts injected at page start, restyling with CSS, dropping unreferenced files,
  recompressing pictures, choosing which map packs to import.
- Risky: editing minified scripts by hand, renaming/removing files the code names (breaks only when that screen is opened),
  changing paths or hashes, taking a newer version of the site (mixes versions).

## Done so far (2027-01-01)
- Kanto gen 1 French texts: our own table `src/PKForge.App/Resources/Raw/fr-gen1.json` (English text -> French), written into the
  copy's `fr-*.js` term lists by `OfflineSite.ApplyFrenchPatch()` each time the maps open (safe to repeat; add more rows to extend).

## Added 2027-01-02 (test run: hide first, delete later)
- Screen opens straight on a map (Kanto gen 1 first, then the last map seen). Everything hidden lives in `OfflineTweaks`
  (`HiddenSections`, `Rules`) and is undone by the "Affichage simplifié" switch. At the end: delete what was hidden.
- Hidden so far: Accueil, Blog, Presse, Aide, Actualités, Nuzlocke Émeraude, Vents et vagues, audits internes.
- To do: **Natures as its own screen**; **Outils as their own screens** (stat calculator, abbreviations, silhouettes, trade codes...);
  **ball guide checked against the user's image** (image wins over the site's data); decide on reusing the site's Pokédex data
  (stats per generation, EV yield, evolution conditions, type matchups) in the app's own Pokédex.
