# Monster Framework

A Lethal Company (v81) base for monster mods. A monster mod fills in one `MonsterSpec` (its rigged model, health, damage,
speed, where and how often it spawns, how it hunts, and its own mechanic) and calls `Api.Register`. The framework does the
rest:

- builds the game monster (a real `EnemyAI`, network prefab, scan node, terminal bestiary entry, spawn weights);
- **moves the model without animations**: a step bob, leaning into runs and turns, breathing, a lunge when it strikes, a
  flinch when hit, a shiver when stunned, the head bone turned towards its prey, and toppling over when it dies;
- runs **the shared damage system** for its monsters (health in hits, hits from any weapon, healing, events);
- gives every monster its own **settings** (health, damage, speed, spawns, count, power level), shown in **LethalConfig**;
- gives every monster a **Coroner** death line;
- hooks every monster into **Extermination Crew**: it counts for clearing a moon, has a drop tier and leaves a body.

On its own it adds no monsters. It is a library: install it with the monster mods that need it.

## Making a monster

The quick way (run in this repo's framework/ folder; the new monster gets its own folder in monsters/):

```sh
python -I tools/new_monster.py "Bog Lurker" --health 4 --damage 35 --where Inside --style Ambusher --spawns "All = 15"
# put the rigged model (.fbx), its textures (.png) and its sounds (.wav or .ogg, named by event: idle_1.ogg, notice.ogg, die.ogg...) in ../monsters/BogLurker/model/
cd ../monsters/BogLurker && sh tools/build.sh
```

Then add its project to the solution at the repo root (`dotnet sln MonsterMods.sln add monsters/BogLurker/src/BogLurker/BogLurker.csproj`).

`tools/build_monster.sh` builds the asset bundle with Unity 2022.3.62f2 (HDRP), making each of the model's materials
HDRP/Lit with its own textures; `MonsterBundleBuilder.cs` (in `unity/`) is the editor script it runs. The model needs no
animations, no colliders and no scripts.

What the builder does by default (since 0.1.23; see Memory below for why):

| What | Default | To change it |
|---|---|---|
| Texture size | at most 1024 px on the longest side; compressed, mipmaps on, not readable | a fourth argument to `build_monster.sh` in the monster's `tools/build.sh`: `256`, `512`, `1024`, `2048` or `4096` (Unity gets it as `-monsterTexture`). 2048 takes four times the memory. |
| Names in the bundle | the prefab `Monster`, each sound by its file name, each texture `tex/<name>`, each material `mat/<name>` (`mat/Monster_<the model's material name>`), each mesh `mesh/<name>` | a second asset that would take a name already used goes in unnamed; the build report says so |
| Mesh | a copy of the model file's mesh saved as its own asset, readable (the rig rebuild and Extermination Crew's bodies read it); the model file stays out of the bundle | |
| Sounds | up to 2 s: Decompress On Load; longer: Compressed In Memory (decoded as it plays) | `LongSound` in the builder |
| Bundle | LZ4 (chunk-based), so one asset can be read without unpacking the rest | |

`MonsterBuild/build-report.txt` (printed at the end of the build) lists the texture size, every name given, each sound
with its length and how it is kept, and what each material was made from.

Glow: a texture named `*glow*`, `*emiss*` or `*emission*` (or the material's own
emissive map) becomes the emissive map; with a `glow.txt` in `model/` (`from=bright`) the builder makes one from the
texture's bright, coloured parts instead. Metal and smoothness: the material's metallic map or a picture named `*metal*`,
`*rough*` or `*_orm*` becomes an HDRP mask map (glTF packing by default, grey = metal only; `mask=gltf|unity|grey|off` in
`glow.txt`). If its head is at the back (Blender and Unity disagree about forward), the framework
turns it around by itself; `ModelTurn` turns it by hand.

`example/` holds a complete example monster, the Scuttler: `example/model/` is made by `tools/blender_test_creature.py`
(a rigged four-legged creature, no animations), `example/src/Scuttler/` is the mod.

### Gait (0.1.16)

