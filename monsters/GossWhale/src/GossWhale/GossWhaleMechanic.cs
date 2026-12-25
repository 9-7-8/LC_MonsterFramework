using System.Collections;
using System.Collections.Generic;
using System.Linq;
using GameNetcodeStuff;
using MonsterFramework;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;

namespace GossWhale
{
    /// <summary>The Goss Whale's own behaviour (the spec, Dec 11).
    /// - Flies: the monster itself walks the outside navigation mesh (so it follows the ground and the game can move it); the
    ///   whale's body, hit box, eye and voice float CruiseHeight above that, drifting a little. Every computer works out the
    ///   height itself from the whale's mode, which the owner sends with SendToAll.
    /// - Calm: roams with the framework's search, slowly, and sings (idle sounds). Every RestEveryMin..Max seconds it stops,
    ///   sinks to the ground, lies there RestTimeMin..Max seconds, then rises and swims on.
    /// - Angry (HuntStyle.Neutral): whatever hurt it. A player: the framework's chase (slow), and the whale comes down at them
    ///   once it's within DiveDistance; its touch hurts only that player (OnHitPlayer). A monster (an Old Bird whose blast
    ///   caught it): it steers itself there and strikes it every AttackCooldown. It calms down GrudgeSeconds after it last saw
    ///   the player, or after the monster last hurt it.
    /// - Blasts: see Patches. A blast is blamed on the Old Bird whose missile it was, else the nearest player within BlameRadius
    ///   of it, else the nearest Old Bird within 60 m, else nobody (it doesn't get angry).
    /// - Looks: sized in game to ShipLengths of the ship (1 = as long as the ship); it only comes down to rest where its body has room; markings and glow organ cycle through the colours (faster and pulsing
    ///   while angry), with one soft light; body and flukes wave as it swims; falls out of the sky when it dies.</summary>
    public class GossWhaleMechanic : MonsterMechanic
    {
        // modes, sent by the owner
        const int Cruise = 0, Resting = 1, Rising = 2, Angry = 3;
        const int MsgMode = 1, MsgGrudgePlayer = 2, MsgGrudgeMonster = 3, MsgClimb = 4;

        internal static readonly List<GossWhaleMechanic> Alive = new List<GossWhaleMechanic>();

        int mode = Cruise;
        float lift, phase, scale = 1f;
        Transform model, collision, scan, eye, voice;
        Vector3 modelRest, collisionRest, scanRest, eyeRest, voiceRest; Quaternion modelRot;
        BoxCollider box;

        // owner state
        float nextRestAt, restUntil, monsterGrudgeUntil, nextMonsterHit, caughtAt;
        EnemyAI grudgeMonster, caughtFrom;
        string sentGrudge = "";

        // every computer: who it's angry at (for its height, its head and whose touch hurts)
        int grudgePlayerId = -1; EnemyAI grudgeMonsterSeen;

        // glow
        readonly List<(Renderer r, int i, Color baseGlow)> glowing = new List<(Renderer, int, Color)>();
        MaterialPropertyBlock block;
        HDAdditionalLightData lightData; Light light;
        // swimming

        static float shipLength = -1f;

        // for the self-test
        internal int Mode => mode;
        internal float Lift => lift;
        internal float Length => Mathf.Max(Monster.Type?.Size.x ?? 0f, Monster.Type?.Size.z ?? 0f) * scale;
        internal int GrudgePlayerId => grudgePlayerId;
        internal EnemyAI GrudgeMonster => grudgeMonster;
        internal int GlowingMaterials => glowing.Count;
        internal void BlameForTest(Vector3 at, float damageRange, int nonLethalDamage) => Blame(at, damageRange, nonLethalDamage);
        internal int SwimBones => swimBones.Count;
        internal Color GlowNow => glowing.Count > 0 && glowing[0].r != null ? CurrentGlow(glowing[0]) : Color.black;
        Color CurrentGlow((Renderer r, int i, Color baseGlow) g) { g.r.GetPropertyBlock(block, g.i); return block.GetColor("_EmissiveColor"); }

        // ---------------- spawn ----------------
        /// <inheritdoc/>
        public override void OnSpawn()
        {
            var root = Monster.transform;
            var visual = root.Find("Visual");
            model = visual != null ? visual.Find("Model") : null;
            collision = root.Find("Collision"); scan = root.Find("ScanNode"); eye = root.Find("Eye"); voice = root.Find("Voice");
            box = collision != null ? collision.GetComponent<BoxCollider>() : null;
            phase = (Monster.NetworkObjectId % 1000) * 0.37f;
            SizeToShip();
            if (model != null) { modelRest = model.localPosition; modelRot = model.localRotation; }
            if (collision != null) collisionRest = collision.localPosition;
            if (scan != null) scanRest = scan.localPosition;
            if (eye != null) eyeRest = eye.localPosition;
            if (voice != null) voiceRest = voice.localPosition;
            lift = Plugin.CruiseHeight.Value;        // it appears already up in the sky
            SetUpGlow();
            SetUpSwim();
            if (!Alive.Contains(this)) Alive.Add(this);
            if (Monster.IsOwner) nextRestAt = Time.time + Random.Range(Plugin.RestEveryMin.Value, Mathf.Max(Plugin.RestEveryMin.Value, Plugin.RestEveryMax.Value));
        }

        /// <summary>Scales the model, hit box, scan box and eye so the whale is LengthVsShip of the ship's length (every computer
        /// does the same sum, so it's the same size everywhere).</summary>
        void SizeToShip()
        {
            var size = Monster.Type?.Size ?? Vector3.zero;
            float len = Mathf.Max(size.x, size.z);
            if (len < 0.01f || model == null) return;
            float want = Plugin.LengthMetres.Value;
            if (want <= 0f) want = ShipLength() * Plugin.LengthVsShip.Value;
            scale = Mathf.Clamp(want / len, 0.05f, 100f);
            model.localScale *= scale;
            model.localPosition *= scale;
            if (box != null) { box.size *= scale; box.center *= scale; }
            if (scan != null)
            {
                scan.localPosition *= scale;
                var sc = scan.GetComponent<BoxCollider>(); if (sc != null) sc.size = Vector3.one * Mathf.Max(1f, 0.5f * Mathf.Min(size.x, size.y) * scale);
                var node = scan.GetComponent<ScanNodeProperties>(); if (node != null) node.maxRange = 90;   // it's huge and high up
            }
            if (eye != null) eye.localPosition *= scale;
            Plugin.Log.LogInfo($"Goss Whale: ship {ShipLength():0.0} m long, whale {len * scale:0.0} m long (model {len:0.00} × {scale:0.00}), {size.y * scale:0.0} m tall");
        }

