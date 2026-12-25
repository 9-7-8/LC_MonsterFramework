using System;
using System.Collections.Generic;
using System.Linq;
using GameNetcodeStuff;
using UnityEngine;

namespace MonsterFramework
{
    /// <summary>The game-side body of every framework monster: a real EnemyAI (so the game, Coroner, Extermination Crew and
    /// other mods treat it as a monster). The owner decides where it goes; every computer moves its model (see
    /// <see cref="Motion"/>) and takes hits. It has no RPCs of its own: it uses the game's (states, hits, kills) and the
    /// framework's named messages.</summary>
    public class MonsterAI : EnemyAI
    {
        /// <summary>Its type (spec and settings).</summary>
        public MonsterType Type { get; private set; }
        /// <summary>Its own mechanic, if the spec gave one.</summary>
        public MonsterMechanic Mechanic { get; private set; }
        /// <summary>Health it started with.</summary>
        public int MaxHealth { get; private set; }
        /// <summary>The player it's after (owner), or null.</summary>
        public PlayerControllerB Target => targetPlayer;

        /// <summary>A flier's movement (<see cref="MonsterSpec.Flies"/>), or null for a walking monster.</summary>
        public Flight Flight { get; private set; }
        bool Custom => Type?.Spec.Behaviour == HuntStyle.Custom;
        bool Flies => Type != null && Type.Spec.Flies;

        /// <summary>Multiplies its speed (1 = normal): for mechanics that speed it up or slow it down. Owner only.</summary>
        public float SpeedBoost { get; set; } = 1f;
        /// <summary>What moves its model on this computer (walk, strike, flinch, death).</summary>
        public Motion Motion { get; private set; }
        internal const int Roam = 0, Chase = 1, Flee = 2;
        const float Sense = 5f;
        float fleeUntil, lostSince, nextHit, nextIdle, preyHitAt;
        bool roared, wasStunned;
        AudioSource loop;

        /// <summary>Unity's Awake: makes the spawned copy a normal, findable object.</summary>
        public override void Awake()
        {
            base.Awake();
            // LethalLib's prefab maker hides its template (hideFlags 61) and every copy inherits that, which keeps a spawned
            // monster out of FindObjectsOfType: other mods looking for monsters wouldn't find it. The copy is a normal object.
            gameObject.hideFlags = HideFlags.None;
            foreach (var t in GetComponentsInChildren<Transform>(true)) t.gameObject.hideFlags = HideFlags.None;
        }

        /// <summary>Unity's Start: finds its type, sets its health, and adds its movement, mechanic and sounds.</summary>
        public override void Start()
        {
            // Unity copies only serialized fields into a spawned copy, so the type is found by the game's own EnemyType
            var timer = System.Diagnostics.Stopwatch.StartNew();
            long glowMs = 0, mechanicMs = 0;
            Type = MonsterType.All.FirstOrDefault(t => t.EnemyType == enemyType);
            if (Type != null) enemyHP = Type.Health.Value;
            // only when a mod has asked for its textures (Api.TexturesOf): any it freed are back before the monster is drawn
            if (Type != null && Type.AssetsAsked) Type.EnsureLoaded();
            MaxHealth = enemyHP;
            base.Start();
            if (Flies)
            {
                // a flier never uses the navigation mesh: its agent stays off (the game would switch it back on every frame;
                // Flight.KeepAgentOff stops that) and Flight moves it
                if (agent != null) agent.enabled = false;
                Flight = gameObject.AddComponent<Flight>();
                Flight.Init(this);
            }
            Motion = gameObject.AddComponent<Motion>();
            Motion.Init(this, transform.Find("Visual"));
            long mark = timer.ElapsedMilliseconds;
            try { Look.FirstSpawn(this); } catch (Exception x) { Plugin.Log.LogWarning($"{Type?.Name}'s glow check: {x.Message}"); }
            glowMs = timer.ElapsedMilliseconds - mark;
            if (Type?.Spec.Mechanic != null)
            {
                mark = timer.ElapsedMilliseconds;
                try { Mechanic = (MonsterMechanic)Activator.CreateInstance(Type.Spec.Mechanic); Mechanic.Monster = this; Mechanic.OnSpawn(); }
                catch (Exception x) { Plugin.Log.LogError($"{Type.Name}'s mechanic failed to start: {x}"); Mechanic = null; }
                mechanicMs = timer.ElapsedMilliseconds - mark;
            }
            if (IsOwner && !Custom && !Flies) StartSearch(transform.position);
            ScheduleIdle();
            StartMoveLoop();
            if (Type != null && Type.Spec.Prey) Prey.Add(this);
            Api.RaiseSpawned(this);
            try { Warmup.FirstSpawnTimed(Type, timer.ElapsedMilliseconds, glowMs, mechanicMs); } catch (Exception) { }   // only a timing line for the log
        }

