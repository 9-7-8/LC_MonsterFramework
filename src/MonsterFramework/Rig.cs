using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace MonsterFramework
{
    /// <summary>Rebuilds a model's rig at 1:1 scale before it is fitted (render check run 8, 2026-12-13).
    /// <para>Why: models converted from glTF or Sketchfab FBX carry their size in nested node and bone scales (0.01, 100,
    /// ...) with mesh data in centimetres or worse (raw sizes from 1,700 to 556,000 units), and the framework's fit then
    /// scales the model by as little as 0.0000045. Unity inverts transforms "safely": a scale below about 0.00001 is
    /// treated as zero, so bones under those nodes skin to a point. The GPU skinning (what the camera sees) then drew most
    /// of those models as nothing or faint spikes, while SkinnedMeshRenderer.BakeMesh, which the fit measured with, still
    /// reported a sane 2.5 m body.</para>
    /// <para>What: every transform of the model gets scale 1, keeping where it is and which way it faces (bones in their
    /// bind pose); all the scale goes into the mesh vertices (in metres), and the bind poses are worked out again from the
    /// new bones. The whole sum is done in double precision, so no tiny or huge matrix is ever inverted in floats. At rest
    /// every bone matrix times its bind pose is then the renderer's own matrix, so what is drawn is exactly the baked mesh.</para></summary>
    internal static class Rig
    {
        /// <summary>A 3x4 affine matrix in doubles (row-major).</summary>
        sealed class Aff
        {
            readonly double[] a = new double[12];
            double this[int r, int c] { get => a[r * 4 + c]; set => a[r * 4 + c] = value; }

            public static Aff Of(Matrix4x4 m)
            {
                var x = new Aff();
                for (int r = 0; r < 3; r++) for (int c = 0; c < 4; c++) x[r, c] = m[r, c];
                return x;
            }

            public static Aff Trs(Vector3 p, Quaternion q, Vector3 s)
            {
                double x = q.x, y = q.y, z = q.z, w = q.w, n = System.Math.Sqrt(x * x + y * y + z * z + w * w);
                if (n < 1e-12) { x = y = z = 0; w = 1; } else { x /= n; y /= n; z /= n; w /= n; }
                var r = new Aff();
                double[,] rot =
                {
                    { 1 - 2 * (y * y + z * z), 2 * (x * y - z * w), 2 * (x * z + y * w) },
                    { 2 * (x * y + z * w), 1 - 2 * (x * x + z * z), 2 * (y * z - x * w) },
                    { 2 * (x * z - y * w), 2 * (y * z + x * w), 1 - 2 * (x * x + y * y) },
                };
                double[] sc = { s.x, s.y, s.z };
                for (int i = 0; i < 3; i++) for (int j = 0; j < 3; j++) r[i, j] = rot[i, j] * sc[j];
                r[0, 3] = p.x; r[1, 3] = p.y; r[2, 3] = p.z;
                return r;
            }

            public static Aff operator *(Aff l, Aff k)
            {
                var o = new Aff();
                for (int r = 0; r < 3; r++)
                    for (int c = 0; c < 4; c++)
                    {
                        double v = l[r, 0] * k[0, c] + l[r, 1] * k[1, c] + l[r, 2] * k[2, c];
                        if (c == 3) v += l[r, 3];
                        o[r, c] = v;
                    }
                return o;
            }

            public double Det => this[0, 0] * (this[1, 1] * this[2, 2] - this[1, 2] * this[2, 1])
                               - this[0, 1] * (this[1, 0] * this[2, 2] - this[1, 2] * this[2, 0])
                               + this[0, 2] * (this[1, 0] * this[2, 1] - this[1, 1] * this[2, 0]);

            /// <summary>The inverse, or null when the matrix squashes space flat.</summary>
            public Aff Inverse()
            {
                double d = Det;
                if (double.IsNaN(d) || System.Math.Abs(d) < 1e-300) return null;
                var o = new Aff();
                o[0, 0] = (this[1, 1] * this[2, 2] - this[1, 2] * this[2, 1]) / d;
                o[0, 1] = (this[0, 2] * this[2, 1] - this[0, 1] * this[2, 2]) / d;
                o[0, 2] = (this[0, 1] * this[1, 2] - this[0, 2] * this[1, 1]) / d;
                o[1, 0] = (this[1, 2] * this[2, 0] - this[1, 0] * this[2, 2]) / d;
                o[1, 1] = (this[0, 0] * this[2, 2] - this[0, 2] * this[2, 0]) / d;
                o[1, 2] = (this[0, 2] * this[1, 0] - this[0, 0] * this[1, 2]) / d;
                o[2, 0] = (this[1, 0] * this[2, 1] - this[1, 1] * this[2, 0]) / d;
                o[2, 1] = (this[0, 1] * this[2, 0] - this[0, 0] * this[2, 1]) / d;
                o[2, 2] = (this[0, 0] * this[1, 1] - this[0, 1] * this[1, 0]) / d;
                for (int r = 0; r < 3; r++) o[r, 3] = -(o[r, 0] * this[0, 3] + o[r, 1] * this[1, 3] + o[r, 2] * this[2, 3]);
                return o;
            }

            /// <summary>The transpose of the 3x3 part (no move): for normals, used on the inverse.</summary>
            public Aff Transposed3()
            {
                var o = new Aff();
                for (int r = 0; r < 3; r++) for (int c = 0; c < 3; c++) o[r, c] = this[c, r];
                return o;
            }

            public Vector3 Point(Vector3 v) => new Vector3(
                (float)(this[0, 0] * v.x + this[0, 1] * v.y + this[0, 2] * v.z + this[0, 3]),
                (float)(this[1, 0] * v.x + this[1, 1] * v.y + this[1, 2] * v.z + this[1, 3]),
                (float)(this[2, 0] * v.x + this[2, 1] * v.y + this[2, 2] * v.z + this[2, 3]));

            public Vector3 Dir(Vector3 v) => new Vector3(
                (float)(this[0, 0] * v.x + this[0, 1] * v.y + this[0, 2] * v.z),
                (float)(this[1, 0] * v.x + this[1, 1] * v.y + this[1, 2] * v.z),
                (float)(this[2, 0] * v.x + this[2, 1] * v.y + this[2, 2] * v.z));

            public Vector3 Pos => new Vector3((float)this[0, 3], (float)this[1, 3], (float)this[2, 3]);

            /// <summary>How long a column (an axis) is: the scale along it.</summary>
            public double ColLength(int c) => System.Math.Sqrt(this[0, c] * this[0, c] + this[1, c] * this[1, c] + this[2, c] * this[2, c]);

            /// <summary>Which way it faces, ignoring scale, shear and mirroring (the mirror goes into the vertices).</summary>
            public Quaternion Rotation(Quaternion fallback)
            {
                double ly = ColLength(1), lz = ColLength(2);
                if (!(ly > 1e-300) || !(lz > 1e-300)) return fallback;
                var z = new Vector3((float)(this[0, 2] / lz), (float)(this[1, 2] / lz), (float)(this[2, 2] / lz));
                var y = new Vector3((float)(this[0, 1] / ly), (float)(this[1, 1] / ly), (float)(this[2, 1] / ly));
                if (Vector3.Cross(z, y).sqrMagnitude < 1e-8f) return fallback;
                return Quaternion.LookRotation(z, y);
            }

            public Matrix4x4 ToMatrix()
            {
                var m = Matrix4x4.identity;
                for (int r = 0; r < 3; r++) for (int c = 0; c < 4; c++) m[r, c] = (float)this[r, c];
                return m;
            }
        }

        static void PreOrder(Transform t, List<Transform> into)
        {
            into.Add(t);
            for (int i = 0; i < t.childCount; i++) PreOrder(t.GetChild(i), into);
        }

        /// <summary>Puts the model's bones in their bind pose and rebuilds the rig at 1:1 scale (see the class). Returns the
        /// turn that stands the model the way the file's own pose did (as <see cref="MonsterType.ToBindPose"/> does), or
        /// null when it can't be done here (a mesh not imported readable): the caller then falls back to ToBindPose.</summary>
        internal static Quaternion? Normalise(GameObject m, string who)
        {
            var root = m.transform;
            var order = new List<Transform>(); PreOrder(root, order);
            var skins = m.GetComponentsInChildren<SkinnedMeshRenderer>(true).Where(s => s.sharedMesh != null).ToList();
            var statics = m.GetComponentsInChildren<MeshFilter>(true).Where(f => f.sharedMesh != null && f.GetComponent<MeshRenderer>() != null).ToList();
            if (skins.Count == 0 && statics.Count == 0) return null;
            var unreadable = skins.Select(s => s.sharedMesh).Concat(statics.Select(f => f.sharedMesh)).FirstOrDefault(x => !x.isReadable);
            if (unreadable != null)
            {
                Plugin.Log.LogWarning($"{who}: mesh {unreadable.name} isn't readable, so its rig keeps the file's scales (build the bundle with MonsterBundleBuilder, which imports models readable)");
                return null;
            }

            // where everything is now (the file's pose), in the model holder's space, including the model's own scale
            var old = new Dictionary<Transform, Aff>();
            foreach (var t in order) old[t] = (t == root ? Aff.Trs(Vector3.zero, Quaternion.identity, Vector3.one) : old[t.parent]) * Aff.Trs(t.localPosition, t.localRotation, t.localScale);

            // where each bone belongs: the renderer's matrix times its bind pose's inverse (the first mesh using a bone decides)
            var want = new Dictionary<Transform, Aff>();
            foreach (var sk in skins)
            {
                var bones = sk.bones; var binds = sk.sharedMesh.bindposes; var at = old[sk.transform];
                for (int i = 0; i < bones.Length && i < binds.Length; i++)
                {
                    var b = bones[i];
                    if (b == null || !old.ContainsKey(b) || want.ContainsKey(b)) continue;
                    var inv = Aff.Of(binds[i]).Inverse();
                    if (inv != null) want[b] = at * inv;
                }
            }

            // the new pose: bones where they belong, everything else carried along by its parent
            var neu = new Dictionary<Transform, Aff>();
            foreach (var t in order)
                neu[t] = want.TryGetValue(t, out var w) ? w : t == root ? old[t] : neu[t.parent] * Aff.Trs(t.localPosition, t.localRotation, t.localScale);

            // each transform's new frame: same place, same facing, scale 1
            var pos = new Dictionary<Transform, Vector3>(); var rot = new Dictionary<Transform, Quaternion>();
            foreach (var t in order) { pos[t] = neu[t].Pos; rot[t] = neu[t].Rotation(t == root ? Quaternion.identity : rot[t.parent]); }
            Aff Frame(Transform t) => Aff.Trs(pos[t], rot[t], Vector3.one);

            double smallest = double.MaxValue, largest = 0;
            foreach (var t in order) for (int c = 0; c < 3; c++) { var l = old[t].ColLength(c); if (l > 0) { smallest = System.Math.Min(smallest, l); largest = System.Math.Max(largest, l); } }

            // the meshes, in their renderer's new frame, in metres
            int meshes = 0, mirrored = 0;
            foreach (var sk in skins)
            {
                var src = sk.sharedMesh;
                bool rigged = sk.bones.Length > 0 && src.bindposes.Length > 0;
                var frameInv = Frame(sk.transform).Inverse();
                // a rigged mesh is drawn, in its bind pose, as its renderer's old matrix times its vertices; an unrigged one
                // follows its renderer
                var made = Rebake(src, frameInv * (rigged ? old[sk.transform] : neu[sk.transform]), ref mirrored);
                if (made == null) continue;
                if (rigged)
                {
                    var bones = sk.bones; var binds = new Matrix4x4[src.bindposes.Length]; var fr = Frame(sk.transform);
                    for (int i = 0; i < binds.Length; i++)
                        binds[i] = i < bones.Length && bones[i] != null && pos.ContainsKey(bones[i]) ? (Frame(bones[i]).Inverse() * fr).ToMatrix() : Matrix4x4.identity;
                    made.bindposes = binds;
                }
                sk.sharedMesh = made;
                sk.updateWhenOffscreen = true;
                meshes++;
            }
            foreach (var mf in statics)
            {
                var made = Rebake(mf.sharedMesh, Frame(mf.transform).Inverse() * neu[mf.transform], ref mirrored);
                if (made == null) continue;
                mf.sharedMesh = made;
                meshes++;
            }

            // the turn that stands it up as the file's pose did: from the skeleton's direction (top bone to head) before and after
            var turn = Quaternion.identity;
            if (want.Count > 0)
            {
                int Depth(Transform t) { int d = 0; while (t != null) { d++; t = t.parent; } return d; }
                var top = want.Keys.OrderBy(Depth).First();
                var head = Motion.FindHead(root);
                var refBone = head != null && want.ContainsKey(head) ? head : want.Keys.OrderByDescending(t => (old[t].Pos - old[top].Pos).sqrMagnitude).First();
                var was = old[refBone].Pos - old[top].Pos;
                var now = neu[refBone].Pos - neu[top].Pos;
                if (refBone != top && was.sqrMagnitude > 1e-12f && now.sqrMagnitude > 1e-12f)
                {
                    var q = Quaternion.FromToRotation(now, was);
                    Vector3 Snap(Vector3 v)
                    {
                        var a = new Vector3(Mathf.Abs(v.x), Mathf.Abs(v.y), Mathf.Abs(v.z));
                        return a.x >= a.y && a.x >= a.z ? new Vector3(Mathf.Sign(v.x), 0, 0) : a.y >= a.z ? new Vector3(0, Mathf.Sign(v.y), 0) : new Vector3(0, 0, Mathf.Sign(v.z));
                    }
                    var f = Snap(q * Vector3.forward); var u = Snap(q * Vector3.up);
                    if (Mathf.Abs(Vector3.Dot(f, u)) < 0.5f) turn = Quaternion.LookRotation(f, u);
                }
            }

            // last, the transforms themselves (parents first)
            foreach (var t in order)
            {
                if (t == root) { t.localPosition = pos[t]; t.localRotation = rot[t]; }
                else
                {
                    var pr = Quaternion.Inverse(rot[t.parent]);
                    t.localPosition = pr * (pos[t] - pos[t.parent]);
                    t.localRotation = pr * rot[t];
                }
                t.localScale = Vector3.one;
            }
            Plugin.Log.LogInfo($"{who}: rig rebuilt at 1:1 scale ({want.Count} bones in their bind pose, {meshes} meshes in metres{(mirrored > 0 ? $", {mirrored} mirrored" : "")}; the file's parts were scaled {smallest:G3} to {largest:G3})");
            return turn;
        }

        /// <summary>A copy of the mesh with its vertices, normals, tangents and shape keys moved by <paramref name="by"/>.</summary>
        static Mesh Rebake(Mesh src, Aff by, ref int mirrored)
        {
            if (by == null) return null;
            var inv = by.Inverse();
            var normalBy = inv?.Transposed3();
            bool flip = by.Det < 0;
            var made = Object.Instantiate(src);
            made.name = src.name;
            var v = src.vertices;
            for (int i = 0; i < v.Length; i++) v[i] = by.Point(v[i]);
            made.vertices = v;
            var n = src.normals;
            if (normalBy != null && n.Length == v.Length) { for (int i = 0; i < n.Length; i++) n[i] = normalBy.Dir(n[i]).normalized; made.normals = n; }
            var tg = src.tangents;
            if (tg.Length == v.Length)
            {
                for (int i = 0; i < tg.Length; i++) { var d = by.Dir(new Vector3(tg[i].x, tg[i].y, tg[i].z)).normalized; tg[i] = new Vector4(d.x, d.y, d.z, flip ? -tg[i].w : tg[i].w); }
                made.tangents = tg;
            }
            if (src.blendShapeCount > 0)
            {
                made.ClearBlendShapes();
                var dv = new Vector3[v.Length]; var dn = new Vector3[v.Length]; var dt = new Vector3[v.Length];
                for (int s = 0; s < src.blendShapeCount; s++)
                    for (int f = 0; f < src.GetBlendShapeFrameCount(s); f++)
                    {
                        src.GetBlendShapeFrameVertices(s, f, dv, dn, dt);
                        for (int i = 0; i < v.Length; i++) { dv[i] = by.Dir(dv[i]); dn[i] = normalBy != null ? normalBy.Dir(dn[i]) : dn[i]; dt[i] = by.Dir(dt[i]); }
                        made.AddBlendShapeFrame(src.GetBlendShapeName(s), src.GetBlendShapeFrameWeight(s, f), dv, dn, dt);
                    }
            }
            if (flip)
            {
                // a mirroring matrix baked into the vertices turns the faces inside out: turn them back
                mirrored++;
                for (int s = 0; s < made.subMeshCount; s++)
                {
                    if (made.GetTopology(s) != MeshTopology.Triangles) continue;
                    var idx = made.GetIndices(s, true);
                    for (int i = 0; i + 2 < idx.Length; i += 3) { var x = idx[i + 1]; idx[i + 1] = idx[i + 2]; idx[i + 2] = x; }
                    made.SetIndices(idx, MeshTopology.Triangles, s, false, 0);
                }
            }
            made.RecalculateBounds();
            return made;
        }
    }
}