        /// <summary>The ship's length in metres: the long side of the game's own ship box (StartOfRound.shipBounds, 23.8 m in
        /// v81), else of everything drawn on the ship (not what's stored in it, nor the hidden trigger boxes such as
        /// FallOffShip, 79.6 m, which made the first build's whale 40 m long). Measured once; 15 m if it can't be (logged).</summary>
        static float ShipLength()
        {
            if (shipLength > 0f) return shipLength;
            var sor = StartOfRound.Instance;
            if (sor != null && sor.shipBounds != null) { var s = sor.shipBounds.bounds.size; float l = Mathf.Max(s.x, s.z); if (l > 5f && l < 60f) return shipLength = l; }
            var ship = sor != null ? sor.elevatorTransform : null;
            if (ship != null)
            {
                bool any = false; var b = new Bounds();
                foreach (var r in ship.GetComponentsInChildren<MeshRenderer>(true))
                {
                    if (!r.enabled || r.GetComponent<Collider>() is Collider c && c.isTrigger) continue;
                    if (r.GetComponentInParent<GrabbableObject>() != null || r.GetComponentInParent<PlaceableShipObject>() != null) continue;
                    if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds);
                }
                if (any) shipLength = Mathf.Max(b.size.x, b.size.z);
            }
            if (shipLength <= 1f) { shipLength = 15f; Plugin.Log.LogWarning("Goss Whale: couldn't measure the ship, so it's taken as 15 m long; set Size/LengthMetres"); }
            return shipLength;
        }

        // ---------------- every frame, every computer ----------------
        /// <inheritdoc/>
        public override void OnUpdate()
        {
            float dt = Time.deltaTime;
            float want = WantLift(out float speed);
            lift = Mathf.MoveTowards(lift, want, speed * dt);
            ApplyLift(lift, dt, want);
            UpdateGlow();
            UpdateSwim();
        }

        /// <summary>How high it wants to be, and how fast it gets there: the height below, raised to the owner's climb over
        /// whatever is in its way while angry (Steer).</summary>
        float WantLift(out float speed)
        {
            float want = BaseLift(out speed);
            if (mode == Angry && climbSeen > want) { want = climbSeen; speed = Mathf.Max(speed, Plugin.DiveSpeed.Value + 1f); }
            return want;
        }

        float BaseLift(out float speed)
        {
            speed = Plugin.ClimbSpeed.Value;
            // the network's shared clock (as the glow), so every computer has it at the same height (Time.time put a joiner's 2.8 m off)
            float now = NetworkManager.Singleton != null ? (float)NetworkManager.Singleton.ServerTime.Time : Time.time;
            float cruise = Plugin.CruiseHeight.Value + Mathf.Sin(now * 0.11f + phase) * Plugin.HeightDrift.Value;
            if (mode == Resting) return 0f;
            if (mode != Angry) return cruise;
            Vector3? at = null;
            if (grudgePlayerId >= 0)
            {
                var p = Player(grudgePlayerId);
                if (p != null && !p.isPlayerDead) at = p.transform.position;
            }
            else if (grudgeMonsterSeen != null && !grudgeMonsterSeen.isEnemyDead) at = grudgeMonsterSeen.transform.position;
            if (!at.HasValue) return cruise;
            speed = Plugin.DiveSpeed.Value;
            var me = Monster.transform.position;
            float side = Vector2.Distance(new Vector2(me.x, me.z), new Vector2(at.Value.x, at.Value.z));
            // its belly reaches the target's feet when it's on top of it (the hit box then overlaps the target)
            float low = Mathf.Clamp(at.Value.y - me.y - 0.4f, 0f, cruise);
            float k = Mathf.InverseLerp(Plugin.DiveDistance.Value, Plugin.DiveDistance.Value * 0.35f, side);
            return Mathf.Lerp(cruise, low, k);
        }

        float pitch;
        void ApplyLift(float h, float dt, float want)
        {
            var up = Vector3.up * h;
            // nose up as it rises, down as it sinks
            float climbing = Mathf.Clamp(want - h, -3f, 3f);
            pitch = Mathf.Lerp(pitch, -climbing * 4f, 2f * dt);
            if (model != null) { model.localPosition = modelRest + up + modelRot * Vector3.forward * surge; model.localRotation = Quaternion.Euler(pitch, 0f, 0f) * modelRot; }
            if (collision != null) collision.localPosition = collisionRest + up;
            if (scan != null) scan.localPosition = scanRest + up;
            if (eye != null) eye.localPosition = eyeRest + up;
            if (voice != null) voice.localPosition = voiceRest + up;
        }

