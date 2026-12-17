using System;
using System.Collections;
using System.IO;
using System.Linq;
using BepInEx;
using GameNetcodeStuff;
using HarmonyLib;
using MonsterFramework;
using UnityEngine;
using Object = UnityEngine.Object;

namespace ViroxDrone.Tests
{
    /// <summary>Debug-only test of the drone's resurrection (design test 6), started with --vd-test (not with --mf-test).
    /// A solo host can't die without ending the round, so the test stages a body in an empty player slot: it marks that slot
    /// dead and calls the game's own SpawnDeadBody for it. Checks: a drone channels over the body, the body goes, two new
    /// drones; a hit during the channel stops it; no drone channels once 8 are alive. The local player can't be hurt.
    /// Lines "VD PASS/FAIL/FACT"; BepInEx/vd-selftest.txt; pictures BepInEx/vd-N-*.png.</summary>
    internal static partial class DroneTest
    {
        static bool Has(string a) => Environment.GetCommandLineArgs().Contains(a);
        static int passes, fails, pictures;

        internal static void StartIfAsked(GameObject host)
        {
            if (!Has("--vd-test")) return;
            var h = new Harmony(Plugin.Guid + ".test");
            h.Patch(AccessTools.Method(typeof(PlayerControllerB), nameof(PlayerControllerB.DamagePlayer)), prefix: new HarmonyMethod(typeof(DroneTest), nameof(NotMe)) { priority = Priority.First });
            h.Patch(AccessTools.Method(typeof(PlayerControllerB), nameof(PlayerControllerB.KillPlayer)), prefix: new HarmonyMethod(typeof(DroneTest), nameof(NotMe)) { priority = Priority.First });
            host.AddComponent<Runner>();
            Fact("test = on");
        }

        static bool NotMe(PlayerControllerB __instance)
        {
            bool me = __instance == StartOfRound.Instance?.localPlayerController;
            if (me) hitsOnMe++;   // counted for the swarm tests (14, 16); the player still isn't hurt
            return !me;
        }
        static void Fact(string s) => Plugin.Log.LogInfo("VD FACT " + s);
        static void Check(bool ok, string name, string detail = "")
        {
            if (ok) passes++; else fails++;
            Plugin.Log.LogInfo($"VD {(ok ? "PASS" : "FAIL")} {name}{(detail != "" ? " (" + detail + ")" : "")}");
            File.WriteAllText(Path.Combine(Paths.BepInExRootPath, "vd-selftest.txt"), $"passed {passes}\nfailed {fails}\n");
        }

        static readonly AccessTools.FieldRef<ViroxDroneMechanic, int> ChannelPlayer = AccessTools.FieldRefAccess<ViroxDroneMechanic, int>("channelPlayer");
        static readonly AccessTools.FieldRef<ViroxDroneMechanic, float> ChannelEnd = AccessTools.FieldRefAccess<ViroxDroneMechanic, float>("channelEnd");

        partial class Runner : MonoBehaviour
        {
            bool started;
            static PlayerControllerB Me => StartOfRound.Instance.localPlayerController;
            static MonsterType Drone => Api.Monsters.FirstOrDefault(t => t.Name == "Virox Drone");
            static MonsterAI[] Drones() => Object.FindObjectsOfType<MonsterAI>().Where(m => m.Type == Drone && !m.isEnemyDead).ToArray();

            void Update()
            {
                var sor = StartOfRound.Instance;
                if (started || sor == null || sor.localPlayerController == null || !sor.shipHasLanded || RoundManager.Instance == null || !RoundManager.Instance.dungeonCompletedGenerating) return;
                started = true;
                StartCoroutine(Main());
            }

            IEnumerator Picture(string name)
            {
                yield return new WaitForEndOfFrame();
                var path = Path.Combine(Paths.BepInExRootPath, $"vd-{++pictures}-{name}.png");
                ScreenCapture.CaptureScreenshot(path);
                Fact("picture = " + Path.GetFileName(path));
                yield return new WaitForSeconds(0.3f);
            }

            static IEnumerator Until(Func<bool> f, float secs) { for (float end = Time.time + secs; Time.time < end && !f();) yield return null; }

