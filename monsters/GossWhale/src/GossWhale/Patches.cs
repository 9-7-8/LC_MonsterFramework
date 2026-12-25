using System;
using HarmonyLib;
using UnityEngine;

namespace GossWhale
{
    /// <summary>The two places the game's own code meets the whale.
    /// 1. Blasts (Landmine.SpawnExplosion: landmines, Old Bird missiles, Easter eggs …). The game hurts a monster only when the
    ///    blast is within 4.5 m of one point of it (its hit box's pivot), which misses most of a whale's body, and it never
    ///    says who caused a blast. After every blast, on the whale's owner: if the game's code already hurt it, it just works
    ///    out who to blame; if not, and the blast was within BlastReach of any part of its body, it takes BlastHits as well.
    /// 2. Old Bird missiles (RadMechMissile) only explode on walls, the ground and players, and fly straight through monsters.
    ///    With CatchMissiles, a missile that flies into a whale explodes on it, exactly as it would on a wall.</summary>
    internal static class BlastPatch
    {
        // Landmine.SpawnExplosion is the one place every blast in the game goes through.
        [HarmonyPostfix, HarmonyPatch(typeof(Landmine), nameof(Landmine.SpawnExplosion))]
        static void AfterBlast(Vector3 explosionPosition, float damageRange, int nonLethalDamage)
        {
            try { GossWhaleMechanic.OnBlast(explosionPosition, damageRange, nonLethalDamage); }
            catch (Exception x) { Plugin.Log.LogWarning("Goss Whale blast check: " + x.Message); }
        }
    }

    internal static class MissilePatch
    {
        // RadMechMissile.FixedUpdate moves the missile and checks what it hit: right after it, the whale is checked too.
        [HarmonyPostfix, HarmonyPatch(typeof(RadMechMissile), "FixedUpdate")]
        static void AfterMissileMove(RadMechMissile __instance)
        {
            try
            {
                if (!Plugin.CatchMissiles.Value || __instance == null || __instance.hitWall || __instance.RadMechScript == null) return;
                GossWhaleMechanic.CatchMissile(__instance);
            }
            catch (Exception x) { Plugin.Log.LogWarning("Goss Whale missile check: " + x.Message); }
        }
    }
}
