using System.Collections.Generic;
using System.Linq;
using GameNetcodeStuff;
using MonsterFramework;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.Rendering.HighDefinition;

namespace ViroxDrone
{
    /// <summary>The Virox Drone's own mechanic. Her lore: the first, failed version of the Company's workers, slow and dumb,
    /// dumped on these moons; tragic more than scary, dangerous only in numbers.
    /// - Resurrection: a drone that finds a dead crew member's body hovers over it for a few seconds (the body twitches), then
    ///   the body is gone and new drones stand where it lay (DronesPerBody, capped by MaxDrones). Hitting or stunning the
    ///   drone, or picking the body up, stops it. The owner decides; the host checks and spawns; everyone sees it.
    /// - Wandering: like the Masked it goes in and out of the facility through its doors, but nothing leads it to the crew:
    ///   it only follows someone it sees, slowly, and gives up once they're out of sight (LoseSightAfter in the spec).
    /// - Looks: it hovers, its glow breathes, brightens while it works on a body and flashes when it's done; a small light.
    /// - New drones don't sting for their first two seconds.
    /// Messages (MonsterAI.SendToAll / SendToServer): codes below, the value is the dead player's index or a door's id.</summary>
    public class ViroxDroneMechanic : MonsterMechanic
    {
        const int ChannelStart = 1, ChannelStop = 2, ConvertAsk = 3, Consume = 4, WentThroughDoor = 5;
        const int FleeState = 2;   // the framework's Flee state: never fight it

        // every computer
        static readonly List<MonsterAI> drones = new List<MonsterAI>();
        // the owner's (usually the host's): bodies seen, and which drone has claimed which body
        static readonly Dictionary<DeadBodyInfo, float> firstSeen = new Dictionary<DeadBodyInfo, float>();
        static readonly Dictionary<DeadBodyInfo, MonsterAI> claimed = new Dictionary<DeadBodyInfo, MonsterAI>();

        float bornAt;
        // owner
        DeadBodyInfo goal; int goalPlayer = -1; float channelEnd = -1f, rechannelAt;
        readonly HashSet<DeadBodyInfo> unreachable = new HashSet<DeadBodyInfo>();
        EntranceTeleport door; float nextDoorThought;
        // every computer: looks
        int channelPlayer = -1; float channelStarted, nextTwitch, flashAt = -10f, phase;
        Transform model; Vector3 modelRest;
        readonly List<(Renderer r, int i, Color baseGlow)> glowing = new List<(Renderer, int, Color)>();
        MaterialPropertyBlock block;
        static bool warnedNoGlow;
        Light light; HDAdditionalLightData lightData; Color glowColour = new Color(0.4f, 1f, 0.7f);

        static int Alive() { drones.RemoveAll(d => d == null || d.isEnemyDead); return drones.Count; }
        static PlayerControllerB[] Players => StartOfRound.Instance != null ? StartOfRound.Instance.allPlayerScripts : new PlayerControllerB[0];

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

        public override bool OnHitPlayer(PlayerControllerB player, ref int damage) => Time.time - bornAt > 2f;

        // ---------------- the owner's decisions (five times a second) ----------------
        public override bool OnOwnerInterval()
        {
            if (Monster.isEnemyDead) return false;
            if (Monster.currentBehaviourStateIndex == FleeState) { if (channelEnd > 0f) StopChannel(); return false; }
            if (channelEnd > 0f)
            {
                if (!Usable(goal)) { StopChannel(); Release(); return false; }
                Monster.SetDestinationToPosition(BodyPos(goal));
                if (Time.time >= channelEnd) { channelEnd = -1f; Monster.SendToServer(ConvertAsk, goalPlayer); }
                return true;
            }
            if (goal != null)
            {
                if (!Usable(goal) || Alive() >= Plugin.MaxDrones.Value) { Release(); return false; }
                var at = BodyPos(goal);
                if (Vector3.Distance(Monster.transform.position, at) < 1.8f) { if (Time.time >= rechannelAt) StartChannel(); return true; }
                if (!Monster.SetDestinationToPosition(at, checkForPath: true)) { unreachable.Add(goal); Release(); return false; }
                Monster.movingTowardsTargetPlayer = false;   // the body comes before any player it was following
                return true;
            }
            if (Plugin.DronesPerBody.Value > 0 && Time.time - bornAt > 3f && Alive() < Plugin.MaxDrones.Value)
            {
                var body = FindBody(out int index);
                if (body != null)
                {
                    goal = body; goalPlayer = index; claimed[body] = Monster;
                    door = null;
                    if (Monster.currentSearch != null && Monster.currentSearch.inProgress) Monster.StopSearch(Monster.currentSearch, true);
                    return true;
                }
            }
            return Wander();
        }