        // ---------------- owner: decisions, five times a second ----------------
        /// <inheritdoc/>
        public override bool OnOwnerInterval()
        {
            var m = Monster;
            if (m.isEnemyDead) return false;
            bool chasingPlayer = m.currentBehaviourStateIndex == 1 && m.Target != null;
            if (chasingPlayer)
            {
                grudgeMonster = null;
                m.SpeedBoost = 1f;
                SendGrudge("p" + m.Target.playerClientId, MsgGrudgePlayer, (int)m.Target.playerClientId);
                SetMode(Angry);
                Steer(m.Target.transform.position);
                return false;   // the framework's chase moves it (Steer may send it round a rock first)
            }
            if (grudgeMonster != null)
            {
                if (grudgeMonster.isEnemyDead || Time.time > monsterGrudgeUntil || Vector3.Distance(grudgeMonster.transform.position, m.transform.position) > 90f) { CalmDown(); return false; }
                m.SpeedBoost = 1f;
                SendGrudge("m" + grudgeMonster.NetworkObjectId, MsgGrudgeMonster, (int)grudgeMonster.NetworkObjectId);
                SetMode(Angry);
                if (m.currentSearch.inProgress) m.StopSearch(m.currentSearch);
                m.SetDestinationToPosition(grudgeMonster.transform.position, checkForPath: false);
                Steer(grudgeMonster.transform.position);
                StrikeMonster();
                return true;
            }
            if (mode == Angry) CalmDown();
            // calm: cruise, rest now and then
            if (mode == Cruise && Time.time >= nextRestAt && !RoomToRest()) nextRestAt = Time.time + 6f;   // no room here: swim on, try again soon
            if (mode == Cruise && Time.time >= nextRestAt) { SetMode(Resting); restUntil = Time.time + Plugin.CruiseHeight.Value / Mathf.Max(0.2f, Plugin.ClimbSpeed.Value) + Random.Range(Plugin.RestTimeMin.Value, Mathf.Max(Plugin.RestTimeMin.Value, Plugin.RestTimeMax.Value)); }
            if (mode == Resting && Time.time >= restUntil) SetMode(Rising);
            if (mode == Rising && lift >= Plugin.CruiseHeight.Value - Plugin.HeightDrift.Value - 0.5f) { SetMode(Cruise); nextRestAt = Time.time + Random.Range(Plugin.RestEveryMin.Value, Mathf.Max(Plugin.RestEveryMin.Value, Plugin.RestEveryMax.Value)); }
            m.SpeedBoost = mode == Resting ? 0f : mode == Rising ? 0.4f : 1f;
            return false;
        }

        internal int RoomChecks, RoomRefused;

        /// <summary>Owner: whether its body fits on the ground right here: the hit box (the body's size) brought down to the
        /// ground, raised a little and trimmed a little so the ground under it and small bumps don't count, must touch nothing
        /// solid (the ship, buildings, rocks, trees, steep ground). At ship size the body is about 24 m long and 6.6 m tall, and
        /// it lay inside the ship or a hillside before.</summary>
        bool RoomToRest()
        {
            RoomChecks++;
            if (box == null || collision == null) return true;
            try
            {
                var sor = StartOfRound.Instance;
                int mask = sor != null ? sor.collidersAndRoomMaskAndDefault : Physics.DefaultRaycastLayers;
                var root = Monster.transform;
                var localCentre = collisionRest + box.center;
                var half = Vector3.Scale(box.size, collision.lossyScale) * 0.5f;
                half = new Vector3(half.x * 0.9f, Mathf.Max(0.1f, half.y - 0.6f), half.z * 0.9f);
                var centre = root.TransformPoint(localCentre) + Vector3.up * 0.6f;
                bool free = !Physics.CheckBox(centre, half, collision.rotation, mask, QueryTriggerInteraction.Ignore);
                if (!free) { RoomRefused++; if (RoomRefused <= 3 || RoomRefused % 20 == 0) Plugin.Log.LogInfo($"Goss Whale: no room to rest here (refused {RoomRefused} times), swimming on"); }
                return free;
            }
            catch (System.Exception x) { Plugin.Log.LogWarning("Goss Whale: room check failed, resting anyway: " + x.Message); return true; }
        }

        void CalmDown()
        {
            ResetSteer();
            grudgeMonster = null;
            SendGrudge("", MsgGrudgePlayer, -1);
            SetMode(Cruise);
            Monster.SpeedBoost = 1f;
            if (!Monster.currentSearch.inProgress) Monster.StartSearch(Monster.transform.position);
            nextRestAt = Time.time + Random.Range(Plugin.RestEveryMin.Value, Mathf.Max(Plugin.RestEveryMin.Value, Plugin.RestEveryMax.Value));
        }

        /// <summary>Owner: strikes the monster it's angry at when that monster is within MonsterReach of its body.</summary>
        void StrikeMonster()
        {
            if (grudgeMonster == null || box == null || Time.time < nextMonsterHit) return;
            var at = grudgeMonster.transform.position + Vector3.up * 1f;
            if (Vector3.Distance(box.ClosestPoint(at), at) > Plugin.MonsterReach.Value) return;
            nextMonsterHit = Time.time + (Monster.Type?.Spec.AttackCooldown ?? 3f);
            Monster.PlaySound(MonsterSounds.Attack);
            if (Plugin.HitsOnMonsters.Value > 0 && grudgeMonster.enemyType != null && grudgeMonster.enemyType.canDie)
                grudgeMonster.HitEnemyOnLocalClient(Plugin.HitsOnMonsters.Value, (grudgeMonster.transform.position - Monster.transform.position).normalized, null, false, -1);
        }

        // ---------------- owner, while angry: getting round rocks ----------------
        // Filmed 2026-12-19: chasing a player, it pushed its head into a rock and stayed there 6+ s. The monster itself walks
        // the ground's navigation mesh with a small radius, so its 24 m body, floating above, isn't kept out of rocks, cliffs
        // or buildings. Five times a second (with the owner's decisions) one box the size of its body's cross-section is swept
        // forward from its middle to a little past its snout; when it hits something, it climbs over it if it can (the height
        // goes to everyone as MsgClimb) or else goes round it (left or right, two angles each side, the side the target is on
        // first). A stuck check every 2 s catches what the casts miss: hardly moved and no closer to its target while not yet
        // on top of it means it climbs 6 m and goes round. At most 5 casts in one decision, only while angry.
        const float ClimbMargin = 1.5f, ClimbHold = 4f, DetourTime = 3f, StuckEvery = 2f;
        static readonly float[] Fans = { 40f, 75f };
        static readonly Collider[] overlapHits = new Collider[8];
        int climbSent, climbSeen;
        float climbUntil, detourUntil, lastBlockedAt = -99f, nextStuckCheck, stuckLastDist;
        // a climb is held at most MaxClimb seconds, then none for ClimbRest; near the target with a clear line it dives
        const float MaxClimb = 8f, ClimbRest = 3f;
        float climbStarted = -1f, noClimbUntil;
        bool loggedDive;
        Vector3 detourTo, stuckLastPos;
        bool stuckArmed, loggedBlock, loggedStuck;
        Collider lastBlocker;

        // for the self-test
        internal int AvoidEvents;
        internal float ClimbTarget => climbSeen;
        internal bool Detouring => Time.time < detourUntil;

