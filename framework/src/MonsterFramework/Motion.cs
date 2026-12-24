using System.Collections.Generic;
using UnityEngine;

namespace MonsterFramework
{
    /// <summary>Moves a model that has no animations of its own (her answer: "Rigged model only"), on every computer, from how
    /// the monster moves: a bob in step with its speed, a lean into its run and its turns, breathing when still, a lunge when
    /// it hits, a flinch when it's hit, a shiver when stunned, the head turned towards its prey, and toppling over when it dies.
    /// It only moves the model holder (and the head bone, if the rig has one), never the monster itself.</summary>
    public class Motion : MonoBehaviour
    {
        MonsterAI ai;
        Transform visual, head;
        /// <summary>The bone moved as its head (a bone named head, skull or neck), or null.</summary>
        public Transform Head => head;
        Quaternion headRest;
        Vector3 lastPos; float lastYaw, speed, turn, phase, climb;
        float lungeAt = -10f, flinchAt = -10f, deadAt = -1f;
        float height = 1.8f;
        Strike strike = Strike.Default;
        Gait gait;
        Limbs.Rig rig;
        Shuffle shuffle;
        Quaternion lookRot; bool lookSet;
        float stride, accel, prevSpeed, leanF, leanS, tiltF, tiltS, tiltFv, tiltSv;
        static readonly HashSet<MonsterType> rigLogged = new HashSet<MonsterType>();
        static readonly string[] HeadNames = { "head", "skull", "neck" };

        internal void Init(MonsterAI m, Transform v)
        {
            ai = m; visual = v;
            lastPos = transform.position; lastYaw = transform.eulerAngles.y;
            if (visual == null) return;
            var size = ai.Type?.Size ?? Vector3.zero;
            if (size.y > 0.1f) height = size.y;
            head = FindHead(visual);
            if (head != null) headRest = head.localRotation;
            gait = ai.Type?.Spec.Gait ?? Gait.Classic;
            if (gait == Gait.Walk)
            {
                try
                {
                    rig = Limbs.Find(visual);
                    for (int s = 0; s < 2; s++) rig.ArmRest[s] = Limbs.LowerArm(rig.Arm[s], rig.ArmRest[s], visual);
                    if (ai.Type != null && rigLogged.Add(ai.Type))
                        Plugin.Log.LogInfo($"{ai.Type.Name}'s walk: height {height:0.00} m, leg {LegLength:0.00} m; {rig.Describe()}" + (rig.Legs ? "" : " (no leg pair found: only the body moves)"));
                }
                catch (System.Exception x) { Plugin.Log.LogWarning($"{ai.Type?.Name}: leg and arm bones couldn't be read, only the body moves: {x.Message}"); rig = null; }
            }
            else if (gait == Gait.Shuffle)
            {
                try
                {
                    rig = Limbs.Find(visual);
                    for (int s = 0; s < 2; s++) rig.ArmRest[s] = Limbs.LowerArm(rig.Arm[s], rig.ArmRest[s], visual);
                    for (int s = 0; s < 2; s++) if (rig.Arm[s] != null) rig.Arm[s].localRotation = rig.ArmRest[s];
                    shuffle = new Shuffle();
                    string what = shuffle.Init(transform, visual, height, head, rig);
                    if (ai.Type != null && rigLogged.Add(ai.Type)) Plugin.Log.LogInfo($"{ai.Type.Name}'s shuffle: height {height:0.00} m; {what}");
                }
                catch (System.Exception x) { Plugin.Log.LogWarning($"{ai.Type?.Name}: its shuffle couldn't be set up, it uses the plain walk: {x}"); shuffle = null; gait = Gait.Walk; rig = null; }
            }
        }

        float LegLength => 0.53f * height;

