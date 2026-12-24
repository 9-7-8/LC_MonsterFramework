"""blender -b <whale.blend> --python tools/prep_whale.py -- --out model [--glow-tris 4000]
Gets chakib2456's "Whale" (CC BY 4.0) ready for the bundle builder, and writes model/Whale.fbx and its pictures:
  1. applies every modifier but the armature (the body is half a whale with Mirror and Subdivision on it: the FBX
     would otherwise get only what the exporter makes of them)
  2. slims the glow organ under the head (Cylinder.160, about 24,000 of the model's 26,700 triangles) to --glow-tris
     with a Decimate modifier; its material becomes "whale_glow" (the mod finds it by that name and colours it)
  3. bakes where the skin glows (the skin material mixes its texture with an Emission shader) into a white-on-black
     picture, whale_skin_emit.png, and rebuilds the skin as one Principled material whose Emission Color is that
     picture, so the FBX carries it as the skin's emissive map (the builder uses it; the mod tints it through the colours).
     If the bake comes out empty or nearly all lit, the picture is made from the texture's bright, coloured parts instead
     (the log says which)
  4. renames the head bone Bone.006 to Head (the framework turns the head bone towards its target)
  5. exports model/Whale.fbx (no animations; the same settings as the framework's example) and copies whale_skin.png
Prints what it did and the triangle counts; ends with WHALE PREP OK. Only reads the .blend and writes into --out; the
.blend itself is not saved."""
import argparse, os, sys
import bpy
import numpy as np

argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
ap = argparse.ArgumentParser(prog="prep_whale.py")
ap.add_argument("--out", default="model")
ap.add_argument("--glow-mesh", default="Cylinder.160")
ap.add_argument("--glow-tris", type=int, default=4000)
ap.add_argument("--head-bone", default="Bone.006")
ap.add_argument("--fbx-name", default="Whale.fbx")
a = ap.parse_args(argv)
out = os.path.abspath(a.out)
os.makedirs(out, exist_ok=True)

def fail(msg):
    print("WHALE PREP FAILED:", msg); sys.exit(1)

def tris(o):
    dg = bpy.context.evaluated_depsgraph_get()
    m = o.evaluated_get(dg).to_mesh(); m.calc_loop_triangles(); n = len(m.loop_triangles)
    o.evaluated_get(dg).to_mesh_clear(); return n

if bpy.context.object and bpy.context.object.mode != "OBJECT": bpy.ops.object.mode_set(mode="OBJECT")
scene = bpy.context.scene
arms = [o for o in scene.objects if o.type == "ARMATURE"]
if len(arms) != 1: fail(f"expected one armature, found {len(arms)}")
arm = arms[0]
meshes = [o for o in scene.objects if o.type == "MESH"]
for o in meshes + [arm]:
    o.hide_set(False); o.hide_viewport = False; o.hide_select = False
print("before:", ", ".join(f"{o.name} {tris(o)}" for o in meshes), "triangles")

# 1. apply modifiers (all but the armature), in stack order
for o in meshes:
    if o.data.shape_keys: fail(f"{o.name} has shape keys, so its modifiers can't be applied")
    if o.data.users > 1: o.data = o.data.copy()
    for name, kind in [(m.name, m.type) for m in o.modifiers if m.type != "ARMATURE"]:
        with bpy.context.temp_override(object=o, active_object=o, selected_objects=[o], selected_editable_objects=[o]):
            bpy.ops.object.modifier_apply(modifier=name)
        print(f"applied {kind} on {o.name}")

def is_skinned(o): return any(m.type == "ARMATURE" for m in o.modifiers)
def image_nodes(mat): return [n for n in mat.node_tree.nodes if n.type == "TEX_IMAGE" and n.image] if mat and mat.use_nodes else []
def has_emission(mat):
    return bool(mat and mat.use_nodes and any(n.type == "EMISSION" or (n.type == "BSDF_PRINCIPLED" and (n.inputs["Emission Strength"].default_value > 0 or n.inputs["Emission Strength"].is_linked)) for n in mat.node_tree.nodes))

# 2. the glow organ
organ = scene.objects.get(a.glow_mesh)
if organ is None or organ.type != "MESH":
    # the mesh with the most triangles whose materials glow and have no picture
    cands = [o for o in meshes if o.material_slots and all(has_emission(s.material) and not image_nodes(s.material) for s in o.material_slots if s.material)]
    organ = max(cands, key=tris) if cands else None
    print("glow organ (by its materials):", organ.name if organ else "none")
if organ is not None:
    n = tris(organ)
    if n > a.glow_tris:
        d = organ.modifiers.new("Slim", "DECIMATE"); d.ratio = a.glow_tris / n
        with bpy.context.temp_override(object=organ, active_object=organ, selected_objects=[organ], selected_editable_objects=[organ]):
            bpy.ops.object.modifier_apply(modifier=d.name)
        print(f"decimated {organ.name}: {n} -> {tris(organ)} triangles")
    # its colour: the original Emission colour, else white
    col = (1, 1, 1, 1)
    for s in organ.material_slots:
        if s.material and s.material.use_nodes:
            for nd in s.material.node_tree.nodes:
                if nd.type == "EMISSION": col = tuple(nd.inputs["Color"].default_value)
    g = bpy.data.materials.new("whale_glow"); g.use_nodes = True
    p = g.node_tree.nodes.get("Principled BSDF")
    p.inputs["Base Color"].default_value = (0.02, 0.02, 0.02, 1)
    p.inputs["Emission Color"].default_value = col
    p.inputs["Emission Strength"].default_value = 1.0
    for s in organ.material_slots: s.material = g
    if not organ.material_slots: organ.data.materials.append(g)
    print(f"{organ.name}: material whale_glow (colour {tuple(round(c, 2) for c in col[:3])})")