            static Vector3 OnNav(Vector3 at) => UnityEngine.AI.NavMesh.SamplePosition(at, out var hit, 6f, UnityEngine.AI.NavMesh.AllAreas) ? hit.position : at;

            static MonsterAI Spawn(Vector3 at)
            {
                var r = RoundManager.Instance.SpawnEnemyGameObject(OnNav(at), 0f, -1, Drone.EnemyType);
                return r.TryGet(out var no) ? no.GetComponent<MonsterAI>() : null;
            }

            /// <summary>Stands on an inside node away from the main entrance and turns to look along the open floor.</summary>
            static bool GoInside()
            {
                var entrance = RoundManager.FindMainEntrancePosition(true, false);
                var node = RoundManager.Instance.insideAINodes.Where(n => n != null).OrderBy(n => Vector3.Distance(n.transform.position, entrance)).Skip(3).FirstOrDefault();
                if (node == null) return false;
                Me.TeleportPlayer(node.transform.position); Me.isInsideFactory = true;
                return true;
            }

            /// <summary>A body for an empty player slot, lying at a spot: the game's own SpawnDeadBody, with the slot marked dead.</summary>
            static DeadBodyInfo StageBody(int slot, Vector3 at)
            {
                var p = StartOfRound.Instance.allPlayerScripts[slot];
                var spot = new GameObject("VD test body spot").transform;
                spot.position = OnNav(at); spot.rotation = Quaternion.identity;
                p.isPlayerDead = true;
                p.SpawnDeadBody(slot, Vector3.zero, 0, p, 0, null, spot);
                Object.Destroy(spot.gameObject);
                return p.deadBody;
            }

            static void ClearBody(int slot)
            {
                var p = StartOfRound.Instance.allPlayerScripts[slot];
                if (p.deadBody != null) Object.Destroy(p.deadBody.gameObject);
                p.deadBody = null; p.isPlayerDead = false;
            }

            IEnumerator LookAt(Vector3 at, float back = 3.5f)
            {
                var dir = Me.transform.position - at; dir.y = 0;
                if (dir.sqrMagnitude < 0.01f) dir = Vector3.back;
                var stand = OnNav(at + dir.normalized * back);
                Me.TeleportPlayer(stand);
                yield return new WaitForSeconds(0.2f);
                var look = at + Vector3.up * 0.6f - Me.gameplayCamera.transform.position;
                Me.transform.rotation = Quaternion.Euler(0f, Quaternion.LookRotation(look).eulerAngles.y, 0f);
                float pitch = -Mathf.Atan2(look.y, new Vector2(look.x, look.z).magnitude) * Mathf.Rad2Deg;
                Me.cameraUp = -pitch; Me.gameplayCamera.transform.localEulerAngles = new Vector3(-pitch, 0f, 0f);
                if (Me.helmetLight != null) Me.helmetLight.enabled = true;
                yield return new WaitForSeconds(0.3f);
            }

