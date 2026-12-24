using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEngine;

namespace MonsterFramework
{
    /// <summary>How the framework moves a monster's body (<see cref="MonsterSpec.Gait"/>).</summary>
    public enum Gait
    {
        /// <summary>The framework's first motion (0.1.0 to 0.1.15): a bob every step, a sway, a lean into the run. Unchanged,
        /// so monsters that look right with it stay as they are.</summary>
        Classic,
        /// <summary>Two-legged walking and running from human gait measurements: stride from speed and leg length, the body's
        /// rise and fall and side sway, lean into speeding up and into turns, and, when the rig has leg and arm bones, legs and
        /// arms swung through the measured joint angles (<see cref="Limbs"/>).</summary>
        Walk,
        /// <summary>A swimmer or flier that turns like one: no steps, banked into its turns (its own mechanic bends its body).</summary>
        Swim,
        /// <summary>Something that hovers: no steps, tilted into speeding up, slowing down and turning like a hovering
        /// machine, with a slightly springy settle.</summary>
        Hover,
        /// <summary>A short, hunched, alien shuffle (0.1.17): knees bent, feet dragged 3 cm off the ground, a stuttering
        /// rhythm, a wave up the curled back, a head that loops, sniffs, scans and freezes to listen, half-coordinated arms,
        /// rippling fingers, and a proboscis chain (bones named tube, trunk or proboscis) that lags, wobbles and pulses
        /// (<see cref="Shuffle"/>).</summary>
        Shuffle,
    }

    /// <summary>The maths behind <see cref="Gait.Walk"/>, <see cref="Gait.Swim"/> and <see cref="Gait.Hover"/>. Sources:
    /// - Leg length about 0.53 of standing height (thigh 0.245, shank 0.246, foot height 0.039: Drillis and Contini's segment
    ///   lengths, as given in Winter, Biomechanics and Motor Control of Human Movement, 4th ed., 2009, table 4.1).
    /// - Froude number Fr = v² / (g · leg length); stride length (a full cycle, two steps) ≈ 2.3 · Fr^0.3 · leg length
    ///   (Alexander, "The gaits of bipedal and quadrupedal animals", Int. J. Robotics Research 3(2), 1984). People and other
    ///   animals change from walking to running near Fr = 0.5 (Alexander 1984; Kram, Domingo and Ferris, J. Exp. Biol. 200, 1997).
    /// - Walking moves the body over a stiff leg like an inverted pendulum: highest at mid-stance, lowest just after each heel
    ///   strike, so it rises and falls twice a stride, about 4 to 5 cm in an adult at normal speed. Running is the other way
    ///   round (a spring: lowest at mid-stance), about 6 to 10 cm. The body sways to the side over each stance leg once a
    ///   stride, about 3 to 4 cm, less at speed. (Winter 2009 ch. 1; Orendurff et al., J. Rehabil. Res. Dev. 41(6), 2004.)
    /// - Joint angles over a walking stride from heel strike (Winter 2009, normative gait data): hip from about 30° bent
    ///   forward at heel strike to about 10° back at 50 to 55%, then forward again; knee about 5° at heel strike, a 15 to 20°
    ///   bend as weight comes on (15%), nearly straight at 40%, about 60° in the swing (70 to 75%); ankle a little toes-down
    ///   after heel strike, about 10° toes-up at 45%, about 20° toes-down at toe-off (62%).
    /// - Arms swing opposite to their own side's leg, about ±15° when walking, more when running (Collins, Adamczyk and Kuo,
    ///   Proc. R. Soc. B 276, 2009); runners hold their elbows bent near 90°.
    /// - Leaning: a body (or a hovering machine's thrust) tilts so that its push matches the acceleration: lean = atan(a / g)
    ///   forward when speeding up, and atan(v·ω / g) into a turn (a turn of rate ω at speed v needs a sideways acceleration
    ///   v·ω), as a cyclist or a quadcopter does (Mahony, Kumar and Corke, IEEE Robotics & Automation Magazine 19(3), 2012).</summary>
    internal static class Limbs
    {
        internal const float G = 9.81f;

        static float Bump(float x, float c, float w) { float d = (x - c) / w; return Mathf.Exp(-d * d); }
        static float Wrap(float x) => x - Mathf.Floor(x);

