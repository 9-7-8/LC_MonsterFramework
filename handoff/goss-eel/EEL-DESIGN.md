# Goss Eel: design

Her words (Dec 11): "Another monster: Goss Eel (I'm thinking I'll call all the inexplicably flying sea monsters "goss"). Flies
around outside the map, and primarily attacks babboon hawks, but will attack any player that's too close to its baboon hawk
prey, or which damages it, or if it can't find a baboon hawk after a certain period of time. Its unique thing is that it attacks
the baboon hawks and kills them, as well as mantacoils and any other outside monster that isn't really dangerous (it avoids
eyeless dogs and forest giants can grab it out of the air and eat it)." Aggro sound: Pixabay "Steam Hissing 2". Passive sound:
Pixabay "Engine Rumble".

Everything marked [her choice] is a default she can change, and nearly all of it is a setting.

## Model

"Eel monster rigged" by KrazyKaijus on Sketchfab, checked Dec 11 without signing in:

| Check | Result |
|---|---|
| Licence | CC Attribution 4.0 (CC BY): use and redistribution allowed with credit |
| "No AI" | Not on the page (description, tags, licence). Tags: kaiju, creature, dragon, rigged |
| Format | Original upload is FBX (Sketchfab also offers glTF, GLB, USDZ). 3 MB download |
| Rigged | Sketchfab lists "Rigged geometries: Yes" and 1 animation; the author's description says "rigged eel with basic armature" |
| Size | 46.9k triangles, 23.4k vertices: over the 25k limit, so the laptop cuts it to about 15k (Blender Decimate) |
| Textures | 1 texture, 1 material, not PBR. "Scale transformations: Yes" (apply scale in Blender) |

Passes her rule so far. What only a download shows (skin weights on the mesh, bone names, which way it faces, its size) is
the laptop's to check with tools/inspect_model.py. If the mesh has no skin weights, it fails her rule and gets rejected.

## What it does

| Part | Default | How |
|---|---|---|
| Where | outside only, one per moon | `Where = Outside`, `MaxCount = 1`, `Spawns = "All = 20"`, `PowerLevel = 2` [her choice] |
| Flight | no navigation mesh | framework `Flies = true` and `Behaviour = Custom` (new in this framework change) |
| Patrol | a ring 25 m beyond the outermost outside AI node, 30 m up | Flight › PatrolDistance, PatrolHeight; ring follows the ground under it |
| Sweeps | about every 60 s (40 to 80) it crosses the map through a random outside node, 21 m up, to the far side of the ring | Flight › SweepEvery |
| Sight | 80 m, needs a clear line | Hunting › SightRange |
| Prey, first | baboon hawks | Hunting › PrimaryPrey = `BaboonBirdAI` |
| Prey, other | manticoils, tulip snakes, framework prey such as Virox Drones outside | Hunting › OtherPrey = `DoublewingAI, FlowerSnakeEnemy`, HuntFrameworkPrey |
| Strike | climb 10 m over the prey, dive at 14 m/s, bite for 2, pull back up 14 m for 1.8 s, again | Hunting › PreyBite; `ChaseSpeed = 14` [her choice] |
| Feed | hangs 2.5 m over the body for 8 s, then climbs back to its ring | Hunting › FeedTime |
| Avoids | eyeless dogs, Old Birds, earth leviathans: won't dive within 14 m, drops prey that's near one | Hunting › Avoid, AvoidRange |
| Guarding | a player within 8 m of its prey or kill is attacked, and stays a target 6 s after backing off | Players › GuardRange, GuardAnger |
| Hurt | the player who hit it is a target for 20 s | Players › AngerTime |
| Hunger | 120 s without finding a baboon hawk (or killing anything, a player included): it attacks the nearest player it sees outside, and sweeps the map at once if it sees none | Players › HungerTime |
| Ship | never goes after a player inside the ship | Players › LeaveShipAlone |
| Biting players | only the player it's after takes damage (30, every 1.5 s at most); others can walk under it | contact damage, cancelled in OnHitPlayer for anyone else |
| Giants | giants hunt it (they head for the ground under it); one whose hand comes within 6 m of it has a 50% chance every 2 s to grab it; it thrashes in the hand for 4.5 s and is gone (no body) | Giants › GiantsCanGrab, GiantReach, GrabChance, EatTime, GiantsHuntIt |
| A flashed giant | lets go; the eel climbs away | |
| Health | 5 shovel hits [her choice] | framework Health setting |
| Stunned | hangs and sinks slowly | framework Flight |
| Dead | falls to the ground, body stays | framework Flight |
| Looks | the body waves head to tail as it swims, more when fast, thrashing when grabbed; the head looks at its target; the model pitches into dives and banks into turns | Looks › BodyWave; framework Motion |
| Scan / bestiary | "Goss Eel", danger 40%, in her terminal voice | Plugin.cs Description |
| Extermination Crew | drop tier 2 [her choice] | `DropTier` |

