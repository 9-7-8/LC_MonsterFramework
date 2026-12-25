using System;
using System.Collections;
using System.Linq;
using HarmonyLib;
using MonsterFramework;
using Unity.Netcode;
using UnityEngine;
using Object = UnityEngine.Object;

namespace ViroxDrone.Tests
{
    /// <summary>Design tests 7 (other monsters hunt drones) and 8 (drones go in and out through the doors), solo, with
    /// --vd-test. Pick tests with --vd-tests 6,7,8,10,11,12,13,14,15,16 (all of them when it's left out; 9 is the LAN test). Same lines as test 6.</summary>
    internal static partial class DroneTest
    {
        static readonly AccessTools.FieldRef<ViroxDroneMechanic, float> NextDoorThought = AccessTools.FieldRefAccess<ViroxDroneMechanic, float>("nextDoorThought");

        /// <summary>--vd-tests 6,8 runs only those; without it every solo test runs.</summary>
        static bool Wants(int n)
        {
            var args = Environment.GetCommandLineArgs();
            int i = Array.IndexOf(args, "--vd-tests");
            if (i < 0 || i + 1 >= args.Length) return true;
            return args[i + 1].Split(',').Any(s => s.Trim() == n.ToString());
        }

        /// <summary>The game's monsters tried as the hunter in test 7, best first: they live inside, walk to what they chase
        /// and can die or be removed. All are on Monster Framework's default Prey hunters list.</summary>
        static readonly string[] HunterClasses = { "CrawlerAI", "NutcrackerEnemyAI", "FlowermanAI", "SpringManAI", "BlobAI" };

        partial class Runner
        {
            IEnumerator Main()
            {
                // the body, door and LAN tests stand the player near single drones: they'd run from it (the swarm rule), so
                // that's off for them; the swarm tests (13-16) switch it back on
                bool fleeWas = Plugin.FleeFromPlayers.Value, huntWas = Plugin.HuntMonsters.Value, fleeMonWas = Plugin.FleeFromMonsters.Value;
                Plugin.FleeFromPlayers.Value = false; Plugin.HuntMonsters.Value = false; Plugin.FleeFromMonsters.Value = false;   // test 7 needs a drone that stays for its hunter
                if (Has("--mb-lan-join")) { yield return LanJoiner(); Plugin.FleeFromPlayers.Value = fleeWas; Plugin.HuntMonsters.Value = huntWas; Plugin.FleeFromMonsters.Value = fleeMonWas; Finish(); yield break; }
                if (Has("--mb-lan-host"))
                {
                    NoNaturalSpawns(); yield return Clean(); yield return LanHost();   // run 9: Crew Expendable's 6 bodies on the moon drew the drone first
                    Plugin.FleeFromPlayers.Value = fleeWas; Plugin.HuntMonsters.Value = huntWas; Plugin.FleeFromMonsters.Value = fleeMonWas; Finish(); yield break;
                }
                NoNaturalSpawns();
                if (Wants(6)) { yield return Clean(); yield return Run(); }
                if (Wants(7)) { yield return Clean(); yield return PreyTest(); }
                if (Wants(8)) { yield return Clean(); yield return DoorTest(); }
                if (Wants(10)) { yield return Clean(); yield return OtherBodiesTest(); }
                if (Wants(11)) { yield return Clean(); yield return RaiseDroneTest(); }
                if (Wants(12)) { yield return Clean(); yield return CorpseTest(); }
                yield return Clean();
                Plugin.FleeFromPlayers.Value = fleeWas; Plugin.HuntMonsters.Value = huntWas; Plugin.FleeFromMonsters.Value = fleeMonWas;
                yield return SwarmTests();
                Finish();
            }

            /// <summary>Run 3: monsters the game spawned (a framework test monster that hunts drones, Extermination Crew's early
            /// monsters) killed the tests' drones, and leftover drone bodies were raised in the next test. No more natural spawns.</summary>
            static void NoNaturalSpawns()
            {
                var rm = RoundManager.Instance; if (rm == null) return;
                rm.currentMaxInsidePower = 0f; rm.currentMaxOutsidePower = 0f;
                rm.currentEnemyPower = 999f; rm.currentOutsideEnemyPower = 999f; rm.currentDaytimeEnemyPower = 999f;
            }

            /// <summary>Before each test: every drone and every other monster gone, and every body (players' stay; the tests stage
            /// their own), so counts start from nothing.</summary>
            IEnumerator Clean()
            {
                NoNaturalSpawns();
                KillDrones();
                foreach (var e in RoundManager.Instance.SpawnedEnemies.Where(e => e != null && !Bodies.IsDrone(e)).ToList()) Remove(e);
                yield return new WaitForSeconds(Bodies.SwapDelay + 1.5f);
                ClearDroneBodies();
                foreach (var g in Object.FindObjectsOfType<GrabbableObject>().Where(g => g != null && !(g is RagdollGrabbableObject) && Bodies.LooksLikeBody(g)).ToList()) Remove(g);
                foreach (var d in Object.FindObjectsOfType<MonsterAI>().Where(m => m != null && m.Type == Drone && m.isEnemyDead).ToList()) Remove(d);
                yield return new WaitForSeconds(0.5f);
                Fact($"clean: {Drones().Length} drones, {RoundManager.Instance.SpawnedEnemies.Count(e => e != null && !e.isEnemyDead)} monsters alive");
            }

