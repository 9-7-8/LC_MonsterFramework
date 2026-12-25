using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

namespace ViroxDrone
{
    /// <summary>The game's map hazards (her words 2026-12-20: "Drones while calmly walking should avoid walking into
    /// landmines and should flee from turrets"). All on the owner.
    /// - Where the line is: the trap rule (<see cref="Trap"/>) is about mobs (EnemyAI) that can't move: the Vile Vending
    ///   Machine and the others Extermination Crew lists. It stays: they're still ignored. The game's Landmine and Turret are
    ///   map objects, not mobs, so that rule never covered them; they are handled here, by name, as the exceptions.
    /// - Landmines: a calm drone (not running, not chasing a player, not fighting) checks its path every decision; a path
    ///   that passes within <see cref="MineClear"/> of a live mine gets a detour point beside the mine (held every frame so
    ///   nothing else overwrites it), and a goal that can't be reached without passing one is given up. A last guard stops it
    ///   dead if it's ever about to step within <see cref="MineStop"/> of one.
    /// - Tour Bus (her answer 2026-12-20: route round it like a landmine): Lethal Anomalies' parked bomb explodes on
    ///   touch, so a calm drone keeps half its collider diagonal + <see cref="BusMargin"/> from its middle, with the same
    ///   detour, give-up and last guard as a mine (Wandering/AvoidMines). Otherwise it stays ignored, as a trap.
    /// - Trap mobs that shoot: a fixed list by AI class (only Lethal Anomalies' Spark Tower), fled like a turret.
    /// - Turrets: a live turret is a threat when the drone is within its 30 m reach, in a clear line from it, and either
    ///   inside its sweep (its turning range, plus a margin) or the turret is charging, firing or berserk. The swarm runs from
    ///   it with the same flee as from a monster (SwarmFlee).</summary>
    public partial class ViroxDroneMechanic
    {
        internal const float MineClear = 1.6f, MineStop = 0.9f, TurretReach = 30f, TurretMargin = 15f;
        /// <summary>Tour Bus: it explodes when touched (30 m kill range), so the way round keeps this far beyond its
        /// own collider footprint (half its diagonal), and the last guard stops this far beyond the footprint.</summary>
        internal const float BusMargin = 2f, BusStopMargin = 1f;
        static readonly List<Turret> turrets = new List<Turret>();
        static float hazardsAt = -10f;
        static readonly HashSet<string> loggedHazard = new HashSet<string>();

        /// <summary>Something a calm drone walks round: a landmine, or a Tour Bus. Center is where it is (a mine
        /// follows its transform), Clear how far its path keeps from it, Stop where the last guard stops it.</summary>
        internal sealed class Obstacle
        {
            internal Landmine Mine; internal EnemyAI Bus; internal Vector3 Spot; internal float Clear, Stop;
            internal Vector3 Center => Mine != null ? Mine.transform.position : Spot;
            internal string What => Mine != null ? "a landmine" : "a Tour Bus";
        }
        static readonly List<Obstacle> obstacles = new List<Obstacle>();
        static readonly Dictionary<EnemyAI, Obstacle> buses = new Dictionary<EnemyAI, Obstacle>();
        static readonly Dictionary<System.Type, (System.Reflection.FieldInfo done, System.Reflection.FieldInfo started)> busFields = new Dictionary<System.Type, (System.Reflection.FieldInfo, System.Reflection.FieldInfo)>();

        Vector3 detourTo; Obstacle detourMine; float detourUntil;
        internal bool Detouring => detourMine != null && Time.time < detourUntil;
        static readonly NavMeshPath minePath = new NavMeshPath();

        /// <summary>The live mines, Tour Buses and turrets on the map, looked up at most every 3 s (tests call it with force).</summary>
        internal static void FindHazards(bool force = false)
        {
            if (!force && Time.time - hazardsAt < 3f) return;
            hazardsAt = Time.time;
            obstacles.Clear(); turrets.Clear();
            foreach (var m in Object.FindObjectsOfType<Landmine>()) obstacles.Add(new Obstacle { Mine = m, Clear = MineClear, Stop = MineStop });
            turrets.AddRange(Object.FindObjectsOfType<Turret>());
            var rm = RoundManager.Instance;
            if (rm != null)
                foreach (var e in rm.SpawnedEnemies)
                {
                    if (e == null || e.GetType().Name != "TourBusAI") continue;
                    if (!buses.TryGetValue(e, out var o)) buses[e] = o = BusObstacle(e);
                    obstacles.Add(o);
                }
            foreach (var k in new List<EnemyAI>(buses.Keys)) if (k == null) buses.Remove(k);
        }

