using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEngine;

namespace MonsterFramework
{
    /// <summary>The maths behind <see cref="Gait.Shuffle"/>: a short, hunched, alien shuffle, from the owner's spec (a phase-driven
    /// creature locomotion spec, 2026-12-19, written for a hunched humanoid with a nose-to-navel proboscis). Lengths in the spec
    /// are for a 1 m creature and are scaled by the monster's height here. The spec, part by part:
    /// - Clock: φ = 2π·f·t (here it advances with distance walked, f ≈ 1.1 Hz at 0.45 m/s for 1 m), made irregular with
    ///   φ' = φ + 0.15·sin(0.37φ) + 0.08·sin(2.3φ) so it stutters and never repeats. Head, hands and tube also run on a second
    ///   clock χ = 2π·1.1·t that keeps going when it stands still.
    /// - Pelvis (the whole body here): dips 0.04·|sin φ| (no bounce up), sways 0.05·sin φ, yaws 0.18·sin(φ + π/2) towards the
    ///   planted foot, rolls 0.12·sin φ (a limp); surges forward on each footfall (0.6·v·sin²φ about its mean).
    /// - Legs: knees kept bent 50 to 70°, hips 35°; each foot shuffles on a flat ellipse, x = 0.10·cos φ, lifted only 3 cm
    ///   (here only in the last 30% of the up half: a duty factor near 0.7), the other foot half a cycle on; toe drag
    ///   −0.25·max(0, sin φ) at the ankle; hips 0.1 rad apart, feet turned in 12°.
    /// - Spine: curled so the torso is about 60° from vertical (lumbar 15°, thoracic 35°, cervical 25°, added only as far as the
    ///   model isn't already hunched); a wave up it, θᵢ = Aᵢ·sin(φ − 0.6i), Aᵢ from 0.04 rad (low) to 0.14 rad (neck); a
    ///   counter-sway 0.1·sin(φ + π − 0.5i) against the pelvis; a slow heave 0.02·sin(0.4χ).
    /// - Head: hangs low and forward (pitched down 0.4 rad); its tip loops on a 3:2 Lissajous (0.06·sin(φ + 0.8),
    ///   0.05·sin(1.5φ)); a sniff ±0.15 rad at 2φ; a slow scan 0.5·sin(0.35χ) through a smoothstep so it lingers at each end and
    ///   whips between (only while it has no target); every 4 to 6 s it tilts about 25° and freezes 0.3 s, listening.
    /// - Arms: half-coordinated, 0.2 rad of swing against the legs, the left 0.3 rad ahead; elbows bent 40°, wrists cocked back;
    ///   a 1.5 cm flutter at 2φ; fingers curl as a wave, 0.5 + 0.4·sin(2χ − 0.7k) for finger k (thumb 0 to little finger 4).
    /// - Proboscis (a chain of "tube"/"trunk"/"proboscis" bones): its far end stays loosely pinned (to the head or the belly,
    ///   whichever it touches); the head's moves reach along it late (up to 0.3 s) through a damped spring (ζ = 0.25), so it
    ///   overshoots and settles; segment i lags the gait by i·0.25 rad; a whip 0.04·sin(1.7χ) at its middle (never in step with
    ///   the gait); and a swallowing pulse runs along it, radius × (1 + 0.25·sin(3χ − 0.8i)).
    /// Every bend's direction is tried on the rig once at spawn (which way a test turn moves the next bone), so it works whatever
    /// the bones' axes are.</summary>
    internal sealed class Shuffle
    {
        const float TwoPi = 2f * Mathf.PI;
        sealed class Bone { internal Transform T; internal Quaternion Rest; internal Vector3 RestScale; }