        float Speed(bool chasing) => (chasing ? Type?.Spec.ChaseSpeed ?? 6f : Type?.Spec.Speed ?? 3.5f) * (Type?.Speed.Value ?? 1f) * SpeedBoost;

        /// <summary>Every frame, every computer: sounds and the mechanic; on the owner, its speed.</summary>
        public override void Update()
        {
            base.Update();
            if (isEnemyDead) { if (loop != null && loop.isPlaying) loop.Stop(); return; }
            UpdateSounds();
            try { Mechanic?.OnUpdate(); } catch (Exception x) { Plugin.Log.LogWarning($"{Type?.Name}'s mechanic: {x.Message}"); }
            if (!IsOwner) return;
            if (nextIdle > 0f && Time.time >= nextIdle) { ScheduleIdle(); if (stunNormalizedTimer <= 0f) PlaySound(MonsterSounds.Idle); }
            if (Flies) return;   // Flight sets its own speed
            if (stunNormalizedTimer > 0f) { agent.speed = 0f; return; }
            agent.speed = currentBehaviourStateIndex == Roam && Type?.Spec.Behaviour == HuntStyle.Ambusher ? 0f : Speed(currentBehaviourStateIndex != Roam);
        }

        /// <summary>The game's decision step (owner): roam, chase or flee by its <see cref="HuntStyle"/>, then the mechanic's turn.</summary>
        public override void DoAIInterval()
        {
            // a monster that slipped off the navigation mesh (spawned at its edge, pushed) is put back on the nearest point,
            // or the game can't move it and logs an error every time
            if (agent != null && agent.enabled && !agent.isOnNavMesh && !isEnemyDead
                && UnityEngine.AI.NavMesh.SamplePosition(transform.position, out var hit, 4f, UnityEngine.AI.NavMesh.AllAreas))
                agent.Warp(hit.position);
            if (Flies) moveTowardsDestination = false;   // the game's own step would ask the (switched off) agent for a path
            base.DoAIInterval();
            if (isEnemyDead || StartOfRound.Instance.allPlayersDead) return;
            if (Type != null && Type.Spec.Prey) PreyContact();   // even while stunned: a hunter next to it still bites
            if (stunNormalizedTimer > 0f) return;
            if (Custom)
            {
                try { Mechanic?.OnOwnerInterval(); } catch (Exception x) { Plugin.Log.LogWarning($"{Type?.Name}'s mechanic: {x.Message}"); }
                return;
            }
            var spec = Type?.Spec;
            float sight = spec?.SightRange ?? 20f;
            switch (currentBehaviourStateIndex)
            {
                case Roam:
                    {
                        if (spec?.Behaviour == HuntStyle.Neutral) break;   // leaves everyone alone until hurt (HitEnemy)
                        var seen = CheckLineOfSightForPlayer(70f, (int)sight, 2);
                        if (spec?.Behaviour == HuntStyle.Ambusher)
                        {
                            // waits still: a player close by, or in sight and near, sets it off
                            var near = StartOfRound.Instance.allPlayerScripts.FirstOrDefault(p => PlayerIsTargetable(p) && Vector3.Distance(p.transform.position, transform.position) < 6f);
                            if (near == null && seen != null && Vector3.Distance(seen.transform.position, transform.position) < 12f) near = seen;
                            if (near != null) Begin(near);
                            break;
                        }
                        // it also notices anyone close by, whichever way it faces
                        if (seen == null) seen = StartOfRound.Instance.allPlayerScripts.FirstOrDefault(p => PlayerIsTargetable(p) && Vector3.Distance(p.transform.position, transform.position) < Sense);
                        if (seen != null) Begin(seen);
                        else if (spec == null || !spec.Prey) Prey.Steer(this, sight);   // nobody in sight: goes for prey it can see
                        break;
                    }
                case Chase:
                    {
                        if (targetPlayer == null || !PlayerIsTargetable(targetPlayer)) { Lose(); break; }
                        bool sees = CheckLineOfSightForPosition(targetPlayer.gameplayCamera.transform.position, 120f, (int)sight + 10, 2f);
                        if (sees) lostSince = Time.time;
                        else if (Time.time - lostSince > (spec?.LoseSightAfter ?? 6f)) { Lose(); break; }
                        SetDestinationToPosition(targetPlayer.transform.position, checkForPath: false);
                        movingTowardsTargetPlayer = true;
                        break;
                    }
                case Flee:
                    {
                        if (Time.time > fleeUntil) { SwitchToBehaviourState(Roam); StartSearch(transform.position); break; }
                        if (fleeTo == null) fleeTo = FleeNode(targetPlayer != null ? targetPlayer.transform.position : transform.position - transform.forward);
                        if (fleeTo != null) SetDestinationToPosition(fleeTo.position);
                        break;
                    }
            }
            try { Mechanic?.OnOwnerInterval(); } catch (Exception x) { Plugin.Log.LogWarning($"{Type?.Name}'s mechanic: {x.Message}"); }
        }

