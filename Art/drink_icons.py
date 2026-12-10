"""
Recipe-book pictures for the ten drinks.

    /Applications/Blender.app/Contents/MacOS/Blender -b -P Art/drink_icons.py -- [out_dir] [id ...]

Builds every drink as a small still life (bottle / glass / props) from simple lathed shapes, renders each one with
EEVEE on a transparent background (512 x 512) and writes <out_dir>/<id>.png. Default out_dir:
Assets/_Project/Resources/UI/Drinks (Drink.Icon loads them from there). Also saves Art/DrinkStudio.blend so the
scenes can be tweaked by hand. The ids are the Resources/Drinks prefab names.
"""
import math
import os
import sys

import bpy
from mathutils import Vector

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(HERE)
argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
OUT = os.path.abspath(argv[0]) if argv else os.path.join(ROOT, "Assets/_Project/Resources/UI/Drinks")
ONLY = set(argv[1:])
SIZE = 512

# ---------------------------------------------------------------------------------------------------- scene


def reset():
    bpy.ops.wm.read_factory_settings(use_empty=True)
    s = bpy.context.scene
    try:
        s.render.engine = "BLENDER_EEVEE_NEXT"
    except TypeError:
        s.render.engine = "BLENDER_EEVEE"
    s.render.resolution_x = s.render.resolution_y = SIZE
    s.render.film_transparent = True
    s.render.image_settings.file_format = "PNG"
    s.render.image_settings.color_mode = "RGBA"
    try:
        s.view_settings.view_transform = "Standard"
    except TypeError:
        pass
    try:
        s.eevee.taa_render_samples = 64
    except AttributeError:
        pass
    w = bpy.data.worlds.new("World")
    s.world = w
    w.use_nodes = True
    bg = next(n for n in w.node_tree.nodes if n.type == "BACKGROUND")
    bg.inputs[0].default_value = (0.62, 0.56, 0.50, 1.0)   # warm tavern ambient
    bg.inputs[1].default_value = 0.55
    return s


def sun(name, rot, energy, color=(1, 1, 1)):
    d = bpy.data.lights.new(name, "SUN")
    d.energy = energy
    d.color = color
    d.angle = math.radians(8)
    o = bpy.data.objects.new(name, d)
    o.rotation_euler = [math.radians(a) for a in rot]
    bpy.context.scene.collection.objects.link(o)
    return o


# ---------------------------------------------------------------------------------------------------- materials

_mats = {}


def mat(name, color, rough=0.45, metal=0.0, alpha=1.0, emit=0.0, coat=0.0):
    key = (name, color, rough, metal, alpha, emit)
    if key in _mats:
        return _mats[key]
    m = bpy.data.materials.new(name)
    m.use_nodes = True
    p = next(n for n in m.node_tree.nodes if n.type == "BSDF_PRINCIPLED")
    p.inputs["Base Color"].default_value = (*color, 1.0)
    p.inputs["Roughness"].default_value = rough
    p.inputs["Metallic"].default_value = metal
    if alpha < 1.0:
        p.inputs["Alpha"].default_value = alpha
        for attr, val in (("surface_render_method", "BLENDED"), ("blend_method", "BLEND")):
            try:
                setattr(m, attr, val)
            except (AttributeError, TypeError):
                pass
        try:
            m.use_backface_culling = False
            m.show_transparent_back = False
        except AttributeError:
            pass
    if emit > 0:
        for nm in ("Emission Color", "Emission"):
            if nm in p.inputs:
                p.inputs[nm].default_value = (*color, 1.0)
                break
        p.inputs["Emission Strength"].default_value = emit
    if coat > 0 and "Coat Weight" in p.inputs:
        p.inputs["Coat Weight"].default_value = coat
    m.diffuse_color = (*color, alpha)
    _mats[key] = m
    return m


def hexc(h):
    h = h.lstrip("#")
    srgb = [int(h[i:i + 2], 16) / 255 for i in (0, 2, 4)]
    return tuple(c / 12.92 if c <= 0.04045 else ((c + 0.055) / 1.055) ** 2.4 for c in srgb)


GLASS = lambda tint="#dfe9ee", a=0.1: mat("Glass_" + tint + str(a), hexc(tint), rough=0.05, alpha=a, coat=0.3)

# ---------------------------------------------------------------------------------------------------- shapes


def link(o, coll):
    coll.objects.link(o)
    return o


