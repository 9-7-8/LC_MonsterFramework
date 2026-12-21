using System.Collections;
using System.Linq;
using MonsterFramework;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.AI;
using Object = UnityEngine.Object;

namespace ViroxDrone.Tests
{
    /// <summary>Design tests 22 and 23 (0.1.8, her words 2026-12-20: "Drones while calmly walking should avoid walking into
    /// landmines and should flee from turrets"), solo with --vd-test: 22 a calm drone going to a body along a straight line with
    /// a mine in the middle walks round it; 23 a drone in front of a live turret runs. Test 20 (a body beside a Vile Vending
    /// Machine still gets raised) is unchanged and still runs.</summary>
    internal static partial class DroneTest
    {
        partial class Runner
        {
            static GameObject Hazard<T>() where T : Component =>
                Resources.FindObjectsOfTypeAll<IndoorMapHazardType>().Select(h => h != null ? h.prefabToSpawn : null)
                    .FirstOrDefault(p => p != null && p.GetComponentInChildren<T>(true) != null);

            static GameObject PlaceHazard(GameObject prefab, Vector3 at, Quaternion rot)
            {
                var parent = RoundManager.Instance.mapPropsContainer != null ? RoundManager.Instance.mapPropsContainer.transform : null;
                var go = Object.Instantiate(prefab, at, rot, parent);
                var no = go.GetComponent<NetworkObject>();
                if (no != null && !no.IsSpawned) no.Spawn(true);
                ViroxDroneMechanic.FindHazards(force: true);
                return go;
            }

            static void RemoveHazard(GameObject go)
            {
                if (go == null) return;
                var no = go.GetComponent<NetworkObject>();
                if (no != null && no.IsSpawned) no.Despawn(true); else Object.Destroy(go);
                ViroxDroneMechanic.FindHazards(force: true);
            }

            /// <summary>Two spots 10 m apart on one floor joined by a straight clear line, with walkable floor 2.4 m to either
            /// side of its middle (room to walk round a mine).</summary>
            static bool StraightLane(out Vector3 a, out Vector3 b)
            {
                a = b = Vector3.zero;
                foreach (var n in RoundManager.Instance.insideAINodes.Where(x => x != null))
                {
                    if (!NavMesh.SamplePosition(n.transform.position, out var s, 2f, NavMesh.AllAreas)) continue;
                    for (int i = 0; i < 12; i++)
                    {
                        var dir = Quaternion.Euler(0f, i * 30f, 0f) * Vector3.forward;
                        if (!NavMesh.SamplePosition(s.position + dir * 10f, out var e, 1f, NavMesh.AllAreas) || Mathf.Abs(e.position.y - s.position.y) > 0.5f) continue;
                        if (NavMesh.Raycast(s.position, e.position, out _, NavMesh.AllAreas)) continue;   // something in the way
                        var mid = (s.position + e.position) * 0.5f; var side = Vector3.Cross(Vector3.up, dir);
                        bool room = new[] { 1f, -1f }.All(k => NavMesh.SamplePosition(mid + side * k * 2.4f, out var h, 0.5f, NavMesh.AllAreas) && Mathf.Abs(h.position.y - mid.y) < 0.5f);
                        if (!room) continue;
                        a = s.position; b = e.position; return true;
                    }
                }
                return false;
            }

