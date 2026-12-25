using System.IO;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using MonsterFramework;
using UnityEngine;

namespace GossWhale
{
    /// <summary>Goss Whale: a monster built on Monster Framework. A huge, gentle whale that floats through the air over the
    /// moons, singing, and now and then comes down to rest on the ground. Nothing hunts it and it hunts nothing. It only fights
    /// back: whatever hurts it (a player, or an Old Bird whose missile blast caught it) it follows slowly and strikes about as
    /// hard as a Thumper, until it has calmed down. Its glowing parts slowly cycle through the colours. It adds nothing to a
    /// moon's monster budget. Model "Whale" by chakib2456 (CC BY 4.0); sounds from Pixabay. The bundle "gosswhale" next to the
    /// DLL is built from model/ by tools/build.sh. The whale's own behaviour is in GossWhaleMechanic.cs, the blast and missile
    /// hooks in Patches.cs.</summary>
    [BepInPlugin(Guid, Name, Version)]
    [BepInDependency(MonsterFramework.Plugin.Guid)]
    public class Plugin : BaseUnityPlugin
    {
        /// <summary>The plugin's BepInEx id, its display name and its version.</summary>
        public const string Guid = "nine78.gosswhale", Name = "Goss Whale", Version = "0.1.7";
        internal static ManualLogSource Log;
        internal static MonsterType Type;

        // Every default is a starting value worth tuning. Every one is a setting (LethalConfig shows them).
        internal static ConfigEntry<float> LengthVsShip, LengthMetres;
        internal static ConfigEntry<float> CruiseHeight, HeightDrift, ClimbSpeed, DiveSpeed, DiveDistance;
        internal static ConfigEntry<float> RestEveryMin, RestEveryMax, RestTimeMin, RestTimeMax;
        internal static ConfigEntry<float> GrudgeSeconds, MonsterReach;
        internal static ConfigEntry<int> HitsOnMonsters, BlastHits;
        internal static ConfigEntry<float> BlastReach, BlameRadius;
        internal static ConfigEntry<bool> CatchMissiles;
        internal static ConfigEntry<float> GlowStrength, ColourCycleSeconds, GlowSaturation, AngryCycleSpeed, LightLumens, SwimStrength;
        internal static ConfigEntry<bool> GlowLight;

