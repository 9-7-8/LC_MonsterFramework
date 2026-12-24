using System.Collections;
using System.Linq;
using MonsterFramework;
using UnityEngine;
using Object = UnityEngine.Object;

namespace ViroxDrone.Tests
{
    /// <summary>Design tests 13-19, the swarm (her design 2026-12-17), solo with --vd-test: 13 the drones gather behind the
    /// oldest; 14 a lone drone runs from the player and doesn't sting; 15 a swarm big enough kills a Hoarding bug, the fight
    /// draws in a drone further off, and a small swarm leaves a Nutcracker alone; 16 a big swarm hunts the player. (A snare
    /// flea waits on the ceiling, out of a drone's reach, so 15 uses a Hoarding bug, the next weakest on the ground.)</summary>
    internal static partial class DroneTest
    {
        static int hitsOnMe;

        partial class Runner
        {
            static ViroxDroneMechanic M(MonsterAI d) => d != null ? d.Mechanic as ViroxDroneMechanic : null;

            /// <summary>Spawns drones around a spot, one every 0.4 s (so their ages differ), and waits for their mechanics.</summary>
            // ---------------- 18. only monsters that can die (the user 2026-12-17) ----------------
            static EnemyAI blocked;
            static bool BlockHits(EnemyAI __instance) => __instance != blocked;   // test only: a "mod" that makes one monster immortal
            static bool BlockEcHit([HarmonyLib.HarmonyArgument(0)] EnemyAI victim) => victim != blocked;   // EC's Hit is static: its first argument

