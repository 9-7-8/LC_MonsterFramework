using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx;
using GameNetcodeStuff;
using UnityEngine;

namespace MonsterFramework
{
    /// <summary>Where a monster lives.</summary>
    public enum Where { Inside, Outside, Daytime }

    /// <summary>How a monster goes about hunting. Its own mechanic (<see cref="MonsterMechanic"/>) comes on top.</summary>
    public enum HuntStyle
    {
        /// <summary>Roams, and chases any player it sees until it loses them.</summary>
        Hunter,
        /// <summary>Stays still until a player comes close, then charges.</summary>
        Ambusher,
        /// <summary>Roams and chases, but runs away for a while each time it's hurt.</summary>
        Skittish,
        /// <summary>Leaves everyone alone: never chases a player it sees and never goes after prey. When something hurts it, it
        /// goes after whoever did (a player: the framework's chase, retargeting to the latest attacker; anything else, such as
        /// an explosion or a monster: up to its mechanic, see <see cref="MonsterMechanic.OnExplosion"/>). Which touches hurt
        /// players is up to its mechanic too (<see cref="MonsterMechanic.OnHitPlayer"/>). Other monsters don't hunt it.</summary>
        Neutral,
        /// <summary>The framework makes no decisions for it: no roaming, chasing or fleeing, and it doesn't go after prey. Its
        /// mechanic decides everything in <see cref="MonsterMechanic.OnOwnerInterval"/> (for a flier, through
        /// <see cref="Flight"/>). Hits, health, sounds, contact damage and the model's motion still come from the framework.</summary>
        Custom,
    }

    /// <summary>Everything a new monster needs. Fill it in, then call <see cref="Api.Register"/> from your plugin's Awake.
    /// Health, damage, speed and spawns become settings (LethalConfig too) with these values as their defaults.</summary>
    public class MonsterSpec
    {
        /// <summary>The monster's name: shown on its scan, in the bestiary, on Coroner's report and in the settings.</summary>
        public string Name;
        /// <summary>The rigged model (from your asset bundle). It needs no animations: the framework moves it.</summary>
        public GameObject Model;
        /// <summary>Turns the model around its up axis, in degrees, if it doesn't face forward (+Z, Unity's forward) on its own.</summary>
        public float ModelTurn = 0f;
        /// <summary>Scales the model.</summary>
        public float ModelScale = 1f;
        /// <summary>Hits to kill it with a shovel (a shovel hit is 1, a shotgun blast more).</summary>
        public int Health = 3;
        /// <summary>Damage per hit on a player (100 = a full-health player).</summary>
        public int Damage = 30;
        /// <summary>Seconds between its hits on the same player.</summary>
        public float AttackCooldown = 1.2f;
        /// <summary>Walking and chasing speed (a player walks at about 4.6, sprints at about 7).</summary>
        public float Speed = 3.5f, ChaseSpeed = 6.5f;
        /// <summary>How far it sees players, in metres.</summary>
        public float SightRange = 20f;
        /// <summary>Seconds a chase goes on after it last saw the player (6 = it keeps searching a while; 1 = it gives up as
        /// soon as the player is out of sight).</summary>
        public float LoseSightAfter = 6f;
        public Where Where = Where.Inside;
        /// <summary>Which moons and how often, as "moon = weight" separated by commas. Moon names as the game writes them
        /// ("Experimentation"), or All, Vanilla, Modded. Weights are against the moon's other monsters (vanilla ones are 1 to 100).</summary>
        public string Spawns = "All = 20";
        /// <summary>How much of a moon's monster budget it uses (vanilla: Hoarding bug 1, Bracken 3).</summary>
        public float PowerLevel = 1f;
        /// <summary>At most this many at once.</summary>
        public int MaxCount = 2;
        public HuntStyle Behaviour = HuntStyle.Hunter;
        /// <summary>Its unique mechanic: a class deriving from <see cref="MonsterMechanic"/> (one made for each monster).</summary>
        public Type Mechanic;
        /// <summary>Coroner's line when it kills someone. Default: "Was killed by a {Name}."</summary>
        public string DeathLine;
        /// <summary>Extermination Crew's drop tier, 0 to 4; -1 = from the power level.</summary>
        public int DropTier = -1;
        /// <summary>The bestiary entry on the terminal.</summary>
        public string Description;
        /// <summary>Its sounds by event, usually <c>MonsterSounds.FromBundle(bundle)</c>: idle, notice, attack, hurt and die
        /// are played by the framework; any other name is the mechanic's own (<see cref="MonsterAI.PlaySound"/>). Several clips
        /// for one event (idle_1, idle_2 …) are picked from at random. See <see cref="MonsterSounds"/>.</summary>
        public Dictionary<string, AudioClip[]> Sounds;
        /// <summary>The first version's sounds, still read: the same as Sounds["notice"], ["hurt"], ["die"] and ["attack"].</summary>
        public AudioClip Roar, Hurt, Die, Attack;
        /// <summary>How loud its sounds are (1 = as recorded). Setting, changes at once.</summary>
        public float SoundVolume = 1f;
        /// <summary>How far its sounds carry, in metres.</summary>
        public float SoundRange = 30f;
        /// <summary>Seconds between its idle sounds, at random between these two (0 = no idle sounds).</summary>
        public float IdleEvery = 8f, IdleEveryMax = 16f;
        /// <summary>Its sounds are noise other monsters hear (Eyeless dogs come to see what it is).</summary>
        public bool SoundsAttractMonsters = false;
        /// <summary>Other monsters hunt it the way they hunt players: they go for it when they see it, and each touch costs it
        /// a hit (see <see cref="PreyHitEvery"/>). It never hunts other prey. Which monsters hunt is a framework setting.</summary>
        public bool Prey = false;
        /// <summary>Prey only: while a hunting monster touches it, it loses one hit this often, in seconds. 0 = touching costs
        /// it nothing: its mechanic decides what a touch does (<see cref="MonsterMechanic.OnTouchedByHunter"/>).</summary>
        public float PreyHitEvery = 1f;
        /// <summary>Prey only: which monsters hunt it, by class name (ForestGiantAI) or a framework monster's name, separated
        /// by commas. Empty = the framework's Hunters setting (most monsters that walk to what they chase).</summary>
        public string HuntedBy = "";
        /// <summary>It flies: no navigation mesh, no walking. Every computer moves it through the air with
        /// <see cref="Flight"/>, where its mechanic tells it to go (use <see cref="HuntStyle.Custom"/>). It falls to the
        /// ground when it dies. Speed is its cruising speed and ChaseSpeed its fastest.</summary>
        public bool Flies = false;
        /// <summary>Fliers: the least room it keeps between itself and the ground or anything below it, in metres (its
        /// mechanic can change it on the fly through <see cref="Flight.Clearance"/>).</summary>
        public float FlightClearance = 3f;
        /// <summary>Fliers: how fast it turns, in degrees a second.</summary>
        public float TurnRate = 120f;
    }