        void Awake()
        {
            Log = Logger;
            var c = Config;
            // size: her spec, "about half as long as the ship"
            // her words 2026-12-18: "the goss whale needs to be WAY bigger, like the size of the ship". A new key, so
            // settings files that saved the old LengthVsShip = 0.5 pick up the new default (the old line is left unread)
            LengthVsShip = c.Bind("Size", "ShipLengths", 1f, new ConfigDescription("How long the whale is, in ship lengths (measured in game; 1 = as long as the ship, about 24 m).", new AcceptableValueRange<float>(0.1f, 2f)));
            LengthMetres = c.Bind("Size", "LengthMetres", 0f, new ConfigDescription("Length in metres. 0 = use ShipLengths.", new AcceptableValueRange<float>(0f, 60f)));
            // flight
            CruiseHeight = c.Bind("Flight", "CruiseHeight", 14f, new ConfigDescription("How high it floats while calm, in metres above the ground under it.", new AcceptableValueRange<float>(3f, 40f)));
            HeightDrift = c.Bind("Flight", "HeightDrift", 2.5f, new ConfigDescription("How far its height slowly drifts up and down, in metres.", new AcceptableValueRange<float>(0f, 10f)));
            ClimbSpeed = c.Bind("Flight", "ClimbSpeed", 1.6f, new ConfigDescription("How fast it rises and sinks while calm (coming down to rest, going back up), in metres a second.", new AcceptableValueRange<float>(0.2f, 10f)));
            DiveSpeed = c.Bind("Flight", "DiveSpeed", 3f, new ConfigDescription("How fast it comes down at whatever it's attacking, in metres a second.", new AcceptableValueRange<float>(0.5f, 15f)));
            DiveDistance = c.Bind("Flight", "DiveDistance", 18f, new ConfigDescription("While angry, it starts coming down when it's this close (sideways), in metres.", new AcceptableValueRange<float>(4f, 60f)));
            RestEveryMin = c.Bind("Resting", "RestEveryMin", 90f, new ConfigDescription("Seconds of calm flying before it comes down to rest: at least this...", new AcceptableValueRange<float>(10f, 1200f)));
            RestEveryMax = c.Bind("Resting", "RestEveryMax", 210f, new ConfigDescription("...and at most this.", new AcceptableValueRange<float>(10f, 1200f)));
            RestTimeMin = c.Bind("Resting", "RestTimeMin", 10f, new ConfigDescription("Seconds it lies on the ground once it's down: at least this...", new AcceptableValueRange<float>(1f, 300f)));
            RestTimeMax = c.Bind("Resting", "RestTimeMax", 25f, new ConfigDescription("...and at most this.", new AcceptableValueRange<float>(1f, 300f)));
            // temper
            GrudgeSeconds = c.Bind("Temper", "GrudgeSeconds", 20f, new ConfigDescription("How long it stays angry after it last saw the player who hurt it, or after a monster last hurt it.", new AcceptableValueRange<float>(2f, 300f)));
            HitsOnMonsters = c.Bind("Temper", "HitsOnMonsters", 2, new ConfigDescription("Hits it takes off a monster each time it strikes one (a shovel hit is 1). Monsters the game made unkillable, like Old Birds, shrug it off.", new AcceptableValueRange<int>(0, 20)));
            MonsterReach = c.Bind("Temper", "MonsterReach", 2.5f, new ConfigDescription("How close (metres, from its body) a monster has to be for it to strike.", new AcceptableValueRange<float>(0.5f, 10f)));
            BlastHits = c.Bind("Temper", "BlastHits", 6, new ConfigDescription("Hits a blast takes off it when the game's own blast code misses its huge body. 6 = what the game's blasts do to monsters.", new AcceptableValueRange<int>(0, 50)));
            BlastReach = c.Bind("Temper", "BlastReach", 4.5f, new ConfigDescription("A blast this close to any part of its body hurts it, in metres. 4.5 = the game's own reach for monsters.", new AcceptableValueRange<float>(0f, 20f)));
            BlameRadius = c.Bind("Temper", "BlameRadius", 10f, new ConfigDescription("A blast that wasn't an Old Bird's is blamed on the nearest player this close to it, in metres.", new AcceptableValueRange<float>(0f, 50f)));
            CatchMissiles = c.Bind("Temper", "CatchMissiles", true, "An Old Bird's missile that flies into the whale blows up on it (the game's missiles fly through monsters otherwise). Everyone should use the same setting.");
            // looks
            GlowStrength = c.Bind("Looks", "GlowStrength", 1f, new ConfigDescription("How strongly its markings and glow organ shine.", new AcceptableValueRange<float>(0f, 10f)));
            ColourCycleSeconds = c.Bind("Looks", "ColourCycleSeconds", 40f, new ConfigDescription("Seconds for its glow to go once through all the colours.", new AcceptableValueRange<float>(2f, 600f)));
            GlowSaturation = c.Bind("Looks", "GlowSaturation", 0.8f, new ConfigDescription("How strongly coloured the glow is (0 = white).", new AcceptableValueRange<float>(0f, 1f)));
            AngryCycleSpeed = c.Bind("Looks", "AngryCycleSpeed", 4f, new ConfigDescription("While angry its colours cycle this many times faster and pulse. 1 = no change.", new AcceptableValueRange<float>(1f, 20f)));
            GlowLight = c.Bind("Looks", "GlowLight", true, "It lights up what's around it in its glow colour (one soft light, no shadows).");
            LightLumens = c.Bind("Looks", "LightBrightness", 800f, new ConfigDescription("How bright that light is, in lumens.", new AcceptableValueRange<float>(0f, 10000f)));
            SwimStrength = c.Bind("Looks", "SwimStrength", 1f, new ConfigDescription("How much its body and tail flukes wave as it swims (0 = still).", new AcceptableValueRange<float>(0f, 3f)));

            var bundle = AssetBundle.LoadFromFile(Path.Combine(Path.GetDirectoryName(Info.Location), "gosswhale"));
            if (bundle == null) { Logger.LogError("The gosswhale bundle is missing: reinstall the mod"); return; }
            var type = Api.Register(this, new MonsterSpec
            {
                Name = "Goss Whale",
                Model = bundle.LoadAsset<GameObject>("Monster"),
                ModelScale = 1f,                // the mechanic sizes it in game from the ship's length (Size settings)
                Health = 40,                    // "a LOT": 40 shovel hits, or about 7 Old Bird blasts (6 hits each, game code)
                Damage = 40,                    // her spec: about a Thumper hit; the Thumper does 40 (game code: CrawlerAI)
                AttackCooldown = 3f,            // her spec "attacks slowly": the Thumper can hit every 0.65 s (game code)
                // her spec "moves slowly": a walking player (about 4.6) leaves it behind
                Speed = 2f,
                ChaseSpeed = 3.5f,
                SightRange = 40f,               // only used while angry, to keep track of whoever hurt it
                LoseSightAfter = GrudgeSeconds.Value,
                Where = Where.Outside,          // her spec: an outside enemy
                Spawns = "All = 12",            // how common it is against a moon's other outside monsters
                PowerLevel = 0f,                // her spec: adds nothing to a moon's monster budget (game code: power 0 never blocks or uses it)
                MaxCount = 1,                   // one whale over a moon at a time
                Gait = Gait.Swim,               // framework 0.1.16: no walking bob; banks into its turns (its mechanic bends the body)
                Behaviour = HuntStyle.Neutral,  // her spec: neutral until hurt; nothing hunts it
                Mechanic = typeof(GossWhaleMechanic),
                DeathLine = "Picked a fight with a Goss Whale.",   //
                DropTier = 3,                   // Extermination Crew drop for a 40-hit monster
                Description = "GOSS WHALE\n\nSigurd's danger level: 5% (unless you bother it)\n\nScientific name: Aerocetus placidus\n\nA whale that never needed the sea. Goss whales drift through the sky over the moons, slow as clouds, singing to no one, and every so often sink down to rest on the ground for a little while before rising again. Their markings and the glowing organ under the head shift slowly through every colour.\n\nNothing out here hunts them and they hunt nothing. They are not a danger, right up until something hurts one. A goss whale remembers whatever hurt it, a crew member or an Old Bird whose missile went astray, and follows it, slowly, until it can bring all of its weight down on it. It takes an enormous amount of punishment to bring one down.\n\nLeave them be. They were here first.",
                Sounds = MonsterSounds.FromBundle(bundle),   // idle_1..N (her two whale songs), notice (her aggro clip)
                SoundVolume = 1f,
                SoundRange = 70f,               // a big animal: heard from far off
                // a song now and then
                IdleEvery = 15f,
                IdleEveryMax = 35f,
                SoundsAttractMonsters = false,  // her spec: nothing targets it, so its songs don't draw Eyeless dogs
                Prey = false,
                Glow = GlowMode.Map,            // Auto turned the skin's glow map off (no game material matches it), so only the organ glowed; Map keeps the markings glowing (tested 2026-12-17)
            });
            if (type == null) return;
            Type = type;
#if DEBUG
            WhaleSelfTest.Start(gameObject);
#endif
            // each hook on its own, so a game update that renames one leaves the other working (the log says which failed)
            var harmony = new Harmony(Guid);
            foreach (var patch in new[] { typeof(BlastPatch), typeof(MissilePatch) })
            {
                try { harmony.PatchAll(patch); }
                catch (System.Exception x) { Logger.LogError($"Goss Whale: couldn't hook the game ({patch.Name}): {x.Message}"); }
            }
            Logger.LogInfo("Goss Whale ready");
        }
    }
}