        /// <summary>The model's head bone: the first named like "head", else "skull", else "neck"; a bone that moves vertices
        /// first (a rig's mechanism bones, MCH-HEAD in Rigify, sit away from the head: render run 10, the hell demon).</summary>
        internal static Transform FindHead(Transform root)
        {
            var all = root.GetComponentsInChildren<Transform>(true);
            var weighted = new HashSet<Transform>();
            foreach (var sk in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (sk.sharedMesh == null || !sk.sharedMesh.isReadable) continue;
                var bs = sk.bones;
                foreach (var w in sk.sharedMesh.boneWeights)
                {
                    if (w.weight0 > 0f && w.boneIndex0 < bs.Length) weighted.Add(bs[w.boneIndex0]);
                    if (w.weight1 > 0f && w.boneIndex1 < bs.Length) weighted.Add(bs[w.boneIndex1]);
                }
            }
            foreach (bool needWeight in new[] { true, false })
                foreach (var h in HeadNames)
                    foreach (var t in all)
                        if (t != root && t.name.ToLowerInvariant().Contains(h) && t.childCount <= 4 && (!needWeight || weighted.Contains(t))) return t;
            return null;
        }

        /// <summary>How fast the monster is moving now, in metres a second (smoothed).</summary>
        public float Speed => speed;
        /// <summary>A strike (a hit on a player, or <see cref="Api.Strike"/>): the spec's <see cref="MonsterSpec.Strike"/>.</summary>
        public void Lunge() => lungeAt = Time.time;
        /// <summary>It was hit.</summary>
        public void Flinch() => flinchAt = Time.time;
        /// <summary>It was put somewhere at once (Flight.Place): that jump isn't movement, so it neither pitches, banks nor
        /// leans from it (0.1.21: a flier placed 30 m lower was still nosed down about 50 degrees most of a second later).</summary>
        internal void Teleported()
        {
            lastPos = transform.position; lastYaw = transform.eulerAngles.y;
            climb = 0f; speed = 0f; turn = 0f; accel = 0f; prevSpeed = 0f;
        }
        /// <summary>Where the head looks when it isn't after a player (a mechanic's own target, such as another monster); null = ahead.</summary>
        public Vector3? LookAt { get; set; }
        /// <summary>It died.</summary>
        public void Die() { if (deadAt < 0f) deadAt = Time.time; }