        /// <summary>Owner, prey only: a hunter standing right next to it takes a hit off it, at most once per PreyHitEvery (the
        /// same timer as <see cref="OnCollideWithEnemy"/>). The collision alone isn't enough: a hovering or small model's
        /// collider can stay clear of a hunter that has reached it (Virox Drone test run 1: a Thumper stood 1.7 m off for
        /// 30 s and never hurt it).</summary>
        void PreyContact()
        {
            if (Time.time < preyHitAt || RoundManager.Instance == null) return;
            var me = transform.position;
            foreach (var e in RoundManager.Instance.SpawnedEnemies)
            {
                if (e == null || e == this || e.isEnemyDead || e.isOutside != isOutside) continue;
                var at = e.transform.position;
                if (Mathf.Abs(at.y - me.y) > 2.5f) continue;
                float reach = 1.2f + (e.agent != null ? e.agent.radius : 0.5f) + (agent != null ? agent.radius : 0.3f);
                if (new Vector2(at.x - me.x, at.z - me.z).magnitude > reach || !Prey.IsHunter(e)) continue;
                preyHitAt = Time.time + Mathf.Max(0.2f, Type.Spec.PreyHitEvery);
                Api.Damage(this, 1, null);
                return;
            }
        }

        Transform fleeTo;

        /// <summary>Somewhere to run to: the farthest spot from the danger that lies on this side of it and whose path never
        /// comes closer to the danger than the monster is now (self-test run 9: the skulker ran 6.3 m -> 4.9 m because the
        /// way to its spot led past the player).</summary>
        Transform FleeNode(Vector3 from)
        {
            var away = transform.position - from; away.y = 0f;
            if (away.sqrMagnitude < 0.01f) away = -transform.forward;
            float now = Vector3.Distance(transform.position, from);
            var cands = new List<(Transform n, float d)>();
            foreach (var n in allAINodes)
            {
                if (n == null) continue;
                var to = n.transform.position - transform.position; to.y = 0f;
                if (to.sqrMagnitude < 9f || Vector3.Dot(to.normalized, away.normalized) < 0.3f) continue;
                float d = Vector3.Distance(n.transform.position, from);
                if (d < 60f) cands.Add((n.transform, d));
            }
            Transform first = null;
            var path = new UnityEngine.AI.NavMeshPath();
            foreach (var (n, d) in cands.OrderByDescending(c => c.d).Take(12))
            {
                if (first == null) first = n;
                if (agent == null || !agent.isOnNavMesh || !agent.CalculatePath(n.position, path) || path.status != UnityEngine.AI.NavMeshPathStatus.PathComplete) continue;
                bool ok = true;
                var c = path.corners;
                for (int i = 1; i < c.Length && ok; i++)
                    for (int k = 1; k <= 4; k++)   // along each leg, not only at its corners
                        if (Vector3.Distance(Vector3.Lerp(c[i - 1], c[i], k / 4f), from) < now - 0.5f) { ok = false; break; }
                if (ok) return n;
            }
            return first != null ? first : ChooseFarthestNodeFromPosition(from);
        }