def lathe(name, prof, m, coll, at=(0, 0, 0), seg=40, top=True, bottom=True, smooth=True):
    """Spin a (radius, z) profile round Z. Radius 0 points close the shape."""
    verts, faces = [], []
    rings = []
    for r, z in prof:
        if r <= 1e-5:
            verts.append((0, 0, z))
            rings.append([len(verts) - 1])
        else:
            ring = []
            for i in range(seg):
                a = 2 * math.pi * i / seg
                verts.append((r * math.cos(a), r * math.sin(a), z))
                ring.append(len(verts) - 1)
            rings.append(ring)
    for a, b in zip(rings, rings[1:]):
        if len(a) == 1 and len(b) == 1:
            continue
        if len(a) == 1:
            faces += [(a[0], b[i], b[(i + 1) % seg]) for i in range(seg)]
        elif len(b) == 1:
            faces += [(a[i], b[0], a[(i + 1) % seg]) for i in range(seg)]
        else:
            faces += [(a[i], a[(i + 1) % seg], b[(i + 1) % seg], b[i]) for i in range(seg)]
    if bottom and len(rings[0]) > 1:
        faces.append(tuple(reversed(rings[0])))
    if top and len(rings[-1]) > 1:
        faces.append(tuple(rings[-1]))
    me = bpy.data.meshes.new(name)
    me.from_pydata(verts, [], faces)
    me.update()
    me.validate()
    if smooth:
        for p in me.polygons:
            p.use_smooth = len(p.vertices) <= 4
    me.materials.append(m)
    o = bpy.data.objects.new(name, me)
    o.location = at
    return link(o, coll)


def cyl(name, r, h, m, coll, at=(0, 0, 0), seg=40):
    return lathe(name, [(r, 0), (r, h)], m, coll, at=at, seg=seg)


def box(name, size, m, coll, at=(0, 0, 0), rot=(0, 0, 0)):
    bpy.ops.mesh.primitive_cube_add(size=1)
    o = bpy.context.active_object
    for c in o.users_collection:
        c.objects.unlink(o)
    coll.objects.link(o)
    o.name = name
    o.scale = size
    o.location = at
    o.rotation_euler = [math.radians(a) for a in rot]
    o.data.materials.append(m)
    bev = o.modifiers.new("Bevel", "BEVEL")
    bev.width = min(size) * 0.12
    bev.segments = 2
    return o


def sphere(name, r, m, coll, at=(0, 0, 0), scale=(1, 1, 1)):
    bpy.ops.mesh.primitive_uv_sphere_add(radius=r, segments=24, ring_count=12)
    o = bpy.context.active_object
    for c in o.users_collection:
        c.objects.unlink(o)
    coll.objects.link(o)
    o.name = name
    o.location = at
    o.scale = scale
    bpy.ops.object.shade_smooth()
    o.data.materials.append(m)
    return o


def torus(name, R, r, m, coll, at=(0, 0, 0), rot=(0, 0, 0)):
    bpy.ops.mesh.primitive_torus_add(major_radius=R, minor_radius=r, major_segments=32, minor_segments=10)
    o = bpy.context.active_object
    for c in o.users_collection:
        c.objects.unlink(o)
    coll.objects.link(o)
    o.name = name
    o.location = at
    o.rotation_euler = [math.radians(a) for a in rot]
    bpy.ops.object.shade_smooth()
    o.data.materials.append(m)
    return o


# ---------------------------------------------------------------------------------------------------- props


