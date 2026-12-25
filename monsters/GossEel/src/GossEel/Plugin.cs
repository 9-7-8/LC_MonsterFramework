using System.IO;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using MonsterFramework;
using UnityEngine;

namespace GossEel
{
    /// <summary>Goss Eel: a monster built on Monster Framework (needs the flight and hunting additions in
    /// framework-flight-hunt.patch). A long sea eel that swims through the air in a wide ring outside the map and now and then
    /// sweeps across it. It hunts baboon hawks first, and manticoils, tulip snakes and the framework's own prey after them;
    /// it keeps clear of eyeless dogs; forest giants can pull it out of the air and eat it. It turns on a player who comes
    /// too close to its prey, who hurts it, or anyone at all once it has gone hungry (GossEelMechanic.cs).
    /// Model: "Eel monster rigged" by KrazyKaijus, CC BY 4.0. Sounds: Pixabay ("Steam Hissing 2" and "Engine Rumble",
    /// DRAGON-STUDIO). All in the asset bundle "gosseel" next to the DLL, built from model/ by tools/build.sh.</summary>
    [BepInPlugin(Guid, Name, Version)]
    [BepInDependency(MonsterFramework.Plugin.Guid)]
    public class Plugin : BaseUnityPlugin
    {
        /// <summary>The plugin's BepInEx id, its display name and its version.</summary>
        public const string Guid = "nine78.gosseel", Name = "Goss Eel", Version = "0.1.1";
        internal static ManualLogSource Log;
        internal static ConfigEntry<string> PrimaryPrey, OtherPrey, Avoid;
        internal static ConfigEntry<bool> HuntFrameworkPrey, LeaveShipAlone, GiantsCanGrab, OtherMonstersHunt;
        internal static ConfigEntry<int> PreyBite;
        internal static ConfigEntry<float> SightRange, AvoidRange, FeedTime, GuardRange, GuardAnger, AngerTime, HungerTime;
        internal static ConfigEntry<float> GiantReach, GrabChance, EatTime, PatrolDistance, PatrolHeight, SweepEvery, BodyWave;

