using System.Collections;
using System.Linq;
using HarmonyLib;
using MonsterFramework;
using UnityEngine;
using Object = UnityEngine.Object;

namespace ViroxDrone.Tests
{
    /// <summary>Design tests 10 (other mods' bodies) and 11 (a drone raises a dead drone, one for one), solo, with --vd-test.
    /// 10 stages a Crew Expendable body (CrewBody.Spawn) and an Extermination Crew body (EC's own Bodies.Spawn, for a Hoarding
    /// bug); each mod that isn't installed is a FACT, not a FAIL. Same lines as test 6.</summary>
    internal static partial class DroneTest
    {
        partial class Runner
        {
            /// <summary>Waits for a drone to start on a body item and checks the item goes and the drones come.</summary>
            IEnumerator RaiseItem(GrabbableObject item, string what, int expect)
            {
                int code = ViroxDroneMechanic.NetBase + (int)item.NetworkObjectId;
                Fact($"{what}: {item.itemProperties?.itemName} ({item.GetType().Name}) at {item.transform.position}, code {code}");
                if (!Drones().Any()) Spawn(item.transform.position + Vector3.right * 6f);
                float t0 = Time.time;
                yield return Until(() => Channelling(code), Plugin.NoticeDelay.Value + 20f);
                Check(Channelling(code), $"{what}: a drone goes to it and starts taking it apart", $"{Time.time - t0:0.0} s");
                if (!Channelling(code)) yield break;
                yield return LookAt(item.transform.position);
                yield return Picture(what.Replace(' ', '-') + "-channel");
                int before = Drones().Length;
                yield return Until(() => item == null || !item.NetworkObject.IsSpawned, Plugin.ChannelTime.Value + 6f);
                Check(item == null || !item.NetworkObject.IsSpawned, $"{what}: the body is gone");
                yield return new WaitForSeconds(2f);
                Check(Drones().Length - before == expect, $"{what}: {expect} new drone{(expect == 1 ? "" : "s")}", $"{before} -> {Drones().Length}");
            }

            // ---------------- 10. other mods' bodies ----------------
            IEnumerator OtherBodiesTest()
            {
                Fact("test 10: drones take other mods' bodies");
                if (Drone == null) yield break;
                if (!Plugin.OtherBodies.Value) { Fact("OtherBodies is off: test 10 skipped"); yield break; }
                KillDrones();
                Check(GoInside(), "test 10: stands inside");
                yield return new WaitForSeconds(1f);
                var spot = OnNav(Me.transform.position + Me.transform.forward * 4f);
                ParkInside(FarInside(spot, 35f));
                yield return new WaitForSeconds(1f);

                // Crew Expendable: an earlier crew's body (host: CrewBody.Spawn(at, seed, value))
                var ceType = AccessTools.TypeByName("CrewExpendable.CrewBody");
                var ceSpawn = ceType != null ? AccessTools.Method(ceType, "Spawn") : null;
                if (ceSpawn == null) Fact("test 10: Crew Expendable isn't installed: its body skipped");
                else
                {
                    GrabbableObject ce = null;
                    try { ce = ceSpawn.Invoke(null, new object[] { spot, 1234, 20 }) as GrabbableObject; }
                    catch (System.Exception x) { Fact("test 10: CrewBody.Spawn threw " + (x.InnerException ?? x).Message); }
                    Check(ce != null, "test 10: a Crew Expendable body is staged");
                    if (ce != null)
                    {
                        yield return new WaitForSeconds(3f);   // it falls and freezes
                        Check(Bodies.LooksLikeBody(ce), "test 10: the drone counts it as a body");
                        yield return RaiseItem(ce, "ce body", Plugin.DronesPerBody.Value);
                        ParkInside(FarInside(spot, 35f));
                    }
                }
                KillDrones();
                yield return new WaitForSeconds(Bodies.EcBodyDelay + 1.5f);   // the killed drones' own EC bodies appear (test 11's subject)
                ClearDroneBodies();

                // Extermination Crew: a monster body (EC's Bodies.Spawn coroutine, as after a kill, for a Hoarding bug)
                var ecBodies = AccessTools.TypeByName("ExterminationCrew.Bodies");
                var ecSpawn = ecBodies != null ? AccessTools.Method(ecBodies, "Spawn") : null;
                var kinds = AccessTools.TypeByName("ExterminationCrew.Kinds");
                var of = kinds != null ? AccessTools.Method(kinds, "Of", new[] { typeof(EnemyType) }) : null;
                var bug = Resources.FindObjectsOfTypeAll<EnemyType>().FirstOrDefault(e => e.enemyName == "Hoarding bug" && e.enemyPrefab != null);
                if (ecSpawn == null || of == null || bug == null) Fact($"test 10: Extermination Crew's body skipped (EC {(ecBodies != null)}, Spawn {(ecSpawn != null)}, Hoarding bug {(bug != null)})");
                else
                {
                    var at = OnNav(spot + Vector3.forward * 3f);
                    int before = Object.FindObjectsOfType<GrabbableObject>().Length;
                    IEnumerator run = null;
                    try { run = ecSpawn.Invoke(null, new object[] { null, 0UL, (int)of.Invoke(null, new object[] { bug }), 30, at, true, "Hoarding bug (test)" }) as IEnumerator; }
                    catch (System.Exception x) { Fact("test 10: EC's Bodies.Spawn threw " + (x.InnerException ?? x).Message); }
                    if (run != null) StartCoroutine(run);
                    GrabbableObject ec = null;
                    yield return Until(() => (ec = Object.FindObjectsOfType<GrabbableObject>().FirstOrDefault(g => g.GetType().Name == "MonsterBody" && Vector3.Distance(g.transform.position, at) < 4f)) != null, Bodies.EcBodyDelay + 6f);
                    Check(ec != null, "test 10: an Extermination Crew body is staged", ec != null ? ec.itemProperties?.itemName : "none");
                    if (ec != null)
                    {
                        yield return new WaitForSeconds(2f);
                        Check(Bodies.LooksLikeBody(ec) && !Bodies.IsEcBodyOfDrone(ec), "test 10: the drone counts it as another mod's body");
                        yield return RaiseItem(ec, "ec body", Plugin.DronesPerBody.Value);
                    }
                }
                KillDrones();
                yield return new WaitForSeconds(Bodies.EcBodyDelay + 1.5f);
                ClearDroneBodies();
                GoInside();
            }

