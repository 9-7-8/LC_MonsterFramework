# Goss Whale: developer notes

The player page is [README.md](README.md); the Thunderstore page is [release/README.md](release/README.md). The test
plan is [TESTS.md](TESTS.md).

A monster for Lethal Company, built on [Monster Framework](https://github.com/9-7-8/LC_MonsterFramework).

A huge, gentle whale floats through the sky over the moons, and now and then it comes down to rest on the ground.
Nothing hunts it and it hunts nothing, until something hurts it. Then it follows whoever did it (a crew member, or the
Old Bird whose missile caught it), slowly, and hits about as hard as a Thumper. Its markings and its glow organ slowly
cycle through the colours. It adds nothing to a moon's monster budget.

**Sounds:** two whale songs it sings now and then while calm (every 15–35 s, heard up to 70 m away) and a call when it turns on someone.

## What it does

| Situation | What it does |
|---|---|
| Calm | Roams the outside slowly (Speed 2) on the ground navigation mesh, its body floating `CruiseHeight` (14 m) above that and drifting ±2.5 m. Nose tilts up as it climbs and down as it sinks; spine and tail flukes wave as it swims. |
| Resting | Every 90–210 s of calm flying it sinks to the ground (1.6 m/s), lies there 10–25 s, then rises and swims on. Its touch hurts nobody, calm or resting. |
| Hurt by a player | Goes after that player (the framework's chase at ChaseSpeed 3.5, slower than a walking player). Within 18 m (sideways) it comes down at them at 3 m/s. A rock, cliff or building in its way (a box the size of its body swept ahead five times a second) makes it rise over it, or go round it left or right if it's more than `CruiseHeight` + 12 m tall; if it hardly moves for 2 s it climbs 6 m and goes round. The log says `Goss Whale: blocked by … while chasing; climbing N m` or `going round left/right`, once each time. Its touch then hurts **only that player**: 40 damage, once every 3 s. A different player who hurts it becomes the new target. It calms down `GrudgeSeconds` (20 s) after it last saw that player. |
| Caught by a blast | The game hurts a monster only when a blast is within 4.5 m of one point of it (its hit box's pivot), which misses most of a whale. The mod also checks the blast against the whale's whole body (`BlastReach`) and takes off the same 6 hits the game would, then works out who to blame: the Old Bird whose missile it was, else the nearest player within `BlameRadius`, else nobody (it stays calm). |
| Old Bird missiles | The game's missiles explode only on walls, the ground and players, and fly straight through monsters. With `CatchMissiles` on, a missile that flies into the whale explodes on it, as it would on a wall (the host starts the explosion with the Old Bird's own code). |
| Angry at an Old Bird or another monster | Heads for it and strikes it every 3 s within `MonsterReach` (2.5 m) of the whale's body, taking `HitsOnMonsters` (2) off a monster that can die. Old Birds can't die, so it bonks them until it calms down. |
| Dies | Its glow goes out and it falls out of the sky; the framework rolls it onto its side. |
| Other monsters | Don't hunt it: it uses the framework's Neutral hunt style, so the prey system skips it. |

**Size:** every computer measures the ship from the game's own ship box (`StartOfRound.shipBounds`, 23.8 m long in v81)
and scales the whale to `ShipLengths` (1) of it: about 23.8 m long, 6.6 m tall.
`LengthMetres` overrides it. The log says `Goss Whale: ship … m long, whale … m long`. Before it comes down to rest, the owner
checks that its body fits on the ground there (`Physics.CheckBox` with the hit box, raised 0.6 m and trimmed 10% so the ground
and small bumps don't count, against the game's colliders/room/default layers); if not, it swims on and tries again 6 s
later, and logs `Goss Whale: no room to rest here`. Its belly cruises at `CruiseHeight` (14 m, ±2.5 m), well over the
ship's roof; it comes lower only to rest and to dive at whoever hurt it.

**Glow:** the skin's glowing markings (baked from the original material into a white-on-black emissive map, so any colour
can be put on them) and the glow organ under the head cycle through the colours once every `ColourCycleSeconds` (40 s),
the same colour on every computer (from the network's shared clock). While angry the colours cycle 4× faster and pulse.
One soft light in the same colour lights what's under it. The framework's `Glow` setting defaults to **Map** for the
whale: with Auto, the framework turns the skin's emissive map off (no game material has the same shader features), and
only the organ glows.

## Settings

All in `nine78.gosswhale.cfg` (LethalConfig shows every one): Size (`ShipLengths`, `LengthMetres`), Flight
(`CruiseHeight`, `HeightDrift`, `ClimbSpeed`, `DiveSpeed`, `DiveDistance`), Resting (`RestEveryMin/Max`,
`RestTimeMin/Max`), Temper (`GrudgeSeconds`, `HitsOnMonsters`, `MonsterReach`, `BlastHits`, `BlastReach`,
`BlameRadius`, `CatchMissiles`), Looks (`GlowStrength`, `ColourCycleSeconds`, `GlowSaturation`, `AngryCycleSpeed`,
`GlowLight`, `LightBrightness`, `SwimStrength`). Monster Framework adds health (40), damage (40), speed, spawns
(`All = 12`, at most 1), glow mode and volume. The host's settings count.

## How it works

| Path | What |
|---|---|
| `src/GossWhale/Plugin.cs` | The monster spec (Neutral hunt style, power 0, outside) and every setting. |
| `src/GossWhale/GossWhaleMechanic.cs` | A `MonsterMechanic`: flying height, resting, anger and blame, sizing to the ship, glow colours and light, swim wave on the spine and fluke bones, falling when it dies. |
| `src/GossWhale/Patches.cs` | The two Harmony patches below. |
| `src/GossWhale/WhaleSelfTest.cs`, `WhaleSelfTest.Lan.cs` | Debug builds only: `--gw-test` solo, and its LAN half with Modpack Builder's `lan.py` (`--mb-lan-host` / `--mb-lan-join`). Never in a release; the packager checks. |
| `tools/prep_whale.py` | Blender: applies the body's Mirror and Subdivision, decimates the glow organ to 4,000 triangles, bakes where the skin glows into `whale_skin_emit.png`, renames `Bone.006` to `Head`, exports `model/Whale.fbx`. |
| `tools/cut_whale_sounds.py` | ffmpeg: cuts the Pixabay downloads into `idle_*.ogg` and `notice.ogg` (mono, about -18 LUFS, Vorbis, slow fades). The two songs are 3.7 s and 8.2 s, so each makes one clip (`--per-song 1 --idle-min 3`). |
| `tools/build.sh` | The asset bundle (Unity, through Monster Framework's `build_monster.sh`), then the DLL. |
| `tools/package_release.py` | Builds Release, checks there's no test code in the DLL, makes the Thunderstore-format zip. |

### Game methods it patches

| Method | Patch | Why |
|---|---|---|
| `Landmine.SpawnExplosion(Vector3 explosionPosition, …, float damageRange, int nonLethalDamage, …)` | Postfix | After every blast (landmines, Old Bird missiles, Easter eggs), on the whale's owner: if the game's code already hurt it (`MonsterAI.LastExplosionFrame`), only works out who to blame; if not, and the blast was within `BlastReach` of any part of its body, it takes `BlastHits` too. |
| `RadMechMissile.FixedUpdate()` | Postfix | With `CatchMissiles`: a missile inside the whale's body explodes there through `RadMechAI.StartExplosion`, the way it would on a wall. |

From Monster Framework it uses the Neutral hunt style, the `OnExplosion` mechanic hook and `MonsterAI.Provoke`
(the release needs Monster Framework 0.1.16 or later). It calls `EnemyAI.HitEnemyOnLocalClient` on monsters it strikes, and only on ones whose `enemyType.canDie` is set.

### Build

```sh
blender -b source/unzipped/source/whale.blend --python tools/prep_whale.py -- --out model   # whale_skin.png next to the .blend
python -I tools/cut_whale_sounds.py --song source/sounds/song-haunting-whale-song-515260.mp3 --song source/sounds/song-creepy-whale-song-sfx-494309.mp3 --aggro source/sounds/aggro-whale-sound-effect-390902.mp3 --out model --per-song 1 --idle-min 3
sh tools/build.sh
python -I tools/package_release.py
```

The build report should say the skin's glow comes from "the model's emissive map whale_skin_emit".

## Testing

`--gw-test` (Debug build, solo host, an outside moon) spawns a whale 35 m ahead of the player and checks it: registered,
spawned, has its mechanic, its length against the ship, floats at cruise height, has glowing parts, has spine and fluke
bones, hit box flies with it, glow changes colour, leaves the player alone, touch hurts nobody while calm, a blast
against its body hurts it, nobody to blame keeps it calm, angry at the player who set it off, everyone knows who, its
touch hurts that player for 40, comes down at the player, an Old Bird's blast makes it go after the Old Bird and it
heads for it, dies, falls. Modpack Harmonizer's outside hold removes an Old Bird spawned early in the day, so the test
profile sets its "Never hold" to RadMech.

LAN (two copies, host and joiner both with `--gw-test`): the host spawns a whale and sends the joiner its id, length,
hit box position and glow colour; the joiner checks it sees the same whale at the same size, height (within 1.5 m) and
colour; the joiner hits it once; on both copies it's angry at the joiner, chases the joiner and not the host, and its
touch hurts only the joiner; both see it die.

| Run | Date | Build | Result |
|---|---|---|---|
| 1 | 2026-12-17 | 0.1.0 dev | The test runner never started (it was on its own new object; moved to the plugin's). |
| 2 | 2026-12-17 | 0.1.0 dev | 2/3: the mechanic check ran a frame before the framework made the mechanic. |
| 3 | 2026-12-17 | 0.1.0 dev, Glow = Map | 19/19, but the whale was 39.8 m long: the ship measure counted the hidden 79.6 m `FallOffShip` box. |
| 4 | 2026-12-17 | 0.1.0 | **19/19.** Ship 23.8 m, whale 11.9 m, 12.7 m up; markings glowed magenta then yellow. No Old Bird spawned, so that check was skipped. |
| 5 | 2026-12-17 | 0.1.1 (sounds), framework 0.1.14 | **19/19.** Sounds loaded (idle ×2, notice ×1); Glow = Map by default; ship 23.8 m, whale 11.9 m, 14.0 m up. Old Bird check skipped again. |
| LAN 1 | 2026-12-17 | 0.1.1 + LAN test | Host 8/8, joiner 9/9, but the joiner saw it 2.8 m lower (its drift used each computer's own clock). |
| LAN 2 | 2026-12-17 | 0.1.2 | **Host 8/8, joiner 9/9.** Same height on both (13.8 m). |
| 7 | 2026-12-17 | 0.1.2 | **21/21**, the Old Bird checks included (it went after the Old Bird and closed in, 65 → 61 m). |

Pictures and the GW lines are in `test-logs/` (run4, run5, run7, lan1, lan2). The later pictures were taken from inside the
ship, so they don't show the whale. Not yet tested: a real missile flying into it (the blame was tested with the blast),
two people playing, and the sounds by ear in the game (the clips were checked for level; the self-test doesn't listen).

## Credits

- Model: "Whale" by chakib2456 (https://sketchfab.com/3d-models/whale-93f64a510ae54502ac1a512874a62ebe), licensed under
  CC BY 4.0 (https://creativecommons.org/licenses/by/4.0/). Changes: the mirrored, subdivided body made into one mesh,
  the glow organ simplified, the head bone renamed, the skin's glow baked into a mask, recoloured and animated in the game.
- Sounds: "Haunting Whale Song" and "Creepy Whale Song SFX" by DRAGON-STUDIO, and "WHALE sound effect - no copyright" by
  RibhavAgrawal, from Pixabay (https://pixabay.com/sound-effects/), under the Pixabay Content License (free to use in a
  game; the sounds can't be sold or shared on their own). Cut, faded and evened out in loudness.

## Licence

Code: GPL-3.0 (see LICENSE). The model keeps its own CC BY 4.0 licence.
