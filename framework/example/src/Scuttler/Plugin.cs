using System.IO;
using BepInEx;
using MonsterFramework;
using UnityEngine;

namespace Scuttler
{
    /// <summary>An example monster mod built on Monster Framework: everything a monster needs is the spec below and its
    /// mechanic (ScuttlerMechanic.cs). The model, its textures and sounds are in the asset bundle "scuttler" next to the DLL,
    /// built from model/ by Monster Framework's tools/build_monster.sh.</summary>
    [BepInPlugin(Guid, Name, Version)]
    [BepInDependency(MonsterFramework.Plugin.Guid)]
    public class Plugin : BaseUnityPlugin
    {
        /// <summary>The plugin's BepInEx id, its display name and its version.</summary>
        public const string Guid = "nine78.example.scuttler", Name = "Scuttler", Version = "0.1.0";

        void Awake()
        {
            var bundle = AssetBundle.LoadFromFile(Path.Combine(Path.GetDirectoryName(Info.Location), "scuttler"));
            if (bundle == null) { Logger.LogError("The scuttler bundle is missing: reinstall the mod"); return; }
            Api.Register(this, new MonsterSpec
            {
                Name = "Scuttler",
                Model = bundle.LoadAsset<GameObject>("Monster"),
                Health = 3,
                Damage = 20,
                Speed = 3f,
                ChaseSpeed = 6f,
                Where = Where.Inside,
                Spawns = "All = 15",
                PowerLevel = 1f,
                MaxCount = 3,
                Behaviour = HuntStyle.Hunter,
                Mechanic = typeof(ScuttlerMechanic),
                DeathLine = "Was dragged down by a scuttler.",
                Description = "SCUTTLER\n\nA low, four-legged scavenger of the facility's lower floors. Slow to notice you, quick once it has. Wounded scuttlers panic and run faster.",
                Roar = bundle.LoadAsset<AudioClip>("roar"),
                Hurt = bundle.LoadAsset<AudioClip>("hurt"),
                Die = bundle.LoadAsset<AudioClip>("die"),
                Attack = bundle.LoadAsset<AudioClip>("attack"),
            });
        }
    }
}
