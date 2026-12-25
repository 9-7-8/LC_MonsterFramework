using System.Collections.Generic;
using System.Linq;
using GameNetcodeStuff;
using MonsterFramework;
using UnityEngine;
using UnityEngine.AI;

namespace ViroxDrone
{
    /// <summary>The swarm (her design, 2026-12-17): "virox drones should attack and kill other monsters if they have enough
    /// drones in the nearby area to win, and a fight draws in all nearby drones, and they prefer to move in clusters and if
    /// they see a virox drone they'll walk over and follow it, and the oldest drone picks where the swarm goes. Single virox
    /// drones will flee from players, but once they have a large enough swarm they'll attack." All on the owner (the host).
    /// - Cluster: a drone that sees older drones follows the oldest one it sees; a drone that sees none older leads (roams,
    ///   scavenges, picks fights), and the others end up behind it. Through a door too.
    /// - Players: a drone that's after a player with fewer than SwarmToHuntPlayers drones near it runs instead (and doesn't
    ///   sting); with enough it chases, and calls the drones near it in.
    /// - Monsters: the leader picks a monster it sees if the drones near enough can win: at least FightBase + FightPerDanger x
    ///   the monster's danger in drones (its drone count by the corpse rule: a snare flea 1, a Nutcracker 3). A fight draws in
    ///   every drone within FightCallRange. Each sting takes MonsterSting off the monster. Its corpse then makes more drones.
    /// Sounds (tools/make_sound_set.py): flee when it starts running, hunt when a swarm turns on a player, rally when it
    /// starts a fight, follow when it falls in behind a new leader.
    /// Order of a drone's decisions: run from a player, fight, work on a body, follow a rally call, go for a body, pick a
    /// fight, follow the leader, wander (doors).</summary>
    public partial class ViroxDroneMechanic
    {
        const int ChaseState = 1;
        EnemyAI fightTarget; float nextSting, nextHuntLook, nextCall;
        Vector3 rallyTo; float rallyUntil;
        bool fleeing; Vector3 fleeTo, fleeFrom; float nextFleePick, fleeUntil;
        // run nav-2: once a stunned Nutcracker was out of sight the 5 s flee ended and they went back to the body beside it;
        // now where they ran from stays a danger for 15 s: they keep running while within SwarmSight of it and leave bodies there alone
        Vector3 dangerAt; float dangerUntil;
        bool NearDanger(Vector3 at) => Time.time < dangerUntil && Vector3.Distance(at, dangerAt) < Plugin.SwarmSight.Value;
        bool forceDoor, hunting;
        MonsterAI following;
        float nextChirp;
        static readonly HashSet<EnemyAI> loggedFights = new HashSet<EnemyAI>();
        static readonly HashSet<EnemyAI> loggedTooFew = new HashSet<EnemyAI>();

        /// <summary>For the tests and the log: is it running from a player now, and what is it fighting.</summary>
        internal bool Fleeing => fleeing;
        internal bool Busy => BusyWithBody;
        internal EnemyAI FightTarget => fightTarget;
        internal float BornAt => bornAt;
        bool BusyWithBody => channelEnd > 0f || goalCode >= 0;

        /// <summary>A drone too few to hunt players never stings one, even before it has turned to run (run 2: two stings first).</summary>
        bool TooFewToSting => Plugin.FleeFromPlayers.Value && DronesNear(Monster.transform.position, Plugin.SwarmRange.Value) < Plugin.SwarmToHuntPlayers.Value;

        // ---------------- hunters' hits ----------------
        static readonly System.Reflection.MethodInfo isHunter = HarmonyLib.AccessTools.Method(TypeFinder.Find("MonsterFramework.Prey"), "IsHunter");
        static readonly HarmonyLib.AccessTools.FieldRef<MonsterAI, float> FrameworkPreyHitAt = HarmonyLib.AccessTools.FieldRefAccess<MonsterAI, float>("preyHitAt");
        static bool IsHunter(EnemyAI e) { try { return isHunter != null && (bool)isHunter.Invoke(null, new object[] { e }); } catch { return false; } }

