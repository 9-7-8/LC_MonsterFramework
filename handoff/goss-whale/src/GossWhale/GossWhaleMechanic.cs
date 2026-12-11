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
    /// - Looks: sized in game to LengthVsShip of the ship; markings and glow organ cycle through the colours (faster and pulsing
    ///   while angry), with one soft light; body and flukes wave as it swims; falls out of the sky when it dies.</summary>
    public class GossWhaleMechanic : MonsterMechanic
    {
        // modes, sent by the owner
        const int Cruise = 0, Resting = 1, Rising = 2, Angry = 3;
        const int MsgMode = 1, MsgGrudgePlayer = 2, MsgGrudgeMonster = 3;

        internal static readonly List<GossWhaleMechanic> Alive = new List<GossWhaleMechanic>();

        int mode = Cruise;
        float lift, phase, scale = 1f;
        Transform model, collision, scan, eye, voice, glowLightGo;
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
        readonly List<(Transform t, Quaternion rest, float amp, float lag)> swimBones = new List<(Transform, Quaternion, float, float)>();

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

        /// <summary>The ship's length in metres: the long side of everything drawn on the ship (not what's stored in it).
        /// Measured once; 15 m if it can't be measured (logged).</summary>
        static float ShipLength()
        {
            if (shipLength > 0f) return shipLength;
            var ship = StartOfRound.Instance != null ? StartOfRound.Instance.elevatorTransform : null;
            if (ship != null)
            {
                bool any = false; var b = new Bounds();
                foreach (var r in ship.GetComponentsInChildren<MeshRenderer>(true))
                {
                    if (r.GetComponentInParent<GrabbableObject>() != null || r.GetComponentInParent<PlaceableShipObject>() != null) continue;
                    if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds);
                }
                if (any) shipLength = Mathf.Max(b.size.x, b.size.z);
            }
            if (shipLength <= 1f) { shipLength = 15f; Plugin.Log.LogWarning("Goss Whale: couldn't measure the ship, so it's taken as 15 m long; set Size/LengthMetres"); }
            return shipLength;
        }

        // ---------------- every frame, every computer ----------------
        public override void OnUpdate()
        {
            float dt = Time.deltaTime;
            float want = WantLift(out float speed);
            lift = Mathf.MoveTowards(lift, want, speed * dt);
            ApplyLift(lift, dt, want);
            UpdateGlow();
            UpdateSwim();
        }

        /// <summary>How high it wants to be, and how fast it gets there.</summary>
        float WantLift(out float speed)
        {
            speed = Plugin.ClimbSpeed.Value;
            float cruise = Plugin.CruiseHeight.Value + Mathf.Sin(Time.time * 0.11f + phase) * Plugin.HeightDrift.Value;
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
            if (model != null) { model.localPosition = modelRest + up; model.localRotation = Quaternion.Euler(pitch, 0f, 0f) * modelRot; }
            if (collision != null) collision.localPosition = collisionRest + up;
            if (scan != null) scan.localPosition = scanRest + up;
            if (eye != null) eye.localPosition = eyeRest + up;
            if (voice != null) voice.localPosition = voiceRest + up;
        }

        // ---------------- owner: decisions, five times a second ----------------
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
                return false;   // the framework's chase moves it
            }
            if (grudgeMonster != null)
            {
                if (grudgeMonster.isEnemyDead || Time.time > monsterGrudgeUntil || Vector3.Distance(grudgeMonster.transform.position, m.transform.position) > 90f) { CalmDown(); return false; }
                m.SpeedBoost = 1f;
                SendGrudge("m" + grudgeMonster.NetworkObjectId, MsgGrudgeMonster, (int)grudgeMonster.NetworkObjectId);
                SetMode(Angry);
                if (m.currentSearch.inProgress) m.StopSearch(m.currentSearch);
                m.SetDestinationToPosition(grudgeMonster.transform.position, checkForPath: false);
                StrikeMonster();
                return true;
            }
            if (mode == Angry) CalmDown();
            // calm: cruise, rest now and then
            if (mode == Cruise && Time.time >= nextRestAt) { SetMode(Resting); restUntil = Time.time + Plugin.CruiseHeight.Value / Mathf.Max(0.2f, Plugin.ClimbSpeed.Value) + Random.Range(Plugin.RestTimeMin.Value, Mathf.Max(Plugin.RestTimeMin.Value, Plugin.RestTimeMax.Value)); }
            if (mode == Resting && Time.time >= restUntil) SetMode(Rising);
            if (mode == Rising && lift >= Plugin.CruiseHeight.Value - Plugin.HeightDrift.Value - 0.5f) { SetMode(Cruise); nextRestAt = Time.time + Random.Range(Plugin.RestEveryMin.Value, Mathf.Max(Plugin.RestEveryMin.Value, Plugin.RestEveryMax.Value)); }
            m.SpeedBoost = mode == Resting ? 0f : mode == Rising ? 0.4f : 1f;
            return false;
        }

        void CalmDown()
        {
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

        void SetMode(int m) { if (mode == m) return; Monster.SendToAll(MsgMode, m); }
        void SendGrudge(string key, int code, int value) { if (sentGrudge == key) return; sentGrudge = key; Monster.SendToAll(code, value); }

        public override void OnMessage(int code, int value)
        {
            switch (code)
            {
                case MsgMode:
                    mode = value;
                    if (mode != Angry) { grudgePlayerId = -1; grudgeMonsterSeen = null; if (!Monster.IsOwner) Monster.targetPlayer = null; }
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
                glowLightGo = go.transform;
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

        /// <summary>Its spine bones (Bone.002 at the tail to Bone.005; Bone.006 is the head, renamed Head) and the tail flukes
        /// (backfin, lowerbackfin) wave up and down as it swims, like a real whale's tail, bigger towards the tail.</summary>
        void SetUpSwim()
        {
            if (model == null) return;
            var bones = model.GetComponentsInChildren<Transform>(true);
            void Add(string name, float amp, float lag) { var b = bones.FirstOrDefault(t => t.name == name); if (b != null) swimBones.Add((b, b.localRotation, amp, lag)); }
            Add("Bone.005", 2f, 0.0f); Add("Bone.004", 3f, 0.6f); Add("Bone.003", 4.5f, 1.2f); Add("Bone.002", 6f, 1.8f);
            foreach (var t in bones) { var n = t.name.ToLowerInvariant(); if (n.Contains("backfin")) swimBones.Add((t, t.localRotation, 10f, 2.4f)); }
            if (swimBones.Count == 0) Plugin.Log.LogWarning("Goss Whale: no spine or fluke bones found, so it won't swim");
        }

        float swimPhase;
        void UpdateSwim()
        {
            if (swimBones.Count == 0 || model == null) return;
            float strength = Plugin.SwimStrength.Value * (mode == Resting && lift < 0.5f ? 0.15f : 1f) * (mode == Angry ? 1.5f : 1f);
            swimPhase += Time.deltaTime * (mode == Angry ? 1.6f : 0.9f);
            var right = model.right;   // a whale's tail beats up and down: it turns about the body's side axis
            foreach (var (t, rest, amp, lag) in swimBones)
            {
                if (t == null || t.parent == null) continue;
                var axis = t.parent.InverseTransformDirection(right);
                t.localRotation = Quaternion.AngleAxis(Mathf.Sin(swimPhase * Mathf.PI * 2f * 0.5f - lag) * amp * strength, axis) * rest;
            }
        }

        // ---------------- death ----------------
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
