# Makes a small rigged test creature (no animations), the kind of model she'll hand over, to prove the whole path:
# FBX -> Unity bundle -> monster mod. A hunched four-legged body with a head and a tail, skinned to an armature
# (Hips, Spine, Neck, Head, Tail, four legs), one material with a painted texture.
# Run: blender -b --factory-startup -P tools/blender_test_creature.py -- <out folder>
import bpy, bmesh, sys, os, math
from mathutils import Vector

out = os.path.abspath(sys.argv[sys.argv.index("--") + 1])
os.makedirs(out, exist_ok=True)
bpy.ops.wm.read_factory_settings(use_empty=True)

# --- texture: a mottled hide, painted in code
W = 256
img = bpy.data.images.new("Scuttler", W, W)
px = []
for y in range(W):
    for x in range(W):
        n = (math.sin(x * 0.21) * math.cos(y * 0.17) + math.sin((x + y) * 0.07)) * 0.5
        stripe = 0.5 + 0.5 * math.sin(y * 0.09 + math.sin(x * 0.05) * 2)
        r = 0.32 + 0.12 * n + 0.05 * stripe
        g = 0.27 + 0.08 * n
        b = 0.22 + 0.05 * n
        px += [r, g, b, 1.0]
img.pixels = px
png = os.path.join(out, "Scuttler.png")
img.save_render(filepath=png); img.filepath = png; img.source = "FILE"

mat = bpy.data.materials.new("Scuttler")
mat.use_nodes = True
bsdf = mat.node_tree.nodes["Principled BSDF"]
tex = mat.node_tree.nodes.new("ShaderNodeTexImage"); tex.image = img
mat.node_tree.links.new(tex.outputs["Color"], bsdf.inputs["Base Color"])

# --- body parts as one mesh
def part(kind, loc, scale, rot=(0, 0, 0)):
    if kind == "sphere": bpy.ops.mesh.primitive_uv_sphere_add(segments=16, ring_count=10, location=loc)
    else: bpy.ops.mesh.primitive_cylinder_add(vertices=10, location=loc)
    o = bpy.context.active_object; o.scale = scale; o.rotation_euler = rot
    bpy.ops.object.transform_apply(location=False, rotation=True, scale=True)
    return o

parts = [
    part("sphere", (0, 0, 0.75), (0.35, 0.6, 0.3)),            # body (Blender: Y forward, Z up)
    part("sphere", (0, 0.65, 0.95), (0.2, 0.25, 0.2)),         # head
    part("sphere", (0, 0.88, 0.9), (0.09, 0.14, 0.07)),        # snout
    part("cyl", (0, -0.75, 0.7), (0.06, 0.06, 0.35), (math.radians(70), 0, 0)),  # tail
]
for sx in (-1, 1):
    for sy in (-1, 1):
        parts.append(part("cyl", (0.28 * sx, 0.35 * sy, 0.38), (0.06, 0.06, 0.38)))
bpy.ops.object.select_all(action="DESELECT")
for p in parts: p.select_set(True)
bpy.context.view_layer.objects.active = parts[0]
bpy.ops.object.join()
body = bpy.context.active_object; body.name = "ScuttlerBody"
body.data.materials.append(mat)
bpy.ops.object.mode_set(mode="EDIT"); bpy.ops.mesh.select_all(action="SELECT")
bpy.ops.uv.smart_project(); bpy.ops.object.mode_set(mode="OBJECT")
bpy.ops.object.shade_smooth()

# --- armature
bpy.ops.object.armature_add(location=(0, 0, 0))
arm = bpy.context.active_object; arm.name = "ScuttlerRig"
bpy.ops.object.mode_set(mode="EDIT")
eb = arm.data.edit_bones
eb.remove(eb[0])
def bone(name, head, tail, parent=None):
    b = eb.new(name); b.head = head; b.tail = tail
    if parent: b.parent = eb[parent]
    return b
bone("Hips", (0, -0.2, 0.75), (0, 0.1, 0.75))
bone("Spine", (0, 0.1, 0.75), (0, 0.45, 0.85), "Hips")
bone("Neck", (0, 0.45, 0.85), (0, 0.6, 0.95), "Spine")
bone("Head", (0, 0.6, 0.95), (0, 0.95, 0.95), "Neck")
bone("Tail", (0, -0.4, 0.75), (0, -1.05, 0.62), "Hips")
for side, sx in (("L", 1), ("R", -1)):
    bone("LegFront" + side, (0.28 * sx, 0.35, 0.7), (0.28 * sx, 0.35, 0.0), "Spine")
    bone("LegBack" + side, (0.28 * sx, -0.35, 0.7), (0.28 * sx, -0.35, 0.0), "Hips")
bpy.ops.object.mode_set(mode="OBJECT")

bpy.ops.object.select_all(action="DESELECT")
body.select_set(True); arm.select_set(True)
bpy.context.view_layer.objects.active = arm
bpy.ops.object.parent_set(type="ARMATURE_AUTO")

fbx = os.path.join(out, "Scuttler.fbx")
bpy.ops.export_scene.fbx(filepath=fbx, use_selection=False, object_types={"ARMATURE", "MESH"}, add_leaf_bones=False,
                         bake_anim=False, path_mode="STRIP", embed_textures=False, axis_forward="-Z", axis_up="Y",
                         apply_scale_options="FBX_SCALE_ALL", mesh_smooth_type="FACE")
print("CREATURE OK", fbx, len(body.vertex_groups), "vertex groups")

# Blender writes the file's own folder into the FBX's header (DocumentUrl): blank it out, same length, so no machine path
# ships with the model
data = open(fbx, "rb").read()
for form in (out, out.replace("\\", "/")):
    b = form.encode("utf-8")
    data = data.replace(b, b"_" * len(b))
open(fbx, "wb").write(data)
print("PATH BLANKED")