        /// <summary>A Tour Bus's footprint: the bounds of all its colliders (the touch that sets it off is on them), seen from
        /// above; it never moves, so this is worked out once.</summary>
        static Obstacle BusObstacle(EnemyAI bus)
        {
            Bounds b = new Bounds(bus.transform.position, Vector3.zero); bool any = false;
            foreach (var c in bus.GetComponentsInChildren<Collider>(true))
            {
                if (c == null) continue;
                if (!any) { b = c.bounds; any = true; } else b.Encapsulate(c.bounds);
            }
            float half = any ? new Vector2(b.extents.x, b.extents.z).magnitude : 4f;   // half the diagonal; 4 m if it has none
            var spot = any ? new Vector3(b.center.x, bus.transform.position.y, b.center.z) : bus.transform.position;
            LogHazard("bus-size", $"Virox Drones walk around a Tour Bus: footprint {b.size.x:0.0} x {b.size.z:0.0} m, kept {half + BusMargin:0.0} m from its middle");
            return new Obstacle { Bus = bus, Spot = spot, Clear = half + BusMargin, Stop = half + BusStopMargin };
        }

        static bool Live(Obstacle o)
        {
            if (o == null) return false;
            if (o.Mine != null) return !o.Mine.hasExploded && o.Mine.mineActivated && o.Mine.gameObject.activeInHierarchy;
            var bus = o.Bus;
            if (bus == null || bus.isEnemyDead || !bus.gameObject.activeInHierarchy) return false;
            var type = bus.GetType();
            if (!busFields.TryGetValue(type, out var f))
                busFields[type] = f = (HarmonyLib.AccessTools.Field(type, "hasExploded"), HarmonyLib.AccessTools.Field(type, "hasStartedExploding"));
            try
            {
                if (f.done?.GetValue(bus) is bool done && done) return false;
                if (f.started?.GetValue(bus) is bool started && started) return false;   // too late: walking round won't help
            }
            catch { }   // a bus that can't be read is treated as still live: the drones keep clear of it
            return true;
        }

        static void LogHazard(string key, string line) { if (loggedHazard.Add(key)) Plugin.Log.LogInfo(line); }

        /// <summary>Calm: walking about, following, or going to a body; not running, chasing a player or fighting.</summary>
        bool Calm => !fleeing && !hunting && fightTarget == null && Monster.currentBehaviourStateIndex != FleeState
            && Monster.currentBehaviourStateIndex != ChaseState;

        // ---------------- landmines and Tour Buses ----------------
        /// <summary>Owner, after each decision: keeps a calm drone's path clear of live mines and Tour Buses. Returns whether
        /// the drone's movement was taken over (the decision's own answer, or true when a detour or a stop was set).</summary>
        bool AvoidMines(bool took)
        {
            if (!Plugin.AvoidMines.Value || Monster.isEnemyDead || !Calm || Monster.agent == null) { detourMine = null; return took; }
            FindHazards();
            if (obstacles.Count == 0) { detourMine = null; return took; }
            var me = Monster.transform.position;
            if (Detouring)
            {
                if (Live(detourMine) && Flat(me - detourTo).magnitude > 0.8f) { Monster.SetDestinationToPosition(detourTo); return true; }
                detourMine = null;   // reached it (or the obstacle is gone): look at the rest of the way again
            }
            var goal = Monster.destination;
            if (!NavMesh.CalculatePath(me, goal, NavMesh.AllAreas, minePath) || minePath.corners.Length < 2) return took;
            var hit = FirstMine(minePath.corners, out var dir);
            if (hit == null) return took;
            LogHazard("avoid" + hit.What, $"Virox Drones walk around {hit.What} (a calm drone's path came within {hit.Clear:0.0} m of one)");
            if (PickDetour(me, hit, dir, out var at))
            {
                detourMine = hit; detourTo = at; detourUntil = Time.time + 8f + hit.Clear;
                Monster.SetDestinationToPosition(at);
                return true;
            }
            // no way round on this floor: give up that goal rather than walk over it
            LogHazard("blocked" + hit.What, $"Virox Drones: {hit.What} blocks the only way to a goal; the drone picks another");
            if (goalCode >= 0) { unreachable.Add(goalCode); Release(); }
            door = null;
            Monster.SetDestinationToPosition(me);
            if (Monster.currentSearch != null && Monster.currentSearch.inProgress) Monster.StopSearch(Monster.currentSearch, true);
            Monster.StartSearch(me + Random.insideUnitSphere * 0.1f);
            return true;
        }

