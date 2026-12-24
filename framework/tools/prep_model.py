"""blender -b --factory-startup -P tools/prep_model.py -- <model.glb|.gltf|.fbx|.blend> <out folder> <Name> [target triangles] [delete object names, comma-separated]
Gets a checked model ready for tools/build_monster.sh (procedures/model-checklist.md):
- a .glb is first rewritten with its skeleton in its bind pose (joints at their inverse bind matrices, skinned mesh nodes at
  the origin, animations dropped) so Blender doesn't skin the meshes into the file's pose (--file-pose skips this),
- deletes the named stray objects,
- decimates meshes over budget so the whole model is about the target (default 15000) triangles (vertex groups survive),
- saves the textures by role, named the way the bundle builder looks for them: <Name>.png (base colour, also named after
  each material), <name>_normal.png, <name>_emissive.png, <name>_metalrough.png (glTF packing: G roughness, B metal),
- exports <Name>.fbx with no folder paths inside (STRIP, then the header's own path blanked).
Prints PREP lines with what it did, including each mesh's size against the source file; exits with an error (PREP FAILED)
when a mesh's proportions differ from the file's by more than 0.05."""
import bpy, sys, os

argv = sys.argv[sys.argv.index("--") + 1:]
src, out, name = argv[0], argv[1], argv[2]
target = int(argv[3]) if len(argv) > 3 and argv[3] else 15000
drop = [x for x in (argv[4].split(",") if len(argv) > 4 else []) if x]
os.makedirs(out, exist_ok=True)
low = name.lower().replace(" ", "_")

ext = os.path.splitext(src)[1].lower()


