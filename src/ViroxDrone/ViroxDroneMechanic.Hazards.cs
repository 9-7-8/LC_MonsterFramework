using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

namespace ViroxDrone
{
    /// <summary>The game's map hazards (0.1.8, her words 2026-12-20: "Drones while calmly walking should avoid walking into
    /// landmines and should flee from turrets"). All on the owner.
    /// - Where the line is: 0.1.5's trap rule (<see cref="Trap"/>) is about mobs (EnemyAI) that can't move: the Vile Vending
    ///   Machine and the others Extermination Crew lists. It stays: they're still ignored. The game's Landmine and Turret are
    ///   map objects, not mobs, so that rule never covered them; they are handled here, by name, as the exceptions.
    /// - Landmines: a calm drone (not running, not chasing a player, not fighting) checks its path every decision; a path
    ///   that passes within <see cref="MineClear"/> of a live mine gets a detour point beside the mine (held every frame so
    ///   nothing else overwrites it), and a goal that can't be reached without passing one is given up. A last guard stops it
    ///   dead if it's ever about to step within <see cref="MineStop"/> of one.
    /// - Trap mobs that shoot (0.1.9): a fixed list by AI class (only Lethal Anomalies' Spark Tower), fled like a turret.
    /// - Turrets: a live turret is a threat when the drone is within its 30 m reach, in a clear line from it, and either
    ///   inside its sweep (its turning range, plus a margin) or the turret is charging, firing or berserk. The swarm runs from
    ///   it with the same flee as from a monster (SwarmFlee).</summary>
    public partial class ViroxDroneMechanic
    {
        internal const float MineClear = 1.6f, MineStop = 0.9f, TurretReach = 30f, TurretMargin = 15f;
        static readonly List<Landmine> mines = new List<Landmine>();
        static readonly List<Turret> turrets = new List<Turret>();
        static float hazardsAt = -10f;
        static readonly HashSet<string> loggedHazard = new HashSet<string>();

        Vector3 detourTo; Landmine detourMine; float detourUntil;
        internal bool Detouring => detourMine != null && Time.time < detourUntil;
        static readonly NavMeshPath minePath = new NavMeshPath();

        /// <summary>The live mines and turrets on the map, looked up at most every 3 s (tests call it with force).</summary>
        internal static void FindHazards(bool force = false)
        {
            if (!force && Time.time - hazardsAt < 3f) return;
            hazardsAt = Time.time;
            mines.Clear(); turrets.Clear();
            mines.AddRange(Object.FindObjectsOfType<Landmine>());
            turrets.AddRange(Object.FindObjectsOfType<Turret>());
        }

        static bool Live(Landmine m) => m != null && !m.hasExploded && m.mineActivated && m.gameObject.activeInHierarchy;

        static void LogHazard(string key, string line) { if (loggedHazard.Add(key)) Plugin.Log.LogInfo(line); }

        /// <summary>Calm: walking about, following, or going to a body; not running, chasing a player or fighting.</summary>
        bool Calm => !fleeing && !hunting && fightTarget == null && Monster.currentBehaviourStateIndex != FleeState
            && Monster.currentBehaviourStateIndex != ChaseState;

        // ---------------- landmines ----------------
        /// <summary>Owner, after each decision: keeps a calm drone's path clear of live mines. Returns whether the drone's
        /// movement was taken over (the decision's own answer, or true when a detour or a stop was set).</summary>
        bool AvoidMines(bool took)
        {
            if (!Plugin.AvoidMines.Value || Monster.isEnemyDead || !Calm || Monster.agent == null) { detourMine = null; return took; }
            FindHazards();
            if (mines.Count == 0) { detourMine = null; return took; }
            var me = Monster.transform.position;
            if (Detouring)
            {
                if (Live(detourMine) && Flat(me - detourTo).magnitude > 0.8f) { Monster.SetDestinationToPosition(detourTo); return true; }
                detourMine = null;   // reached it (or the mine is gone): look at the rest of the way again
            }
            var goal = Monster.destination;
            if (!NavMesh.CalculatePath(me, goal, NavMesh.AllAreas, minePath) || minePath.corners.Length < 2) return took;
            var hit = FirstMine(minePath.corners, out var dir);
            if (hit == null) return took;
            LogHazard("mine", $"Virox Drones walk around landmines (a calm drone's path came within {MineClear} m of one)");
            if (PickDetour(me, hit, dir, out var at))
            {
                detourMine = hit; detourTo = at; detourUntil = Time.time + 8f;
                Monster.SetDestinationToPosition(at);
                return true;
            }
            // no way round on this floor: give up that goal rather than walk over the mine
            LogHazard("mine-blocked", "Virox Drones: a landmine blocks the only way to a goal; the drone picks another");
            if (goalCode >= 0) { unreachable.Add(goalCode); Release(); }
            door = null;
            Monster.SetDestinationToPosition(me);
            if (Monster.currentSearch != null && Monster.currentSearch.inProgress) Monster.StopSearch(Monster.currentSearch, true);
            Monster.StartSearch(me + Random.insideUnitSphere * 0.1f);
            return true;
        }

        static Vector3 Flat(Vector3 v) { v.y = 0f; return v; }

