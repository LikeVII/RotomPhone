# Design assets (drop zone)

Drag and drop the exported design files here. Claude reads them from this folder and places them in the app.

## How to upload (GitHub website)
1. Open the folder of the screen (for example `home`).
2. Click **Add file** -> **Upload files**.
3. Drag the files (up to 100 per upload) or a `.zip` of them into the page.
4. At the bottom, choose **Commit directly to the main branch** and click **Commit changes**.
5. Tell Claude in the chat which screen you uploaded and mention anything that is not in the checklist.

This repository is public: anything uploaded here can be seen by anyone.

## Naming rules
- Lowercase, no spaces, no accents, only letters, digits and `_`.
- Pattern: `<screen-or-part>_<element>_<state>.<ext>`, for example `rotom_menu_eyes_closed.png`.
- Images: PNG at 2x for pictures, SVG for simple shapes and icons.
- Videos: MP4, no sound, looping seamlessly.
- If a Figma layer name does not match a name in a checklist, keep the checklist name and note the Figma layer in your message.

## Folders
- `home/` Home screen
- `menu/` the open menus (one set per screen)
- `pokemon/` Pokémon screen (boxes)
- `pokedex/` Pokédex screen
- `summary/` Pokémon summary screen
- `profile/` Trainer profile screen
- `shared/` parts used by several screens (top tab bar, Rotom button, fonts)
- `emotions/` emotion bubbles

Files that are already in the app (type icons, the first Rotom parts, floor, badges, game logos, trainer images, intro) do not need to be uploaded again unless you changed them.