        Transform body, visual, head;
        float H;
        readonly List<Bone> spine = new List<Bone>();            // ancestors of the head, low to high (not the hips)
        float[] curl = new float[0];                              // degrees each spine bone is curled, signed
        float headCounter;                                       // degrees on the head so it faces 0.4 rad down
        float spineSign = 1f, spineSideSign = 1f, headPitchSign = 1f, headYawSign = 1f, headRollSign = 1f;
        readonly Bone[] thigh = new Bone[2], shin = new Bone[2], foot = new Bone[2], arm = new Bone[2], fore = new Bone[2], hand = new Bone[2];
        readonly float[] hipSign = { 1f, 1f }, kneeSign = { 1f, 1f }, ankleSign = { 1f, 1f }, abductSign = { 1f, 1f }, toeInSign = { 1f, 1f },
                         armSign = { 1f, 1f }, elbowSign = { 1f, 1f }, wristSign = { 1f, 1f };
        readonly float[] hipBase = new float[2], kneeBase = new float[2], elbowBase = new float[2];
        float crouchDrop, leg;
        readonly List<(Bone b, int k, float sign, Vector3 axis)> fingers = new List<(Bone, int, float, Vector3)>();
        readonly List<Bone> tube = new List<Bone>();
        Transform tubeAnchor; Vector3 tubeAnchorLocal; int tubeLengthAxis = 1;
        float[] tubeP = new float[0], tubePv = new float[0], tubeY = new float[0], tubeYv = new float[0];
        readonly Queue<(float t, float pitch, float yaw)> headHistory = new Queue<(float, float, float)>();
        float phi, leanF, leanS, listenAt, listenStart = -10f, listenSide = 1f;
        float frozenPitch, frozenYaw;

        internal bool Legs => thigh[0] != null && thigh[1] != null;
        /// <summary>Set by Motion each frame: how far into a strike it is (0 rest, 1 the peak, below 0 drawing back), and how
        /// far the arms swing out at the peak. While it strikes the gait's own sway, twist, wave and arm swing give way, so the
        /// strike isn't lost in the shuffle (0.1.19).</summary>
        internal float Strike, StrikeArms;

        // ---------------- setting up ----------------
        static Bone B(Transform t) => t == null ? null : new Bone { T = t, Rest = t.localRotation, RestScale = t.localScale };
        static string Bare(string n) { n = n.ToLowerInvariant(); int c = n.LastIndexOf(':'); return c >= 0 ? n.Substring(c + 1) : n; }

        /// <summary>Which sign of a turn about <paramref name="axis"/> moves <paramref name="probe"/> along <paramref name="want"/>
        /// (a 10° test turn, undone).</summary>
        static float SignFor(Transform bone, Vector3 axis, Transform probe, System.Func<Vector3, float> score)
        {
            if (bone == null || bone.parent == null || probe == null) return 1f;
            var keep = bone.localRotation;
            var before = probe.position;
            bone.localRotation = Quaternion.AngleAxis(10f, bone.parent.InverseTransformDirection(axis)) * keep;
            var moved = probe.position - before;
            bone.localRotation = keep;
            float s = score(moved);
            return s < 0f ? -1f : 1f;
        }

        static Transform End(Transform t) => t != null && t.childCount > 0 ? t.GetChild(0) : null;

        static float JointAngle(Transform a, Transform b, Transform c)
        {
            if (a == null || b == null || c == null) return 0f;
            return Vector3.Angle(b.position - a.position, c.position - b.position);
        }

