"""
The market stall's goods and awning, in the same style as the recipe-book pictures (shares drink_icons.py's shapes).

    /Applications/Blender.app/Contents/MacOS/Blender -b -P Art/market_goods.py

Writes Assets/_Project/Art/Market/<name>.fbx (Y-up, metres, origin at the bottom centre):
  Goods_Vodka, Goods_PeachLiqueur, Goods_FruitJuice  - what stands on each crate (~0.35 m high)
  Market_Awning                                       - two posts and a striped canopy over the three crates (~3.4 m wide)
  Market_Sign                                         - a blank painted board for a crate's front (the name / price is a TextMesh)
Also previews them to Art/MarketGoods_preview.png and saves Art/MarketGoods.blend.
Run Tools > Vineyard > Setup Recipes afterwards to put them in the scene.
"""
import math
import os
import sys

import bpy
from mathutils import Vector

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import drink_icons as di  # noqa: E402

HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.path.join(os.path.dirname(HERE), "Assets/_Project/Art/Market")
M, H = di.mat, di.hexc


def opaque_glass(color, rough=0.08):
    # FBX carries no reliable transparency into URP: in the world the glass is solid and glossy.
    return M("Glass_" + color, H(color), rough=rough)


def group(name):
    c = bpy.data.collections.new(name)
    bpy.context.scene.collection.children.link(c)
    return c


def vodka(c):
    for i, (x, y) in enumerate(((-0.17, 0.0), (0.0, 0.07), (0.17, 0.0))):
        di.bottle(c, (x, y), opaque_glass("#dce8ee", 0.05), None,
                  M("VodkaLabel", H("#f6f3ec"), rough=0.7), M("VodkaCap", H("#c1121f"), rough=0.35),
                  label2=M("VodkaBand", H("#c1121f"), rough=0.6), kind="raki", h=1.0)


def peach(c):
    for x, y in ((-0.14, 0.04), (0.12, 0.06)):
        di.bottle(c, (x, y), opaque_glass("#c8642a"), None,
                  M("PeachLabel", H("#f4e6c8"), rough=0.7), M("PeachCap", H("#c9a23a"), rough=0.3, metal=0.9),
                  label2=M("PeachBand", H("#e88a4a"), rough=0.6), kind="burgundy", h=0.8)
    skin = M("PeachSkin", H("#f3a15f"), rough=0.75)
    blush = M("PeachBlush", H("#e0604a"), rough=0.75)
    for i, (x, y) in enumerate(((0.0, -0.2), (0.15, -0.22), (-0.13, -0.2))):
        di.sphere(f"Peach{i}", 0.075, skin, c, at=(x, y, 0.072))
        di.sphere(f"PeachBlush{i}", 0.06, blush, c, at=(x + 0.03, y - 0.03, 0.09))


def juice(c):
    # A clay-and-glass jug of orange juice with oranges round it.
    jug = [(0, 0), (0.15, 0), (0.18, 0.08), (0.19, 0.26), (0.15, 0.42), (0.12, 0.5), (0.135, 0.56)]
    di.lathe("Jug", jug, opaque_glass("#f7a32c", 0.15), c, at=(0, 0.04, 0))
    di.lathe("JugRim", [(0.12, 0.54), (0.145, 0.56), (0.145, 0.58), (0.12, 0.58)], M("Clay", H("#b5653a"), rough=0.8), c, at=(0, 0.04, 0), bottom=False)
    di.torus("JugHandle", 0.11, 0.025, M("Clay", H("#b5653a"), rough=0.8), c, at=(0.19, 0.04, 0.33), rot=(90, 0, 0)).scale = (0.7, 1.0, 1.3)
    skin = M("OrangeSkin", H("#f08a1c"), rough=0.6)
    for i, (x, y) in enumerate(((-0.2, -0.16), (-0.04, -0.22), (0.13, -0.18), (-0.24, 0.06))):
        di.sphere(f"Orange{i}", 0.07, skin, c, at=(x, y, 0.068))
    di.orange_slice(c, (0.2, -0.05, 0.02), r=0.07, rot=(0, 0, 0))


