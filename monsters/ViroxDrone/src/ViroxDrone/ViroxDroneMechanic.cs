using System.Collections.Generic;
using System.Linq;
using GameNetcodeStuff;
using MonsterFramework;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.Rendering.HighDefinition;

namespace ViroxDrone
{
    /// <summary>The Virox Drone's own mechanic. Her lore: the first, failed version of the Company's workers, slow and dumb,
    /// dumped on these moons; tragic more than scary, dangerous only in numbers.
    /// - Resurrection: a drone that finds a body hovers over it for a few seconds (a crew member's body twitches), then the
    ///   body is gone and new drones stand where it lay. Hitting or stunning the drone, or picking the body up, stops it. The
    ///   owner decides; the host checks and spawns; everyone sees it. Bodies it takes (her asks, 2026-12-17):
    ///   - a dead crew member's body: DronesPerBody new drones;
    ///   - any body another mod leaves (OtherBodies): Crew Expendable's earlier crews, Extermination Crew's monster bodies,
    ///     a game ragdoll item that isn't a current player's, and any item whose class is named a body, corpse or ragdoll:
    ///     DronesPerBody too;
    ///   - a dead Virox Drone (RaiseDrones), killed by anything: it comes back up, one for one. With Extermination Crew the
    ///     corpse is swapped for EC's body after a moment, so then the drone raises that body instead (also one for one),
    ///     never both.
    ///   No cap by default (MaxDrones 0); a player can set one. Only bodies every computer knows are taken: a player's (by slot) or a networked object
    ///   (by its id); a ragdoll that exists on one computer only is left alone.
    /// - Wandering: like the Masked it goes in and out of the facility through its doors, but nothing leads it to the crew:
    ///   it only follows someone it sees, slowly, and gives up once they're out of sight (LoseSightAfter in the spec).
    /// - Looks: it hovers, its glow breathes, brightens while it works on a body and flashes when it's done; a small light.
    /// - New drones don't sting for their first two seconds.
    /// Messages (MonsterAI.SendToAll / SendToServer): codes below; the value is a body's code (a player's slot, or NetBase +
    /// a NetworkObjectId) or a door's id.</summary>
    public partial class ViroxDroneMechanic : MonsterMechanic
    {
        const int ChannelStart = 1, ChannelStop = 2, ConvertAsk = 3, Consume = 4, WentThroughDoor = 5;
        const int FleeState = 2;   // the framework's Flee state: never fight it
        /// <summary>Body codes from here up are networked objects (NetBase + NetworkObjectId); below it, player slots.</summary>
        internal const int NetBase = 1000;

        // every computer
        static readonly List<MonsterAI> drones = new List<MonsterAI>();
        // the owner's (usually the host's): bodies seen, and which drone has claimed which body, by body code
        static readonly Dictionary<int, float> firstSeen = new Dictionary<int, float>();
        static readonly Dictionary<int, MonsterAI> claimed = new Dictionary<int, MonsterAI>();
        static readonly List<int> found = new List<int>();
        static float foundAt = -10f;

        float bornAt;
        // owner
        int goalCode = -1; float channelEnd = -1f, rechannelAt;
        readonly HashSet<int> unreachable = new HashSet<int>();
        EntranceTeleport door; float nextDoorThought;
        readonly HashSet<EntranceTeleport> doorsTried = new HashSet<EntranceTeleport>();
        // every computer: looks (channelPlayer is the code of the body being worked on, -1 for none)
        int channelPlayer = -1; float channelStarted, nextTwitch, flashAt = -10f, phase;
        Transform model; Vector3 modelRest;
        readonly List<(Renderer r, int i, Color baseGlow)> glowing = new List<(Renderer, int, Color)>();
        MaterialPropertyBlock block;
        static bool warnedNoGlow;
        Light light; HDAdditionalLightData lightData; Color glowColour = new Color(0.4f, 1f, 0.7f);

        static int Alive() { drones.RemoveAll(d => d == null || d.isEnemyDead); return drones.Count; }

        /// <summary>the user, 2026-12-17: "Don't cap swarms, the insane swarming is the point of the monster". MaxDrones 0 (the
        /// default) = no cap; a player can opt into one.</summary>
        internal static bool Capped => Plugin.MaxDrones.Value > 0;
        static bool HasRoom() => !Capped || Alive() < Plugin.MaxDrones.Value;
        static int RoomFor(int n) => Capped ? Mathf.Min(n, Plugin.MaxDrones.Value - Alive()) : n;
        static string CapText => Capped ? $"at most {Plugin.MaxDrones.Value}" : "no cap";
        static PlayerControllerB[] Players => StartOfRound.Instance != null ? StartOfRound.Instance.allPlayerScripts : new PlayerControllerB[0];