        void Begin(PlayerControllerB p)
        {
            targetPlayer = p;
            lostSince = Time.time;
            if (currentSearch.inProgress) StopSearch(currentSearch);
            SwitchToBehaviourState(Chase);
            if (!roared) { roared = true; PlaySound(MonsterSounds.Notice); }
        }

        void Lose()
        {
            targetPlayer = null; movingTowardsTargetPlayer = false; roared = false;
            SwitchToBehaviourState(Roam);
            StartSearch(transform.position);
        }

        /// <summary>On the touching player's computer: a hit, at most once per cooldown.</summary>
        public override void OnCollideWithPlayer(Collider other)
        {
            base.OnCollideWithPlayer(other);
            if (Time.time < nextHit) return;
            var p = MeetsStandardPlayerCollisionConditions(other);
            if (p == null) return;
            int damage = Type?.Damage.Value ?? 30;
            if (damage <= 0) return;
            try { if (Mechanic != null && !Mechanic.OnHitPlayer(p, ref damage)) return; } catch (Exception x) { Plugin.Log.LogWarning($"{Type?.Name}'s mechanic: {x.Message}"); }
            nextHit = Time.time + (Type?.Spec.AttackCooldown ?? 1.2f);
            Hooks.BeforePlayerHit(this, p, damage);
            Motion?.Lunge();
            Net.Lunge(this);
            PlaySound(MonsterSounds.Attack);   // the hit happens on the hit player's computer; everyone hears it
            var push = (p.transform.position - transform.position); push.y = 0f;
            p.DamagePlayer(damage, true, true, CauseOfDeath.Mauling, 0, false, push.normalized * 6f);
            Api.RaisePlayerHit(this, p, damage);
        }

        /// <summary>The shared damage system: every computer takes the hit (the game sends hits to everyone); the owner
        /// ends its life.</summary>
        public override void HitEnemy(int force = 1, PlayerControllerB playerWhoHit = null, bool playHitSFX = false, int hitID = -1)
        {
            base.HitEnemy(force, playerWhoHit, playHitSFX, hitID);
            if (isEnemyDead) return;
            int dmg = Mathf.Max(1, force);
            enemyHP -= dmg;
            Motion?.Flinch();
            // every computer takes the hit, so every computer plays it: the variant comes from the health left (the same everywhere)
            PlayLocal(Type?.Sounds?.IndexOf(MonsterSounds.Hurt) ?? -1, enemyHP + 7 * MaxHealth);
            try { Mechanic?.OnHurt(dmg, playerWhoHit); } catch (Exception x) { Plugin.Log.LogWarning($"{Type?.Name}'s mechanic: {x.Message}"); }
            Api.RaiseHurt(this, dmg, playerWhoHit);
            if (!IsOwner) return;
            if (enemyHP <= 0) { KillEnemyOnOwnerClient(); return; }
            if (Custom) return;   // its mechanic decides what a hit makes it do (OnHurt)
            if (playerWhoHit != null && currentBehaviourStateIndex == Roam) Begin(playerWhoHit);
            // a neutral monster goes after whoever hurt it last
            else if (playerWhoHit != null && Type?.Spec.Behaviour == HuntStyle.Neutral && currentBehaviourStateIndex == Chase && targetPlayer != playerWhoHit) { targetPlayer = playerWhoHit; lostSince = Time.time; }
            if (Type?.Spec.Behaviour == HuntStyle.Skittish) { fleeUntil = Time.time + 4f; fleeTo = null; movingTowardsTargetPlayer = false; if (playerWhoHit != null) targetPlayer = playerWhoHit; SwitchToBehaviourState(Flee); }
        }

