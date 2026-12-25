using System;
using System.Collections.Generic;
using GameNetcodeStuff;
using HarmonyLib;
using MonsterFramework;
using UnityEngine;

namespace GossEel
{
    /// <summary>What the Goss Eel does. The host (its owner) decides everything in <see cref="OnOwnerInterval"/>; the other
    /// computers only see where it is (the game sends that) and the few things below that they need.
    ///
    /// Patrol: it circles in a ring <c>PatrolDistance</c> beyond the outermost outside AI node, <c>PatrolHeight</c> up, and
    /// every <c>SweepEvery</c> seconds or so it crosses the map through a random outside node to the far side of the ring.
    /// Hunt: when it sees prey it strikes again and again: it climbs over the prey, dives at it, bites (another monster takes
    /// <c>PreyBite</c> through the game's own hit), and pulls back up. Primary prey (baboon hawks) come before other prey.
    /// Feed: once the prey is dead it hangs over the body for <c>FeedTime</c>.
    /// Players: it strikes at a player who is within <c>GuardRange</c> of its prey or kill (for <c>GuardAnger</c> s after they
    /// back off), who hurt it (for <c>AngerTime</c> s), or, once it's hungry (no primary prey found and nothing killed for
    /// <c>HungerTime</c> s), the nearest player it sees outside. It bites a player only by touching them (the framework's
    /// contact damage), and only a player it's after: everyone else can walk under it.
    /// Avoid: it won't dive within <c>AvoidRange</c> of an eyeless dog, Old Bird or earth leviathan, and leaves prey near one.
    /// Giants: a forest giant whose hand comes within <c>GiantReach</c> may grab it; it's held, thrashing, for <c>EatTime</c>
    /// and then gone.
    ///
    /// Messages (MonsterAI.SendToAll): Appear (value = packed position: puts it on its ring at once on every computer),
    /// AngryAt (value = player index + 1, 0 = nobody: who its contact damage is for), Grabbed (value = the giant's network
    /// id), Released.</summary>
    public class GossEelMechanic : MonsterMechanic
    {
        const int Appear = 1, AngryAt = 2, Grabbed = 3, Released = 4;
        const string GrabbedSound = "grabbed";   // her own sound slot, if she ever gives it one (grabbed.ogg)
        enum Strike { Approach, Dive, Recover }

        // every computer
        Vector3 spawnAt;
        int angryAt;                      // player index + 1 its contact damage is for
        EnemyAI giant; float eatEnd; Transform giantHand;
        bool appeared; float showBy;
        Transform visual;
        EelBody body;

        // owner only
        Vector3 center; float radius = 60f, ringAngle, ringDir = 1f;
        readonly List<Vector3> sweep = new List<Vector3>();
        float nextSweep;
        EnemyAI prey; bool preyIsPrimary; Vector3 lastPreyPos; float feedEnd = -1f;
        PlayerControllerB player; int sentAngry = -1;
        readonly Dictionary<PlayerControllerB, float> anger = new Dictionary<PlayerControllerB, float>();
        Strike strike; float strikeEnd; bool bit;
        float lastFed, lastHawkSeen, nextLook, nextGrabTry;


        /// <inheritdoc/>
        public override void OnSpawn()
        {
            spawnAt = Monster.transform.position;
            visual = Monster.transform.Find("Visual");
            // hidden until it has been put on its ring, so nobody sees it sitting on the ground where the game spawned it
            if (visual != null) visual.gameObject.SetActive(false);
            showBy = Time.time + 3f;   // shown anyway if the Appear message never arrives
            body = Monster.gameObject.AddComponent<EelBody>();
            body.Init(Monster);
            lastFed = lastHawkSeen = Time.time;
            if (Monster.IsOwner) SetUpRing();
        }

        /// <inheritdoc/>
        public override void OnUpdate()
        {
            if (!appeared && Time.time >= showBy) Show();
            if (giant != null) HoldInGiantsHand();
        }

        // ---------------- the owner's decisions ----------------