        void LateUpdate()
        {
            if (visual == null || ai == null) return;
            float dt = Mathf.Max(Time.deltaTime, 0.0001f);
            var move = transform.position - lastPos;
            climb = Mathf.Lerp(climb, move.y / dt, 6f * dt);
            move.y = 0f;
            speed = Mathf.Lerp(speed, move.magnitude / dt, 8f * dt);
            float yaw = transform.eulerAngles.y;
            turn = Mathf.Lerp(turn, Mathf.DeltaAngle(lastYaw, yaw) / dt, 6f * dt);
            lastPos = transform.position; lastYaw = yaw;

            if (deadAt >= 0f) { Dead(); return; }
            if (ai.Type != null && ai.Type.Spec.Flies) { Fly(dt); return; }

            accel = Mathf.Lerp(accel, (speed - prevSpeed) / dt, 4f * dt);
            prevSpeed = speed;
            Vector3 pos; Quaternion rot; Vector3 scale;
            strike = ai.Type?.Spec.Strike ?? Strike.Default;
            // only a monster with its own Strike: a Shuffle monster without one moves as in 0.1.18
            if (shuffle != null && ai.Type?.Spec.Strike != null) { shuffle.Strike = strike.At(Time.time - lungeAt); shuffle.StrikeArms = strike.Arms; }
            switch (gait)
            {
                case Gait.Walk: WalkBody(dt, out pos, out rot, out scale); break;
                case Gait.Swim: SwimBody(dt, out pos, out rot, out scale); break;
                case Gait.Hover: HoverBody(dt, out pos, out rot, out scale); break;
                case Gait.Shuffle when shuffle != null: shuffle.Body(dt, speed, turn, accel, out pos, out rot, out scale); break;
                default: ClassicBody(dt, out pos, out rot, out scale); break;
            }

            float l = Time.time - lungeAt;
            if (l >= 0f && l < strike.Seconds) { float k = strike.At(l); pos += Vector3.forward * strike.Distance * k; rot *= Quaternion.Euler(strike.Angle * k, 0f, 0f); }
            float f = Time.time - flinchAt;
            if (f < 0.3f) { float k = Mathf.Sin(f / 0.3f * Mathf.PI); pos += Vector3.back * 0.2f * k; rot *= Quaternion.Euler(-14f * k, 0f, 0f); scale = Vector3.Scale(scale, new Vector3(1f + 0.08f * k, 1f - 0.1f * k, 1f + 0.08f * k)); }
            if (ai.stunNormalizedTimer > 0f) rot *= Quaternion.Euler(Random.Range(-3f, 3f), 0f, Random.Range(-4f, 4f));

            visual.localPosition = pos;
            visual.localRotation = rot;
            visual.localScale = scale;

            if (head != null)
            {
                var target = ai.Target != null ? ai.Target.gameplayCamera.transform.position : (Vector3?)null;
                var want = headRest;
                if (target.HasValue)
                {
                    var dir = head.parent.InverseTransformDirection(target.Value - head.position);
                    if (dir.sqrMagnitude > 0.01f)
                    {
                        var look = Quaternion.FromToRotation(headRest * Vector3.forward, dir.normalized) * headRest;
                        want = Quaternion.RotateTowards(headRest, look, 35f);
                    }
                }
                // 0.1.17: the look is kept apart from what a gait adds to the head this frame, so it doesn't build up
                if (!lookSet) { lookRot = head.localRotation; lookSet = true; }
                lookRot = Quaternion.Slerp(lookRot, want, 6f * dt);
                head.localRotation = lookRot;
            }
            if (shuffle != null) shuffle.HeadAndTube(dt, ai.Target != null);
        }

        void ClassicBody(float dt, out Vector3 pos, out Quaternion rot, out Vector3 scale)
        {
            // stride: a step every ~0.6 body heights
            float stride = Mathf.Max(0.4f, height * 0.6f);
            phase += speed / stride * Mathf.PI * dt;
            float moving = Mathf.Clamp01(speed / 3f);
            float bob = Mathf.Abs(Mathf.Sin(phase)) * 0.06f * height * moving;
            float sway = Mathf.Sin(phase) * 4f * moving;
            float breathe = 1f + Mathf.Sin(Time.time * 2.2f) * 0.015f * (1f - moving);
            float lean = Mathf.Clamp(speed * 2.2f, 0f, 14f);
            float roll = Mathf.Clamp(-turn * 0.05f, -12f, 12f) + sway;
            pos = new Vector3(0f, bob, 0f);
            rot = Quaternion.Euler(lean, 0f, roll);
            scale = new Vector3(1f, breathe, 1f);
        }