        /// <inheritdoc/>
        public override void OnSpawn()
        {
            bornAt = Time.time;
            phase = Random.Range(0f, 10f);
            drones.Add(Monster);
            nextDoorThought = Time.time + Random.Range(40f, 90f);
            model = Monster.transform.Find("Visual/Model");
            if (model != null) modelRest = model.localPosition;
            SetUpGlow();
            if (Monster.IsServer) Monster.PlaySound("spawn");   // empty slot until she picks one
        }

        /// <inheritdoc/>
        public override bool OnHitPlayer(PlayerControllerB player, ref int damage) => Time.time - bornAt > 2f && !fleeing && !TooFewToSting;   // a drone running away, or alone, doesn't sting

        // ---------------- the owner's decisions (five times a second) ----------------
        /// <inheritdoc/>
        public override bool OnOwnerInterval()
        {
#if DEBUG
            // Debug builds: how much time the drones' decisions cost, and the swarm's size once a minute (an uncapped swarm)
            Watch.Start();
            try { return Decide(); }
            finally
            {
                Watch.Stop(); Decisions++;
                if (Time.time >= nextCountLog) { nextCountLog = Time.time + 60f; Plugin.Log.LogInfo($"VD FACT swarm: {Alive()} drones alive, decisions {Watch.Elapsed.TotalMilliseconds / Mathf.Max(1, Decisions):0.000} ms each on average"); }
            }
        }
        internal static readonly System.Diagnostics.Stopwatch Watch = new System.Diagnostics.Stopwatch();
        internal static long Decisions;
        static float nextCountLog;

        bool Decide()
        {
#endif
            return AvoidMines(DecideCore());   // a calm drone's way is kept clear of landmines (ViroxDroneMechanic.Hazards.cs)
        }

        bool DecideCore()
        {
            if (Monster.isEnemyDead) return false;
            if (Monster.currentBehaviourStateIndex == FleeState) { if (channelEnd > 0f) StopChannel(); return false; }
            TakeHuntersHits();
            if (SwarmFirst()) return true;   // running from a player, a fight, a rally call (ViroxDroneMechanic.Swarm.cs)
            if (channelEnd > 0f)
            {
                if (!Usable(goalCode)) { StopChannel(); Release(); return false; }
                Monster.SetDestinationToPosition(BodyPos(goalCode));
                if (Time.time >= channelEnd) { channelEnd = -1f; Monster.SendToServer(ConvertAsk, goalCode); }
                return true;
            }
            if (LeaderPicksFight()) return true;   // a live monster the swarm can beat comes before the next body (the bodies wait)
            if (goalCode >= 0)
            {
                if (!Usable(goalCode) || !HasRoom()) { Release(); return false; }
                var at = BodyPos(goalCode);
                if (Vector3.Distance(Monster.transform.position, at) < 1.8f) { if (Time.time >= rechannelAt) StartChannel(); return true; }
                if (!Monster.SetDestinationToPosition(at, checkForPath: true)) { unreachable.Add(goalCode); Release(); return false; }
                Monster.movingTowardsTargetPlayer = false;   // the body comes before any player it was following
                return true;
            }
            if (Time.time - bornAt > 3f && HasRoom())
            {
                int code = FindBody();
                if (code >= 0 && NearDanger(BodyPos(code))) code = -1;   // not a body by what the swarm just ran from
                if (code >= 0)
                {
                    goalCode = code; claimed[code] = Monster;
                    door = null;
                    if (Monster.currentSearch != null && Monster.currentSearch.inProgress) Monster.StopSearch(Monster.currentSearch, true);
                    return true;
                }
            }
            if (SwarmAfter()) return true;   // a leader picks a fight; a follower follows
            return Wander();
        }

