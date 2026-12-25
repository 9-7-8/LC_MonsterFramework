using HarmonyLib;
using UnityEngine;

namespace MonsterFramework
{
    /// <summary>How a flier (<see cref="MonsterSpec.Flies"/>) moves: straight through the air, no navigation mesh. Its owner
    /// steers it toward <see cref="Target"/> at <see cref="WantSpeed"/>, turning at the spec's TurnRate, keeping
    /// <see cref="Clearance"/> above the ground and climbing over anything in its way; the game sends the position to the other
    /// computers (five times a second, smoothed there). Its mechanic says where to go (<see cref="FlyTo"/>). Stunned, it sinks
    /// slowly; dead, it falls to the ground on every computer. <see cref="Motion"/> pitches and banks the model from how it
    /// moves, so only the position and heading cross the network.</summary>
    public class Flight : MonoBehaviour
    {
        MonsterAI ai;
        Vector3 vel;
        float fallSpeed; bool landed;

        /// <summary>Where it's flying to (owner).</summary>
        public Vector3 Target { get; private set; }
        /// <summary>How fast it wants to go there, in metres a second (owner). It slows down as it arrives.</summary>
        public float WantSpeed { get; set; }
        /// <summary>The least room it keeps under itself, in metres (owner). Lower it for a dive at something on the ground.</summary>
        public float Clearance { get; set; }
        /// <summary>How fast it speeds up and slows down, in metres a second each second.</summary>
        public float Acceleration { get; set; } = 14f;
        /// <summary>The self-test holds a flier still in the air for its portrait (owner): it neither moves nor sinks.</summary>
#pragma warning disable CS0649   // only the Debug self-test sets it: a Release build never does
        internal bool Held;
#pragma warning restore CS0649
        /// <summary>Its velocity (owner; zero elsewhere: see Motion for what others see).</summary>
        public Vector3 Velocity => vel;

        static int Mask => StartOfRound.Instance != null ? StartOfRound.Instance.collidersAndRoomMaskAndDefault : ~0;

        internal void Init(MonsterAI m)
        {
            ai = m;
            Clearance = m.Type?.Spec.FlightClearance ?? 3f;
            Target = transform.position;
        }

        /// <summary>Owner: fly toward a point at this speed.</summary>
        public void FlyTo(Vector3 point, float speed) { Target = point; WantSpeed = Mathf.Max(0f, speed); }

        /// <summary>Owner: slow down and hang where it is.</summary>
        public void Hover() { Target = transform.position; WantSpeed = 0f; }

        /// <summary>Puts it somewhere at once. Call it on every computer (from a mechanic message) so nobody sees it streak
        /// across the map.</summary>
        public void Place(Vector3 at)
        {
            transform.position = at;
            ai.serverPosition = at;
            vel = Vector3.zero;
            Target = at;
            ai.Motion?.Teleported();
        }

        /// <summary>The height of the ground (or anything solid) under a point, or negative infinity over a drop with nothing below.</summary>
        public static float GroundBelow(Vector3 at, float reach = 300f)
        {
            return Physics.Raycast(at + Vector3.up * 0.5f, Vector3.down, out var hit, reach, Mask, QueryTriggerInteraction.Ignore) ? hit.point.y : float.NegativeInfinity;
        }

        /// <summary>How high it is above whatever is under it (a big number over a drop).</summary>
        public float Altitude { get { float g = GroundBelow(transform.position); return float.IsNegativeInfinity(g) ? 999f : transform.position.y - g; } }