        void Steer(Vector3 target)
        {
            var m = Monster;
            if (box == null || collision == null || m.agent == null) return;
            float now = Time.time;
            var sor = StartOfRound.Instance;
            int mask = sor != null ? sor.collidersAndRoomMaskAndDefault : Physics.DefaultRaycastLayers;
            var me = m.transform.position;
            var toTarget = Vector3.ProjectOnPlane(target - me, Vector3.up);
            float side = toTarget.magnitude;
            var fwd = Vector3.ProjectOnPlane(m.transform.forward, Vector3.up);
            if (fwd.sqrMagnitude < 0.01f) fwd = toTarget;
            if (fwd.sqrMagnitude < 0.01f) return;
            fwd.Normalize();
            float climbLimit = Plugin.CruiseHeight.Value + 12f;

            // close enough to dive, and nothing solid on the straight line from its head to the target: let any climb
            // go and dive, even if its body brushes a tree on the way down (a 24 m body among trees never "fits" otherwise)
            if (side <= Plugin.DiveDistance.Value)
            {
                var headPos = collision.TransformPoint(box.center) + fwd * (Mathf.Max(box.size.x * collision.lossyScale.x, box.size.z * collision.lossyScale.z) * 0.5f);
                bool clear = !Physics.Linecast(headPos, target + Vector3.up * 1f, out var lh, mask, QueryTriggerInteraction.Ignore) || Ignored(lh.collider);
                if (clear)
                {
                    if (climbSent > 0) { ReleaseClimb(now, 0f); if (!loggedDive) { loggedDive = true; Plugin.Log.LogInfo($"Goss Whale: clear line to its target {side:0} m away; dropping the climb and diving"); } }
                    detourUntil = 0f;
                    return;
                }
            }
            else loggedDive = false;
            // no climb is held more than MaxClimb seconds, whatever is in the way
            if (climbSent > 0 && climbStarted >= 0f && now - climbStarted > MaxClimb)
            {
                ReleaseClimb(now, ClimbRest);
                Plugin.Log.LogInfo($"Goss Whale: climbed for {MaxClimb:0} s; coming back down");
            }

            // its body: half its length, and a cross-section trimmed at the belly so the ground right under it doesn't count
            var half = Vector3.Scale(box.size, collision.lossyScale) * 0.5f;
            float halfLong = Mathf.Max(half.x, half.z);
            var cross = new Vector3(Mathf.Min(half.x, half.z) * 0.9f, Mathf.Max(0.3f, half.y - 0.5f), 0.5f);
            var centre = collision.TransformPoint(box.center) + Vector3.up * 0.5f;
            float belly0 = centre.y - 0.5f - half.y - me.y - lift;   // its belly's height above the monster's feet, less the lift
            float reach = halfLong + 2f + m.agent.speed;

            // what's ahead (the sweep), or already in its head (a sweep misses what it starts inside)
            Collider what = null; Vector3 at = Vector3.zero;
            if (Sweep(centre, fwd, cross, reach, mask, out var hit)) { what = hit.collider; at = hit.point; }
            else
            {
                var headAt = centre + fwd * (halfLong * 0.5f);
                what = Overlaps(headAt, new Vector3(cross.x, cross.y, halfLong * 0.5f), fwd, mask);
                at = headAt;
            }

            if (what != null)
            {
                lastBlockedAt = now; lastBlocker = what;
                // the top of what's in the way, straight down onto it from high above
                float topY = Physics.Raycast(new Vector3(at.x, Mathf.Max(at.y, centre.y) + 60f, at.z), Vector3.down, out var top, 200f, mask, QueryTriggerInteraction.Ignore)
                    ? top.point.y : what.bounds.max.y;
                float needed = topY + ClimbMargin - me.y - belly0;
                if (needed <= climbLimit && needed > lift + 0.3f)
                {
                    SetClimb(needed);
                    AvoidEvents++;
                    if (!loggedBlock) { loggedBlock = true; Plugin.Log.LogInfo($"Goss Whale: blocked by {Name(what)} while chasing; climbing {needed - lift:0} m"); }
                }
                else if (now >= detourUntil)
                {
                    string way = GoRound(centre, fwd, toTarget, cross, reach, halfLong, mask, me);
                    if (way == null) { way = "right"; SetClimb(climbLimit); }
                    AvoidEvents++;
                    if (!loggedBlock) { loggedBlock = true; Plugin.Log.LogInfo($"Goss Whale: blocked by {Name(what)} while chasing; going round {way}"); }
                }
                else SetClimb(lift);   // keeps its height while it goes round
            }

            // stuck: hardly moved and no closer in StuckEvery seconds, while not yet over its target
            if (now >= nextStuckCheck)
            {
                bool stuck = stuckArmed && side > Plugin.DiveDistance.Value * 0.35f && m.agent.speed > 0.5f
                    && Vector3.Distance(me, stuckLastPos) < 1.5f && stuckLastDist - side < 1f;
                float moved = Vector3.Distance(me, stuckLastPos);
                stuckArmed = true; stuckLastPos = me; stuckLastDist = side; nextStuckCheck = now + StuckEvery;
                if (stuck)
                {
                    lastBlockedAt = now;
                    float up = Mathf.Min(lift + 6f, climbLimit);
                    SetClimb(up);
                    string way = GoRound(centre, fwd, toTarget, cross, reach, halfLong, mask, me) ?? ForceRound(fwd, toTarget, halfLong, me);
                    AvoidEvents++;
                    if (!loggedStuck) { loggedStuck = true; Plugin.Log.LogInfo($"Goss Whale: blocked by {(lastBlocker != null ? Name(lastBlocker) : "nothing it can see")} while chasing (stuck: {moved:0.0} m in {StuckEvery:0} s); climbing {up - lift:0} m and going round {way}"); }
                }
            }

            // going round: head for the detour point until it's there or the time is up (the chase takes over after)
            if (now < detourUntil)
            {
                if (Vector3.ProjectOnPlane(detourTo - me, Vector3.up).magnitude < 3f) detourUntil = 0f;
                else m.SetDestinationToPosition(detourTo, checkForPath: false);
            }

            // the climb lasts ClimbHold after the last block, and ends only once its body fits at its usual height
            if (climbSent > 0 && now >= climbUntil)
            {
                float baseLift = BaseLift(out _);
                var bodyAt = centre + Vector3.up * (baseLift - lift);
                if (Overlaps(bodyAt, new Vector3(cross.x, cross.y, halfLong * 0.9f), fwd, mask) != null) climbUntil = now + 1f;
                else ReleaseClimb(now, 0f);
            }
            // while it's still below the climb, it slows right down instead of pushing on into the rock
            if (climbSeen > 0 && lift < climbSeen - 1f) m.SpeedBoost = Mathf.Min(m.SpeedBoost, 0.35f);

            // one log line per occurrence: the next one starts after a spell with nothing in the way
            if ((loggedBlock || loggedStuck) && now - lastBlockedAt > ClimbHold + 1f && now >= detourUntil && climbSent == 0) { loggedBlock = loggedStuck = false; lastBlocker = null; }
        }

