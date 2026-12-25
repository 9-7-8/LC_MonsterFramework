# Virox Drone

**A monster that starts weak and gets worse with every death on the moon.**

A new monster for Lethal Company, built on
[Monster Framework](https://github.com/9-7-8/LC_MonsterFramework/tree/main/framework). Long before the Company hired
people like you, it built its first workers. The Virox Drones came out too slow and too simple to be worth keeping, so
the Company left them on the moons. They are still out there, humming and glowing.

One drone is nothing: two hits take it apart, and it runs from you. But a drone left alone with a body builds more
drones from it. A few become a swarm, and once there are enough of them, the swarm starts hunting.

## What you get

- **Weak alone.** Two hits to kill, 10 damage a sting, slower than a walking player. It wanders in and out of the
  facility through its doors.
- **Bodies become drones.** A drone left with a dead crew member for a few seconds builds two more drones from the
  body. Hit it, stun it or pick the body up to stop it.
- **Monsters' bodies count too.** A dead monster makes more drones the more dangerous it was, and a dead drone comes
  back up. So do bodies other mods leave (Crew Expendable, Extermination Crew, Sell Bodies, VELD, Remnants).
- **No cap.** The swarm grows as long as there are bodies. A setting can add a cap.
- **The swarm thinks.** Drones follow the oldest drone they can see. A small swarm runs from players; a big one hunts
  them. A swarm big enough to win attacks other monsters, and runs from what it can't beat.
- **It avoids traps.** Drones walk round landmines, keep away from turrets and ignore harmless creatures.
- **Other monsters hunt it** the way they hunt players.
- **Glows**, and lights up what is around it.

## What it needs

- Lethal Company v81, BepInEx 5, LethalLib and Monster Framework 0.1.19 or later. **Every player needs them.**
- Works with LethalConfig (settings in game), Coroner, Extermination Crew, Crew Expendable and EverythingCanDie
  Alternative. None of them is required.

## Settings

In the BepInEx config file, or in LethalConfig's menu in game. The host's settings count. The ones that matter:

- `Resurrection / MaxDrones` (default 0 = no cap) and `DronesPerBody` (default 2; 0 turns it off).
- `Resurrection / OtherBodies`, `RaiseDrones`, `Corpses` (all on): which bodies drones can use.
- `Swarm / SwarmToHuntPlayers` (default 5): how many drones it takes, per player, before they hunt players.
- `Swarm / HuntMonsters`, `FleeFromPlayers`, `FleeFromMonsters`, `FleeFromTurrets` (all on).
- `Wandering / LeaveFacility` (on), `AvoidMines` (on), `OtherMonstersHunt` (on, needs a restart).
- `Looks / Gait` (default `Shuffle`; `Walk` is a human walk), glow and light.

Monster Framework adds on/off, health, damage, speed, spawns and volume.

## Install

With a mod manager, or unzip the release into the game folder, next to Monster Framework.

## Known limits

With no cap, a moon with many bodies can fill up with drones. Our stress test ran 30 drones at 60 frames a second.

## Testing

Tested by us in solo runs and with two copies of the game over LAN. Not yet played by people in a real session.

## Credits and licences

- Model: "Numen Drone (rig)" by DM-913 (https://sketchfab.com/3d-models/numen-drone-rig-8add0f00f72a489f90ce36167942ae5d),
  licensed under CC BY 4.0 (https://creativecommons.org/licenses/by/4.0/). Changes: materials rebuilt for the game's
  renderer, glow added, rescaled, animated in code.
- Sounds from Pixabay (https://pixabay.com/sound-effects/), used under the Pixabay Content License; cut, faded and
  normalised.

Code: GPL-3.0 ([LICENSE](https://github.com/9-7-8/LC_MonsterFramework/blob/main/monsters/ViroxDrone/LICENSE)). The model
keeps its own CC BY 4.0 licence.

Developer notes: [DEVELOPERS.md](https://github.com/9-7-8/LC_MonsterFramework/blob/main/monsters/ViroxDrone/DEVELOPERS.md).