        void Update()
        {
            if (ai == null) return;
            float dt = Time.deltaTime;
            if (dt <= 0f) return;
            if (ai.isEnemyDead) { Fall(dt); return; }
            if (!ai.IsOwner || ai.inSpecialAnimation) { vel = Vector3.zero; return; }
            if (Held) { vel = Vector3.zero; return; }

            var pos = transform.position;
            Vector3 desired;
            if (ai.stunNormalizedTimer > 0f) desired = Vector3.down * 1.5f;   // stunned: hangs, sinking slowly
            else
            {
                var to = Target - pos; float d = to.magnitude;
                float sp = Mathf.Min(WantSpeed * ai.SpeedBoost * (ai.Type?.Speed?.Value ?? 1f), d * 1.5f + 0.5f);
                desired = d > 0.05f ? to / d * sp : Vector3.zero;
            }
            // something ahead: climb over it
            float fwd = vel.magnitude;
            if (fwd > 0.5f && Physics.SphereCast(pos, 0.6f, vel / fwd, out _, fwd * 0.8f + 2f, Mask, QueryTriggerInteraction.Ignore))
                desired.y = Mathf.Max(desired.y, Mathf.Max(3f, fwd));
            // the ground, here and a little ahead: keep Clearance above it
            float ground = Mathf.Max(GroundBelow(pos), GroundBelow(pos + new Vector3(vel.x, 0f, vel.z) * 0.6f));
            if (!float.IsNegativeInfinity(ground))
            {
                float floor = ground + Clearance;
                if (pos.y < floor + 0.5f) desired.y = Mathf.Max(desired.y, (floor - pos.y) * 3f + 1f);
            }
            float turn = (ai.Type?.Spec.TurnRate ?? 120f) * Mathf.Deg2Rad * dt;
            vel = vel.sqrMagnitude < 0.04f ? Vector3.MoveTowards(vel, desired, Acceleration * dt) : Vector3.RotateTowards(vel, desired, turn, Acceleration * dt);
            pos += vel * dt;
            transform.position = pos;
            // heading follows the way it flies (the game sends the heading to the others)
            var flat = new Vector3(vel.x, 0f, vel.z);
            if (flat.sqrMagnitude > 0.25f)
            {
                float want = Quaternion.LookRotation(flat).eulerAngles.y;
                transform.rotation = Quaternion.Euler(0f, Mathf.MoveTowardsAngle(transform.eulerAngles.y, want, (ai.Type?.Spec.TurnRate ?? 120f) * 1.5f * dt), 0f);
            }
        }

        /// <summary>Every computer: a dead flier drops to the ground and stays there.</summary>
        void Fall(float dt)
        {
            if (landed) return;
            var pos = transform.position;
            fallSpeed = Mathf.Min(fallSpeed + 18f * dt, 30f);
            pos.y -= fallSpeed * dt;
            float ground = GroundBelow(pos + Vector3.up * (fallSpeed * dt + 1f));
            if (!float.IsNegativeInfinity(ground) && pos.y <= ground) { pos.y = ground; landed = true; }
            else if (float.IsNegativeInfinity(ground) && fallSpeed >= 30f && pos.y < -150f) landed = true;   // over the void: stop somewhere
            transform.position = pos;
            ai.serverPosition = pos;   // the game moves the others' copy toward this
        }

        // ---------------- keeping the agent off ----------------
        /// <summary>The game switches an owner's navigation agent on every frame (EnemyAI.SetClientCalculatingAI); a flier
        /// is far from the navigation mesh, so that would log an error every frame. For fliers only the flag is set.</summary>
        internal static void Patch(Harmony h)
        {
            var m = AccessTools.Method(typeof(EnemyAI), "SetClientCalculatingAI");
            if (m == null) { Plugin.Log.LogWarning("EnemyAI.SetClientCalculatingAI wasn't found: fliers may log navigation errors"); return; }
            h.Patch(m, prefix: new HarmonyMethod(typeof(Flight), nameof(KeepAgentOff)));
        }

        // EnemyAI.SetClientCalculatingAI: see Patch above.
        static bool KeepAgentOff(EnemyAI __instance, bool enable)
        {
            if (!(__instance is MonsterAI m) || m.Type == null || !m.Type.Spec.Flies) return true;
            __instance.isClientCalculatingAI = enable;
            if (__instance.agent != null && __instance.agent.enabled) __instance.agent.enabled = false;
            return false;
        }
    }
}