        internal string Init(Transform monster, Transform vis, float height, Transform headBone, Limbs.Rig rig)
        {
            body = monster; visual = vis; head = headBone; H = Mathf.Max(0.3f, height); leg = 0.53f * H;
            listenAt = Time.time + Random.Range(4f, 6f);
            Vector3 right = body.right, up = body.up, fwd = body.forward;
            var notes = new List<string>();

            // spine: the head's ancestors below it, down to (not including) the hips
            if (head != null)
            {
                var chain = new List<Transform>();
                for (var t = head.parent; t != null && t != visual; t = t.parent)
                {
                    var n = Bare(t.name);
                    if (Regex.IsMatch(n, "pelvis|hips?($|[._\\-\\d])|root|armature")) break;
                    chain.Add(t);
                }
                chain.Reverse();
                foreach (var t in chain) spine.Add(B(t));
                // how hunched is it already? torso = hips (or the lowest spine bone's parent) to head
                var low = spine.Count > 0 ? spine[0].T.parent : head.parent;
                if (low != null)
                {
                    var torso = head.position - low.position;
                    float already = Vector3.Angle(torso, up);
                    var all = spine.Select(b => b.T).ToList();
                    float extra = Mathf.Clamp(60f - already, 0f, 75f);
                    // lumbar 15, thoracic 35 (spine bones), cervical 25 (neck bones; the head if there are none)
                    curl = new float[spine.Count];
                    var neckIdx = Enumerable.Range(0, spine.Count).Where(i => Bare(spine[i].T.name).Contains("neck")).ToList();
                    var backIdx = Enumerable.Range(0, spine.Count).Where(i => !neckIdx.Contains(i)).ToList();
                    float backShare = backIdx.Count > 0 ? 50f / 75f : 0f, neckShare = neckIdx.Count > 0 ? 25f / 75f : 0f;
                    float total = backShare + neckShare;
                    if (total > 0f)
                    {
                        foreach (var i in backIdx) curl[i] = extra * backShare / total / backIdx.Count;
                        foreach (var i in neckIdx) curl[i] = extra * neckShare / total / neckIdx.Count;
                    }
                    if (spine.Count > 0)
                    {
                        spineSign = SignFor(spine[0].T, right, head, d => Vector3.Dot(d, fwd));
                        spineSideSign = SignFor(spine[0].T, fwd, head, d => Vector3.Dot(d, right));
                    }
                    float curled = curl.Sum();
                    // the head turns back up so it faces 0.4 rad (23°) down, whatever the body's curl
                    headCounter = -curled + 23f;
                    var tip = End(head) ?? head;
                    headPitchSign = tip != head ? SignFor(head, right, tip, d => -Vector3.Dot(d, up)) : 1f;
                    headYawSign = tip != head ? SignFor(head, up, tip, d => Vector3.Dot(d, right)) : 1f;
                    headRollSign = 1f;
                    notes.Add($"spine {(spine.Count > 0 ? string.Join("/", spine.Select(b => b.T.name)) : "-")} curled {curled:0}° more (it stood {already:0}° from upright)");
                }
            }

            // legs: thigh, shin and foot (a "ThighBase" hip bone isn't the thigh)
            if (rig != null)
            {
                for (int s = 0; s < 2; s++)
                {
                    var th = rig.Thigh[s];
                    if (th != null && Bare(th.name).Contains("base") && th.childCount > 0) th = th.GetChild(0);
                    thigh[s] = B(th);
                    var sh = rig.Shin[s] == th ? End(th) : rig.Shin[s];
                    shin[s] = B(sh); foot[s] = B(rig.Foot[s]);
                    arm[s] = B(rig.Arm[s]); fore[s] = B(rig.Forearm[s]);
                    if (rig.Forearm[s] != null)
                        foreach (Transform c in rig.Forearm[s]) if (Bare(c.name).Contains("hand")) { hand[s] = B(c); break; }
                    if (arm[s] != null) arm[s].Rest = rig.ArmRest[s];
                }
                float outward(int s, Vector3 d) => Vector3.Dot(d, right) * (s == 0 ? -1f : 1f);
                for (int s = 0; s < 2; s++)
                {
                    if (thigh[s] == null || shin[s] == null) { thigh[s] = null; continue; }
                    var knee = shin[s].T; var ankle = foot[s]?.T ?? End(knee); var toe = End(ankle);
                    hipSign[s] = SignFor(thigh[s].T, right, knee, d => Vector3.Dot(d, fwd));
                    kneeSign[s] = SignFor(knee, right, ankle, d => -Vector3.Dot(d, fwd));
                    abductSign[s] = SignFor(thigh[s].T, fwd, knee, d => outward(s, d));
                    if (foot[s] != null && toe != null)
                    {
                        ankleSign[s] = SignFor(ankle, right, toe, d => Vector3.Dot(d, up));          // + = toes up
                        toeInSign[s] = SignFor(ankle, up, toe, d => -outward(s, d));
                    }
                    // knees 60°, hips 35°, only what the model doesn't already have
                    float restKnee = JointAngle(thigh[s].T, knee, ankle);
                    var thighDir = (knee.position - thigh[s].T.position).normalized;
                    float restHip = Vector3.SignedAngle(-up, Vector3.ProjectOnPlane(thighDir, right), right);   // + = forward? sign checked below
                    if (Vector3.Dot(Vector3.ProjectOnPlane(thighDir, right), fwd) < 0f) restHip = -Mathf.Abs(restHip); else restHip = Mathf.Abs(restHip);
                    kneeBase[s] = Mathf.Clamp(60f - restKnee, 0f, 70f);
                    hipBase[s] = Mathf.Clamp(35f - restHip, 0f, 45f);
                }
                // how far crouching lifts the feet: the body comes down by that much
                if (Legs)
                {
                    float before = Mathf.Min(FootY(0), FootY(1));
                    for (int s = 0; s < 2; s++) PoseLeg(s, hipBase[s], kneeBase[s], 0f, 0f, 0f);
                    float after = Mathf.Min(FootY(0), FootY(1));
                    for (int s = 0; s < 2; s++) { Reset(thigh[s]); Reset(shin[s]); Reset(foot[s]); }
                    float scale = Mathf.Max(1e-4f, Mathf.Abs(visual.lossyScale.y));
                    crouchDrop = Mathf.Max(0f, after - before) / scale * Mathf.Max(1e-4f, visual.localScale.y);
                    notes.Add($"legs {thigh[0].T.name}/{shin[0].T.name}, {thigh[1].T.name}/{shin[1].T.name}: knees +{kneeBase[0]:0}°, hips +{hipBase[0]:0}°, body down {crouchDrop:0.00}");
                }
                else notes.Add("no leg pair: no shuffle steps");
                for (int s = 0; s < 2; s++)
                {
                    if (arm[s] == null) continue;
                    var elbow = fore[s]?.T ?? End(arm[s].T); var wrist = hand[s]?.T ?? End(elbow);
                    arm[s].T.localRotation = arm[s].Rest;
                    armSign[s] = SignFor(arm[s].T, right, elbow, d => Vector3.Dot(d, fwd));
                    if (fore[s] != null && wrist != null)
                    {
                        elbowSign[s] = SignFor(fore[s].T, right, wrist, d => Vector3.Dot(d, fwd));
                        elbowBase[s] = Mathf.Clamp(40f - JointAngle(arm[s].T, fore[s].T, wrist), 0f, 60f);
                    }
                    if (hand[s] != null && End(hand[s].T) != null) wristSign[s] = SignFor(hand[s].T, right, End(hand[s].T), d => -Vector3.Dot(d, fwd));
                }
            }

            // fingers: thumb 0, index 1, middle 2, ring 3, little 4; joints 1 to 3; curl = the way they already bend
            var bones = visual.GetComponentsInChildren<Transform>(true);
            foreach (var t in bones)
            {
                var m = Regex.Match(Bare(t.name), @"^(thumb|index|finger|mfinger|middle|ringfinger|ring|pinky|little)[._\-]?(\d)");
                if (!m.Success) continue;
                int k = m.Groups[1].Value switch { "thumb" => 0, "index" => 1, "finger" => 1, "mfinger" => 2, "middle" => 2, "ringfinger" => 3, "ring" => 3, _ => 4 };
                var next = End(t); var prev = t.parent;
                if (next == null || prev == null) continue;
                var across = Vector3.Cross(next.position - t.position, up);
                if (across.sqrMagnitude < 1e-8f) across = right;
                var axis = prev.InverseTransformDirection(across.normalized);
                var keep = t.localRotation;
                float straight = JointAngle(prev, t, next);
                t.localRotation = Quaternion.AngleAxis(8f, axis) * keep;
                float bent = JointAngle(prev, t, next);
                t.localRotation = keep;
                fingers.Add((B(t), k, bent >= straight ? 1f : -1f, axis));
            }
            if (fingers.Count > 0) notes.Add($"{fingers.Count} finger bones");

            // the proboscis: the longest chain of tube/trunk/proboscis bones, from its root
            var tubeBones = bones.Where(t => Regex.IsMatch(Bare(t.name), "tube|trunk|proboscis|hose")).ToList();
            var roots = tubeBones.Where(t => !tubeBones.Contains(t.parent)).ToList();
            List<Transform> best = null;
            foreach (var r in roots)
            {
                var c = new List<Transform> { r };
                var at = r;
                while (true) { var nx = at.Cast<Transform>().FirstOrDefault(x => tubeBones.Contains(x)); if (nx == null) break; c.Add(nx); at = nx; }
                if (best == null || c.Count > best.Count) best = c;
            }
            if (best != null && best.Count >= 3)
            {
                foreach (var t in best) tube.Add(B(t));
                int n = tube.Count;
                tubeP = new float[n]; tubePv = new float[n]; tubeY = new float[n]; tubeYv = new float[n];
                var lp = best[1].localPosition;
                tubeLengthAxis = Mathf.Abs(lp.x) > Mathf.Abs(lp.y) ? (Mathf.Abs(lp.x) > Mathf.Abs(lp.z) ? 0 : 2) : (Mathf.Abs(lp.y) > Mathf.Abs(lp.z) ? 1 : 2);
                var tipT = best[n - 1];
                var tipPos = tipT.position + (tipT.position - best[n - 2].position) * 0.5f;
                var candidates = new List<Transform> { head };
                candidates.AddRange(spine.Select(b => b.T));
                if (spine.Count > 0 && spine[0].T.parent != null) candidates.Add(spine[0].T.parent);
                tubeAnchor = candidates.Where(c => c != null && !best.Contains(c)).OrderBy(c => (c.position - tipPos).sqrMagnitude).FirstOrDefault();
                if (tubeAnchor != null) tubeAnchorLocal = tubeAnchor.InverseTransformPoint(tipT.position);
                notes.Add($"proboscis {best[0].name}..{tipT.name} ({n} bones), far end pinned to {tubeAnchor?.name ?? "nothing"}");
            }
            else notes.Add("no proboscis chain");
            return string.Join("; ", notes);
        }

