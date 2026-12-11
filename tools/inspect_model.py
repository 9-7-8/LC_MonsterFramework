"""blender -b --factory-startup -P tools/inspect_model.py -- <model.glb|.gltf|.fbx|.blend>
Prints what procedures/model-checklist.md asks about a model: rig (armature, bones, skin weights), triangles, materials and
their texture maps (base colour, normal, emissive, metal/rough), animations, size, and the head bone the framework would
pick. Reads only; changes nothing."""
import bpy, sys, os
from mathutils import Vector

path = sys.argv[sys.argv.index("--") + 1]
ext = os.path.splitext(path)[1].lower()
if ext == ".blend":
    bpy.ops.wm.open_mainfile(filepath=path)
else:
    bpy.ops.wm.read_factory_settings(use_empty=True)
    if ext in (".glb", ".gltf"):
        bpy.ops.import_scene.gltf(filepath=path)
    elif ext == ".fbx":
        bpy.ops.import_scene.fbx(filepath=path)
    else:
        raise SystemExit("unknown format " + ext)

out = []
arms = [o for o in bpy.data.objects if o.type == "ARMATURE"]
meshes = [o for o in bpy.data.objects if o.type == "MESH"]
out.append(f"armatures: {len(arms)}")
for a in arms:
    bones = a.data.bones
    out.append(f"  {a.name}: {len(bones)} bones")
    out.append("  bones: " + ", ".join(b.name for b in bones)[:1500])
    for h in ("head", "skull", "neck"):
        hit = [b for b in bones if h in b.name.lower() and len(b.children) <= 4]
        if hit:
            hb = hit[0]
            out.append(f"  head bone the framework picks: {hb.name} (rest head at {tuple(round(x, 2) for x in (a.matrix_world @ hb.head_local))})")
            break
    else:
        out.append("  head bone the framework picks: NONE")

tris = 0
for m in meshes:
    me = m.data
    t = sum(len(p.vertices) - 2 for p in me.polygons)
    tris += t
    mods = [md.type + (":" + md.object.name if md.type == "ARMATURE" and md.object else "") for md in m.modifiers]
    parent_arm = m.parent.name if m.parent and m.parent.type == "ARMATURE" else None
    weighted = set()
    for v in me.vertices:
        for g in v.groups:
            if g.weight > 0:
                weighted.add(g.group)
    out.append(f"mesh {m.name}: {t} triangles, {len(me.vertices)} vertices, modifiers {mods}, parent armature {parent_arm}, "
               f"vertex groups {len(m.vertex_groups)} ({len(weighted)} with weights), shape keys {len(me.shape_keys.key_blocks) if me.shape_keys else 0}, "
               f"materials {[s.material.name if s.material else None for s in m.material_slots]}")
out.append(f"triangles in all: {tris}")

for mat in bpy.data.materials:
    if not mat.use_nodes:
        continue
    bsdf = next((n for n in mat.node_tree.nodes if n.type == "BSDF_PRINCIPLED"), None)
    links = {}
    if bsdf:
        for inp in bsdf.inputs:
            if inp.is_linked:
                src = inp.links[0].from_node
                img = src.image.name if getattr(src, "image", None) else src.type
                links[inp.name] = img
        em = bsdf.inputs.get("Emission Color") or bsdf.inputs.get("Emission")
        strength = bsdf.inputs.get("Emission Strength")
        links["emission strength"] = round(strength.default_value, 2) if strength else None
        if em is not None and not em.is_linked:
            links["emission colour"] = tuple(round(x, 2) for x in em.default_value[:3])
        links["alpha"] = "linked" if bsdf.inputs["Alpha"].is_linked else round(bsdf.inputs["Alpha"].default_value, 2)
    out.append(f"material {mat.name}: blend {getattr(mat, 'blend_method', '?')}, {links}")
for img in bpy.data.images:
    if img.size[0]:
        out.append(f"image {img.name}: {img.size[0]}x{img.size[1]}")

out.append(f"animations: {[a.name for a in bpy.data.actions]}")
pts = [o.matrix_world @ Vector(c) for o in meshes for c in o.bound_box]
if pts:
    lo = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
    hi = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
    size = hi - lo
    out.append(f"size (Blender x, y, z in m): {tuple(round(x, 2) for x in size)}, from {tuple(round(x, 2) for x in lo)} to {tuple(round(x, 2) for x in hi)}")
    long_i = max(range(3), key=lambda i: size[i])
    out.append(f"long axis: {'xyz'[long_i]} (Blender; Unity swaps y and z)")
    # which way the head points: the head bone's side of the middle along the long axis
    for a in arms:
        hb = next((b for h in ("head", "skull", "neck") for b in a.data.bones if h in b.name.lower() and len(b.children) <= 4), None)
        if hb:
            hp = a.matrix_world @ hb.head_local
            mid = (lo + hi) / 2
            off = hp[long_i] - mid[long_i]
            out.append(f"head bone {hb.name} at {tuple(round(x, 2) for x in hp)}: {'+' if off > 0 else '-'}{'xyz'[long_i]} side of the middle "
                       f"({round(off / size[long_i] * 100)}% of the length); Blender's front is -y")
print("\n".join("INSPECT " + l for l in out))