        /// <inheritdoc/>
        public override bool OnOwnerInterval()
        {
            var flight = Monster.Flight;
            if (flight == null || giant != null) return true;
            if (!appeared)
            {
                // first interval: put it on its ring, on every computer at once
                var at = RingPoint(ringAngle);
                Monster.SendToAll(Appear, Pack(at - spawnAt));
                return true;
            }
            var pos = Monster.transform.position;

            TryGiants(pos);
            if (giant != null) return true;

            // who it's after: an angry grudge first, then (when hungry) anyone it sees outside
            var target = ChoosePlayer(pos);
            SetAngry(target);
            player = target;
            if (player != null) { StrikeAt(player.transform.position + Vector3.up * 1f, null); return true; }

            // prey: keep after the one it has, or find one
            if (prey != null && (prey.isEnemyDead || !prey.isOutside))
            {
                if (prey.isEnemyDead && feedEnd < 0f) { feedEnd = Time.time + Plugin.FeedTime.Value; lastFed = Time.time; }
                if (feedEnd < 0f) prey = null;   // went inside or vanished: lost
            }
            if (feedEnd > 0f)
            {
                if (Time.time < feedEnd) { Feed(); return true; }
                feedEnd = -1f; prey = null; Monster.Motion.LookAt = null; Climb(pos);
            }
            if (prey != null && (Vector3.Distance(pos, prey.transform.position) > Plugin.SightRange.Value * 1.4f || NearAvoided(prey.transform.position)))
                prey = null;
            if (prey == null && Time.time >= nextLook) { nextLook = Time.time + 0.5f; FindPrey(pos); }
            if (prey != null)
            {
                lastPreyPos = prey.transform.position;
                if (preyIsPrimary) lastHawkSeen = Time.time;
                StrikeAt(prey.transform.position + Vector3.up * 0.8f, prey);
                return true;
            }

            Patrol(pos);
            return true;
        }

        PlayerControllerB ChoosePlayer(Vector3 pos)
        {
            float now = Time.time;
            // players too close to its prey or its kill
            if (prey != null && Plugin.GuardRange.Value > 0f)
            {
                var guard = prey.isEnemyDead ? lastPreyPos : prey.transform.position;
                foreach (var p in Players())
                    if (Vector3.Distance(p.transform.position, guard) <= Plugin.GuardRange.Value) Anger(p, Plugin.GuardAnger.Value);
            }
            PlayerControllerB best = null; float bestD = float.MaxValue;
            foreach (var kv in anger)
            {
                if (kv.Value < now || !Fair(kv.Key)) continue;
                float d = Vector3.Distance(pos, kv.Key.transform.position);
                if (d < Plugin.SightRange.Value * 1.5f && d < bestD) { best = kv.Key; bestD = d; }
            }
            if (best != null) return best;
            // hungry: anyone outside it can see
            if (Plugin.HungerTime.Value > 0f && now - Mathf.Max(lastHawkSeen, lastFed) > Plugin.HungerTime.Value && prey == null)
            {
                foreach (var p in Players())
                {
                    float d = Vector3.Distance(pos, p.transform.position);
                    if (d < Plugin.SightRange.Value && d < bestD && CanSee(pos, p.transform.position + Vector3.up)) { best = p; bestD = d; }
                }
                if (best == null && sweep.Count == 0) nextSweep = 0f;   // hungry and nobody in sight: come in over the map now
            }
            return best;
        }

        void FindPrey(Vector3 pos)
        {
            EnemyAI best = null; bool bestPrimary = false; float bestD = float.MaxValue;
            foreach (var e in Api.MonstersNear(pos, Plugin.SightRange.Value, IsPrey))
            {
                bool primary = Api.IsKind(e, Plugin.PrimaryPrey.Value);
                float d = Vector3.Distance(pos, e.transform.position);
                // a primary prey beats any other; then the nearest
                if (best != null && (bestPrimary && !primary || (bestPrimary == primary && d >= bestD))) continue;
                if (NearAvoided(e.transform.position) || !CanSee(pos, e.transform.position + Vector3.up)) continue;
                best = e; bestPrimary = primary; bestD = d;
            }
            if (best == null) return;
            prey = best; preyIsPrimary = bestPrimary; strike = Strike.Approach; feedEnd = -1f;
            if (bestPrimary) lastHawkSeen = Time.time;
            sweep.Clear();
            Monster.PlaySound(MonsterSounds.Notice);   // her steam hiss: you hear it before it comes down
        }

        bool IsPrey(EnemyAI e)
        {
            if (e == null || e == Monster || e.isEnemyDead || !e.isOutside) return false;
            if (Api.IsKind(e, Plugin.PrimaryPrey.Value) || Api.IsKind(e, Plugin.OtherPrey.Value)) return true;
            return Plugin.HuntFrameworkPrey.Value && Api.IsPrey(e) && !Api.IsKind(e, "Goss Eel");
        }