def glb_in_bind_pose(path, dest):
    """A copy of a .glb whose skeleton stands in its bind pose: each joint's world matrix set to its inverse bind matrix's
    inverse, each skinned mesh's node at the origin, the animations dropped. Blender's importer otherwise rebuilt the rest
    pose from the file's node pose and skinned the meshes into it, and for some files that squashed them (render run 18,
    2026-12-13: the ditch dog's body came out of prep 1.5 times too wide and 4 times too flat, its rigid eyes exact).
    Returns the mesh sizes in the file (each skinned mesh's own vertices, in metres, glTF axes, Y up)."""
    import json, struct
    import numpy as np
    raw = open(path, "rb").read()
    if raw[:4] != b"glTF":
        return None
    n = struct.unpack_from("<I", raw, 12)[0]
    doc = json.loads(raw[20:20 + n].decode("utf-8"))
    rest = raw[20 + n:]
    blob = b""
    if len(rest) >= 8 and rest[4:8] == b"BIN\x00":
        blob = rest[8:8 + struct.unpack_from("<I", rest, 0)[0]]

    def accessor(i):
        a = doc["accessors"][i]; bv = doc["bufferViews"][a["bufferView"]]
        comps = {"SCALAR": 1, "VEC2": 2, "VEC3": 3, "VEC4": 4, "MAT4": 16}[a["type"]]
        assert a["componentType"] == 5126
        off = bv.get("byteOffset", 0) + a.get("byteOffset", 0)
        stride = bv.get("byteStride", 0) or comps * 4
        rows = [np.frombuffer(blob, dtype="<f4", count=comps, offset=off + k * stride) for k in range(a["count"])]
        return np.array(rows, dtype=float)

    def local(nd):
        if "matrix" in nd:
            return np.array(nd["matrix"], dtype=float).reshape(4, 4).T
        t = nd.get("translation", [0, 0, 0]); x, y, z, w = nd.get("rotation", [0, 0, 0, 1]); sc = nd.get("scale", [1, 1, 1])
        r = np.array([[1 - 2 * (y * y + z * z), 2 * (x * y - z * w), 2 * (x * z + y * w)],
                      [2 * (x * y + z * w), 1 - 2 * (x * x + z * z), 2 * (y * z - x * w)],
                      [2 * (x * z - y * w), 2 * (y * z + x * w), 1 - 2 * (x * x + y * y)]])
        m = np.eye(4); m[:3, :3] = r * np.array(sc); m[:3, 3] = t
        return m

    def put(nd, m):
        for k in ("matrix", "translation", "rotation", "scale"):
            nd.pop(k, None)
        sc = np.linalg.norm(m[:3, :3], axis=0)
        r = m[:3, :3] / np.where(sc > 1e-12, sc, 1)
        if np.linalg.det(r) < 0:
            sc[0] = -sc[0]; r[:, 0] = -r[:, 0]
        tr = np.trace(r)
        if tr > 0:
            q = np.sqrt(tr + 1) * 2; w = q / 4; x = (r[2, 1] - r[1, 2]) / q; y = (r[0, 2] - r[2, 0]) / q; z = (r[1, 0] - r[0, 1]) / q
        elif r[0, 0] > r[1, 1] and r[0, 0] > r[2, 2]:
            q = np.sqrt(1 + r[0, 0] - r[1, 1] - r[2, 2]) * 2; w = (r[2, 1] - r[1, 2]) / q; x = q / 4; y = (r[0, 1] + r[1, 0]) / q; z = (r[0, 2] + r[2, 0]) / q
        elif r[1, 1] > r[2, 2]:
            q = np.sqrt(1 + r[1, 1] - r[0, 0] - r[2, 2]) * 2; w = (r[0, 2] - r[2, 0]) / q; x = (r[0, 1] + r[1, 0]) / q; y = q / 4; z = (r[1, 2] + r[2, 1]) / q
        else:
            q = np.sqrt(1 + r[2, 2] - r[0, 0] - r[1, 1]) * 2; w = (r[1, 0] - r[0, 1]) / q; x = (r[0, 2] + r[2, 0]) / q; y = (r[1, 2] + r[2, 1]) / q; z = q / 4
        nd["translation"] = [float(v) for v in m[:3, 3]]
        nd["rotation"] = [float(x), float(y), float(z), float(w)]
        nd["scale"] = [float(v) for v in sc]

    nodes = doc.get("nodes", [])
    parent = {}
    for i, nd in enumerate(nodes):
        for c in nd.get("children", []):
            parent[c] = i
    old = {}
    def world_old(i):
        if i not in old:
            old[i] = (world_old(parent[i]) if i in parent else np.eye(4)) @ local(nodes[i])
        return old[i]
    want = {}
    for sk in doc.get("skins", []):
        if "inverseBindMatrices" not in sk:
            continue
        ibm = accessor(sk["inverseBindMatrices"]).reshape(-1, 4, 4).transpose(0, 2, 1)
        for j, m in zip(sk["joints"], ibm):
            want.setdefault(j, np.linalg.inv(m))
    for i, nd in enumerate(nodes):
        if "skin" in nd and "mesh" in nd:
            want.setdefault(i, np.eye(4))   # a skinned mesh's node is ignored by glTF: at the origin, it is ignored by Blender too
    new = {}
    def world_new(i):
        if i not in new:
            new[i] = want[i] if i in want else (world_new(parent[i]) if i in parent else np.eye(4)) @ local(nodes[i])
        return new[i]
    for i in range(len(nodes)):
        world_new(i)
    for i in want:
        put(nodes[i], np.linalg.inv(world_new(parent[i])) @ want[i] if i in parent else want[i])
    doc.pop("animations", None)

    sizes = {}
    for nd in nodes:
        if "mesh" not in nd or "skin" not in nd:
            continue
        lo = hi = None
        for pr in doc["meshes"][nd["mesh"]]["primitives"]:
            a = doc["accessors"][pr["attributes"]["POSITION"]]
            if "min" in a and "max" in a:
                lo = a["min"] if lo is None else [min(u, v) for u, v in zip(lo, a["min"])]
                hi = a["max"] if hi is None else [max(u, v) for u, v in zip(hi, a["max"])]
        if lo is not None and nd.get("name"):
            sizes[nd["name"]] = [h - l for h, l in zip(hi, lo)]

    js = json.dumps(doc, separators=(",", ":")).encode("utf-8")
    js += b" " * ((4 - len(js) % 4) % 4)
    body = struct.pack("<II", len(js), 0x4E4F534A) + js
    if blob:
        pad = blob + b"\x00" * ((4 - len(blob) % 4) % 4)
        body += struct.pack("<II", len(pad), 0x004E4942) + pad
    open(dest, "wb").write(struct.pack("<4sII", b"glTF", 2, 12 + len(body)) + body)
    return sizes


file_sizes = {}
if ext == ".blend":
    bpy.ops.wm.open_mainfile(filepath=src)
else:
    bpy.ops.wm.read_factory_settings(use_empty=True)
    if ext == ".glb" and "--file-pose" not in argv:
        bound = os.path.join(out, "_bind_pose.glb")
        file_sizes = glb_in_bind_pose(src, bound) or {}
        bpy.ops.import_scene.gltf(filepath=bound if file_sizes is not None and os.path.exists(bound) else src)
        if os.path.exists(bound):
            os.remove(bound)
    elif ext in (".glb", ".gltf"):
        bpy.ops.import_scene.gltf(filepath=src)
    else:
        bpy.ops.import_scene.fbx(filepath=src)