`Gait` picks how the body moves: `Classic` (default, the first motion: a bob every step, a sway, a lean), `Walk` (two legs, from human gait data: Froude-scaled stride, the body rising and falling twice a stride, side sway, lean into acceleration and turns, and leg and arm bones swung through measured joint angles when the rig has them, found by name: thigh/upleg, shin/calf, foot, upperarm, forearm, with .L/.R, _l/_r or Left/Right), `Swim` (no steps; banks into turns) or `Hover` (tilts into acceleration and turns, springy settle), or `Shuffle` (0.1.17: a short, hunched, alien shuffle with a rippling back, a looping, scanning, listening head, half-coordinated arms, rippling fingers and a lagging, pulsing proboscis chain of bones named tube/trunk/proboscis). The sources are in `Gait.cs` and `Shuffle.cs`.

### The spec

| Field | Default | What it does |
|---|---|---|
| `Name` | (required) | Scan, bestiary, Coroner, settings. Must not be another monster's name (the Thumper's own name is "Crawler"): a clash is logged as an error. |
| `Model`, `ModelScale`, `ModelTurn` | | The rigged model (from your bundle); its size sets the hit box, scan node, eye height and navigation size. |
| `ModelSize` | 0 (off) | Scales the model so its longest side, as drawn, is this many metres (after the rig rebuild and stray parts). |
| `DoubleSided` | true | Draws both sides of every face (models from Sketchfab/glTF often have faces wound the wrong way). |
| `MaxMetal`, `MaxSmoothness` | 1, 1 (off) | The most metal and smoothness any part gets. For a model marked metal all over by mistake (a glTF metal factor lost in conversion): in the game's dark rooms it shows mostly reflections. |
| `AlphaClip` | true | Cuts parts out where their base picture is see-through (feathers, hair, cloth cards), when at least a tenth of it is. |
| `HiddenMaterials` | none | Materials not drawn at all, by their whole name or its end, case ignored (helper shapes that came out solid). |
| `Health` | 3 | Hits to kill it with a shovel. Setting. |
| `Damage`, `AttackCooldown` | 30, 1.2 s | Damage per hit on a player (100 = full health). Setting. |
| `Strike` | null (0.35 m, 18°, 0.4 s) | The strike when it hits (0.1.19): `new Strike { Distance, Angle, Seconds, Windup, Arms }`. `Windup` (0-0.6 of the time) draws back first, then strikes fast and recovers slower; `Arms` swings a Shuffle rig's upper arms forward (degrees) and straightens its elbows. With `Gait.Shuffle` the gait's sway, twist, spine wave and arm swing give way while it strikes. Null keeps the old lunge, and a Shuffle monster without one moves exactly as before. |
| `Speed`, `ChaseSpeed` | 3.5, 6.5 | Roaming and chasing speed. Setting (multiplier). |
| `SightRange` | 20 m | How far it sees. It also notices anyone within 5 m whichever way it faces. |
| `LoseSightAfter` | 6 s | A chase ends this long after it last saw its target. |
| `Where` | Inside | Inside, Outside or Daytime. |
| `Spawns` | `All = 20` | `moon = weight` pairs: All, Vanilla, Modded, a vanilla moon (`Experimentation`) or a modded moon's name. Setting. |
| `PowerLevel`, `MaxCount` | 1, 2 | Its share of a moon's monster budget, and how many at once. Settings. |
| `Behaviour` | `HuntStyle.Hunter` | Hunter (roams, chases what it sees), Ambusher (waits still until someone comes close), Skittish (chases, but runs away for 4 s each time it's hurt), Neutral (leaves everyone alone; goes after whoever hurts it, the latest attacker first; other monsters don't hunt it). |
| `Mechanic` | null | Its own mechanic: a class deriving from `MonsterMechanic`. |
| `DeathLine` | "Was killed by a {Name}." | Coroner's line. |
| `DropTier` | -1 | Extermination Crew drop tier 0 to 4; -1 = from the power level (≤1: 1, ≤2: 2, ≤3: 3, more: 4). |
| `Description` | | The terminal bestiary text. |
| `Sounds` | | Event name → clips (`MonsterSounds.FromBundle(bundle)` reads a bundle's clips by name). See Sounds below. |
| `Roar`, `Hurt`, `Die`, `Attack` | | Older single sounds; the same as `Sounds["notice"]`, `["hurt"]`, `["die"]`, `["attack"]`. |
| `SoundVolume`, `SoundRange` | 1, 30 m | Loudness (also a live setting, 0 to 2) and how far away it's heard. |
| `IdleEvery`, `IdleEveryMax` | 8, 16 s | An idle sound every this many seconds (random in between). |
| `SoundsAttractMonsters` | false | Its sounds are noises the game's hearing monsters (Eyeless dogs) react to. |
| `Prey`, `PreyHitEvery` | false, 1 s | Other monsters hunt it the way they hunt players; a hunting monster touching it, or within reach of it (1.2 m plus both monsters' radii), takes one hit off it per this many seconds (0: nothing, its mechanic's `OnTouchedByHunter` decides). |
| `HuntedBy` | "" | Prey only: just these monsters hunt it (class names like `ForestGiantAI`, or framework monster names, separated by commas). Empty: the `Hunters` setting. |
| `Flies`, `FlightClearance`, `TurnRate` | false, 3 m, 120°/s | A flier: no navigation mesh; `Flight` moves it through the air where its mechanic says (use `Behaviour = Custom`). It falls to the ground when it dies. |

### A mechanic

```csharp
public class LurkerMechanic : MonsterMechanic
{
    public override void OnHurt(int damage, PlayerControllerB by) { if (Api.HealthOf(Monster) == 1) Monster.SpeedBoost = 1.5f; }
}
```

One mechanic is made for each monster on every computer. `OnSpawn`, `OnUpdate` (every frame, every computer),
`OnOwnerInterval` (five times a second on the owner, after the framework's own decision; return true to steer it yourself),
`OnHitPlayer(player, ref damage)` (the hit player's computer; return false to cancel), `OnHurt`, `OnDeath`,
`OnMessage(code, value)`: two numbers a mechanic sends with `Monster.SendToAll(code, value)` (every computer, the sender too)
or `Monster.SendToServer(code, value)` (the host only), `OnExplosion(distance)` (the owner, after a blast's hits; the game
doesn't say who caused it), and `OnTouchedByHunter(enemy)` (prey with `PreyHitEvery` 0).

`Behaviour = HuntStyle.Custom` turns the framework's own roaming, chasing and fleeing off: `OnOwnerInterval` decides
everything (its return value doesn't matter). Hits, health, sounds, contact damage on players (cancel it in `OnHitPlayer`)
and the model's motion still work.

### Fliers

`Flies = true` (with `Behaviour = Custom`): the monster's navigation agent stays off and `Monster.Flight` moves it. On the
owner, `Flight.FlyTo(point, speed)`, `Hover()`, `Clearance` (the least room under it; lower it to dive at something on the
ground), `Altitude`, `Velocity`; `Flight.GroundBelow(point)`; `Place(point)` (call on every computer, from a message, to move
it at once). It climbs over what's ahead, keeps above the ground, sinks slowly while stunned, and falls when it dies. The
model pitches and banks with its flight (`Motion`); `Motion.LookAt` points the head at a mechanic's own target.

### Sounds

Name each clip by its event; a number after it (`idle_2`) makes it one of several, picked at random. Standard events,
from how many sounds each vanilla monster has (most have 9 to 20 clips, 2 to 7 variations per situation):

| Event | When | Played on |
|---|---|---|
| `idle` | every `IdleEvery` to `IdleEveryMax` seconds while alive | everyone |
| `move` | a loop (footsteps, hovering), louder the faster it moves; silent when still | everyone |
| `notice` | it spots a player and starts a chase | everyone |
| `attack` | it strikes a player | everyone |
| `hurt` | it's hit | everyone |
| `stun` | it's stunned | everyone |
| `die` | it dies | everyone |

Aliases: roar/spot/alert/aggro/angry → notice, hit → hurt, death/dead → die, ambient → idle, footsteps/walk/hover/loop →
move, stunned → stun. Any other name is a custom event for a mechanic: `Monster.PlaySound("resurrect")` or
`Api.PlaySound(enemy, "name")`. An event with no clips is silent. Clips play from the monster, on the game's walkie-talkies
too; attack and hurt on its effects source, the rest on its voice.

### Prey

`Prey = true` makes other monsters hunt it. Framework monsters that aren't prey and deal damage go after it when nobody is in
sight; of the game's monsters, those listed in the `Prey` › `Hunters` setting do (by class name; default: Thumper, Bracken,
Bunker spider, Nutcracker, Masked, Butler, Hygrodere, Coil-head, Baboon hawk, Kidnapper fox, Maneater, Forest keeper; not the
Eyeless dogs, which hunt by sound). Each hunter steers toward the nearest prey it can see within `SightRange` (20 m),
unless it's following a player who is closer. Touching prey, or coming within reach of it (1.2 m plus both radii, 2.5 m of height), takes a hit off it every `PreyHitEvery` seconds, applied on the prey's owner. A prey's own
`HuntedBy` list narrows that to the monsters it names (game monsters it names are steered for it even when they aren't in
`Hunters`). A flying prey is hunted from the ground under it.

A framework monster can hunt the game's monsters too, from its mechanic: `Api.MonstersNear(point, range, filter)`,
`Api.KindOf(enemy)` / `Api.IsKind(enemy, "BaboonBirdAI, DoublewingAI")`, and `Api.HurtMonster(enemy, amount)` (the game's
own hit for its monsters, the shared damage system for framework ones).

## Public API (`MonsterFramework.Api`)

Hard-depend on `nine78.monsterframework`. Best-effort stability: documented, may change before 1.0.

- `Register(plugin, spec)` → `MonsterType` (its `EnemyType`, `Prefab`, `Size`; `SetModel(go)` to swap the model before spawning).
- `Monsters`, `IsFrameworkMonster(enemy)`.
- The shared damage system: `Damage(enemy, amount, by)`, `Heal(enemy, amount)`, `HealthOf`, `MaxHealthOf`.
- Events: `MonsterSpawned`, `MonsterHurt(monster, damage, by)`, `MonsterKilled`, `PlayerHit(monster, player, damage)`.
  A listener that throws is logged and skipped.
- Sounds: `PlaySound(enemy, event)`. Prey: `IsPrey(enemy)`. Strikes: `Strike(enemy)` plays its `Strike` for everyone (for a
  mechanic's own attacks; hits on players strike by themselves).
- Other monsters: `MonstersNear(point, range, filter)`, `KindOf(enemy)`, `IsKind(enemy, kinds)`, `HurtMonster(enemy, amount)`.
- Memory (0.1.23, see below): `TypeOf(enemyType)`, `MaterialsOf(type)`, `TexturesOf(type)`, `CanFree(type)`,
  `EnsureLoaded(type)`, `Keep(type)`, `IsKept(type)`.
- `MonsterAI` (the monster): `Type`, `Mechanic`, `MaxHealth`, `Target`, `SpeedBoost`, `PlaySound(event)`, `SendToAll`, `SendToServer`.

## Memory (0.1.23)

A monster's textures are in memory for the whole session, met or not. The framework doesn't free them itself; it gives a
mod that does (a lazy-loader) what it needs to do it safely:

| Call | What it answers or does |
|---|---|
| `Api.TypeOf(EnemyType)` | The framework's `MonsterType` for a game `EnemyType`, or null. |
| `Api.MaterialsOf(type)` | The materials the type is drawn with: made by the framework on the game's HDRP/Lit and shared by every monster of the type (and by types made from the same model). |
| `Api.TexturesOf(type)` | The textures in those materials (`_BaseColorMap`, `_NormalMap`, `_MaskMap`, `_EmissiveColorMap`), as they are now. |
| `Api.CanFree(type)` | True when the framework can bring every one of them back: each is in the monster's open bundle under `tex/<name>` (a bundle built with 0.1.23 or later) and nobody called `Keep`. False for the released monsters until their bundles are rebuilt. Whether a monster of the type, or its body, is around is for the caller to check. |
| `Api.EnsureLoaded(type)` | Loads again whatever was freed (`bundle.LoadAsset` by name) and puts the new textures into the materials; returns how many, and writes one log line when it did anything. A texture still in memory comes back as the same object, so calling it when nothing is missing changes nothing. |
| `Api.Keep(type)`, `Api.IsKept(type)` | Marks a type as never to be freed (`CanFree` answers false). For a monster whose mechanic holds textures of its own. |

How a lazy-loader uses it: in orbit, for each type with `CanFree` and none of its monsters around,
`Resources.UnloadAsset` on each of `TexturesOf`; before the type can be seen, `EnsureLoaded`. The framework calls
`EnsureLoaded` itself when one of its monsters spawns (`MonsterAI.Start`), but only for a type some mod has asked about, so
a pack without such a mod pays nothing. A mod that shows a monster another way (a picture, a plush) calls it first.

How it works (`TypeAssets.cs`): the first time a type is asked about, its prefab's materials and their textures are
listed, and the loaded bundle that holds all of those textures by name is found (loading a texture that is in memory
returns the same object, which tells the monster's bundle from another with a like-named texture). Nothing is read at
start-up. A glow map the glow check turned off is taken off the list, so it isn't put back. The monster's plugin must
keep its bundle open (the template never unloads it).

Not covered: textures a mechanic holds in its own fields, and the mesh (the rig rebuild makes its own copy at run time).

## How it works

- **Monsters** (`MonsterType.cs`): an `EnemyType` and a network prefab made in code (LethalLib `CreateNetworkPrefab`) holding
  a `NavMeshAgent`, a trigger collider with `EnemyAICollisionDetect` on the Enemies layer, a scan node, an eye, two audio
  sources and `MonsterAI`. Spawns are registered with LethalLib's `Enemies.RegisterEnemy` (with a terminal node and keyword).
  The model is copied in switched on, its Animators and colliders removed, its materials made again on the game's own
  HDRP/Lit (a bundle's copy of the shader can draw magenta), and it's measured to size everything else.
- **Rig at 1:1 scale** (`Rig.cs`, since 0.1.1): before it's measured, every transform of the model gets scale 1 (same place
  and facing, bones in their bind pose), the scale goes into copies of its meshes (vertices, normals, tangents, shape keys,
  in metres) and the bind poses are worked out again, all in double precision. Models converted from glTF/Sketchfab carry
  their size in nested node and bone scales (raw sizes up to 556,000 units, fitted by a scale of 0.0000045); Unity treats
  such tiny scales as zero when it inverts a transform, so the graphics card skinned those meshes to a point or to spikes
  while `BakeMesh` (what the fit measured) still showed a 2.5 m body (render check run 8). A mesh that isn't readable keeps
  the old path (`MonsterType.ToBindPose`).
  Since 0.1.2 each skinned part is drawn with four bone weights a vertex (`SkinnedMeshRenderer.quality = Bone4`): the game's
  quality setting skins with two, while `BakeMesh` measures with the mesh's four. The model is stood up by the quarter turn
  that best carries all its bones from the bind pose to the file's own pose (least squares over the 24 quarter-turn
  facings). Since 0.1.3 that fit uses only the bones that move vertices (helper and root bones can sit metres away), and
  falls back to the top-bone-to-head line when the file's pose isn't the bind pose turned (fit above 1.0); a part more than 4
  times the skeleton's size, or more than 2 skeleton sizes from the bones it hangs on, is switched off as a stray (never the
  part with most vertices), with a warning. `ModelSize` scales a model to a longest side in metres after all this, and
  `DoubleSided` (default on) draws both sides of every face.
  Since 0.1.4 faces wound against their own normals are turned to match them, and a rig with foot or toe bones is never stood
  up with its feet above the lowest quarter of its skeleton.
- **AI** (`MonsterAI.cs`, an `EnemyAI`): three states (roam with the game's search routine, chase, flee). The owner decides;
  every computer moves the model. No RPCs of its own: it uses the game's state, hit and kill RPCs, plus one named message
  (`MonsterFramework.Lunge`) so everyone sees a strike, one for sounds (`MonsterFramework.Sound`: event and clip, so
everyone hears the same clip) and one for mechanics (`MonsterFramework.Mech`). Clients send to the host, which passes them on. Spawned copies get their `hideFlags` cleared (LethalLib marks its
  template hidden, which would keep monsters out of `FindObjectsOfType`).
- **Damage**: `HitEnemy` takes `force` hits of health on every computer; the owner kills it at 0. A hit on a player happens
  on that player's computer (`OnCollideWithPlayer` → `DamagePlayer`, cause Mauling), once per cooldown.
- **Motion** (`Motion.cs`): moves only the model holder and the head bone, from how fast the monster moves and turns.
- **Named messages** (`Net.cs`): the three messages above; the host passes each on to everyone else.
- **Hooks** (`Hooks.cs`, all soft dependencies, touched only from `NoInlining` methods when installed):
  - Coroner: `API.Register` per monster; the line is added to Coroner's loaded language tables; before a deadly hit,
    `API.SetCauseOfDeath` on the victim's computer.
  - Extermination Crew: `Api.SetTier` and `Api.AlwaysCount` per monster.
  - EverythingCanDie Alternative: a postfix on its own per-monster switch `Plugin.IsModEnabledForEnemy` answers no for
    framework monsters, so it doesn't take over their health (it set them to 999 and despawned the corpse). Nothing else of
    it changes and its config is never written.
  - LethalConfig (`LethalConfigSupport.cs`) and LobbyCompatibility (`LobbyCompat.cs`, everyone needs it, minor version).

### Game methods patched

| Method | Kind | Why |
|---|---|---|
| `StartOfRound.Start` | postfix | registers the named message; checks for name clashes once |
| `StartOfRound.OnDestroy` | postfix | unregisters the named message |
| `EverythingCanDieAlternative.Plugin.IsModEnabledForEnemy` | postfix | only when that mod is installed (see above) |
| `DoAIInterval` of each class in the `Prey` › `Hunters` setting (`CrawlerAI`, `FlowermanAI`...), and of classes a prey names in `HuntedBy` | postfix | steers that monster toward prey it sees; does nothing while no prey is alive |
| `EnemyAI.SetClientCalculatingAI` | prefix | fliers only: keeps their navigation agent off (the game switches it on every frame); everything else untouched |
| `RoundManager.FinishGeneratingLevel` | postfix | with `WarmUpWhileLanding`: gets every framework monster ready while the ship lands (`Warmup.cs`) |

`MonsterAI` overrides `EnemyAI.Awake`, `Start`, `Update`, `DoAIInterval`, `OnCollideWithPlayer`, `OnCollideWithEnemy`, `HitEnemy`, `KillEnemy` and `OnDestroy` on
its own monsters only.

## Testing

A Debug build has a game self-test (`--mf-test`, never in a release): two stand-in monsters made of plain shapes, plus every
other registered monster mod's monster. Runs with the Core essentials, Blame Finder, Coroner, Extermination Crew 0.2.0 and
EverythingCanDie Alternative 1.1.83.

| Date | Run | Result |
|---|---|---|
| 2026-12-10 | Solo, Experimentation: two stand-ins, the Scuttler example and a monster made with `tools/new_monster.py` (an Ambusher) | 63/63; no Monster Framework errors in Blame Finder |
| 2026-12-10 | LAN, two copies on one PC, with the Scuttler | host 42/42, joiner 5/5 (sees the monsters move, kills one with its hits); only difference one dropped scrap counted at a different moment |

For every other monster's real model the self-test also checks (since 0.1.1): the baked vertices make a solid shape of a
sensible size standing on the monster's spot; Unity's own box for each skinned part (from the bone matrices it skins with)
agrees with the baked vertices and no part is squashed to a point; and each portrait is aimed at the drawn mesh's centre
(near the middle of the screen, most of its box in view, no wall between). Portraits stand back far enough for the box to
fit, set the game's own camera pitch (`cameraUp`; before, every picture was level) and hide other monsters and loose items
while they're taken.
Since 0.1.2 it also reads back what the graphics card really draws: each skinned part's GPU vertex buffer
(`SkinnedMeshRenderer.GetVertexBuffer`) is compared with `BakeMesh` by the distances between pairs of vertices (whatever space
the buffer is in), once with the game's own skin quality (a FACT line, as evidence) and once as the framework leaves it (the
check). Since 0.1.3: no skinned part strays from the bones it hangs on (size and distance against the skeleton); the head
check uses the framework's own turn-around rule (no more than a tenth of the model's length behind the middle); a FACT gives
how many faces of each part are wound the way their normals point; and the Extermination Crew body copies no switched-off part.

Not yet tested: 0.1.23's builder changes (no bundle has been rebuilt with them yet) and its memory API (it compiles; freeing
and bringing back a monster's textures hasn't been run in the game); a two-player game by hand; a model made by someone else; outside and daytime monsters on their own moons
(outside, Modpack Harmonizer holds monsters a mod brings out before 11:00).

## License

MIT.