        /// <summary>One strike cycle at a point: climb over it, dive, bite (prey) or touch (player), pull back up.</summary>
        void StrikeAt(Vector3 aim, EnemyAI biteTarget)
        {
            var flight = Monster.Flight;
            var pos = Monster.transform.position;
            float cruise = Monster.Type.Spec.Speed, dive = Monster.Type.Spec.ChaseSpeed;
            Monster.Motion.LookAt = aim;
            var flat = aim - pos; flat.y = 0f;
            bool avoid = NearAvoided(aim);
            switch (strike)
            {
                case Strike.Approach:
                    flight.Clearance = Monster.Type.Spec.FlightClearance;
                    flight.FlyTo(aim + Vector3.up * 10f - flat.normalized * 4f, cruise);
                    if (!avoid && flat.magnitude < 14f && Monster.stunNormalizedTimer <= 0f)
                    {
                        strike = Strike.Dive; strikeEnd = Time.time + 3.5f; bit = false;
                        if (biteTarget == null) Monster.PlaySound(MonsterSounds.Notice);   // a hiss before every dive at a player
                    }
                    break;
                case Strike.Dive:
                    flight.Clearance = 0.3f;
                    flight.FlyTo(aim, dive);
                    float d = Vector3.Distance(pos, aim);
                    if (biteTarget != null && !bit && d < 2.5f)
                    {
                        bit = true;
                        Api.HurtMonster(biteTarget, Plugin.PreyBite.Value, (aim - pos).normalized);
                        Monster.Motion.Lunge();
                        Monster.PlaySound(MonsterSounds.Attack);
                    }
                    if (bit || d < 1.5f || Time.time > strikeEnd || avoid) BeginRecover(pos, aim);
                    break;
                case Strike.Recover:
                    if (Time.time > strikeEnd) strike = Strike.Approach;
                    break;
            }
        }

        void BeginRecover(Vector3 pos, Vector3 from)
        {
            var away = pos - from; away.y = 0f;
            if (away.sqrMagnitude < 0.01f) away = Monster.transform.forward;
            Monster.Flight.Clearance = Monster.Type.Spec.FlightClearance;
            Monster.Flight.FlyTo(pos + away.normalized * 10f + Vector3.up * 14f, Monster.Type.Spec.Speed);
            strike = Strike.Recover; strikeEnd = Time.time + 1.8f;
        }

        void Feed()
        {
            Monster.Flight.Clearance = 1f;
            Monster.Flight.FlyTo(lastPreyPos + Vector3.up * 2.5f, Monster.Type.Spec.Speed * 0.5f);
            Monster.Motion.LookAt = lastPreyPos;
        }

        void Climb(Vector3 pos)
        {
            Monster.Flight.Clearance = Monster.Type.Spec.FlightClearance;
            Monster.Flight.FlyTo(pos + Vector3.up * Plugin.PatrolHeight.Value, Monster.Type.Spec.Speed);
            strike = Strike.Approach;
        }

        void Patrol(Vector3 pos)
        {
            var flight = Monster.Flight;
            flight.Clearance = Monster.Type.Spec.FlightClearance;
            Monster.Motion.LookAt = null;
            strike = Strike.Approach;
            float cruise = Monster.Type.Spec.Speed;
            if (sweep.Count > 0)
            {
                if (Vector3.Distance(pos, sweep[0]) < 8f) sweep.RemoveAt(0);
                if (sweep.Count > 0) { flight.FlyTo(sweep[0], cruise); return; }
                ringAngle = Mathf.Atan2(pos.z - center.z, pos.x - center.x) * Mathf.Rad2Deg;   // back on the ring where it came out
            }
            if (Plugin.SweepEvery.Value > 0f && Time.time >= nextSweep) { PlanSweep(pos); return; }
            // along the ring: aim a little ahead of where it is
            float here = Mathf.Atan2(pos.z - center.z, pos.x - center.x) * Mathf.Rad2Deg;
            ringAngle = here + ringDir * Mathf.Rad2Deg * (20f / Mathf.Max(20f, radius));
            flight.FlyTo(RingPoint(ringAngle), cruise);
        }