        static bool Sweep(Vector3 from, Vector3 dir, Vector3 cross, float dist, int mask, out RaycastHit hit)
            => Physics.BoxCast(from, cross, dir, out hit, Quaternion.LookRotation(dir), dist, mask, QueryTriggerInteraction.Ignore) && !Ignored(hit.collider);

        static Collider Overlaps(Vector3 at, Vector3 halfSize, Vector3 dir, int mask)
        {
            int n = Physics.OverlapBoxNonAlloc(at, halfSize, overlapHits, Quaternion.LookRotation(dir), mask, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++) if (!Ignored(overlapHits[i])) return overlapHits[i];
            return null;
        }

        /// <summary>Players and monsters aren't rocks (they're not on these layers anyway; this is in case a mod puts them there).</summary>
        static bool Ignored(Collider c) => c == null || c.GetComponentInParent<EnemyAI>() != null || c.GetComponentInParent<PlayerControllerB>() != null || IsTree(c);

        /// <summary>Trees don't block it (it brushes through them); only rock, ground and buildings do.</summary>
        static bool IsTree(Collider c)
        {
            for (var t = c.transform; t != null; t = t.parent)
            {
                var n = t.name;
                if (n.IndexOf("tree", System.StringComparison.OrdinalIgnoreCase) >= 0 || n.IndexOf("pine", System.StringComparison.OrdinalIgnoreCase) >= 0
                    || n.IndexOf("bush", System.StringComparison.OrdinalIgnoreCase) >= 0 || n.IndexOf("foliage", System.StringComparison.OrdinalIgnoreCase) >= 0) return true;
                if (t.parent == null || t.GetComponent("Terrain") != null) break;
            }
            return false;
        }

        static string Name(Collider c) => c == null ? "nothing" : c.name;

        /// <summary>Tries the fans, the target's side first; the first clear way gets a detour point on the navigation mesh.
        /// Returns "left" or "right", or null when every way is blocked.</summary>
        string GoRound(Vector3 centre, Vector3 fwd, Vector3 toTarget, Vector3 cross, float reach, float halfLong, int mask, Vector3 me)
        {
            float pref = Vector3.Cross(fwd, toTarget).y >= 0f ? 1f : -1f;   // + = the target is to its right
            foreach (float a in Fans)
                foreach (float s in new[] { pref, -pref })
                {
                    var dir = Quaternion.Euler(0f, a * s, 0f) * fwd;
                    if (Sweep(centre, dir, cross, reach, mask, out _)) continue;
                    if (!DetourTo(me + dir * (halfLong * 2f + 4f))) continue;
                    return s > 0f ? "right" : "left";
                }
            return null;
        }

        string ForceRound(Vector3 fwd, Vector3 toTarget, float halfLong, Vector3 me)
        {
            float s = Vector3.Cross(fwd, toTarget).y >= 0f ? 1f : -1f;
            DetourTo(me + Quaternion.Euler(0f, 75f * s, 0f) * fwd * (halfLong * 2f + 4f));
            return s > 0f ? "right" : "left";
        }

        bool DetourTo(Vector3 point)
        {
            if (!UnityEngine.AI.NavMesh.SamplePosition(point, out var nh, 10f, UnityEngine.AI.NavMesh.AllAreas)) return false;
            detourTo = nh.position; detourUntil = Time.time + DetourTime;
            Monster.SetDestinationToPosition(detourTo, checkForPath: false);
            return true;
        }

        /// <summary>Owner: raises the climb (never lowers it; it's let go in Steer) and holds it ClimbHold seconds.</summary>
        void SetClimb(float height)
        {
            if (Time.time < noClimbUntil) return;
            climbUntil = Mathf.Max(climbUntil, Time.time + ClimbHold);
            int v = Mathf.CeilToInt(Mathf.Clamp(height, 0f, Plugin.CruiseHeight.Value + 12f));
            if (v <= climbSent) return;
            if (climbSent == 0) climbStarted = Time.time;
            climbSent = v;
            Monster.SendToAll(MsgClimb, v);
        }

        void ReleaseClimb(float now, float rest)
        {
            if (climbSent != 0) Monster.SendToAll(MsgClimb, 0);
            climbSent = 0; climbUntil = 0f; climbStarted = -1f; noClimbUntil = now + rest;
        }

        void ResetSteer()
        {
            climbStarted = -1f; noClimbUntil = 0f; loggedDive = false;
            if (climbSent != 0) Monster.SendToAll(MsgClimb, 0);
            climbSent = 0; detourUntil = 0f; stuckArmed = false; nextStuckCheck = 0f;
            loggedBlock = loggedStuck = false; lastBlocker = null;
        }

        void SetMode(int m) { if (mode == m) return; Monster.SendToAll(MsgMode, m); }
        void SendGrudge(string key, int code, int value) { if (sentGrudge == key) return; sentGrudge = key; Monster.SendToAll(code, value); }

        /// <inheritdoc/>
        public override void OnMessage(int code, int value)
        {
            switch (code)
            {
                case MsgMode:
                    mode = value;
                    if (mode != Angry) { grudgePlayerId = -1; grudgeMonsterSeen = null; climbSeen = 0; if (!Monster.IsOwner) Monster.targetPlayer = null; }
                    break;
                case MsgClimb:
                    climbSeen = value;
                    break;
                case MsgGrudgePlayer:
                    grudgePlayerId = value; grudgeMonsterSeen = null;
                    if (!Monster.IsOwner) Monster.targetPlayer = value >= 0 ? Player(value) : null;   // its head follows them everywhere
                    break;
                case MsgGrudgeMonster:
                    grudgePlayerId = -1;
                    grudgeMonsterSeen = FindEnemy(value);
                    if (!Monster.IsOwner) Monster.targetPlayer = null;
                    break;
            }
        }