        int FindBody()
        {
            foreach (var k in claimed.Where(kv => kv.Value == null || kv.Value.isEnemyDead).Select(kv => kv.Key).ToList()) claimed.Remove(k);
            int best = -1; float bestD = Plugin.NoticeRange.Value;
            foreach (int code in Found())
            {
                if (unreachable.Contains(code) || Yield(code) <= 0 || !Usable(code)) continue;
                if (claimed.TryGetValue(code, out var c) && c != null && c != Monster && !c.isEnemyDead) continue;
                if (!firstSeen.TryGetValue(code, out float seen)) { firstSeen[code] = Time.time; continue; }
                if (Time.time - seen < Plugin.NoticeDelay.Value + (Net(code) is EnemyAI ? Bodies.SwapDelay + 1f : 0f)) continue;
                var at = BodyPos(code);
                if ((at.y > -80f) != Monster.isOutside) continue;   // the game's own test for outside
                float d = Vector3.Distance(Monster.transform.position, at);
                if (d < bestD) { best = code; bestD = d; }
            }
            return best;
        }

        /// <summary>Owner: the codes of every body lying around, looked up at most once a second (shared by all drones).</summary>
        static List<int> Found()
        {
            if (Time.time - foundAt < 1f) return found;
            foundAt = Time.time;
            found.Clear();
            var players = Players;
            for (int i = 0; i < players.Length && i < NetBase; i++)
                if (players[i] != null && players[i].isPlayerDead && players[i].deadBody != null) found.Add(i);
            if (Plugin.OtherBodies.Value || Plugin.RaiseDrones.Value || Plugin.Corpses.Value)
                foreach (var g in Object.FindObjectsOfType<GrabbableObject>())
                    if (g != null && g.NetworkObject != null && g.NetworkObject.IsSpawned && Kind(g) != BodyKind.None) found.Add(NetBase + (int)g.NetworkObjectId);
            // dead monsters' corpses, drones' too (FindBody waits until a sellable-bodies mod has had its chance to swap a
            // corpse for its item; a corpse an Extermination Crew body stands in for is left alone)
            if (Plugin.RaiseDrones.Value || Plugin.Corpses.Value)
            {
                var stoodIn = Bodies.StoodInFor();
                foreach (var d in Object.FindObjectsOfType<EnemyAI>())
                    if (d != null && d.isEnemyDead && d.NetworkObject != null && d.NetworkObject.IsSpawned && !stoodIn.Contains(d.NetworkObjectId)
                        && (Bodies.IsDrone(d) ? Plugin.RaiseDrones.Value : Plugin.Corpses.Value))
                        found.Add(NetBase + (int)d.NetworkObjectId);
            }
            foreach (var k in firstSeen.Keys.Where(k => !found.Contains(k)).ToList()) firstSeen.Remove(k);
            return found;
        }

        enum BodyKind { None, Other, Drone, Monster }

        /// <summary>What a body item is to a drone: another mod's body, a drone's own body (Extermination Crew's), or nothing.</summary>
        static BodyKind Kind(GrabbableObject g)
        {
            if (g is RagdollGrabbableObject r)
            {
                // a player's own body is taken by slot; this is for ragdoll items other mods make
                if (r.ragdoll == null || Players.Any(p => p != null && p.deadBody == r.ragdoll)) return BodyKind.None;
                return Plugin.OtherBodies.Value ? BodyKind.Other : BodyKind.None;
            }
            if (Bodies.MonsterBody(g, out var type, out _))
            {
                if (type != null && Bodies.IsDroneType(type)) return Plugin.RaiseDrones.Value ? BodyKind.Drone : BodyKind.None;
                return Plugin.Corpses.Value ? BodyKind.Monster : BodyKind.None;
            }
            return Plugin.OtherBodies.Value && Bodies.LooksLikeBody(g) ? BodyKind.Other : BodyKind.None;
        }

        /// <summary>How many drones a body becomes (before any MaxDrones cap): 0 = it's not taken.</summary>
        static int Yield(int code)
        {
            if (code < NetBase) return Plugin.DronesPerBody.Value;
            var o = Net(code);
            if (o is EnemyAI e) return Bodies.IsDrone(e) ? (Plugin.RaiseDrones.Value ? 1 : 0) : Plugin.Corpses.Value ? Bodies.Drones(e.enemyType) : 0;
            if (o is GrabbableObject g)
                switch (Kind(g))
                {
                    case BodyKind.Drone: return 1;
                    case BodyKind.Monster: Bodies.MonsterBody(g, out var t, out int modded); return Bodies.Drones(t, modded);
                    case BodyKind.Other: return Plugin.DronesPerBody.Value;
                }
            return 0;
        }

