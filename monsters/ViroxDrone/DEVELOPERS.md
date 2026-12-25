# Virox Drone: developer notes

The player page is [README.md](README.md); the Thunderstore page is [release/README.md](release/README.md).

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
`ConvertTime` (4 s). Swarm: `FollowOthers` (on), `SwarmSight` (20 m), `SwarmRange` (15 m), `FleeFromPlayers` (on), `SwarmToHuntPlayers` (5, per player when players stand together), `FleeFromMonsters` (on: the whole swarm runs from a monster it isn't enough to kill, from any monster that can't be killed, and when a fight turns; harmless ones are ignored: Roaming locusts, Manticoils, a baby Maneater, a calm Hoarding bug, framework monsters that do no damage; so are traps, see below),
`HuntMonsters` (on), `FightBase` (1) and `FightPerDanger` (2): drones needed to attack a monster, `FightCallRange` (30 m),
`MonsterSting` (1). Drones only take on monsters that can die right now, asked live each time: the game's own "can die", Everything Can Die (Alternative)'s per-monster switch, Extermination Crew's "every monster killable", framework monsters' own setting; a monster whose health doesn't drop after 8 stings (a mod blocking damage) is left alone for the round. Wandering: `LeaveFacility` (on), `DoorChance` (0.35), `OtherMonstersHunt` (on, restart). Looks: `Gait` (Shuffle: the hunched alien shuffle with its lagging, pulsing tube; Walk: a human walk),
`FloatHeight` (0: walks on the floor), `GlowStrength`, `GlowLight`, `LightBrightness`. Monster Framework adds health, damage, speed, spawns and
volume. The host's settings count.

## How it works

- A Monster Framework monster (`MonsterSpec` + `ViroxDroneMechanic`); it patches no game methods itself. Movement, hits,
  health, spawns, Coroner and Extermination Crew support come from Monster Framework (0.1.19+ for the sting).
- `Bodies.cs` finds bodies: the game's ragdolls, Crew Expendable's `CrewBody`, Extermination Crew's monster bodies, Sell
  Bodies (Fixed and our fork), VELD's `EnemyScrap` and Remnants' `BodyGrabbableObject`, by type name (soft, no references).
  A corpse's drone count comes from Extermination Crew's danger score when it's installed (1 + 0.5 per point above the
  snare flea's), else from the game's power level.
- Killable check, asked live each time: the monster's `enemyType.canDie`, Everything Can Die Alternative's per-monster switch
  (by reflection, while its patches are live), Framework monsters' setting; 8 stings with no health lost marks a type
  unbeatable for the round.
- Traps: a mob that can't move is never run from, fought or taken for the hitter (`ViroxDroneMechanic.Trap`).
  With Extermination Crew 0.4.20+ its `Api.IsTrap(EnemyType)` decides (by reflection, no reference); without it, the AI
  classes EC lists (Vile Vending Machine, Spark Tower, Tour Bus, Don't Touch Me, the Doctor's brain, the growths) or a mob
  with no NavMeshAgent. Design test 20: a body beside a Vile Vending Machine, three drones: none runs, the body is raised.
- Map hazards (`ViroxDroneMechanic.Hazards.cs`): the trap rule is about mobs (EnemyAI) that can't move. The game's `Landmine` and `Turret` are map objects, never covered by it, and are handled by name. Landmines
  (`Wandering/AvoidMines`): after each decision a calm drone's path (no flee, no chase, no fight) is checked; a segment
  within 1.6 m of a live mine gets a detour point beside the mine (past it, level with it, either side; reachable without
  passing a mine), held every frame; no detour = the goal is given up; a per-frame guard stops it 0.9 m short. Turrets
  (`Swarm/FleeFromTurrets`): live, within 30 m, clear line from its centre, and inside rotationRange + 15° of its facing
  or charging/firing/berserk -> SwarmFlee from it. Design tests 22 (mine detour) and 23 (turret flee).
- Tour Bus (part of `Wandering/AvoidMines`): `TourBusAI` (found by class name) is an obstacle like a mine, with its
  own clearance: half the diagonal of its colliders' footprint + 2 m (the guard stops at + 1 m), since it explodes on
  touch. Exploded or exploding buses are skipped. Not run from, not fought: still ignored by `Trap` otherwise.
- Trap mobs that shoot (`Swarm/FleeFromRangedTraps`): a fixed list by AI class, `SparkTowerAI` only (its
  `effectiveRange` read by reflection, else 30 m), fled when the drone is within it and in a clear line from its eye.
  Checked and left out: `VileVendingMachineServer` (grabs at the door), `TourBusAI` (a bomb set off by touch),
  `DTMEntityAI` (a button), `DoctorBrainAI` (never attacks itself), the growths. They stay ignored by `Trap`.
- The sting: `MonsterSpec.Strike` (Monster Framework 0.1.19): draws back 35% of 0.55 s, then 0.6 m forward,
  pitched 30°, arms 50° forward; the Shuffle gait gives way while it strikes. `Api.Strike` plays it on monster stings too.
- Swarm decisions run on the drone's owner five times a second; threat scans twice a second, plus at once on a hit.

## Testing

Debug builds only carry the test harness (`--vd-test`); the release build is checked for test code when packaged.

<details><summary>Test runs (2026-12-17)</summary>

| Run | Build | Result |
|---|---|---|
| Solo suite 4-8 | clean-start tests, capped swarm | 75/76 |
| Solo suite, no cap + killable rule | 30-drone stress at 60 fps, 9% CPU | 79/84 |
| LAN test 9 (two game copies, host + joiner) | 9cfe441 | host 12/12, joiner 14/14, 0 state differences |
| Monster Framework self-test with the drone | MF 0.1.13 | 468/469 (a test model's material) |
| Final solo suite, tests 6-8 and 10-19 | 5ba475e | 97/97 |

</details>

Not yet played by people in a real session.

## Credits

Virox Drone model: "Numen Drone (rig)" by DM-913 (https://sketchfab.com/3d-models/numen-drone-rig-8add0f00f72a489f90ce36167942ae5d),
licensed under CC BY 4.0 (https://creativecommons.org/licenses/by/4.0/). Changes: materials rebuilt for the game's renderer,
glow added, rescaled, animated in code.

Sounds from Pixabay (https://pixabay.com/sound-effects/), used under the Pixabay Content License; cut, faded and normalised.
