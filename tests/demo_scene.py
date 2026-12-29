"""Builds the small studio scene used for tests. blender -b --python demo_scene.py -- out.blend"""
import bpy, math, sys, random
out = sys.argv[sys.argv.index("--") + 1]
bpy.ops.wm.read_factory_settings(use_empty=True)
sc = bpy.context.scene; sc.render.engine = "CYCLES"
try:
    p = bpy.context.preferences.addons["cycles"].preferences; p.compute_device_type = "OPTIX"; p.get_devices(); [setattr(d, "use", True) for d in p.devices]; sc.cycles.device = "GPU"
except Exception as e: print("cpu", e)
sc.cycles.samples = 48; sc.cycles.use_denoising = True
sc.render.resolution_x, sc.render.resolution_y = 1280, 720
sc.frame_start, sc.frame_end = 1, 60; sc.render.fps = 24
sc.view_settings.view_transform = "AgX"; sc.view_settings.look = next((l for l in ("AgX - Medium High Contrast", "None") if l in [i.identifier for i in sc.view_settings.bl_rna.properties["look"].enum_items] or l == "None"))
def mat(name, col, rough=.5, metal=0, trans=0, coat=0):
    m = bpy.data.materials.new(name); m.use_nodes = True; b = next(n for n in m.node_tree.nodes if n.type == "BSDF_PRINCIPLED")
    b.inputs["Base Color"].default_value = (*col, 1); b.inputs["Roughness"].default_value = rough; b.inputs["Metallic"].default_value = metal
    if trans: b.inputs["Transmission Weight"].default_value = trans; b.inputs["IOR"].default_value = 1.45
    if coat: b.inputs["Coat Weight"].default_value = coat
    return m
def add(kind, m, **k):
    getattr(bpy.ops.mesh, kind)(**k); o = bpy.context.object; o.data.materials.append(m); bpy.ops.object.shade_smooth(); return o
sand, chalk, ink, steel, glass = mat("sand", (.62, .56, .48), .9), mat("chalk", (.82, .80, .76), .75), mat("ink", (.02, .025, .035), .28, coat=.6), mat("steel", (.75, .75, .77), .16, 1), mat("glass", (.93, .97, 1), .02, 0, 1)
floor = add("primitive_plane_add", sand, size=60)
# cyclorama
bpy.ops.mesh.primitive_plane_add(size=60, location=(0, 9, 0), rotation=(math.pi/2, 0, 0)); bpy.context.object.data.materials.append(sand)
arch = add("primitive_torus_add", chalk, major_radius=2.3, minor_radius=.34, major_segments=128, minor_segments=48, location=(0, 2.2, 2.0), rotation=(math.pi/2, 0, 0))
ball = add("primitive_uv_sphere_add", ink, radius=1.05, segments=96, ring_count=48, location=(0, 0, 1.05))
drop = add("primitive_uv_sphere_add", glass, radius=.52, segments=96, ring_count=48, location=(-1.75, -1.1, .52))
bead = add("primitive_uv_sphere_add", steel, radius=.34, segments=96, ring_count=48, location=(1.45, -1.25, .34))
disc = add("primitive_cylinder_add", chalk, radius=1.5, depth=.16, vertices=160, location=(2.6, 1.0, .08))
col = add("primitive_cylinder_add", chalk, radius=.42, depth=2.1, vertices=96, location=(2.9, 1.1, 1.2))
for o in (col, disc): m = o.modifiers.new("b", "BEVEL"); m.width = .05; m.segments = 4
piv = bpy.data.objects.new("orbit", None); sc.collection.objects.link(piv)
def area(loc, rot, size, power, col, parent=None):
    l = bpy.data.lights.new("a", "AREA"); l.energy = power; l.size = size; l.color = col; o = bpy.data.objects.new("a", l); o.location = loc; o.rotation_euler = rot; o.parent = parent; sc.collection.objects.link(o)
    return o
key = area((-5.2, -3.4, 5.2), (math.radians(48), 0, math.radians(-55)), 2.2, 900, (1, .93, .84), piv)
area((6, -2, 3.5), (math.radians(65), 0, math.radians(70)), 4, 160, (.78, .87, 1))
piv.rotation_euler = (0, 0, math.radians(-18)); piv.keyframe_insert("rotation_euler", frame=1); piv.rotation_euler = (0, 0, math.radians(52)); piv.keyframe_insert("rotation_euler", frame=60)
bead.keyframe_insert("location", frame=1); bead.location = (.2, -1.75, .34); bead.keyframe_insert("location", frame=60)
w = bpy.data.worlds.new("w"); sc.world = w; w.use_nodes = True; bg = next(n for n in w.node_tree.nodes if n.type == "BACKGROUND"); bg.inputs[0].default_value = (.55, .62, .72, 1); bg.inputs[1].default_value = .22
cam = bpy.data.cameras.new("c"); cam.lens = 58; cam.dof.use_dof = True; cam.dof.focus_object = ball; cam.dof.aperture_fstop = 2.0
co = bpy.data.objects.new("c", cam); co.location = (.2, -10.2, 2.35); co.rotation_euler = (math.radians(85.5), 0, 0); sc.collection.objects.link(co); sc.camera = co
sc.render.filepath = "//frames/shot_"; bpy.ops.wm.save_as_mainfile(filepath=out)
