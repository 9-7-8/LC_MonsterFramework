# Goss Eel: developer notes

The player page is [README.md](README.md); the Thunderstore page is [release/README.md](release/README.md).

A monster for Lethal Company, built on Monster Framework. A truck-length sea eel that swims through the air: it
circles high above the edge of the map, sweeps across it now and then, and hunts baboon hawks, manticoils and tulip snakes by
diving, biting and pulling back up. It leaves the crew alone unless they crowd its prey, hit it, or it has gone hungry. It
keeps clear of eyeless dogs. Forest giants pull it out of the air and eat it.

Needs Monster Framework 0.1.20 or later (flying monsters and the Custom hunt style). Every number is
a setting (BepInEx config, or LethalConfig in game): Hunting, Players, Giants, Flight, Looks, plus the framework's own
Health, Damage, SpeedMultiplier, Spawns, MaxCount, PowerLevel and SoundVolume. The host's settings decide what it does.

The code is `src/GossEel/Plugin.cs` (the monster spec and every setting) and `src/GossEel/GossEelMechanic.cs` (a
`MonsterMechanic` with the Custom hunt style: patrol, sweeps, dives, hunger, giants). It patches no game methods itself.

## Building

Same as the framework's other monsters in this repo: put the prepared model and sounds in monsters/GossEel/model/ and
run tools/build.sh there (it builds the bundle with ../../framework/tools/build_monster.sh, then the DLL); or build every
mod at once with `dotnet build MonsterMods.sln -c Release` at the repo root. The asset bundle is
named `gosseel` and holds the prefab `Monster` and the sounds `notice.ogg` and `move.ogg` (cut with
`python -I tools/cut_sounds.py --aggro <hiss.mp3> --passive <rumble.mp3>`).

## Credits

- Model: "Eel monster rigged" by KrazyKaijus (Sketchfab @pincers60), CC BY 4.0
  (https://creativecommons.org/licenses/by/4.0/), from
  https://sketchfab.com/3d-models/eel-monster-rigged-7747294b15b348cabd6f6a7c3f741f74. Changed: fewer triangles, scaled,
  packed for Unity.
- Sounds: "Steam Hissing 2" and "Engine Rumble" by DRAGON-STUDIO, Pixabay Content License (pixabay.com). Changed: trimmed,
  faded, looped, made mono and evened out in loudness.