        /// <summary>The networked object behind a code, on this computer: a body item or a dead monster.</summary>
        static Component Net(int code)
        {
            var sm = NetworkManager.Singleton?.SpawnManager;
            if (code < NetBase || sm == null || !sm.SpawnedObjects.TryGetValue((ulong)(code - NetBase), out var no) || no == null) return null;
            var m = no.GetComponent<EnemyAI>();
            if (m != null) return m;
            return no.GetComponent<GrabbableObject>();
        }

        static DeadBodyInfo PlayerBody(int code)
        {
            var players = Players;
            return code >= 0 && code < NetBase && code < players.Length && players[code] != null ? players[code].deadBody : null;
        }

        /// <summary>A body that's still lying there: not taken apart, not in the ship, not carried by a player or a monster.</summary>
        static bool Usable(int code)
        {
            if (code < 0) return false;
            if (code < NetBase) { var b = PlayerBody(code); return b != null && Players[code].isPlayerDead && Usable(b); }
            switch (Net(code))
            {
                case EnemyAI d: return d.isEnemyDead && d.transform.position.y > -5000f && d.gameObject.activeInHierarchy;   // EC and Sell Bodies move a swapped corpse far below
                case RagdollGrabbableObject r: return Free(r) && Usable(r.ragdoll);
                case GrabbableObject g: return Free(g);
                default: return false;
            }
        }

        static bool Free(GrabbableObject g) => g != null && g.gameObject.activeInHierarchy && !g.deactivated && !g.isHeld && !g.isHeldByEnemy
            && !g.isPocketed && !g.isInShipRoom && !g.isInElevator && g.playerHeldBy == null;

        static bool Usable(DeadBodyInfo b) => b != null && !b.deactivated && b.gameObject.activeInHierarchy && !b.isInShip
            && b.attachedTo == null && (b.grabBodyObject == null || !b.grabBodyObject.isHeld);

        static Vector3 BodyPos(int code)
        {
            if (code < NetBase) { var b = PlayerBody(code); return b != null ? BodyPos(b) : Vector3.zero; }
            switch (Net(code))
            {
                case EnemyAI d: return d.transform.position;
                case RagdollGrabbableObject r when r.ragdoll != null: return BodyPos(r.ragdoll);
                case GrabbableObject g: return Bodies.Middle(g);
                default: return Vector3.zero;
            }
        }

        static Vector3 BodyPos(DeadBodyInfo b)
        {
            if (b.bodyParts == null || b.bodyParts.Length == 0) return b.transform.position;
            var sum = Vector3.zero; int n = 0;
            foreach (var r in b.bodyParts) if (r != null) { sum += r.position; n++; }
            return n > 0 ? sum / n : b.transform.position;
        }

        static string NameOf(int code)
        {
            if (code < NetBase) return code < Players.Length ? Players[code].playerUsername + "'s body" : "a body";
            switch (Net(code))
            {
                case EnemyAI d: return "a dead " + (d.enemyType != null ? d.enemyType.enemyName : d.GetType().Name);
                case GrabbableObject g: return (g.itemProperties != null ? g.itemProperties.itemName : g.GetType().Name) + $" ({g.GetType().Name})";
                default: return "a body";
            }
        }

        /// <summary>Seconds a drone waits before it goes back to a body after a hit or stun broke its channel.</summary>
        const float Interrupted = 3f;

        void StartChannel()
        {
            channelEnd = Time.time + Plugin.ChannelTime.Value;
            Monster.SpeedBoost = 0f;
            Monster.SendToAll(ChannelStart, goalCode);
            Monster.PlaySound("resurrect");
        }

        void StopChannel()
        {
            channelEnd = -1f;
            rechannelAt = Time.time + Interrupted;   // without this pause it starts again on its next decision (0.2 s later)
            Monster.SpeedBoost = 1f;
            Monster.SendToAll(ChannelStop, goalCode);
        }

        void Release()
        {
            if (goalCode >= 0 && claimed.TryGetValue(goalCode, out var c) && c == Monster) claimed.Remove(goalCode);
            goalCode = -1; Monster.SpeedBoost = 1f;
            if (Monster.currentBehaviourStateIndex == 0 && (Monster.currentSearch == null || !Monster.currentSearch.inProgress)) Monster.StartSearch(Monster.transform.position);
        }