        void PlanSweep(Vector3 pos)
        {
            nextSweep = Time.time + Plugin.SweepEvery.Value * UnityEngine.Random.Range(0.67f, 1.33f);
            var nodes = RoundManager.Instance != null ? RoundManager.Instance.outsideAINodes : null;
            if (nodes == null || nodes.Length == 0) return;
            var node = nodes[UnityEngine.Random.Range(0, nodes.Length)];
            if (node == null) return;
            float height = Plugin.PatrolHeight.Value * 0.7f;
            sweep.Clear();
            sweep.Add(node.transform.position + Vector3.up * height);
            float here = Mathf.Atan2(pos.z - center.z, pos.x - center.x) * Mathf.Rad2Deg;
            sweep.Add(RingPoint(here + 180f + UnityEngine.Random.Range(-40f, 40f)));
            if (UnityEngine.Random.value < 0.5f) ringDir = -ringDir;
        }

        void SetUpRing()
        {
            var nodes = RoundManager.Instance != null ? RoundManager.Instance.outsideAINodes : null;
            center = spawnAt; radius = 60f;
            if (nodes != null && nodes.Length > 0)
            {
                Vector3 sum = Vector3.zero; int n = 0;
                foreach (var o in nodes) if (o != null) { sum += o.transform.position; n++; }
                if (n > 0)
                {
                    center = sum / n; radius = 0f;
                    foreach (var o in nodes) if (o != null) { var f = o.transform.position - center; f.y = 0f; radius = Mathf.Max(radius, f.magnitude); }
                }
            }
            radius += Plugin.PatrolDistance.Value;
            var s = spawnAt - center;
            ringAngle = Mathf.Atan2(s.z, s.x) * Mathf.Rad2Deg;   // starts on the side where the game spawned it
            ringDir = UnityEngine.Random.value < 0.5f ? 1f : -1f;
            nextSweep = Time.time + Plugin.SweepEvery.Value * UnityEngine.Random.Range(0.3f, 0.8f);
        }

        Vector3 RingPoint(float angle)
        {
            float r = angle * Mathf.Deg2Rad;
            var p = new Vector3(center.x + Mathf.Cos(r) * radius, center.y, center.z + Mathf.Sin(r) * radius);
            float ground = Flight.GroundBelow(p + Vector3.up * 200f, 400f);
            p.y = Mathf.Max(center.y, float.IsNegativeInfinity(ground) ? center.y : ground) + Plugin.PatrolHeight.Value;
            return p;
        }

        // ---------------- players ----------------

        /// <inheritdoc/>
        public override void OnHurt(int damage, PlayerControllerB by)
        {
            if (!Monster.IsOwner || by == null) return;
            Anger(by, Plugin.AngerTime.Value);
        }

        void Anger(PlayerControllerB p, float seconds)
        {
            if (p == null || seconds <= 0f) return;
            float until = Time.time + seconds;
            if (!anger.TryGetValue(p, out var old) || old < until) anger[p] = until;
        }

        /// <summary>Players it may go after: alive, outside, and (by default) not in the ship.</summary>
        static IEnumerable<PlayerControllerB> Players()
        {
            var all = StartOfRound.Instance != null ? StartOfRound.Instance.allPlayerScripts : null;
            if (all == null) yield break;
            foreach (var p in all) if (Fair(p)) yield return p;
        }

        static bool Fair(PlayerControllerB p) =>
            p != null && p.isPlayerControlled && !p.isPlayerDead && !p.isInsideFactory && !(Plugin.LeaveShipAlone.Value && p.isInHangarShipRoom);

        void SetAngry(PlayerControllerB p)
        {
            int v = 0;
            if (p != null) { int i = Array.IndexOf(StartOfRound.Instance.allPlayerScripts, p); v = i >= 0 ? i + 1 : 0; }
            if (player != null && p != player && player.isPlayerDead) lastFed = Time.time;   // it killed the one it was after
            if (p != player) strike = Strike.Approach;
            if (v == sentAngry) return;
            sentAngry = v;
            Monster.targetPlayer = p;
            if (p != null) Monster.PlaySound(MonsterSounds.Notice);
            Monster.SendToAll(AngryAt, v);
        }

        /// <summary>Runs on the touched player's computer: only the player it's after gets bitten.</summary>
        public override bool OnHitPlayer(PlayerControllerB p, ref int damage)
        {
            if (giant != null || angryAt <= 0) return false;
            var all = StartOfRound.Instance.allPlayerScripts;
            return angryAt - 1 < all.Length && all[angryAt - 1] == p;
        }

        // ---------------- giants ----------------

