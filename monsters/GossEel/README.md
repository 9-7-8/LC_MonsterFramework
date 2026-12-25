# Goss Eel

**A truck-length eel that swims through the air over the moons. It is hunting, but mostly not for you.**

A new outside monster for Lethal Company, built on
[Monster Framework](https://github.com/9-7-8/LC_MonsterFramework/tree/main/framework). The Goss Eel circles high above
the edge of the map, sweeps across it now and then, and dives on baboon hawks, manticoils and tulip snakes. It leaves
the crew alone unless they give it a reason.

## What you get

- **A hunter overhead.** It dives on its prey, bites and pulls back up, then hangs over its kill to feed.
- **It leaves the crew alone**, unless you crowd its prey or its kill, hit it, or it has gone hungry. A hungry eel
  attacks any player it sees outside. It never goes after a player inside the ship.
- **A bite hurts:** 30 damage, almost a third of your health. A sprinting player can't outrun a dive.
- **It can be killed:** five shovel hits, if you can reach it.
- **It has enemies too.** It keeps clear of eyeless dogs, Old Birds and earth leviathans. Forest giants pull it out
  of the air and eat it.
- **One per moon**, on every moon, about 6 m long. Heard from far off.

## What it needs

- Lethal Company v81, BepInEx 5, LethalLib and Monster Framework 0.1.20 or later. **Every player needs them.**
- Works with LethalConfig (settings in game), Coroner and Extermination Crew through Monster Framework.

## Settings

In the BepInEx config file, or in LethalConfig's menu in game. The host's settings decide what it does. Every number
is a setting, in five groups:

- `Hunting`: what it hunts (`PrimaryPrey`, `OtherPrey`), what it avoids (`Avoid`), how far it sees, how hard it bites.
- `Players`: how close is too close to its prey (`GuardRange`, default 8 m), how long it holds a grudge, how long
  until it goes hungry (`HungerTime`, default 120 s), and `LeaveShipAlone` (default on).
- `Giants`: whether forest giants hunt and grab it.
- `Flight`: how high and how far out it circles, and how often it sweeps across the map.
- `Looks`: how much its body waves.

Monster Framework adds on/off, health, damage, speed, spawns, how many at once and volume.

## Install

With a mod manager, or unzip the release into the game folder, next to Monster Framework.

## Known limits

It has two sounds so far: a hiss when it turns on something and a rumble as it moves.

## Testing

It passed most of Monster Framework's self-test in one solo run (two picture checks failed). Its flight and hunting
have not been tested in the game yet, and it has not been played with a second player.

## Credits and licences

- Model: "Eel monster rigged" by KrazyKaijus (Sketchfab @pincers60), CC BY 4.0
  (https://creativecommons.org/licenses/by/4.0/), from
  https://sketchfab.com/3d-models/eel-monster-rigged-7747294b15b348cabd6f6a7c3f741f74. Changed: fewer triangles, scaled,
  packed for Unity.
- Sounds: "Steam Hissing 2" and "Engine Rumble" by DRAGON-STUDIO, Pixabay Content License (pixabay.com). Changed: trimmed,
  faded, looped, made mono and evened out in loudness.

Code: GPL-3.0 ([LICENSE](https://github.com/9-7-8/LC_MonsterFramework/blob/main/monsters/GossEel/LICENSE)). The model keeps
its own CC BY 4.0 licence.

Developer notes: [DEVELOPERS.md](https://github.com/9-7-8/LC_MonsterFramework/blob/main/monsters/GossEel/DEVELOPERS.md).
