using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using BepInEx.Bootstrap;
using GameNetcodeStuff;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

namespace MonsterFramework
{
    /// <summary>The automatic hooks her words ask for: Coroner (a death line per monster) and Extermination Crew (framework
    /// monsters count for clears, with a drop tier; their bodies come from the model). Both are soft dependencies: only the
    /// NoInlining methods touch their types, and only when they're installed. LethalConfig: see MonsterType.BindSettings.</summary>
    internal static class Hooks
    {
        internal const string CoronerGuid = "com.elitemastereric.coroner", HunterGuid = "nine78.exterminationcrew", EcdaGuid = "nwnt.EverythingCanDieAlternative";
        static bool Has(string guid) => Chainloader.PluginInfos.ContainsKey(guid);

        internal static void Registered(MonsterType t)
        {
            if (Has(CoronerGuid)) try { CoronerRegister(t); } catch (System.Exception e) { Plugin.Log.LogWarning($"Couldn't give Coroner a death line for {t.Name}: {e.Message}"); }
            if (Has(HunterGuid)) try { HunterRegister(t); } catch (System.Exception e) { Plugin.Log.LogWarning($"Couldn't tell Extermination Crew about {t.Name}: {e.Message}"); }
        }

        // ---------------- EverythingCanDie Alternative ----------------
        /// <summary>Her answer: the framework's damage covers only framework monsters, and other monsters stay with
        /// EverythingCanDie Alternative. That mod takes over every monster's health (it set ours to 999 and despawned the
        /// corpse), so its own per-monster switch, IsModEnabledForEnemy, answers "no" for framework monsters. Nothing else of
        /// it changes, and its config file is never written.</summary>
        internal static void LeaveOursAlone(HarmonyLib.Harmony h)
        {
            if (!Has(EcdaGuid)) return;
            var m = HarmonyLib.AccessTools.Method("EverythingCanDieAlternative.Plugin:IsModEnabledForEnemy", new[] { typeof(string) });
            if (m == null) { Plugin.Log.LogWarning("EverythingCanDie Alternative is installed but its per-monster switch wasn't found: it may take over framework monsters' health"); return; }
            h.Patch(m, postfix: new HarmonyLib.HarmonyMethod(typeof(Hooks), nameof(NotOurs)));
        }

        static void NotOurs(string mobName, ref bool __result)
        {
            if (!__result || mobName == null) return;
            string n = MonsterType.Norm(mobName);
            foreach (var t in MonsterType.All) if (t.Key == n) { __result = false; return; }
        }

        // ---------------- Coroner ----------------
        static readonly Dictionary<string, object> causes = new Dictionary<string, object>();
        internal static string CoronerKey(MonsterType t) => "DeathMonsterFramework" + new string(t.Name.Where(char.IsLetterOrDigit).ToArray());
        internal static string CoronerLine(MonsterType t) => string.IsNullOrWhiteSpace(t.Spec.DeathLine) ? $"Was killed by a {t.Name}." : t.Spec.DeathLine;

        [MethodImpl(MethodImplOptions.NoInlining)]
        static void CoronerRegister(MonsterType t)
        {
            string key = CoronerKey(t);
            if (Coroner.API.IsRegistered(key)) { Plugin.Log.LogWarning($"Coroner already has a death line called {key}"); return; }
            causes[key] = Coroner.API.Register(key);
            AddLine(key, CoronerLine(t));
        }

        /// <summary>Coroner reads its lines from XML files it ships; a monster made by the framework has none, so its line is
        /// added to Coroner's loaded language tables (every one, so any language shows it).</summary>
        static void AddLine(string key, string line)
        {
            var plugin = Coroner.Plugin.Instance;
            int added = 0;
            foreach (var f in plugin.GetType().GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).Concat(
                     plugin.GetType().GetProperties(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).Where(p => p.GetIndexParameters().Length == 0).Cast<MemberInfo>()))
            {
                object handler = f is FieldInfo fi ? fi.GetValue(plugin) : ((PropertyInfo)f).GetValue(plugin);
                if (handler == null || handler.GetType().Name != "LanguageHandler") continue;
                var data = handler.GetType().GetField("languageData", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(handler) as Dictionary<string, List<string>>;
                if (data == null) continue;
                data[key] = new List<string> { line };
                added++;
            }
            if (added == 0) Plugin.Log.LogWarning("Coroner's language tables weren't found; its report will show the line's name instead of the text");
        }

