"""blender -b --factory-startup --python tools/prep_eel.py -- --model <eel download .fbx/.glb/.gltf/.blend> --out model [--tris 15000] [--head-bone NAME]
Checks KrazyKaijus's "Eel monster rigged" (CC BY 4.0) against her model rule and gets it ready for the bundle builder:
  1. imports it into an empty scene (a .blend is opened instead)
  2. RIG CHECK: one armature, and every visible mesh is skinned to it (an Armature modifier or armature parent, vertex
     groups named after its bones, and real weights in them). If not, it prints EEL REJECTED with the reason and stops:
     her rule says a model that isn't really rigged gets rejected
  3. applies the scale (Sketchfab lists "Scale transformations: Yes") so the bones and the mesh agree at 1:1
  4. cuts the triangles to --tris (default 15,000; the limit is 25,000) with a Decimate modifier on each mesh, in
     proportion to its share, keeping the vertex groups
  5. head bone: the framework turns a bone named head/skull/neck toward its target. If none is named so, pass --head-bone
     with the right one (the script lists the bones and which end of the chain each is at) and it's renamed Head
  6. exports model/GossEel.fbx (no animations, the framework's usual settings) and copies its texture to model/eel_skin.png
Prints the triangle counts, the bones, and the eel's length after scaling (set ModelScale in Plugin.cs so it comes out
about 6 m long); ends with EEL PREP OK. Only reads the download and writes into --out; nothing else is saved."""
import argparse, os, sys
import bpy

argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
ap = argparse.ArgumentParser(prog="prep_eel.py")
ap.add_argument("--model", required=True)
ap.add_argument("--out", default="model")
ap.add_argument("--tris", type=int, default=15000)
ap.add_argument("--head-bone", default="")
ap.add_argument("--fbx-name", default="GossEel.fbx")
a = ap.parse_args(argv)
out = os.path.abspath(a.out)
os.makedirs(out, exist_ok=True)

def stop(word, msg):
    print(f"EEL {word}:", msg); sys.exit(1)

def tris(o):
    dg = bpy.context.evaluated_depsgraph_get()
    e = o.evaluated_get(dg); m = e.to_mesh(); m.calc_loop_triangles(); n = len(m.loop_triangles)
    e.to_mesh_clear(); return n

# 1. import
src = os.path.abspath(a.model); ext = os.path.splitext(src)[1].lower()
if ext == ".blend": bpy.ops.wm.open_mainfile(filepath=src)
else:
    bpy.ops.wm.read_factory_settings(use_empty=True)
    if ext == ".fbx": bpy.ops.import_scene.fbx(filepath=src, automatic_bone_orientation=False)
    elif ext in (".glb", ".gltf"): bpy.ops.import_scene.gltf(filepath=src)
    else: stop("PREP FAILED", f"can't read {ext} files (FBX, GLB/glTF or .blend)")
if bpy.context.object and bpy.context.object.mode != "OBJECT": bpy.ops.object.mode_set(mode="OBJECT")
scene = bpy.context.scene

# 2. rig check
arms = [o for o in scene.objects if o.type == "ARMATURE"]
if not arms: stop("REJECTED", "no armature: the model isn't rigged")
if len(arms) > 1: print("note: more than one armature:", [o.name for o in arms], "- using the one with the most bones")
arm = max(arms, key=lambda o: len(o.data.bones))
bone_names = {b.name for b in arm.data.bones}
meshes = [o for o in scene.objects if o.type == "MESH" and o.visible_get()]
if not meshes: stop("REJECTED", "no visible mesh")
for o in meshes:
    bound = any(m.type == "ARMATURE" and m.object == arm for m in o.modifiers) or (o.parent == arm and o.parent_type == "ARMATURE")
    groups = {g.index: g.name for g in o.vertex_groups if g.name in bone_names}
    weighted = set()
    for v in o.data.vertices:
        for g in v.groups:
            if g.group in groups and g.weight > 0.001: weighted.add(groups[g.group])
    share = sum(1 for v in o.data.vertices if any(g.group in groups and g.weight > 0.001 for g in v.groups)) / max(1, len(o.data.vertices))
    print(f"{o.name}: {tris(o)} triangles, bound to the armature: {bound}, bones with weights: {len(weighted)}, vertices weighted: {100 * share:.0f}%")
    if not bound or len(weighted) < 2 or share < 0.9:
        stop("REJECTED", f"{o.name} isn't really skinned (bound {bound}, {len(weighted)} weighted bones, {100 * share:.0f}% of vertices weighted)")
    if not any(m.type == "ARMATURE" for m in o.modifiers):
        m = o.modifiers.new("Armature", "ARMATURE"); m.object = arm