        static Vector3 Flat(Vector3 v) { v.y = 0f; return v; }

        /// <summary>The first live obstacle (along the way) within its clearance of a path segment, and that segment's direction.</summary>
        static Obstacle FirstMine(Vector3[] corners, out Vector3 dir)
        {
            dir = Vector3.forward;
            for (int i = 1; i < corners.Length; i++)
            {
                Vector3 a = corners[i - 1], b = corners[i];
                Obstacle best = null; float bestT = float.MaxValue;
                foreach (var m in obstacles)
                {
                    if (!Live(m)) continue;
                    var p = m.Center;
                    float tall = m.Bus != null ? 4f : 2f;
                    if (p.y < Mathf.Min(a.y, b.y) - tall || p.y > Mathf.Max(a.y, b.y) + 2f) continue;
                    var ab = Flat(b - a); float len2 = ab.sqrMagnitude;
                    float t = len2 < 1e-4f ? 0f : Mathf.Clamp01(Vector3.Dot(Flat(p - a), ab) / len2);
                    if (Flat(a + (b - a) * t - p).magnitude < m.Clear && t < bestT) { bestT = t; best = m; }
                }
                if (best != null) { var d = Flat(b - a); dir = d.sqrMagnitude > 1e-4f ? d.normalized : Vector3.forward; return best; }
            }
            return null;
        }

        /// <summary>A walkable point beside the obstacle (past it first, then level with it, either side) that the drone can
        /// reach without passing any live obstacle.</summary>
        static bool PickDetour(Vector3 me, Obstacle mine, Vector3 dir, out Vector3 at)
        {
            at = me;
            var p = mine.Center;
            var side = Vector3.Cross(Vector3.up, dir);
            if (Vector3.Dot(side, Flat(me - p)) < 0f) side = -side;   // the side the drone is already on first
            float off = mine.Clear + 0.8f;
            foreach (float s in new[] { 1f, -1f })
                foreach (float ahead in new[] { off, 0f, off * 1.6f })
                {
                    var want = p + side * s * off + dir * ahead;
                    if (!NavMesh.SamplePosition(want, out var nh, 0.7f + 0.1f * mine.Clear, NavMesh.AllAreas)) continue;
                    if (Mathf.Abs(nh.position.y - p.y) > 1.5f || Flat(nh.position - p).magnitude < mine.Clear + 0.2f) continue;
                    if (!NavMesh.CalculatePath(me, nh.position, NavMesh.AllAreas, minePath) || minePath.status != NavMeshPathStatus.PathComplete) continue;
                    if (FirstMine(minePath.corners, out _) != null) continue;
                    at = nh.position; return true;
                }
            return false;
        }

        /// <summary>Owner, every frame: holds the detour point, and stops a calm drone about to walk onto a live mine or into
        /// a Tour Bus.</summary>
        void GuardMines()
        {
            if (!Monster.IsOwner || Monster.isEnemyDead || !Plugin.AvoidMines.Value || !Calm) return;
            if (Detouring) Monster.destination = detourTo;
            var agent = Monster.agent;
            if (agent == null || obstacles.Count == 0) return;
            var me = Monster.transform.position; var v = Flat(agent.velocity);
            if (v.sqrMagnitude < 0.01f) return;
            foreach (var m in obstacles)
            {
                if (!Live(m)) continue;
                var to = Flat(m.Center - me);
                if (Mathf.Abs(m.Center.y - me.y) > (m.Bus != null ? 4f : 2f) || to.magnitude > m.Stop + v.magnitude * 0.25f) continue;
                if (Vector3.Dot(to, v) <= 0f) continue;   // moving away from it
                agent.velocity = Vector3.zero;
                if (!Detouring && PickDetour(me, m, v.normalized, out var at)) { detourMine = m; detourTo = at; detourUntil = Time.time + 8f + m.Clear; Monster.destination = at; }
                LogHazard("stop" + m.What, $"Virox Drones: a calm drone stopped short of {m.What}");
                return;
            }
        }

