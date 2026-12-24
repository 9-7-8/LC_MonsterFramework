using System;
using System.Runtime.CompilerServices;
using BepInEx.Bootstrap;
using BepInEx.Logging;

namespace MonsterFramework
{
    /// <summary>LobbyCompatibility support (soft dependency): everyone in a lobby needs the mod (the monsters are network
    /// sends the counts and item values to everyone). Only <see cref="Register"/> touches
    /// LobbyCompatibility's types, and only when it's installed.</summary>
    internal static class LobbyCompat
    {
        internal const string Guid = "BMX.LobbyCompatibility";

        internal static void TryRegister(ManualLogSource log)
        {
            if (!Chainloader.PluginInfos.ContainsKey(Guid)) return;
            try { Register(); }
            catch (Exception e) { log.LogWarning("Couldn't register with LobbyCompatibility: " + e.Message); }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static void Register() =>
            LobbyCompatibility.Features.PluginHelper.RegisterPlugin(Plugin.Guid, new Version(Plugin.Version),
                LobbyCompatibility.Enums.CompatibilityLevel.Everyone, LobbyCompatibility.Enums.VersionStrictness.Minor);
    }
}