Why these numbers: a sprinting player runs about 7 m/s, so a 14 m/s dive can't be outrun but the 1.8 s climb back gives a
window to hit it or get under cover; 30 damage means three bites kill. Baboon hawks have 4 health in the game as far as I
know (the laptop checks), so two bites kill one. One eel per moon keeps it a set piece.

## Networking

The host runs it (it's the owner). Its position goes to everyone through the game's own position sync; the framework's
Motion poses the model from that on each computer, so pitch, bank and the body wave need nothing sent. Messages
(`SendToAll`, two numbers each):

| Code | Value | Why everyone needs it |
|---|---|---|
| 1 Appear | its ring point, packed into one number (offset from where it spawned, to the metre) | so nobody sees it sit on the ground and streak into the sky; it's hidden until then (3 s at most) |
| 2 AngryAt | player index + 1 (0 = nobody) | contact damage happens on the touched player's computer, which has to know who it's after |
| 3 Grabbed | the giant's network id | every computer holds it in the giant's hand and freezes the giant for the meal |
| 4 Released | 0 | the giant was flashed or died: let go |

Bites on other monsters go through the game's own hit (`HitEnemyOnLocalClient`), which reaches everyone.

## Sounds

| Her pick | Slot | Cut |
|---|---|---|
| "Steam Hissing 2" (aggro) | notice | silence trimmed, at most 2.5 s, 0.05 s fade in, 0.35 s fade out. Plays when it picks prey or a player, and before every dive at a player |
| "Engine Rumble" (passive) | move | made into a seamless loop (its last 0.5 s crossfaded into its start). The framework fades the loop in as it moves and out when it stops, so the loop has no fade at its ends |

Empty slots (silent until she picks sounds): idle, attack (the bite), hurt, stun, die, and its own "grabbed" (when a giant
takes it). Both picks are by DRAGON-STUDIO under the Pixabay Content License (credit optional; credited anyway).

## Framework additions (commit "Flying monsters, Custom hunt style, hunting the game's monsters")

On top of the Virox and Goss Whale framework changes:

- `HuntStyle.Custom`: the framework makes no decisions; the mechanic's OnOwnerInterval does.
- `MonsterSpec.Flies`, `FlightClearance`, `TurnRate` and the `Flight` component: flying without a navigation mesh (FlyTo,
  Hover, Clearance, Place, GroundBelow, Altitude), climbing over obstacles, sinking when stunned, falling when dead.
  `Motion` pitches and banks a flier and has `LookAt` for a mechanic's own target. `MonsterAI.Motion` is now public.
- A Harmony prefix on `EnemyAI.SetClientCalculatingAI` keeps a flier's navigation agent off (the game turns it on every
  frame for the owner); nothing else is touched.
- Prey: `MonsterSpec.HuntedBy` (only the named monsters hunt it; game monsters named there are steered even when they're
  not in the Hunters setting), flying prey hunted from the ground under it, `PreyHitEvery = 0` with
  `MonsterMechanic.OnTouchedByHunter`.
- Hunting the game's monsters from a mechanic: `Api.MonstersNear`, `Api.KindOf`, `Api.IsKind`, `Api.HurtMonster`.
- README updated for all of it.

## Names the laptop checks against the game (nothing was compiled here)

- `EnemyAI`: `isClientCalculatingAI`, `SetClientCalculatingAI(bool)`, `serverPosition`, `isOutside`, `inSpecialAnimation`,
  `stunNormalizedTimer`, `targetPlayer`, `eye`, `agent`, `creatureAnimator`, `HitEnemyOnLocalClient(int, Vector3,
  PlayerControllerB, bool, int)`, `KillEnemyOnOwnerClient(bool)`. Whether a non-owner smooths a dead enemy's position
  toward `serverPosition` (the fall sets it on every computer).
- `RoundManager.Instance.SpawnedEnemies`, `outsideAINodes`; `StartOfRound.Instance.collidersAndRoomMaskAndDefault`,
  `allPlayerScripts`.
- `PlayerControllerB`: `isPlayerControlled`, `isPlayerDead`, `isInsideFactory`, `isInHangarShipRoom`.
- `ForestGiantAI`: `holdPlayerPoint` (read by name; falls back to its eye), `inEatingPlayerAnimation` (read by name), the
  animator trigger `EatPlayer` (if wrong, the giant just stands still for the meal), whether setting `inSpecialAnimation`
  and stopping its agent holds it still, and that it still works after.
- `BaboonBirdAI`, `DoublewingAI`, `FlowerSnakeEnemy`: their health and that `HitEnemy` kills them (DoublewingAI may not be
  killable in some versions: then take it out of OtherPrey). Whether baboon hawks fight back against an enemy that hits
  them (they shouldn't matter either way).
- `MouthDogAI`, `RadMechAI`, `SandWormAI` class names.
- HarmonyLib's `Traverse` is used for the two giant fields (no error if the names are wrong, just the fallback).