        /// <summary>Owner: a hunting monster right next to it takes a hit off it each PreyHitEvery (test run 1: a Thumper
        /// stood 1.7 m off for 30 s and never hurt it, because the framework's hit waits for the two colliders to touch, and
        /// a hovering drone's rarely does). Shares the framework's own timer, so the two never both hit.</summary>
        void TakeHuntersHits()
        {
            if (!Plugin.OtherMonstersHunt.Value || Monster.isEnemyDead || RoundManager.Instance == null) return;
            float now = Time.time;
            if (now < FrameworkPreyHitAt(Monster)) return;
            var me = Monster.transform.position;
            foreach (var e in RoundManager.Instance.SpawnedEnemies)
            {
                if (e == null || e == Monster || e.isEnemyDead || e.isOutside != Monster.isOutside || Bodies.IsDrone(e)) continue;
                var at = e.transform.position;
                if (Mathf.Abs(at.y - me.y) > 2.5f) continue;
                float reach = 1.2f + (e.agent != null ? e.agent.radius : 0.5f) + (Monster.agent != null ? Monster.agent.radius : 0.3f);
                if (new Vector2(at.x - me.x, at.z - me.z).magnitude > reach || !IsHunter(e)) continue;
                FrameworkPreyHitAt(Monster) = now + Mathf.Max(0.2f, Monster.Type?.Spec.PreyHitEvery ?? 1f);
                Api.Damage(Monster, 1, null);
                return;
            }
        }

        static IEnumerable<MonsterAI> AliveDrones() { Alive(); return drones; }

        /// <summary>Drones (this one included) within a distance of a spot, on the same side of the facility's walls.</summary>
        int DronesNear(Vector3 at, float range) => AliveDrones().Count(d => d.isOutside == Monster.isOutside && Vector3.Distance(d.transform.position, at) <= range);

        bool Sees(Vector3 at, float range)
        {
            var eye = Monster.transform.position + Vector3.up * 0.8f;
            if (Vector3.Distance(eye, at) > range) return false;
            return !Physics.Linecast(eye, at + Vector3.up * 0.5f, StartOfRound.Instance.collidersAndRoomMaskAndDefault, QueryTriggerInteraction.Ignore);
        }

        /// <summary>Older first; equal spawn times by id, so every drone agrees.</summary>
        static bool Older(MonsterAI a, MonsterAI b)
        {
            var ma = a.Mechanic as ViroxDroneMechanic; var mb = b.Mechanic as ViroxDroneMechanic;
            float ta = ma != null ? ma.bornAt : 0f, tb = mb != null ? mb.bornAt : 0f;
            return ta < tb - 0.01f || (Mathf.Abs(ta - tb) <= 0.01f && a.NetworkObjectId < b.NetworkObjectId);
        }

        /// <summary>The oldest drone this one sees (itself if it sees none older): the one it follows.</summary>
        MonsterAI leaderCache; float leaderAt = -1f;

        /// <summary>The leader, worked out at most twice a second per drone (each check can cast a line of sight to every
        /// older drone in range, which adds up in an uncapped swarm of dozens).</summary>
        internal MonsterAI Leader()
        {
            if (Time.time - leaderAt < 0.5f && leaderCache != null && !leaderCache.isEnemyDead) return leaderCache;
            leaderAt = Time.time;
            return leaderCache = FindLeader();
        }

        MonsterAI FindLeader()
        {
            var best = Monster;
            if (!Plugin.FollowOthers.Value) return best;
            // run 5: a follower lost its leader as soon as it turned a corner (no line of sight) and stopped, so the swarm
            // fell apart. The one it follows stays its leader while it's within half again SwarmSight, seen or not.
            if (following != null && following != Monster && !following.isEnemyDead && Older(following, Monster)
                && Vector3.Distance(following.transform.position, Monster.transform.position) <= Plugin.SwarmSight.Value * 1.5f)
                best = following;
            foreach (var d in AliveDrones())
            {
                if (d == Monster || !Older(d, best)) continue;
                if (Vector3.Distance(d.transform.position, Monster.transform.position) > Plugin.SwarmSight.Value) continue;
                if (d.isOutside != Monster.isOutside || Sees(d.transform.position, Plugin.SwarmSight.Value)) best = d;   // one through a door is still followed
            }
            return best;
        }

