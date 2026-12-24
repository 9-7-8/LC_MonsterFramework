# Monster Framework

**New monsters that feel like part of the game: they hunt, flinch, strike and fall when you kill them, and every one plays
by the same rules.**

Monster Framework is what monster mods are built on. If a monster mod asked you to install it, that's all you need to do:
it adds no monsters by itself.

## What you get as a player

- **Every framework monster can be killed.** Shovels, signs, shotguns, anything that hits a monster. Health is counted in
  hits, the same way for all of them.
- **Settings for every monster**, in LethalConfig or the config file: health, damage, speed, where and how often it spawns,
  how many at once. Make a monster tougher, rarer, or turn it off.
- **Coroner knows who killed you.** Each monster has its own line on the performance report.
- **Extermination Crew counts them.** They count towards clearing a moon, drop scrap on their tier and leave a body you can
  sell.
- **Works with EverythingCanDie Alternative**: that mod keeps looking after the vanilla monsters, and leaves framework
  monsters to the framework, so their health is never doubled or reset.
- **Multiplayer-ready**: everyone sees the same monster move, strike and die.

## For monster makers

Give it a rigged model with no animations, and tell it the monster's health, damage, speed, where it spawns and how it hunts
(hunter, ambusher, or skittish). The framework moves the model by itself (stride, lean, breathing, lunge, flinch, head
tracking, falling over dead), makes it a real game monster, and hooks it into the mods above. Its unique mechanic is one
small class. Full guide, API and tools on GitHub.

## Testing

Tested in the game on v81 with an example monster built on it (a rigged model with no animations): spawning, chasing,
hitting players, the damage system, fleeing, dying, Coroner's line, Extermination Crew's count and body, and settings, solo
and two copies over LAN. Not yet played by two people by hand, so it's a pre-release.

<details><summary>Every test run</summary>

| Date | Run | Result |
|---|---|---|
| 2026-12-10 | Solo, Experimentation, three monsters with rigged models | 63/63 checks passed |
| 2026-12-10 | LAN, two copies on one PC | host 42/42, joiner 5/5 |

</details>