        /// <summary>Hip bend (forward +), degrees, at stride fraction p from heel strike; r = 0 walking .. 1 running.</summary>
        internal static float Hip(float p, float r) => Mathf.Lerp(10f + 20f * Mathf.Cos(2f * Mathf.PI * p), 15f + 32f * Mathf.Cos(2f * Mathf.PI * p), r);
        /// <summary>Knee bend, degrees.</summary>
        internal static float Knee(float p, float r)
        {
            float walk = 5f + 13f * Bump(p, 0.15f, 0.1f) + 55f * (Bump(p, 0.72f, 0.15f) + Bump(p, -0.28f, 0.15f));
            float run = 10f + 30f * Bump(p, 0.18f, 0.1f) + 85f * (Bump(p, 0.75f, 0.16f) + Bump(p, -0.25f, 0.16f));
            return Mathf.Lerp(walk, run, r);
        }
        /// <summary>Ankle, degrees, toes up +.</summary>
        internal static float Ankle(float p, float r) => (1f - 0.4f * r) * (-7f * Bump(p, 0.07f, 0.05f) + 10f * Bump(p, 0.45f, 0.12f) - 20f * Bump(p, 0.62f, 0.06f));
        /// <summary>Shoulder swing (arm forward +), degrees, at the arm's own side's stride fraction.</summary>
        internal static float Shoulder(float p, float r, float amount) => -3f + Mathf.Lerp(15f, 32f, r) * amount * Mathf.Cos(2f * Mathf.PI * (p + 0.5f));
        /// <summary>Elbow bend, degrees.</summary>
        internal static float Elbow(float p, float r, float amount) => Mathf.Lerp(18f + 10f * amount * Mathf.Max(0f, Mathf.Cos(2f * Mathf.PI * (p + 0.5f))), 85f, r);

        internal static float Wrapped(float p) => Wrap(p);

        // ---------------- finding the bones ----------------
        internal class Rig
        {
            internal Transform[] Thigh = new Transform[2], Shin = new Transform[2], Foot = new Transform[2], Arm = new Transform[2], Forearm = new Transform[2];
            internal Quaternion[] ThighRest = new Quaternion[2], ShinRest = new Quaternion[2], FootRest = new Quaternion[2], ArmRest = new Quaternion[2], ForearmRest = new Quaternion[2];
            internal bool Legs => Thigh[0] != null && Thigh[1] != null;
            internal bool Arms => Arm[0] != null && Arm[1] != null;
            internal string Describe()
            {
                string N(Transform t) => t != null ? t.name : "-";
                return $"legs L {N(Thigh[0])}/{N(Shin[0])}/{N(Foot[0])}, R {N(Thigh[1])}/{N(Shin[1])}/{N(Foot[1])}; arms L {N(Arm[0])}/{N(Forearm[0])}, R {N(Arm[1])}/{N(Forearm[1])}";
            }
        }

        static readonly Regex LeftRx = new Regex(@"(^|[._\-\s:])(l|left)($|[._\-\s:\d])|left", RegexOptions.IgnoreCase);
        static readonly Regex RightRx = new Regex(@"(^|[._\-\s:])(r|right)($|[._\-\s:\d])|right", RegexOptions.IgnoreCase);

        /// <summary>0 left, 1 right, -1 neither.</summary>
        static int Side(string name)
        {
            bool l = LeftRx.IsMatch(name), r = RightRx.IsMatch(name);
            return l == r ? -1 : l ? 0 : 1;
        }

        static string Bare(string name)
        {
            var n = name.ToLowerInvariant();
            int colon = n.LastIndexOf(':'); if (colon >= 0) n = n.Substring(colon + 1);   // "mixamorig:LeftUpLeg"
            return n.Replace("left", " ").Replace("right", " ");
        }