    /// <summary>A monster's own mechanic. One is made for each monster in the game, on every computer; override what it needs.
    /// <see cref="Monster"/> is the monster. Only the owner (usually the host) decides where it goes; use
    /// <see cref="OnOwnerInterval"/> for decisions and the others for effects.</summary>
    public abstract class MonsterMechanic
    {
        public MonsterAI Monster { get; internal set; }
        /// <summary>When the monster appears.</summary>
        public virtual void OnSpawn() { }
        /// <summary>Every frame, on every computer.</summary>
        public virtual void OnUpdate() { }
        /// <summary>Five times a second on the owner, after the framework's own decisions. Return true to take over its
        /// movement this time (set Monster.destination yourself).</summary>
        public virtual bool OnOwnerInterval() => false;
        /// <summary>It hit a player (on that player's computer). Return false to cancel the hit.</summary>
        public virtual bool OnHitPlayer(PlayerControllerB player, ref int damage) => true;
        /// <summary>It was hurt (every computer).</summary>
        public virtual void OnHurt(int damage, PlayerControllerB by) { }
        /// <summary>It died (every computer).</summary>
        public virtual void OnDeath() { }
        /// <summary>A message this monster's mechanic sent with <see cref="MonsterAI.SendToAll"/> (every computer, the sender
        /// too) or <see cref="MonsterAI.SendToServer"/> (the host only). Two numbers: what it means is up to the mechanic.</summary>
        public virtual void OnMessage(int code, int value) { }
        /// <summary>An explosion hurt it (a landmine, an Old Bird's missile, an Easter egg …): the game's own blast code, on the
        /// owner only, right after it took the blast's hits. Distance from the blast to its hit box's pivot, in metres. The game
        /// doesn't say who caused the blast.</summary>
        public virtual void OnExplosion(float distance) { }
        /// <summary>Prey with <see cref="MonsterSpec.PreyHitEvery"/> 0, on the owner: a monster that hunts it is touching it
        /// (at most five times a second).</summary>
        public virtual void OnTouchedByHunter(EnemyAI hunter) { }
    }

    /// <summary>Monster Framework's public API: register monsters, and the shared damage system (health, hurting, healing,
    /// events). Best effort stability: documented, may change before 1.0. Hard-depend on "nine78.monsterframework".</summary>
    public static class Api
    {
        public static string Version => Plugin.Version;

        /// <summary>Adds a monster. Call from your plugin's Awake. Returns its type (null if turned off in the settings or invalid).</summary>
        public static MonsterType Register(BaseUnityPlugin owner, MonsterSpec spec) => MonsterType.Create(owner, spec);

        /// <summary>Every monster registered with the framework.</summary>
        public static IReadOnlyList<MonsterType> Monsters => MonsterType.All;

        /// <summary>Is this one of the framework's monsters?</summary>
        public static bool IsFrameworkMonster(EnemyAI e) => e is MonsterAI;

        /// <summary>Hurt a framework monster (any computer; everyone sees it). Other monsters are hit the game's own way.</summary>
        public static void Damage(EnemyAI monster, int amount, PlayerControllerB by = null)
        {
            if (monster == null || amount <= 0 || monster.isEnemyDead) return;
            monster.HitEnemyOnLocalClient(amount, Vector3.zero, by, false, -1);
        }

