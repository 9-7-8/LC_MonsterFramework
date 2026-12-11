# Goss Whale: design (Dec 11)

The spec, in short: a new **outside** enemy, **neutral** by default, floats around; **nothing targets it**; if it's
hit by **splash damage** (an Old Bird missile, for example) it **aggros on whatever damaged it**, players included. A **LOT
of health**, **attacks slowly**, **moves slowly**, each attack **about a Thumper hit**, **melee**. Floats through the air,
**about half as long as the ship**; its glowy parts **slowly rotate through RGB colours**; **adds nothing to a moon's
danger level**; **occasionally comes down to rest** on the ground, then goes back up. A light, mostly passive mob for
flavour. Sounds: two whale songs (passive) and one whale sound (aggro), from Pixabay.

Everything below marked **[her choice]** is a default I picked that she may want to change. Every number is a setting
(BepInEx config, shown by LethalConfig).

## How it behaves

| Situation | What it does |
|---|---|
| Calm | Roams the outside slowly (Speed 2) on the ground navigation mesh; its body floats CruiseHeight (14 m) **[her choice]** above that, drifting ±2.5 m. Sings now and then (idle sounds every 15–35 s **[her choice]**). Nose tilts up as it climbs, down as it sinks; spine and tail flukes wave as it swims. |
| Resting | Every 90–210 s **[her choice]** of calm flying it sinks to the ground (1.6 m/s), lies there 10–25 s **[her choice]**, then rises and swims on. Its touch hurts nobody, calm or resting. |
| Hurt by a player (shovel, gun…) | Goes after that player (the framework's chase, at ChaseSpeed 3.5 **[her choice]**, slower than a walking player). When it's within 18 m (sideways) it comes down at them at 3 m/s. Its touch then hurts **only that player**: 40 damage, once every 3 s **[her choice]**. A different player who hurts it becomes the new target. It calms down 20 s **[her choice]** after it last saw them. |
| Caught by a blast | The game hurts a monster only when a blast is within 4.5 m of one point of it (its hit box's pivot), which misses most of a 10 m whale. So the mod also checks the blast against the whale's whole body (BlastReach 4.5 m) and takes off the same 6 hits the game would. Then it works out who to blame: the Old Bird whose missile it was (see below); else the nearest player within 10 m of the blast (a landmine they stepped on, an Easter egg they threw); else the nearest Old Bird within 60 m; else nobody, and it stays calm. |
| Old Bird missiles | The game's missiles only explode on walls, the ground and players: they fly straight through monsters. With CatchMissiles on, a missile that flies into the whale explodes there, as it would on a wall (the host starts the explosion with the Old Bird's own code; everyone removes their copy of the missile). |
| Angry at an Old Bird (or another monster) | Heads for it and strikes it every 3 s when it's within 2.5 m of the whale's body, taking 2 hits **[her choice]** off a monster that can die. Old Birds can't be killed in the game, so it just bonks them until it calms down, 20 s after the last time that monster hurt it. |
| Dies | Its glow goes out and it falls out of the sky (as fast as something falling from that height); the framework rolls it onto its side. |
| Other monsters | Don't hunt it (it's Neutral: the framework's prey system skips it, and its songs don't draw Eyeless dogs). |