            static void KillDrones() { foreach (var d in Drones()) Api.Damage(d, 1000, Me); }

            /// <summary>An inside node at least this far from a spot (the furthest one if none is), to park the player where
            /// no drone sees them, so the drones are left to roam.</summary>
            static Vector3 FarInside(Vector3 from, float atLeast)
            {
                var nodes = RoundManager.Instance.insideAINodes.Where(n => n != null).Select(n => n.transform.position).ToList();
                if (nodes.Count == 0) return Me.transform.position;
                var far = nodes.Where(p => Vector3.Distance(p, from) >= atLeast).OrderBy(p => Vector3.Distance(p, from)).ToList();
                return far.Count > 0 ? far[0] : nodes.OrderByDescending(p => Vector3.Distance(p, from)).First();
            }

            static void ParkInside(Vector3 at) { Me.isInsideFactory = true; Me.TeleportPlayer(at); }

            static (EnemyType type, string name) FindHunter()
            {
                var all = Resources.FindObjectsOfTypeAll<EnemyType>().Where(t => t != null && t.enemyPrefab != null).ToList();
                foreach (var c in HunterClasses)
                {
                    var t = all.FirstOrDefault(e => e.enemyPrefab.GetComponent(c) != null);
                    if (t != null) return (t, $"{t.enemyName} ({c})");
                }
                return (null, "none of " + string.Join(", ", HunterClasses));
            }

            static void Remove(EnemyAI e)
            {
                if (e == null) return;
                if (e.TryGetComponent<NetworkObject>(out var no) && no.IsSpawned) no.Despawn(true);
                else Object.Destroy(e.gameObject);
            }

            static EntranceTeleport NearestDoor(Vector3 at, bool outsideSide) => Object.FindObjectsOfType<EntranceTeleport>()
                .Where(d => d != null && d.entrancePoint != null && d.isEntranceToBuilding == outsideSide)
                .OrderBy(d => Vector3.Distance(d.entrancePoint.position, at)).FirstOrDefault();

            static float DoorDistance(Vector3 at, bool outsideSide)
            {
                var d = NearestDoor(at, outsideSide);
                return d != null ? Vector3.Distance(d.entrancePoint.position, at) : float.MaxValue;
            }

            // ---------------- 7. prey ----------------
            /// <summary>A game monster that hunts prey, put 9 m from a drone with nobody else near: it goes for the drone and
            /// kills it (the hits come from the drone's own collision code, one each PreyHitEvery, so 2 for its 2 health).</summary>
            IEnumerator PreyTest()
            {
                Fact("test 7: other monsters hunt drones");
                if (Drone == null) yield break;
                if (!Drone.Spec.Prey) { Fact("OtherMonstersHunt is off in this profile: test 7 skipped (it needs a restart to change)"); yield break; }
                KillDrones();
                Check(GoInside(), "test 7: stands inside");
                yield return new WaitForSeconds(1f);
                var arena = OnNav(Me.transform.position + Me.transform.forward * 4f);
                var (ht, hname) = FindHunter();
                Check(ht != null, "test 7: a game monster that hunts prey is loaded", hname);
                if (ht == null) yield break;
                var drone = Spawn(arena);
                Check(drone != null, "test 7: a drone spawns");
                if (drone == null) yield break;
                // the player goes far away, so neither of them has anyone else to go for
                ParkInside(FarInside(arena, 35f));
                Fact($"test 7: player parked {Vector3.Distance(Me.transform.position, arena):0} m from the drone");
                yield return new WaitForSeconds(1.5f);
                var hAt = OnNav(drone.transform.position + Quaternion.Euler(0f, UnityEngine.Random.Range(0f, 360f), 0f) * Vector3.forward * 9f);
                var r = RoundManager.Instance.SpawnEnemyGameObject(hAt, 0f, -1, ht);
                var hunter = r.TryGet(out var hno) ? hno.GetComponent<EnemyAI>() : null;
                Check(hunter != null, $"test 7: the {hname} spawns", hunter != null ? $"{Vector3.Distance(hunter.transform.position, drone.transform.position):0.0} m from the drone" : "");
                if (hunter == null) { KillDrones(); yield break; }
                float d0 = Vector3.Distance(hunter.transform.position, drone.transform.position), closest = d0, t0 = Time.time;
                bool pictured = false;
                while (Time.time - t0 < 35f && !drone.isEnemyDead)
                {
                    float d = Vector3.Distance(hunter.transform.position, drone.transform.position);
                    closest = Mathf.Min(closest, d);
                    if (!pictured && d < 2.5f)
                    {
                        pictured = true;
                        yield return LookAt(drone.transform.position, 5f);
                        yield return Picture("prey");
                        ParkInside(FarInside(drone.transform.position, 35f));   // out of the way again
                    }
                    yield return new WaitForSeconds(0.2f);
                }
                Check(closest < 3f, $"test 7: the {hname} goes for the drone", $"{d0:0.0} m -> closest {closest:0.0} m");
                Check(drone.isEnemyDead, $"test 7: the {hname} kills it", $"{Time.time - t0:0.0} s, drone health {drone.enemyHP}");
                Fact($"test 7: the {hname}'s target player: {(hunter.targetPlayer != null ? hunter.targetPlayer.playerUsername : "none")}");
                Remove(hunter);
                KillDrones();
                yield return new WaitForSeconds(1f);
            }