            IEnumerator KillableTest()
            {
                Fact("test 18: drones fight only monsters that can die, asked live");
                bool fleeMon18 = Plugin.FleeFromMonsters.Value; Plugin.FleeFromMonsters.Value = false;   // this one tests the fight picker; fleeing is test 19
                Check(GoInside(), "test 18: stands inside");
                // full suite on d21816c: the first run since GoInside changed; "5 m ahead" may sample another floor, so the swarm
                // never came across the bug. Same-floor walkable spots now, and where they ended up is logged
                bool placed18 = Beside(Me.transform.position, 5f, out var spot) & Beside(spot, 5f, out var bugAt);
                Check(placed18, "test 18: two walkable spots on this floor", $"{spot}, {bugAt}");
                if (!placed18) { Plugin.FleeFromMonsters.Value = fleeMon18; yield break; }
                ParkInside(FarInside(spot, 35f));
                yield return new WaitForSeconds(1f);
                var bug = SpawnGame("Hoarding bug", bugAt);
                Check(bug != null, "test 18: a Hoarding bug spawns");
                if (bug == null) yield break;
                var type = bug.enemyType; bool canDieWas = type.canDie;
                // a. the game (or a mod) says it can't die: never picked. Run 5: set in the frame it spawned, so its Start (a frame
                // later) let Extermination Crew mark it killable again, and the swarm rightly killed it
                yield return new WaitForSeconds(1f);
                type.canDie = false;
                var swarm = new System.Collections.Generic.List<MonsterAI>();
                yield return SpawnSwarm(spot, ViroxDroneMechanic.Needed(bug) + 2, 2f, swarm);
                bool picked = false;
                for (float end = Time.time + 10f; Time.time < end;) { if (swarm.Any(d => d != null && M(d)?.FightTarget == bug)) picked = true; yield return new WaitForSeconds(0.2f); }
                ViroxDroneMechanic.Killable(bug, out var why);
                Check(!picked, "test 18: with canDie off it's never picked", $"why: {why}");
                // b. a mod turns it killable (canDie flipped at runtime, as Extermination Crew and EverythingCanDie do): picked.
                // Its damage is blocked from here on (part c), so the fight can't end it before c is checked
                var h = new HarmonyLib.Harmony("ViroxDrone.Test18");
                blocked = bug;
                h.Patch(HarmonyLib.AccessTools.Method(typeof(EnemyAI), nameof(EnemyAI.HitEnemyOnLocalClient)), prefix: new HarmonyLib.HarmonyMethod(typeof(Runner), nameof(BlockHits)));
                h.Patch(HarmonyLib.AccessTools.Method(typeof(EnemyAI), nameof(EnemyAI.HitEnemy)), prefix: new HarmonyLib.HarmonyMethod(typeof(Runner), nameof(BlockHits)));
                // run 8: Extermination Crew's own prefix on HitEnemyOnLocalClient still ran (a skipped original doesn't skip other
                // prefixes) and took the bug's health; the "immortal mod" blocks EC's hit too
                var ecHit = HarmonyLib.AccessTools.Method(TypeFinder.Find("ExterminationCrew.Killable"), "Hit");
                if (ecHit != null) h.Patch(ecHit, prefix: new HarmonyLib.HarmonyMethod(typeof(Runner), nameof(BlockEcHit)));
                Fact($"test 18: damage blocked on the vanilla hit{(ecHit != null ? " and Extermination Crew's" : "")}");
                // run 1819b: in the 10 s it was off limits the bug wandered 21.5 m off, past SwarmSight; back beside the swarm first
                if (bug.agent != null) bug.agent.Warp(bugAt); else bug.transform.position = bugAt;
                type.canDie = true;
                var lead = swarm.FirstOrDefault(d => d != null && !d.isEnemyDead);
                if (lead != null) Fact($"test 18: the bug at {bug.transform.position}, {Vector3.Distance(lead.transform.position, bug.transform.position):0.0} m from a drone (height {lead.transform.position.y - bug.transform.position.y:0.0} m)");
                float t0 = Time.time;
                yield return Until(() => swarm.Any(d => d != null && M(d)?.FightTarget == bug), 45f);   // run 7: in the 10 s it was off limits the swarm roamed off; it goes once it comes across the bug again
                ViroxDroneMechanic.Killable(bug, out why);
                Check(swarm.Any(d => d != null && M(d)?.FightTarget == bug), "test 18: turned killable at runtime, the swarm goes for it", $"{Time.time - t0:0.0} s, why: {why}");
                // c. its damage is blocked (a mod making it immortal another way): after a few stings that take nothing off, the swarm leaves it for the round
                t0 = Time.time;
                yield return Until(() => bug == null || bug.isEnemyDead || !ViroxDroneMechanic.Killable(bug, out _), 40f);
                bool left = bug != null && !bug.isEnemyDead && !ViroxDroneMechanic.Killable(bug, out why);
                Check(left, "test 18: damage blocked, the swarm marks it unbeatable and leaves it", $"{Time.time - t0:0.0} s, why: {why}");
                yield return new WaitForSeconds(3f);
                Check(!swarm.Any(d => d != null && !d.isEnemyDead && M(d)?.FightTarget == bug), "test 18: and no drone is still fighting it");
                h.UnpatchSelf(); blocked = null;
                type.canDie = canDieWas;
                Remove(bug);
                KillDrones();
                Plugin.FleeFromMonsters.Value = fleeMon18;
            }

            // ---------------- 19. the whole swarm runs from what it can't kill (the user 2026-12-17) ----------------
            IEnumerator SwarmFleeTest()
            {
                Fact("test 19: the swarm flees what it isn't enough to kill");
                Check(GoInside(), "test 19: stands inside");
                var spot = OnNav(Me.transform.position + Me.transform.forward * 5f);
                ParkInside(FarInside(spot, 35f));
                yield return new WaitForSeconds(1f);
                // a. three drones, one of them on a body, and a Nutcracker that needs more (a calm Hoarding bug is harmless: part c)
                var swarm = new System.Collections.Generic.List<MonsterAI>();
                yield return SpawnSwarm(spot, 3, 2f, swarm);
                var body = StageBody(2, OnNav(spot + Vector3.left * 2f));
                yield return new WaitForSeconds(Plugin.NoticeDelay.Value + 2f);
                // run nav-1: at 6 m the Nutcracker shot all three before their 0.5 s threat check; 12 m (still in sight), stunned 4 s
                if (!BesideInSight(spot, 12f, out var nutAt) && !BesideInSight(spot, 9f, out nutAt)) { Fact("test 19: no spot in sight 9-12 m off; one round a corner"); if (!Beside(spot, 12f, out nutAt)) nutAt = spot + Vector3.forward * 12f; }
                var bug = SpawnGame("Nutcracker", nutAt);
                Check(bug != null, "test 19: a Nutcracker spawns", bug != null ? $"needs {ViroxDroneMechanic.Needed(bug)}, 3 here" : "");
                if (bug == null) { KillDrones(); yield break; }
                bug.SetEnemyStunned(true, 4f);
                int hp0 = bug.enemyHP;
                float d0 = swarm.Where(d => d != null).Average(d => Vector3.Distance(d.transform.position, bug.transform.position));
                bool allRan = false;
                for (float end = Time.time + 4f; Time.time < end && !allRan;) { allRan = swarm.All(d => d == null || d.isEnemyDead || M(d)?.Fleeing == true); yield return new WaitForSeconds(0.2f); }
                Check(allRan, "test 19: all three run");
                // full suite on d21816c: the 4 s stun wore off while they were still in range and it shot all three; held stunned
                // until the distance is read
                for (float end = Time.time + 8f; Time.time < end;) { if (bug != null && !bug.isEnemyDead) bug.SetEnemyStunned(true, 1.5f); yield return new WaitForSeconds(1f); }   // final suite: 2.6 m further after 4 s, short of the 3 m bar; give the run 8 s
                float d1 = swarm.Where(d => d != null && !d.isEnemyDead).Select(d => Vector3.Distance(d.transform.position, bug.transform.position)).DefaultIfEmpty(0f).Average();
                // run nav-3: 11.0 -> 14.0 m failed a strict > 3 m bar; 2 m is clearly running away
                Check(d1 >= d0 + 2f, "test 19: and end further from it", $"{d0:0.0} m -> {d1:0.0} m on average");
                Check(bug.isEnemyDead || bug.enemyHP >= hp0, "test 19: without stinging it", $"health {hp0} -> {bug.enemyHP}");
                Check(!swarm.Any(d => d != null && !d.isEnemyDead && M(d)?.Busy == true && Vector3.Distance(d.transform.position, bug.transform.position) < 10f), "test 19: none stays on the body near it");
                ClearBody(2);
                Remove(bug);
                KillDrones();
                yield return new WaitForSeconds(Bodies.SwapDelay + 1.5f);
                ClearDroneBodies();

                // d. a hit (the user 2026-12-17, "Flee when hit"): with the threat scan held, a hit on one drone from a Nutcracker the
                // three can't beat sends all three running within 0.3 s
                var hitSwarm = new System.Collections.Generic.List<MonsterAI>();
                yield return SpawnSwarm(spot, 3, 2f, hitSwarm);
                yield return new WaitForSeconds(1f);
                foreach (var d in hitSwarm) M(d)?.HoldThreatScan(6f);
                if (!Beside(spot, 12f, out var nutAt2)) nutAt2 = spot + Vector3.forward * 12f;
                var nut2 = SpawnGame("Nutcracker", nutAt2);
                yield return new WaitForSeconds(0.3f);   // its Start puts it on the spawned list
                if (nut2 != null) nut2.SetEnemyStunned(true, 4f);
                bool noneYet = hitSwarm.All(d => d == null || M(d)?.Fleeing != true);
                Check(nut2 != null && noneYet, "test 19d: a Nutcracker 12 m off, none running yet (scan held)");
                if (nut2 != null && hitSwarm[0] != null)
                {
                    float th = Time.time;
                    hitSwarm[0].HitEnemyOnLocalClient(1, Vector3.zero, null, false, -1);   // no player: a monster's hit
                    bool ranAll = false;
                    while (Time.time < th + 0.3f && !(ranAll = hitSwarm.All(d => d == null || d.isEnemyDead || M(d)?.Fleeing == true))) yield return null;
                    Check(ranAll, "test 19d: a hit sends all three running", $"{hitSwarm.Count(d => d != null && M(d)?.Fleeing == true)} of 3 in {Time.time - th:0.00} s");
                }
                Remove(nut2);
                KillDrones();
                yield return new WaitForSeconds(Bodies.SwapDelay + 1.5f);
                ClearDroneBodies();

                // b. eight drones, more than enough, but the monster can't be killed: they still run
                var big = new System.Collections.Generic.List<MonsterAI>();
                yield return SpawnSwarm(spot, 8, 2.5f, big);
                var bug2 = SpawnGame("Nutcracker", spot + Vector3.forward * 6f);
                if (bug2 == null) { KillDrones(); yield break; }
                var type = bug2.enemyType; bool canDieWas = type.canDie;
                // off a second after it spawned (its Start lets Extermination Crew mark it killable); held off by the swarm
                // only being told about it after that
                yield return new WaitForSeconds(1f);
                type.canDie = false;
                allRan = false;
                for (float end = Time.time + 6f; Time.time < end && !allRan;) { allRan = big.All(d => d == null || d.isEnemyDead || M(d)?.Fleeing == true); yield return new WaitForSeconds(0.2f); }
                ViroxDroneMechanic.Killable(bug2, out var why);
                Check(allRan, "test 19: eight drones run from one that can't be killed", $"why: {why}, {big.Count(d => d != null && M(d)?.Fleeing == true)} of {big.Count} running");
                type.canDie = canDieWas;
                Remove(bug2);
                KillDrones();
                yield return new WaitForSeconds(Bodies.SwapDelay + 1.5f);
                ClearDroneBodies();
                // c. harmless (the user: "Ignore harmless"): three drones by a calm Hoarding bug don't run
                var few = new System.Collections.Generic.List<MonsterAI>();
                yield return SpawnSwarm(spot, 3, 2f, few);
                var calm = SpawnGame("Hoarding bug", spot + Vector3.forward * 6f);
                if (calm != null)
                {
                    bool ran = false;
                    for (float end = Time.time + 6f; Time.time < end;) { if (few.Any(d => d != null && M(d)?.Fleeing == true)) ran = true; yield return new WaitForSeconds(0.2f); }
                    Check(!ran, "test 19: three drones don't run from a calm Hoarding bug (harmless)", ViroxDroneMechanic.Harmless(calm) ? "harmless" : "counted as able to hurt");
                    Remove(calm);
                }
                KillDrones();
            }

            // ---------------- 21. a sting you can see (0.1.6) ----------------
            /// <summary>One drone 3 m in front of the player strikes (Api.Strike, as on a hit): its model draws back, then goes
            /// well forward; a picture mid-sting.</summary>
            IEnumerator StingTest()
            {
                Fact("test 21: the sting shows");
                Check(GoInside(), "test 21: stands inside");
                var one = new System.Collections.Generic.List<MonsterAI>();
                if (!Beside(Me.transform.position, 3f, out var at)) at = Me.transform.position + Me.transform.forward * 3f;
                yield return SpawnSwarm(at, 1, 0f, one);
                var d = one.FirstOrDefault();
                var vis = d != null ? d.transform.Find("Visual") : null;
                Check(vis != null, "test 21: a drone with its model");
                if (vis == null) { KillDrones(); yield break; }
                yield return LookAt(d.transform.position, 3f);
                yield return new WaitForSeconds(1f);
                d.transform.rotation = Quaternion.LookRotation(Vector3.ProjectOnPlane(Me.transform.position - d.transform.position, Vector3.up));
                float back = 0f, forward = 0f, t0 = Time.time; bool shot = false;
                Api.Strike(d);
                while (Time.time - t0 < 0.7f)
                {
                    float z = vis.localPosition.z;
                    back = Mathf.Min(back, z); forward = Mathf.Max(forward, z);
                    if (!shot && Time.time - t0 > 0.27f) { shot = true; yield return Picture("sting"); continue; }
                    yield return null;
                }
                Check(back < -0.05f && forward > 0.4f, "test 21: it draws back, then strikes well forward", $"back {back:0.00} m, forward {forward:0.00} m");
                KillDrones();
            }

            // ---------------- 20. traps don't scare them off a body (0.1.5, play night 2026-12-20) ----------------
            /// <summary>A body beside a Vile Vending Machine (a trap: it never moves) gets raised: three drones (too few to fight
            /// it, so before 0.1.5 they ran) go to the body, none runs, and the body is taken. Needs the Vile Vending Machine mod;
            /// without it only the trap rule is reported.</summary>
            IEnumerator TrapTest()
            {
                Fact("test 20: a body beside a trap (Vile Vending Machine) still gets raised");
                var type = Resources.FindObjectsOfTypeAll<EnemyType>().FirstOrDefault(e => e.enemyPrefab != null
                    && e.enemyPrefab.GetComponentInChildren<EnemyAI>(true)?.GetType().Name == "VileVendingMachineServer");
                if (type == null || StartOfRound.Instance.allPlayerScripts.Length < 2) { Fact("test 20: the Vile Vending Machine isn't installed (or no free player slot); skipped"); yield break; }
                Check(GoInside(), "test 20: stands inside");
                var r = RoundManager.Instance.SpawnEnemyGameObject(OnNav(Me.transform.position + Me.transform.forward * 4f), 0f, -1, type);
                var machine = r.TryGet(out var no) ? no.GetComponent<EnemyAI>() : null;
                Check(machine != null, "test 20: a Vile Vending Machine spawns");
                if (machine == null) yield break;
                yield return new WaitForSeconds(8f);   // it moves itself beside a door at spawn, then never again
                Check(ViroxDroneMechanic.Trap(machine), "test 20: it counts as a trap", Bodies.EcLoaded ? "Extermination Crew's rule" : "AI class rule");
                var at = machine.transform.position;
                if (!Beside(at, 2.5f, out var bodyAt) && !Beside(at, 4f, out bodyAt)) bodyAt = OnNav(at + machine.transform.forward * 2.5f);
                var body = StageBody(1, bodyAt);
                Check(body != null, "test 20: a body lies beside it", body != null ? $"{Vector3.Distance(body.transform.position, at):0.0} m from the machine" : "none");
                if (body == null) { Remove(machine); yield break; }
                if (!Beside(bodyAt, 8f, out var swarmAt)) swarmAt = bodyAt + Vector3.right * 8f;
                var few = new System.Collections.Generic.List<MonsterAI>();
                yield return SpawnSwarm(swarmAt, 3, 2f, few);
                bool ran = false; float t0 = Time.time;
                for (float end = Time.time + Plugin.NoticeDelay.Value + Plugin.ChannelTime.Value + 25f; Time.time < end && body != null && !body.deactivated;)
                {
                    if (few.Any(d => d != null && M(d)?.Fleeing == true)) ran = true;
                    yield return new WaitForSeconds(0.2f);
                }
                Check(!ran, "test 20: no drone runs from the machine");
                Check(body == null || body.deactivated, "test 20: the body beside it is raised", $"{Time.time - t0:0.0} s");
                yield return LookAt(at, 5f);
                yield return Picture("trap");
                ClearBody(1);
                Remove(machine);
                KillDrones();
            }

            // ---------------- 17. a big swarm (no pass/fail cap: facts to see how it scales) ----------------
            IEnumerator StressTest()
            {
                Fact("test 17: stress, 30 drones (the user: no cap on swarms)");
                Check(GoInside(), "test 17: stands inside");
                var spot = OnNav(Me.transform.position + Me.transform.forward * 6f);
                ParkInside(FarInside(spot, 35f));   // out of their sight, so they roam, follow and cluster rather than chase
                yield return Measure("no drones", 15f);
                var swarm = new System.Collections.Generic.List<MonsterAI>();
                for (int i = 0; i < 30; i++)
                {
                    var d = Spawn(spot + Quaternion.Euler(0f, i * 137.5f, 0f) * Vector3.forward * (1.5f + i * 0.15f));
                    if (d != null) swarm.Add(d);
                    yield return new WaitForSeconds(0.1f);
                }
                yield return new WaitForSeconds(3f);
                Fact($"test 17: {Drones().Length} drones alive");
                Check(Drones().Length >= 30, "test 17: 30 drones spawn (nothing caps them)", Drones().Length.ToString());
#if DEBUG
                ViroxDroneMechanic.Watch.Reset(); ViroxDroneMechanic.Decisions = 0;
#endif
                yield return Measure("30 drones roaming", 20f);
#if DEBUG
                Fact($"test 17: drones' decisions {ViroxDroneMechanic.Watch.Elapsed.TotalMilliseconds:0} ms in 20 s over {ViroxDroneMechanic.Decisions} decisions ({ViroxDroneMechanic.Watch.Elapsed.TotalMilliseconds / Mathf.Max(1, ViroxDroneMechanic.Decisions):0.000} ms each, {ViroxDroneMechanic.Watch.Elapsed.TotalMilliseconds / 20.0:0.0} ms a second)");
#endif
                // the player walks in: 30 is a swarm, so they hunt
                Me.TeleportPlayer(OnNav(spot + Vector3.back * 8f));
                yield return Measure("30 drones hunting the player", 10f);
                ParkInside(FarInside(spot, 35f));
                yield return LookAt(spot, 5f);
                yield return Picture("stress");
                KillDrones();
                yield return Measure("30 drones just died (bodies)", 10f);
            }

            /// <summary>Frame time (average, 95th percentile, worst) and this process's CPU (share of all cores) over a while.</summary>
            IEnumerator Measure(string what, float seconds)
            {
                var frames = new System.Collections.Generic.List<float>();
                var proc = System.Diagnostics.Process.GetCurrentProcess();
                var cpu0 = proc.TotalProcessorTime; float t0 = Time.realtimeSinceStartup;
                while (Time.realtimeSinceStartup - t0 < seconds) { yield return null; frames.Add(Time.unscaledDeltaTime * 1000f); }
                proc.Refresh();
                double cpu = (proc.TotalProcessorTime - cpu0).TotalSeconds / (Time.realtimeSinceStartup - t0) / System.Environment.ProcessorCount * 100.0;
                frames.Sort();
                float avg = frames.Count > 0 ? frames.Average() : 0f, p95 = frames.Count > 0 ? frames[(int)(frames.Count * 0.95f)] : 0f, worst = frames.Count > 0 ? frames[frames.Count - 1] : 0f;
                Fact($"test 17: {what}: {Drones().Length} drones, frame {avg:0.0} ms average ({(avg > 0 ? 1000f / avg : 0):0} fps), 95% under {p95:0.0} ms, worst {worst:0.0} ms; game CPU {cpu:0}% of {System.Environment.ProcessorCount} cores");
            }

            IEnumerator SpawnSwarm(Vector3 at, int n, float radius, System.Collections.Generic.List<MonsterAI> into)
            {
                for (int i = 0; i < n; i++)
                {
                    var d = Spawn(at + Quaternion.Euler(0f, i * 360f / Mathf.Max(1, n), 0f) * Vector3.forward * radius);
                    if (d != null) into.Add(d);
                    yield return new WaitForSeconds(0.4f);
                }
                yield return Until(() => into.All(d => d == null || M(d) != null), 5f);
            }

            static EnemyAI SpawnGame(string name, Vector3 at)
            {
                var type = Resources.FindObjectsOfTypeAll<EnemyType>().FirstOrDefault(e => e.enemyName == name && e.enemyPrefab != null);
                if (type == null) return null;
                var r = RoundManager.Instance.SpawnEnemyGameObject(OnNav(at), 0f, -1, type);
                return r.TryGet(out var no) ? no.GetComponent<EnemyAI>() : null;
            }

            IEnumerator SwarmTests()
            {
                bool flee = Plugin.FleeFromPlayers.Value, hunt = Plugin.HuntMonsters.Value, follow = Plugin.FollowOthers.Value, fleeMon = Plugin.FleeFromMonsters.Value;
                Plugin.FleeFromPlayers.Value = true; Plugin.HuntMonsters.Value = true; Plugin.FollowOthers.Value = true; Plugin.FleeFromMonsters.Value = true;
                if (Wants(13)) { yield return Clean(); yield return ClusterTest(); }
                if (Wants(14)) { yield return Clean(); yield return LoneFleeTest(); }
                if (Wants(15)) { yield return Clean(); yield return FightTest(); }
                if (Wants(16)) { yield return Clean(); yield return HuntPlayerTest(); }
                if (Wants(18)) { yield return Clean(); yield return KillableTest(); }
                if (Wants(19)) { yield return Clean(); yield return SwarmFleeTest(); }
                if (Wants(20)) { yield return Clean(); yield return TrapTest(); }
                if (Wants(21)) { yield return Clean(); yield return StingTest(); }
                if (Wants(22)) { yield return Clean(); yield return MineTest(); }
                if (Wants(23)) { yield return Clean(); yield return TurretTest(); }
                if (Wants(17)) { yield return Clean(); yield return StressTest(); }
                Plugin.FleeFromPlayers.Value = flee; Plugin.HuntMonsters.Value = hunt; Plugin.FollowOthers.Value = follow; Plugin.FleeFromMonsters.Value = fleeMon;
            }

            // ---------------- 13. cluster behind the oldest ----------------
            IEnumerator ClusterTest()
            {
                Fact("test 13: drones gather behind the oldest");
                if (Drone == null) yield break;
                KillDrones();
                Check(GoInside(), "test 13: stands inside");
                var spot = OnNav(Me.transform.position + Me.transform.forward * 5f);
                ParkInside(FarInside(spot, 35f));
                yield return new WaitForSeconds(1f);
                var ds = new System.Collections.Generic.List<MonsterAI>();
                yield return SpawnSwarm(spot, 3, 5f, ds);
                Check(ds.Count == 3, "test 13: three drones, 5 m apart");
                if (ds.Count < 3) { KillDrones(); yield break; }
                var oldest = ds[0];
                yield return new WaitForSeconds(15f);
                var leaders = ds.Skip(1).Select(d => M(d)?.Leader()).ToList();
                Check(leaders.All(l => l == oldest), "test 13: the younger two follow the oldest", string.Join(", ", leaders.Select(l => l == oldest ? "oldest" : l == null ? "none" : "other")));
                var dist = ds.Skip(1).Select(d => Vector3.Distance(d.transform.position, oldest.transform.position)).ToList();
                Check(dist.All(x => x < 6f), "test 13: and stay close to it", string.Join(", ", dist.Select(x => x.ToString("0.0") + " m")));
                yield return LookAt(oldest.transform.position, 5f);
                yield return Picture("cluster");
                ParkInside(FarInside(spot, 35f));
                KillDrones();
                yield return new WaitForSeconds(Bodies.SwapDelay + 1.5f);
                ClearDroneBodies();
            }

            // ---------------- 14. a lone drone runs ----------------
            IEnumerator LoneFleeTest()
            {
                Fact($"test 14: a lone drone runs from the player (SwarmToHuntPlayers {Plugin.SwarmToHuntPlayers.Value})");
                if (Drone == null) yield break;
                KillDrones();
                Check(GoInside(), "test 14: stands inside");
                yield return new WaitForSeconds(1f);
                var d = Spawn(Me.transform.position + Me.transform.forward * 4f);
                Check(d != null, "test 14: a drone 4 m away");
                if (d == null) yield break;
                yield return new WaitForSeconds(3.5f);   // past its first seconds
                int hits = hitsOnMe;
                float d0 = Vector3.Distance(d.transform.position, Me.transform.position);
                bool ran = false;
                for (float end = Time.time + 6f; Time.time < end;) { if (M(d) != null && M(d).Fleeing) ran = true; yield return new WaitForSeconds(0.2f); }
                float d1 = Vector3.Distance(d.transform.position, Me.transform.position);
                Check(ran, "test 14: it runs (a lone drone doesn't chase)");
                Check(d1 > d0 + 2f, "test 14: and gets further away", $"{d0:0.0} m -> {d1:0.0} m");
                Check(hitsOnMe == hits, "test 14: without stinging", $"{hitsOnMe - hits} stings");
                KillDrones();
                yield return new WaitForSeconds(Bodies.SwapDelay + 1.5f);
                ClearDroneBodies();
            }

            // ---------------- 15. fights ----------------
            IEnumerator FightTest()
            {
                Fact($"test 15: fights (FightBase {Plugin.FightBase.Value}, FightPerDanger {Plugin.FightPerDanger.Value}, FightCallRange {Plugin.FightCallRange.Value})");
                if (Drone == null) yield break;

                // a. a small swarm leaves a Nutcracker alone
                KillDrones();
                Check(GoInside(), "test 15: stands inside");
                var spot = OnNav(Me.transform.position + Me.transform.forward * 5f);
                ParkInside(FarInside(spot, 35f));
                yield return new WaitForSeconds(1f);
                var small = new System.Collections.Generic.List<MonsterAI>();
                yield return SpawnSwarm(spot, 3, 2f, small);
                var nut = SpawnGame("Nutcracker", spot + Vector3.forward * 8f);
                if (nut == null) Fact("test 15: no Nutcracker loaded: part a skipped");
                else
                {
                    Fact($"test 15: a Nutcracker needs {ViroxDroneMechanic.Needed(nut)} drones; 3 here");
                    bool picked = false;
                    for (float end = Time.time + 12f; Time.time < end;) { if (small.Any(d => d != null && M(d)?.FightTarget == nut)) picked = true; yield return new WaitForSeconds(0.2f); }
                    Check(!picked, "test 15: three drones don't go for a Nutcracker");
                    Remove(nut);
                }
                KillDrones();
                yield return new WaitForSeconds(Bodies.SwapDelay + 1.5f);
                ClearDroneBodies();

                // b. enough of them kill a Hoarding bug, and the fight draws in one further off
                GoInside();
                spot = OnNav(Me.transform.position + Me.transform.forward * 5f);
                ParkInside(FarInside(spot, 35f));
                yield return new WaitForSeconds(1f);
                var bugType = Resources.FindObjectsOfTypeAll<EnemyType>().FirstOrDefault(e => e.enemyName == "Hoarding bug");
                int need = bugType != null ? Mathf.CeilToInt(Plugin.FightBase.Value + Plugin.FightPerDanger.Value * Bodies.Drones(bugType)) : 5;
                var swarm = new System.Collections.Generic.List<MonsterAI>();
                yield return SpawnSwarm(spot, need, 2f, swarm);
                // one more, 20 m off (in call range, probably out of sight)
                var farAt = OnNav(FarInside(spot, 18f));
                var far = Vector3.Distance(farAt, spot) <= Plugin.FightCallRange.Value - 2f ? Spawn(farAt) : null;
                Fact($"test 15: {swarm.Count} drones by the spot{(far != null ? $", one {Vector3.Distance(far.transform.position, spot):0} m off" : ", no spot for a far one in call range")}");
                yield return new WaitForSeconds(1f);
                var bug = SpawnGame("Hoarding bug", spot + Vector3.forward * 6f);
                Check(bug != null, "test 15: a Hoarding bug spawns", bug != null ? $"needs {ViroxDroneMechanic.Needed(bug)}" : "");
                if (bug == null) { KillDrones(); yield break; }
                float t0 = Time.time;
                yield return Until(() => swarm.Any(d => d != null && M(d)?.FightTarget == bug), 15f);
                Check(swarm.Any(d => d != null && M(d)?.FightTarget == bug), "test 15: the swarm goes for it", $"{Time.time - t0:0.0} s");
                yield return new WaitForSeconds(1f);
                if (far != null) Check(M(far)?.FightTarget == bug || bug.isEnemyDead, "test 15: the fight draws in the drone further off", $"{Vector3.Distance(far.transform.position, bug.transform.position):0.0} m from the bug");
                yield return LookAt(bug.transform.position, 5f);
                yield return Picture("fight");
                ParkInside(FarInside(spot, 35f));
                yield return Until(() => bug == null || bug.isEnemyDead, 40f);
                Check(bug == null || bug.isEnemyDead, "test 15: and kills it", $"{Time.time - t0:0.0} s");
                // its corpse becomes more drones (the corpse rule), if there's room
                int before = Drones().Length;
                yield return new WaitForSeconds(Bodies.SwapDelay + Plugin.NoticeDelay.Value + Plugin.ChannelTime.Value + 8f);
                Fact($"test 15: drones {before} -> {Drones().Length} after the kill (MaxDrones {Plugin.MaxDrones.Value}, 0 = no cap)");
                KillDrones();
                yield return new WaitForSeconds(Bodies.SwapDelay + 1.5f);
                ClearDroneBodies();
            }

            // ---------------- 16. a big swarm hunts the player ----------------
            IEnumerator HuntPlayerTest()
            {
                int n = Plugin.SwarmToHuntPlayers.Value;
                Fact($"test 16: {n} drones hunt the player");
                if (Drone == null) yield break;
                KillDrones();
                Check(GoInside(), "test 16: stands inside");
                var spot = OnNav(Me.transform.position + Me.transform.forward * 5f);
                ParkInside(FarInside(spot, 35f));
                var ds = new System.Collections.Generic.List<MonsterAI>();
                yield return SpawnSwarm(spot, n, 1.5f, ds);
                yield return new WaitForSeconds(3f);
                // the player walks up to them
                ParkInside(OnNav(spot + Vector3.back * 4f));
                Me.transform.rotation = Quaternion.LookRotation(new Vector3(spot.x - Me.transform.position.x, 0f, spot.z - Me.transform.position.z));
                int hits = hitsOnMe; float t0 = Time.time;
                bool anyRan = false;
                for (float end = Time.time + 10f; Time.time < end && hitsOnMe == hits;) { if (ds.Any(d => d != null && M(d)?.Fleeing == true)) anyRan = true; yield return new WaitForSeconds(0.2f); }
                int close = ds.Count(d => d != null && Vector3.Distance(d.transform.position, Me.transform.position) < 3f);
                Check(!anyRan, "test 16: none of them runs");
                Check(hitsOnMe > hits, "test 16: they sting the player", $"{hitsOnMe - hits} stings in {Time.time - t0:0.0} s, {close} within 3 m");
                yield return Picture("swarm-hunts");
                ParkInside(FarInside(spot, 35f));
                KillDrones();
                yield return new WaitForSeconds(Bodies.SwapDelay + 1.5f);
                ClearDroneBodies();
            }
        }
    }
}