def bottle(coll, at, glass, liquid, label, cap, kind="bordeaux", fill=0.8, label2=None, h=1.0):
    """A wine-style bottle: coloured glass, the drink inside, a paper label and a capsule / cork."""
    x, y = at
    if kind == "bordeaux":
        prof = [(0, 0), (0.17, 0), (0.18, 0.02), (0.18, 0.60), (0.165, 0.66), (0.10, 0.74), (0.062, 0.80), (0.058, 1.0)]
    elif kind == "burgundy":
        prof = [(0, 0), (0.19, 0), (0.20, 0.02), (0.20, 0.42), (0.17, 0.56), (0.11, 0.70), (0.064, 0.82), (0.058, 1.0)]
    elif kind == "flute":
        prof = [(0, 0), (0.14, 0), (0.15, 0.02), (0.15, 0.50), (0.12, 0.66), (0.075, 0.80), (0.052, 0.92), (0.05, 1.05)]
    elif kind == "jug":   # round-bellied demijohn
        prof = [(0, 0), (0.18, 0), (0.25, 0.08), (0.27, 0.22), (0.25, 0.38), (0.17, 0.50), (0.08, 0.58), (0.065, 0.66), (0.065, 0.74)]
    elif kind == "raki":   # slim clear spirit bottle
        prof = [(0, 0), (0.13, 0), (0.14, 0.02), (0.14, 0.66), (0.12, 0.72), (0.06, 0.80), (0.045, 0.86), (0.045, 1.05)]
    else:   # "slim": dessert wine
        prof = [(0, 0), (0.12, 0), (0.13, 0.02), (0.13, 0.70), (0.10, 0.80), (0.05, 0.90), (0.045, 1.1)]
    prof = [(r, z * h) for r, z in prof]
    top = prof[-1][1]
    lathe("Bottle", prof, glass, coll, at=(x, y, 0))
    def r_at(z):
        for (r0, z0), (r1, z1) in zip(prof, prof[1:]):
            if z0 <= z <= z1 and z1 > z0:
                return r0 + (r1 - r0) * (z - z0) / (z1 - z0)
        return prof[-1][0]
    body_r = max(r for r, _ in prof)
    shoulder = max(z for r, z in prof if r >= body_r * 0.97)
    # The drink, a little inside the glass.
    if liquid:
        lz = min(top * fill, top * 0.9)
        zs = [0.015] + [z for _, z in prof if 0.015 < z < lz] + [lz]
        lathe("Liquid", [(0, 0.015)] + [(r_at(z) * 0.93, z) for z in zs] + [(0, lz)], liquid, coll, at=(x, y, 0))
    # Label: a short tube round the body.
    if label:
        lz0, lz1 = shoulder * 0.28, shoulder * 0.78
        rr = max(r_at(lz0), r_at(lz1)) + 0.004
        lathe("Label", [(rr, lz0), (rr, lz1)], label, coll, at=(x, y, 0), top=False, bottom=False)
        if label2:
            band = (lz1 - lz0) * 0.22
            mid = (lz0 + lz1) / 2
            lathe("LabelBand", [(rr + 0.003, mid - band / 2), (rr + 0.003, mid + band / 2)], label2, coll, at=(x, y, 0), top=False, bottom=False)
    # Capsule over the neck.
    nr = prof[-1][0]
    if cap:
        lathe("Capsule", [(0, top + 0.012), (nr + 0.008, top + 0.012), (nr + 0.008, top - 0.12 * h), (0, top - 0.12 * h)], cap, coll, at=(x, y, 0))
    return top


def wine_glass(coll, at, liquid, fill=0.55, s=1.0, tint="#e6eef0"):
    x, y = at
    bowl = [(0, 0.30), (0.06, 0.305), (0.11, 0.34), (0.135, 0.40), (0.13, 0.47), (0.11, 0.55)]
    prof = [(0, 0), (0.11, 0), (0.11, 0.012), (0.018, 0.03), (0.014, 0.26), (0.03, 0.29)] + bowl[1:]
    prof = [(r * s, z * s) for r, z in prof]
    lathe("WineGlass", prof, GLASS(tint), coll, at=(x, y, 0), top=False)
    if liquid:
        zt = (0.30 + (0.55 - 0.30) * fill) * s
        pts = [(0, 0.31 * s)] + [(r * s * 0.93, z * s) for r, z in bowl[1:] if z * s < zt]
        rt = next((r for r, z in zip([b[0] for b in bowl], [b[1] for b in bowl]) if z * s >= zt), bowl[-1][0]) * s * 0.93
        pts += [(rt, zt), (0, zt)]
        lathe("GlassLiquid", pts, liquid, coll, at=(x, y, 0))


def tumbler(coll, at, liquid, fill=0.55, r=0.14, h=0.26, ice=0, tint="#e6eef0"):
    x, y = at
    lathe("Tumbler", [(0, 0), (r * 0.92, 0), (r, 0.03), (r * 1.06, h)], GLASS(tint), coll, at=(x, y, 0), top=False)
    lathe("TumblerBase", [(0, 0.0), (r * 0.9, 0.0), (r * 0.92, 0.035), (0, 0.035)], GLASS(tint, 0.35), coll, at=(x, y, 0))
    if liquid:
        zt = h * fill
        lathe("TumblerLiquid", [(0, 0.035), (r * 0.9, 0.035), (r * (0.92 + 0.14 * zt / h), zt), (0, zt)], liquid, coll, at=(x, y, 0))
    icem = mat("Ice", hexc("#f4fbff"), rough=0.1, alpha=0.55, coat=1.0)
    for i in range(ice):
        a = i * 2.1
        box(f"Ice{i}", (0.085, 0.085, 0.085), icem, coll, at=(x + math.cos(a) * r * 0.4, y + math.sin(a) * r * 0.4, h * fill - 0.02 + i * 0.02), rot=(20 + 15 * i, 10 * i, 30 * i))


