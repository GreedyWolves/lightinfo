# Light Info

A **Vintage Story 1.22.x** mod. Client-side only, so it also works on other people's servers.

Two small tiles on screen:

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

## Settings

Press `Ctrl+Alt+L` (can be changed in the game's controls) to open the settings: switch the HUD or a tile on or off, choose where to measure the light and the position on screen. While the window is open, the tiles can also be dragged with the mouse; choosing a position from the list lays them out again.

The tiles keep out of the way of the minimap, and of [Weather & Temporal Storm Forecast](https://github.com/GreedyWolves/tempstormhud) if you also use it.

## Building

`dotnet build` compiles the mod against the game's libraries (environment variable `VINTAGE_STORY` = the game folder) and packages `bin/release/lightinfo_<version>.zip`. With `-p:Deploy=true` it also copies the zip to the game's `Mods` folder.

## License

[MIT](LICENSE)
