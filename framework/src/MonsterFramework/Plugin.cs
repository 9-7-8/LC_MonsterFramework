using BepInEx;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

namespace MonsterFramework
{
    /// <summary>Monster Framework: a base for monster mods. A monster mod fills in a <see cref="MonsterSpec"/> (its rigged model,
    /// where and how often it spawns, health, damage, how it hunts, its own mechanic) and calls <see cref="Api.Register"/>;
    /// the framework builds the game monster, moves the model without animations, runs the shared damage system, and hooks
    /// it into LethalConfig, Coroner and Extermination Crew. On its own it adds no monsters.</summary>
    [BepInPlugin(Guid, Name, Version)]
    [BepInDependency("evaisa.lethallib")]
    [BepInDependency(LethalConfigSupport.Guid, BepInDependency.DependencyFlags.SoftDependency)]
    [BepInDependency(LobbyCompat.Guid, BepInDependency.DependencyFlags.SoftDependency)]
    [BepInDependency(Hooks.CoronerGuid, BepInDependency.DependencyFlags.SoftDependency)]
    [BepInDependency(Hooks.HunterGuid, BepInDependency.DependencyFlags.SoftDependency)]
    [BepInDependency(Hooks.EcdaGuid, BepInDependency.DependencyFlags.SoftDependency)]
    public class Plugin : BaseUnityPlugin
    {
        public const string Guid = "nine78.monsterframework", Name = "Monster Framework", Version = "0.1.22";
        internal const string Description = "A base for monster mods: health, damage, spawns and settings for every monster built on it, with Coroner and Extermination Crew support.";
        internal static ManualLogSource Log;
        internal static Plugin Instance;

        void Awake()
        {
            Instance = this;
            Log = Logger;
            Warmup.Bind(Config);
            LethalConfigSupport.TryRegister(Config, Description, Log);
            LobbyCompat.TryRegister(Log);
            var harmony = new Harmony(Guid);
            harmony.PatchAll(typeof(Patches));
            Warmup.Patch(harmony);
            Hooks.LeaveOursAlone(harmony);
            Prey.Bind(Config);
            Prey.Patch(harmony);
            Flight.Patch(harmony);
#if DEBUG
            SelfTest.Start(gameObject);
#endif
            Log.LogInfo($"{Name} {Version} loaded");
        }

        [HarmonyPatch]
        static class Patches
        {
            [HarmonyPostfix, HarmonyPatch(typeof(StartOfRound), "Start")]
            static void Joined() { Net.Hook(); MonsterType.CheckNames(); }

            [HarmonyPostfix, HarmonyPatch(typeof(StartOfRound), "OnDestroy")]
            static void Left() => Net.Unhook();
        }
    }
}
