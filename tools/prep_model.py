"""blender -b --factory-startup -P tools/prep_model.py -- <model.glb|.gltf|.fbx|.blend> <out folder> <Name> [target triangles] [delete object names, comma-separated]
Gets a checked model ready for tools/build_monster.sh (procedures/model-checklist.md):
- deletes the named stray objects,
- decimates meshes over budget so the whole model is about the target (default 15000) triangles (vertex groups survive),
- saves the textures by role, named the way the bundle builder looks for them: <Name>.png (base colour, also named after
  each material), <name>_normal.png, <name>_emissive.png, <name>_metalrough.png (glTF packing: G roughness, B metal),
- exports <Name>.fbx with no folder paths inside (STRIP, then the header's own path blanked).
Prints PREP lines with what it did."""
import bpy, sys, os

argv = sys.argv[sys.argv.index("--") + 1:]
src, out, name = argv[0], argv[1], argv[2]
target = int(argv[3]) if len(argv) > 3 and argv[3] else 15000
drop = [x for x in (argv[4].split(",") if len(argv) > 4 else []) if x]
os.makedirs(out, exist_ok=True)
low = name.lower().replace(" ", "_")

ext = os.path.splitext(src)[1].lower()
if ext == ".blend":
    bpy.ops.wm.open_mainfile(filepath=src)
else:
    bpy.ops.wm.read_factory_settings(use_empty=True)
    if ext in (".glb", ".gltf"):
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
for o in [o for o in bpy.data.objects if o.type == "MESH"]:
    xs = [o.matrix_world @ v.co for v in o.data.vertices]
    if xs:
        log.append(f"size {o.name}: " + " x ".join(f"{max(c[i] for c in xs) - min(c[i] for c in xs):.3g}" for i in range(3)))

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
