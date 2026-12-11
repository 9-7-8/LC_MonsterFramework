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
        }

        /// <summary>The model's head bone: the first named like "head", else "skull", else "neck".</summary>
        internal static Transform FindHead(Transform root)
        {
            var all = root.GetComponentsInChildren<Transform>(true);
            foreach (var h in HeadNames)
                foreach (var t in all) if (t != root && t.name.ToLowerInvariant().Contains(h) && t.childCount <= 4) return t;
            return null;
        }

        /// <summary>How fast the monster is moving now, in metres a second (smoothed).</summary>
        public float Speed => speed;
        /// <summary>A hit on a player.</summary>
        public void Lunge() => lungeAt = Time.time;
        /// <summary>It was hit.</summary>
        public void Flinch() => flinchAt = Time.time;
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

            // stride: a step every ~0.6 body heights
            float stride = Mathf.Max(0.4f, height * 0.6f);
            phase += speed / stride * Mathf.PI * dt;
            float moving = Mathf.Clamp01(speed / 3f);
            float bob = Mathf.Abs(Mathf.Sin(phase)) * 0.06f * height * moving;
            float sway = Mathf.Sin(phase) * 4f * moving;
            float breathe = 1f + Mathf.Sin(Time.time * 2.2f) * 0.015f * (1f - moving);
            float lean = Mathf.Clamp(speed * 2.2f, 0f, 14f);
            float roll = Mathf.Clamp(-turn * 0.05f, -12f, 12f) + sway;

            var pos = new Vector3(0f, bob, 0f);
            var rot = Quaternion.Euler(lean, 0f, roll);
            var scale = new Vector3(1f, breathe, 1f);

            float l = Time.time - lungeAt;
            if (l < 0.4f) { float k = Mathf.Sin(l / 0.4f * Mathf.PI); pos += Vector3.forward * 0.35f * k; rot *= Quaternion.Euler(18f * k, 0f, 0f); }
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
                head.localRotation = Quaternion.Slerp(head.localRotation, want, 6f * dt);
            }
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
