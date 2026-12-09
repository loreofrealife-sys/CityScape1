Cityscape (Unity) - starter world

1. Open this folder as a project in Unity Hub (Add > Add project from disk), with Unity 6000.6.12f1.
2. The first time it opens, it builds the whole world. This takes a few minutes; a progress bar shows.
   It is saved as Assets/Cityscape/Scenes/Terrain.unity. Open that scene if it does not open by itself.
3. Press Play and fly around:
     W A S D / arrows  move          Q / E  rotate
     Mouse wheel       zoom           Right mouse drag  orbit and tilt
     Left mouse drag   move the map   Shift  faster
   Esc                open the in-game menu (Resume / Options / Main menu / Quit)
   The camera stays inside the playable map and cannot go above 1500 m.

The playable map (14 km x 14 km, object "Terrain") copies the Colorado Front Range: plains in the east,
foothills and hogback ridges, high ridged mountains in the west. Two rivers run out of the mountains and
end in a lake in the south-east corner (the rivers widen into wide, irregular mouths where they meet it). The lake is inspired by Lake Ohrid, with a mountain range on its
far shore; a quarter of it lies inside the map. Around the map is "Outer land": sea to the north, mountains
to the west, lower mountains east and south, with fog hiding the far edge.

MENU: the first time the project opens it also creates Assets/Cityscape/Scenes/MainMenu.unity and adds both scenes to
Build Settings. Pressing Play in the editor then starts at the main menu (turn off: Cityscape > Play Starts At Main Menu).
Options has the map drag sensitivity (default 3.0x, saved between sessions); it is also in the Esc menu in game.

Water is placeholder (flat shapes). Ground textures are placeholders.

If you open this over an older version, use the menu Cityscape > Regenerate Starter Terrain
(it replaces your sculpting). If generating is too slow or uses too much memory, open
Assets/Cityscape/Editor/CityscapeTerrainGenerator.cs and change PlayableResolution from 4097 to 2049.

Uses the built-in render pipeline. For URP, copy the Assets/Cityscape folder into a "Universal 3D" project.
