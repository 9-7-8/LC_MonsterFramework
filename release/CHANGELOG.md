# Changelog

## 0.1.10
- Calm drones also walk around Lethal Anomalies' Tour Bus, which explodes when touched: they keep a couple of metres clear
  of its whole body, the same way as around landmines (part of Wandering / AvoidMines). Otherwise the bus is still
  ignored: drones don't run from it or fight it.

## 0.1.9
- Drones run from modded traps that attack from a distance, the same way as from turrets: Lethal Anomalies' Spark Tower,
  when they're within its range and in a clear line from it. New setting Swarm / FleeFromRangedTraps (on). Traps that
  only hurt what touches them (the Vile Vending Machine, the Tour Bus, Don't Touch Me) are still ignored.

## 0.1.8
- Drones walk around landmines while they're calm (wandering, following, going to a body), and give up a goal they could
  only reach over one. New setting Wandering / AvoidMines (on).
- Drones run from turrets that could shoot them: within 30 m, in a clear line, and in the turret's sweep or with the
  turret already charging or firing. New setting Swarm / FleeFromTurrets (on).
- Traps that can't shoot (the Vile Vending Machine and the like) are still ignored, as in 0.1.5.

## 0.1.7
- All its sounds are in: the sting, being hurt, stunned, moving, fleeing, rallying, following, hunting, spawning and bursting, plus two more notice and idle sounds. Until now only its idle, notice, death and resurrection sounds were packed in.

## 0.1.6
- A sting you can see: the drone draws back, then jabs forward with its body pitched down and its arms flung out, and
  its shuffle stops for that moment so the strike reads. Also when it stings another monster. Needs Monster Framework
  0.1.19.

## 0.1.5
- Traps no longer scare drones off a body: they ignore anything that can't move (a Vile Vending Machine and the other
  mobs Extermination Crew counts as traps). They don't run from it, fight it or blame it for a hit, so a body lying
  next to one still gets raised.

## 0.1.4
- Drones are about 25% taller: about 1.25 m instead of 1 m.

## 0.1.3
- The first Virox Drone of a session no longer freezes the game (about 20 s in a 260-mod pack): looking up the mods it works with no longer searches every type of every loaded mod each time.

## 0.1.2
- Moves the way you described it: hunched over, knees bent, feet dragged a few centimetres on a stuttering rhythm, a
  wave rippling up its curled back, its head looping, sniffing each step, scanning with a snap and now and then tilting
  and freezing to listen, its arms half out of step, its fingers rippling, and its nose-to-belly tube lagging behind the
  head, wobbling, whipping and pulsing as if swallowing. New setting Looks / Gait = Shuffle (Walk = 0.1.1's human walk).
  Needs Monster Framework 0.1.17.

## 0.1.1
- Moves like a person: the framework's Walk gait (0.1.16) from human gait data replaces the old step bob and sway: a
  stride that fits its speed and leg length, the body rising and falling twice a stride, a small side sway, leaning into
  speeding up and into turns, and its legs and arms swinging through measured joint angles. Needs Monster Framework 0.1.16.
- Walks on the floor: new setting Looks / FloatHeight = 0 (the old HoverHeight 0.5 line is no longer read). It still
  rises while working on a body; above 0 it floats as before, legs still moving.

## 0.1.0
- First pre-release. A weak, glowing drone (2 hits, 10 damage a sting, slower than a walking player) that follows only
  what it can see and wanders in and out of the facility.
- Turns bodies into drones: a crew member's body makes two; any dead monster makes more the more dangerous it was (a snare
  flea 1, a Nutcracker 3); a dead drone comes back one for one. Also takes Crew Expendable's earlier crews, Extermination
  Crew, Sell Bodies, VELD and Remnants bodies.
- The swarm: drones follow the oldest drone they can see; no cap on how many (MaxDrones can add one). A swarm too small to
  win runs, all together, from players and from monsters it can't beat, from any monster that can't be killed, when a
  fight turns, and at once when one of them is hit. Harmless monsters are ignored. A big enough swarm attacks monsters
  (only ones that can die right now, with or without mods that change that) and hunts players.
- A full sound set: idle hum, alert, fleeing, attack, stings, building, death.
- Settings for all of it, with LethalConfig; Coroner and Extermination Crew support. Needs Monster Framework 0.1.13.