        /// <summary>On the hit player's computer, before the damage: if it will kill them, tell Coroner which monster did it.</summary>
        internal static void BeforePlayerHit(MonsterAI m, PlayerControllerB p, int damage)
        {
            if (m?.Type == null || p == null || p.health - damage > 0 || !Has(CoronerGuid)) return;
            try { CoronerTell(p, CoronerKey(m.Type)); } catch (System.Exception e) { Plugin.Log.LogWarning("Couldn't tell Coroner how a player died: " + e.Message); }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static void CoronerTell(PlayerControllerB p, string key)
        {
            if (causes.TryGetValue(key, out var c)) Coroner.API.SetCauseOfDeath(p, (Coroner.AdvancedCauseOfDeath)c);
        }

        internal static string CoronerTextFor(PlayerControllerB p) => Has(CoronerGuid) ? CoronerText(p) : null;

        [MethodImpl(MethodImplOptions.NoInlining)]
        static string CoronerText(PlayerControllerB p)
        {
            var c = Coroner.API.GetCauseOfDeath(p);
            return c.HasValue ? Coroner.API.StringifyCauseOfDeath(c.Value, null) : null;
        }

        // ---------------- Extermination Crew ----------------
        internal static int Tier(MonsterType t) => t.Spec.DropTier >= 0 ? Mathf.Clamp(t.Spec.DropTier, 0, 4)
            : t.PowerLevel.Value <= 1f ? 1 : t.PowerLevel.Value <= 2f ? 2 : t.PowerLevel.Value <= 3f ? 3 : 4;

        [MethodImpl(MethodImplOptions.NoInlining)]
        static void HunterRegister(MonsterType t)
        {
            ExterminationCrew.Api.SetTier(t.EnemyType.enemyName, Tier(t));
            if (t.Damage.Value > 0) ExterminationCrew.Api.AlwaysCount(t.EnemyType.enemyName);
        }

#if DEBUG
        // for the self-test only
        internal static bool EcdaHandles(EnemyAI e) => Has(EcdaGuid) && (bool)HarmonyLib.AccessTools.Method("EverythingCanDieAlternative.Plugin:IsModEnabledForEnemy").Invoke(null, new object[] { e.enemyType.enemyName });
        internal static bool HunterPresent => Has(HunterGuid);
        internal static bool HunterCounts(EnemyAI e) => HCounts(e);
        internal static int HunterTier(EnemyAI e) => HTier(e);
        [MethodImpl(MethodImplOptions.NoInlining)] static bool HCounts(EnemyAI e) => ExterminationCrew.Api.Counts(e);
        [MethodImpl(MethodImplOptions.NoInlining)] static int HTier(EnemyAI e) => ExterminationCrew.Api.Tier(e);
        /// <summary>One of Extermination Crew's own settings as the running game has it (null: not installed, or no such setting
        /// in its version). Read through BepInEx, so nothing of EC's is needed at build time.</summary>
        internal static object HunterSetting(string section, string key)
        {
            if (!Chainloader.PluginInfos.TryGetValue(HunterGuid, out var info) || info?.Instance == null) return null;
            var cfg = info.Instance.Config;
            var def = cfg.Keys.FirstOrDefault(k => k.Section == section && k.Key == key);
            return def != null ? cfg[def].BoxedValue : null;
        }
        /// <summary>Did Extermination Crew see this monster come out of a vent (its API since 0.4.44, by reflection; null: an
        /// older version without it).</summary>
        internal static bool? HunterFromVent(EnemyAI e)
        {
            if (!Has(HunterGuid)) return null;
            var m = HarmonyLib.AccessTools.Method("ExterminationCrew.Api:CameFromVent", new[] { typeof(EnemyAI) });
            return m != null ? (bool?)(bool)m.Invoke(null, new object[] { e }) : null;
        }
        internal static string HunterVersion => Chainloader.PluginInfos.TryGetValue(HunterGuid, out var info) ? info?.Metadata?.Version?.ToString() : null;
        internal static bool CoronerHas(MonsterType t) => Has(CoronerGuid) && causes.ContainsKey(CoronerKey(t));
        internal static string CoronerLineNow(MonsterType t) => Has(CoronerGuid) && causes.TryGetValue(CoronerKey(t), out var c) ? CStr(c) : null;
        [MethodImpl(MethodImplOptions.NoInlining)] static string CStr(object c) => Coroner.API.StringifyCauseOfDeath((Coroner.AdvancedCauseOfDeath)c, null);
        internal static void CoronerClear(PlayerControllerB p) { if (Has(CoronerGuid)) CClear(p); }
        [MethodImpl(MethodImplOptions.NoInlining)] static void CClear(PlayerControllerB p) => Coroner.API.ClearCauseOfDeath(p);
#endif
    }

    /// <summary>The framework's named messages, all passed on by the host to everyone else: a hit's lunge (so everyone sees the
    /// monster strike; the hit itself happens on the hit player's computer), a sound (so everyone hears the same clip from the
    /// monster), and a mechanic's own message (two numbers, to everyone or to the host only). Each starts with the monster's
    /// network id.</summary>
    internal static class Net
    {
        const string LungeMsg = "MonsterFramework.Lunge", SoundMsg = "MonsterFramework.Sound", MechMsg = "MonsterFramework.Mech";
        static bool hooked;

