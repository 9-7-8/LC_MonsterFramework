# Monster Framework and its monsters: developer notes

One repo holds the framework and every monster built on it, each in its own folder. Each mod keeps its own version,
CHANGELOG (`release/CHANGELOG.md`), README, DEVELOPERS.md and release script (`tools/package_release.py`).

| Folder | Developer notes |
|---|---|
| [framework/](framework/) | [framework/DEVELOPERS.md](framework/DEVELOPERS.md): making a monster, the spec, the public API, how it works, the game methods it patches |
| [monsters/GossEel/](monsters/GossEel/) | [monsters/GossEel/DEVELOPERS.md](monsters/GossEel/DEVELOPERS.md) |
| [monsters/GossWhale/](monsters/GossWhale/) | [monsters/GossWhale/DEVELOPERS.md](monsters/GossWhale/DEVELOPERS.md), [TESTS.md](monsters/GossWhale/TESTS.md) |
| [monsters/ViroxDrone/](monsters/ViroxDrone/) | [monsters/ViroxDrone/DEVELOPERS.md](monsters/ViroxDrone/DEVELOPERS.md) |

## Releases

One tag per mod release, each with that mod's Thunderstore-format zip:

| Mod | Tag | Zip |
|---|---|---|
| Monster Framework | `v<version>` | `Monster_Framework-<version>.zip` |
| Goss Eel | `Goss_Eel-v<version>` | `Goss_Eel-<version>.zip` |
| Goss Whale | `Goss_Whale-v<version>` | `Goss_Whale-<version>.zip` |
| Virox Drone | `Virox_Drone-v<version>` | `Virox_Drone-<version>.zip` |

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