def awning(c, width=3.4, depth=1.3, height=2.3):
    wood = M("AwningWood", H("#7a4e2d"), rough=0.8)
    red = M("AwningRed", H("#b8323a"), rough=0.85)
    cream = M("AwningCream", H("#f1e4c8"), rough=0.85)
    for sx in (-1, 1):
        di.box(f"Post{sx}", (0.09, 0.09, height), wood, c, at=(sx * width / 2, depth * 0.5, height / 2))
        di.box(f"FrontPost{sx}", (0.07, 0.07, height - 0.35), wood, c, at=(sx * width / 2, -depth * 0.35, (height - 0.35) / 2))
    di.box("Beam", (width + 0.2, 0.1, 0.1), wood, c, at=(0, depth * 0.5, height))
    di.box("FrontBeam", (width + 0.2, 0.08, 0.08), wood, c, at=(0, -depth * 0.35, height - 0.35))
    # Striped canopy from the back beam down to the front beam, with a scalloped edge toward the customers (-Y).
    back, front = (depth * 0.5, height + 0.05), (-depth * 0.35 - 0.2, height - 0.35 - 0.06)
    run, rise = back[0] - front[0], back[1] - front[1]
    length = math.hypot(run, rise)
    slope = math.degrees(math.atan2(rise, run))
    cy, cz = (back[0] + front[0]) / 2, (back[1] + front[1]) / 2 + 0.05
    n = 9
    sw = (width + 0.3) / n
    for i in range(n):
        x = -width / 2 - 0.15 + sw * (i + 0.5)
        m = red if i % 2 == 0 else cream
        di.box(f"Stripe{i}", (sw, length, 0.025), m, c, at=(x, cy, cz), rot=(slope, 0, 0))
        di.sphere(f"Flap{i}", sw * 0.5, m, c, at=(x, front[0] - 0.01, front[1] + 0.02), scale=(0.98, 0.05, 0.42))
    return c


def sign(c):
    wood = M("SignWood", H("#5c3a22"), rough=0.8)
    di.box("Board", (0.62, 0.035, 0.24), wood, c, at=(0, 0, 0.12))
    di.box("BoardEdge", (0.66, 0.03, 0.03), M("SignTrim", H("#3d2615"), rough=0.8), c, at=(0, 0.004, 0.245))


def export(coll, name):
    bpy.ops.object.select_all(action="DESELECT")
    for o in coll.all_objects:
        o.select_set(True)
    bpy.context.view_layer.objects.active = next(iter(coll.all_objects))
    path = os.path.join(OUT, name + ".fbx")
    bpy.ops.export_scene.fbx(filepath=path, use_selection=True, apply_scale_options="FBX_SCALE_UNITS", axis_forward="-Z", axis_up="Y",
                             object_types={"MESH", "EMPTY"}, mesh_smooth_type="FACE", use_mesh_modifiers=True, bake_space_transform=True,
                             add_leaf_bones=False, path_mode="AUTO")
    print("[market_goods] wrote", path)


def scale_group(coll, s):
    for o in coll.objects:
        if o.parent is None:
            o.location *= s
            o.scale = tuple(v * s for v in o.scale)


def main():
    s = di.reset()
    os.makedirs(OUT, exist_ok=True)
    items = [("Goods_Vodka", vodka, 0.34), ("Goods_PeachLiqueur", peach, 0.36), ("Goods_FruitJuice", juice, 0.5),
             ("Market_Awning", awning, 1.0), ("Market_Sign", sign, 1.0)]
    colls = []
    for name, build, sc in items:
        c = group(name)
        build(c)
        if sc != 1.0:
            scale_group(c, sc)
        bpy.context.view_layer.update()
        export(c, name)
        colls.append(c)
    # Preview: the goods on a row under the awning.
    for c, x in zip(colls[:3], (-1.0, 0.0, 1.0)):
        for o in c.objects:
            if o.parent is None:
                o.location.x += x
                o.location.z += 0.7
    colls[4].hide_render = True
    di.sun("Key", (50, 0, 35), 3.4, (1.0, 0.95, 0.86))
    di.sun("Rim", (60, 0, 200), 2.2, (0.85, 0.9, 1.0))
    camd = bpy.data.cameras.new("Cam")
    cam = bpy.data.objects.new("Cam", camd)
    s.collection.objects.link(cam)
    s.camera = cam
    camd.type = "ORTHO"
    cam.rotation_euler = (math.radians(78), 0, math.radians(18))
    s.render.resolution_x, s.render.resolution_y = 1024, 768
    bpy.context.view_layer.update()
    di.frame(cam, s.collection, 1.05)
    s.render.filepath = os.path.join(HERE, "MarketGoods_preview.png")
    bpy.ops.render.render(write_still=True)
    bpy.ops.wm.save_as_mainfile(filepath=os.path.join(HERE, "MarketGoods.blend"))


main()