            // ---------------- 8. doors ----------------
            /// <summary>A drone near the main entrance, nobody near it. LeaveFacility off: it stays in. On, with its next door
            /// thought due now and DoorChance 1: it walks to the nearest door and comes out of that door outside, then roams
            /// there; asked again, it comes back in. The settings are put back.</summary>
            IEnumerator DoorTest()
            {
                Fact("test 8: drones go in and out through the doors");
                if (Drone == null) yield break;
                KillDrones();
                bool leaveWas = Plugin.LeaveFacility.Value; float chanceWas = Plugin.DoorChance.Value;
                var entrance = RoundManager.FindMainEntrancePosition(true, false);
                Check(entrance != Vector3.zero, "test 8: the main entrance is found", entrance.ToString());
                ParkInside(FarInside(entrance, 35f));
                yield return new WaitForSeconds(1f);
                var drone = Spawn(OnNav(entrance + Vector3.down * 0.5f));
                Check(drone != null && !drone.isOutside, "test 8: a drone spawns inside, near the main entrance", drone != null ? $"{DoorDistance(drone.transform.position, false):0.0} m from it" : "");
                if (drone == null) yield break;
                ViroxDroneMechanic mech = null;
                yield return Until(() => (mech = drone.Mechanic as ViroxDroneMechanic) != null, 5f);
                if (mech == null) { Check(false, "test 8: the drone's mechanic is there"); KillDrones(); yield break; }

                // a. LeaveFacility off: it stays in
                Plugin.LeaveFacility.Value = false; Plugin.DoorChance.Value = 1f;
                NextDoorThought(mech) = 0f;
                yield return new WaitForSeconds(10f);
                Check(!drone.isEnemyDead && !drone.isOutside, "test 8: with LeaveFacility off it stays inside", $"{DoorDistance(drone.transform.position, false):0.0} m from the door");

                // b. on: out through the nearest door
                Plugin.LeaveFacility.Value = true;
                NextDoorThought(mech) = 0f;
                float t0 = Time.time;
                yield return Until(() => drone.isEnemyDead || drone.isOutside, 45f);
                bool outside = !drone.isEnemyDead && drone.isOutside;
                Check(outside, "test 8: it walks to a door and goes outside", $"{Time.time - t0:0.0} s, state {drone.currentBehaviourStateIndex}");
                if (outside)
                {
                    var at = drone.transform.position;
                    Check(at.y > -80f, "test 8: it's really outside (the game's height test)", at.ToString());
                    Check(DoorDistance(at, true) < 6f, "test 8: it comes out at a door", $"{DoorDistance(at, true):0.0} m from the outside door");
                    Check(drone.agent != null && drone.agent.isOnNavMesh, "test 8: it stands on the outside ground (navmesh)");
                    Me.isInsideFactory = false;
                    yield return LookAt(at, 5f);
                    yield return Picture("door-out");
                    // back inside, far away, so it doesn't follow the player
                    ParkInside(FarInside(entrance, 35f));
                    yield return new WaitForSeconds(2f);
                    var p0 = drone.transform.position;
                    yield return new WaitForSeconds(5f);
                    Check(drone.isOutside && Vector3.Distance(p0, drone.transform.position) > 0.5f, "test 8: it roams outside", $"{Vector3.Distance(p0, drone.transform.position):0.0} m in 5 s");

                    // c. and back in
                    NextDoorThought(mech) = 0f;
                    t0 = Time.time;
                    yield return Until(() => drone.isEnemyDead || !drone.isOutside, 60f);
                    bool inside = !drone.isEnemyDead && !drone.isOutside;
                    Check(inside && drone.transform.position.y < -80f, "test 8: asked again, it comes back in", $"{Time.time - t0:0.0} s, {(inside ? DoorDistance(drone.transform.position, false) : DoorDistance(drone.transform.position, true)):0.0} m from the {(inside ? "inside" : "outside")} door, state {drone.currentBehaviourStateIndex}");
                }
                Plugin.LeaveFacility.Value = leaveWas; Plugin.DoorChance.Value = chanceWas;
                KillDrones();
                GoInside();
                yield return new WaitForSeconds(1f);
            }
        }
    }
}
