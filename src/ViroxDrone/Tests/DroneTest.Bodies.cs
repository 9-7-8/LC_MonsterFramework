using System.Collections;
using System.Linq;
using HarmonyLib;
using MonsterFramework;
using UnityEngine;
using Object = UnityEngine.Object;

namespace ViroxDrone.Tests
{
    /// <summary>Design tests 10 (other mods' bodies), 11 (a drone raises a dead drone, one for one) and 12 (any dead monster, by danger), solo, with --vd-test.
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
                if (!Drones().Any())
                {
                    if (!Beside(item.transform.position, 6f, out var near)) Fact($"{what}: no walkable spot 6 m from the body; the drone goes on the nearest navmesh");
                    var d = Spawn(near);
                    yield return OnMesh(d, what);
                }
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
                bool placed = Beside(Me.transform.position, 4f, out var spot);
                Check(placed, "test 10: a walkable spot on this floor", $"{spot}");
                if (!placed) yield break;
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
                        StayPut(ce, spot, "test 10 ce body");
                        Check(Bodies.LooksLikeBody(ce), "test 10: the drone counts it as a body");
                        yield return RaiseItem(ce, "ce body", Plugin.DronesPerBody.Value);
                        ParkInside(FarInside(spot, 35f));
                    }
                }
                KillDrones();
                yield return new WaitForSeconds(Bodies.SwapDelay + 1.5f);   // the killed drones' own EC bodies appear (test 11's subject)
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
                    if (!Beside(spot, 3f, out var at)) at = spot;
                    int before = Object.FindObjectsOfType<GrabbableObject>().Length;
                    IEnumerator run = null;
                    try { run = ecSpawn.Invoke(null, new object[] { null, 0UL, (int)of.Invoke(null, new object[] { bug }), 30, at, true, "Hoarding bug (test)" }) as IEnumerator; }
                    catch (System.Exception x) { Fact("test 10: EC's Bodies.Spawn threw " + (x.InnerException ?? x).Message); }
                    if (run != null) StartCoroutine(run);
                    GrabbableObject ec = null;
                    // run 1: the body came after the old 10 s wait; any EC body of a Hoarding bug will do
                    yield return Until(() => (ec = Object.FindObjectsOfType<GrabbableObject>().FirstOrDefault(g => g.GetType().Name == "MonsterBody" && Bodies.MonsterBody(g, out var bt, out _) && bt == bug)) != null, Bodies.EcBodyDelay + 20f);
                    Check(ec != null, "test 10: an Extermination Crew body is staged", ec != null ? ec.itemProperties?.itemName : "none");
                    if (ec != null)
                    {
                        yield return new WaitForSeconds(2f);
                        StayPut(ec, at, "test 10 ec body");
                        Check(Bodies.MonsterBody(ec, out var et, out _) && et == bug, "test 10: the drone reads it as a Hoarding bug's body", et != null ? et.enemyName : "unknown");
                        yield return RaiseItem(ec, "ec body", Bodies.Drones(bug));
                    }
                }
                KillDrones();
                yield return new WaitForSeconds(Bodies.SwapDelay + 1.5f);
                ClearDroneBodies();
                GoInside();
            }

            /// <summary>Removes every dead monster and every monster-body item (a sellable-bodies mod's), so the next test starts
            /// clean (run 1: test 10's late Hoarding bug body was raised in test 11 and spoilt its count).</summary>
            static void ClearDroneBodies()
            {
                foreach (var g in Object.FindObjectsOfType<GrabbableObject>().Where(g => Bodies.MonsterBody(g, out _, out _)).ToList()) Remove(g);
                foreach (var d in Object.FindObjectsOfType<EnemyAI>().Where(d => d.isEnemyDead && d.NetworkObject != null && d.NetworkObject.IsSpawned).ToList())
                    RoundManager.Instance.DespawnEnemyOnServer(d.NetworkObject);
            }

            static void Remove(GrabbableObject g)
            {
                if (g == null) return;
                if (g.NetworkObject != null && g.NetworkObject.IsSpawned) g.NetworkObject.Despawn(true); else Object.Destroy(g.gameObject);
            }

            // ---------------- 12. any dead monster, by danger ----------------
            /// <summary>Her rule: a snare flea's corpse gives 1 drone, a Nutcracker's 3. Each is spawned, killed by nobody, and
            /// whatever stands for it afterwards (its corpse, or a sellable-bodies mod's item) must become that many drones,
            /// once. Sell Bodies' or Extermination Crew's swap is whichever is installed.</summary>
            IEnumerator CorpseTest()
            {
                Fact($"test 12: dead monsters, more drones for more dangerous ones (swap delay {Bodies.SwapDelay:0.0} s)");
                if (Drone == null) yield break;
                if (!Plugin.Corpses.Value) { Fact("Corpses is off: test 12 skipped"); yield break; }
                foreach (var (name, want) in new[] { ("Centipede", 1), ("Nutcracker", 3) })
                {
                    var type = Resources.FindObjectsOfTypeAll<EnemyType>().FirstOrDefault(e => e.enemyName == name && e.enemyPrefab != null);
                    if (type == null) { Fact($"test 12: no {name} loaded: skipped"); continue; }
                    int n = Bodies.Drones(type);
                    if (Bodies.EcLoaded) Check(n == want, $"test 12: a {name} is worth {want} drone{(want == 1 ? "" : "s")}", n.ToString());
                    else Fact($"test 12: without Extermination Crew a {name} is worth {n} (her anchors need its danger scores)");
                    KillDrones();
                    yield return new WaitForSeconds(Bodies.SwapDelay + 1.5f);
                    ClearDroneBodies();
                    Check(GoInside(), $"test 12 {name}: stands inside");
                    yield return new WaitForSeconds(1f);
                    var spot = OnNav(Me.transform.position + Me.transform.forward * 4f);
                    var r = RoundManager.Instance.SpawnEnemyGameObject(spot, 0f, -1, type);
                    var e = r.TryGet(out var no) ? no.GetComponent<EnemyAI>() : null;
                    Check(e != null, $"test 12 {name}: spawns");
                    if (e == null) continue;
                    yield return new WaitForSeconds(0.5f);
                    e.KillEnemyOnOwnerClient(false);   // killed by nobody
                    yield return Until(() => e == null || e.isEnemyDead, 3f);
                    Check(e == null || e.isEnemyDead, $"test 12 {name}: is killed");
                    ParkInside(FarInside(spot, 35f));
                    var raiser = Spawn(spot + Vector3.right * 6f);
                    // run 3: counted the same frame it spawned, before it was a drone (0 -> 1 read as "1 new")
                    yield return Until(() => raiser != null && Drones().Contains(raiser), 5f);
                    int before = Drones().Length; float t0 = Time.time;
                    int code = -1;
                    yield return Until(() => (code = AnyChannel()) >= 0, Bodies.SwapDelay + Plugin.NoticeDelay.Value + 25f);
                    Check(code >= 0, $"test 12 {name}: a drone starts on what it left", code >= 0 ? $"{Time.time - t0:0.0} s, code {code}" : "nothing");
                    if (code < 0) continue;
                    yield return LookAt(raiser != null ? raiser.transform.position : spot);
                    yield return Picture("corpse-" + name.ToLowerInvariant());
                    yield return Until(() => Drones().Length > before, Plugin.ChannelTime.Value + 6f);
                    yield return new WaitForSeconds(1.5f);   // all of one body's drones spawn
                    yield return new WaitForSeconds(2f);
                    int got = Drones().Length - before;
                    Check(got == (ViroxDroneMechanic.Capped ? Mathf.Min(n, Plugin.MaxDrones.Value - before) : n), $"test 12 {name}: {n} new drone{(n == 1 ? "" : "s")}", $"{before} -> {Drones().Length}");
                    // the corpse and a mod's body are never both taken
                    yield return new WaitForSeconds(Bodies.SwapDelay + Plugin.NoticeDelay.Value + Plugin.ChannelTime.Value + 4f);
                    Check(Drones().Length - before == got, $"test 12 {name}: and none more from the same monster", $"{before} -> {Drones().Length}");
                    KillDrones();
                }
                yield return new WaitForSeconds(Bodies.SwapDelay + 1.5f);
                ClearDroneBodies();
                GoInside();
            }

            /// <summary>The code of any body a drone is working on now, or -1.</summary>
            static int AnyChannel()
            {
                foreach (var d in Drones()) if (d.Mechanic is ViroxDroneMechanic m && ChannelPlayer(m) >= 0) return ChannelPlayer(m);
                return -1;
            }

            // ---------------- 11. a drone raises a dead drone ----------------
            IEnumerator RaiseDroneTest()
            {
                Fact($"test 11: a drone raises a dead drone, one for one (Extermination Crew {(Bodies.EcLoaded ? $"on: from its body, after {Bodies.EcBodyDelay:0.0} s" : "off: from its corpse")})");
                if (Drone == null) yield break;
                if (!Plugin.RaiseDrones.Value) { Fact("RaiseDrones is off: test 11 skipped"); yield break; }
                KillDrones();
                yield return new WaitForSeconds(Bodies.SwapDelay + 1.5f);
                ClearDroneBodies();
                Check(GoInside(), "test 11: stands inside");
                yield return new WaitForSeconds(1f);
                bool placed = Beside(Me.transform.position, 4f, out var spot);
                bool near = Beside(spot, 6f, out var raiserAt);
                Check(placed && near, "test 11: two walkable spots on this floor", $"{spot}, {raiserAt}");
                if (!placed || !near) yield break;
                ParkInside(FarInside(spot, 35f));
                var raiser = Spawn(raiserAt);
                var victim = Spawn(spot);
                Check(raiser != null && victim != null, "test 11: two drones");
                if (raiser == null || victim == null) yield break;
                yield return OnMesh(raiser, "test 11 raiser");
                yield return OnMesh(victim, "test 11 victim");
                Fact($"test 11: flee rules off (players {Plugin.FleeFromPlayers.Value}, monsters {Plugin.FleeFromMonsters.Value}, hunting {Plugin.HuntMonsters.Value})");
                yield return new WaitForSeconds(2.5f);   // past the raiser's first 3 s (OnMesh took the other 1 s)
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
                yield return new WaitForSeconds(Bodies.SwapDelay + 1.5f);
                ClearDroneBodies();
            }
        }
    }
}