log = []
strip_bones = "--strip-bones" in argv
multi = len([m for m in bpy.data.materials if m.users]) > 1
if multi:
    # several materials: give each a name no other contains (the bundle builder matches pictures to a material by name)
    for i, m in enumerate([m for m in bpy.data.materials if m.users]):
        safe = "".join(ch for ch in m.name if ch.isalnum())[:20]
        m.name = f"M{i:02d}{safe}"
    log.append("materials renamed: " + ", ".join(m.name for m in bpy.data.materials if m.users))
if strip_bones:
    # keep only bones that move vertices, and the bones above them: control, IK and mechanism bones go
    for arm in [o for o in bpy.data.objects if o.type == "ARMATURE"]:
        used = set()
        for o in bpy.data.objects:
            if o.type != "MESH" or not any(md.type == "ARMATURE" and md.object == arm for md in o.modifiers):
                continue
            weighted = set()
            for v in o.data.vertices:
                for g in v.groups:
                    if g.weight > 0:
                        weighted.add(g.group)
            used |= {o.vertex_groups[i].name for i in weighted if i < len(o.vertex_groups)}
        keep = set()
        for b in arm.data.bones:
            if b.name in used:
                p = b
                while p is not None:
                    keep.add(p.name); p = p.parent
        before = len(arm.data.bones)
        bpy.context.view_layer.objects.active = arm
        bpy.ops.object.mode_set(mode="EDIT")
        for eb in list(arm.data.edit_bones):
            if eb.name not in keep:
                arm.data.edit_bones.remove(eb)
        bpy.ops.object.mode_set(mode="OBJECT")
        log.append(f"bones {arm.name}: {before} -> {len(arm.data.bones)} (kept the ones that move vertices and their parents)")
for n in drop:
    o = bpy.data.objects.get(n)
    if o:
        bpy.data.objects.remove(o, do_unlink=True)
        log.append(f"deleted {n}")

# faces whose material is fully see-through in the file (alpha 0, no picture behind it: helper and proxy shapes, such as
# the prowler's fifteen material_0 parts) go: the bundle keeps no transparency, so they would be drawn solid white
def see_through(mat):
    if mat is None or not mat.use_nodes:
        return False
    bsdf = next((n for n in mat.node_tree.nodes if n.type == "BSDF_PRINCIPLED"), None)
    a = bsdf.inputs.get("Alpha") if bsdf else None
    return a is not None and not a.is_linked and a.default_value < 0.01
for o in [o for o in bpy.data.objects if o.type == "MESH"]:
    gone = [i for i, sl in enumerate(o.material_slots) if see_through(sl.material)]
    if not gone:
        continue
    import bmesh
    bm = bmesh.new(); bm.from_mesh(o.data)
    faces = [f for f in bm.faces if f.material_index in gone]
    if faces:
        bmesh.ops.delete(bm, geom=faces, context="FACES")
        bm.to_mesh(o.data)
        log.append(f"{o.name}: {len(faces)} see-through faces deleted ({', '.join(o.material_slots[i].material.name for i in gone)})")
    bm.free()
for o in [o for o in bpy.data.objects if o.type == "MESH" and len(o.data.polygons) == 0]:
    log.append(f"deleted {o.name} (nothing left to draw)")
    bpy.data.objects.remove(o, do_unlink=True)

meshes = [o for o in bpy.data.objects if o.type == "MESH"]
def tris(o):
    return sum(len(p.vertices) - 2 for p in o.data.polygons)
total = sum(tris(o) for o in meshes)
log.append(f"triangles before: {total}")
if total > target:
    ratio = target / total
    for o in meshes:
        if tris(o) < 500:
            continue
        bpy.context.view_layer.objects.active = o
        for s in bpy.context.selected_objects:
            s.select_set(False)
        o.select_set(True)
        if o.data.shape_keys:
            # shape keys block modifiers; the framework doesn't use them (the basis shape stays)
            o.shape_key_clear()
            log.append(f"shape keys removed from {o.name}")
        # the decimate goes before the armature modifier, so it works on the rest shape
        md = o.modifiers.new("Decimate", "DECIMATE")
        md.ratio = ratio
        while o.modifiers[0] != md:
            bpy.ops.object.modifier_move_up(modifier=md.name)
        bpy.ops.object.modifier_apply(modifier=md.name)
    total = sum(tris(o) for o in meshes)
log.append(f"triangles after: {total}")

def save(img, fname):
    if img is None:
        return
    p = os.path.join(out, fname)
    img.filepath_raw = p
    img.file_format = "PNG"
    img.save()
    log.append(f"texture {fname} from {img.name} ({img.size[0]}x{img.size[1]})")

def image_behind(sock, depth=0):
    if sock is None or not sock.is_linked or depth > 6:
        return None
    n = sock.links[0].from_node
    if n.type == "TEX_IMAGE":
        return n.image
    for i in n.inputs:
        im = image_behind(i, depth + 1)
        if im:
            return im
    return None