        float FootY(int s) { var f = foot[s]?.T ?? End(shin[s]?.T); return f != null ? f.position.y : 0f; }
        static void Reset(Bone b) { if (b != null) { b.T.localRotation = b.Rest; b.T.localScale = b.RestScale; } }

        static void Turn(Bone b, params (Vector3 axis, float deg)[] turns)
        {
            if (b == null || b.T.parent == null) return;
            var q = Quaternion.identity;
            foreach (var (axis, deg) in turns) q = Quaternion.AngleAxis(deg, b.T.parent.InverseTransformDirection(axis)) * q;
            b.T.localRotation = q * b.Rest;
        }

        void PoseLeg(int s, float hip, float knee, float ankleUp, float abduct, float toeIn)
        {
            Turn(thigh[s], (body.right, hipSign[s] * hip), (body.forward, abductSign[s] * abduct));
            Turn(shin[s], (body.right, kneeSign[s] * knee));
            // keep the foot flat: a shin swung forward by (hip - knee) tips the toes up that much, so they go down again; then the ankle's own move
            Turn(foot[s], (body.right, ankleSign[s] * ankleUp + ankleSign[s] * (knee - hip)), (body.up, toeInSign[s] * toeIn));
        }

        // ---------------- every frame ----------------
        static float Smooth(float x) { x = Mathf.Clamp01(x); return x * x * (3f - 2f * x); }

