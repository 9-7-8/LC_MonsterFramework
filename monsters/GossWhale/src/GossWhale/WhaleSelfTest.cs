#if DEBUG
using System;
using System.Collections;
using System.IO;
using System.Linq;
using BepInEx;
using GameNetcodeStuff;
using MonsterFramework;
using UnityEngine;
using Object = UnityEngine.Object;

namespace GossWhale
{
    /// <summary>Debug builds only. With --gw-test, once the ship has landed (solo host): spawns a whale 35 m ahead and checks,
    /// in order: its size and that it floats; that its glow changes colour; that it leaves the player alone; that its touch
    /// hurts nobody while calm; a blast against its body (the mod's own check, as when the game's blast misses it) takes
    /// BlastHits off; a blast near the player makes it go after the player, and then its touch hurts only that player; a wall
    /// put in front of it while it chases makes it climb or go round; it comes down at the player; an Old Bird's blast (if an Old Bird can be spawned) makes it go after the Old Bird; and it dies and
    /// falls. Lines "GW FACT/PASS/FAIL"; the totals in BepInEx/gw-selftest.txt; pictures BepInEx/gw-N-*.png. Never touches
    /// the player: the hits are checked through the mechanic's own decision, and it's killed before it reaches them.</summary>
    internal static partial class WhaleSelfTest
    {
        static int passes, fails, pictures;
        static bool Has(string a) => Environment.GetCommandLineArgs().Contains(a);
        static void Fact(string s) => Plugin.Log.LogInfo("GW FACT " + s);
        static void Check(bool ok, string name, string detail = "")
        {
            if (ok) passes++; else fails++;
            Plugin.Log.LogInfo($"GW {(ok ? "PASS" : "FAIL")} {name}{(detail != "" ? " (" + detail + ")" : "")}");
            File.WriteAllText(Path.Combine(Paths.BepInExRootPath, "gw-selftest.txt"), $"passed {passes}\nfailed {fails}\n");
        }

        internal static void Start(GameObject host)
        {
            if (!Has("--gw-test")) return;
            // on the plugin's own object, as the framework's and Virox Drone's tests do: a new DontDestroyOnLoad object never ran
            host.AddComponent<Runner>();
            Fact("self-test armed");
        }

        partial class Runner : MonoBehaviour
        {
            bool started;
            static PlayerControllerB Me => StartOfRound.Instance.localPlayerController;

            void Update()
            {
                var sor = StartOfRound.Instance;
                if (started || sor == null || Me == null || !sor.shipHasLanded || RoundManager.Instance == null || !RoundManager.Instance.dungeonCompletedGenerating) return;
                started = true;
                // two copies on LAN (Modpack Builder's lan.py): the host and the joiner each run their half (WhaleSelfTest.Lan.cs)
                StartCoroutine(Has("--mb-lan-host") ? LanHost() : Has("--mb-lan-join") ? LanJoin() : Run());
            }

            IEnumerator Picture(string name)
            {
                yield return new WaitForSeconds(0.8f);   // let the camera's motion blur settle after turning to look
                yield return new WaitForEndOfFrame();
                var path = Path.Combine(Paths.BepInExRootPath, $"gw-{++pictures}-{name}.png");
                ScreenCapture.CaptureScreenshot(path);
                Fact("picture = " + Path.GetFileName(path));
                yield return new WaitForSeconds(0.3f);
            }

            static IEnumerator Until(Func<bool> f, float secs) { for (float end = Time.time + secs; Time.time < end && !f();) yield return null; }

            static void Face(Vector3 at)
            {
                var to = at - Me.gameplayCamera.transform.position;
                Me.transform.rotation = Quaternion.LookRotation(new Vector3(to.x, 0f, to.z));
                Me.gameplayCamera.transform.localRotation = Quaternion.Euler(Mathf.Atan2(-to.y, new Vector2(to.x, to.z).magnitude) * Mathf.Rad2Deg, 0f, 0f);
            }