        /// <summary>The first live mine (along the way) within MineClear of a path segment, and that segment's direction.</summary>
        static Landmine FirstMine(Vector3[] corners, out Vector3 dir)
        {
            dir = Vector3.forward;
            for (int i = 1; i < corners.Length; i++)
            {
                Vector3 a = corners[i - 1], b = corners[i];
                Landmine best = null; float bestT = float.MaxValue;
                foreach (var m in mines)
                {
                    if (!Live(m)) continue;
                    var p = m.transform.position;
                    if (p.y < Mathf.Min(a.y, b.y) - 2f || p.y > Mathf.Max(a.y, b.y) + 2f) continue;
                    var ab = Flat(b - a); float len2 = ab.sqrMagnitude;
                    float t = len2 < 1e-4f ? 0f : Mathf.Clamp01(Vector3.Dot(Flat(p - a), ab) / len2);
                    if (Flat(a + (b - a) * t - p).magnitude < MineClear && t < bestT) { bestT = t; best = m; }
                }
                if (best != null) { var d = Flat(b - a); dir = d.sqrMagnitude > 1e-4f ? d.normalized : Vector3.forward; return best; }
            }
            return null;
        }

        /// <summary>A walkable point beside the mine (past it first, then level with it, either side) that the drone can reach
        /// without passing any live mine.</summary>
        static bool PickDetour(Vector3 me, Landmine mine, Vector3 dir, out Vector3 at)
        {
            at = me;
            var p = mine.transform.position;
            var side = Vector3.Cross(Vector3.up, dir);
            if (Vector3.Dot(side, Flat(me - p)) < 0f) side = -side;   // the side the drone is already on first
            float off = MineClear + 0.8f;
            foreach (float s in new[] { 1f, -1f })
                foreach (float ahead in new[] { off, 0f, off * 1.6f })
                {
                    var want = p + side * s * off + dir * ahead;
                    if (!NavMesh.SamplePosition(want, out var nh, 0.7f, NavMesh.AllAreas)) continue;
                    if (Mathf.Abs(nh.position.y - p.y) > 1.5f || Flat(nh.position - p).magnitude < MineClear + 0.2f) continue;
                    if (!NavMesh.CalculatePath(me, nh.position, NavMesh.AllAreas, minePath) || minePath.status != NavMeshPathStatus.PathComplete) continue;
                    if (FirstMine(minePath.corners, out _) != null) continue;
                    at = nh.position; return true;
                }
            return false;
        }

        /// <summary>Owner, every frame: holds the detour point, and stops a calm drone about to step on a live mine.</summary>
        void GuardMines()
        {
            if (!Monster.IsOwner || Monster.isEnemyDead || !Plugin.AvoidMines.Value || !Calm) return;
            if (Detouring) Monster.destination = detourTo;
            var agent = Monster.agent;
            if (agent == null || mines.Count == 0) return;
            var me = Monster.transform.position; var v = Flat(agent.velocity);
            if (v.sqrMagnitude < 0.01f) return;
            foreach (var m in mines)
            {
                if (!Live(m)) continue;
                var to = Flat(m.transform.position - me);
                if (Mathf.Abs(m.transform.position.y - me.y) > 2f || to.magnitude > MineStop + v.magnitude * 0.25f) continue;
                if (Vector3.Dot(to, v) <= 0f) continue;   // moving away from it
                agent.velocity = Vector3.zero;
                if (!Detouring && PickDetour(me, m, v.normalized, out var at)) { detourMine = m; detourTo = at; detourUntil = Time.time + 8f; Monster.destination = at; }
                LogHazard("mine-stop", "Virox Drones: a calm drone stopped short of a landmine");
                return;
            }
        }

        // ---------------- trap mobs that shoot (0.1.9) ----------------
        // Her answer 2026-12-20: drones flee modded traps that attack from a distance, the same way as turrets. A fixed list
        // by AI class, read in each mod's code: of the trap mobs (Extermination Crew's list and the pack's mods) only Lethal
        // Anomalies' Spark Tower strikes from afar (lightning at anyone within its Effective Range, 30 m by default, in a clear
        // line from its eye). Still ignored: the Vile Vending Machine (grabs only who comes up to it), the Tour Bus (a bomb set
        // off by touch), Don't Touch Me (a button), the Doctor's brain (sends its corpses, never attacks), the growths.
        // The range is read from the mob itself (its field, by reflection), else 30 m.
        static readonly Dictionary<string, string> rangedTrapRange = new Dictionary<string, string> { { "SparkTowerAI", "effectiveRange" } };
        static readonly Dictionary<System.Type, System.Reflection.FieldInfo> rangeField = new Dictionary<System.Type, System.Reflection.FieldInfo>();

        internal static bool RangedTrap(EnemyAI t) => t != null && rangedTrapRange.ContainsKey(t.GetType().Name);

        static float RangeOf(EnemyAI t)
        {
            var type = t.GetType();
            if (!rangeField.TryGetValue(type, out var f))
                rangeField[type] = f = rangedTrapRange.TryGetValue(type.Name, out var name) ? HarmonyLib.AccessTools.Field(type, name) : null;
            try { if (f?.GetValue(t) is float r && r > 0f) return Mathf.Min(r, 120f); } catch { }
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