print(f"RIG OK: armature {arm.name}, {len(bone_names)} bones, every mesh skinned")

# 3. apply scale
for o in scene.objects: o.select_set(False)
for o in [arm] + meshes: o.select_set(True)
bpy.context.view_layer.objects.active = arm
bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)

# 4. fewer triangles
before = {o.name: tris(o) for o in meshes}; total = sum(before.values())
print("before:", total, "triangles")
if total > a.tris:
    ratio = a.tris / total
    for o in meshes:
        if o.data.shape_keys: print(f"note: {o.name} has shape keys; Decimate drops them (the framework doesn't use them)"); o.shape_key_clear()
        d = o.modifiers.new("Fewer", "DECIMATE"); d.ratio = ratio
        while o.modifiers[0].name != d.name:   # decimate before the armature
            with bpy.context.temp_override(object=o, active_object=o): bpy.ops.object.modifier_move_up(modifier=d.name)
        with bpy.context.temp_override(object=o, active_object=o, selected_objects=[o], selected_editable_objects=[o]):
            bpy.ops.object.modifier_apply(modifier=d.name)
after = sum(tris(o) for o in meshes)
print("after:", after, "triangles", "(OK)" if after <= 25000 else "(STILL OVER 25,000: lower --tris)")

# 5. head bone
def depth(b):
    n = 0
    while b.parent: b = b.parent; n += 1
    return n
named = [b.name for b in arm.data.bones if any(k in b.name.lower() for k in ("head", "skull", "neck"))]
print("bones:", ", ".join(f"{b.name}{' (end of chain)' if not b.children else ''}{' (root)' if not b.parent else ''} d{depth(b)}" for b in arm.data.bones))
if a.head_bone:
    if a.head_bone not in arm.data.bones: stop("PREP FAILED", f"no bone {a.head_bone}")
    arm.data.bones[a.head_bone].name = "Head"; print(f"bone {a.head_bone} -> Head")
elif named: print("head bone found by name:", named[0])
else: stop("PREP FAILED", "no bone is named head/skull/neck: look at the list above (the head is the end of the chain at the mouth) and run again with --head-bone NAME")

# 6. export, and the texture next to it
imgs = {n.image for m in bpy.data.materials if m.use_nodes for n in m.node_tree.nodes if n.type == "TEX_IMAGE" and n.image}
if imgs:
    img = max(imgs, key=lambda i: i.size[0] * i.size[1])
    if img.size[0] == 0: print("note: the texture couldn't be read; copy it into", out, "by hand")
    else:
        if max(img.size) > 2048: img.scale(min(2048, img.size[0]), min(2048, img.size[1]))
        img.filepath_raw = os.path.join(out, "eel_skin.png"); img.file_format = "PNG"; img.save()
        print(f"eel_skin.png: {img.size[0]}x{img.size[1]}")
fbx = os.path.join(out, a.fbx_name)
bpy.ops.export_scene.fbx(filepath=fbx, use_selection=False, object_types={"ARMATURE", "MESH"}, add_leaf_bones=False,
                         bake_anim=False, path_mode="STRIP", embed_textures=False, axis_forward="-Z", axis_up="Y",
                         apply_scale_options="FBX_SCALE_ALL", mesh_smooth_type="FACE")
lo = [min(min((o.matrix_world @ v.co)[i] for v in o.data.vertices) for o in meshes) for i in range(3)]
hi = [max(max((o.matrix_world @ v.co)[i] for v in o.data.vertices) for o in meshes) for i in range(3)]
size = [h - l for h, l in zip(hi, lo)]
print(f"size (Blender units, x y z): {size[0]:.2f} {size[1]:.2f} {size[2]:.2f}; longest {max(size):.2f}; ModelScale for a 6 m eel: {6.0 / max(max(size), 1e-6):.4f} (check against the size the framework logs)")
print("EEL PREP OK", fbx)
