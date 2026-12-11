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
# put the rigged model (.fbx), its textures (.png) and any sounds (roar/hurt/die/attack .wav or .ogg) in ../monster-bog-lurker/model/
cd ../monster-bog-lurker && sh tools/build.sh
```

`tools/build_monster.sh` builds the asset bundle with Unity 2022.3.62f2 (HDRP), making each of the model's materials
HDRP/Lit with its own textures; `MonsterBundleBuilder.cs` (in `unity/`) is the editor script it runs. The model needs no
animations, no colliders and no scripts. If its head is at the back (Blender and Unity disagree about forward), the framework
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
| `Where` | Inside | Inside, Outside or Daytime. |
| `Spawns` | `All = 20` | `moon = weight` pairs: All, Vanilla, Modded, a vanilla moon (`Experimentation`) or a modded moon's name. Setting. |
| `PowerLevel`, `MaxCount` | 1, 2 | Its share of a moon's monster budget, and how many at once. Settings. |
| `Behaviour` | `HuntStyle.Hunter` | Hunter (roams, chases what it sees), Ambusher (waits still until someone comes close), Skittish (chases, but runs away for 4 s each time it's hurt). |
| `Mechanic` | null | Its own mechanic: a class deriving from `MonsterMechanic`. |
| `DeathLine` | "Was killed by a {Name}." | Coroner's line. |
| `DropTier` | -1 | Extermination Crew drop tier 0 to 4; -1 = from the power level (≤1: 1, ≤2: 2, ≤3: 3, more: 4). |
| `Description` | | The terminal bestiary text. |
| `Roar`, `Hurt`, `Die`, `Attack` | | Sounds: on spotting a player, when hit, on dying, on striking. |

### A mechanic

```csharp
public class LurkerMechanic : MonsterMechanic
{
    public override void OnHurt(int damage, PlayerControllerB by) { if (Api.HealthOf(Monster) == 1) Monster.SpeedBoost = 1.5f; }
}
```

One mechanic is made for each monster on every computer. `OnSpawn`, `OnUpdate` (every frame, every computer),
`OnOwnerInterval` (five times a second on the owner, after the framework's own decision; return true to steer it yourself),
`OnHitPlayer(player, ref damage)` (the hit player's computer; return false to cancel), `OnHurt`, `OnDeath`.

## Public API (`MonsterFramework.Api`)

Hard-depend on `nine78.monsterframework`. Best-effort stability: documented, may change before 1.0.

- `Register(plugin, spec)` → `MonsterType` (its `EnemyType`, `Prefab`, `Size`; `SetModel(go)` to swap the model before spawning).
- `Monsters`, `IsFrameworkMonster(enemy)`.
- The shared damage system: `Damage(enemy, amount, by)`, `Heal(enemy, amount)`, `HealthOf`, `MaxHealthOf`.
- Events: `MonsterSpawned`, `MonsterHurt(monster, damage, by)`, `MonsterKilled`, `PlayerHit(monster, player, damage)`.
  A listener that throws is logged and skipped.
- `MonsterAI` (the monster): `Type`, `Mechanic`, `MaxHealth`, `Target`, `SpeedBoost`.

## How it works

- **Monsters** (`MonsterType.cs`): an `EnemyType` and a network prefab made in code (LethalLib `CreateNetworkPrefab`) holding
  a `NavMeshAgent`, a trigger collider with `EnemyAICollisionDetect` on the Enemies layer, a scan node, an eye, two audio
  sources and `MonsterAI`. Spawns are registered with LethalLib's `Enemies.RegisterEnemy` (with a terminal node and keyword).
  The model is copied in switched on, its Animators and colliders removed, its materials made again on the game's own
  HDRP/Lit (a bundle's copy of the shader can draw magenta), and it's measured to size everything else.
- **AI** (`MonsterAI.cs`, an `EnemyAI`): three states (roam with the game's search routine, chase, flee). The owner decides;
  every computer moves the model. No RPCs of its own: it uses the game's state, hit and kill RPCs, plus one named message
  (`MonsterFramework.Lunge`) so everyone sees a strike. Spawned copies get their `hideFlags` cleared (LethalLib marks its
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

`MonsterAI` overrides `EnemyAI.Awake`, `Start`, `Update`, `DoAIInterval`, `OnCollideWithPlayer`, `HitEnemy` and `KillEnemy` on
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
