"""
Blender (headless) step: turn Poly Haven CC0 scanned rocks into small game meshes.

  blender -b --factory-startup --python Tools/art/decimate_rocks.py -- <models_dir> <out.bytes>

For every model folder in <models_dir> (each holds one *_1k.gltf) it imports the scan, joins it, decimates it to
two triangle budgets (LOD "hi" for liftable rocks near the hand, "lo" for scenery), centres it on its bounds and scales
it so its largest side is 1 unit (the size the game's old procedural rocks had). Output is one little-endian binary
file read by Meshes.LoadScannedRocks():

  int32 magic 'RSRK', int32 version 1, int32 meshCount
  per mesh: int32 nameLen, utf8 name, int32 vertCount, int32 indexCount,
            vertCount * (float32 px,py,pz, nx,ny,nz)   in Unity axes (Y up, left-handed)
            indexCount * uint16                         front faces wound the way Unity expects
"""
import os
import struct
import sys

import bpy
import bmesh
from mathutils import Vector

BUDGETS = {"hi": 1600, "lo": 420}

argv = sys.argv[sys.argv.index("--") + 1:]
models_dir, out_path = argv[0], argv[1]


def clear():
    bpy.ops.object.select_all(action="SELECT")
    bpy.ops.object.delete()
    for m in list(bpy.data.meshes):
        bpy.data.meshes.remove(m)


def import_joined(gltf):
    clear()
    bpy.ops.import_scene.gltf(filepath=gltf)
    meshes = [o for o in bpy.context.scene.objects if o.type == "MESH"]
    # Some scans ship several LODs in one file: keep only the most detailed one.
    lod0 = [o for o in meshes if "_LOD0" in o.name]
    if lod0:
        for o in meshes:
            if o not in lod0:
                bpy.data.objects.remove(o, do_unlink=True)
        meshes = lod0
    bpy.ops.object.select_all(action="DESELECT")
    for o in meshes:
        o.select_set(True)
    bpy.context.view_layer.objects.active = meshes[0]
    if len(meshes) > 1:
        bpy.ops.object.join()
    obj = bpy.context.view_layer.objects.active
    bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)
    # clear parents left by the importer so the world transform is baked
    obj.parent = None
    return obj


def decimated_copy(src, target_tris):
    obj = src.copy()
    obj.data = src.data.copy()
    bpy.context.scene.collection.objects.link(obj)
    bm = bmesh.new()
    bm.from_mesh(obj.data)
    bmesh.ops.remove_doubles(bm, verts=bm.verts, dist=1e-5)
    bmesh.ops.triangulate(bm, faces=bm.faces)
    bm.to_mesh(obj.data)
    bm.free()
    tris = len(obj.data.polygons)
    if tris > target_tris:
        mod = obj.modifiers.new("dec", "DECIMATE")
        mod.decimate_type = "COLLAPSE"
        mod.ratio = target_tris / tris
        mod.use_collapse_triangulate = True
        bpy.context.view_layer.objects.active = obj
        bpy.ops.object.modifier_apply(modifier=mod.name)
    for p in obj.data.polygons:
        p.use_smooth = True
    return obj


def export_mesh(obj):
    me = obj.data
    me.calc_loop_triangles()
    co = [v.co.copy() for v in me.vertices]
    lo = Vector((min(c.x for c in co), min(c.y for c in co), min(c.z for c in co)))
    hi = Vector((max(c.x for c in co), max(c.y for c in co), max(c.z for c in co)))
    centre = (lo + hi) * 0.5
    scale = 1.0 / max(hi - lo)
    normals = [v.normal.copy() for v in me.vertices]
    # Blender (x, y, z) right-handed Z-up -> Unity (x, z, y) left-handed Y-up. The axis swap is a reflection, so
    # every triangle's winding is checked against its smooth normals below and re-wound where needed.
    verts = [((c.x - centre.x) * scale, (c.z - centre.z) * scale, (c.y - centre.y) * scale) for c in co]
    norms = [(n.x, n.z, n.y) for n in normals]
    idx = []
    flipped = 0
    for t in me.loop_triangles:
        a, b, c = t.vertices
        pa, pb, pc = Vector(verts[a]), Vector(verts[b]), Vector(verts[c])
        face_n = (pb - pa).cross(pc - pa)
        avg_n = Vector(norms[a]) + Vector(norms[b]) + Vector(norms[c])
        # Unity treats a triangle as front-facing when cross(b-a, c-a) points out of the surface (that is what
        # Mesh.RecalculateNormals produces), so make each triangle agree with its smooth vertex normals.
        if face_n.dot(avg_n) < 0:
            b, c = c, b
            flipped += 1
        idx += [a, b, c]
    if len(verts) > 65535:
        raise SystemExit("too many vertices for uint16 indices")
    return verts, norms, idx, flipped


meshes = []
for name in sorted(os.listdir(models_dir)):
    folder = os.path.join(models_dir, name)
    gltfs = [f for f in os.listdir(folder) if f.endswith(".gltf")]
    if not gltfs:
        continue
    src = import_joined(os.path.join(folder, gltfs[0]))
    src_tris = sum(len(p.vertices) - 2 for p in src.data.polygons)
    for lod, budget in BUDGETS.items():
        obj = decimated_copy(src, budget)
        verts, norms, idx, flipped = export_mesh(obj)
        meshes.append((f"{name}_{lod}", verts, norms, idx))
        print(f"[rocks] {name}_{lod}: {src_tris} -> {len(idx) // 3} tris, {len(verts)} verts, {flipped} triangles re-wound")
        bpy.data.objects.remove(obj, do_unlink=True)

with open(out_path, "wb") as f:
    f.write(struct.pack("<4sii", b"RSRK", 1, len(meshes)))
    for name, verts, norms, idx in meshes:
        nb = name.encode("utf-8")
        f.write(struct.pack("<i", len(nb)))
        f.write(nb)
        f.write(struct.pack("<ii", len(verts), len(idx)))
        for p, n in zip(verts, norms):
            f.write(struct.pack("<6f", p[0], p[1], p[2], n[0], n[1], n[2]))
        f.write(struct.pack(f"<{len(idx)}H", *idx))
print(f"[rocks] wrote {len(meshes)} meshes to {out_path} ({os.path.getsize(out_path) // 1024} KB)")