        // ---------------- before anything else ----------------
        /// <summary>Owner: running from a player, a fight, a rally call. True when it has decided.</summary>
        bool SwarmFirst()
        {
            // a fight goes on while there's one
            if (fightTarget != null)
            {
                if (!Fightable(fightTarget) || Vector3.Distance(fightTarget.transform.position, Monster.transform.position) > Plugin.FightCallRange.Value * 1.5f) EndFight();
                else if (Plugin.FleeFromMonsters.Value && DronesNear(Monster.transform.position, Plugin.FightCallRange.Value) < Needed(fightTarget))
                {
                    // the fight turned (drones died): break off and run, all of them
                    var t = fightTarget; EndFight();
                    LogFlee(t, "the fight turned");
                    SwarmFlee(t.transform.position);
                    return true;
                }
                else { fleeing = false; Fight(); return true; }
            }
            // a player it's after: run from them, or (enough of them) chase and call the others
            var p = Monster.currentBehaviourStateIndex == ChaseState ? Monster.targetPlayer : null;
            if (p != null && !p.isPlayerDead)
            {
                int n = DronesNear(Monster.transform.position, Plugin.SwarmRange.Value);
                // players together count together: two side by side take twice SwarmToHuntPlayers
                int need = Plugin.SwarmToHuntPlayers.Value * Mathf.Max(1, PlayersNear(p.transform.position, 8f));
                if (Plugin.FleeFromPlayers.Value && n < need) { hunting = false; SwarmFlee(p.transform.position); return true; }
                if (n < need) n = 0;   // too few for this many players: carry on as before the swarm (below)
                fleeing = false;
                // run 2: this branch took every drone that had seen a player, so none ever reached or finished a body. A body
                // it has picked or is taking apart comes first (as before the swarm), and a drone too few to hunt that
                // doesn't flee (FleeFromPlayers off) just goes on as it did before the swarm
                if (BusyWithBody || n < Plugin.SwarmToHuntPlayers.Value) { hunting = false; return false; }
                if (!hunting) { hunting = true; Monster.PlaySound("hunt"); }   // low and menacing: the swarm turns on the players
                if (Time.time >= nextCall) { nextCall = Time.time + 1f; CallIn(p.transform.position, null); }
                return true;   // the framework's chase moves it
            }
            // a turret that could shoot it (in reach, in a clear line, in its sweep or already firing): the swarm runs
            var turret = TurretThreat();
            if (turret != null) { if (fightTarget != null) EndFight(); SwarmFlee(turret.centerPoint.position); return true; }
            // a trap mob that shoots (the Spark Tower), the same way
            var shooter = RangedTrapThreat();
            if (shooter != null) { if (fightTarget != null) EndFight(); SwarmFlee(shooter.transform.position); return true; }
            // a monster it isn't enough to kill, or one that can't be killed: the whole swarm runs (the user 2026-12-17: "The swarm
            // should also all flee from anything they're not enough to kill")
            if (Plugin.FleeFromMonsters.Value)
            {
                var threat = Threat();
                if (threat != null) { SwarmFlee(threat.transform.position); return true; }
            }
            // run 4: once it lost sight of the player it stopped running and roamed straight back (6.8 m -> 4.5 m); it keeps
            // running a few seconds after
            if (fleeing && (Time.time < fleeUntil || NearDanger(Monster.transform.position)) && (Plugin.FleeFromPlayers.Value || Plugin.FleeFromMonsters.Value)) { FleeStep(); return true; }
            fleeing = false; hunting = false;
            if (Time.time < rallyUntil && !BusyWithBody)   // a rally call doesn't pull a drone off a body
            {
                if (Vector3.Distance(Monster.transform.position, rallyTo) < 2.5f) rallyUntil = 0f;
                else { StopSearching(); Monster.SetDestinationToPosition(rallyTo); return true; }
            }
            return false;
        }

        static int PlayersNear(Vector3 at, float range)
        {
            int n = 0; var all = StartOfRound.Instance != null ? StartOfRound.Instance.allPlayerScripts : null;
            if (all == null) return 1;
            foreach (var pl in all) if (pl != null && pl.isPlayerControlled && !pl.isPlayerDead && Vector3.Distance(pl.transform.position, at) <= range) n++;
            return n;
        }

        EnemyAI threatCache; float nextThreatScan;
        static readonly HashSet<string> loggedFlee = new HashSet<string>();