        /// <summary>The body (pelvis) and the legs, spine, arms and fingers. Before the head's look.</summary>
        internal void Body(float dt, float speed, float turnDeg, float accel, out Vector3 pos, out Quaternion rot, out Vector3 scale)
        {
            float s1 = speed / H;                                                    // speed for a 1 m creature
            float moving = Mathf.Clamp01(speed / (0.15f * H));
            float strideScale = Mathf.Clamp(Mathf.Sqrt(Mathf.Max(s1, 1e-4f) / 0.45f), 0.6f, 1.8f);
            float stride = 0.41f * H * strideScale;                                   // 0.45 m/s ÷ 1.1 Hz
            phi += TwoPi * speed / stride * dt;
            if (phi > 1000f * TwoPi) phi -= 1000f * TwoPi;
            float p = phi + 0.15f * Mathf.Sin(0.37f * phi) + 0.08f * Mathf.Sin(2.3f * phi);
            float chi = TwoPi * 1.1f * Time.time;
            float f = Mathf.Max(0.05f, speed / stride);
            float calm = 1f - Mathf.Clamp01(Mathf.Abs(Strike) * 1.5f);              // the gait gives way to a strike
            float reach = StrikeArms > 0f ? Mathf.Max(0f, Strike) : 0f;          // elbows straighten only with an arm swing

            // pelvis: dip, sway, yaw to the planted foot, limp roll, surge on each footfall
            float dip = -0.04f * H * Mathf.Abs(Mathf.Sin(p)) * moving;
            float sway = 0.05f * H * Mathf.Sin(p) * moving;
            float yaw = 0.18f * Mathf.Sin(p + Mathf.PI / 2f) * Mathf.Rad2Deg * moving;
            float roll = 0.12f * Mathf.Sin(p) * Mathf.Rad2Deg * moving;
            float surge = -0.6f * speed * Mathf.Sin(2f * p) / (4f * TwoPi * f) * moving;
            float wantF = Mathf.Atan(Mathf.Clamp(accel, -4f, 4f) / Limbs.G) * Mathf.Rad2Deg;
            float wantS = -Mathf.Atan(speed * turnDeg * Mathf.Deg2Rad / Limbs.G) * Mathf.Rad2Deg;
            leanF = Mathf.Lerp(leanF, Mathf.Clamp(wantF, -8f, 12f), 4f * dt);
            leanS = Mathf.Lerp(leanS, Mathf.Clamp(wantS, -15f, 15f), 4f * dt);
            pos = new Vector3(sway * calm, dip * calm - crouchDrop, surge * calm);
            rot = Quaternion.Euler(leanF, yaw * calm, leanS + roll * calm);
            scale = Vector3.one;

            Vector3 right = body.right, up = body.up, fwd = body.forward;
            // legs: flat shuffling ellipse, 3 cm lift in the last 30% (duty ~0.7), toe drag, pigeon-toed
            if (Legs)
                for (int s = 0; s < 2; s++)
                {
                    float q = p + Mathf.PI * s;
                    float x = 0.10f * H * strideScale * Mathf.Cos(q) * moving;
                    float lift = 0.03f * H * Mathf.Clamp01((Mathf.Sin(q) - 0.59f) / 0.41f) * moving;
                    float swingDeg = Mathf.Atan2(x, leg) * Mathf.Rad2Deg;
                    float liftKnee = 2f * lift / (0.5f * leg) * Mathf.Rad2Deg;
                    float toeDrag = -0.25f * Mathf.Max(0f, Mathf.Sin(q)) * Mathf.Rad2Deg * moving;
                    PoseLeg(s, hipBase[s] + swingDeg + 0.5f * liftKnee, kneeBase[s] + liftKnee, toeDrag, 0.1f * Mathf.Rad2Deg, 12f);
                }

            // spine: curl, a wave from the hips up, a counter-sway, a slow heave
            int n = spine.Count;
            float heave = 0.02f * Mathf.Sin(0.4f * chi) * Mathf.Rad2Deg;
            for (int i = 0; i < n; i++)
            {
                float u = n > 1 ? i / (float)(n - 1) : 1f;
                float a = Mathf.Lerp(0.04f, 0.14f, u);
                float wave = a * Mathf.Sin(p - 0.6f * i) * Mathf.Rad2Deg * Mathf.Lerp(0.35f, 1f, moving) * calm;
                float side = 0.1f * Mathf.Sin(p + Mathf.PI - 0.5f * i) * Mathf.Rad2Deg * moving * calm;
                Turn(spine[i], (right, spineSign * (curl[i] + wave + (i == 0 ? heave : 0f))), (fwd, spineSideSign * side));
            }

            // arms: half-coordinated swing, left 0.3 rad ahead, elbows 40°, wrists back, a 2φ flutter
            for (int s = 0; s < 2; s++)
            {
                if (arm[s] == null) continue;
                float q = p + Mathf.PI * (1 - s) + (s == 0 ? 0.3f : 0f);              // against its own side's leg
                float swing = 0.2f * Mathf.Sin(q) * Mathf.Rad2Deg * Mathf.Lerp(0.3f, 1f, moving);
                float flutter = Mathf.Atan2(0.015f * H * Mathf.Sin(2f * p + 1.3f * s), 0.35f * H) * Mathf.Rad2Deg;
                float ellipseUp = Mathf.Atan2(0.06f * H * Mathf.Cos(q), 0.35f * H) * Mathf.Rad2Deg * moving;
                Turn(arm[s], (right, armSign[s] * ((swing + flutter) * calm + StrikeArms * Strike)));
                Turn(fore[s], (right, elbowSign[s] * ((elbowBase[s] + ellipseUp) * (1f - 0.8f * reach))));
                Turn(hand[s], (right, wristSign[s] * 20f));
            }

            // fingers: a curl wave, like an anemone
            foreach (var (b, k, sign, axis) in fingers)
                b.T.localRotation = Quaternion.AngleAxis(sign * 40f * 0.4f * Mathf.Sin(2f * chi - 0.7f * k), axis) * b.Rest;

            lastP = p; lastChi = chi; lastMoving = moving;
        }
        float lastP, lastChi, lastMoving;