def mug(coll, at, beer, foam, r=0.17, h=0.42, fill=0.86):
    x, y = at
    g = GLASS("#eef3e6", 0.12)
    lathe("Mug", [(0, 0), (r, 0), (r, h)], g, coll, at=(x, y, 0), top=False)
    lathe("MugBase", [(0, 0), (r * 0.98, 0), (r * 0.98, 0.05), (0, 0.05)], GLASS("#eef3e6", 0.4), coll, at=(x, y, 0))
    zt = h * fill
    lathe("Beer", [(0, 0.05), (r * 0.95, 0.05), (r * 0.95, zt), (0, zt)], beer, coll, at=(x, y, 0))
    # Foam: a soft dome spilling a little over the rim.
    lathe("Foam", [(0, zt), (r * 1.0, zt), (r * 1.04, zt + 0.04), (r * 0.9, zt + 0.1), (r * 0.5, zt + 0.13), (0, zt + 0.135)], foam, coll, at=(x, y, 0))
    # Handle.
    torus("Handle", 0.11, 0.028, g, coll, at=(x + r + 0.06, y, h * 0.5), rot=(90, 0, 0)).scale = (0.8, 1.0, 1.2)


def pint(coll, at, beer, foam, r=0.15, h=0.5, fill=0.82):
    x, y = at
    lathe("Pint", [(0, 0), (r * 0.78, 0), (r * 0.8, 0.03), (r * 1.0, h * 0.86), (r * 1.03, h * 0.92), (r * 1.0, h)], GLASS("#eef0f2", 0.05), coll, at=(x, y, 0), top=False)
    zt = h * fill
    lathe("Stout", [(0, 0.03), (r * 0.76, 0.03), (r * 0.94, zt), (0, zt)], beer, coll, at=(x, y, 0))
    lathe("Head", [(0, zt), (r * 0.95, zt), (r * 0.99, zt + 0.06), (r * 0.8, zt + 0.09), (0, zt + 0.1)], foam, coll, at=(x, y, 0))


def barley(coll, at, n=3, lean=18):
    x, y = at
    stalk = mat("Straw", hexc("#d9b765"), rough=0.7)
    grain = mat("Grain", hexc("#e6c272"), rough=0.6)
    for k in range(n):
        a = math.radians(-lean + k * lean)
        dx, dz = math.sin(a), math.cos(a)
        L = 0.75 + 0.06 * k
        st = lathe(f"Stalk{k}", [(0.008, 0), (0.008, L)], stalk, coll, at=(x, y + k * 0.03, 0), seg=8)
        st.rotation_euler = (0, a, 0)
        for j in range(9):
            zz = L - 0.03 - j * 0.035
            for side in (-1, 1):
                sphere(f"Kernel{k}_{j}_{side}", 0.018, grain, coll,
                       at=(x + dx * zz + side * 0.014 * dz, y + k * 0.03, dz * zz - side * 0.014 * dx), scale=(0.7, 0.7, 1.4)).rotation_euler = (0, a + side * 0.4, 0)


def barrel(coll, at, r=0.26, h=0.58):
    x, y = at
    wood = mat("BarrelWood", hexc("#8a5a32"), rough=0.75)
    hoop = mat("Hoop", hexc("#3b3633"), rough=0.4, metal=0.8)
    prof = [(0, 0), (r * 0.84, 0)] + [(r * (0.84 + 0.16 * math.sin(math.pi * t / 8)), h * t / 8) for t in range(1, 8)] + [(r * 0.84, h), (0, h)]
    o = lathe("Barrel", prof, wood, coll, at=(x, y, 0), seg=24, smooth=False)
    for i, t in enumerate((0.1, 0.32, 0.68, 0.9)):
        rr = r * (0.84 + 0.16 * math.sin(math.pi * t)) + 0.006
        lathe(f"Hoop{i}", [(rr, h * t - 0.018), (rr, h * t + 0.018)], hoop, coll, at=(x, y, 0), top=False, bottom=False)
    return o


