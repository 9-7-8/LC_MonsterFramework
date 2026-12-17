# Virox Drone

A monster for Lethal Company, built on Monster Framework.

Long before the Company hired people like you, it built its first workers. The Virox Drones were meant to gather scrap,
but they came out too slow and too simple to be worth keeping, so the Company left them on the moons where they stood.
They are still out there, drifting through the facilities and across the fields, humming and glowing faintly from the
inside.

They aren't much of a threat on their own. A drone that sees you follows you slowly and stings if it reaches you, and it
gives up as soon as it loses sight of you. Two good hits take one apart, and the other creatures kill them all the time.

The danger is what they do with the dead. A drone left alone with a crew member's body for a few seconds takes it apart and
builds two more drones from what's inside. Lose a few people and the facility fills up with them.

## What it does

- Weak: 2 hits to kill, 10 damage a sting, slower than a walking player.
- Follows only someone it can see, and gives up when it can't. Nothing leads it to the crew.
- Wanders in and out of the facility through its doors.
- Turns a dead crew member's body into two more drones, with no cap on how many (a `MaxDrones` setting can add one). Hit it, stun it or pick the body up to stop it.
- Also takes apart bodies other mods leave (Crew Expendable's earlier crews, other mods' body items), and any dead
  monster, or a sellable-bodies mod's body of one (Extermination Crew, Sell Bodies): more drones from a more dangerous
  monster (a snare flea 1, a Nutcracker 3). A dead drone comes back up, one for one.
- Other monsters hunt it the way they hunt players.
- Glows, and lights up what's around it.

## The swarm

Drones gather: one that sees an older drone follows the oldest it can see, so a swarm moves where its oldest drone takes
it. A lone drone, or a small swarm, runs from players and doesn't sting; once enough of them are together they hunt
players. A swarm that's big enough to win attacks other monsters, and a fight draws in every drone nearby. Everything
they kill becomes more drones.

## Settings

Resurrection: `MaxDrones` (0 = no cap; the swarm is the point), `DronesPerBody` (2, 0 turns it off), `OtherBodies` (on), `RaiseDrones` (on), `Corpses` (on), `DronesPerDanger` (0.5), `NoticeRange` (30 m), `NoticeDelay` (2 s),
`ConvertTime` (4 s). Swarm: `FollowOthers` (on), `SwarmSight` (20 m), `SwarmRange` (15 m), `FleeFromPlayers` (on), `SwarmToHuntPlayers` (5, per player when players stand together), `FleeFromMonsters` (on: the whole swarm runs from a monster it isn't enough to kill, from any monster that can't be killed, and when a fight turns; harmless ones are ignored: Roaming locusts, Manticoils, a baby Maneater, a calm Hoarding bug, framework monsters that do no damage),
`HuntMonsters` (on), `FightBase` (1) and `FightPerDanger` (2): drones needed to attack a monster, `FightCallRange` (30 m),
`MonsterSting` (1). Drones only take on monsters that can die right now, asked live each time: the game's own "can die", Everything Can Die (Alternative)'s per-monster switch, Extermination Crew's "every monster killable", framework monsters' own setting; a monster whose health doesn't drop after 8 stings (a mod blocking damage) is left alone for the round. Wandering: `LeaveFacility` (on), `DoorChance` (0.35), `OtherMonstersHunt` (on, restart). Looks:
`HoverHeight`, `GlowStrength`, `GlowLight`, `LightBrightness`. Monster Framework adds health, damage, speed, spawns and
volume. The host's settings count.

## Credits

Virox Drone model: "Numen Drone (rig)" by DM-913 (https://sketchfab.com/3d-models/numen-drone-rig-8add0f00f72a489f90ce36167942ae5d),
licensed under CC BY 4.0 (https://creativecommons.org/licenses/by/4.0/). Changes: materials rebuilt for the game's renderer,
glow added, rescaled, animated in code.

Sounds from Pixabay (https://pixabay.com/sound-effects/), used under the Pixabay Content License; cut, faded and normalised.
