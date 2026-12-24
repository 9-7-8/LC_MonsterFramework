# Monster Framework and its monsters

Lethal Company (v81) monster mods in one repo: the framework, and every monster built on it, each in its own folder.

| Folder | Mod | What it is |
|---|---|---|
| [framework/](framework/) | Monster Framework | The base: builds the game monster from a rigged model, moves it without animations, shared health and damage, settings, Coroner and Extermination Crew support. Adds no monsters on its own. |
| [monsters/GossEel/](monsters/GossEel/) | Goss Eel | A truck-length eel that swims through the air and hunts other monsters. |
| [monsters/GossWhale/](monsters/GossWhale/) | Goss Whale | A huge glowing whale that drifts over the moons and fights back only against whoever hurts it. |
| [monsters/ViroxDrone/](monsters/ViroxDrone/) | Virox Drone | A weak glowing drone that turns bodies into more drones. |

Each mod keeps its own version, CHANGELOG (`release/CHANGELOG.md`), README and release script (`tools/package_release.py`).
The Goss Eel, Goss Whale and Virox Drone came from their own repos (LC_GossEel, LC_GossWhale, LC_ViroxDrone) with their
history; those repos are archived.

## Releases

One tag per mod release, each with that mod's Thunderstore-format zip:

| Mod | Tag | Zip |
|---|---|---|
| Monster Framework | `v0.1.20` (plain `v` tags, as before the move) | `Monster_Framework-0.1.20.zip` |
| Goss Eel | `Goss_Eel-v0.1.1` | `Goss_Eel-0.1.1.zip` |
| Goss Whale | `Goss_Whale-v0.1.7` | `Goss_Whale-0.1.7.zip` |
| Virox Drone | `Virox_Drone-v0.1.10` | `Virox_Drone-0.1.10.zip` |

A pack names a release as `9-7-8/LC_MonsterFramework@<tag>`. Always give the tag: "latest" in this repo is whichever
mod was released last.

## Building

Needs the .NET SDK, the game's managed DLLs and BepInEx (see each csproj's `GameManaged` and `Pack` properties; give your
own with `-p:GameManaged=... -p:Pack=...`, or in a git-ignored `Directory.Build.rsp`). Extermination Crew's DLL (a soft
dependency of the framework) is read from its repo cloned next to this one, or `-p:ExterminationCrewDll=...`.

```sh
dotnet build MonsterMods.sln -c Release
```

The monsters reference the framework project in this repo (`-p:MonsterFrameworkDll=...` to build against a released DLL
instead). Asset bundles are built with Unity from each monster's `model/` folder (not in the repo) by
`framework/tools/build_monster.sh`; the built bundles are in `src/<Name>/Assets/`.

## Licence

Code: GPL-3.0 (LICENSE). Models and sounds keep their own licences: see each monster's README (Credits).