        /// <inheritdoc/>
        public override void OnHurt(int damage, PlayerControllerB by)
        {
            if (Monster.IsOwner && channelEnd > 0f) StopChannel();   // a hit breaks its concentration; it comes back later
            FleeOnHit(by);
        }

        // ---------------- going in and out of the facility ----------------
        /// <summary>Owner, while it roams with nobody to follow: now and then it walks to a door and goes through. Nothing
        /// picks the door for being near the crew.</summary>
        bool Wander()
        {
            if (!Plugin.LeaveFacility.Value || Monster.currentBehaviourStateIndex != 0) { door = null; return false; }
            if (door == null)
            {
                if (Time.time < nextDoorThought && !forceDoor) return false;
                nextDoorThought = Time.time + Random.Range(60f, 150f);
                if (!forceDoor && Random.value > Plugin.DoorChance.Value) return false;
                forceDoor = false;   // following its leader through a door
                door = Object.FindObjectsOfType<EntranceTeleport>()
                    .Where(d => d != null && d.isEntranceToBuilding == Monster.isOutside && d.entrancePoint != null && !doorsTried.Contains(d))
                    .OrderBy(d => Vector3.Distance(d.entrancePoint.position, Monster.transform.position)).FirstOrDefault();
                if (door == null) { doorsTried.Clear(); forceDoor = false; nextDoorThought = Time.time + 10f; return false; }
                if (Monster.currentSearch != null && Monster.currentSearch.inProgress) Monster.StopSearch(Monster.currentSearch, true);
            }
            // test run 1: an outside door's entrance point lies off the ground's navigation mesh (on the steps), so the path to
            // it failed and the drone gave up for a minute or more: go to the nearest point on the mesh, and if a door can't
            // be reached, try the next one ten seconds later
            var at = door.entrancePoint.position;
            if (NavMesh.SamplePosition(at, out var onMesh, 4f, NavMesh.AllAreas)) at = onMesh.position;
            if (Vector3.Distance(Monster.transform.position, at) > 2.5f)
            {
                if (!Monster.SetDestinationToPosition(at, checkForPath: true))
                {
                    doorsTried.Add(door); door = null; forceDoor = true;   // the next nearest door, straight away
                    Monster.StartSearch(Monster.transform.position);
                    return false;
                }
                return true;
            }
            doorsTried.Clear();
            var other = Object.FindObjectsOfType<EntranceTeleport>().FirstOrDefault(d => d != null && d.entranceId == door.entranceId && d.isEntranceToBuilding != door.isEntranceToBuilding);
            door = null;
            if (other == null || other.entrancePoint == null) return false;
            Monster.SendToAll(WentThroughDoor, other.entranceId * 2 + (other.isEntranceToBuilding ? 1 : 0));
            return true;   // the search restarts on arrival (ArriveThroughDoor), among the new side's nodes
        }

        /// <summary>Every computer: the drone comes out of the matching door on the other side.</summary>
        void ArriveThroughDoor(int code)
        {
            int id = code / 2; bool toBuildingSide = code % 2 == 1;
            var d = Object.FindObjectsOfType<EntranceTeleport>().FirstOrDefault(e => e != null && e.entranceId == id && e.isEntranceToBuilding == toBuildingSide);
            if (d == null || d.entrancePoint == null) return;
            var at = d.entrancePoint.position;
            if (NavMesh.SamplePosition(at, out var hit, 4f, NavMesh.AllAreas)) at = hit.position;
            bool outside = at.y > -80f;
            Monster.SetEnemyOutside(outside);
            Monster.serverPosition = at;
            Monster.transform.position = at;
            if (Monster.IsOwner && Monster.agent != null && Monster.agent.enabled) Monster.agent.Warp(at);
            // run 2: the search was started before the move, among the old side's nodes, so outside it stood at the door
            if (Monster.IsOwner)
            {
                if (Monster.currentSearch != null && Monster.currentSearch.inProgress) Monster.StopSearch(Monster.currentSearch, true);
                Monster.StartSearch(at);
            }
            // the door creaks on both sides, as when the Masked or a player uses it
            DoorSound(d);
            DoorSound(Object.FindObjectsOfType<EntranceTeleport>().FirstOrDefault(e => e != null && e.entranceId == id && e.isEntranceToBuilding != toBuildingSide));
        }