        internal static void Hook()
        {
            var m = NetworkManager.Singleton?.CustomMessagingManager;
            if (m == null || hooked) return;
            hooked = true;
            foreach (var msg in new[] { LungeMsg, SoundMsg, MechMsg })
            {
                string name = msg;
                m.RegisterNamedMessageHandler(name, (from, r) => Received(name, from, r));
            }
        }

        internal static void Unhook()
        {
            var m = NetworkManager.Singleton?.CustomMessagingManager;
            if (m != null) foreach (var msg in new[] { LungeMsg, SoundMsg, MechMsg }) m.UnregisterNamedMessageHandler(msg);
            hooked = false;
        }

        internal static void Lunge(MonsterAI ai) => Send(LungeMsg, Payload(ai, 0), serverOnly: false);

        internal static void Sound(MonsterAI ai, int evt, int clip)
        {
            var d = Payload(ai, 4);
            if (d == null) return;
            BitConverter.GetBytes((ushort)evt).CopyTo(d, 8);
            BitConverter.GetBytes((ushort)clip).CopyTo(d, 10);
            Send(SoundMsg, d, serverOnly: false);
        }

        /// <summary>A mechanic's message: delivered here at once (to everyone) or on the host (server only), and sent on.</summary>
        internal static void Mech(MonsterAI ai, int code, int value, bool toServerOnly)
        {
            var nm = NetworkManager.Singleton;
            if (ai == null) return;
            if (!toServerOnly || nm == null || nm.IsServer) ai.Deliver(code, value);
            if (toServerOnly && (nm == null || nm.IsServer)) return;
            var d = Payload(ai, 9);
            if (d == null) return;
            d[8] = (byte)(toServerOnly ? 1 : 0);
            BitConverter.GetBytes(code).CopyTo(d, 9);
            BitConverter.GetBytes(value).CopyTo(d, 13);
            Send(MechMsg, d, toServerOnly);
        }

        static byte[] Payload(MonsterAI ai, int extra)
        {
            if (ai == null || !ai.IsSpawned) return null;
            var d = new byte[8 + extra];
            BitConverter.GetBytes(ai.NetworkObjectId).CopyTo(d, 0);
            return d;
        }

        /// <summary>From this computer: the host sends to everyone else, anyone else to the host (who passes it on).</summary>
        static void Send(string msg, byte[] data, bool serverOnly)
        {
            var nm = NetworkManager.Singleton;
            if (data == null || nm?.CustomMessagingManager == null || !nm.IsListening) return;
            if (nm.IsServer) { if (!serverOnly) Broadcast(msg, data, NetworkManager.ServerClientId); return; }
            using (var w = new FastBufferWriter(data.Length, Allocator.Temp))
            {
                w.WriteBytesSafe(data);
                nm.CustomMessagingManager.SendNamedMessage(msg, NetworkManager.ServerClientId, w);
            }
        }

        static void Broadcast(string msg, byte[] data, ulong except)
        {
            var nm = NetworkManager.Singleton;
            using (var w = new FastBufferWriter(data.Length, Allocator.Temp))
            {
                w.WriteBytesSafe(data);
                foreach (var c in nm.ConnectedClientsIds) if (c != except && c != NetworkManager.ServerClientId) nm.CustomMessagingManager.SendNamedMessage(msg, c, w);
            }
        }

        static void Received(string msg, ulong from, FastBufferReader r)
        {
            var nm = NetworkManager.Singleton;
            if (nm == null) return;
            int n = r.Length - r.Position;
            if (n < 8 || n > 64) return;
            var data = new byte[n];
            r.ReadBytesSafe(ref data, n);
            bool serverOnly = msg == MechMsg && n >= 17 && data[8] == 1;
            if (nm.IsServer && !serverOnly) Broadcast(msg, data, from);   // pass it on to everyone else
            if (serverOnly && !nm.IsServer) return;
            ulong id = BitConverter.ToUInt64(data, 0);
            if (!nm.SpawnManager.SpawnedObjects.TryGetValue(id, out var no) || no == null || !no.TryGetComponent<MonsterAI>(out var ai)) return;
            if (msg == LungeMsg) ai.Motion?.Lunge();
            else if (msg == SoundMsg && n >= 12) ai.PlayLocal(BitConverter.ToUInt16(data, 8), BitConverter.ToUInt16(data, 10));
            else if (msg == MechMsg && n >= 17) ai.Deliver(BitConverter.ToInt32(data, 9), BitConverter.ToInt32(data, 13));
        }
    }
}