        void TryGiants(Vector3 pos)
        {
            if (!Plugin.GiantsCanGrab.Value || Time.time < nextGrabTry) return;
            foreach (var g in Api.MonstersNear(pos, 30f, e => !e.isEnemyDead && Api.IsKind(e, "ForestGiantAI")))
            {
                if (!CanGrab(g)) continue;
                var hand = Hand(g);
                if (Vector3.Distance(pos, hand != null ? hand.position : g.eye != null ? g.eye.position : g.transform.position) > Plugin.GiantReach.Value) continue;
                nextGrabTry = Time.time + 2f;
                if (UnityEngine.Random.value < Plugin.GrabChance.Value) Monster.SendToAll(Grabbed, (int)g.NetworkObjectId);
                return;
            }
        }

        /// <summary>The framework calls this (on the owner) when a giant touches it.</summary>
        public override void OnTouchedByHunter(EnemyAI hunter)
        {
            if (!Plugin.GiantsCanGrab.Value || giant != null || Time.time < nextGrabTry || !Api.IsKind(hunter, "ForestGiantAI") || !CanGrab(hunter)) return;
            nextGrabTry = Time.time + 2f;
            if (UnityEngine.Random.value < Plugin.GrabChance.Value) Monster.SendToAll(Grabbed, (int)hunter.NetworkObjectId);
        }

        static bool CanGrab(EnemyAI g) =>
            g != null && !g.isEnemyDead && !g.inSpecialAnimation && g.stunNormalizedTimer <= 0f && !Traverse.Create(g).Field("inEatingPlayerAnimation").GetValue<bool>();

        static Transform Hand(EnemyAI g) => Traverse.Create(g).Field("holdPlayerPoint").GetValue<Transform>();

        void BeGrabbed(EnemyAI g)
        {
            if (g == null || Monster.isEnemyDead) return;
            giant = g; giantHand = Hand(g); eatEnd = Time.time + Plugin.EatTime.Value;
            Monster.inSpecialAnimation = true;
            g.inSpecialAnimation = true;
            if (g.IsOwner && g.agent != null && g.agent.enabled) g.agent.isStopped = true;
            try { g.creatureAnimator?.SetTrigger("EatPlayer"); } catch { }   // the giant's eating animation; without it the eel is still eaten
            body.Thrash = true;
            Monster.Motion.LookAt = null;
            if (Monster.IsOwner) { prey = null; player = null; SetAngry(null); }
            Monster.PlaySound(GrabbedSound);
        }

        void HoldInGiantsHand()
        {
            var g = giant;
            if (Monster.isEnemyDead) return;
            if (g == null || g.isEnemyDead)
            {
                if (Monster.IsOwner) Monster.SendToAll(Released, 0);
                if (g == null) ReleaseGiant();
                return;
            }
            var at = giantHand != null ? giantHand.position : g.eye != null ? g.eye.position : g.transform.position + Vector3.up * 8f;
            Monster.transform.position = at;
            Monster.serverPosition = at;
            if (!Monster.IsOwner) return;
            if (g.stunNormalizedTimer > 0f) { Monster.SendToAll(Released, 0); return; }   // a flashed giant lets go
            if (Time.time >= eatEnd) Monster.KillEnemyOnOwnerClient(true);   // eaten: gone, no body (OnDeath lets the giant go)
        }

        void ReleaseGiant()
        {
            var g = giant;
            giant = null; giantHand = null;
            body.Thrash = false;
            Monster.inSpecialAnimation = false;
            if (g != null)
            {
                g.inSpecialAnimation = false;
                if (g.IsOwner && g.agent != null && g.agent.enabled) g.agent.isStopped = false;
            }
            if (Monster.IsOwner && !Monster.isEnemyDead) Climb(Monster.transform.position);
        }

        /// <inheritdoc/>
        public override void OnDeath()
        {
            if (giant != null) ReleaseGiant();   // eaten or killed in its hand: the giant gets on with its day
            body.Thrash = false;
        }

        // ---------------- messages ----------------

        /// <inheritdoc/>
        public override void OnMessage(int code, int value)
        {
            switch (code)
            {
                case Appear:
                    Monster.Flight?.Place(spawnAt + Unpack(value));
                    Show();
                    break;
                case AngryAt: angryAt = value; break;
                case Grabbed:
                    foreach (var e in RoundManager.Instance.SpawnedEnemies)
                        if (e != null && (int)e.NetworkObjectId == value) { BeGrabbed(e); break; }
                    break;
                case Released: if (giant != null) ReleaseGiant(); break;
            }
        }

        void Show()
        {
            appeared = true;
            if (visual != null) visual.gameObject.SetActive(true);
        }

        // ---------------- helpers ----------------