def factor_on(sock, depth=0):
    """The constant the value on its way to this socket is multiplied by (Blender's glTF import puts metallicFactor and
    roughnessFactor in a Math Multiply node between the texture and the socket). 1 when there is none."""
    if sock is None or not sock.is_linked or depth > 6:
        return 1.0
    n = sock.links[0].from_node
    if n.type == "MATH" and n.operation == "MULTIPLY":
        f = 1.0
        for i in n.inputs[:2]:
            f *= factor_on(i, depth + 1) if i.is_linked else float(i.default_value)
        return f
    for i in n.inputs:
        if i.is_linked:
            return factor_on(i, depth + 1)
    return 1.0

def metalrough_with_factors(im, metal, rough):
    """A copy of a glTF metal/roughness picture with the material's factors multiplied in (B metal, G roughness): the bundle
    builder reads the picture alone, so a metallicFactor of 0 over a picture whose blue is 1 made the whole model metal
    (render run 10: the spinosaurus, the priest's trousers), which the game's dark rooms draw almost black."""
    if abs(metal - 1.0) < 1e-4 and abs(rough - 1.0) < 1e-4:
        return im
    c = im.copy()
    px = list(c.pixels)
    for i in range(0, len(px), 4):
        px[i + 1] = min(1.0, px[i + 1] * rough)
        px[i + 2] = min(1.0, px[i + 2] * metal)
    c.pixels[:] = px
    log.append(f"metal/roughness picture {im.name}: metal x {metal:g}, roughness x {rough:g} (the material's factors)")
    return c

done = set()
for mat in bpy.data.materials:
    if not mat.use_nodes or mat.users == 0:
        continue
    bsdf = next((n for n in mat.node_tree.nodes if n.type == "BSDF_PRINCIPLED"), None)
    if not bsdf:
        continue
    base = image_behind(bsdf.inputs["Base Color"])
    if base and base.name not in done:
        save(base, f"{mat.name}.png")
        done.add(base.name)
    for role, sock in (("normal", "Normal"), ("emissive", "Emission Color"), ("metalrough", "Metallic")):
        im = image_behind(bsdf.inputs.get(sock))
        if im and role == "metalrough":
            im = metalrough_with_factors(im, factor_on(bsdf.inputs.get("Metallic")), factor_on(bsdf.inputs.get("Roughness")))
        if multi and im:
            save(im, f"{mat.name}_{role}.png")   # named after its material: the builder matches it by name
        elif im and (im.name, role) not in done:
            save(im, f"{low}_{role}.png")
            done.add((im.name, role))

# each mesh's rest size as exported, in the model's units: compare it with the source file before bundling (render run 18:
# the ditch dog's bundle had its body 166 x 309 x 32 where the GLB's is 114 x 314 x 88, its eyes exact)
bad = []
for o in [o for o in bpy.data.objects if o.type == "MESH"]:
    xs = [o.matrix_world @ v.co for v in o.data.vertices]
    if not xs:
        continue
    got = [max(c[i] for c in xs) - min(c[i] for c in xs) for i in range(3)]
    line = f"size {o.name}: " + " x ".join(f"{v:.3g}" for v in got)
    # the self-check: the same shape as the mesh in the source file (proportions, so units and turns don't matter)
    ref = file_sizes.get(o.name) or file_sizes.get(o.name.split(".")[0])
    if ref and max(ref) > 1e-9 and max(got) > 1e-9:
        a = sorted(v / max(got) for v in got); r = sorted(v / max(ref) for v in ref)
        off = max(abs(x - y) for x, y in zip(a, r))
        line += f" (in the file: {' x '.join(f'{v:.3g}' for v in ref)}; proportions off by {off:.2f})"
        if off > 0.05:
            bad.append(o.name)
    log.append(line)

fbx = os.path.join(out, name.replace(" ", "") + ".fbx")
bpy.ops.export_scene.fbx(filepath=fbx, use_selection=False, add_leaf_bones=False, bake_anim=False,
                         path_mode="STRIP", embed_textures=False, apply_scale_options="FBX_SCALE_ALL")
data = open(fbx, "rb").read()
for form in (out, out.replace("\\", "/"), os.path.abspath(out)):
    b = form.encode("utf-8")
    data = data.replace(b, b"_" * len(b))
open(fbx, "wb").write(data)
log.append(f"exported {os.path.basename(fbx)} ({len(data)} bytes)")
print("\n".join("PREP " + l for l in log))
if bad:
    print("PREP FAILED: these meshes don't have the shape they have in the source file: " + ", ".join(bad) +
          ". Don't bundle this export; send the PREP lines back.")
    sys.exit(1)