        /// <summary>This computer: one of the door's own sounds from its entrance point (MaskedPlayerEnemy does the same).</summary>
        static void DoorSound(EntranceTeleport e)
        {
            if (e == null || e.entrancePointAudio == null || e.doorAudios == null || e.doorAudios.Length == 0) return;
            var clip = e.doorAudios[Random.Range(0, e.doorAudios.Length)];
            if (clip == null) return;
            e.entrancePointAudio.PlayOneShot(clip);
            try { WalkieTalkie.TransmitOneShotAudio(e.entrancePointAudio, clip); } catch { }   // the door sound has played; only its echo over walkie-talkies is lost
        }

        // ---------------- messages ----------------
        /// <inheritdoc/>
        public override void OnMessage(int code, int value)
        {
            switch (code)
            {
                case ChannelStart: channelPlayer = value; channelStarted = Time.time; break;
                case ChannelStop: channelPlayer = -1; break;
                case ConvertAsk: if (Monster.IsServer) Convert(value); break;
                case Consume: ConsumeHere(value); break;
                case WentThroughDoor: ArriveThroughDoor(value); break;
            }
        }

        /// <summary>The host: checks the body is still there and there's room, then everyone takes the body away and the
        /// host spawns the new drones where it lay. A networked body (another mod's, or a dead drone) is despawned by the host,
        /// which takes it away for everyone.</summary>
        void Convert(int body)
        {
            int room = RoomFor(Yield(body));
            if (Monster.isEnemyDead || !Usable(body) || room <= 0) { Monster.SendToAll(ChannelStop, body); Release(); return; }
            var at = BodyPos(body);
            string name = NameOf(body);
            var thing = Net(body);
            Monster.SendToAll(Consume, body);   // here too, at once
            // a player's body: DeactivateBody (in ConsumeHere) takes it and its carry object, as in the game's Masked conversion
            if (thing is EnemyAI corpse) RoundManager.Instance.DespawnEnemyOnServer(corpse.NetworkObject);
            else if (thing is GrabbableObject g && g.NetworkObject != null && g.NetworkObject.IsSpawned) g.NetworkObject.Despawn(true);
            for (int i = 0; i < room; i++)
            {
                var offset = Quaternion.Euler(0f, 360f * i / room + Random.Range(0f, 40f), 0f) * Vector3.forward * (room > 1 ? 1.2f : 0f);
                if (!NavMesh.SamplePosition(at + offset, out var hit, 3f, NavMesh.AllAreas) && !NavMesh.SamplePosition(at, out hit, 5f, NavMesh.AllAreas)) continue;
                RoundManager.Instance.SpawnEnemyGameObject(hit.position, Random.Range(0f, 360f), -1, Monster.enemyType);
            }
            Plugin.Log.LogInfo($"A Virox Drone took {name} apart: {room} new drone{(room == 1 ? "" : "s")} ({Alive() + room} alive, {CapText})");
        }

        void ConsumeHere(int body)
        {
            var b = PlayerBody(body);
            if (b == null && Net(body) is RagdollGrabbableObject r) b = r.ragdoll;
            if (b != null && !b.deactivated) b.DeactivateBody(false);
            channelPlayer = -1;
            flashAt = Time.time;
            Monster.PlaySound("burst");   // empty slot until she picks one (plays here only: every computer runs this)
            if (Monster.IsOwner) { channelEnd = -1f; Release(); }
        }

        // ---------------- looks (every computer) ----------------
        /// <inheritdoc/>
        public override void OnUpdate()
        {
            float now = Time.time;
            if (model != null)
            {
                float hover = Plugin.HoverHeight.Value;
                float lift = hover + (hover > 0.05f ? Mathf.Sin(now * 2.1f + phase) * 0.08f : 0f);   // on the floor the walk gives the bob
                if (channelPlayer >= 0) lift += 0.6f * Mathf.Clamp01((now - channelStarted) / 0.8f);
                model.localPosition = modelRest + Vector3.up * lift;
            }
            if (Monster.IsOwner && channelEnd > 0f && Monster.stunNormalizedTimer > 0f) StopChannel();
            GuardMines();
            float glow = 1f + 0.15f * Mathf.Sin(now * 1.3f + phase);
            if (channelPlayer >= 0)
            {
                float k = Mathf.Clamp01((now - channelStarted) / Mathf.Max(0.5f, Plugin.ChannelTime.Value));
                glow = 1.4f + k * 1.6f + Mathf.Sin(now * (8f + 14f * k)) * (0.4f + k);
                Twitch(k);
            }
            float f = now - flashAt;
            if (f < 0.6f) glow += 6f * (1f - f / 0.6f);
            SetGlow(glow);
        }