        /// <summary>The game's death call (every computer): the model's death, the death sound and the mechanic's OnDeath.</summary>
        public override void KillEnemy(bool destroy = false)
        {
            base.KillEnemy(destroy);
            if (!isEnemyDead) return;
            Motion?.Die();
            Prey.Remove(this);
            PlayLocal(Type?.Sounds?.IndexOf(MonsterSounds.Die) ?? -1, (int)(NetworkObjectId % 997));
            try { Mechanic?.OnDeath(); } catch (Exception x) { Plugin.Log.LogWarning($"{Type?.Name}'s mechanic: {x.Message}"); }
            Api.RaiseKilled(this);
        }

        /// <summary>Owner only: makes it go after this player now, as if it had just spotted them (for mechanics, such as a
        /// neutral monster blaming a player for a blast). Does nothing to a dead or stunned monster.</summary>
        public void Provoke(PlayerControllerB player)
        {
            if (!IsOwner || isEnemyDead || player == null || !PlayerIsTargetable(player)) return;
            if (currentBehaviourStateIndex == Chase) { targetPlayer = player; lostSince = Time.time; return; }
            Begin(player);
        }

        /// <summary>The frame it was last hurt by an explosion (the game's blast code; owner only), or -1.</summary>
        public int LastExplosionFrame { get; private set; } = -1;

        /// <summary>The game's blast code (Landmine.SpawnExplosion) calls this on the owner right after the blast's hits.</summary>
        public override void HitFromExplosion(float distance)
        {
            base.HitFromExplosion(distance);
            LastExplosionFrame = Time.frameCount;
            if (isEnemyDead) return;
            try { Mechanic?.OnExplosion(distance); } catch (Exception x) { Plugin.Log.LogWarning($"{Type?.Name}'s mechanic: {x.Message}"); }
        }

        /// <summary>Unity's OnDestroy: it leaves the list of prey.</summary>
        public override void OnDestroy()
        {
            Prey.Remove(this);
            base.OnDestroy();
        }

        /// <summary>Prey only (<see cref="MonsterSpec.Prey"/>), on its owner: a hunting monster touching it costs it a hit,
        /// at most once per <see cref="MonsterSpec.PreyHitEvery"/>. Monsters that already hurt what they bump into (the game's
        /// own code) hurt it as well, through <see cref="HitEnemy"/>.</summary>
        public override void OnCollideWithEnemy(Collider other, EnemyAI collidedEnemy = null)
        {
            base.OnCollideWithEnemy(other, collidedEnemy);
            if (!IsOwner || isEnemyDead || Type == null || !Type.Spec.Prey || collidedEnemy == null || collidedEnemy.isEnemyDead) return;
            if (Time.time < preyHitAt || !Prey.IsHunter(collidedEnemy) || !Prey.HuntedBy(this, collidedEnemy)) return;
            if (Type.Spec.PreyHitEvery <= 0f)
            {
                preyHitAt = Time.time + 0.2f;
                try { Mechanic?.OnTouchedByHunter(collidedEnemy); } catch (Exception x) { Plugin.Log.LogWarning($"{Type?.Name}'s mechanic: {x.Message}"); }
                return;
            }
            preyHitAt = Time.time + Mathf.Max(0.2f, Type.Spec.PreyHitEvery);
            Api.Damage(this, 1, null);
        }

        // ---------------- sounds ----------------
        /// <summary>The move loop (every computer): on while it moves, louder the faster it goes.</summary>
        void StartMoveLoop()
        {
            int evt = Type?.Sounds?.IndexOf(MonsterSounds.Move) ?? -1;
            if (evt < 0 || creatureVoice == null) return;
            var go = new GameObject("MoveLoop");
            go.transform.SetParent(transform, false);
            loop = go.AddComponent<AudioSource>();
            loop.clip = Type.Sounds.Clip(evt, (int)(NetworkObjectId % 97));
            loop.loop = true; loop.playOnAwake = false; loop.spatialBlend = 1f; loop.rolloffMode = AudioRolloffMode.Linear;
            loop.maxDistance = creatureSFX != null ? creatureSFX.maxDistance : 30f; loop.dopplerLevel = 0f;
            loop.outputAudioMixerGroup = creatureVoice.outputAudioMixerGroup;
            loop.volume = 0f;
            loop.time = UnityEngine.Random.Range(0f, Mathf.Max(0f, loop.clip.length - 0.1f));   // two side by side don't hum in step
            loop.Play();
        }