        void Awake()
        {
            Log = Logger;
            // [her choice] every number below is a default she can change; all are settings (LethalConfig shows them).
            // Settings that decide what the eel does count on the host only (the host runs it).
            PrimaryPrey = Config.Bind("Hunting", "PrimaryPrey", "BaboonBirdAI", "What it hunts first, and what keeps it fed (seeing one resets its hunger): the game's class names or framework monster names, separated by commas. BaboonBirdAI = baboon hawk.");
            OtherPrey = Config.Bind("Hunting", "OtherPrey", "DoublewingAI, FlowerSnakeEnemy", "What else it hunts when no primary prey is in sight. DoublewingAI = manticoil, FlowerSnakeEnemy = tulip snake. Only monsters that can die belong here.");
            HuntFrameworkPrey = Config.Bind("Hunting", "HuntFrameworkPrey", true, "It also hunts framework monsters made to be prey (such as Virox Drones) when they're outside.");
            Avoid = Config.Bind("Hunting", "Avoid", "MouthDogAI, RadMechAI, SandWormAI", "Monsters it keeps clear of: it won't dive near them and leaves prey that's close to them. MouthDogAI = eyeless dog, RadMechAI = Old Bird, SandWormAI = earth leviathan.");
            AvoidRange = Config.Bind("Hunting", "AvoidRange", 14f, new ConfigDescription("How close to an avoided monster it will come, in metres.", new AcceptableValueRange<float>(0f, 60f)));
            PreyBite = Config.Bind("Hunting", "PreyBite", 2, new ConfigDescription("Damage of one bite on another monster (a shovel hit is 1).", new AcceptableValueRange<int>(1, 20)));
            SightRange = Config.Bind("Hunting", "SightRange", 80f, new ConfigDescription("How far it sees prey and players from the air, in metres.", new AcceptableValueRange<float>(20f, 200f)));
            FeedTime = Config.Bind("Hunting", "FeedTime", 8f, new ConfigDescription("Seconds it hangs over a kill, feeding, before it leaves. Players near the kill are attacked.", new AcceptableValueRange<float>(0f, 60f)));

            GuardRange = Config.Bind("Players", "GuardRange", 8f, new ConfigDescription("A player this close to the prey it's after, or to its kill, gets attacked, in metres.", new AcceptableValueRange<float>(0f, 40f)));
            GuardAnger = Config.Bind("Players", "GuardAnger", 6f, new ConfigDescription("Seconds it keeps after a player who came too close to its prey, after they back off.", new AcceptableValueRange<float>(0f, 60f)));
            AngerTime = Config.Bind("Players", "AngerTime", 20f, new ConfigDescription("Seconds it keeps after a player who hurt it.", new AcceptableValueRange<float>(0f, 120f)));
            HungerTime = Config.Bind("Players", "HungerTime", 120f, new ConfigDescription("Seconds without finding a primary prey (or killing anything) before it goes hungry and attacks any player it sees outside. 0 = never.", new AcceptableValueRange<float>(0f, 900f)));
            LeaveShipAlone = Config.Bind("Players", "LeaveShipAlone", true, "It never goes after a player who is inside the ship.");

            GiantsCanGrab = Config.Bind("Giants", "GiantsCanGrab", true, "Forest giants grab it out of the air and eat it when it comes within reach.");
            GiantReach = Config.Bind("Giants", "GiantReach", 6f, new ConfigDescription("How close to a giant's hand it has to come to be grabbed, in metres.", new AcceptableValueRange<float>(1f, 15f)));
            GrabChance = Config.Bind("Giants", "GrabChance", 0.5f, new ConfigDescription("The chance a giant gets hold of it, tried every 2 seconds while it's within reach.", new AcceptableValueRange<float>(0f, 1f)));
            EatTime = Config.Bind("Giants", "EatTime", 4.5f, new ConfigDescription("Seconds a giant spends eating it.", new AcceptableValueRange<float>(1f, 15f)));
            OtherMonstersHunt = Config.Bind("Giants", "GiantsHuntIt", true, "Forest giants go after it like they go after players (they head for the ground under it). Needs a restart; everyone should use the same setting.");

            PatrolDistance = Config.Bind("Flight", "PatrolDistance", 25f, new ConfigDescription("How far beyond the edge of the map it circles, in metres.", new AcceptableValueRange<float>(0f, 150f)));
            PatrolHeight = Config.Bind("Flight", "PatrolHeight", 30f, new ConfigDescription("How high above the ground it flies when it isn't hunting, in metres.", new AcceptableValueRange<float>(8f, 100f)));
            SweepEvery = Config.Bind("Flight", "SweepEvery", 60f, new ConfigDescription("About how many seconds between its sweeps across the map (each one is somewhere between two thirds of this and a third more). 0 = never sweeps.", new AcceptableValueRange<float>(0f, 600f)));
            BodyWave = Config.Bind("Looks", "BodyWave", 1f, new ConfigDescription("How much its body waves as it swims through the air (0 = stiff).", new AcceptableValueRange<float>(0f, 3f)));

            var bundle = AssetBundle.LoadFromFile(Path.Combine(Path.GetDirectoryName(Info.Location), "gosseel"));
            if (bundle == null) { Logger.LogError("The gosseel bundle is missing: reinstall the mod"); return; }
            Api.Register(this, new MonsterSpec
            {
                Name = "Goss Eel",
                Model = bundle.LoadAsset<GameObject>("Monster"),
                ModelScale = 5.5f,                     // 1.09 m long at 1 (measured 2026-12-23), so about 6 m
                Health = 5,                            // [her choice] five shovel hits: tougher than a hawk, still killable
                Damage = 30,                           // [her choice] a bite takes almost a third of a player's health
                AttackCooldown = 1.5f,
                // [her choice] cruising and diving speed: a sprinting player (about 7) can't outrun a dive
                Speed = 8f,
                ChaseSpeed = 14f,
                SightRange = 80f,                      // the Hunting › SightRange setting is what it uses
                Where = Where.Outside,
                Spawns = "All = 20",                   // [her choice] every moon, the framework's usual weight
                PowerLevel = 2f,                       // [her choice] like a baboon hawk pack's share of the outside budget
                MaxCount = 1,                          // [her choice] one per moon
                Behaviour = HuntStyle.Custom,          // its mechanic decides everything
                Flies = true,
                FlightClearance = 4f,
                TurnRate = 90f,                        // a long body: it turns in wide curves
                Mechanic = typeof(GossEelMechanic),
                DeathLine = "Was bitten by a Goss Eel.",
                DropTier = 2,                          // [her choice] a middling Extermination Crew drop: it's hard to reach
                Description = "GOSS EEL\n\nSigurd's danger level: 40%\n\nScientific name: Anguilla aerivaga (my name for it, nobody else has one).\n\nWe call anything from the sea that has no business flying a goss. This one is an eel the length of a truck, and it swims through the air like it's water. It circles out past the edge of wherever we land, high up, and every so often it comes in across the middle.\n\nIt's after the baboon hawks. It dives on them, bites, pulls back up, and dives again until they stop moving, then hangs over the body and eats. It'll take manticoils and the little snakes too if there are no hawks. It won't go near the dogs.\n\nIt mostly leaves us alone. Don't walk up on something it's eating, don't hit it unless you mean to finish it, and don't be the only thing moving outside if it hasn't found a hawk in a while. You'll hear it hiss right before it comes down.\n\nThe giants pick them out of the sky like fruit. I watched one do it. Good.",
                Sounds = MonsterSounds.FromBundle(bundle),   // notice (her steam hiss), move (her engine rumble, looped); the other slots wait for her sounds
                SoundVolume = 1f,
                SoundRange = 60f,                      // it's big and high up: heard from far off
                // only matters once she gives it idle sounds
                IdleEvery = 10f,
                IdleEveryMax = 20f,
                Prey = OtherMonstersHunt.Value,        // so giants hunt it (and only giants: HuntedBy)
                HuntedBy = "ForestGiantAI",
                PreyHitEvery = 0f,                     // a giant touching it doesn't wear it down: its mechanic tries a grab
            });
        }
    }
}