        /// <summary>Two legs, from human gait data (see <see cref="Limbs"/> for the sources).</summary>
        void WalkBody(float dt, out Vector3 pos, out Quaternion rot, out Vector3 scale)
        {
            float leg = Mathf.Max(0.2f, LegLength);
            float fr = speed * speed / (Limbs.G * leg);                        // Froude number
            float run = Mathf.Clamp01((fr - 0.4f) / 0.3f);                     // walk-to-run change near Fr 0.5
            float moving = Mathf.Clamp01(speed / 0.3f);
            stride = Mathf.Max(0.3f * leg, 2.3f * Mathf.Pow(Mathf.Max(fr, 1e-4f), 0.3f) * leg);   // a full cycle, two steps
            phase = Limbs.Wrapped(phase + speed / stride * dt);                // stride fraction from the left heel strike
            // rise and fall twice a stride: walking highest at mid-stance, running lowest (inverted pendulum vs spring)
            float upDown = Mathf.Lerp(0.025f * height * Mathf.Clamp(fr / 0.25f, 0.3f, 1.5f), 0.05f * height, run);
            float c2 = Mathf.Cos(4f * Mathf.PI * phase);
            float bob = 0.5f * upDown * Mathf.Lerp(-c2, c2, run) * moving;
            // side sway over each stance leg, once a stride, less at speed
            float side = 0.5f * 0.02f * height * Mathf.Clamp(1f - fr, 0.3f, 1f) * Mathf.Sin(2f * Mathf.PI * phase) * moving * (1f - run);
            // lean: forward into speeding up (atan a/g), a little more when running; into turns (atan v·ω/g)
            float wantF = Mathf.Atan(Mathf.Clamp(accel, -6f, 6f) / Limbs.G) * Mathf.Rad2Deg + Mathf.Lerp(2f, 8f, run) * moving;
            float wantS = -Mathf.Atan(speed * turn * Mathf.Deg2Rad / Limbs.G) * Mathf.Rad2Deg;
            leanF = Mathf.Lerp(leanF, Mathf.Clamp(wantF, -10f, 20f), 5f * dt);
            leanS = Mathf.Lerp(leanS, Mathf.Clamp(wantS, -20f, 20f), 5f * dt);
            float breathe = 1f + Mathf.Sin(Time.time * 1.6f) * 0.012f * (1f - moving);
            pos = new Vector3(side, bob, 0f);
            rot = Quaternion.Euler(leanF, 0f, leanS + 1.5f * Mathf.Sin(2f * Mathf.PI * phase) * moving);
            scale = new Vector3(1f, breathe, 1f);
            Swing(run, moving);
        }

        /// <summary>Legs and arms through the measured angles; the left leg's stride fraction is <c>phase</c>, the right's half a stride on.</summary>
        void Swing(float run, float moving)
        {
            if (rig == null) return;
            var right = transform.right;
            float amount = Mathf.Clamp(stride / (1.5f * LegLength), 0.3f, 1.4f) * moving;   // ~1 at a normal walk
            for (int s = 0; s < 2; s++)
            {
                float p = Limbs.Wrapped(phase + 0.5f * s);
                if (rig.Thigh[s] != null)
                {
                    Limbs.Bend(rig.Thigh[s], rig.ThighRest[s], right, -Limbs.Hip(p, run) * amount);
                    Limbs.Bend(rig.Shin[s], rig.ShinRest[s], right, Limbs.Knee(p, run) * amount);
                    Limbs.Bend(rig.Foot[s], rig.FootRest[s], right, -Limbs.Ankle(p, run) * amount);
                }
                if (rig.Arm[s] != null)
                {
                    Limbs.Bend(rig.Arm[s], rig.ArmRest[s], right, -Limbs.Shoulder(p, run, amount));
                    Limbs.Bend(rig.Forearm[s], rig.ForearmRest[s], right, -Limbs.Elbow(p, run, amount));
                }
            }
        }

        /// <summary>A swimmer or flier: no steps; banks into its turns like a bird or a whale (atan v·ω/g); a slow breath.</summary>
        void SwimBody(float dt, out Vector3 pos, out Quaternion rot, out Vector3 scale)
        {
            float wantS = -Mathf.Atan(speed * turn * Mathf.Deg2Rad / Limbs.G) * Mathf.Rad2Deg;
            leanS = Mathf.Lerp(leanS, Mathf.Clamp(wantS, -30f, 30f), 1.5f * dt);
            pos = Vector3.zero;
            rot = Quaternion.Euler(0f, 0f, leanS);
            scale = new Vector3(1f, 1f + Mathf.Sin(Time.time * 0.7f) * 0.008f, 1f);
        }