        /// <summary>Every computer, every frame: the move loop's volume, and the stun sound when a stun starts.</summary>
        void UpdateSounds()
        {
            bool stunned = stunNormalizedTimer > 0f;
            if (stunned && !wasStunned) PlayLocal(Type?.Sounds?.IndexOf(MonsterSounds.Stun) ?? -1, enemyHP + 3);
            wasStunned = stunned;
            if (loop == null) return;
            float speed = Motion != null ? Motion.Speed : 0f;
            float want = stunned ? 0f : Mathf.Lerp(0.35f, 1f, Mathf.Clamp01(speed / 4f)) * (Type?.SoundVolume?.Value ?? 1f);
            loop.volume = Mathf.MoveTowards(loop.volume, want, Time.deltaTime * 2f);
        }

        void ScheduleIdle()
        {
            var spec = Type?.Spec;
            if (spec == null || spec.IdleEvery <= 0f || Type.Sounds == null || !Type.Sounds.Has(MonsterSounds.Idle)) { nextIdle = 0f; return; }
            nextIdle = Time.time + UnityEngine.Random.Range(spec.IdleEvery, Mathf.Max(spec.IdleEvery, spec.IdleEveryMax));
        }

        /// <summary>Plays one of its sounds by event name (idle, notice, attack, hurt, die or its own), from the monster, for
        /// everyone. Call it on any computer, once: it picks the clip and tells the others. Does nothing if it has no such sound.</summary>
        public void PlaySound(string soundEvent)
        {
            int evt = Type?.Sounds?.IndexOf(soundEvent) ?? -1;
            if (evt < 0) return;
            int clip = UnityEngine.Random.Range(0, Type.Sounds.Count(evt));
            PlayLocal(evt, clip);
            Net.Sound(this, evt, clip);
        }

        /// <summary>Plays a sound on this computer only (every computer calls it for things every computer sees).</summary>
        internal void PlayLocal(int evt, int clip)
        {
            var set = Type?.Sounds;
            var c = set?.Clip(evt, clip);
            if (c == null) return;
            string name = set.Events[evt];
            // body sounds (a strike, a hit) from the body, the rest from its voice
            var src = name == MonsterSounds.Attack || name == MonsterSounds.Hurt ? creatureSFX : creatureVoice;
            if (src == null) return;
            float vol = Type.SoundVolume?.Value ?? 1f;
            if (vol <= 0f) return;
            src.PlayOneShot(c, vol);
            try { WalkieTalkie.TransmitOneShotAudio(src, c, vol); } catch { }   // the sound itself has played; only its echo over walkie-talkies is lost
            if (Type.Spec.SoundsAttractMonsters && RoundManager.Instance != null)
                RoundManager.Instance.PlayAudibleNoise(transform.position, Type.Spec.SoundRange * 0.6f, 0.6f, 0, false, 0);
        }

        // ---------------- mechanic messages ----------------
        /// <summary>Sends two numbers to this monster's mechanic on every computer (this one too): <see cref="MonsterMechanic.OnMessage"/>.</summary>
        public void SendToAll(int code, int value) { Net.Mech(this, code, value, toServerOnly: false); }
        /// <summary>Sends two numbers to this monster's mechanic on the host only (straight away if this is the host).</summary>
        public void SendToServer(int code, int value) { Net.Mech(this, code, value, toServerOnly: true); }

        internal void Deliver(int code, int value)
        {
            try { Mechanic?.OnMessage(code, value); } catch (Exception x) { Plugin.Log.LogWarning($"{Type?.Name}'s mechanic: {x.Message}"); }
        }
    }
}
