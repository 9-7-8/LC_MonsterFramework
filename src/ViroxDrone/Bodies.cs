using System;
using System.Linq;
using System.Reflection;
using BepInEx.Configuration;
using HarmonyLib;
using MonsterFramework;
using UnityEngine;

namespace ViroxDrone
{
    /// <summary>Soft hooks to the mods whose bodies a drone takes (her asks, 2026-12-17: Crew Expendable's earlier crews,
    /// Extermination Crew's monster bodies, "any other mod that spawns in bodies", and dead drones raised one for one). Found by
    /// name at runtime, so neither mod is needed: without them, the other checks still work.</summary>
    internal static class Bodies
    {
        static bool looked;
        static Type ecBody, ceBody;
        static FieldInfo ecKind;
        static PropertyInfo ceMiddle;
        static ConfigEntryBase ecDelay;
        static int droneKind;

        static void Look()
        {
            if (looked) return;
            var drone = Api.Monsters.FirstOrDefault(m => m.Name == "Virox Drone");
            if (drone?.EnemyType == null) return;   // try again once the drone is registered
            looked = true;
            ecBody = AccessTools.TypeByName("ExterminationCrew.MonsterBody");
            ecKind = ecBody != null ? AccessTools.Field(ecBody, "Kind") : null;
            ceBody = AccessTools.TypeByName("CrewExpendable.CrewBody");
            ceMiddle = ceBody != null ? AccessTools.Property(ceBody, "Middle") : null;
            var kinds = AccessTools.TypeByName("ExterminationCrew.Kinds");
            var of = kinds != null ? AccessTools.Method(kinds, "Of", new[] { typeof(EnemyType) }) : null;
            try { if (of != null) droneKind = (int)of.Invoke(null, new object[] { drone.EnemyType }); }
            catch (Exception x) { Plugin.Log.LogWarning("Couldn't read Extermination Crew's kind for the drone: " + x.Message); }
            var ecPlugin = AccessTools.TypeByName("ExterminationCrew.Plugin");
            ecDelay = ecPlugin != null ? AccessTools.Field(ecPlugin, "BodyDelay")?.GetValue(null) as ConfigEntryBase : null;
            Plugin.Log.LogInfo($"Bodies drones can take: crew members'; Crew Expendable's {(ceBody != null ? "(found)" : "(not installed)")}; " +
                $"Extermination Crew's {(ecBody != null ? $"(found, drone kind {droneKind}, body delay {EcBodyDelay:0.0} s)" : "(not installed)")}; any item named a body, corpse or ragdoll");
        }

        /// <summary>Extermination Crew is loaded: a dead monster's corpse is swapped for its body item after EcBodyDelay.</summary>
        internal static bool EcLoaded { get { Look(); return ecBody != null; } }

        /// <summary>Seconds Extermination Crew waits before it swaps a corpse for a body (0 without it).</summary>
        internal static float EcBodyDelay
        {
            get
            {
                Look();
                if (ecBody == null) return 0f;
                try { return ecDelay != null ? Convert.ToSingle(ecDelay.BoxedValue) : 2f; } catch { return 2f; }
            }
        }

        internal static bool IsDrone(MonsterAI m) => m != null && m.Type != null && m.Type.Name == "Virox Drone";

        /// <summary>Extermination Crew's body of a dead Virox Drone.</summary>
        internal static bool IsEcBodyOfDrone(GrabbableObject g)
        {
            Look();
            if (g == null || ecBody == null || ecKind == null || droneKind == 0 || !ecBody.IsInstanceOfType(g)) return false;
            try { return (int)ecKind.GetValue(g) == droneKind; } catch { return false; }
        }

        /// <summary>Another mod's body item: Crew Expendable's or Extermination Crew's, or any item whose class is named a
        /// body, corpse or ragdoll (the game's own player ragdoll item is handled apart).</summary>
        internal static bool LooksLikeBody(GrabbableObject g)
        {
            if (g == null || g is RagdollGrabbableObject) return false;
            Look();
            var t = g.GetType();
            if ((ecBody != null && ecBody.IsAssignableFrom(t)) || (ceBody != null && ceBody.IsAssignableFrom(t))) return true;
            var n = t.Name;
            return n.EndsWith("Body", StringComparison.Ordinal) || n.IndexOf("Corpse", StringComparison.OrdinalIgnoreCase) >= 0
                || n.IndexOf("Ragdoll", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>Where to hover over a body item: Crew Expendable's body knows its middle (its parts lie away from the item).</summary>
        internal static Vector3 Middle(GrabbableObject g)
        {
            if (g == null) return Vector3.zero;
            if (ceMiddle != null && ceBody != null && ceBody.IsInstanceOfType(g))
                try { return (Vector3)ceMiddle.GetValue(g); } catch { }
            return g.transform.position;
        }
    }
}