        DeadBodyInfo FindBody(out int index)
        {
            index = -1;
            foreach (var k in firstSeen.Keys.Where(k => k == null).ToList()) firstSeen.Remove(k);
            foreach (var k in claimed.Keys.Where(k => k == null).ToList()) claimed.Remove(k);
            DeadBodyInfo best = null; float bestD = Plugin.NoticeRange.Value;
            var players = Players;
            for (int i = 0; i < players.Length; i++)
            {
                var p = players[i];
                if (p == null || !p.isPlayerDead) continue;
                var b = p.deadBody;
                if (!Usable(b) || unreachable.Contains(b)) continue;
                if (claimed.TryGetValue(b, out var c) && c != null && c != Monster && !c.isEnemyDead) continue;
                if (!firstSeen.TryGetValue(b, out float seen)) { firstSeen[b] = Time.time; continue; }
                if (Time.time - seen < Plugin.NoticeDelay.Value) continue;
                var at = BodyPos(b);
                if ((at.y > -80f) != Monster.isOutside) continue;   // the game's own test for outside
                float d = Vector3.Distance(Monster.transform.position, at);
                if (d < bestD) { best = b; bestD = d; index = i; }
            }
            return best;
        }

        /// <summary>A body that's still lying there: not taken apart, not in the ship, not carried by a player or a monster.</summary>
        static bool Usable(DeadBodyInfo b) => b != null && !b.deactivated && b.gameObject.activeInHierarchy && !b.isInShip
            && b.attachedTo == null && (b.grabBodyObject == null || !b.grabBodyObject.isHeld);

        static Vector3 BodyPos(DeadBodyInfo b)
        {
            if (b.bodyParts == null || b.bodyParts.Length == 0) return b.transform.position;
            var sum = Vector3.zero; int n = 0;
            foreach (var r in b.bodyParts) if (r != null) { sum += r.position; n++; }
            return n > 0 ? sum / n : b.transform.position;
        }

        /// <summary>Seconds a drone waits before it goes back to a body after a hit or stun broke its channel.</summary>
        const float Interrupted = 3f;

        void StartChannel()
        {
            channelEnd = Time.time + Plugin.ChannelTime.Value;
            Monster.SpeedBoost = 0f;
            Monster.SendToAll(ChannelStart, goalPlayer);
            Monster.PlaySound("resurrect");
        }

        void StopChannel()
        {
            channelEnd = -1f;
            rechannelAt = Time.time + Interrupted;   // without this pause it starts again on its next decision (0.2 s later)
            Monster.SpeedBoost = 1f;
            Monster.SendToAll(ChannelStop, goalPlayer);
        }

        void Release()
        {
            if (goal != null && claimed.TryGetValue(goal, out var c) && c == Monster) claimed.Remove(goal);
            goal = null; goalPlayer = -1; Monster.SpeedBoost = 1f;
            if (Monster.currentBehaviourStateIndex == 0 && (Monster.currentSearch == null || !Monster.currentSearch.inProgress)) Monster.StartSearch(Monster.transform.position);
        }

        public override void OnHurt(int damage, PlayerControllerB by)
        {
            if (Monster.IsOwner && channelEnd > 0f) StopChannel();   // a hit breaks its concentration; it comes back later
        }

        // ---------------- going in and out of the facility ----------------
        /// <summary>Owner, while it roams with nobody to follow: now and then it walks to a door and goes through. Nothing
        /// picks the door for being near the crew.</summary>
        bool Wander()
        {
            if (!Plugin.LeaveFacility.Value || Monster.currentBehaviourStateIndex != 0) { door = null; return false; }
            if (door == null)
            {
                if (Time.time < nextDoorThought) return false;
                nextDoorThought = Time.time + Random.Range(60f, 150f);
                if (Random.value > Plugin.DoorChance.Value) return false;
                door = Object.FindObjectsOfType<EntranceTeleport>()
                    .Where(d => d != null && d.isEntranceToBuilding == Monster.isOutside && d.entrancePoint != null)
                    .OrderBy(d => Vector3.Distance(d.entrancePoint.position, Monster.transform.position)).FirstOrDefault();
                if (door == null) return false;
                if (Monster.currentSearch != null && Monster.currentSearch.inProgress) Monster.StopSearch(Monster.currentSearch, true);
            }
            var at = door.entrancePoint.position;
            if (Vector3.Distance(Monster.transform.position, at) > 2f)
            {
                if (!Monster.SetDestinationToPosition(at, checkForPath: true)) { door = null; Monster.StartSearch(Monster.transform.position); return false; }
                return true;
            }
            var other = Object.FindObjectsOfType<EntranceTeleport>().FirstOrDefault(d => d != null && d.entranceId == door.entranceId && d.isEntranceToBuilding != door.isEntranceToBuilding);
            door = null;
            if (other == null || other.entrancePoint == null) return false;
            Monster.SendToAll(WentThroughDoor, other.entranceId * 2 + (other.isEntranceToBuilding ? 1 : 0));
            Monster.StartSearch(Monster.transform.position);
            return true;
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
            try { WalkieTalkie.TransmitOneShotAudio(e.entrancePointAudio, clip); } catch { }
        }

