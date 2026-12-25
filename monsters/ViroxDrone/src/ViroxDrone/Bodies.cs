using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using BepInEx.Configuration;
using HarmonyLib;
using MonsterFramework;
using UnityEngine;

namespace ViroxDrone
{
    /// <summary>Soft hooks to the mods whose bodies a drone takes, found by name at runtime (none of them is needed). Her asks,
    /// 2026-12-17: Crew Expendable's earlier crews and Extermination Crew's monster bodies; "any other mod that spawns in
    /// bodies"; dead drones raised one for one; "ANY corpse ... proportional to the power level of the monster: a snare flea is
    /// one, a nut cracker is three"; and the sellable-bodies mods used before (Sell Bodies Fixed, and our v81 fork of it).
    /// - Human bodies (a player's, Crew Expendable's, other mods' body/corpse/ragdoll items): DronesPerBody.
    /// - A monster's corpse, or a sellable-bodies mod's item standing in for it (Extermination Crew, Sell Bodies): by danger,
    ///   see <see cref="Drones"/>. A drone's own: 1.
    /// - Those mods swap the corpse for their item after a delay and move the corpse to -10000 (Extermination Crew keeps a
    ///   Nutcracker's, which holds its gun, and records it as the body's Source): corpses wait past the longest delay, then
    ///   one moved away or with a body standing in for it is left alone, so nothing is counted twice.</summary>
    internal static class Bodies
    {
        static bool looked;
        static Type ecBody, ceBody, sbSyncer, veldScrap, remnantsBody;
        static FieldInfo veldType;
        static FieldInfo ecKind, ecSource, ratingScore, ratingOn;
        static PropertyInfo ceMiddle;
        static MethodInfo kindOf;
        static ConfigEntryBase ecDelay;
        static IDictionary sbSpawns;
        static FieldInfo ecRatingsField;
        static IDictionary ecRatings => ecRatingsField?.GetValue(null) as IDictionary;   // read fresh: EC may replace it
        static object sbCfg; static PropertyInfo sbDelay;
        static int droneKind;
        static readonly Dictionary<int, EnemyType> byKind = new Dictionary<int, EnemyType>();
        static readonly Dictionary<EnemyType, int> drones = new Dictionary<EnemyType, int>();
        static EnemyType droneType;

        static void Look()
        {
            if (looked) return;
            droneType = Api.Monsters.FirstOrDefault(m => m.Name == "Virox Drone")?.EnemyType;
            if (droneType == null) return;   // try again once the drone is registered
            looked = true;
            Plugin.DronesPerDanger.SettingChanged += (s, e) => drones.Clear();
            // Crew Expendable
            ceBody = TypeFinder.Find("CrewExpendable.CrewBody");
            ceMiddle = ceBody != null ? AccessTools.Property(ceBody, "Middle") : null;
            // Extermination Crew
            ecBody = TypeFinder.Find("ExterminationCrew.MonsterBody");
            ecKind = ecBody != null ? AccessTools.Field(ecBody, "Kind") : null;
            ecSource = ecBody != null ? AccessTools.Field(ecBody, "Source") : null;
            var kinds = TypeFinder.Find("ExterminationCrew.Kinds");
            kindOf = kinds != null ? AccessTools.Method(kinds, "Of", new[] { typeof(EnemyType) }) : null;
            droneKind = KindOf(droneType);
            var ecPlugin = TypeFinder.Find("ExterminationCrew.Plugin");
            ecDelay = ecPlugin != null ? AccessTools.Field(ecPlugin, "BodyDelay")?.GetValue(null) as ConfigEntryBase : null;
            var danger = TypeFinder.Find("ExterminationCrew.Danger");
            ecRatingsField = danger != null ? AccessTools.Field(danger, "ByType") : null;
            var rating = TypeFinder.Find("ExterminationCrew.Danger+Rating");
            ratingScore = rating != null ? AccessTools.Field(rating, "Score") : null;
            ratingOn = rating != null ? AccessTools.Field(rating, "On") : null;
            // Sell Bodies Fixed (Entity378) and our v81 fork: same names
            sbSyncer = TypeFinder.Find("SellBodies.Monos.BodySyncer");
            var sbPlugin = TypeFinder.Find("SellBodies.Plugin");
            var sbInstance = sbPlugin != null ? AccessTools.Field(sbPlugin, "instance")?.GetValue(null) : null;
            sbSpawns = sbInstance != null ? AccessTools.Field(sbPlugin, "BodySpawns")?.GetValue(sbInstance) as IDictionary : null;
            sbCfg = sbPlugin != null ? AccessTools.Property(sbPlugin, "cfg")?.GetValue(null) : null;
            sbDelay = sbCfg != null ? AccessTools.Property(sbCfg.GetType(), "BODY_SPAWN_DELAY") : null;
            // VELD Enhanced Monsters 1.4.0: EnemyScrap carries the monster's EnemyType; the corpse is moved away at once
            veldScrap = TypeFinder.Find("EnhancedMonsters.Monobehaviours.EnemyScrap");
            veldType = veldScrap != null ? AccessTools.Field(veldScrap, "enemyType") : null;
            // KawaiiBone Remnants 1.4.4: earlier crews' bodies (its class name ends in Object, so the name rule misses it)
            remnantsBody = TypeFinder.Find("Remnants.Behaviours.BodyGrabbableObject");
            Plugin.Log.LogInfo("Bodies drones can take: crew members'; " +
                $"Crew Expendable {(ceBody != null ? "found" : "not installed")}; " +
                $"Extermination Crew {(ecBody != null ? $"found (drone kind {droneKind}, body delay {Delay(ecDelay):0.0} s, danger scores {(ecRatings != null ? ecRatings.Count + " monsters" : "not readable")})" : "not installed")}; " +
                $"Enhanced Monsters {(veldScrap != null ? "found" : "not installed")}; Remnants {(remnantsBody != null ? "found" : "not installed")}; " +
                $"Sell Bodies {(sbSyncer != null ? $"found ({(sbSpawns != null ? sbSpawns.Count + " body items" : "body list not readable")}, delay {SbDelay:0.0} s)" : "not installed")}; " +
                "any item named a body, corpse or ragdoll; dead monsters");
        }