        /// <summary>Hovering: the body tilts so its lift points along the acceleration it needs (forward atan(a/g), into a
        /// turn atan(v·ω/g)), through a damped spring (about 0.7 damping, 0.6 s), so it leans, overshoots a little and settles.</summary>
        void HoverBody(float dt, out Vector3 pos, out Quaternion rot, out Vector3 scale)
        {
            float wantF = Mathf.Atan(Mathf.Clamp(accel, -8f, 8f) / Limbs.G) * Mathf.Rad2Deg + Mathf.Clamp(speed * 1.5f, 0f, 8f);
            float wantS = -Mathf.Atan(speed * turn * Mathf.Deg2Rad / Limbs.G) * Mathf.Rad2Deg;
            const float w = 10f, z = 0.7f;   // natural frequency (rad/s) and damping
            tiltFv += (w * w * (Mathf.Clamp(wantF, -25f, 25f) - tiltF) - 2f * z * w * tiltFv) * dt; tiltF += tiltFv * dt;
            tiltSv += (w * w * (Mathf.Clamp(wantS, -25f, 25f) - tiltS) - 2f * z * w * tiltSv) * dt; tiltS += tiltSv * dt;
            pos = Vector3.zero;
            rot = Quaternion.Euler(tiltF, 0f, tiltS);
            scale = Vector3.one;
        }

        /// <summary>A flier: noses up when it climbs and down when it dives, banks into its turns, drifts gently when it hangs
        /// still; the same lunge and flinch as a walker.</summary>
        void Fly(float dt)
        {
            float pitch = -Mathf.Clamp(Mathf.Atan2(climb, Mathf.Max(speed, 1f)) * Mathf.Rad2Deg, -60f, 60f);
            float roll = Mathf.Clamp(-turn * 0.12f, -35f, 35f);
            float still = 1f - Mathf.Clamp01(speed / 2f);
            var pos = new Vector3(0f, Mathf.Sin(Time.time * 1.3f) * 0.12f * height * still, 0f);
            var rot = Quaternion.Euler(pitch, 0f, roll + Mathf.Sin(Time.time * 0.9f) * 4f * still);
            float l = Time.time - lungeAt;
            if (l < 0.4f) { float k = Mathf.Sin(l / 0.4f * Mathf.PI); pos += Vector3.forward * 0.6f * k; rot *= Quaternion.Euler(14f * k, 0f, 0f); }
            float f = Time.time - flinchAt;
            if (f < 0.3f) { float k = Mathf.Sin(f / 0.3f * Mathf.PI); pos += Vector3.back * 0.3f * k; rot *= Quaternion.Euler(-12f * k, 0f, 0f); }
            if (ai.stunNormalizedTimer > 0f) rot *= Quaternion.Euler(Random.Range(-3f, 3f), 0f, Random.Range(-4f, 4f));
            visual.localPosition = pos;
            visual.localRotation = rot;
            visual.localScale = Vector3.one;
            if (head != null)
            {
                var target = ai.Target != null ? ai.Target.gameplayCamera.transform.position : LookAt;
                var want = headRest;
                if (target.HasValue)
                {
                    var dir = head.parent.InverseTransformDirection(target.Value - head.position);
                    if (dir.sqrMagnitude > 0.01f) want = Quaternion.RotateTowards(headRest, Quaternion.FromToRotation(headRest * Vector3.forward, dir.normalized) * headRest, 35f);
                }
                head.localRotation = Quaternion.Slerp(head.localRotation, want, 6f * dt);
            }
        }

        void Dead()
        {
            // falls onto its side and settles a little lower
            float k = Mathf.Clamp01((Time.time - deadAt) / 0.9f);
            float e = 1f - (1f - k) * (1f - k);
            visual.localRotation = Quaternion.Euler(0f, 0f, 88f * e);
            visual.localPosition = new Vector3(0f, -0.05f * height * e + height * 0.25f * e * 0.5f, 0f) + Vector3.right * height * 0.3f * e;
            visual.localScale = Vector3.one;
            if (head != null) head.localRotation = Quaternion.Slerp(head.localRotation, headRest, 4f * Time.deltaTime);
        }
    }
}
