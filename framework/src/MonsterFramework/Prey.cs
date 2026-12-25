using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace MonsterFramework
{
    /// <summary>Prey: framework monsters that other monsters hunt the way they hunt players (<see cref="MonsterSpec.Prey"/>).
    /// The game's monsters only ever chase players (their targets are players, picked in each monster's own DoAIInterval), so
    /// each hunting monster's DoAIInterval gets a postfix: on its owner, after its own decision, if it sees prey closer than
    /// the player it's after (or isn't after anyone), it goes to the prey instead. The kill happens on contact, in the prey's own
    /// code (<see cref="MonsterAI.OnCollideWithEnemy"/>), so no monster's attack code is touched. Framework monsters that
    /// aren't prey go for prey they see while roaming. Which game monsters hunt is a setting (class names).</summary>
    internal static class Prey
    {
        static readonly List<MonsterAI> alive = new List<MonsterAI>();
        static readonly HashSet<string> hunters = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        // game monsters that hunt only the prey naming them in MonsterSpec.HuntedBy (patched when that prey registers)
        static readonly HashSet<string> named = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        static readonly HashSet<string> patchedKinds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        static Harmony harmony;
        static ConfigEntry<string> huntersSetting;
        static ConfigEntry<float> sightSetting;

        /// <summary>The game's monsters that hunt prey by default: the ones that walk to what they chase. Left out: Eyeless dogs
        /// (blind: they come to a prey's sounds instead, see MonsterSpec.SoundsAttractMonsters), hoarding bugs, snare fleas,
        /// jesters, barbers, Old Birds, and monsters that don't move to their prey.</summary>
        internal const string DefaultHunters = "CrawlerAI, FlowermanAI, SandSpiderAI, NutcrackerEnemyAI, MaskedPlayerEnemy, ButlerEnemyAI, " +
            "BlobAI, SpringManAI, BaboonBirdAI, BushWolfEnemy, CaveDwellerAI, ForestGiantAI";

        internal static IReadOnlyList<MonsterAI> Alive => alive;

        internal static void Bind(ConfigFile cfg)
        {
            huntersSetting = cfg.Bind("Prey", "Hunters", DefaultHunters,
                "The game's (or other mods') monsters, by class name, that hunt prey monsters (like the Virox Drone) the way they hunt players. Framework monsters always do. Needs a restart.");
            sightSetting = cfg.Bind("Prey", "SightRange", 20f, new ConfigDescription("How far a hunting monster sees prey, in metres.", new AcceptableValueRange<float>(5f, 60f)));
            foreach (var n in huntersSetting.Value.Split(',')) if (!string.IsNullOrWhiteSpace(n)) hunters.Add(n.Trim());
        }

        /// <summary>Patches the DoAIInterval of every hunting class that has its own.</summary>
        internal static void Patch(Harmony h)
        {
            harmony = h;
            int patched = hunters.Count(PatchKind);
            Plugin.Log.LogInfo($"Prey hunters: {patched} monster kinds hunt prey");
        }

        static bool PatchKind(string name)
        {
            if (patchedKinds.Contains(name)) return true;
            var t = TypeFinder.Find(name);
            if (t == null || !typeof(EnemyAI).IsAssignableFrom(t) || typeof(MonsterAI).IsAssignableFrom(t)) { Plugin.Log.LogInfo($"Prey hunters: no monster class called {name} here"); return false; }
            var m = AccessTools.DeclaredMethod(t, "DoAIInterval");
            if (m == null) { Plugin.Log.LogInfo($"Prey hunters: {name} has no DoAIInterval of its own, so it can't be steered"); return false; }
            try { harmony.Patch(m, postfix: new HarmonyMethod(typeof(Prey), nameof(AfterInterval))); patchedKinds.Add(name); return true; }
            catch (Exception x) { Plugin.Log.LogWarning($"Prey hunters: couldn't patch {name}: {x.Message}"); return false; }
        }

        /// <summary>A prey monster with its own HuntedBy list registered: the game's monsters it names get steered too (they
        /// hunt only the prey that names them, unless they're in the Hunters setting as well).</summary>
        internal static void AddNamedHunters(string kinds)
        {
            if (harmony == null || string.IsNullOrWhiteSpace(kinds)) return;
            foreach (var part in kinds.Split(','))
            {
                string n = part.Trim();
                if (n.Length == 0 || MonsterType.All.Any(t => MonsterType.Norm(t.Name) == MonsterType.Norm(n))) continue;   // a framework monster's name
                if (PatchKind(n)) named.Add(n);
            }
        }

        /// <summary>Does this hunter go after this prey? A prey's own HuntedBy list, else the Hunters setting (framework
        /// monsters always).</summary>
        internal static bool HuntedBy(MonsterAI prey, EnemyAI hunter)
        {
            string only = prey?.Type?.Spec.HuntedBy;
            if (!string.IsNullOrWhiteSpace(only)) return Api.IsKind(hunter, only);
            return hunter is MonsterAI || hunters.Contains(hunter.GetType().Name);
        }

        internal static void Add(MonsterAI m) { if (m != null && !alive.Contains(m)) alive.Add(m); }
        internal static void Remove(MonsterAI m) { alive.Remove(m); alive.RemoveAll(x => x == null); }

        /// <summary>Does this monster hunt prey? Framework monsters that hurt players and aren't prey; game monsters on the list.</summary>
        internal static bool IsHunter(EnemyAI e)
        {
            if (e == null || e.isEnemyDead) return false;
            if (e is MonsterAI m) return m.Type != null && !m.Type.Spec.Prey && m.Type.Spec.Behaviour != HuntStyle.Neutral && m.Type.Spec.Behaviour != HuntStyle.Custom && m.Type.Damage.Value > 0;
            return hunters.Contains(e.GetType().Name) || named.Contains(e.GetType().Name);
        }

        // A hunting class's own DoAIInterval: right after its decision step, the one place its destination can be changed for a tick.
        static void AfterInterval(EnemyAI __instance)
        {
            try { Steer(__instance, sightSetting?.Value ?? 20f); }
            catch (Exception x) { Plugin.Log.LogDebug($"Prey: {x.Message}"); }
        }

        /// <summary>On the hunter's owner: the nearest prey it can see, if nearer than the player it's after; it goes there.</summary>
        internal static void Steer(EnemyAI h, float sight)
        {
            if (alive.Count == 0 || h == null || !h.IsOwner || h.isEnemyDead || h.stunNormalizedTimer > 0f || h.inSpecialAnimation) return;
            if (h.agent == null || !h.agent.enabled || !h.agent.isOnNavMesh || h.eye == null) return;
            MonsterAI best = null; float bestD = float.MaxValue;
            var at = h.transform.position;
            for (int i = alive.Count - 1; i >= 0; i--)
            {
                var p = alive[i];
                if (p == null) { alive.RemoveAt(i); continue; }
                if (p == h || p.isEnemyDead || p.isOutside != h.isOutside || p.inSpecialAnimation || !HuntedBy(p, h)) continue;
                float d = Vector3.Distance(at, p.transform.position);
                if (d > sight || d >= bestD) continue;
                // close by it notices whichever way it faces; further off it has to see it
                if (d > 4f && !h.CheckLineOfSightForPosition(p.transform.position + Vector3.up * 0.5f, 90f, (int)sight, 4f)) continue;
                best = p; bestD = d;
            }
            if (best == null) return;
            var player = h.targetPlayer;
            if (player != null && !player.isPlayerDead && player.isPlayerControlled && Vector3.Distance(at, player.transform.position) <= bestD) return;
            var to = best.transform.position;
            // a flier is in the air: the hunter goes to the ground under it (and reaches up, or waits for it to come down)
            if (best.Flight != null && !Ground(to, out to)) return;
            h.movingTowardsTargetPlayer = false;
            h.SetDestinationToPosition(to, checkForPath: false);
            h.agent.SetDestination(to);
        }

        /// <summary>The walkable point under a spot in the air, if there is one within reach.</summary>
        static bool Ground(Vector3 above, out Vector3 at)
        {
            at = above;
            int mask = StartOfRound.Instance != null ? StartOfRound.Instance.collidersAndRoomMaskAndDefault : ~0;
            var from = Physics.Raycast(above, Vector3.down, out var hit, 120f, mask, QueryTriggerInteraction.Ignore) ? hit.point : above;
            if (!UnityEngine.AI.NavMesh.SamplePosition(from, out var nav, 8f, UnityEngine.AI.NavMesh.AllAreas)) return false;
            at = nav.position;
            return true;
        }
    }
}