        static float Delay(ConfigEntryBase c) { try { return c != null ? Convert.ToSingle(c.BoxedValue) : 4f; } catch { return 4f; } }
        static float SbDelay { get { try { return sbDelay != null ? Convert.ToSingle(sbDelay.GetValue(sbCfg)) : 4f; } catch { return 4f; } } }

        static int KindOf(EnemyType t) { try { return kindOf != null && t != null ? (int)kindOf.Invoke(null, new object[] { t }) : 0; } catch { return 0; } }

        internal static bool EcLoaded { get { Look(); return ecBody != null; } }

        /// <summary>Seconds after a death before a mod may have swapped the corpse for its body item (0 with none of them).</summary>
        internal static float SwapDelay
        {
            get
            {
                Look();
                float d = 0f;
                if (ecBody != null) d = Mathf.Max(d, Delay(ecDelay));
                if (sbSyncer != null) d = Mathf.Max(d, SbDelay);
                return d;
            }
        }

        /// <summary>Kept for test 10/11: Extermination Crew's delay.</summary>
        internal static float EcBodyDelay { get { Look(); return ecBody != null ? Delay(ecDelay) : 0f; } }

        internal static bool IsDroneType(EnemyType t) { Look(); return t != null && (t == droneType || t.enemyName == "Virox Drone"); }
        internal static bool IsDrone(EnemyAI m) => m != null && m.enemyType != null && (m.enemyType == droneType || m.enemyType.enemyName == "Virox Drone");

        static EnemyType ByKind(int kind)
        {
            if (kind == 0) return null;
            if (!byKind.TryGetValue(kind, out var t))
            {
                foreach (var e in Resources.FindObjectsOfTypeAll<EnemyType>()) { int k = KindOf(e); if (k != 0 && !byKind.ContainsKey(k)) byKind[k] = e; }
                byKind.TryGetValue(kind, out t);
            }
            return t;
        }

        static EnemyType ByName(string name) => Resources.FindObjectsOfTypeAll<EnemyType>().FirstOrDefault(e => e != null && e.enemyName == name);

        /// <summary>A sellable-bodies mod's item standing in for a dead monster: which monster (null if unknown), and the
        /// modded-monster power level Sell Bodies files unknown ones under (0 if none). False if it isn't one.</summary>
        internal static bool MonsterBody(GrabbableObject g, out EnemyType type, out int moddedPower)
        {
            Look();
            type = null; moddedPower = 0;
            if (g == null) return false;
            if (ecBody != null && ecBody.IsInstanceOfType(g))
            {
                try { type = ByKind((int)ecKind.GetValue(g)); } catch { }   // still a monster's body, of a kind that isn't known
                return true;
            }
            if (veldScrap != null && veldScrap.IsInstanceOfType(g))
            {
                try { type = veldType?.GetValue(g) as EnemyType; } catch { }   // still a monster's body, of a kind that isn't known
                return true;
            }
            if (sbSyncer != null && g.GetComponent(sbSyncer) != null)
            {
                if (sbSpawns != null)
                    foreach (DictionaryEntry kv in sbSpawns)
                        if (kv.Value is Item it && (it == g.itemProperties || (it.spawnPrefab != null && g.itemProperties != null && it.itemName == g.itemProperties.itemName)))
                        {
                            var name = kv.Key as string ?? "";
                            if (name.StartsWith("ModdedEnemyPowerLevel")) int.TryParse(name.Substring("ModdedEnemyPowerLevel".Length), out moddedPower);
                            else type = ByName(name);
                            break;
                        }
                return true;
            }
            return false;
        }