            /// <summary>Design test 6: resurrection.</summary>
            IEnumerator Run()
            {
                var sor = StartOfRound.Instance;
                Fact($"moon {sor.currentLevel.PlanetName}, {sor.allPlayerScripts.Length} player slots, MaxDrones {Plugin.MaxDrones.Value}, DronesPerBody {Plugin.DronesPerBody.Value}, NoticeDelay {Plugin.NoticeDelay.Value}, ConvertTime {Plugin.ChannelTime.Value}");
                Check(Drone != null, "the Virox Drone is registered");
                if (Drone == null || sor.allPlayerScripts.Length < 4) { Fact("test 6 can't run"); yield break; }
                yield return new WaitForSeconds(3f);
                foreach (var d in Drones()) Api.Damage(d, 1000, Me);   // start from none
                Check(GoInside(), "stands inside");
                yield return new WaitForSeconds(1f);

                // 1. one drone and a body: it channels, the body goes, two new drones
                var bodyAt = OnNav(Me.transform.position + Me.transform.forward * 4f);
                var body = StageBody(1, bodyAt);
                Check(body != null && sor.allPlayerScripts[1].deadBody == body, "a body lies in slot 1", body != null ? body.transform.position.ToString() : "none");
                var drone = Spawn(bodyAt + Vector3.right * 6f);
                Check(drone != null, "a drone spawns 6 m from the body");
                if (body == null || drone == null) yield break;
                // the framework adds the mechanic a moment after the spawn (run 1 read it too early and got null)
                ViroxDroneMechanic mech = null;
                float t0 = Time.time;
                yield return Until(() => (mech = drone != null ? drone.Mechanic as ViroxDroneMechanic : null) != null && ChannelPlayer(mech) == 1, Plugin.NoticeDelay.Value + 20f);
                bool channelled = mech != null && ChannelPlayer(mech) == 1;
                Check(channelled, "the drone goes to the body and starts taking it apart", $"{Time.time - t0:0.0} s, mechanic {(mech != null ? "found" : "missing")}");
                if (channelled)
                {
                    yield return new WaitForSeconds(1.5f);
                    yield return LookAt(body.transform.position);
                    yield return Picture("channel");
                }
                int before = Drones().Length;
                yield return Until(() => body == null || body.deactivated, Plugin.ChannelTime.Value + 5f);
                Check(body == null || body.deactivated, "the body is gone after the channel");
                yield return new WaitForSeconds(2f);
                int after = Drones().Length;
                Check(after - before == Plugin.DronesPerBody.Value, $"{Plugin.DronesPerBody.Value} new drones", $"{before} -> {after}");
                yield return LookAt(bodyAt);
                yield return Picture("new-drones");
                ClearBody(1);

                // 2. a hit during the channel stops it
                var body2At = OnNav(bodyAt + Vector3.forward * 5f);
                var body2 = StageBody(2, body2At);
                MonsterAI channeller = null;
                yield return Until(() => (channeller = Drones().FirstOrDefault(d => d.Mechanic is ViroxDroneMechanic m && ChannelPlayer(m) == 2)) != null, Plugin.NoticeDelay.Value + 20f);
                Check(channeller != null, "a drone starts on the second body");
                if (channeller != null)
                {
                    var m2 = (ViroxDroneMechanic)channeller.Mechanic;
                    yield return new WaitForSeconds(1f);
                    Api.Damage(channeller, 1, Me);
                    yield return new WaitForSeconds(0.5f);
                    Check(ChannelEnd(m2) < 0f && ChannelPlayer(m2) != 2, "a hit during the channel stops it", $"health {channeller.enemyHP}");
                    Check(body2 != null && !body2.deactivated, "the body is still there right after the hit");
                }
                // let it finish (some drone will), then clear
                yield return Until(() => body2 == null || body2.deactivated, Plugin.NoticeDelay.Value + Plugin.ChannelTime.Value + 15f);
                Fact($"second body {(body2 == null || body2.deactivated ? "taken later" : "still there")}; {Drones().Length} drones alive");
                ClearBody(2);

                // 3. the cap, opt-in only (the user: no cap by default): with MaxDrones set to 8 and 8 alive, no drone goes for a body
                int capWas = Plugin.MaxDrones.Value; Plugin.MaxDrones.Value = 8;
                for (int n = Drones().Length; n < Plugin.MaxDrones.Value; n++) Spawn(bodyAt + Quaternion.Euler(0f, n * 45f, 0f) * Vector3.forward * 3f);
                yield return new WaitForSeconds(2f);
                int capped = Drones().Length;
                Fact($"{capped} drones alive before the cap check");
                var body3 = StageBody(3, OnNav(bodyAt + Vector3.back * 4f));
                yield return new WaitForSeconds(Plugin.NoticeDelay.Value + 12f);
                bool anyChannel = Drones().Any(d => d.Mechanic is ViroxDroneMechanic m && ChannelPlayer(m) == 3);
                Check(capped >= Plugin.MaxDrones.Value && !anyChannel && body3 != null && !body3.deactivated, $"with MaxDrones set to {Plugin.MaxDrones.Value} (opt-in), none goes for a body at that many", $"{capped} alive, channel {anyChannel}, {Drones().Length} now");
                yield return LookAt(body3.transform.position, 5f);
                yield return Picture("cap");
                Plugin.MaxDrones.Value = capWas;
                ClearBody(3);
                foreach (var d in Drones()) Api.Damage(d, 1000, Me);
            }

            static void Finish() => Plugin.Log.LogInfo($"VD RESULT {passes} passed, {fails} failed");
        }
    }
}