        // ---------------- messages ----------------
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
        /// host spawns the new drones where it lay.</summary>
        void Convert(int player)
        {
            var players = Players;
            var body = player >= 0 && player < players.Length ? players[player].deadBody : null;
            int room = Mathf.Min(Plugin.DronesPerBody.Value, Plugin.MaxDrones.Value - Alive());
            if (Monster.isEnemyDead || !Usable(body) || room <= 0) { Monster.SendToAll(ChannelStop, player); Release(); return; }
            var at = BodyPos(body);
            Monster.SendToAll(Consume, player);   // here too, at once
            // the carry object goes with the body: DeactivateBody (in ConsumeHere) handles it, as in the game's Masked conversion
            for (int i = 0; i < room; i++)
            {
                var offset = Quaternion.Euler(0f, 360f * i / room + Random.Range(0f, 40f), 0f) * Vector3.forward * 1.2f;
                if (!NavMesh.SamplePosition(at + offset, out var hit, 3f, NavMesh.AllAreas) && !NavMesh.SamplePosition(at, out hit, 5f, NavMesh.AllAreas)) continue;
                RoundManager.Instance.SpawnEnemyGameObject(hit.position, Random.Range(0f, 360f), -1, Monster.enemyType);
            }
            Plugin.Log.LogInfo($"A Virox Drone took {players[player].playerUsername}'s body apart: {room} new drones ({Alive() + room} alive, at most {Plugin.MaxDrones.Value})");
        }

        void ConsumeHere(int player)
        {
            var players = Players;
            var body = player >= 0 && player < players.Length ? players[player].deadBody : null;
            if (body != null && !body.deactivated) body.DeactivateBody(false);
            channelPlayer = -1;
            flashAt = Time.time;
            Monster.PlaySound("burst");   // empty slot until she picks one (plays here only: every computer runs this)
            if (Monster.IsOwner) { channelEnd = -1f; Release(); }
        }

        // ---------------- looks (every computer) ----------------
        public override void OnUpdate()
        {
            float now = Time.time;
            if (model != null)
            {
                float lift = Plugin.HoverHeight.Value + Mathf.Sin(now * 2.1f + phase) * 0.08f;
                if (channelPlayer >= 0) lift += 0.6f * Mathf.Clamp01((now - channelStarted) / 0.8f);
                model.localPosition = modelRest + Vector3.up * lift;
            }
            if (Monster.IsOwner && channelEnd > 0f && Monster.stunNormalizedTimer > 0f) StopChannel();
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
            var players = Players;
            var body = channelPlayer < players.Length ? players[channelPlayer].deadBody : null;
            if (body == null || body.bodyParts == null || body.bodyParts.Length == 0) return;
            var rb = body.bodyParts[Random.Range(0, body.bodyParts.Length)];
            if (rb != null && !rb.isKinematic) rb.AddForce(Random.insideUnitSphere * (1.5f + 2f * k) + Vector3.up * (1f + 3f * k), ForceMode.Impulse);
            if (k > 0.7f) foreach (var r in body.bodyParts) if (r != null && !r.isKinematic) r.AddForce(Vector3.up * 0.6f, ForceMode.Impulse);
        }

        public override void OnDeath()
        {
            drones.Remove(Monster);
            if (model != null) model.localPosition = modelRest;   // it drops to the floor
            channelPlayer = -1;
            SetGlow(0.15f);   // the glow nearly goes out
            if (light != null) light.enabled = false;
            if (Monster.IsOwner) { channelEnd = -1f; if (goal != null && claimed.TryGetValue(goal, out var c) && c == Monster) claimed.Remove(goal); goal = null; }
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