            // ---------------- 22. a calm drone walks round a landmine ----------------
            IEnumerator MineTest()
            {
                Fact("test 22: a calm drone walks round a landmine on its way to a body");
                var prefab = Hazard<Landmine>();
                if (prefab == null || StartOfRound.Instance.allPlayerScripts.Length < 2) { Fact("test 22: no landmine prefab loaded (or no free player slot); skipped"); yield break; }
                Check(StraightLane(out var a, out var b), "test 22: a straight 10 m lane with room beside its middle");
                if (a == b) yield break;
                ParkInside(FarInside(a, 30f));   // out of its sight: it stays calm
                var mineGo = PlaceHazard(prefab, (a + b) * 0.5f, Quaternion.identity);
                var mine = mineGo.GetComponentInChildren<Landmine>();
                Check(mine != null, "test 22: a landmine lies in the middle of the lane");
                var body = StageBody(1, b);
                var one = new System.Collections.Generic.List<MonsterAI>();
                yield return SpawnSwarm(a, 1, 0f, one);
                var d = one.FirstOrDefault();
                if (mine == null || body == null || d == null) { ClearBody(1); RemoveHazard(mineGo); KillDrones(); yield break; }
                float closest = float.MaxValue, t0 = Time.time; bool detoured = false;
                var mp = mine.transform.position;
                while (Time.time - t0 < Plugin.NoticeDelay.Value + 30f && d != null && !d.isEnemyDead && !(M(d) != null && ChannelPlayer(M(d)) == 1))
                {
                    var off = d.transform.position - mp; off.y = 0f;
                    closest = Mathf.Min(closest, off.magnitude);
                    detoured |= M(d)?.Detouring == true;
                    yield return null;
                }
                bool reached = d != null && M(d) != null && ChannelPlayer(M(d)) == 1;
                Check(reached, "test 22: it reaches the body past the mine", $"{Time.time - t0:0.0} s");
                Check(closest >= ViroxDroneMechanic.MineStop && !mine.hasExploded, "test 22: it never comes onto the mine", $"closest {closest:0.00} m, detour {(detoured ? "taken" : "none")}, exploded {mine.hasExploded}");
                ClearBody(1);
                RemoveHazard(mineGo);
                KillDrones();
            }

            // ---------------- 23. a drone runs from a live turret ----------------
            IEnumerator TurretTest()
            {
                Fact("test 23: a drone in front of a live turret runs");
                var prefab = Hazard<Turret>();
                if (prefab == null) { Fact("test 23: no turret prefab loaded; skipped"); yield break; }
                Check(GoInside(), "test 23: stands inside");
                var spot = Me.transform.position;
                if (!BesideInSight(spot, 8f, out var droneAt) && !BesideInSight(spot, 6f, out droneAt)) { Fact("test 23: no spot in sight 6-8 m off"); yield break; }
                ParkInside(FarInside(spot, 30f));
                var go = PlaceHazard(prefab, spot, Quaternion.identity);
                var turret = go.GetComponentInChildren<Turret>();
                if (turret == null) { RemoveHazard(go); yield break; }
                // face the drone's spot (its sweep is around forwardFacingPos.forward)
                var f = turret.forwardFacingPos.forward; f.y = 0f; var w = droneAt - spot; w.y = 0f;
                if (f.sqrMagnitude > 1e-4f && w.sqrMagnitude > 1e-4f) go.transform.rotation = Quaternion.FromToRotation(f.normalized, w.normalized) * go.transform.rotation;
                turret.turretActive = true;
                yield return new WaitForSeconds(0.5f);
                var one = new System.Collections.Generic.List<MonsterAI>();
                yield return SpawnSwarm(droneAt, 1, 0f, one);
                var d = one.FirstOrDefault();
                if (d == null) { RemoveHazard(go); yield break; }
                float d0 = Vector3.Distance(d.transform.position, spot), t0 = Time.time;
                yield return Until(() => d == null || d.isEnemyDead || M(d)?.Fleeing == true, 4f);
                bool ran = d != null && M(d)?.Fleeing == true;
                Check(ran, "test 23: it runs from the turret", $"{Time.time - t0:0.0} s, {turret.turretMode}");
                yield return new WaitForSeconds(3f);
                float d1 = d != null ? Vector3.Distance(d.transform.position, spot) : 0f;
                Check(d1 >= d0 + 2f, "test 23: and ends further from it", $"{d0:0.0} m -> {d1:0.0} m");
                RemoveHazard(go);
                KillDrones();
            }
        }
    }
}