        // ---------------- trap mobs that shoot ----------------
        // Her answer 2026-12-20: drones flee modded traps that attack from a distance, the same way as turrets. A fixed list
        // by AI class, read in each mod's code: of the trap mobs (Extermination Crew's list and the pack's mods) only Lethal
        // Anomalies' Spark Tower strikes from afar (lightning at anyone within its Effective Range, 30 m by default, in a clear
        // line from its eye). Still ignored: the Vile Vending Machine (grabs only who comes up to it), the Tour Bus (a bomb set
        // off by touch; calm drones walk round it since 0.1.10, but never flee it), Don't Touch Me (a button), the Doctor's brain (sends its corpses, never attacks), the growths.
        // The range is read from the mob itself (its field, by reflection), else 30 m.
        static readonly Dictionary<string, string> rangedTrapRange = new Dictionary<string, string> { { "SparkTowerAI", "effectiveRange" } };
        static readonly Dictionary<System.Type, System.Reflection.FieldInfo> rangeField = new Dictionary<System.Type, System.Reflection.FieldInfo>();

        internal static bool RangedTrap(EnemyAI t) => t != null && rangedTrapRange.ContainsKey(t.GetType().Name);

        static float RangeOf(EnemyAI t)
        {
            var type = t.GetType();
            if (!rangeField.TryGetValue(type, out var f))
                rangeField[type] = f = rangedTrapRange.TryGetValue(type.Name, out var name) ? HarmonyLib.AccessTools.Field(type, name) : null;
            try { if (f?.GetValue(t) is float r && r > 0f) return Mathf.Min(r, 120f); } catch { }   // unreadable: the turret's reach stands in
            return TurretReach;
        }

        /// <summary>Owner, with the threat scan: the nearest live trap mob that shoots and could hit this drone now (in its
        /// range and a clear line from its eye), as for a turret.</summary>
        EnemyAI RangedTrapThreat()
        {
            if (!Plugin.FleeFromRangedTraps.Value) return null;
            var rm = RoundManager.Instance; if (rm == null) return null;
            var chest = Monster.transform.position + Vector3.up * 0.7f;
            EnemyAI best = null; float bestD = float.MaxValue;
            foreach (var t in rm.SpawnedEnemies)
            {
                if (t == null || t.isEnemyDead || !t.gameObject.activeInHierarchy || !RangedTrap(t) || t.isOutside != Monster.isOutside) continue;
                var from = t.eye != null ? t.eye.position : t.transform.position + Vector3.up;
                float d = Vector3.Distance(from, chest);
                if (d > RangeOf(t) || d >= bestD) continue;
                if (Physics.Linecast(from, chest, StartOfRound.Instance.collidersAndRoomMask, QueryTriggerInteraction.Ignore)) continue;
                best = t; bestD = d;
            }
            if (best != null) LogHazard("ranged" + best.enemyType?.enemyName, $"Virox Drones flee a {best.enemyType?.enemyName}: a trap that shoots ({bestD:0} m, in its line of fire)");
            return best;
        }

        // ---------------- turrets ----------------
        /// <summary>Owner, with the threat scan: the nearest live turret that could shoot this drone now.</summary>
        Turret TurretThreat()
        {
            if (!Plugin.FleeFromTurrets.Value) return null;
            FindHazards();
            var chest = Monster.transform.position + Vector3.up * 0.7f;
            Turret best = null; float bestD = float.MaxValue;
            foreach (var t in turrets)
            {
                if (t == null || !t.turretActive || !t.gameObject.activeInHierarchy || t.centerPoint == null) continue;
                var from = t.centerPoint.position;
                float d = Vector3.Distance(from, chest);
                if (d > TurretReach || d >= bestD) continue;
                bool aroused = t.turretMode == TurretMode.Charging || t.turretMode == TurretMode.Firing || t.turretMode == TurretMode.Berserk;
                bool inSweep = t.forwardFacingPos != null && Vector3.Angle(Flat(chest - from), Flat(t.forwardFacingPos.forward)) <= t.rotationRange + TurretMargin;
                if (!aroused && !inSweep) continue;
                if (Physics.Linecast(from, chest, StartOfRound.Instance.collidersAndRoomMask, QueryTriggerInteraction.Ignore)) continue;
                best = t; bestD = d;
            }
            if (best != null) LogHazard("turret" + best.turretMode, $"Virox Drones flee a turret ({best.turretMode}, {bestD:0} m, in its line of fire)");
            return best;
        }
    }
}
