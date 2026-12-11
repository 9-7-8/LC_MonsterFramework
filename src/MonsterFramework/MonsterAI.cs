using System;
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

        /// <summary>Multiplies its speed (1 = normal): for mechanics that speed it up or slow it down. Owner only.</summary>
        public float SpeedBoost { get; set; } = 1f;
        internal Motion Motion;
        internal const int Roam = 0, Chase = 1, Flee = 2;
        const float Sense = 5f;
        float fleeUntil, lostSince, nextHit;
        bool roared;

        public override void Awake()
        {
            base.Awake();
            // LethalLib's prefab maker hides its template (hideFlags 61) and every copy inherits that, which keeps a spawned
            // monster out of FindObjectsOfType: other mods looking for monsters wouldn't find it. The copy is a normal object.
            gameObject.hideFlags = HideFlags.None;
            foreach (var t in GetComponentsInChildren<Transform>(true)) t.gameObject.hideFlags = HideFlags.None;
        }

        public override void Start()
        {
            // Unity copies only serialized fields into a spawned copy, so the type is found by the game's own EnemyType
            Type = MonsterType.All.FirstOrDefault(t => t.EnemyType == enemyType);
            if (Type != null) enemyHP = Type.Health.Value;
            MaxHealth = enemyHP;
            base.Start();
            Motion = gameObject.AddComponent<Motion>();
            Motion.Init(this, transform.Find("Visual"));
            if (Type?.Spec.Mechanic != null)
            {
                try { Mechanic = (MonsterMechanic)Activator.CreateInstance(Type.Spec.Mechanic); Mechanic.Monster = this; Mechanic.OnSpawn(); }
                catch (Exception x) { Plugin.Log.LogError($"{Type.Name}'s mechanic failed to start: {x}"); Mechanic = null; }
            }
            if (IsOwner) StartSearch(transform.position);
            Api.RaiseSpawned(this);
        }

        float Speed(bool chasing) => (chasing ? Type?.Spec.ChaseSpeed ?? 6f : Type?.Spec.Speed ?? 3.5f) * (Type?.Speed.Value ?? 1f) * SpeedBoost;

        public override void Update()
        {
            base.Update();
            if (isEnemyDead) return;
            try { Mechanic?.OnUpdate(); } catch (Exception x) { Plugin.Log.LogWarning($"{Type?.Name}'s mechanic: {x.Message}"); }
            if (!IsOwner) return;
            if (stunNormalizedTimer > 0f) { agent.speed = 0f; return; }
            agent.speed = currentBehaviourStateIndex == Roam && Type?.Spec.Behaviour == HuntStyle.Ambusher ? 0f : Speed(currentBehaviourStateIndex != Roam);
        }

        public override void DoAIInterval()
        {
            // a monster that slipped off the navigation mesh (spawned at its edge, pushed) is put back on the nearest point,
            // or the game can't move it and logs an error every time
            if (agent != null && agent.enabled && !agent.isOnNavMesh && !isEnemyDead
                && UnityEngine.AI.NavMesh.SamplePosition(transform.position, out var hit, 4f, UnityEngine.AI.NavMesh.AllAreas))
                agent.Warp(hit.position);
            base.DoAIInterval();
            if (isEnemyDead || StartOfRound.Instance.allPlayersDead || stunNormalizedTimer > 0f) return;
            var spec = Type?.Spec;
            float sight = spec?.SightRange ?? 20f;
            switch (currentBehaviourStateIndex)
            {
                case Roam:
                {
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
                    break;
                }
                case Chase:
                {
                    if (targetPlayer == null || !PlayerIsTargetable(targetPlayer)) { Lose(); break; }
                    bool sees = CheckLineOfSightForPosition(targetPlayer.gameplayCamera.transform.position, 120f, (int)sight + 10, 2f);
                    if (sees) lostSince = Time.time;
                    else if (Time.time - lostSince > 6f) { Lose(); break; }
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

        Transform fleeTo;

        /// <summary>Somewhere to run to: the farthest spot from the danger that lies on this side of it (never past it).</summary>
        Transform FleeNode(Vector3 from)
        {
            var away = transform.position - from; away.y = 0f;
            if (away.sqrMagnitude < 0.01f) away = -transform.forward;
            Transform best = null; float bestD = 0f;
            foreach (var n in allAINodes)
            {
                if (n == null) continue;
                var to = n.transform.position - transform.position; to.y = 0f;
                if (to.sqrMagnitude < 9f || Vector3.Dot(to.normalized, away.normalized) < 0.3f) continue;
                float d = Vector3.Distance(n.transform.position, from);
                if (d > bestD && d < 60f) { bestD = d; best = n.transform; }
            }
            return best != null ? best : ChooseFarthestNodeFromPosition(from);
        }

        void Begin(PlayerControllerB p)
        {
            targetPlayer = p;
            lostSince = Time.time;
            if (currentSearch.inProgress) StopSearch(currentSearch);
            SwitchToBehaviourState(Chase);
            if (!roared && Type?.Spec.Roar != null) { roared = true; creatureVoice.PlayOneShot(Type.Spec.Roar); }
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
            if (Type?.Spec.Attack != null) creatureSFX.PlayOneShot(Type.Spec.Attack);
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
            if (Type?.Spec.Hurt != null && !playHitSFX) creatureSFX.PlayOneShot(Type.Spec.Hurt);
            try { Mechanic?.OnHurt(dmg, playerWhoHit); } catch (Exception x) { Plugin.Log.LogWarning($"{Type?.Name}'s mechanic: {x.Message}"); }
            Api.RaiseHurt(this, dmg, playerWhoHit);
            if (!IsOwner) return;
            if (enemyHP <= 0) { KillEnemyOnOwnerClient(); return; }
            if (playerWhoHit != null && currentBehaviourStateIndex == Roam) Begin(playerWhoHit);
            if (Type?.Spec.Behaviour == HuntStyle.Skittish) { fleeUntil = Time.time + 4f; fleeTo = null; movingTowardsTargetPlayer = false; if (playerWhoHit != null) targetPlayer = playerWhoHit; SwitchToBehaviourState(Flee); }
        }

        public override void KillEnemy(bool destroy = false)
        {
            base.KillEnemy(destroy);
            if (!isEnemyDead) return;
            Motion?.Die();
            try { Mechanic?.OnDeath(); } catch (Exception x) { Plugin.Log.LogWarning($"{Type?.Name}'s mechanic: {x.Message}"); }
            Api.RaiseKilled(this);
        }
    }
}
