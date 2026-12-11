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

The quick way (this repo's tools, run from a folder holding both this repo and the new monster's):

```sh
python -I tools/new_monster.py "Bog Lurker" --health 4 --damage 35 --where Inside --style Ambusher --spawns "All = 15"
# put the rigged model (.fbx), its textures (.png) and its sounds (.wav or .ogg, named by event: idle_1.ogg, notice.ogg, die.ogg...) in ../monster-bog-lurker/model/
cd ../monster-bog-lurker && sh tools/build.sh
```

`tools/build_monster.sh` builds the asset bundle with Unity 2022.3.62f2 (HDRP), making each of the model's materials
HDRP/Lit with its own textures; `MonsterBundleBuilder.cs` (in `unity/`) is the editor script it runs. The model needs no
animations, no colliders and no scripts. Glow: a texture named `*glow*`, `*emiss*` or `*emission*` (or the material's own
emissive map) becomes the emissive map; with a `glow.txt` in `model/` (`from=bright`) the builder makes one from the
texture's bright, coloured parts instead. Metal and smoothness: the material's metallic map or a picture named `*metal*`,
`*rough*` or `*_orm*` becomes an HDRP mask map (glTF packing by default, grey = metal only; `mask=gltf|unity|grey|off` in
`glow.txt`). If its head is at the back (Blender and Unity disagree about forward), the framework
turns it around by itself; `ModelTurn` turns it by hand.

`example/` holds a complete example monster, the Scuttler: `example/model/` is made by `tools/blender_test_creature.py`
(a rigged four-legged creature, no animations), `example/src/Scuttler/` is the mod.

### The spec

| Field | Default | What it does |
|---|---|---|
| `Name` | (required) | Scan, bestiary, Coroner, settings. Must not be another monster's name (the Thumper's own name is "Crawler"): a clash is logged as an error. |
| `Model`, `ModelScale`, `ModelTurn` | | The rigged model (from your bundle); its size sets the hit box, scan node, eye height and navigation size. |
| `Health` | 3 | Hits to kill it with a shovel. Setting. |
| `Damage`, `AttackCooldown` | 30, 1.2 s | Damage per hit on a player (100 = full health). Setting. |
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
| `Prey`, `PreyHitEvery` | false, 1 s | Other monsters hunt it the way they hunt players; a hunting monster touching it takes one hit off it per this many seconds (0: nothing, its mechanic's `OnTouchedByHunter` decides). |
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
unless it's following a player who is closer. Touching prey takes a hit off it every `PreyHitEvery` seconds. A prey's own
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
- Sounds: `PlaySound(enemy, event)`. Prey: `IsPrey(enemy)`.
- Other monsters: `MonstersNear(point, range, filter)`, `KindOf(enemy)`, `IsKind(enemy, kinds)`, `HurtMonster(enemy, amount)`.
- `MonsterAI` (the monster): `Type`, `Mechanic`, `MaxHealth`, `Target`, `SpeedBoost`, `PlaySound(event)`, `SendToAll`, `SendToServer`.

## How it works

- **Monsters** (`MonsterType.cs`): an `EnemyType` and a network prefab made in code (LethalLib `CreateNetworkPrefab`) holding
  a `NavMeshAgent`, a trigger collider with `EnemyAICollisionDetect` on the Enemies layer, a scan node, an eye, two audio
  sources and `MonsterAI`. Spawns are registered with LethalLib's `Enemies.RegisterEnemy` (with a terminal node and keyword).
  The model is copied in switched on, its Animators and colliders removed, its materials made again on the game's own
  HDRP/Lit (a bundle's copy of the shader can draw magenta), and it's measured to size everything else.
- **AI** (`MonsterAI.cs`, an `EnemyAI`): three states (roam with the game's search routine, chase, flee). The owner decides;
  every computer moves the model. No RPCs of its own: it uses the game's state, hit and kill RPCs, plus one named message
  (`MonsterFramework.Lunge`) so everyone sees a strike, one for sounds (`MonsterFramework.Sound`: event and clip, so
everyone hears the same clip) and one for mechanics (`MonsterFramework.Mech`). Clients send to the host, which passes them on. Spawned copies get their `hideFlags` cleared (LethalLib marks its
  template hidden, which would keep monsters out of `FindObjectsOfType`).
- **Damage**: `HitEnemy` takes `force` hits of health on every computer; the owner kills it at 0. A hit on a player happens
  on that player's computer (`OnCollideWithPlayer` → `DamagePlayer`, cause Mauling), once per cooldown.
- **Motion** (`Motion.cs`): moves only the model holder and the head bone, from how fast the monster moves and turns.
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

Not yet tested: a two-player game by hand; a model made by someone else; outside and daytime monsters on their own moons
(outside, Modpack Harmonizer holds monsters a mod brings out before 11:00).

## License

MIT.
