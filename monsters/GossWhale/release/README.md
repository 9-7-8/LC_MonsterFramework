# Goss Whale

**A huge, glowing whale that drifts through the sky over the moons. Leave it alone, and it leaves you alone.**

A new outside monster for Lethal Company, built on
[Monster Framework](https://github.com/9-7-8/LC_MonsterFramework/tree/main/framework). The Goss Whale floats over the
moons, as long as your ship, its markings slowly shifting through every colour. Every so often it sinks down and rests
on the ground for a while, then rises and swims on.

It doesn't hunt, and nothing hunts it. But hit it, blow it up, or lure an Old Bird into shooting it, and it remembers
who did it.

## What you get

- **A calm giant overhead** on every outside moon, instead of one more thing that kills you on sight.
- **It fights back, fairly.** It follows whoever hurt it, slower than you walk, comes down out of the sky at them and
  hits about as hard as a Thumper (40 damage). Only that player is in danger. It calms down about 20 seconds after it
  loses sight of them.
- **Old Birds against the whale.** Their missiles explode on it, and it goes after the Old Bird that fired.
- **Glows in shifting colours**, faster and pulsing when it is angry, and lights the ground under it.
- **Sings while it drifts**, and calls out when it turns on someone.
- **Hard to kill:** 40 shovel hits.
- **One at a time**, and it adds nothing to a moon's monster budget.

## What it needs

- Lethal Company v81, BepInEx 5, LethalLib and Monster Framework 0.1.16 or later. **Every player needs them.**
- Works with LethalConfig (settings in game), Coroner and Extermination Crew through Monster Framework.

## Settings

In `nine78.gosswhale.cfg`, or in LethalConfig's menu in game. The host's settings count. In five groups:

- `Size`: `ShipLengths` (default 1: as long as the ship) or a length in metres.
- `Flight`: how high it floats (`CruiseHeight`, default 14 m) and how fast it climbs and dives.
- `Resting`: how often it comes down to rest and for how long.
- `Temper`: how long it stays angry (`GrudgeSeconds`, default 20), how it treats blasts and Old Bird missiles
  (`CatchMissiles`, default on).
- `Looks`: glow strength, colour cycle, its light, how much it waves as it swims.

Monster Framework adds on/off, health, damage, speed, spawns, glow mode and volume.

## Install

With a mod manager, or unzip the release into the game folder, next to Monster Framework.

## Known limits

Old Birds can't die, so an angry whale bonks one until it calms down.

## Testing

Tested by us in solo runs and with two copies of the game over LAN: size, flight, glow, anger at the right player,
blasts and Old Birds. Not yet tested: a real Old Bird missile flying into it, the sounds by ear, and a second player.

## Credits and licences

- Model: "Whale" by chakib2456 (https://sketchfab.com/3d-models/whale-93f64a510ae54502ac1a512874a62ebe), licensed under
  CC BY 4.0 (https://creativecommons.org/licenses/by/4.0/). Changes: the mirrored, subdivided body made into one mesh,
  the glow organ simplified, the head bone renamed, the skin's glow baked into a mask, recoloured and animated in the game.
- Sounds: "Haunting Whale Song" and "Creepy Whale Song SFX" by DRAGON-STUDIO, and "WHALE sound effect - no copyright" by
  RibhavAgrawal, from Pixabay (https://pixabay.com/sound-effects/), under the Pixabay Content License (free to use in a
  game; the sounds can't be sold or shared on their own). Cut, faded and evened out in loudness.

Code: GPL-3.0 ([LICENSE](https://github.com/9-7-8/LC_MonsterFramework/blob/main/monsters/GossWhale/LICENSE)). The model
keeps its own CC BY 4.0 licence.

Developer notes: [DEVELOPERS.md](https://github.com/9-7-8/LC_MonsterFramework/blob/main/monsters/GossWhale/DEVELOPERS.md).