        /// <summary>After the head has turned to its target: the head's own moves, then the proboscis.</summary>
        internal void HeadAndTube(float dt, bool target)
        {
            float p = lastP, chi = lastChi, moving = lastMoving;
            Vector3 right = body.right, up = body.up, fwd = body.forward;
            float pitch = 0f, yawH = 0f, rollH = 0f;
            if (head != null)
            {
                float reach = 0.3f * H;
                float lx = Mathf.Atan2(0.06f * H * Mathf.Sin(p + 0.8f), reach) * Mathf.Rad2Deg * Mathf.Lerp(0.3f, 1f, moving);
                float ly = Mathf.Atan2(0.05f * H * Mathf.Sin(1.5f * p), reach) * Mathf.Rad2Deg * Mathf.Lerp(0.3f, 1f, moving);
                float sniff = 0.15f * Mathf.Sin(2f * p) * Mathf.Rad2Deg * moving;
                float sc = Mathf.Sin(0.35f * chi);
                float snap = (2f * Smooth(Smooth(0.5f * (sc + 1f))) - 1f);                 // lingers at the ends, whips between
                float scan = 0.5f * snap * Mathf.Rad2Deg * (target ? 0f : 1f);
                pitch = headCounter + ly + sniff;
                yawH = scan + lx;
                // listening: every 4-6 s tilt ~25° and freeze 0.3 s
                float since = Time.time - listenStart;
                if (Time.time >= listenAt && since > 1f) { listenStart = Time.time; since = 0f; listenSide = Random.value < 0.5f ? -1f : 1f; listenAt = Time.time + Random.Range(4f, 6f); frozenPitch = pitch; frozenYaw = yawH; }
                if (since < 0.7f)
                {
                    float tilt = since < 0.12f ? Smooth(since / 0.12f) : since < 0.42f ? 1f : 1f - Smooth((since - 0.42f) / 0.28f);
                    rollH = 25f * listenSide * tilt;
                    if (since < 0.42f) { pitch = frozenPitch; yawH = frozenYaw; }
                    else { float r = Smooth((since - 0.42f) / 0.28f); pitch = Mathf.Lerp(frozenPitch, pitch, r); yawH = Mathf.Lerp(frozenYaw, yawH, r); }
                }
                var q = Quaternion.AngleAxis(headPitchSign * pitch, head.parent.InverseTransformDirection(right))
                      * Quaternion.AngleAxis(headYawSign * yawH, head.parent.InverseTransformDirection(up))
                      * Quaternion.AngleAxis(headRollSign * rollH, head.parent.InverseTransformDirection(fwd));
                head.localRotation = q * head.localRotation;
            }

            if (tube.Count == 0) return;
            // the head's move, 0..0.3 s ago, reaches each segment in turn
            float hp = pitch - headCounter, hy = yawH;
            headHistory.Enqueue((Time.time, hp, hy));
            while (headHistory.Count > 2 && Time.time - headHistory.Peek().t > 0.35f) headHistory.Dequeue();
            int n = tube.Count;
            float segLen = 0f;
            for (int i = 1; i < n; i++) segLen += (tube[i].T.position - tube[i - 1].T.position).magnitude;
            segLen = Mathf.Max(1e-3f, segLen);
            const float w = 2f * Mathf.PI * 2.2f, z = 0.25f;
            for (int i = 0; i < n; i++)
            {
                float u = n > 1 ? i / (float)(n - 1) : 0f;
                float env = Mathf.Sin(Mathf.PI * Mathf.Clamp(u, 0.05f, 0.95f));
                float lag = 0.3f * (1f - u);                                            // the far end from the head lags most
                var old = Sample(Time.time - lag);
                float wantP = -(hp - old.pitch) * 0.6f * env + 3f * Mathf.Sin(p - 0.25f * i) * moving * env;
                float wantY = -(hy - old.yaw) * 0.6f * env + Mathf.Atan2(0.04f * H * Mathf.Sin(1.7f * chi), 0.5f * segLen) * Mathf.Rad2Deg * env / Mathf.Max(1, n / 3);
                tubePv[i] += (w * w * (wantP - tubeP[i]) - 2f * z * w * tubePv[i]) * dt; tubeP[i] += tubePv[i] * dt;
                tubeYv[i] += (w * w * (wantY - tubeY[i]) - 2f * z * w * tubeYv[i]) * dt; tubeY[i] += tubeYv[i] * dt;
                tubeP[i] = Mathf.Clamp(tubeP[i], -30f, 30f); tubeY[i] = Mathf.Clamp(tubeY[i], -30f, 30f);
                Turn(tube[i], (right, tubeP[i]), (up, tubeY[i]));
                // swallowing pulse: this segment's radius over its parent's, so it doesn't stack up along the chain
                float r = 1f + 0.25f * Mathf.Sin(3f * chi - 0.8f * i);
                float rPrev = i > 0 ? 1f + 0.25f * Mathf.Sin(3f * chi - 0.8f * (i - 1)) : 1f;
                var sc = tube[i].RestScale; float k = r / rPrev;
                tube[i].T.localScale = new Vector3(tubeLengthAxis == 0 ? sc.x : sc.x * k, tubeLengthAxis == 1 ? sc.y : sc.y * k, tubeLengthAxis == 2 ? sc.z : sc.z * k);
            }
            // keep the far end loosely where it belongs (two passes of cyclic coordinate descent, 80% of the way)
            if (tubeAnchor != null)
            {
                var goal = tubeAnchor.TransformPoint(tubeAnchorLocal);
                var tip = tube[n - 1].T;
                for (int pass = 0; pass < 2; pass++)
                    for (int i = n - 2; i >= 0; i--)
                    {
                        var j = tube[i].T;
                        var a = tip.position - j.position; var b = goal - j.position;
                        if (a.sqrMagnitude < 1e-8f || b.sqrMagnitude < 1e-8f) continue;
                        var fix = Quaternion.FromToRotation(a, b);
                        fix.ToAngleAxis(out float ang, out var ax);
                        if (ang > 180f) ang -= 360f;
                        ang = Mathf.Clamp(ang * 0.8f, -12f, 12f);
                        j.rotation = Quaternion.AngleAxis(ang, ax) * j.rotation;
                    }
            }
        }

        (float pitch, float yaw) Sample(float t)
        {
            (float pitch, float yaw) r = (0f, 0f); bool any = false;
            foreach (var h in headHistory) { if (h.t <= t || !any) { r = (h.pitch, h.yaw); any = true; } else break; }
            return r;
        }
    }
}