Sizing: in game, every computer measures the ship (everything drawn on it except what's stored in it) and scales the whale
to LengthVsShip (0.5) of that length; the log line `Goss Whale: ship … m long, whale … m long` gives both. LengthMetres
overrides it. If the ship can't be measured it's taken as 15 m (logged as a warning): a guess, to be replaced by the
measured value.

Glow: the skin's glowing markings (baked from the original material into a white-on-black picture, so any colour can be
put on them) and the glow organ under the head cycle through the colours, once every 40 s **[her choice]**, the same
colour on every computer (from the network's shared clock). While angry the colours cycle 4× faster **[her choice]** and
pulse. One soft light (800 lumens, no shadows) in the same colour lights up what's under it.

## Numbers and where they came from

Game code: decompiled Lethal Company code (github Miskin213/LC, `mod_reference`; the game version isn't stated there, so
these need checking against v81 when the laptop builds; a renamed method shows as an error in the log).

| Setting | Value | Source |
|---|---|---|
| Damage | 40 | Her spec ("about as much as a thumper hit"). The Thumper (CrawlerAI) calls `DamagePlayer(40, …, CauseOfDeath.Mauling)`. |
| AttackCooldown | 3 s **[her choice]** | Her spec "attacks slowly". The Thumper can hit every 0.65 s (CrawlerAI `timeSinceHittingPlayer`). |
| Health | 40 **[her choice]** | Her spec "a LOT". A shovel hit is 1 (framework README). The game's blasts take 6 hits off a monster (`Landmine.SpawnExplosion`: `HitEnemyOnLocalClient(6)`), so 40 is about 7 blasts or 40 shovel hits. |
| Speed / ChaseSpeed | 2 / 3.5 **[her choice]** | Her spec "moves slowly". A player walks at about 4.6 and sprints at about 7 (framework README). |
| PowerLevel | 0 | Her spec. Outside spawns skip a monster whose PowerLevel is over the moon's remaining outside budget and add its PowerLevel to what's used (`RoundManager`); 0 never blocks and uses nothing. |
| MaxCount | 1 **[her choice]** | One whale over a moon at a time. |
| Spawns | All = 12 **[her choice]** | Weight against the moon's other outside monsters (vanilla weights run 1 to 100). |
| BlastHits / BlastReach | 6 / 4.5 m | The game's own blast on monsters (`Landmine.SpawnExplosion`: enemies within 4.5 m get 6 hits). |
| Old Bird blast | — | `RadMechAI.SetExplosion` → `SpawnExplosion(…, killRange 1, damageRange 7, nonLethalDamage 30, …)`: that signature is how the mod tells an Old Bird's blast from a landmine's. |
| Missiles | — | `RadMechMissile` raycasts only walls/ground/players (layer masks 526592 with triggers ignored, and 8), so monsters' hit boxes never stop one; on a hit it calls `RadMechScript.StartExplosion(position - forward·0.5, forward, …)`. |
| SightRange | 40 m | Only used while angry, to keep track of whoever hurt it. |
| LoseSightAfter / GrudgeSeconds | 20 s **[her choice]** | How long it stays angry. |
| CruiseHeight / HeightDrift | 14 m **[her choice]** / 2.5 m | High enough to float over the ship's roof (to be checked in game). |
| ClimbSpeed / DiveSpeed / DiveDistance | 1.6 m/s / 3 m/s / 18 m | Slow, like the rest of it. |
| RestEvery / RestTime | 90–210 s / 10–25 s **[her choice]** | "Occasionally … for a moment". |
| HitsOnMonsters / MonsterReach | 2 **[her choice]** / 2.5 m | |
| BlameRadius | 10 m | A blast this close to a player is taken as theirs. |
| ColourCycleSeconds / AngryCycleSpeed | 40 s / 4× **[her choice]** | "Slowly rotate through RGB colours". |
| SoundRange | 70 m **[her choice]** | A huge animal, heard from far off. |
| DropTier | 3 **[her choice]** | Extermination Crew's drop for it. |
| DeathLine | "Picked a fight with a Goss Whale." **[her choice]** | Coroner's line. |

## Her choices to check

1. Health 40 (about 7 blasts or 40 shovel hits).
2. Attacks every 3 s; speeds 2 calm / 3.5 angry.
3. How common: Spawns "All = 12", at most 1 at a time.
4. Flies 14 m up; rests every 90–210 s for 10–25 s.
5. Stays angry 20 s; hits other monsters for 2.
6. Colour cycle 40 s; angry = 4× faster and pulsing.
7. Songs every 15–35 s, heard from 70 m.
8. Extermination Crew: the framework counts every framework monster toward clearing a moon, so the whale counts too, with
   drop tier 3. She may want it left out (it's not a threat).
9. The bestiary text, the scientific name (Aerocetus placidus) and the Coroner line.

## Things the build has to confirm

- `EnemyAI.HitFromExplosion`, `Landmine.SpawnExplosion`'s parameter names, `RadMechMissile.FixedUpdate` and
  `RadMechAI.StartExplosion` exist in v81 as in the decompiled code (each patch is hooked on its own and logs if it fails).
- The ship's measured length, the whale's size and height against the ship's roof.
- The FBX carries the skin's emissive picture into Unity (the builder's report should say the skin's glow comes from
  "the model's emissive map"), and the glow organ's material keeps the name whale_glow.