        /// <summary>While a drone works on it, the body jerks, more and more, and starts to lift.</summary>
        void Twitch(float k)
        {
            if (Time.time < nextTwitch) return;
            nextTwitch = Time.time + Random.Range(0.12f, 0.35f) * (1f - 0.5f * k);
            var body = PlayerBody(channelPlayer);   // only a crew member's ragdoll twitches; other bodies just get the glow
            if (body == null || body.bodyParts == null || body.bodyParts.Length == 0) return;
            var rb = body.bodyParts[Random.Range(0, body.bodyParts.Length)];
            if (rb != null && !rb.isKinematic) rb.AddForce(Random.insideUnitSphere * (1.5f + 2f * k) + Vector3.up * (1f + 3f * k), ForceMode.Impulse);
            if (k > 0.7f) foreach (var r in body.bodyParts) if (r != null && !r.isKinematic) r.AddForce(Vector3.up * 0.6f, ForceMode.Impulse);
        }

        /// <inheritdoc/>
        public override void OnDeath()
        {
            drones.Remove(Monster);
            if (model != null) model.localPosition = modelRest;   // it drops to the floor
            channelPlayer = -1;
            SetGlow(0.15f);   // the glow nearly goes out
            if (light != null) light.enabled = false;
            fightTarget = null; fleeing = false;
            if (Monster.IsOwner) { channelEnd = -1f; if (goalCode >= 0 && claimed.TryGetValue(goalCode, out var c) && c == Monster) claimed.Remove(goalCode); goalCode = -1; }
        }

        // ---------------- glow ----------------
        /// <summary>Finds the glowing materials (the bundle gave them an emissive map, and the framework's material remake kept
        /// it), and adds the small light in the glow's colour.</summary>
        void SetUpGlow()
        {
            block = new MaterialPropertyBlock();
            if (model == null) return;
            foreach (var r in model.GetComponentsInChildren<Renderer>(true))
            {
                var mats = r.sharedMaterials;
                for (int i = 0; i < mats.Length; i++)
                {
                    var m = mats[i];
                    if (m == null) continue;
                    // the glow's colour is kept even when the framework turned the glow map off, so the light still matches
                    if (m.HasProperty("_EmissiveColorLDR")) { var c = m.GetColor("_EmissiveColorLDR"); if (c.maxColorComponent > 0.01f) glowColour = c; }
                    if (!m.HasProperty("_EmissiveColorMap") || m.GetTexture("_EmissiveColorMap") == null) continue;
                    glowing.Add((r, i, m.GetColor("_EmissiveColor")));
                }
            }
            if (glowing.Count == 0 && !warnedNoGlow)
            {
                warnedNoGlow = true;
                Plugin.Log.LogWarning("The Virox Drone's model isn't glowing (the framework's Glow setting, or no glow map in the bundle: see its build report, glow.txt); only its light shows");
            }
            if (!Plugin.GlowLight.Value) return;
            try
            {
                var go = new GameObject("ViroxGlow");
                go.transform.SetParent(model, false);
                go.transform.localPosition = Vector3.up * Mathf.Max(0.2f, (Monster.Type?.Size.y ?? 1f) * 0.5f);
                light = go.AddComponent<Light>();
                light.type = LightType.Point; light.color = glowColour; light.shadows = LightShadows.None; light.range = 4f;
                lightData = go.AddComponent<HDAdditionalLightData>();
                lightData.SetColor(glowColour);
                lightData.SetRange(4f);
                lightData.SetIntensity(Plugin.LightLumens.Value, LightUnit.Lumen);
                lightData.EnableShadows(false);
            }
            catch (System.Exception x) { Plugin.Log.LogWarning("The drone's light couldn't be made: " + x.Message); light = null; lightData = null; }
        }

        void SetGlow(float k)
        {
            float s = Plugin.GlowStrength.Value * k;
            foreach (var (r, i, baseGlow) in glowing)
            {
                if (r == null) continue;
                r.GetPropertyBlock(block, i);
                block.SetColor("_EmissiveColor", baseGlow * s);
                r.SetPropertyBlock(block, i);
            }
            if (lightData != null && light != null && light.enabled)
                lightData.SetIntensity(Plugin.LightLumens.Value * Mathf.Clamp(k, 0f, 4f), LightUnit.Lumen);
        }
    }
}