            /// <summary>Removes dead drones and their Extermination Crew bodies, so the next test starts clean.</summary>
            static void ClearDroneBodies()
            {
                foreach (var g in Object.FindObjectsOfType<GrabbableObject>().Where(Bodies.IsEcBodyOfDrone).ToList()) Remove(g);
                foreach (var d in Object.FindObjectsOfType<MonsterAI>().Where(d => d.isEnemyDead && Bodies.IsDrone(d)).ToList())
                    RoundManager.Instance.DespawnEnemyOnServer(d.NetworkObject);
            }

            static void Remove(GrabbableObject g)
            {
                if (g == null) return;
                if (g.NetworkObject != null && g.NetworkObject.IsSpawned) g.NetworkObject.Despawn(true); else Object.Destroy(g.gameObject);
            }

            // ---------------- 11. a drone raises a dead drone ----------------
            IEnumerator RaiseDroneTest()
            {
                Fact($"test 11: a drone raises a dead drone, one for one (Extermination Crew {(Bodies.EcLoaded ? $"on: from its body, after {Bodies.EcBodyDelay:0.0} s" : "off: from its corpse")})");
                if (Drone == null) yield break;
                if (!Plugin.RaiseDrones.Value) { Fact("RaiseDrones is off: test 11 skipped"); yield break; }
                KillDrones();
                yield return new WaitForSeconds(Bodies.EcBodyDelay + 1.5f);
                ClearDroneBodies();
                Check(GoInside(), "test 11: stands inside");
                yield return new WaitForSeconds(1f);
                var spot = OnNav(Me.transform.position + Me.transform.forward * 4f);
                ParkInside(FarInside(spot, 35f));
                var raiser = Spawn(spot + Vector3.right * 6f);
                var victim = Spawn(spot);
                Check(raiser != null && victim != null, "test 11: two drones");
                if (raiser == null || victim == null) yield break;
                yield return new WaitForSeconds(3.5f);   // past the raiser's first 3 s
                Api.Damage(victim, 1000, null);           // killed by "anything": no player
                yield return Until(() => victim.isEnemyDead, 3f);
                Check(victim.isEnemyDead, "test 11: one drone is killed");
                // what it left: with EC its body (after EC's delay), else its corpse
                int code = -1; float t0 = Time.time;
                yield return Until(() =>
                {
                    var b = Object.FindObjectsOfType<GrabbableObject>().FirstOrDefault(Bodies.IsEcBodyOfDrone);
                    if (Bodies.EcLoaded) { code = b != null ? ViroxDroneMechanic.NetBase + (int)b.NetworkObjectId : -1; return code >= 0; }
                    code = victim != null ? ViroxDroneMechanic.NetBase + (int)victim.NetworkObjectId : -1; return true;
                }, Bodies.EcBodyDelay + 6f);
                Check(code >= 0, $"test 11: it left {(Bodies.EcLoaded ? "an Extermination Crew drone body" : "its corpse")}", $"code {code}");
                if (code < 0) yield break;
                int alive = Drones().Length;
                yield return Until(() => Channelling(code), Plugin.NoticeDelay.Value + Bodies.EcBodyDelay + 20f);
                Check(Channelling(code), "test 11: the other drone goes to it and starts raising it", $"{Time.time - t0:0.0} s after the kill");
                if (Channelling(code))
                {
                    yield return LookAt(raiser.transform.position);
                    yield return Picture("drone-raise");
                }
                yield return Until(() => Drones().Length > alive, Plugin.ChannelTime.Value + 6f);
                yield return new WaitForSeconds(2f);
                Check(Drones().Length - alive == 1, "test 11: exactly one drone comes back", $"{alive} -> {Drones().Length}");
                // nothing left to raise a second time (the corpse and EC's body are never both taken)
                yield return new WaitForSeconds(Bodies.EcBodyDelay + Plugin.NoticeDelay.Value + Plugin.ChannelTime.Value + 4f);
                Check(Drones().Length - alive == 1, "test 11: and no second one from the same drone", $"{alive} -> {Drones().Length}");
                yield return LookAt(spot, 5f);
                yield return Picture("drone-raised");
                KillDrones();
                yield return new WaitForSeconds(Bodies.EcBodyDelay + 1.5f);
                ClearDroneBodies();
            }
        }
    }
}