# 3. the skin's glow
body_cands = [o for o in meshes if is_skinned(o) and o is not organ and any(image_nodes(s.material) for s in o.material_slots)]
if not body_cands: fail("no skinned mesh with a textured material")
body = max(body_cands, key=tris)
skin_mats = [s.material for s in body.material_slots if image_nodes(s.material)]
skin_img = max((n.image for m in skin_mats for n in image_nodes(m)), key=lambda i: i.size[0] * i.size[1])
w, h = skin_img.size
if w == 0: fail(f"the texture {skin_img.name} couldn't be read (is it packed or next to the .blend?)")
print(f"body {body.name}, skin texture {skin_img.name} {w}x{h}, skin materials {[m.name for m in skin_mats]}")

px = np.array(skin_img.pixels[:], dtype=np.float32).reshape(-1, 4)
mask, how = None, None
if any(has_emission(m) for m in skin_mats) and body.data.uv_layers:
    emit = bpy.data.images.new("whale_skin_emit_bake", w, h, alpha=False, float_buffer=True)
    for m in skin_mats:
        t = m.node_tree.nodes.new("ShaderNodeTexImage"); t.image = emit; t.name = "_bake"
        m.node_tree.nodes.active = t
    scene.render.engine = "CYCLES"; scene.cycles.device = "CPU"; scene.cycles.samples = 1
    scene.render.bake.margin = 4
    for o in scene.objects: o.select_set(False)
    body.select_set(True); bpy.context.view_layer.objects.active = body
    bpy.ops.object.bake(type="EMIT")
    e = np.array(emit.pixels[:], dtype=np.float32).reshape(-1, 4)[:, :3].max(axis=1)
    top = float(np.percentile(e, 99.5))
    lit = float((e > 0.25 * top).mean()) if top > 0 else 0.0
    if top > 0.02 and lit < 0.6:
        mask = np.clip(e / top, 0, 1); how = f"baked from the skin's emission ({100 * lit:.1f}% of the texture glows)"
    else:
        print(f"bake not usable (brightest {top:.3f}, {100 * lit:.0f}% lit)")
    for m in skin_mats: m.node_tree.nodes.remove(m.node_tree.nodes["_bake"])
if mask is None:
    rgb = px[:, :3]; v = rgb.max(axis=1); mn = rgb.min(axis=1); s = np.where(v > 0, (v - mn) / np.maximum(v, 1e-6), 0)
    mask = np.clip((v - 0.6) / 0.15, 0, 1) * np.clip((s - 0.3) / 0.15, 0, 1)
    how = f"made from the texture's bright, coloured parts ({100 * float((mask > 0.5).mean()):.1f}% glows)"
img = bpy.data.images.new("whale_skin_emit", w, h, alpha=False)
grey = np.empty((w * h, 4), dtype=np.float32); grey[:, 0] = grey[:, 1] = grey[:, 2] = mask; grey[:, 3] = 1.0
img.pixels[:] = grey.ravel()
img.filepath_raw = os.path.join(out, "whale_skin_emit.png"); img.file_format = "PNG"; img.save()
print("whale_skin_emit.png:", how)

# the skin texture, next to the FBX
skin_out = os.path.join(out, "whale_skin.png")
copy = bpy.data.images.new("whale_skin", w, h, alpha=True); copy.pixels[:] = px.ravel()
copy.filepath_raw = skin_out; copy.file_format = "PNG"; copy.save()
skin = bpy.data.materials.new("whale_skin"); skin.use_nodes = True
nt = skin.node_tree; p = nt.nodes.get("Principled BSDF")
tb = nt.nodes.new("ShaderNodeTexImage"); tb.image = copy; nt.links.new(tb.outputs["Color"], p.inputs["Base Color"])
te = nt.nodes.new("ShaderNodeTexImage"); te.image = img; nt.links.new(te.outputs["Color"], p.inputs["Emission Color"])
p.inputs["Emission Strength"].default_value = 1.0
p.inputs["Roughness"].default_value = 0.6
for s in body.material_slots:
    if s.material in skin_mats: s.material = skin

# 4. the head bone
if a.head_bone in arm.data.bones:
    arm.data.bones[a.head_bone].name = "Head"
    print(f"bone {a.head_bone} -> Head (vertex group on {body.name}: {'Head' in body.vertex_groups})")
elif "Head" not in arm.data.bones:
    fail(f"no bone {a.head_bone}; bones are {[b.name for b in arm.data.bones]}")

# 5. export
fbx = os.path.join(out, a.fbx_name)
bpy.ops.export_scene.fbx(filepath=fbx, use_selection=False, object_types={"ARMATURE", "MESH"}, add_leaf_bones=False,
                         bake_anim=False, path_mode="STRIP", embed_textures=False, axis_forward="-Z", axis_up="Y",
                         apply_scale_options="FBX_SCALE_ALL", mesh_smooth_type="FACE")
data = open(fbx, "rb").read()
for form in {out, out.replace("\\", "/"), os.path.dirname(bpy.data.filepath), os.path.dirname(bpy.data.filepath).replace("\\", "/")}:
    if form:
        b = form.encode("utf-8"); data = data.replace(b, b"_" * len(b))
open(fbx, "wb").write(data)
total = sum(tris(o) for o in meshes)
print("after:", ", ".join(f"{o.name} {tris(o)}" for o in meshes), f"triangles; {total} in all")
print("bones:", [b.name for b in arm.data.bones])
print("WHALE PREP OK", fbx)
