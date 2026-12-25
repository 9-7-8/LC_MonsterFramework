using System.IO;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using MonsterFramework;
using UnityEngine;

namespace ViroxDrone
{
    /// <summary>Virox Drone: a monster built on Monster Framework. The Company's first, failed try at a worker, left behind on
    /// the moons: weak, slow, glowing, and drawn to the dead, whose bodies it turns into more drones (ViroxDroneMechanic.cs).
    /// It wanders in and out of the facility, follows only someone it can see, and other monsters hunt it like a player. Its model ("Numen Drone (rig)" by
    /// DM-913, CC BY 4.0), textures, glow and sounds are in the asset bundle "viroxdrone" next to the DLL, built from model/
    /// by tools/build.sh.</summary>
    [BepInPlugin(Guid, Name, Version)]
    [BepInDependency(MonsterFramework.Plugin.Guid)]
    public class Plugin : BaseUnityPlugin
    {
        /// <summary>The plugin's BepInEx id, its display name and its version.</summary>
        public const string Guid = "nine78.viroxdrone", Name = "Virox Drone", Version = "0.1.10";
        internal static ManualLogSource Log;
        internal static ConfigEntry<int> MaxDrones, DronesPerBody;
        internal static ConfigEntry<bool> FleeFromMonsters;
        internal static ConfigEntry<float> NoticeRange, NoticeDelay, ChannelTime, HoverHeight, GlowStrength, LightLumens;
        internal static ConfigEntry<string> MoveStyle;
        internal static ConfigEntry<float> DoorChance;
        internal static ConfigEntry<bool> GlowLight, LeaveFacility, OtherMonstersHunt, OtherBodies, RaiseDrones, Corpses;
        internal static ConfigEntry<float> DronesPerDanger, SwarmRange, SwarmSight, FightBase, FightPerDanger, FightCallRange;
        internal static ConfigEntry<int> SwarmToHuntPlayers, MonsterSting;
        internal static ConfigEntry<bool> FollowOthers, FleeFromPlayers, HuntMonsters, FleeFromTurrets, AvoidMines, FleeFromRangedTraps;