        /// <summary>Finds thigh, shin, foot, upper arm and forearm on each side by their names (Blender, Mixamo, Unity and
        /// Rigify spellings); a side with no thigh found gets no leg motion. Mechanism bones (MCH-, ORG-, DEF- copies,
        /// IK targets and poles) are skipped.</summary>
        internal static Rig Find(Transform root)
        {
            var rig = new Rig();
            var bones = root.GetComponentsInChildren<Transform>(true)
                .Where(t => t != root && !Regex.IsMatch(t.name, @"^(mch|org|ctrl|ik|pole|tgt|target)[._\-]|[._\-](ik|pole|target)($|[._\-])", RegexOptions.IgnoreCase))
                .ToList();
            Transform Pick(int side, string[] want, string[] not)
            {
                foreach (var w in want)
                    foreach (var t in bones)
                    {
                        if (Side(t.name) != side) continue;
                        var n = Bare(t.name);
                        if (n.Contains(w) && !not.Any(x => n.Contains(x))) return t;
                    }
                return null;
            }
            for (int s = 0; s < 2; s++)
            {
                rig.Thigh[s] = Pick(s, new[] { "thigh", "upleg", "upperleg", "upper_leg", "leg_upper", "upper leg", "hip" }, new[] { "twist", "base" })
                               ?? Pick(s, new[] { "leg" }, new[] { "lower", "low", "shin", "calf", "fore", "twist", "foot" });
                rig.Shin[s] = Pick(s, new[] { "shin", "calf", "lowerleg", "lower_leg", "leg_lower", "lower leg", "knee", "lowleg" }, new[] { "twist" })
                              ?? (rig.Thigh[s] != null && rig.Thigh[s].childCount > 0 ? rig.Thigh[s].GetChild(0) : null);
                rig.Foot[s] = Pick(s, new[] { "foot", "ankle" }, new[] { "toe", "ik" })
                              ?? (rig.Shin[s] != null && rig.Shin[s].childCount > 0 ? rig.Shin[s].GetChild(0) : null);
                rig.Arm[s] = Pick(s, new[] { "upperarm", "upper_arm", "arm_upper", "upper arm", "uparm" }, new[] { "twist" })
                             ?? Pick(s, new[] { "arm" }, new[] { "fore", "lower", "low", "twist", "hand" })
                             ?? Pick(s, new[] { "shoulder" }, new[] { "twist" });
                rig.Forearm[s] = Pick(s, new[] { "forearm", "lowerarm", "lower_arm", "arm_lower", "lower arm", "elbow" }, new[] { "twist" })
                                 ?? (rig.Arm[s] != null && rig.Arm[s].childCount > 0 ? rig.Arm[s].GetChild(0) : null);
                if (rig.Thigh[s] == null) { rig.Shin[s] = null; rig.Foot[s] = null; }
                if (rig.Arm[s] == null) rig.Forearm[s] = null;
            }
            for (int s = 0; s < 2; s++)
            {
                if (rig.Thigh[s] != null) rig.ThighRest[s] = rig.Thigh[s].localRotation;
                if (rig.Shin[s] != null) rig.ShinRest[s] = rig.Shin[s].localRotation;
                if (rig.Foot[s] != null) rig.FootRest[s] = rig.Foot[s].localRotation;
                if (rig.Arm[s] != null) rig.ArmRest[s] = rig.Arm[s].localRotation;
                if (rig.Forearm[s] != null) rig.ForearmRest[s] = rig.Forearm[s].localRotation;
            }
            return rig;
        }

        /// <summary>Turns a bone by <paramref name="degrees"/> about the body's side axis (bend forward is negative for a
        /// limb hanging down: Unity turns down-pointing things backwards about +right), from its rest.</summary>
        internal static void Bend(Transform bone, Quaternion rest, Vector3 bodyRight, float degrees)
        {
            if (bone == null || bone.parent == null) return;
            var axis = bone.parent.InverseTransformDirection(bodyRight);
            bone.localRotation = Quaternion.AngleAxis(degrees, axis) * rest;
        }

        /// <summary>An arm held out sideways (a T-pose) would only twist about its own length when swung forward, so it is
        /// first lowered to hang about 25° from the body, about the body's forward axis. Returns the new rest.</summary>
        internal static Quaternion LowerArm(Transform arm, Quaternion rest, Transform body)
        {
            if (arm == null || arm.parent == null || arm.childCount == 0) return rest;
            arm.localRotation = rest;
            var dir = (arm.GetChild(0).position - arm.position);
            if (dir.sqrMagnitude < 1e-6f) return rest;
            dir.Normalize();
            float down = Vector3.Angle(dir, -body.up);
            if (down < 50f) return rest;                     // already hanging
            var axis = Vector3.Cross(dir, -body.up);
            if (axis.sqrMagnitude < 1e-6f) return rest;
            var turn = Quaternion.AngleAxis(down - 25f, axis.normalized);
            var world = turn * arm.rotation;
            return Quaternion.Inverse(arm.parent.rotation) * world;
        }
    }
}