        /// <summary>On the touched player's computer: its touch hurts only the player it's angry at.</summary>
        public override bool OnHitPlayer(PlayerControllerB player, ref int damage) =>
            mode == Angry && player != null && grudgePlayerId >= 0 && (int)player.playerClientId == grudgePlayerId;

        /// <inheritdoc/>
        public override void OnHurt(int damage, PlayerControllerB by)
        {
            // a monster or blast that hurts it again keeps it angry (the blame comes from OnBlast)
            if (Monster.IsOwner && by == null && grudgeMonster != null) monsterGrudgeUntil = Time.time + Plugin.GrudgeSeconds.Value;
        }

        // ---------------- blasts and missiles (Patches) ----------------
        /// <summary>After every blast, on every computer (the game runs blasts everywhere); each whale's owner acts.</summary>
        internal static void OnBlast(Vector3 at, float damageRange, int nonLethalDamage)
        {
            for (int i = Alive.Count - 1; i >= 0; i--)
            {
                var w = Alive[i];
                if (w == null || w.Monster == null) { Alive.RemoveAt(i); continue; }
                var m = w.Monster;
                if (!m.IsOwner || m.isEnemyDead || w.box == null) continue;
                bool hurtByGame = m.LastExplosionFrame == Time.frameCount;
                if (!hurtByGame)
                {
                    var near = w.box.ClosestPoint(at);
                    if (Vector3.Distance(near, at) > Plugin.BlastReach.Value) continue;
                    // walls and the ground between the blast and the whale stop it, as they do in the game's own code
                    if (Physics.Linecast(at, near, 256, QueryTriggerInteraction.Ignore) && Vector3.Distance(near, at) > 1f) continue;
                    if (Plugin.BlastHits.Value > 0) Api.Damage(m, Plugin.BlastHits.Value, null);
                }
                if (!m.isEnemyDead) w.Blame(at, damageRange, nonLethalDamage);
            }
        }

        /// <summary>Owner: who caused a blast that hurt it, and go after them.</summary>
        void Blame(Vector3 at, float damageRange, int nonLethalDamage)
        {
            EnemyAI bird = null;
            if (caughtFrom != null && Time.time - caughtAt < 1f) bird = caughtFrom;
            // an Old Bird's missile blast (game code: SpawnExplosion(…, killRange 1, damageRange 7, nonLethal 30))
            else if (Mathf.Abs(damageRange - 7f) < 0.01f && nonLethalDamage == 30) bird = NearestOldBird(at, 120f);
            if (bird != null) { AngryAt(bird); return; }
            PlayerControllerB who = null; float best = Plugin.BlameRadius.Value;
            foreach (var p in StartOfRound.Instance.allPlayerScripts)
            {
                if (p == null || !p.isPlayerControlled || p.isPlayerDead) continue;
                float d = Vector3.Distance(p.transform.position, at);
                if (d <= best) { best = d; who = p; }
            }
            if (who != null) { grudgeMonster = null; Monster.Provoke(who); return; }
            bird = NearestOldBird(at, 60f);
            if (bird != null) AngryAt(bird);
        }

        void AngryAt(EnemyAI monster)
        {
            if (monster == null || monster == Monster) return;
            if (Monster.currentBehaviourStateIndex == 1) return;   // already after a player: it keeps on with them
            grudgeMonster = monster;
            monsterGrudgeUntil = Time.time + Plugin.GrudgeSeconds.Value;
            if (sentGrudge == "") Monster.PlaySound(MonsterSounds.Notice);
        }

        static EnemyAI NearestOldBird(Vector3 at, float within)
        {
            EnemyAI best = null; float bd = within;
            foreach (var e in RoundManager.Instance.SpawnedEnemies)
            {
                if (!(e is RadMechAI) || e.isEnemyDead) continue;
                float d = Vector3.Distance(e.transform.position, at);
                if (d < bd) { bd = d; best = e; }
            }
            return best;
        }

        /// <summary>Every computer, every physics step for each flying missile: one that's inside a whale explodes there (the
        /// host starts the explosion, as the game's own missile code does; everyone removes their copy of the missile).</summary>
        internal static void CatchMissile(RadMechMissile missile)
        {
            var pos = missile.transform.position;
            foreach (var w in Alive)
            {
                if (w == null || w.box == null || w.Monster == null || w.Monster.isEnemyDead) continue;
                if (!w.box.bounds.Contains(pos) && Vector3.Distance(w.box.ClosestPoint(pos), pos) > 0.3f) continue;
                missile.hitWall = true;
                w.caughtFrom = missile.RadMechScript; w.caughtAt = Time.time;
                if (missile.RadMechScript.IsServer) missile.RadMechScript.StartExplosion(pos - missile.transform.forward * 0.5f, missile.transform.forward, false);
                Object.Destroy(missile.gameObject);
                return;
            }
        }