        /// <summary>A body item of a dead Virox Drone (Extermination Crew's or Sell Bodies').</summary>
        internal static bool IsBodyOfDrone(GrabbableObject g) => MonsterBody(g, out var t, out _) && t != null && t == droneType;
        internal static bool IsEcBodyOfDrone(GrabbableObject g) { Look(); return g != null && ecBody != null && ecBody.IsInstanceOfType(g) && IsBodyOfDrone(g); }

        /// <summary>Corpses (by NetworkObjectId) that an Extermination Crew body stands in for, though the corpse stayed.</summary>
        internal static HashSet<ulong> StoodInFor()
        {
            Look();
            var set = new HashSet<ulong>();
            if (ecBody == null || ecSource == null) return set;
            foreach (var o in UnityEngine.Object.FindObjectsOfType(ecBody))
                try { var s = (ulong)ecSource.GetValue(o); if (s != 0) set.Add(s); } catch { }   // a body that can't say where it came from is left out
            return set;
        }

        /// <summary>Another mod's human body item: Crew Expendable's, or any item whose class is named a body, corpse or
        /// ragdoll (monster-body items and the game's own player ragdoll item are handled apart).</summary>
        internal static bool LooksLikeBody(GrabbableObject g)
        {
            if (g == null || g is RagdollGrabbableObject) return false;
            Look();
            var t = g.GetType();
            if ((ecBody != null && ecBody.IsAssignableFrom(t)) || (ceBody != null && ceBody.IsAssignableFrom(t)) || (remnantsBody != null && remnantsBody.IsAssignableFrom(t))) return true;
            var n = t.Name;
            return n.EndsWith("Body", StringComparison.Ordinal) || n.IndexOf("Corpse", StringComparison.OrdinalIgnoreCase) >= 0
                || n.IndexOf("Ragdoll", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>Where to hover over a body item: Crew Expendable's body knows its middle (its parts lie away from the item).</summary>
        internal static Vector3 Middle(GrabbableObject g)
        {
            if (g == null) return Vector3.zero;
            if (ceMiddle != null && ceBody != null && ceBody.IsInstanceOfType(g))
                try { return (Vector3)ceMiddle.GetValue(g); } catch { }   // unreadable: the object's own position stands in
            return g.transform.position;
        }

        /// <summary>Extermination Crew's danger score for a monster (the higher of its inside and outside scores), or null.</summary>
        static float? Score(EnemyType t)
        {
            if (t == null || ecRatings == null || ratingScore == null || !ecRatings.Contains(t)) return null;
            try
            {
                var r = ecRatings[t];
                var score = (float[])ratingScore.GetValue(r);
                var on = ratingOn != null ? (bool[])ratingOn.GetValue(r) : new[] { true, true };
                float best = -1f;
                for (int i = 0; i < score.Length; i++) if (on.Length <= i || on[i] || !on.Any(x => x)) best = Mathf.Max(best, score[i]);
                return best >= 0f ? best : (float?)null;
            }
            catch { return null; }
        }

        /// <summary>Drones from a dead monster (her rule: a snare flea 1, a Nutcracker 3): 1 for the snare flea, plus
        /// DronesPerDanger for each point of Extermination Crew's danger score above the snare flea's (2.21 and 6.22 in the
        /// 12-12 table: 1 and 3). Without a score, its power level rounded (the game gives the flea and the Nutcracker both
        /// 1). At least 1; a drone's own always 1. Logged once per monster.</summary>
        internal static int Drones(EnemyType t, int moddedPower = 0)
        {
            Look();
            if (t == null) return Mathf.Max(1, moddedPower);
            if (t == droneType) return 1;
            if (drones.TryGetValue(t, out int n)) return n;
            var s = Score(t);
            float flea = Score(ByName("Centipede")) ?? 2.21f;
            n = s.HasValue ? Mathf.Max(1, Mathf.FloorToInt(1f + Mathf.Max(0f, s.Value - flea) * Plugin.DronesPerDanger.Value + 0.5f))
                           : Mathf.Max(1, Mathf.FloorToInt(t.PowerLevel + 0.5f));
            if (s.HasValue || ecBody == null) drones[t] = n;   // with EC, wait for its scores before keeping a fallback
            Plugin.Log.LogInfo($"Drones from a dead {t.enemyName}: {n} ({(s.HasValue ? $"Extermination Crew danger {s.Value:0.00}, the snare flea's {flea:0.00}, {Plugin.DronesPerDanger.Value:0.##} per point" : $"power level {t.PowerLevel:0.##}, no danger score")})");
            return n;
        }
    }
}