        void Awake()
        {
            Log = Logger;
            // [her choice] the numbers below are defaults she may want to change; all are settings (LethalConfig shows them)
            MaxDrones = Config.Bind("Resurrection", "MaxDrones", 0, new ConfigDescription("0 (the default) = no cap: the swarm grows as long as there are bodies, which is the point of the monster. Above 0, drones stop building more drones from bodies once this many are alive, counting ones that spawned normally. The host's setting counts.", new AcceptableValueRange<int>(0, 500)));
            DronesPerBody = Config.Bind("Resurrection", "DronesPerBody", 2, new ConfigDescription("New drones built from one dead crew member's body, or another mod's body (fewer if a MaxDrones cap would be passed). 0 = drones leave those bodies alone (RaiseDrones is separate).", new AcceptableValueRange<int>(0, 4)));
            NoticeRange = Config.Bind("Resurrection", "NoticeRange", 30f, new ConfigDescription("How far away a drone notices a body, in metres.", new AcceptableValueRange<float>(5f, 100f)));
            NoticeDelay = Config.Bind("Resurrection", "NoticeDelay", 2f, new ConfigDescription("Seconds after a death before drones go for the body.", new AcceptableValueRange<float>(0f, 30f)));
            ChannelTime = Config.Bind("Resurrection", "ConvertTime", 4f, new ConfigDescription("Seconds a drone hovers over a body before it becomes two drones. Hitting or stunning the drone, or picking the body up, stops it.", new AcceptableValueRange<float>(0.5f, 20f)));
            // her asks, 2026-12-17: "any other mod that spawns in bodies", and drones "bringing them back up (one to one)"
            OtherBodies = Config.Bind("Resurrection", "OtherBodies", true, "Drones also take apart bodies other mods leave: Crew Expendable's earlier crews, Extermination Crew's monster bodies, and any other mod's body, corpse or ragdoll item (DronesPerBody drones each). The host's setting counts.");
            RaiseDrones = Config.Bind("Resurrection", "RaiseDrones", true, "A drone brings a dead drone back up, one for one, whatever killed it (with Extermination Crew, from the drone's body). The host's setting counts.");
            // her rule, 2026-12-17: "ANY corpse ... proportional to the power level of the monster: a snare flea is one, a nut cracker is three"
            Corpses = Config.Bind("Resurrection", "Corpses", true, "Drones also take apart dead monsters, or a sellable-bodies mod's body of one (Extermination Crew, Sell Bodies): more drones from a more dangerous monster (DronesPerDanger). The host's setting counts.");
            DronesPerDanger = Config.Bind("Resurrection", "DronesPerDanger", 0.5f, new ConfigDescription("Drones from a dead monster: 1 for a snare flea, plus this many for each point of Extermination Crew's danger score above the snare flea's (0.5: a Nutcracker gives 3, a Forest Keeper 4). Without Extermination Crew, the monster's power level, rounded. Always at least 1.", new AcceptableValueRange<float>(0f, 3f)));
            // the swarm, her design 2026-12-17 (ViroxDroneMechanic.Swarm.cs); [her choice] all defaults, for her to tweak
            FollowOthers = Config.Bind("Swarm", "FollowOthers", true, "A drone that sees older drones follows the oldest it sees; the oldest leads the swarm.");
            SwarmSight = Config.Bind("Swarm", "SwarmSight", 20f, new ConfigDescription("How far a drone sees other drones, and the monsters it may pick a fight with, in metres.", new AcceptableValueRange<float>(5f, 60f)));
            SwarmRange = Config.Bind("Swarm", "SwarmRange", 15f, new ConfigDescription("Drones this close together count as one swarm when deciding whether to run from a player.", new AcceptableValueRange<float>(3f, 60f)));
            FleeFromPlayers = Config.Bind("Swarm", "FleeFromPlayers", true, "Drones run from a player (and don't sting) until the swarm is big enough (SwarmToHuntPlayers).");
            FleeFromMonsters = Config.Bind("Swarm", "FleeFromMonsters", true, "The whole swarm runs from a monster it isn't enough to kill (fewer drones near than it needs to fight it, FightBase + FightPerDanger x its danger), and from any monster that can't be killed, whatever its size. A fight that turns (drones die) becomes a retreat.");
            // her words 2026-12-20: "Drones while calmly walking should avoid walking into landmines and should flee from turrets"
            FleeFromTurrets = Config.Bind("Swarm", "FleeFromTurrets", true, "The swarm runs from a turret that could shoot it: within 30 m, in a clear line, and in the turret's sweep or the turret already charging or firing. (Traps that can't shoot, like the Vile Vending Machine, are still ignored.)");
            // her answer 2026-12-20: modded traps that attack from a distance are fled like turrets
            FleeFromRangedTraps = Config.Bind("Swarm", "FleeFromRangedTraps", true, "The swarm runs from a trap mob that attacks from a distance (Lethal Anomalies' Spark Tower) when it's within that trap's range and in a clear line from it. Traps that only hurt what touches them, like the Vile Vending Machine, are still ignored.");
            AvoidMines = Config.Bind("Wandering", "AvoidMines", true, "A calm drone (walking about, following, going to a body) walks around landmines and Lethal Anomalies' Tour Bus (a bomb set off by touch), and gives up a goal it can only reach past one. A running or fighting drone doesn't look.");
            SwarmToHuntPlayers = Config.Bind("Swarm", "SwarmToHuntPlayers", 5, new ConfigDescription("Drones it takes, within SwarmRange, before they chase players instead of running.", new AcceptableValueRange<int>(1, 30)));
            HuntMonsters = Config.Bind("Swarm", "HuntMonsters", true, "A swarm big enough to win attacks other monsters it sees; their corpses become more drones. The host's setting counts.");
            FightBase = Config.Bind("Swarm", "FightBase", 1f, new ConfigDescription("Drones needed to attack a monster: this, plus FightPerDanger for each drone its corpse would make (a snare flea 1, a Nutcracker 3). Defaults: a snare flea 3, a Hoarding bug 5, a Nutcracker 7.", new AcceptableValueRange<float>(0f, 30f)));
            FightPerDanger = Config.Bind("Swarm", "FightPerDanger", 2f, new ConfigDescription("See FightBase.", new AcceptableValueRange<float>(0f, 10f)));
            FightCallRange = Config.Bind("Swarm", "FightCallRange", 30f, new ConfigDescription("A fight, or a swarm hunting a player, draws in every drone this close, in metres.", new AcceptableValueRange<float>(5f, 100f)));
            MonsterSting = Config.Bind("Swarm", "MonsterSting", 1, new ConfigDescription("Damage a drone's sting does to a monster (a shovel hit is 1).", new AcceptableValueRange<int>(1, 10)));
            LeaveFacility = Config.Bind("Wandering", "LeaveFacility", true, "Drones wander in and out of the facility through its doors, like the Masked. Nothing leads them toward the crew. The host's setting counts.");
            DoorChance = Config.Bind("Wandering", "DoorChance", 0.35f, new ConfigDescription("Every one to two and a half minutes of roaming, the chance a drone heads for the nearest door and goes through.", new AcceptableValueRange<float>(0f, 1f)));
            OtherMonstersHunt = Config.Bind("Wandering", "OtherMonstersHunt", true, "Other monsters hunt drones the way they hunt players (they're often killed off this way). Needs a restart; everyone should use the same setting.");
            // her choice 2026-12-19: it walks on the floor now (the framework's Walk gait). A new key, so saved 0.5s don't keep it floating
            HoverHeight = Config.Bind("Looks", "FloatHeight", 0f, new ConfigDescription("How high the drone floats above the floor, in metres. 0 = it walks on the floor; above 0 it floats with a slow bob, still moving its legs.", new AcceptableValueRange<float>(0f, 2f)));
            // her own movement spec (2026-12-19) as the framework's Shuffle gait; Walk is the plain human walk
            MoveStyle = Config.Bind("Looks", "Gait", "Shuffle", new ConfigDescription("How the drone moves. Shuffle: hunched and alien, knees bent, feet dragged, a rippling back, a scanning head that freezes to listen, rippling fingers and a lagging, pulsing tube. Walk: an ordinary human walk. Needs a restart.", new AcceptableValueList<string>("Shuffle", "Walk")));
            GlowStrength = Config.Bind("Looks", "GlowStrength", 1f, new ConfigDescription("How strongly the drone glows, times the glow built into the model.", new AcceptableValueRange<float>(0f, 10f)));
            GlowLight = Config.Bind("Looks", "GlowLight", true, "The drone lights up what's around it (a small light, no shadows). Turn off if many drones slow the game.");
            LightLumens = Config.Bind("Looks", "LightBrightness", 60f, new ConfigDescription("How bright that light is, in lumens.", new AcceptableValueRange<float>(0f, 600f)));

            var bundle = AssetBundle.LoadFromFile(Path.Combine(Path.GetDirectoryName(Info.Location), "viroxdrone"));
            if (bundle == null) { Logger.LogError("The viroxdrone bundle is missing: reinstall the mod"); return; }
            Api.Register(this, new MonsterSpec
            {
                Name = "Virox Drone",
                Model = bundle.LoadAsset<GameObject>("Monster"),
                ModelScale = 0.025f,                   // the model is about 50 units tall: 0.025 makes it about 1.25 m (her ask 2026-12-20: "too short, make them about 25% taller"; was 0.02, Duet's design); check the size the framework logs
                Health = 2,                            // [her choice] two shovel hits, like a hoarding bug or a snare flea
                Damage = 10,                           // [her choice] a tenth of a player's health per sting
                AttackCooldown = 1.2f,
                // (her words 2026-12-20: "I think the virox drones dont have an attacking animation"): a sting you can see,
                // framework 0.1.19. [Claude's defaults] it draws back, then jabs 0.6 m forward pitched 30 deg with its arms flung
                // out 50 deg, over 0.55 s; the shuffle gives way while it stings
                Strike = new Strike { Distance = 0.6f, Angle = 30f, Seconds = 0.55f, Windup = 0.35f, Arms = 50f },
                // [her choice] slow: a walking player (about 4.6) walks away from it
                Speed = 2.5f,
                ChaseSpeed = 3.5f,
                SightRange = 18f,
                LoseSightAfter = 1.5f,                 // her spec: it follows only while it sees you, and gives up soon after
                Where = Where.Inside,                  // spawns inside; it leaves through the doors (Wandering settings)
                Spawns = "All = 15",                   // [her choice] a little rarer than the framework's default 20
                PowerLevel = 1f,
                MaxCount = 2,
                Gait = MoveStyle.Value == "Walk" ? Gait.Walk : Gait.Shuffle,   // framework 0.1.17: her hunched shuffle (Looks/Gait)
                Behaviour = HuntStyle.Hunter,          // her spec: slowly follows anyone it sees until line of sight breaks
                Mechanic = typeof(ViroxDroneMechanic),
                DeathLine = "Was stung to death by a Virox Drone.",
                DropTier = 0,                          // [her choice] lowest Extermination Crew drop: drones from bodies shouldn't be worth farming
                Description = "VIROX DRONE\n\nSigurd's danger level: 15%\n\nScientific name: none on record.\n\nThe first workers the Company ever sent out. They were built to gather scrap like we do, but they came out too slow and too simple to be worth the cost, so the Company left them on the moons where they stood. They are still here. They drift through the facilities and the fields outside, humming, glowing faintly from the inside, going nowhere in particular.\n\nA drone that notices you will follow you, slowly, and sting if it reaches you. It gives up as soon as it loses sight of you. Two good hits take one apart. The other creatures kill them all the time.\n\nWhat they do with the dead is the reason to worry. Left alone with a body for a few seconds, a drone takes it apart and builds more of itself from what is inside. One death is a nuisance. A bad day can fill a facility with them.\n\nBring your dead back, or stay with them. Look closely at one that has stopped moving, and remember what they were made to be.",
                Sounds = MonsterSounds.FromBundle(bundle),   // all cut from her four Pixabay picks: idle, notice, die, resurrect (tools/cut_sounds.py); move, attack, hurt, stun, flee, rally, follow, hunt, spawn, burst (tools/make_sound_set.py)
                SoundVolume = 1f,
                SoundRange = 25f,
                // [her choice] it hums often, so it's heard before it's seen
                IdleEvery = 5f,
                IdleEveryMax = 11f,
                SoundsAttractMonsters = true,          // its hum draws Eyeless dogs (blind; they hunt by sound)
                Prey = OtherMonstersHunt.Value,        // her spec, a setting: other monsters hunt it the way they hunt players
                PreyHitEvery = 1f,                     // a hunting monster touching it takes a hit off it each second
            });
#if DEBUG
            Tests.DroneTest.StartIfAsked(gameObject);
#endif
        }
    }
}
