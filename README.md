# <img src="modicon.png" alt="" width="64" height="64" align="absmiddle"> Light Info

![Light Info – title image with a lantern in a cellar](docs/card.png)

A **Vintage Story 1.22.x** mod. Client-side only, so it also works on other people's servers.

Two small tiles on screen:

![The tiles close up: a cellar, food lasts 3.7 times longer; a house, 1.3 times; a greenhouse, 0.44 times; the monster face during a temporal storm](docs/tiles.jpg)

- **Light** – the light level at your feet or at the block under the cursor. A flame on a bright tile: the light keeps monsters (drifters, bowtorns, shivers) from spawning there. A monster face on a dark tile: they can spawn. A dash when the cursor points at nothing.
  - Only light from blocks (torches, lamps…) above 7, or being on the surface by day, stops monsters. That's why the monster face can come with a high number, e.g. in a cave entrance: there is daylight, but it doesn't stop them.
  - With "Count daylight" switched off in the settings, both the number and the icon show only the light from blocks, e.g. to plan your lanterns during the day.
  - Even in daylight a monster can rarely appear right next to a rift (less than 6 blocks away).
  - When your temporal stability falls below 25%, monsters spawn in brighter places too, and the tile takes this into account: at 20% you need a light level of 9, at 15% 12, at 10% 18, and at 5% or less no light is enough. Being on the surface by day still stops them.
  - During a temporal storm monsters can appear anywhere around you, whatever the light, so the tile always shows the monster face.
  - On a server, monsters that spawn around another player depend on that player's stability, which the tile doesn't know.
- **Room** – the room you are standing in, shown only when it is closed (at most 14×14×14 blocks inside):
  - an icon as a hint: **greenhouse** (a glass roof that lets full sunlight onto more than half of the floor), **cellar** (small, mostly stone, soil or ceramic around, no windows) or **house** (any other closed room);
  - how many times longer food lasts there than in your inventory, by the game's own formula: `x3.8` is what the game shows as a spoilage rate of `0.26x` for a container (without the container's own bonus); below 1, e.g. `x0.50`, it spoils faster. It depends on the weather, too.
  - In a doorway the tile keeps showing what it showed before.

## Screenshots

A cellar: the tile says `x3.7`, the game says `0.27x` for the shelf. The same cheese stays fresh for 11.5 years on the shelf and 3.1 years in the inventory:

![A cellar with cheese on the shelves, light level 15, food lasts 3.7 times longer](docs/lightinfo_01.jpg)

The same place on a quiet day and during a temporal storm, both with "Count daylight" switched off – the light level is 10 each time, but during the storm it doesn't stop monsters:

![The garden by day with the settings window open: a flame and light level 10](docs/lightinfo_04.jpg)

![The same garden during a temporal storm: a monster face and light level 10](docs/lightinfo_05.jpg)

A house and a greenhouse:

![A room with a window, recognized as a house, food lasts 1.3 times longer](docs/lightinfo_02.jpg)

![A greenhouse with flax and vines, food lasts 0.44 times as long](docs/lightinfo_03.jpg)

## Settings

Press `Ctrl+Alt+L` (can be changed in the game's controls) to open the settings: switch the HUD or a tile on or off, choose where to measure the light and the position on screen. Every setting has a short description, and the search field looks through names and descriptions. The window can be moved and resized; it remembers both. While it is open, the tiles can also be dragged with the mouse; choosing a position from the list lays them out again.

The tiles keep out of the way of the minimap, and of [Weather & Temporal Storm Forecast](https://github.com/GreedyWolves/tempstormhud) if you also use it. With version 1.12.0 or newer of that mod, both share one settings window. Each has its own group of pages in the menu – click the name of a mod to fold or unfold it – and its own hotkey, which opens the window on its pages. Neither mod needs the other.

## Building

`dotnet build` compiles the mod against the game's libraries (environment variable `VINTAGE_STORY` = the game folder) and packages `bin/release/lightinfo_<version>.zip`. With `-p:Deploy=true` it also copies the zip to the game's `Mods` folder.

`src/lib` is a copy of [ModUi](https://github.com/GreedyWolves/modui), the settings window library shared by the GreedyWolves mods; `dotnet build` warns when it differs from the original, if that is in `../modui`.

## License

[MIT](LICENSE)
