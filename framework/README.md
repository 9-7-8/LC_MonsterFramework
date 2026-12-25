# Monster Framework

**New monsters that feel like part of the game: they hunt, flinch, strike and fall when you kill them, and every one
plays by the same rules.**

Monster Framework is what monster mods are built on. If a monster mod asked you to install it, that is all you need to
do: it adds no monsters by itself.

## What you get

- **Every framework monster can be killed.** Shovels, signs, shotguns, anything that hits a monster. Health is counted
  in hits, the same way for all of them.
- **Settings for every monster:** on or off, health, damage, speed, where and how often it spawns, how many at once,
  its share of a moon's monster budget, glow and volume. Make a monster tougher, rarer, or turn it off.
- **Coroner knows who killed you.** Each monster has its own line on the performance report.
- **Extermination Crew counts them.** They count towards clearing a moon, drop on their tier and leave a body.
- **Works with EverythingCanDie Alternative.** That mod keeps looking after the game's monsters and leaves framework
  monsters to the framework, so their health is never doubled or reset.
- **Multiplayer-ready.** Everyone sees the same monster move, strike and die.
- **No freeze at the first spawn.** Monsters are made ready while the ship lands.

## What it needs

- Lethal Company v81, BepInEx 5 and LethalLib.
- **Every player needs it**, with the same monster mods.
- Works with LethalConfig (settings in game), Coroner, Extermination Crew, EverythingCanDie Alternative and
  LobbyCompatibility. None of them is required.

## Settings

In the BepInEx config file, or in LethalConfig's menu in game. Each monster has its own section, `Monster - <name>`,
with the settings listed above. The host's settings decide health, spawns and behaviour. The framework's own:

- `Prey / Hunters`: which of the game's monsters hunt framework monsters that are made to be prey.
- `Prey / SightRange` (default 20): how far away those hunters see prey, in metres.
- `General / WarmUpWhileLanding` (default on): gets every monster ready while the ship lands.

## Install

With a mod manager, or unzip the release into the game folder so the DLL lands in `BepInEx/plugins/MonsterFramework`.
Then install the monster mods you want: [Goss Eel](https://github.com/9-7-8/LC_MonsterFramework/tree/main/monsters/GossEel),
[Goss Whale](https://github.com/9-7-8/LC_MonsterFramework/tree/main/monsters/GossWhale),
[Virox Drone](https://github.com/9-7-8/LC_MonsterFramework/tree/main/monsters/ViroxDrone).

## For monster makers

Give it a rigged model with no animations, and tell it the monster's health, damage, speed, where it spawns and how it
hunts. The framework moves the model by itself (stride, lean, breathing, lunge, flinch, head tracking, falling over
dead), makes it a real game monster, and hooks it into the mods above. Its own mechanic is one small class. The full
guide, the public API and the tools are in
[DEVELOPERS.md](https://github.com/9-7-8/LC_MonsterFramework/blob/main/framework/DEVELOPERS.md).

## Known limits

It is a pre-release, and the API may change before 1.0.

## Testing

Tested in the game on v81 with an example monster built on it: spawning, chasing, hitting players, the damage system,
fleeing, dying, Coroner's line, Extermination Crew's count and body, and settings, solo and with two copies of the game
over LAN. Not yet played with a second player.

## Licence

GPL-3.0 ([LICENSE](https://github.com/9-7-8/LC_MonsterFramework/blob/main/LICENSE)).