        // ---------------- looks ----------------
        /// <summary>The glowing materials: any with an emissive map (the skin's markings, from model/whale_glow.png) or named
        /// like glow (the glow organ under the head, exported as "whale_glow"); and one soft light.</summary>
        void SetUpGlow()
        {
            block = new MaterialPropertyBlock();
            if (model == null) return;
            foreach (var r in model.GetComponentsInChildren<Renderer>(true))
            {
                var mats = r.sharedMaterials;
                for (int i = 0; i < mats.Length; i++)
                {
                    var mat = mats[i];
                    if (mat == null || !mat.HasProperty("_EmissiveColor")) continue;
                    bool map = mat.HasProperty("_EmissiveColorMap") && mat.GetTexture("_EmissiveColorMap") != null;
                    bool named = mat.name.ToLowerInvariant().Contains("glow");
                    if (!map && !named) continue;
                    var baseGlow = mat.GetColor("_EmissiveColor");
                    if (named && !map)
                    {
                        // the glow organ is pure light in the original: dark base, glow strength like the builder's (12)
                        if (baseGlow.maxColorComponent < 0.01f) baseGlow = Color.white * 12f;
                        if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", new Color(0.05f, 0.05f, 0.05f, 1f));
                        if (mat.HasProperty("_EmissiveExposureWeight")) mat.SetFloat("_EmissiveExposureWeight", 0.25f);
                    }
                    glowing.Add((r, i, baseGlow));
                }
            }
            if (glowing.Count == 0) Plugin.Log.LogWarning("Goss Whale: no glowing material found (check model/whale_glow.png and the glow mesh's material name)");
            if (!Plugin.GlowLight.Value || Plugin.LightLumens.Value <= 0f) return;
            try
            {
                var go = new GameObject("GossGlow");
                // in the middle of its body, a little below it (where the glow organ hangs)
                bool any = false; var b = new Bounds();
                foreach (var r in model.GetComponentsInChildren<Renderer>(true)) { if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds); }
                go.transform.SetParent(model, true);
                go.transform.position = any ? b.center - Vector3.up * b.extents.y * 0.5f : model.position;
                light = go.AddComponent<Light>();
                light.type = LightType.Point; light.shadows = LightShadows.None; light.range = Mathf.Max(10f, any ? Mathf.Max(b.size.x, b.size.z) * 1.5f : 20f);
                lightData = go.AddComponent<HDAdditionalLightData>();
                lightData.SetIntensity(Plugin.LightLumens.Value, LightUnit.Lumen);
            }
            catch (System.Exception x) { Plugin.Log.LogWarning("Goss Whale: no light (" + x.Message + ")"); }
        }

        float hueTime;
        void UpdateGlow()
        {
            if (glowing.Count == 0 && lightData == null) return;
            bool angry = mode == Angry;
            float cycle = Mathf.Max(1f, Plugin.ColourCycleSeconds.Value);
            hueTime += Time.deltaTime * (angry ? Plugin.AngryCycleSpeed.Value : 1f);
            // the same colour on every computer while calm: the network's shared clock, plus its own offset
            double t = NetworkManager.Singleton != null && !angry ? NetworkManager.Singleton.ServerTime.Time : hueTime;
            float hue = (float)((t / cycle + phase * 0.1) % 1.0);
            var colour = Color.HSVToRGB(hue, Plugin.GlowSaturation.Value, 1f);
            float pulse = angry ? 1.3f + 0.5f * Mathf.Sin(Time.time * 5f) : 1f + 0.12f * Mathf.Sin(Time.time * 0.8f + phase);
            float s = Plugin.GlowStrength.Value * pulse;
            foreach (var (r, i, baseGlow) in glowing)
            {
                if (r == null) continue;
                r.GetPropertyBlock(block, i);
                block.SetColor("_EmissiveColor", new Color(colour.r * baseGlow.r, colour.g * baseGlow.g, colour.b * baseGlow.b) * s);
                r.SetPropertyBlock(block, i);
            }
            if (lightData != null)
            {
                lightData.SetColor(colour);
                lightData.SetIntensity(Plugin.LightLumens.Value * Mathf.Clamp(s, 0f, 4f), LightUnit.Lumen);
            }
        }

        /// <summary>The swim, from the owner's blue-whale maths (2026-12-19; its sources:
        /// Gough et al., J. Exp. Biol. 224(13) 2021 for the beat frequency; the 0.2 L tail-beat amplitude scaling, Nature
        /// Communications 2023; cetacean skull and fused neck; flipper hydrofoils). Body position s runs 0 at the snout to 1 at
        /// the fluke notch. The spine's up-down offset, in body lengths, is a travelling wave with an envelope growing as s³:
        ///   y(s,t) = A · E(s) · sin(2π(s/λ − f·t)),  E(s) = e0 + (1 − e0)·s³,  e0 = 0.03,  λ = 1 body length,  A = 0.1 (half-amplitude)
        /// so the front two thirds barely bend and the rear third does the work. Each spine bone is turned to the curve's slope,
        /// atan(∂y/∂s), at the middle of its segment (turns are relative, so the body keeps its length). The head and neck are one
        /// rigid piece (fused neck vertebrae) that follows the front's slope, plus a 1.5° nod a little behind the beat. The flukes
        /// are a flat foil on the peduncle: on top of the peduncle's slope they pitch θ0 = 20° with the pitch leading the heave by
        /// a quarter beat (cos against the heave's sin), which keeps them angled into their path. Beat frequency f = 0.18 Hz
        /// cruising (a 5.6 s beat), 0.24 Hz when angry (a blue whale's lunge), slow and small while it rests; the forward surge
        /// wobbles twice a beat (thrust peaks twice). The whale has no flipper bones, so its flippers stay still, which is right for
        /// steady swimming.</summary>
        void SetUpSwim()
        {
            if (model == null) return;
            var all = model.GetComponentsInChildren<Transform>(true);
            var picked = new List<Transform>();
            foreach (var n in new[] { "Head", "Bone.006", "Bone.005", "Bone.004", "Bone.003", "Bone.002", "Bone.001", "Bone" })
            {
                var b = all.FirstOrDefault(t => t.name == n);
                if (b != null && !picked.Contains(b)) picked.Add(b);
            }
            foreach (var t in all) if (t.name.ToLowerInvariant().Contains("backfin") && !picked.Contains(t)) picked.Add(t);
            // where each bone sits along the body: its position along the model's forward axis, against the mesh's front and back
            var fwd = model.forward;
            float front = float.MinValue, back = float.MaxValue;
            foreach (var sk in model.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (sk.sharedMesh == null) continue;
                var b = sk.sharedMesh.bounds;
                for (int k = 0; k < 8; k++)
                {
                    var c = b.center + Vector3.Scale(b.extents, new Vector3((k & 1) == 0 ? -1 : 1, (k & 2) == 0 ? -1 : 1, (k & 4) == 0 ? -1 : 1));
                    float d = Vector3.Dot(sk.transform.TransformPoint(c), fwd);
                    front = Mathf.Max(front, d); back = Mathf.Min(back, d);
                }
            }
            if (front <= back) foreach (var t in picked) { float d = Vector3.Dot(t.position, fwd); front = Mathf.Max(front, d); back = Mathf.Min(back, d); }
            float len = Mathf.Max(0.01f, front - back);
            float S(Transform t) => Mathf.Clamp01((front - Vector3.Dot(t.position, fwd)) / len);
            // parents first, so each bone's turn can be taken relative to what its swimming ancestors already did
            picked.Sort((a, b) => Depth(a).CompareTo(Depth(b)));
            foreach (var t in picked)
            {
                var n = t.name.ToLowerInvariant();
                int kind = n.Contains("backfin") ? 2 : (n == "head" || n == "bone.006") ? 1 : 0;
                // the segment a bone turns runs to its first picked child (or any child), so its slope is taken at the middle
                var child = picked.FirstOrDefault(c => c.parent == t) ?? (t.childCount > 0 ? t.GetChild(0) : null);
                float s0 = S(t), s1 = child != null ? S(child) : s0;
                float s = kind == 2 ? 1f : 0.5f * (s0 + s1);
                Transform swimParent = null;
                for (var p = t.parent; p != null && p != model; p = p.parent) if (picked.Contains(p)) { swimParent = p; break; }
                swimBones.Add(new SwimBone { T = t, Rest = t.localRotation, S = s, Kind = kind, Parent = swimParent });
            }
            if (swimBones.Count == 0) Plugin.Log.LogWarning("Goss Whale: no spine or fluke bones found, so it won't swim");
            else Plugin.Log.LogInfo("Goss Whale swim: " + string.Join(", ", swimBones.Select(b => $"{b.T.name} s={b.S:0.00}{(b.Kind == 1 ? " head" : b.Kind == 2 ? " fluke" : "")}")));
        }

        static int Depth(Transform t) { int d = 0; for (var p = t; p != null; p = p.parent) d++; return d; }

        class SwimBone { public Transform T; public Quaternion Rest; public float S; public int Kind; public Transform Parent; }
        readonly List<SwimBone> swimBones = new List<SwimBone>();
        float swimPhase, swimFreq = 0.18f, swimAmp = 1f;
        float surge;   // metres along the body, in the model holder's space
        const float E0 = 0.03f, Lambda = 1f, HalfAmp = 0.1f, FlukePitch = 20f, HeadNod = 1.5f;

        /// <summary>The spine's slope at s (in body lengths per body length) for wave phase ph (beats).</summary>
        static float Slope(float s, float ph, float a)
        {
            float phi = 2f * Mathf.PI * (s / Lambda - ph);
            float e = E0 + (1f - E0) * s * s * s, de = 3f * (1f - E0) * s * s;
            return a * (de * Mathf.Sin(phi) + e * (2f * Mathf.PI / Lambda) * Mathf.Cos(phi));
        }

        void UpdateSwim()
        {
            if (swimBones.Count == 0 || model == null) return;
            bool down = mode == Resting && lift < 0.5f;
            float wantF = down ? 0.06f : mode == Angry ? 0.24f : 0.18f;
            float wantA = Plugin.SwimStrength.Value * (down ? 0.2f : 1f);
            swimFreq = Mathf.MoveTowards(swimFreq, wantF, 0.05f * Time.deltaTime);
            swimAmp = Mathf.MoveTowards(swimAmp, wantA, 0.5f * Time.deltaTime);
            swimPhase = Mathf.Repeat(swimPhase + swimFreq * Time.deltaTime, 1000f);
            float a = HalfAmp * swimAmp;
            var right = model.right;   // the tail beats up and down: bones turn about the body's side axis
            var applied = new Dictionary<Transform, float>();
            foreach (var b in swimBones)
            {
                if (b.T == null || b.T.parent == null) continue;
                float target;
                if (b.Kind == 1) target = Mathf.Atan(Slope(0f, swimPhase, a)) * Mathf.Rad2Deg + HeadNod * swimAmp * Mathf.Sin(2f * Mathf.PI * (swimPhase - 0.05f));
                else if (b.Kind == 2) target = Mathf.Atan(Slope(1f, swimPhase, a)) * Mathf.Rad2Deg + FlukePitch * swimAmp * Mathf.Cos(2f * Mathf.PI * (1f / Lambda - swimPhase));
                else target = Mathf.Atan(Slope(b.S, swimPhase, a)) * Mathf.Rad2Deg;
                float inherited = b.Parent != null && applied.TryGetValue(b.Parent, out var pa) ? pa : 0f;
                applied[b.T] = target;
                b.T.localRotation = Quaternion.AngleAxis(target - inherited, b.T.parent.InverseTransformDirection(right)) * b.Rest;
            }
            // forward surge, twice a beat (thrust peaks twice), about 1% of its length
            surge = 0.005f * Length * swimAmp * Mathf.Sin(4f * Mathf.PI * swimPhase);
        }

        // ---------------- death ----------------
        /// <inheritdoc/>
        public override void OnDeath()
        {
            Alive.Remove(this);
            foreach (var (r, i, _) in glowing) { if (r == null) continue; r.GetPropertyBlock(block, i); block.SetColor("_EmissiveColor", Color.black); r.SetPropertyBlock(block, i); }
            if (lightData != null) lightData.SetIntensity(0f, LightUnit.Lumen);
            Monster.StartCoroutine(Fall());
        }

        /// <summary>It falls out of the sky (the framework rolls it onto its side meanwhile).</summary>
        IEnumerator Fall()
        {
            float from = lift, t = 0f, time = Mathf.Max(0.8f, Mathf.Sqrt(2f * Mathf.Max(0f, from) / 9.81f));
            while (t < time)
            {
                t += Time.deltaTime;
                float k = Mathf.Clamp01(t / time);
                lift = Mathf.Lerp(from, 0f, k * k);
                ApplyLift(lift, Time.deltaTime, lift);
                yield return null;
            }
            ApplyLift(0f, 0f, 0f);
        }

        // ---------------- helpers ----------------
        static PlayerControllerB Player(int id)
        {
            var all = StartOfRound.Instance != null ? StartOfRound.Instance.allPlayerScripts : null;
            return all != null && id >= 0 && id < all.Length ? all.FirstOrDefault(p => p != null && (int)p.playerClientId == id) : null;
        }

        static EnemyAI FindEnemy(int networkId)
        {
            var sm = NetworkManager.Singleton != null ? NetworkManager.Singleton.SpawnManager : null;
            if (sm != null && sm.SpawnedObjects.TryGetValue((ulong)networkId, out var no) && no != null) return no.GetComponent<EnemyAI>();
            return null;
        }
    }
}
