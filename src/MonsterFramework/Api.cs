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
        /// <summary>Sounds (all optional): on spotting a player, when hit, on dying, on attacking.</summary>
        public AudioClip Roar, Hurt, Die, Attack;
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