            static EnemyAI SpawnAhead(EnemyType t, float ahead, float side = 0f)
            {
                var at = Me.transform.position + Me.transform.forward * ahead + Me.transform.right * side;
                if (UnityEngine.AI.NavMesh.SamplePosition(at, out var hit, 20f, UnityEngine.AI.NavMesh.AllAreas)) at = hit.position;
                var r = RoundManager.Instance.SpawnEnemyGameObject(at, 0f, -1, t);
                // the game returns the prefab's NetworkObject, which isn't always on the same object as the EnemyAI (the Old Bird's)
                if (!r.TryGet(out var no)) { Fact($"spawning {t.enemyName}: no network object came back"); return null; }
                var ai = no.GetComponent<EnemyAI>() ?? no.GetComponentInChildren<EnemyAI>() ?? no.GetComponentInParent<EnemyAI>();
                if (ai == null) Fact($"spawning {t.enemyName}: no EnemyAI on {no.name}");
                return ai;
            }

            static GossWhaleMechanic Mech(MonsterAI m) => m != null ? m.Mechanic as GossWhaleMechanic : null;

            IEnumerator Run()
            {
                Check(Plugin.Type != null && Plugin.Type.EnemyType != null, "registered");
                if (Plugin.Type == null) yield break;
                Fact($"settings: CruiseHeight {Plugin.CruiseHeight.Value}, ShipLengths {Plugin.LengthVsShip.Value}, health {Plugin.Type.EnemyType.enemyPrefab.GetComponent<EnemyAI>()?.enemyHP}");
                // stand outside, 20-40 m from the ship, facing away from it
                var ship = StartOfRound.Instance.elevatorTransform.position;
                var spot = RoundManager.Instance.outsideAINodes.Where(n => n != null).Select(n => n.transform.position)
                    .Where(p => { float d = Vector3.Distance(p, ship); return d > 20f && d < 40f; }).DefaultIfEmpty(ship + Vector3.forward * 25f).First();
                Me.TeleportPlayer(spot);
                yield return new WaitForSeconds(0.5f);
                Me.transform.rotation = Quaternion.LookRotation(Vector3.ProjectOnPlane(spot - ship, Vector3.up).normalized);
                var whale = SpawnAhead(Plugin.Type.EnemyType, 35f) as MonsterAI;
                Check(whale != null, "spawned");
                if (whale == null) yield break;
                // the framework makes the mechanic in the monster's Start, a frame or more after the spawn
                yield return Until(() => Mech(whale) != null, 3f);
                var mech = Mech(whale);
                Check(mech != null, "has its mechanic");
                var sb = StartOfRound.Instance.shipBounds;
                Fact($"ship box (StartOfRound.shipBounds) {(sb != null ? sb.bounds.size.ToString("F1") : "none")}; biggest ship parts: " + string.Join(", ",
                    StartOfRound.Instance.elevatorTransform.GetComponentsInChildren<MeshRenderer>(true).OrderByDescending(r => Mathf.Max(r.bounds.size.x, r.bounds.size.z)).Take(5)
                    .Select(r => $"{r.name} {Mathf.Max(r.bounds.size.x, r.bounds.size.z):0.0} m")));
                if (mech == null) yield break;
                yield return new WaitForSeconds(4f);

                // 1. size, flight, looks
                Fact($"whale length {mech.Length:0.0} m, lift {mech.Lift:0.0} m, glowing materials {mech.GlowingMaterials}, swim bones {mech.SwimBones}");
                var shipBox = StartOfRound.Instance.shipBounds.bounds.size; float shipLong = Mathf.Max(shipBox.x, shipBox.z);
                float wantLong = shipLong * Plugin.LengthVsShip.Value;
                Check(Plugin.LengthMetres.Value > 0f || (mech.Length > wantLong * 0.85f && mech.Length < wantLong * 1.15f), $"{Plugin.LengthVsShip.Value:0.##} ship lengths long", $"{mech.Length:0.0} m, ship box {shipLong:0.0} m");
                Fact($"size: {mech.Length:0.0} m long, rests only where there's room ({mech.RoomChecks} room checks, {mech.RoomRefused} refused so far)");
                Check(Mathf.Abs(mech.Lift - Plugin.CruiseHeight.Value) <= Plugin.HeightDrift.Value + 1f, "floats at cruise height", $"{mech.Lift:0.0} m");
                Check(mech.GlowingMaterials >= 1, "has glowing parts", mech.GlowingMaterials.ToString());
                Check(mech.SwimBones >= 4, "has spine and fluke bones to swim with", mech.SwimBones.ToString());
                var box = whale.transform.Find("Collision");
                Check(box != null && Mathf.Abs(box.position.y - whale.transform.position.y - mech.Lift) < 2.5f, "its hit box flies with it", box != null ? $"hit box {box.position.y - whale.transform.position.y:0.0} m up, lift {mech.Lift:0.0} m" : "no hit box");
                Face(whale.transform.position + Vector3.up * mech.Lift);
                yield return Picture("cruising");
                var c1 = mech.GlowNow;
                yield return new WaitForSeconds(Mathf.Min(10f, Plugin.ColourCycleSeconds.Value / 4f));
                var c2 = mech.GlowNow;
                Fact($"glow {c1} then {c2}");
                Check(c1 != c2, "its glow changes colour");
                Face(whale.transform.position + Vector3.up * mech.Lift);
                yield return Picture("another-colour");

                // 2. neutral
                yield return new WaitForSeconds(6f);
                Check(whale.currentBehaviourStateIndex == 0 && mech.Mode != 3, "leaves the player alone", $"state {whale.currentBehaviourStateIndex}, mode {mech.Mode}, {Vector3.Distance(whale.transform.position, Me.transform.position):0} m away");
                int dmg = 40;
                Check(!mech.OnHitPlayer(Me, ref dmg), "its touch hurts nobody while calm");

                // 3. a blast that the game's own code would miss (against its body, far from its pivot)
                int hp = whale.enemyHP;
                var body = box.GetComponent<BoxCollider>();
                var near = body.ClosestPoint(body.bounds.center + Vector3.up * 50f) + Vector3.up * 1f;   // just above its back
                GossWhaleMechanic.OnBlast(near, 5.7f, 50);
                yield return Until(() => whale.enemyHP < hp, 2f);
                Check(hp - whale.enemyHP == Plugin.BlastHits.Value, "a blast against its body hurts it", $"{hp} -> {whale.enemyHP}");
                Check(mech.Mode != 3 && whale.currentBehaviourStateIndex == 0, "nobody to blame: it stays calm");

                // 4. a blast next to the player: it goes after them
                // the blame step on its own (as after a blast that hurt it): a blast 1 m from the player is the player's doing
                mech.BlameForTest(Me.transform.position + Vector3.up, 5.7f, 50);
                yield return Until(() => mech.Mode == 3 && mech.GrudgePlayerId == (int)Me.playerClientId, 3f);
                Check(whale.currentBehaviourStateIndex == 1 && mech.Mode == 3, "angry at the player who set it off");
                Check(mech.GrudgePlayerId == (int)Me.playerClientId, "everyone knows who it's angry at", mech.GrudgePlayerId.ToString());
                dmg = 40;
                Check(mech.OnHitPlayer(Me, ref dmg) && dmg == 40, "its touch hurts that player (a Thumper's hit)", dmg.ToString());
                // 4b (0.1.5). a wall 20 m tall right in front of its snout while it chases: it climbs over or goes round it
                // (a rock it pushed its head into and stayed against for 6+ s, filmed 2026-12-19)
                {
                    var wfwd = Vector3.ProjectOnPlane(whale.transform.forward, Vector3.up).normalized;
                    var wall = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    wall.name = "GW test wall";
                    wall.layer = 0;
                    wall.transform.position = whale.transform.position + wfwd * (mech.Length * 0.5f + 3f) + Vector3.up * 9f;
                    wall.transform.rotation = Quaternion.LookRotation(wfwd);
                    wall.transform.localScale = new Vector3(14f, 22f, 2f);
                    int events = mech.AvoidEvents;
                    yield return Until(() => mech.AvoidEvents > events, 5f);
                    Fact($"wall: climb {mech.ClimbTarget:0} m, lift {mech.Lift:0.0} m, going round {mech.Detouring}, {mech.AvoidEvents - events} avoid decisions");
                    Check(mech.AvoidEvents > events && (mech.ClimbTarget > 0f || mech.Detouring), "a rock in its way while chasing: it climbs over or goes round");
                    yield return new WaitForSeconds(2f);
                    Fact($"wall, 2 s on: climb {mech.ClimbTarget:0} m, lift {mech.Lift:0.0} m");
                    Object.Destroy(wall);
                    yield return Until(() => mech.ClimbTarget <= 0f, 8f);
                }
                float liftBefore = mech.Lift;
                yield return Until(() => mech.Lift < liftBefore - 3f || Vector3.Distance(whale.transform.position, Me.transform.position) < 6f, 20f);
                Fact($"lift {liftBefore:0.0} -> {mech.Lift:0.0} m, {Vector3.Distance(whale.transform.position, Me.transform.position):0.0} m away");
                Check(mech.Lift < liftBefore - 3f, "comes down at the player");
                Face(whale.transform.position + Vector3.up * mech.Lift);
                yield return Picture("angry");
                // keep it off the player: back off by teleporting away, then calm it by killing the chase target's sight
                Me.TeleportPlayer(StartOfRound.Instance.shipInnerRoomBounds != null ? StartOfRound.Instance.shipInnerRoomBounds.bounds.center : Me.transform.position - Me.transform.forward * 30f);
                yield return new WaitForSeconds(1f);

                // 5. an Old Bird's blast (game code: damageRange 7, nonLethal 30) is blamed on the Old Bird
                var radType = StartOfRound.Instance.levels.SelectMany(l => l.OutsideEnemies.Select(s => s.enemyType)).FirstOrDefault(t => t != null && t.enemyPrefab != null && t.enemyPrefab.GetComponent<RadMechAI>() != null);
                if (radType == null) Fact("no Old Bird to spawn: skipped the Old Bird checks");
                else
                {
                    var bird = SpawnAhead(radType, 40f, 25f);
                    yield return new WaitForSeconds(2f);
                    if (bird == null) Fact("the Old Bird didn't spawn: skipped");
                    else
                    {
                        // take the whale's mind off the player first (the test's own shortcut: the framework's chase ends when it
                        // loses sight for LoseSightAfter; here it's ended at once)
                        whale.targetPlayer = null; whale.SwitchToBehaviourState(0); whale.StartSearch(whale.transform.position);
                        yield return new WaitForSeconds(0.5f);
                        GossWhaleMechanic.OnBlast(body.ClosestPoint(bird.transform.position), 7f, 30);
                        yield return new WaitForSeconds(0.5f);
                        Check(mech.GrudgeMonster == bird, "an Old Bird's blast makes it go after the Old Bird");
                        float d0 = Vector3.Distance(whale.transform.position, bird.transform.position);
                        yield return new WaitForSeconds(8f);
                        float d1 = Vector3.Distance(whale.transform.position, bird.transform.position);
                        Check(d1 < d0 - 2f || d1 < 6f, "it heads for the Old Bird", $"{d0:0} -> {d1:0} m");
                        Face(whale.transform.position + Vector3.up * mech.Lift);
                        yield return Picture("after-the-old-bird");
                        bird.KillEnemyOnOwnerClient(true);
                    }
                }

                // 6. death
                Api.Damage(whale, 999);
                yield return Until(() => whale.isEnemyDead, 3f);
                Check(whale.isEnemyDead, "dies");
                yield return new WaitForSeconds(4f);
                Check(mech.Lift < 0.5f, "falls to the ground", $"{mech.Lift:0.0} m");
                Face(whale.transform.position);
                yield return Picture("dead");
                Plugin.Log.LogInfo($"GW DONE passed {passes} failed {fails}");
            }
        }
    }
}
#endif
