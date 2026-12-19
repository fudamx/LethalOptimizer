"""Regenerate the embedded ship assets with blender --background --python Art/ship.py."""
import bpy
import bmesh
import numpy as np
from pathlib import Path
from struct import pack

out = Path(__file__).resolve().parent
bpy.ops.wm.read_factory_settings(use_empty=True)


def texture(name, pixels):
    h, w, _ = pixels.shape
    image = bpy.data.images.new(name, w, h, alpha=True, is_data=True)
    image.alpha_mode = 'CHANNEL_PACKED'
    image.pixels.foreach_set(pixels.astype('f').ravel())
    image.filepath_raw = str(out / (name + '.png'))
    image.file_format = 'PNG'
    image.save()


# Linear HDRP detail channels: albedo, normal Y, smoothness, normal X.
rng = np.random.default_rng(2154)
grain = rng.uniform(-.5, .5, (512, 512, 4))
detail = [.49, .5, .5, .5] + grain * [.085, .1, .06, .08]
for x, y in rng.integers(0, 512, (640, 2)):
    line = np.arange(rng.integers(2, 15))
    rows = (y + (line * rng.uniform(-.5, .5)).astype(int)) % 512
    detail[rows, (x + line) % 512] += [.055, -.08, .08, .05]
texture('brushed', np.clip(detail, 0, 1))

y, x = np.mgrid[-15.5:16, -15.5:16] / 16
fleck = np.ones((32, 32, 4))
fleck[:, :, 3] = np.maximum(0, 1 - x*x - y*y)**2
texture('mote', fleck)

# Rounded service case. Author in Blender Z-up, export flat faces with the
# same palette slots as the adjacent folders and spray can in CabinMesh.
verts = []
indices = []


def part(name, x, y, z, w, h, depth, paint, radius):
    bpy.ops.mesh.primitive_cube_add(size=1, location=(x, -z, y))
    obj = bpy.context.object
    obj.name = name
    obj.scale = (w, depth, h)
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
    bm = bmesh.new()
    bm.from_mesh(obj.data)
    bmesh.ops.bevel(bm, geom=list(bm.edges), offset=radius, segments=2, profile=.5)
    assert all(edge.is_manifold for edge in bm.edges)
    bm.to_mesh(obj.data)
    bm.free()
    mesh = obj.data
    mesh.update()
    assert not mesh.validate()
    for face in mesh.polygons:
        start = len(verts)
        axis = max(range(3), key=lambda k: abs(face.normal[k]))
        for index in face.vertices:
            p = mesh.vertices[index].co
            u, v = [p[k] / obj.dimensions[k] for k in range(3) if k != axis]
            vx, vy, vz = obj.matrix_world @ p
            verts.append((vx, vz, -vy, (paint + .5 + .92*u)/8, .5 + .92*v))
        for k in range(2, len(face.vertices)):
            indices.extend((start, start + k - 1, start + k))


part('Case', -.25, .095, .05, .64, .19, .43, 6, .014)
part('Seal', -.25, .197, .05, .655, .022, .445, 0, .005)
part('Lid', -.25, .26, .05, .66, .108, .45, 4, .017)
for x in (-.46, -.04):
    part('Clasp', x, .2, -.188, .065, .132, .032, 1, .006)
    part('Catch', x, .19, -.21, .048, .077, .02, 2, .004)
    part('Rib', x, .323, .05, .046, .02, .414, 6, .005)
for x in (-.37, -.13):
    part('Mount', x, .356, .05, .032, .086, .055, 1, .006)
part('Grip', -.25, .404, .05, .27, .044, .055, 0, .012)
assert max(indices) < 65536
with (out / 'case.mesh').open('wb') as stream:
    stream.write(pack('<II', len(verts), len(indices)))
    for vertex in verts:
        stream.write(pack('<5f', *vertex))
    stream.write(pack('<%dH' % len(indices), *indices))
print(len(verts), 'vertices,', len(indices)//3, 'triangles')
