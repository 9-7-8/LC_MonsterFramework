# Goss Eel

A monster for Lethal Company, built on Monster Framework. A truck-length sea eel that swims through the air: it
circles high above the edge of the map, sweeps across it now and then, and hunts baboon hawks, manticoils and tulip snakes by
diving, biting and pulling back up. It leaves the crew alone unless they crowd its prey, hit it, or it has gone hungry. It
keeps clear of eyeless dogs. Forest giants pull it out of the air and eat it.

Needs Monster Framework with the flight and hunting additions (the "Flying monsters, Custom hunt style" framework commit, branch goss-eel-handoff). Every number is
a setting (BepInEx config, or LethalConfig in game): Hunting, Players, Giants, Flight, Looks, plus the framework's own
Health, Damage, SpeedMultiplier, Spawns, MaxCount, PowerLevel and SoundVolume. The host's settings decide what it does.
How it behaves and why: research/DESIGN.md.

## Building

Same as the framework's other monsters: scaffold with tools/new_monster.py, replace src/GossEel/Plugin.cs and
GossEelMechanic.cs with these, put the prepared model and sounds in model/, and run tools/build.sh. The asset bundle is
named `gosseel` and holds the prefab `Monster` and the sounds `notice.ogg` and `move.ogg` (cut with
`python -I tools/cut_sounds.py --aggro <hiss.mp3> --passive <rumble.mp3>`).

## Credits

- Model: "Eel monster rigged" by KrazyKaijus (Sketchfab @pincers60), CC BY 4.0
  (https://creativecommons.org/licenses/by/4.0/), from
  https://sketchfab.com/3d-models/eel-monster-rigged-7747294b15b348cabd6f6a7c3f741f74. Changed: fewer triangles, scaled,
  packed for Unity.
- Sounds: "Steam Hissing 2" and "Engine Rumble" by DRAGON-STUDIO, Pixabay Content License (pixabay.com). Changed: trimmed,
  faded, looped, made mono and evened out in loudness.