        /// <summary>Owner, at most twice a second: the nearest monster it sees within SwarmSight that the drones near it can't beat,
        /// or that can't be killed at all. Dead monsters, drones and monsters on the other side of the walls don't count.</summary>
        EnemyAI Threat()
        {
            if (Time.time < nextThreatScan) return threatCache != null && !threatCache.isEnemyDead ? threatCache : null;
            nextThreatScan = Time.time + 0.5f;
            threatCache = null;
            var rm = RoundManager.Instance; if (rm == null) return null;
            var me = Monster.transform.position; float best = float.MaxValue; int here = -1;
            foreach (var t in rm.SpawnedEnemies)
            {
                if (t == null || t.isEnemyDead || t.enemyType == null || Bodies.IsDrone(t) || t.isOutside != Monster.isOutside || t.transform.position.y < -5000f) continue;
                if (Harmless(t)) continue;   // the user picked "Ignore harmless": only what can hurt them is run from
                if (Trap(t)) continue;       // a trap can't come after them (a Vile Vending Machine kept them off a body); one that shoots is RangedTrapThreat's
                float d = Vector3.Distance(t.transform.position, me);
                if (d > Plugin.SwarmSight.Value || d >= best || !Sees(t.transform.position, Plugin.SwarmSight.Value)) continue;
                if (here < 0) here = DronesNear(me, Plugin.FightCallRange.Value);
                bool killable = Killable(t, out _);
                if (killable && here >= Needed(t)) continue;
                best = d; threatCache = t;
                LogFlee(t, killable ? $"{here} near, {Needed(t)} needed" : "it can't be killed");
            }
            return threatCache;
        }

        // ---------------- harmless monsters ----------------
        static readonly HashSet<string> alwaysHarmless = new HashSet<string> { "DocileLocustBeesAI", "DoublewingAI" };   // Roaming locusts, Manticoils
        static readonly Dictionary<System.Type, System.Reflection.FieldInfo> fieldCache = new Dictionary<System.Type, System.Reflection.FieldInfo>();
        static readonly HashSet<string> loggedHarmless = new HashSet<string>();

        static object Field(EnemyAI t, string name)
        {
            var key = t.GetType();
            if (!fieldCache.TryGetValue(key, out var f)) fieldCache[key] = f = HarmonyLib.AccessTools.Field(key, name);
            try { return f?.GetValue(t); } catch { return null; }
        }

        /// <summary>Can't hurt a drone or a player right now: Roaming locusts, Manticoils, a Maneater still a baby, a Hoarding bug
        /// that isn't angry, a framework monster that does no damage. Anything unsure counts as able to hurt.</summary>
        internal static bool Harmless(EnemyAI t)
        {
            string why = null;
            if (t is MonsterAI m) { if (m.Type != null && m.Type.Spec.Damage <= 0) why = "does no damage"; }
            else
            {
                string cls = t.GetType().Name;
                if (alwaysHarmless.Contains(cls)) why = "passive";
                else if (cls == "CaveDwellerAI" && Field(t, "adult") is bool adult && !adult) why = "a baby";
                else if (cls == "HoarderBugAI" && Field(t, "angryTimer") is float angry && angry <= 0f && t.currentBehaviourStateIndex != 2) why = "not angry";
            }
            if (why != null && loggedHarmless.Add(t.enemyType.enemyName + why)) Plugin.Log.LogInfo($"Virox Drones don't run from a {t.enemyType.enemyName}: harmless ({why})");
            return why != null;
        }

        // ---------------- traps ----------------
        // Play night 2026-12-20: "Virox Drones flee a VileVendingMachine: 1 near, 3 needed", so a drone ran from a body lying next
        // to a vending machine instead of raising it. A mob that can't move can't chase them: it isn't run from, fought, or
        // counted as the hitter. Extermination Crew decides what's a trap when it's installed (its Api.IsTrap, read by
        // reflection: EC is not a dependency); without it, the same AI classes EC lists, or a mob with no navigation agent.
        static System.Func<EnemyType, bool> ecIsTrap;
        static bool trapLooked;
        static readonly HashSet<string> trapClasses = new HashSet<string>
        { "VileVendingMachineServer", "SparkTowerAI", "TourBusAI", "DTMEntityAI", "DoctorBrainAI", "CadaverGrowthAI", "AssimilatedGrowth" };
        static readonly HashSet<string> loggedTrap = new HashSet<string>();

