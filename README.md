# Unrendered: The Scourge

A survival-horror RPG made in Godot 4.7 with C#. It takes place in two first-person worlds:

- **The Waking world** is a 2D point-and-click. You explore, gather, craft and fight across 59 screens in
  three chapters.
- **The Dream** is a low-resolution 3D world that you walk through. Cutting a creature's anchor in the Dream
  weakens its body in the Waking world.

**Status:** work in progress. The full map, 33 fights, 20 recipes and 15 repairs are in the game, drawn with
placeholder art. The 14 Dream pockets don't have their 3D scenes yet, so clicking an entrance gives you the
reward directly. A reference pocket shows the 3D Dream working.

## Running it

You need the .NET version of Godot 4.7.1 and the .NET 8 SDK. In the commands below, `godot` is your Godot
executable.

```sh
dotnet build
godot --path .                                  # play
godot --headless --path . -- --verify-slice     # run the tests (exit code 0 means they passed)
godot --headless --path . -- --verify-content   # compare the authored content with the plan
godot --path . -- --shots                       # save screenshots to .shots/
godot --path . scenes/dream/DreamProbe.tscn     # tune the look of the 3D Dream
```

## Controls

| Key | Action |
|---|---|
| Left click | Interact, or select an item in the satchel |
| `I` | Satchel |
| `C` | Camp menu: travel back to a camp you have visited |
| `Esc` | Close the open panel |
| `F5` / `F9` | Save / load |

In the Dream:

| Key | Action |
|---|---|
| `WASD`, mouse | Walk and look. Click to capture the mouse, `Esc` to release it |
| `Shift` | Sprint |
| `Q` | Suppress: put your light out and hide |
| `Space` | Float |
| `E` | Flare: throw your light further |

Debug keys:

| Key | Action |
|---|---|
| `F1` | Cycle the state of every creature on the screen |
| `F2` | Take 15 damage |
| `F3` | Debug panel and hotspot outlines |
| `F6` | Learn every recipe |
| `F10` | Enter or leave the reference Dream pocket |
| `F11` | Learn the Dream verbs |
| `B` | Light up the whole pocket |

## Systems

- **Fights** are turn-based and one-on-one. Every creature is weak to one of four damage types and resists
  another. You can rig two traps before a fight, every action costs a turn, and fleeing always works but
  costs you one hit.
- **Two pools.** Vitality is the body and is only lost in fights. Resolve is the nerve: Dream abilities
  spend it, and bosses and Dream creatures drain it.
- **Crafting** needs materials, a known recipe and the right station. Some tools open new parts of the map.
- **Creatures don't respawn.** Purify the creatures on a screen, mend what is broken there, and its colour
  comes back.
- **Camps** refill both pools, and are where you wake up after a collapse.

## How it's built

- **Content is data.** Rooms, creatures, items, recipes and pockets are `.tres` files in `data/`. One scene,
  `RoomView`, draws every screen, so a new location needs no new scene and no code.
- **Managers own the state.** Views listen to `EventBus`, so one change updates the backdrop, the creatures
  and the HUD together.
- **Art is optional.** When a texture is missing, the game draws a procedural stand-in.
- **The tests play the game.** `--verify-slice` runs about 1,200 checks without a window. They cover the
  rules, saving, the UI and the content itself: every door leads somewhere, every item can be obtained, and
  the first fight can be won with the starting kit.

```
src/
  Core/       entry point, config, enums, signals, flag names
  Managers/   game state and rules
  Data/       resource types used by the files in data/
  World/      drawing rooms, hotspots, placeholder art, loading Dream scenes
  Dream/      first-person walker, Dream creatures, lights, pocket building blocks
  UI/         HUD and panels
  Save/       JSON save and load
  Tools/      tests, content report, screenshots
data/         rooms, entities, items, recipes, pockets, Dream creatures
scenes/       boot, main, room view, panels, Dream scenes and shaders
```