        /// <summary>Heal a framework monster (owner's computer; the others follow with the next hit or death).</summary>
        public static void Heal(EnemyAI monster, int amount) { if (monster is MonsterAI m && !m.isEnemyDead) m.enemyHP = Mathf.Min(m.MaxHealth, m.enemyHP + Mathf.Max(0, amount)); }

        /// <summary>Play one of a framework monster's sounds by event name, from the monster, for everyone (any computer).</summary>
        public static void PlaySound(EnemyAI monster, string soundEvent) { if (monster is MonsterAI m) m.PlaySound(soundEvent); }

        /// <summary>Is this a framework monster that other monsters hunt (<see cref="MonsterSpec.Prey"/>)?</summary>
        public static bool IsPrey(EnemyAI e) => e is MonsterAI m && m.Type != null && m.Type.Spec.Prey;

        /// <summary>The live monsters (the game's, other mods', the framework's) within range of a point, nearest first, that
        /// pass the filter. Reads the game's own list of spawned monsters; dead ones are left out.</summary>
        public static List<EnemyAI> MonstersNear(Vector3 at, float range, Func<EnemyAI, bool> filter = null)
        {
            var list = new List<EnemyAI>();
            var all = RoundManager.Instance != null ? RoundManager.Instance.SpawnedEnemies : null;
            if (all == null) return list;
            foreach (var e in all)
            {
                if (e == null || e.isEnemyDead || !e.gameObject.activeInHierarchy) continue;
                if (Vector3.Distance(at, e.transform.position) > range) continue;
                if (filter != null && !filter(e)) continue;
                list.Add(e);
            }
            list.Sort((a, b) => Vector3.Distance(at, a.transform.position).CompareTo(Vector3.Distance(at, b.transform.position)));
            return list;
        }

        /// <summary>The name a monster goes by in the framework's lists: a framework monster's own name, else its class name
        /// (BaboonBirdAI, MouthDogAI, ForestGiantAI …).</summary>
        public static string KindOf(EnemyAI e) => e is MonsterAI m && m.Type != null ? m.Type.Name : e != null ? e.GetType().Name : "";

        /// <summary>Is this monster one of a comma-separated list of kinds (see <see cref="KindOf"/>; case and spaces don't matter)?</summary>
        public static bool IsKind(EnemyAI e, string kinds)
        {
            if (e == null || string.IsNullOrWhiteSpace(kinds)) return false;
            string k = MonsterType.Norm(KindOf(e)), c = MonsterType.Norm(e.GetType().Name);
            foreach (var part in kinds.Split(','))
            {
                string n = MonsterType.Norm(part);
                if (n.Length > 0 && (n == k || n == c)) return true;
            }
            return false;
        }

        /// <summary>Hurt any monster (any computer; everyone sees it): framework monsters through the shared damage system,
        /// others the game's own way (their own HitEnemy decides what a hit does; monsters that can't die only flinch).</summary>
        public static void HurtMonster(EnemyAI monster, int amount, Vector3 hitDirection = default, PlayerControllerB by = null)
        {
            if (monster == null || amount <= 0 || monster.isEnemyDead) return;
            if (monster is MonsterAI) { Damage(monster, amount, by); return; }
            monster.HitEnemyOnLocalClient(amount, hitDirection, by, true, -1);
        }

        /// <summary>Health left (hits) and the most it can have.</summary>
        public static int HealthOf(EnemyAI monster) => monster != null ? monster.enemyHP : 0;
        public static int MaxHealthOf(EnemyAI monster) => monster is MonsterAI m ? m.MaxHealth : 0;

        /// <summary>A framework monster appeared (every computer).</summary>
        public static event Action<MonsterAI> MonsterSpawned;
        /// <summary>A framework monster was hurt (every computer): damage, by whom (may be null).</summary>
        public static event Action<MonsterAI, int, PlayerControllerB> MonsterHurt;
        /// <summary>A framework monster died (every computer).</summary>
        public static event Action<MonsterAI> MonsterKilled;
        /// <summary>A framework monster hit a player (that player's computer): damage.</summary>
        public static event Action<MonsterAI, PlayerControllerB, int> PlayerHit;

        static void Safe(Action a, string what) { try { a(); } catch (Exception x) { Plugin.Log.LogWarning($"A mod listening to {what} failed: {x.Message}"); } }
        internal static void RaiseSpawned(MonsterAI m) { if (MonsterSpawned != null) Safe(() => MonsterSpawned(m), nameof(MonsterSpawned)); }
        internal static void RaiseHurt(MonsterAI m, int d, PlayerControllerB by) { if (MonsterHurt != null) Safe(() => MonsterHurt(m, d, by), nameof(MonsterHurt)); }
        internal static void RaiseKilled(MonsterAI m) { if (MonsterKilled != null) Safe(() => MonsterKilled(m), nameof(MonsterKilled)); }
        internal static void RaisePlayerHit(MonsterAI m, PlayerControllerB p, int d) { if (PlayerHit != null) Safe(() => PlayerHit(m, p, d), nameof(PlayerHit)); }
    }
}