def orange_slice(coll, at, r=0.085, rot=(0, 0, 0)):
    peel = mat("Peel", hexc("#f08a1c"), rough=0.5)
    flesh = mat("Flesh", hexc("#ffc04a"), rough=0.35, emit=0.15)
    o = lathe("Slice", [(0, -0.012), (r, -0.012), (r, 0.012), (0, 0.012)], peel, coll, at=at, seg=32)
    o.rotation_euler = [math.radians(a) for a in rot]
    f = lathe("SliceFlesh", [(0, 0.0125), (r * 0.86, 0.0125), (r * 0.86, 0.0126), (0, 0.0126)], flesh, coll, at=(0, 0, 0), seg=32)
    f.parent = o
    f2 = lathe("SliceFlesh2", [(0, -0.0126), (r * 0.86, -0.0126), (r * 0.86, -0.0125), (0, -0.0125)], flesh, coll, at=(0, 0, 0), seg=32)
    f2.parent = o
    return o


def umbrella(coll, at, color, rot=(0, 25, 0)):
    stick = mat("Stick", hexc("#e8d3a8"), rough=0.6)
    can = mat("Paper_" + color, hexc(color), rough=0.6)
    holder = bpy.data.objects.new("Umbrella", None)
    coll.objects.link(holder)
    holder.location = at
    holder.rotation_euler = [math.radians(a) for a in rot]
    s = lathe("UmbStick", [(0.006, 0), (0.006, 0.36)], stick, coll, seg=8)
    s.parent = holder
    c = lathe("UmbCanopy", [(0, 0.37), (0.15, 0.30), (0.15, 0.295), (0, 0.365)], can, coll, seg=8, smooth=False)
    c.parent = holder
    return holder


def straw(coll, at, color, rot=(0, -12, 0), L=0.6):
    m = mat("Straw_" + color, hexc(color), rough=0.4)
    o = lathe("Straw", [(0.014, 0), (0.014, L)], m, coll, at=at, seg=12)
    o.rotation_euler = [math.radians(a) for a in rot]
    return o


def cork(coll, at, r=0.06, h=0.1):
    lathe("Cork", [(0, 0), (r, 0), (r * 1.05, h), (0, h)], mat("Cork", hexc("#b8895a"), rough=0.85), coll, at=at)


def cloth_cap(coll, at, r, color, dot):
    """Grandma's checked cloth tied over the jug's mouth."""
    x, y, z = at
    cl = mat("Cloth_" + color, hexc(color), rough=0.9)
    lathe("Cloth", [(0, z + 0.05), (r * 1.6, z + 0.02), (r * 1.9, z - 0.04), (r * 1.7, z - 0.10), (r * 1.25, z - 0.08), (r * 1.1, z - 0.02), (0, z + 0.03)],
          cl, coll, at=(x, y, 0), seg=10, smooth=False)
    lathe("String", [(r * 1.08, z - 0.05), (r * 1.08, z - 0.03)], mat("Twine", hexc("#d9c49a"), rough=0.9), coll, at=(x, y, 0), top=False, bottom=False)