        bool NearAvoided(Vector3 at)
        {
            float r = Plugin.AvoidRange.Value;
            if (r <= 0f) return false;
            foreach (var e in Api.MonstersNear(at, r, x => !x.isEnemyDead && Api.IsKind(x, Plugin.Avoid.Value))) return true;
            return false;
        }

        static bool CanSee(Vector3 from, Vector3 to)
        {
            int mask = StartOfRound.Instance != null ? StartOfRound.Instance.collidersAndRoomMaskAndDefault : ~0;
            return !Physics.Linecast(from, to, mask, QueryTriggerInteraction.Ignore);
        }

        /// <summary>An offset of up to ±1024 m across and ±512 m up, to the metre, in one number.</summary>
        static int Pack(Vector3 off)
        {
            int x = Mathf.Clamp(Mathf.RoundToInt(off.x), -1024, 1023) + 1024;
            int z = Mathf.Clamp(Mathf.RoundToInt(off.z), -1024, 1023) + 1024;
            int y = Mathf.Clamp(Mathf.RoundToInt(off.y), -512, 511) + 512;
            return unchecked((int)(((uint)x << 21) | ((uint)z << 10) | (uint)y));
        }

        static Vector3 Unpack(int v)
        {
            uint u = unchecked((uint)v);
            return new Vector3((int)(u >> 21 & 0x7FF) - 1024, (int)(u & 0x3FF) - 512, (int)(u >> 10 & 0x7FF) - 1024);
        }

    }

    /// <summary>The eel's body wave (every computer, after the framework poses the model): each bone of its spine, head to
    /// tail, swings side to side a little later than the one before, more the faster it swims. Thrashes while a giant holds
    /// it; goes still when it dies. The head is left to the framework (it looks at what the eel is after).</summary>
    public class EelBody : MonoBehaviour
    {
        MonsterAI ai;
        readonly List<(Transform bone, Quaternion rest, Vector3 axis, float along)> spine = new List<(Transform, Quaternion, Vector3, float)>();
        float phase, amount;
        /// <summary>True while it struggles in a giant's hand: the wave is faster and bigger.</summary>
        public bool Thrash { get; set; }

        /// <summary>Finds the spine bones of this eel's model. Called once by its mechanic.</summary>
        public void Init(MonsterAI m)
        {
            ai = m;
            var model = m.transform.Find("Visual");
            var head = m.Motion != null ? m.Motion.Head : null;
            var seen = new HashSet<Transform>();
            foreach (var smr in model != null ? model.GetComponentsInChildren<SkinnedMeshRenderer>(true) : new SkinnedMeshRenderer[0])
                foreach (var b in smr.bones)
                    if (b != null && seen.Add(b) && (head == null || (b != head && !b.IsChildOf(head)))) spine.Add((b, b.localRotation, Vector3.zero, 0f));
            if (spine.Count == 0) return;
            // order the bones by how far they are from the head (or the front), so the wave runs head to tail
            Vector3 front = head != null ? head.position : m.transform.position + m.transform.forward * 3f;
            spine.Sort((a, b) => Vector3.Distance(a.bone.position, front).CompareTo(Vector3.Distance(b.bone.position, front)));
            for (int i = 0; i < spine.Count; i++)
            {
                var s = spine[i];
                // swing about the monster's own up axis, in each bone's parent space
                var parent = s.bone.parent != null ? s.bone.parent : m.transform;
                spine[i] = (s.bone, s.rest, parent.InverseTransformDirection(m.transform.up), spine.Count > 1 ? i / (float)(spine.Count - 1) : 0f);
            }
        }

        void LateUpdate()
        {
            if (ai == null || spine.Count == 0) return;
            float want = ai.isEnemyDead ? 0f : Thrash ? 2.5f : Mathf.Lerp(0.35f, 1f, Mathf.Clamp01((ai.Motion != null ? ai.Motion.Speed : 0f) / 10f));
            amount = Mathf.MoveTowards(amount, want * Plugin.BodyWave.Value, Time.deltaTime * 2f);
            phase += Time.deltaTime * (Thrash ? 14f : 4f + amount * 2f);
            foreach (var (bone, rest, axis, along) in spine)
            {
                if (bone == null) continue;
                float deg = amount * (6f + 10f * along) * Mathf.Sin(phase - along * 5f);   // the tail swings more than the neck
                bone.localRotation = Quaternion.AngleAxis(deg, axis) * rest;
            }
        }
    }
}