        /// <summary>Can't move at all (a trap, by Extermination Crew's rule): the drones neither run from it nor fight it.</summary>
        internal static bool Trap(EnemyAI t)
        {
            if (t == null || t.enemyType == null) return false;
            if (!trapLooked)
            {
                trapLooked = true;
                var api = TypeFinder.Find("ExterminationCrew.Api");
                var m = api != null ? HarmonyLib.AccessTools.Method(api, "IsTrap", new[] { typeof(EnemyType) }) : null;
                try { if (m != null) ecIsTrap = (System.Func<EnemyType, bool>)System.Delegate.CreateDelegate(typeof(System.Func<EnemyType, bool>), m); }
                catch (System.Exception e) { Plugin.Log.LogWarning($"Extermination Crew's IsTrap couldn't be read ({e.Message}); traps are told by their AI class"); }
                Plugin.Log.LogInfo($"Traps the drones ignore: {(ecIsTrap != null ? "Extermination Crew's list" : "known AI classes and mobs with no navigation agent")}");
            }
            string why = null;
            if (ecIsTrap != null) { try { if (ecIsTrap(t.enemyType)) why = "Extermination Crew's trap"; } catch { } }   // it can't say: not counted as a trap
            else if (trapClasses.Contains(t.GetType().Name)) why = "it can't move";
            else if (t.agent == null && t.GetComponentInChildren<NavMeshAgent>() == null) why = "no navigation agent";
            if (why != null && loggedTrap.Add(t.enemyType.enemyName)) Plugin.Log.LogInfo($"Virox Drones ignore a {t.enemyType.enemyName}: a trap ({why})");
            return why != null;
        }

        static void LogFlee(EnemyAI t, string why)
        {
            if (t?.enemyType != null && loggedFlee.Add(t.enemyType.enemyName + why)) Plugin.Log.LogInfo($"Virox Drones flee a {t.enemyType.enemyName}: {why}");
        }

        /// <summary>Owner: it runs, and every drone this computer runs within SwarmRange runs with it, to the same spot.</summary>
        void SwarmFlee(Vector3 from)
        {
            Flee(from);
            foreach (var d in AliveDrones())
            {
                if (d == Monster || !d.IsOwner || d.isOutside != Monster.isOutside || !(d.Mechanic is ViroxDroneMechanic m)) continue;
                if (Vector3.Distance(d.transform.position, Monster.transform.position) > Plugin.SwarmRange.Value) continue;
                if (m.fightTarget != null) m.EndFight();
                if (!m.fleeing || Time.time >= m.fleeUntil - 4f)   // not one that's just been told
                {
                    m.Flee(from);
                    m.fleeTo = fleeTo; m.nextFleePick = Time.time + 2f;   // the same way, so the swarm stays together
                    m.Monster.SetDestinationToPosition(fleeTo);
                }
            }
        }

        void Flee(Vector3 from)
        {
            if (!fleeing) { Monster.PlaySound("flee"); nextFleePick = 0f; }   // high and wavering: scared
            fleeing = true; fleeFrom = from; fleeUntil = Time.time + 5f; dangerAt = from; dangerUntil = Time.time + 15f;
            if (channelEnd > 0f) StopChannel();
            if (goalCode >= 0) Release();
            FleeStep();
        }

        /// <summary>Owner: toward a node away from the player. Run 4: the farthest node from the player can lie on a path that
        /// runs past them; now it's a node ahead of it, away from the player, that it has a path to, and further from them
        /// than it is.</summary>
        void FleeStep()
        {
            var me = Monster.transform.position;
            if (Time.time >= nextFleePick || Vector3.Distance(me, fleeTo) < 2f)
            {
                nextFleePick = Time.time + 2f;
                var away = me - fleeFrom; away.y = 0f;
                var dir = away.sqrMagnitude > 0.01f ? away.normalized : Monster.transform.forward;
                float mine = Vector3.Distance(me, fleeFrom);
                var picks = (Monster.allAINodes ?? new GameObject[0]).Where(n => n != null).Select(n => n.transform.position)
                    .Where(p => Vector3.Distance(p, fleeFrom) > mine + 4f && Vector3.Dot((p - me).normalized, dir) > 0.2f)
                    .OrderByDescending(p => Vector3.Distance(p, fleeFrom) - 0.5f * Vector3.Distance(p, me)).Take(4).ToList();
                var path = new NavMeshPath();
                fleeTo = picks.FirstOrDefault(p => Monster.agent != null && Monster.agent.CalculatePath(p, path) && path.status == NavMeshPathStatus.PathComplete
                                                   && PathStaysAway(path, mine));
                if (fleeTo == Vector3.zero)
                {
                    // run nav-2: the farthest node can lie across the map, past what it runs from; only if the way stays away
                    var node = Monster.ChooseFarthestNodeFromPosition(fleeFrom);
                    if (node != null && Monster.agent != null && Monster.agent.CalculatePath(node.position, path) && PathStaysAway(path, mine)) fleeTo = node.position;
                    else fleeTo = NavMesh.SamplePosition(me + dir * 8f, out var hit, 4f, NavMesh.AllAreas) ? hit.position : me + dir * 8f;
                }
            }
            Monster.movingTowardsTargetPlayer = false;
            Monster.SetDestinationToPosition(fleeTo);
        }

        /// <summary>The path never brings it closer to the player than 2 m less than it is now.</summary>
        bool PathStaysAway(NavMeshPath path, float mine)
        {
            foreach (var c in path.corners) if (Vector3.Distance(c, fleeFrom) < mine - 2f) return false;
            return true;
        }

#if DEBUG
        /// <summary>Tests: no threat scan for a while, so a test can tell the flee on a hit from the twice-a-second scan.</summary>
        internal void HoldThreatScan(float secs) { nextThreatScan = Time.time + secs; threatCache = null; }
#endif

        /// <summary>Owner, on a hit (the user 2026-12-17, "Flee when hit"): hit by something the swarm near it can't beat, the
        /// whole swarm runs at once, without waiting for the next threat scan. A player counts when the drones near it are under
        /// the hunt threshold; a monster's hit doesn't name the monster, so it's the nearest one that could have done it (not a
        /// drone, not harmless, inside or outside with it).</summary>
        void FleeOnHit(PlayerControllerB by)
        {
            if (!Monster.IsOwner || Monster.isEnemyDead) return;
            var me = Monster.transform.position;
            if (by != null)
            {
                if (!Plugin.FleeFromPlayers.Value) return;
                int need = Plugin.SwarmToHuntPlayers.Value * Mathf.Max(1, PlayersNear(by.transform.position, 8f));
                if (DronesNear(me, Plugin.SwarmRange.Value) >= need) return;
                SwarmFlee(by.transform.position);
                return;
            }
            if (!Plugin.FleeFromMonsters.Value) return;
            var rm = RoundManager.Instance; if (rm == null) return;
            EnemyAI hitter = null; float best = 30f;
            foreach (var t in rm.SpawnedEnemies)
            {
                if (t == null || t.isEnemyDead || t.enemyType == null || Bodies.IsDrone(t) || t.isOutside != Monster.isOutside || t.transform.position.y < -5000f) continue;
                float d = Vector3.Distance(t.transform.position, me);
                if (d < best && !Harmless(t) && !Trap(t)) { best = d; hitter = t; }
            }
            if (hitter == null) return;
            bool killable = Killable(hitter, out _);
            int here = DronesNear(me, Plugin.FightCallRange.Value);
            if (killable && here >= Needed(hitter)) return;
            LogFlee(hitter, (killable ? $"{here} near, {Needed(hitter)} needed" : "it can't be killed") + ", on a hit");
            if (fightTarget != null) EndFight();
            SwarmFlee(hitter.transform.position);
        }

        // ---------------- fights ----------------
        static bool Fightable(EnemyAI t) => t != null && !t.isEnemyDead && t.gameObject.activeInHierarchy && t.enemyType != null
            && !Bodies.IsDrone(t) && t.transform.position.y > -5000f && !Trap(t) && Killable(t);

        // ---------------- can it die? ----------------
        // the user, 2026-12-17: "Drones should only attack monsters which can be killed, taking into account if any mods are added
        // which change this either way". Asked live each time, from the monster and the mods that decide it, never a fixed list.
        const string EcdaGuid = "nwnt.EverythingCanDieAlternative";
        static readonly System.Reflection.MethodInfo ecdaEnabled = HarmonyLib.AccessTools.Method(TypeFinder.Find("EverythingCanDieAlternative.Plugin"), "IsModEnabledForEnemy", new[] { typeof(string) });
        static readonly Dictionary<EnemyType, string> killableLogged = new Dictionary<EnemyType, string>();
        static readonly HashSet<EnemyType> unbeatable = new HashSet<EnemyType>();   // this round: stings that never took health off
        static int unbeatableRound = -1;

        static bool ecdaOn; static float ecdaCheckedAt = -100f;

        /// <summary>Everything Can Die Alternative is installed and its patches are live (Extermination Crew un-patches it when it
        /// makes monsters killable itself). Checked every 10 s.</summary>
        static bool EcdaPatchesOn()
        {
            if (!BepInEx.Bootstrap.Chainloader.PluginInfos.ContainsKey(EcdaGuid) || ecdaEnabled == null) return false;
            if (Time.time - ecdaCheckedAt < 10f) return ecdaOn;
            ecdaCheckedAt = Time.time;
            try { ecdaOn = HarmonyLib.Harmony.GetAllPatchedMethods().Any(m => HarmonyLib.Harmony.GetPatchInfo(m)?.Owners.Contains(EcdaGuid) == true); }
            catch { ecdaOn = true; }
            return ecdaOn;
        }

        /// <summary>Can this monster die right now, in this game? And why (for the log).</summary>
        internal static bool Killable(EnemyAI t, out string why)
        {
            why = "dead"; if (t == null || t.isEnemyDead || t.enemyType == null) return false;
            var type = t.enemyType;
            if (StartOfRound.Instance != null && StartOfRound.Instance.randomMapSeed != unbeatableRound) { unbeatable.Clear(); unbeatableRound = StartOfRound.Instance.randomMapSeed; }
            if (unbeatable.Contains(type)) { why = "no damage (stings took no health off it this round)"; return false; }
            if (t is MonsterAI m) { why = "MF"; return type.canDie && m.Type != null; }   // a framework monster: its own spec sets canDie
            bool ecda = false;
            if (EcdaPatchesOn())
            {
                try { ecda = (bool)ecdaEnabled.Invoke(null, new object[] { type.enemyName }); } catch { }   // it can't say: the game's own canDie decides
                if (ecda) { why = "ECD"; return true; }
                if (!type.canDie) { why = "ECD switch off"; return false; }
            }
            if (!type.canDie) { why = "canDie off"; return false; }
            if (t.enemyHP <= 0) { why = "no health"; return false; }
            why = Bodies.EcLoaded ? "canDie (Extermination Crew makes every monster killable when its setting is on)" : "canDie";
            return true;
        }

        static bool Killable(EnemyAI t)
        {
            bool k = Killable(t, out var why);
            if (t?.enemyType != null && (!killableLogged.TryGetValue(t.enemyType, out var was) || was != why))
            {
                killableLogged[t.enemyType] = why;
                Plugin.Log.LogInfo($"Virox Drones: {t.enemyType.enemyName} killable = {(k ? "yes" : "no")} (why: {why})");
            }
            return k;
        }

        // the fallback: a fight that never takes health off (a mod that blocks damage) marks the type unbeatable for the round
        // counted over all the drones on it (run 7: spread over 7 drones, no one drone reached 8 before the fight broke off)
        const int StingsToTell = 8;
        static readonly Dictionary<EnemyAI, (int stings, int hp)> stingsOn = new Dictionary<EnemyAI, (int, int)>();

        /// <summary>Drones it takes to beat this monster: FightBase + FightPerDanger x its danger (snare flea 1, Nutcracker 3).</summary>
        internal static int Needed(EnemyAI t) => Mathf.CeilToInt(Plugin.FightBase.Value + Plugin.FightPerDanger.Value * Bodies.Drones(t.enemyType));

        /// <summary>A monster it sees that the drones near enough can beat (the nearest), or null.</summary>
        EnemyAI PickMonster()
        {
            EnemyAI best = null; float bestD = float.MaxValue;
            var rm = RoundManager.Instance;
            if (rm == null) return null;
            int here = DronesNear(Monster.transform.position, Plugin.FightCallRange.Value);
            foreach (var t in rm.SpawnedEnemies)
            {
                if (!Fightable(t) || t.isOutside != Monster.isOutside) continue;
                float d = Vector3.Distance(t.transform.position, Monster.transform.position);
                if (d > Plugin.SwarmSight.Value || d >= bestD || !Sees(t.transform.position, Plugin.SwarmSight.Value)) continue;
                if (here < Needed(t))
                {
                    if (loggedTooFew.Add(t)) Plugin.Log.LogInfo($"Virox Drones leave a {t.enemyType.enemyName} alone: {here} near, {Needed(t)} needed");
                    continue;
                }
                best = t; bestD = d;
            }
            return best;
        }

        void StartFight(EnemyAI t)
        {
            fightTarget = t;
            if (channelEnd > 0f) StopChannel();
            if (goalCode >= 0) Release();
            door = null;
            StopSearching();
            Monster.PlaySound("rally");   // the call that draws the others in
            if (loggedFights.Add(t))
                Plugin.Log.LogInfo($"Virox Drones go for a {t.enemyType.enemyName}: {DronesNear(Monster.transform.position, Plugin.FightCallRange.Value)} near, {Needed(t)} needed");
            CallIn(t.transform.position, t);
        }

        /// <summary>Every drone this computer runs, within FightCallRange: joins the fight, or comes over (a player hunt).</summary>
        void CallIn(Vector3 at, EnemyAI t)
        {
            foreach (var d in AliveDrones())
            {
                if (d == Monster || !d.IsOwner || d.isOutside != Monster.isOutside || !(d.Mechanic is ViroxDroneMechanic m)) continue;
                if (Vector3.Distance(d.transform.position, at) > Plugin.FightCallRange.Value) continue;
                if (t != null) { if (m.fightTarget == null) { m.fightTarget = t; m.StopSearching(); if (m.channelEnd > 0f) m.StopChannel(); if (m.goalCode >= 0) m.Release(); } }
                else if (m.fightTarget == null) { m.rallyTo = at; m.rallyUntil = Time.time + 6f; }
            }
        }

        void Fight()
        {
            var t = fightTarget; var at = t.transform.position;
            Monster.movingTowardsTargetPlayer = false;
            Monster.SetDestinationToPosition(at, checkForPath: false);
            float reach = 1.3f + (t.agent != null ? t.agent.radius : 0.5f);
            if (Vector3.Distance(Monster.transform.position, at) > reach || Time.time < nextSting) return;
            nextSting = Time.time + Mathf.Max(0.3f, Monster.Type?.Spec.AttackCooldown ?? 1.2f);
            int hit = Mathf.Max(1, Plugin.MonsterSting.Value);
            if (t is MonsterAI mt) Api.Damage(mt, hit, null);
            else t.HitEnemyOnLocalClient(hit, (at - Monster.transform.position).normalized, null, true, -1);
            Api.Strike(Monster);   // the sting shows on monsters too (framework 0.1.19)
            Monster.PlaySound("attack");
            foreach (var k in stingsOn.Keys.Where(k => k == null || k.isEnemyDead).ToList()) stingsOn.Remove(k);
            if (!stingsOn.TryGetValue(t, out var s) || t.enemyHP < s.hp) s = (0, t.enemyHP);   // health went down: it can be hurt, count again
            s.stings++; stingsOn[t] = s;
            if (s.stings >= StingsToTell && !t.isEnemyDead && unbeatable.Add(t.enemyType))
            {
                stingsOn.Remove(t);
                Plugin.Log.LogInfo($"Virox Drones: {t.enemyType.enemyName} took {s.stings} stings without losing health; left alone this round");
                killableLogged.Remove(t.enemyType);
                EndFight();
            }
        }

        void EndFight()
        {
            fightTarget = null;
            if (Monster.currentBehaviourStateIndex == 0 && (Monster.currentSearch == null || !Monster.currentSearch.inProgress)) Monster.StartSearch(Monster.transform.position);
        }

        void StopSearching() { if (Monster.currentSearch != null && Monster.currentSearch.inProgress) Monster.StopSearch(Monster.currentSearch, true); }

        // ---------------- after bodies ----------------
        /// <summary>Owner, with no body to go for: a leader picks a fight; a follower follows. True when it has decided.</summary>
        /// <summary>Owner: the leader looks for a monster to fight once a second (run 2: this came after the body search, and
        /// the drones the Hoarding bug killed left bodies, so the swarm went for them and never fought).</summary>
        bool LeaderPicksFight()
        {
            if (!Plugin.HuntMonsters.Value || Time.time < nextHuntLook) return false;
            nextHuntLook = Time.time + 1f;
            if (Leader() != Monster) return false;
            var t = PickMonster();
            if (t == null) return false;
            StartFight(t); Fight();
            return true;
        }

        bool SwarmAfter()
        {
            var leader = Leader();
            if (leader == Monster)
            {
                following = null;
                if (Monster.currentBehaviourStateIndex == 0 && door == null && (Monster.currentSearch == null || !Monster.currentSearch.inProgress)) Monster.StartSearch(Monster.transform.position);
                return false;   // it leads: roams and wanders as before
            }
            // follow the leader, through a door if it went through one; a chirp when it falls in behind a new one
            if (leader != following) { following = leader; if (Time.time >= nextChirp) { nextChirp = Time.time + 8f; Monster.PlaySound("follow"); } }
            if (leader.isOutside != Monster.isOutside)
            {
                if (door == null) forceDoor = true;
                return Wander();
            }
            door = null;
            StopSearching();
            var at = leader.transform.position;
            float spread = 1.5f + (Monster.NetworkObjectId % 5) * 0.4f;
            var spot = at + Quaternion.Euler(0f, (Monster.NetworkObjectId % 8) * 45f, 0f) * Vector3.back * spread;
            if (Vector3.Distance(Monster.transform.position, at) > spread + 1f) Monster.SetDestinationToPosition(spot);
            return true;
        }
    }
}