def sugar(coll, at, n=3):
    m = mat("Sugar", hexc("#fbf8f2"), rough=0.9)
    x, y = at
    for i in range(n):
        box(f"Sugar{i}", (0.07, 0.07, 0.07), m, coll, at=(x + (i % 2) * 0.08, y + (i // 2) * 0.07 - 0.03, 0.035 + (0.07 if i == 2 else 0)), rot=(0, 0, 12 * i))


def grapes(coll, at, color, n=9, s=0.034):
    m = mat("Grape_" + color, hexc(color), rough=0.25, coat=0.5)
    x, y = at
    pts = [(0, 0, 0)]
    k = 0
    for row, cnt in enumerate((3, 3, 2, 1)):
        for i in range(cnt):
            if k >= n:
                break
            a = i * 2 * math.pi / cnt + row
            pts.append((math.cos(a) * s * (1.4 - row * 0.3), math.sin(a) * s * (1.4 - row * 0.3), -row * s * 1.5))
            k += 1
    for i, (px, py, pz) in enumerate(pts):
        sphere(f"Grape{i}", s, m, coll, at=(x + px, y + py, 0.16 + pz))


def fish(coll, at, rot=0):
    """A little sea bream on a plate: rakı's companion."""
    x, y = at
    plate = mat("Plate", hexc("#f2efe8"), rough=0.3)
    lathe("Plate", [(0, 0), (0.18, 0), (0.24, 0.03), (0.25, 0.035), (0, 0.02)], plate, coll, at=(x, y, 0), seg=40)
    body = mat("Fish", hexc("#b9c2c8"), rough=0.25, metal=0.3)
    f = sphere("FishBody", 0.1, body, coll, at=(x, y, 0.07), scale=(1.6, 0.45, 0.55))
    f.rotation_euler = (0, 0, math.radians(rot))
    t = sphere("FishTail", 0.05, body, coll, at=(x - math.cos(math.radians(rot)) * 0.18, y - math.sin(math.radians(rot)) * 0.18, 0.07), scale=(0.5, 0.3, 1.2))
    t.rotation_euler = (0, 0, math.radians(rot))
    lemon = mat("Lemon", hexc("#f4d83a"), rough=0.45)
    sphere("Lemon", 0.05, lemon, coll, at=(x + 0.12, y + 0.12, 0.06), scale=(1.0, 1.0, 0.5))


def wax(coll, at, r, color):
    """A dripping wax seal over the neck."""
    x, y, z = at
    w = mat("Wax_" + color, hexc(color), rough=0.35, coat=0.6)
    lathe("Wax", [(0, z + 0.02), (r + 0.015, z + 0.01), (r + 0.018, z - 0.14), (0, z - 0.14)], w, coll, at=(x, y, 0))
    for i in range(5):
        a = i * 1.3 + 0.4
        L = 0.06 + 0.05 * ((i * 37) % 3)
        sphere(f"Drip{i}", 0.017, w, coll, at=(x + math.cos(a) * (r + 0.012), y + math.sin(a) * (r + 0.012), z - 0.14 - L / 2), scale=(1, 1, L / 0.034))


# ---------------------------------------------------------------------------------------------------- the ten

WINE_RED = lambda: mat("WineRed", hexc("#5a0b18"), rough=0.12, coat=1)


def d_wine(c):
    # Donkey Killer: cheap red in a rough green bottle with a plain paper label, a tumbler of it.
    bottle(c, (-0.12, 0.05), mat("BottleGreen", hexc("#1f4a26"), rough=0.12, alpha=0.82, coat=1), WINE_RED(),
           mat("Paper", hexc("#e9dcc0"), rough=0.85), mat("CapRed", hexc("#8e1b1b"), rough=0.4),
           label2=mat("Ink", hexc("#8e1b1b"), rough=0.6), kind="bordeaux", h=1.15)
    tumbler(c, (0.24, -0.18), WINE_RED(), fill=0.6)


def d_grandma(c):
    # Grandma's Secret: a round home-made jug of dark red wine, cloth over the mouth, sugar cubes.
    top = bottle(c, (0.0, 0.05), mat("JugGlass", hexc("#3b1218"), rough=0.1, alpha=0.75, coat=1), mat("WineDeep", hexc("#4a0612"), rough=0.12),
                 mat("PaperOld", hexc("#efe3c6"), rough=0.9), None, kind="jug", fill=0.9, h=1.25)
    cloth_cap(c, (0.0, 0.05, top), 0.065, "#c9302c", "#ffffff")
    sugar(c, (0.32, -0.16))


def d_white(c):
    # White Sunset: tall pale-green flute bottle, gold label, a glass of pale gold wine.
    bottle(c, (-0.14, 0.05), mat("BottlePale", hexc("#9cc39a"), rough=0.06, alpha=0.45, coat=1), mat("WineWhite", hexc("#ecd77c"), rough=0.1),
           mat("LabelCream", hexc("#f4ecd6"), rough=0.8), mat("CapGold", hexc("#c9a23a"), rough=0.3, metal=0.9),
           label2=mat("Sunset", hexc("#e6862f"), rough=0.6), kind="flute", h=1.15)
    wine_glass(c, (0.24, -0.16), mat("WineWhite", hexc("#ecd77c"), rough=0.1), fill=0.55, s=1.25)


def d_rose(c):
    # First Kiss: a clear bottle of pink wine, a glass, a red and a green grape.
    bottle(c, (-0.13, 0.06), mat("BottleClear", hexc("#f3e6ea"), rough=0.05, alpha=0.3, coat=1), mat("Rose", hexc("#e8899a"), rough=0.1),
           mat("LabelWhite", hexc("#fbf6f2"), rough=0.8), mat("CapPink", hexc("#d4567a"), rough=0.35),
           label2=mat("Heart", hexc("#d4567a"), rough=0.6), kind="burgundy", h=1.05)
    wine_glass(c, (0.24, -0.16), mat("Rose", hexc("#e8899a"), rough=0.1), fill=0.5, s=1.2)
    grapes(c, (0.08, -0.36), "#6b1e48", n=5, s=0.03)
    grapes(c, (0.36, 0.14), "#b9c85a", n=5, s=0.03)


def d_raki(c):
    # Fisherman's Tears: clear rakı bottle, a tall glass gone milky with water, a fish on a plate.
    bottle(c, (-0.2, 0.1), mat("BottleRaki", hexc("#eef4f6"), rough=0.04, alpha=0.25, coat=1), mat("RakiClear", hexc("#f4f7f8"), rough=0.05, alpha=0.35),
           mat("LabelNavy", hexc("#1d3557"), rough=0.6), mat("CapRedR", hexc("#c1121f"), rough=0.35),
           label2=mat("LabelWhite", hexc("#fbf6f2"), rough=0.8), kind="raki", h=1.15)
    tumbler(c, (0.14, -0.12), mat("LionMilk", hexc("#f3f1ea"), rough=0.35), fill=0.75, r=0.085, h=0.46, ice=1)
    fish(c, (0.18, 0.28), rot=-30)


def d_golden(c):
    # Golden Harvest: a foaming mug of golden beer, barley stalks.
    mug(c, (0.0, 0.0), mat("Lager", hexc("#e8a72a"), rough=0.1, emit=0.08), mat("Foam", hexc("#fffaf0"), rough=0.9))
    barley(c, (-0.32, 0.12))


def d_choir(c):
    # Midnight Choir: a pint of black stout with a cream head, a few roasted grains.
    stout = mat("StoutBlack", hexc("#070302"), rough=0.5)
    p = next(n for n in stout.node_tree.nodes if n.type == "BSDF_PRINCIPLED")
    if "Specular IOR Level" in p.inputs:
        p.inputs["Specular IOR Level"].default_value = 0.15   # keep the world's reflection from greying it
    pint(c, (0.0, 0.0), stout, mat("CreamHead", hexc("#e9d6b0"), rough=0.85))
    roast = mat("Roast", hexc("#3a2215"), rough=0.5)
    for i in range(7):
        a = i * 0.9
        sphere(f"Bean{i}", 0.02, roast, c, at=(0.26 + math.cos(a) * 0.06, -0.12 + math.sin(a) * 0.05, 0.015), scale=(0.7, 0.7, 1.3)).rotation_euler = (1.5, 0, a)


def d_whisky(c):
    # The Lost Barrel: an old barrel and a tumbler of amber whisky on ice.
    barrel(c, (-0.16, 0.18))
    tumbler(c, (0.22, -0.16), mat("Whisky", hexc("#a04f12"), rough=0.08, emit=0.04), fill=0.5, r=0.15, h=0.26, ice=2)


def d_sotb(c):
    # Sex on the Beach: a highball, orange fading to red, orange slice, umbrella and straw.
    r, h = 0.13, 0.5
    lathe("Highball", [(0, 0), (r, 0), (r, h)], GLASS(), c, top=False)
    lathe("HBBase", [(0, 0), (r * 0.97, 0), (r * 0.97, 0.04), (0, 0.04)], GLASS("#e6eef0", 0.4), c)
    lathe("Grenadine", [(0, 0.04), (r * 0.95, 0.04), (r * 0.95, 0.16), (0, 0.16)], mat("Grenadine", hexc("#c8202f"), rough=0.1), c)
    lathe("Sunset2", [(0, 0.16), (r * 0.95, 0.16), (r * 0.95, 0.27), (0, 0.27)], mat("RedOrange", hexc("#ec5a2c"), rough=0.1), c)
    lathe("Juice", [(0, 0.27), (r * 0.95, 0.27), (r * 0.95, 0.42), (0, 0.42)], mat("OrangeJ", hexc("#f9a03c"), rough=0.1, emit=0.08), c)
    orange_slice(c, (r * 0.85, -0.02, h - 0.02), rot=(90, 0, 70))
    umbrella(c, (-0.03, 0.04, 0.3), "#2bb3c0", rot=(-8, -28, 0))
    straw(c, (0.03, 0.02, 0.1), "#ffffff", rot=(10, 14, 0))
    icem = mat("Ice", hexc("#f4fbff"), rough=0.1, alpha=0.55, coat=1.0)
    for i in range(3):
        box(f"Ice{i}", (0.08, 0.08, 0.08), icem, c, at=(0.03 * (i - 1), 0.03 * ((i * 2) % 3 - 1), 0.36 + 0.04 * i), rot=(25 * i, 15, 40 * i))


def d_lastdance(c):
    # One Last Dance: slim bottle of golden sweet wine, dripping red wax seal, a small glass.
    top = bottle(c, (-0.12, 0.06), mat("BottleAmber", hexc("#7a4a12"), rough=0.08, alpha=0.6, coat=1), mat("Dessert", hexc("#d9a43a"), rough=0.1),
                 mat("LabelBlack", hexc("#1e1a1a"), rough=0.6), None, label2=mat("Gold", hexc("#d4af37"), rough=0.3, metal=0.9), kind="slim", h=1.2)
    wax(c, (-0.12, 0.06, top), 0.045 * 1.0, "#9e1b2a")
    wine_glass(c, (0.24, -0.16), mat("Dessert", hexc("#d9a43a"), rough=0.1), fill=0.45, s=0.95)


DRINKS = [
    ("Wine", d_wine),
    ("GrandmasSecret", d_grandma),
    ("WhiteSunset", d_white),
    ("FirstKiss", d_rose),
    ("Raki", d_raki),
    ("GoldenHarvest", d_golden),
    ("MidnightChoir", d_choir),
    ("LostBarrel", d_whisky),
    ("SexOnTheBeach", d_sotb),
    ("OneLastDance", d_lastdance),
]

# ---------------------------------------------------------------------------------------------------- camera + render


def bounds(coll):
    lo = Vector((1e9, 1e9, 1e9))
    hi = -lo
    bpy.context.view_layer.update()
    for o in coll.all_objects:
        if o.type != "MESH":
            continue
        for v in o.bound_box:
            w = o.matrix_world @ Vector(v)
            lo = Vector(map(min, lo, w))
            hi = Vector(map(max, hi, w))
    return lo, hi


def frame(cam, coll, margin=1.04):
    lo, hi = bounds(coll)
    centre = (lo + hi) / 2
    d = cam.matrix_world.to_quaternion() @ Vector((0, 0, -1))
    cam.location = centre - d * 10
    bpy.context.view_layer.update()
    inv = cam.matrix_world.inverted()
    xs, ys = [], []
    for o in coll.all_objects:
        if o.type != "MESH":
            continue
        for v in o.bound_box:
            p = inv @ (o.matrix_world @ Vector(v))
            xs.append(p.x)
            ys.append(p.y)
    cx, cy = (max(xs) + min(xs)) / 2, (max(ys) + min(ys)) / 2
    cam.location = cam.matrix_world @ Vector((cx, cy, 0))
    cam.data.ortho_scale = max(max(xs) - min(xs), max(ys) - min(ys)) * margin


def main():
    s = reset()
    sun("Key", (50, 0, 35), 3.4, (1.0, 0.95, 0.86))
    sun("Rim", (60, 0, 200), 2.2, (0.85, 0.9, 1.0))
    sun("Fill", (75, 0, -60), 0.8)
    camd = bpy.data.cameras.new("Cam")
    camd.type = "ORTHO"
    cam = bpy.data.objects.new("Cam", camd)
    s.collection.objects.link(cam)
    s.camera = cam
    cam.rotation_euler = (math.radians(76), 0, math.radians(28))
    os.makedirs(OUT, exist_ok=True)
    colls = []
    for did, build in DRINKS:
        c = bpy.data.collections.new(did)
        s.collection.children.link(c)
        build(c)
        colls.append((did, c))
    for did, c in colls:
        if ONLY and did not in ONLY:
            continue
        for _, other in colls:
            other.hide_render = other is not c
        frame(cam, c)
        s.render.filepath = os.path.join(OUT, did + ".png")
        bpy.ops.render.render(write_still=True)
        print("[drink_icons] wrote", s.render.filepath)
    # Lay the still lifes out in a row so the saved file is easy to browse.
    for i, (_, c) in enumerate(colls):
        c.hide_render = False
        for o in c.objects:
            if o.parent is None:
                o.location.x += i * 1.4
    bpy.ops.wm.save_as_mainfile(filepath=os.path.join(HERE, "DrinkStudio.blend"))


if __name__ == "__main__":
    main()
