#!/usr/bin/env python3
"""
Build transparent PNG+JSON spritesheets + app.ico for DragonBallBattle/Assets/:
- Scene 1 (Namek Frieza Saga): Nano Banana generated sprites (goku_base, goku_ssj, krillin, frieza)
- Scene 2 & 3 + VFX: 4x supersampled cel-shaded 2D anime sprites (gohan_ssj2, cell, gotenks_ssj3, buu, ghost, explosion, clash_spark)
"""
import collections
import json
import math
import os
from PIL import Image, ImageDraw, ImageEnhance

BRAIN_DIR = "/home/antigravity/.gemini/jetski/brain/v1/default/jetski_remote_agents_3p_devbox/7ed4fc01-b27f-4421-aa3c-4b324eb1d7dd"
OUT_DIR = "/home/antigravity/nonojin99/desktop-battle/DragonBallBattle/Assets"
PREVIEW_DIR = os.path.join(BRAIN_DIR, "scratch")

SOURCES = {
    "goku_base": os.path.join(BRAIN_DIR, "dbz_goku_base_1797485465334.jpg"),
    "goku_ssj": os.path.join(BRAIN_DIR, "dbz_goku_ssj_1797485456516.jpg"),
    "krillin": os.path.join(BRAIN_DIR, "dbz_krillin_1797485458670.jpg"),
    "frieza": os.path.join(BRAIN_DIR, "dbz_frieza_1797485460247.jpg"),
}


def split_2x2(path):
    img = Image.open(path).convert("RGB")
    w, h = img.size
    mx, my = w // 2, h // 2
    return [
        img.crop((0, 0, mx, my)),
        img.crop((mx, 0, w, my)),
        img.crop((0, my, mx, h)),
        img.crop((mx, my, w, h)),
    ]


def remove_magenta_bg(rgb_img, strict_purple_safe=False):
    """Cleanly remove solid neon magenta (#FF00FF) with edge defringing."""
    w, h = rgb_img.size
    px = list(rgb_img.get_flattened_data() if hasattr(rgb_img, "get_flattened_data") else rgb_img.getdata())
    n = w * h

    m_thresh = 110 if strict_purple_safe else 88
    rb_thresh = 155 if strict_purple_safe else 128

    is_mag = bytearray(n)
    for i, (r, g, b) in enumerate(px):
        m = (r if r < b else b) - g
        if m > m_thresh and r > rb_thresh and b > rb_thresh:
            is_mag[i] = 1

    visited = bytearray(n)
    bg = bytearray(n)
    q = collections.deque()

    for idx in range(n):
        if not is_mag[idx] or visited[idx]:
            continue
        comp = []
        touches_border = False
        visited[idx] = 1
        q.append(idx)
        while q:
            cur = q.popleft()
            comp.append(cur)
            x = cur % w
            y = cur // w
            if x == 0 or y == 0 or x == w - 1 or y == h - 1:
                touches_border = True
            if x > 0 and is_mag[cur - 1] and not visited[cur - 1]:
                visited[cur - 1] = 1; q.append(cur - 1)
            if x + 1 < w and is_mag[cur + 1] and not visited[cur + 1]:
                visited[cur + 1] = 1; q.append(cur + 1)
            if y > 0 and is_mag[cur - w] and not visited[cur - w]:
                visited[cur - w] = 1; q.append(cur - w)
            if y + 1 < h and is_mag[cur + w] and not visited[cur + w]:
                visited[cur + w] = 1; q.append(cur + w)
        min_hole = 18 if strict_purple_safe else 12
        if touches_border or len(comp) >= min_hole:
            for c in comp:
                bg[c] = 1

    dist = bytearray([255] * n)
    q.clear()
    for i in range(n):
        if bg[i]:
            dist[i] = 0
            q.append(i)
    while q:
        cur = q.popleft()
        d = dist[cur]
        if d >= 3:
            continue
        x = cur % w
        y = cur // w
        nd = d + 1
        for nx, ny in ((x - 1, y), (x + 1, y), (x, y - 1), (x, y + 1)):
            if 0 <= nx < w and 0 <= ny < h:
                ni = ny * w + nx
                if dist[ni] > nd:
                    dist[ni] = nd
                    q.append(ni)

    out = [(0, 0, 0, 0)] * n
    for i, (r, g, b) in enumerate(px):
        if bg[i]:
            out[i] = (0, 0, 0, 0)
            continue
        d = dist[i]
        m = (r if r < b else b) - g
        if d <= 2 and m > 16:
            if d == 1 and m > 46:
                alpha_f = max(0.0, 1.0 - (m - 14.0) / 96.0)
            elif d == 1:
                alpha_f = max(0.18, 1.0 - (m - 16.0) / 145.0)
            else:
                alpha_f = max(0.45, 1.0 - max(0.0, m - 28.0) / 170.0)
            excess = m * (0.92 if d == 1 else 0.72)
            nr = max(0, int(round(r - excess)))
            nb = max(0, int(round(b - excess)))
            a = int(round(alpha_f * 255))
            out[i] = (0, 0, 0, 0) if a <= 8 else (nr, g, nb, a)
        elif d <= 3 and m > 26:
            excess = (m - 16) * 0.65
            out[i] = (max(0, int(round(r - excess))), g, max(0, int(round(b - excess))), 255)
        else:
            out[i] = (r, g, b, 255)

    res = Image.new("RGBA", (w, h))
    res.putdata(out)
    return res


def tight_crop(img, alpha_thresh=18):
    a = img.getchannel("A")
    mask = a.point(lambda v: 255 if v >= alpha_thresh else 0)
    bbox = mask.getbbox()
    return img.crop(bbox) if bbox else img


def fit_on_canvas(sprite, fw, fh, target_h, anchor_y_px, center_mode=False):
    sprite = tight_crop(sprite)
    sw, sh = sprite.size
    scale = min(target_h / max(1, sh), (fw - 8) / max(1, sw))
    nw = max(1, int(round(sw * scale)))
    nh = max(1, int(round(sh * scale)))
    resized = sprite.resize((nw, nh), Image.LANCZOS)
    canvas = Image.new("RGBA", (fw, fh), (0, 0, 0, 0))
    px = (fw - nw) // 2
    py = (fh - nh) // 2 if center_mode else int(round(anchor_y_px - nh))
    canvas.paste(resized, (px, py), resized)
    return canvas


def subtle_transform(frame, dx=0, dy=0, scale_x=1.0, scale_y=1.0, angle=0.0, opacity=1.0, brighten=1.0):
    fw, fh = frame.size
    img = frame
    if scale_x != 1.0 or scale_y != 1.0:
        nw = max(1, int(round(fw * scale_x)))
        nh = max(1, int(round(fh * scale_y)))
        scaled = img.resize((nw, nh), Image.LANCZOS)
        tmp = Image.new("RGBA", (fw, fh), (0, 0, 0, 0))
        tmp.paste(scaled, ((fw - nw) // 2, fh - nh), scaled)
        img = tmp
    if angle != 0.0:
        img = img.rotate(angle, resample=Image.BICUBIC, expand=False, center=(fw / 2, fh * 0.55))
    if dx != 0 or dy != 0:
        tmp = Image.new("RGBA", (fw, fh), (0, 0, 0, 0))
        tmp.paste(img, (int(round(dx)), int(round(dy))), img)
        img = tmp
    if brighten != 1.0:
        r, g, b, a = img.split()
        rgb = ImageEnhance.Brightness(Image.merge("RGB", (r, g, b))).enhance(brighten)
        r2, g2, b2 = rgb.split()
        img = Image.merge("RGBA", (r2, g2, b2, a))
    if opacity < 1.0:
        r, g, b, a = img.split()
        a = a.point(lambda v: int(round(v * opacity)))
        img = Image.merge("RGBA", (r, g, b, a))
    return img


def make_anim_4(base, mode="idle"):
    if mode == "idle":
        return [
            base,
            subtle_transform(base, dy=1, scale_x=1.01, scale_y=0.99),
            base,
            subtle_transform(base, dy=-2, scale_x=0.99, scale_y=1.01),
        ]
    elif mode == "charge":
        return [
            subtle_transform(base, dx=-2, dy=1, brighten=1.08),
            subtle_transform(base, dx=2, dy=-1, brighten=1.18),
            subtle_transform(base, dx=-2, dy=0, brighten=1.12),
            subtle_transform(base, dx=2, dy=1, brighten=1.22),
        ]
    elif mode == "attack":
        return [
            base,
            subtle_transform(base, dx=3, dy=-2, angle=-3, brighten=1.08),
            subtle_transform(base, dx=-1, dy=1, angle=2),
            subtle_transform(base, dx=4, dy=-1, angle=-4, brighten=1.12),
        ]
    elif mode == "beam":
        return [
            subtle_transform(base, dx=-2, brighten=1.10),
            subtle_transform(base, dx=1, dy=-1, brighten=1.22),
            subtle_transform(base, dx=-1, dy=1, brighten=1.14),
            subtle_transform(base, dx=2, brighten=1.24),
        ]
    elif mode == "float":
        return [
            subtle_transform(base, dy=-3, angle=-4),
            subtle_transform(base, dy=2, angle=4),
            subtle_transform(base, dy=-2, angle=-3),
            subtle_transform(base, dy=3, angle=3),
        ]
    else:
        return [base, subtle_transform(base, dy=-2), base, subtle_transform(base, dy=1)]


def save_sheet(name, fw, fh, anim_rows):
    cols = max(len(frames) for _, frames, _, _ in anim_rows)
    rows = len(anim_rows)
    sheet = Image.new("RGBA", (cols * fw, rows * fh), (0, 0, 0, 0))
    meta = {"name": name, "frameWidth": fw, "frameHeight": fh, "anims": []}
    for r_idx, (aname, frames, fps, loop) in enumerate(anim_rows):
        for c_idx, fr in enumerate(frames):
            sheet.paste(fr, (c_idx * fw, r_idx * fh))
        meta["anims"].append({"name": aname, "row": r_idx, "frames": len(frames), "fps": fps, "loop": loop})
    os.makedirs(OUT_DIR, exist_ok=True)
    sheet.save(os.path.join(OUT_DIR, f"{name}.png"), optimize=True)
    with open(os.path.join(OUT_DIR, f"{name}.json"), "w", encoding="utf-8") as f:
        json.dump(meta, f, ensure_ascii=False, indent=2)
    print(f"Saved {name}: {sheet.width}x{sheet.height}")
    return sheet


def build_nano_fighter(name, src_key, anim_names, center_flags, target_h=124, strict_purple=False):
    fw, fh = 144, 144
    anchor_y = 132
    raw = [remove_magenta_bg(im, strict_purple_safe=strict_purple) for im in split_2x2(SOURCES[src_key])]
    rows = []
    for idx, (aname, mode, fps) in enumerate(anim_names):
        base = fit_on_canvas(raw[idx], fw, fh, target_h, anchor_y, center_mode=center_flags[idx])
        rows.append((aname, make_anim_4(base, mode), fps, True))
    return save_sheet(name, fw, fh, rows)


# ──────────────────────────────────────────────────────────────────────────────
# 4x Supersampled Cel-Shaded 2D Anime Sprite Builder for Scene 2, Scene 3 & VFX
# ──────────────────────────────────────────────────────────────────────────────
INK = (22, 18, 28, 255)


def ss_canvas(fw=144, fh=144, scale=4):
    return Image.new("RGBA", (fw * scale, fh * scale), (0, 0, 0, 0))


def finish_ss(img, fw=144, fh=144):
    return img.resize((fw, fh), Image.LANCZOS)


def poly(d, pts, fill, outline=INK, width=7):
    d.polygon(pts, fill=fill)
    if outline:
        d.line(list(pts) + [pts[0]], fill=outline, width=width, joint="curve")


def capsule(d, p1, p2, r, fill, outline=INK, width=7):
    x1, y1 = p1; x2, y2 = p2
    dx, dy = x2 - x1, y2 - y1
    L = max(1e-5, math.hypot(dx, dy))
    nx, ny = -dy / L * r, dx / L * r
    pts = [(x1 + nx, y1 + ny), (x2 + nx, y2 + ny), (x2 - nx, y2 - ny), (x1 - nx, y1 - ny)]
    d.ellipse((x1 - r, y1 - r, x1 + r, y1 + r), fill=fill, outline=outline, width=width)
    d.ellipse((x2 - r, y2 - r, x2 + r, y2 + r), fill=fill, outline=outline, width=width)
    d.polygon(pts, fill=fill)
    if outline:
        d.line([(x1 + nx, y1 + ny), (x2 + nx, y2 + ny)], fill=outline, width=width)
        d.line([(x1 - nx, y1 - ny), (x2 - nx, y2 - ny)], fill=outline, width=width)


def draw_anime_face(d, cx, cy, r, facing=1, eye_color=(36, 200, 140, 255), skin=(252, 212, 178, 255),
                    sclera=(255, 255, 255, 255), mouth="fierce", brow_color=INK, cheek_marks=None):
    # Chin/jaw polygon
    pts = [
        (cx - r * 0.82, cy - r * 0.45),
        (cx + r * 0.82, cy - r * 0.45),
        (cx + r * 0.72, cy + r * 0.48),
        (cx + facing * r * 0.12, cy + r * 0.96),
        (cx - r * 0.68, cy + r * 0.48),
    ]
    poly(d, pts, skin, INK, 7)
    if cheek_marks:
        for side in (-1, 1):
            x0 = cx + side * r * 0.48 + facing * r * 0.08
            d.line([(x0, cy + r * 0.05), (x0 - side * r * 0.14, cy + r * 0.72)], fill=cheek_marks, width=7)

    # Sharp DBZ eyes
    for side in (-1, 1):
        ex = cx + facing * r * 0.14 + side * r * 0.34
        ey = cy - r * 0.02
        ew, eh = r * 0.25, r * 0.14
        d.polygon([
            (ex - ew, ey - eh * (0.4 if side == facing else 1.1)),
            (ex + ew, ey - eh * (1.1 if side == facing else 0.4)),
            (ex + ew * 0.85, ey + eh),
            (ex - ew * 0.85, ey + eh),
        ], fill=sclera, outline=INK)
        d.ellipse((ex - ew * 0.38, ey - eh * 0.55, ex + ew * 0.38, ey + eh * 0.75), fill=eye_color)
        d.ellipse((ex - ew * 0.14, ey - eh * 0.2, ex + ew * 0.14, ey + eh * 0.3), fill=INK)
        # Fierce brow
        d.line([
            (ex - ew * 1.15, ey - eh * (1.05 if side != facing else 1.55)),
            (ex + ew * 1.15, ey - eh * (1.55 if side != facing else 1.05)),
        ], fill=brow_color, width=8)

    # Mouth
    mx = cx + facing * r * 0.12
    my = cy + r * 0.50
    if mouth == "roar":
        d.rounded_rectangle((mx - r * 0.30, my - r * 0.18, mx + r * 0.30, my + r * 0.24), radius=10, fill=(175, 45, 58, 255), outline=INK, width=6)
        d.rectangle((mx - r * 0.24, my - r * 0.15, mx + r * 0.24, my - r * 0.02), fill=(255, 255, 255, 255))
    elif mouth == "grin":
        d.polygon([(mx - r * 0.34, my - r * 0.08), (mx + r * 0.36, my - r * 0.14), (mx + r * 0.24, my + r * 0.18), (mx - r * 0.22, my + r * 0.14)], fill=(255, 255, 255, 255), outline=INK)
    elif mouth == "shock":
        d.ellipse((mx - r * 0.26, my - r * 0.22, mx + r * 0.26, my + r * 0.28), fill=(155, 35, 52, 255), outline=INK, width=6)
    else:
        d.line([(mx - r * 0.24, my + r * 0.04), (mx + r * 0.26, my - r * 0.04)], fill=INK, width=7)


def draw_gohan_pose(pose):
    img = ss_canvas()
    d = ImageDraw.Draw(img)
    gold = (255, 224, 62, 255)
    gold_hi = (255, 246, 152, 255)
    gi = (86, 56, 134, 255)
    gi_dark = (58, 36, 98, 255)
    red = (212, 46, 54, 255)
    skin = (252, 212, 178, 255)
    boot = (232, 236, 244, 255)

    # Pose geometry (in 576x576 space, feet around y=528)
    if pose == "attack":
        # Flying horizontal punch dash right
        capsule(d, (215, 325), (118, 415), 24, gi)
        capsule(d, (118, 415), (75, 455), 18, boot)
        capsule(d, (275, 335), (210, 445), 24, gi_dark)
        capsule(d, (210, 445), (175, 495), 18, boot)
        # Torso leaning forward
        poly(d, [(225, 235), (345, 225), (315, 345), (210, 330)], gi)
        poly(d, [(212, 312), (322, 318), (315, 348), (208, 338)], red)
        # Back arm & punching arm
        capsule(d, (250, 260), (195, 290), 17, skin)
        capsule(d, (335, 245), (470, 238), 19, skin)
        d.ellipse((455, 215, 505, 265), fill=skin, outline=INK, width=7)
        hx, hy = 355, 195
        mouth = "roar"
    else:
        lean = 18 if pose == "beam" else (-10 if pose == "charge" else 0)
        # Legs
        capsule(d, (245 + lean, 360), (190, 470), 26, gi)
        capsule(d, (190, 470), (162, 515), 20, boot)
        capsule(d, (315 + lean, 360), (370 + lean, 470), 26, gi_dark)
        capsule(d, (370 + lean, 470), (402 + lean, 515), 20, boot)
        # Torso (torn purple gi)
        poly(d, [(230 + lean, 230), (340 + lean, 230), (325 + lean, 365), (240 + lean, 365)], gi)
        poly(d, [(265 + lean, 232), (315 + lean, 232), (298 + lean, 285)], skin)
        poly(d, [(236 + lean, 335), (332 + lean, 335), (328 + lean, 368), (238 + lean, 368)], red)
        # Arms
        if pose == "beam":
            # Iconic one-handed Father-Son Kamehameha! Left arm injured limp, right arm thrust forward!
            capsule(d, (240 + lean, 255), (218 + lean, 355), 16, skin)
            capsule(d, (332 + lean, 255), (468 + lean, 268), 19, skin)
            d.ellipse((452 + lean, 242, 506 + lean, 296), fill=skin, outline=INK, width=7)
            mouth = "roar"
        elif pose == "charge":
            capsule(d, (240 + lean, 255), (218 + lean, 355), 16, skin)
            capsule(d, (325 + lean, 255), (295 + lean, 305), 18, skin)
            d.ellipse((275 + lean, 288, 325 + lean, 338), fill=skin, outline=INK, width=7)
            mouth = "roar"
        else:
            capsule(d, (238, 252), (188, 315), 17, skin)
            capsule(d, (334, 252), (392, 298), 18, skin)
            d.ellipse((375, 276, 422, 322), fill=skin, outline=INK, width=7)
            mouth = "fierce"
        hx, hy = 292 + lean, 182

    # Face
    draw_anime_face(d, hx, hy, 44, facing=1, eye_color=(32, 208, 152, 255), skin=skin, mouth=mouth, brow_color=(188, 140, 12, 255))
    # Iconic SSJ2 spiky upright golden hair + prominent front bang!
    hair_pts = [
        (hx - 48, hy - 14), (hx - 95, hy - 58), (hx - 54, hy - 68),
        (hx - 78, hy - 135), (hx - 24, hy - 98), (hx - 8, hy - 165),
        (hx + 22, hy - 102), (hx + 66, hy - 135), (hx + 45, hy - 74),
        (hx + 88, hy - 72), (hx + 46, hy - 22), (hx + 26, hy - 34),
        (hx - 24, hy - 34),
    ]
    poly(d, hair_pts, gold, INK, 7)
    poly(d, [(hx - 28, hy - 48), (hx - 4, hy - 132), (hx + 18, hy - 52)], gold_hi, None, 0)
    # Single prominent SSJ2 forehead bang!
    poly(d, [(hx + 4, hy - 36), (hx + 26, hy - 30), (hx + 12, hy + 18)], gold, INK, 6)
    return finish_ss(img)


def draw_cell_pose(pose):
    img = ss_canvas()
    d = ImageDraw.Draw(img)
    green = (86, 174, 62, 255)
    dark_g = (32, 84, 34, 255)
    black = (34, 38, 46, 255)
    face_c = (218, 224, 226, 255)
    purple = (118, 52, 138, 255)

    lean = -22 if pose == "beam" else (24 if pose == "hit" else 0)
    hx, hy = 278 + lean, 168

    # Black beetle wings behind torso
    poly(d, [(hx + 34, hy + 55), (hx + 148, hy + 18), (hx + 165, hy + 185), (hx + 45, hy + 150)], black, INK, 7)
    poly(d, [(hx + 52, hy + 68), (hx + 142, hy + 152), (hx + 80, hy + 245), (hx + 22, hy + 150)], (46, 52, 62, 255), INK, 6)

    if pose == "attack":
        capsule(d, (315, 315), (415, 385), 24, green)
        capsule(d, (415, 385), (475, 425), 19, black)
        capsule(d, (265, 330), (330, 445), 24, dark_g)
        poly(d, [(230, 215), (345, 228), (332, 345), (225, 325)], green)
        poly(d, [(238, 240), (328, 248), (320, 318), (242, 308)], black)
        capsule(d, (240, 245), (105, 240), 20, green)
        d.ellipse((78, 216, 128, 266), fill=green, outline=INK, width=7)
        hx, hy = 235, 185
        mouth = "roar"
    else:
        # Tall Perfect Cell legs
        capsule(d, (248 + lean, 355), (205 + lean, 470), 25, green)
        capsule(d, (205 + lean, 470), (178 + lean, 522), 20, black)
        capsule(d, (318 + lean, 355), (365 + lean, 470), 25, dark_g)
        capsule(d, (365 + lean, 470), (392 + lean, 522), 20, black)
        # Torso with black armored chest
        poly(d, [(222 + lean, 218), (346 + lean, 218), (324 + lean, 365), (242 + lean, 365)], green)
        poly(d, [(234 + lean, 232), (332 + lean, 232), (318 + lean, 305), (248 + lean, 305)], black)
        # Shoulder pads
        poly(d, [(195 + lean, 210), (246 + lean, 216), (235 + lean, 258), (195 + lean, 242)], green)
        poly(d, [(320 + lean, 216), (372 + lean, 210), (372 + lean, 242), (332 + lean, 258)], green)
        # Arms
        if pose == "beam":
            # Solar Kamehameha firing LEFT!
            capsule(d, (238 + lean, 245), (108 + lean, 252), 19, green)
            capsule(d, (318 + lean, 255), (125 + lean, 282), 19, dark_g)
            d.ellipse((84 + lean, 228, 134 + lean, 282), fill=green, outline=INK, width=7)
            mouth = "roar"
        elif pose == "hit":
            capsule(d, (230 + lean, 245), (160 + lean, 195), 18, green)
            capsule(d, (335 + lean, 245), (410 + lean, 195), 18, green)
            mouth = "shock"
        else:
            # Arrogant crossed arms
            capsule(d, (226, 248), (325, 286), 19, green)
            capsule(d, (340, 248), (240, 286), 19, green)
            mouth = "grin"

    # Cell's iconic tall green-and-black crown
    poly(d, [(hx - 48, hy - 22), (hx - 74, hy - 135), (hx - 16, hy - 115), (hx + 2, hy - 44)], green, INK, 7)
    poly(d, [(hx + 48, hy - 22), (hx + 74, hy - 135), (hx + 16, hy - 115), (hx - 2, hy - 44)], green, INK, 7)
    poly(d, [(hx - 36, hy - 28), (hx - 46, hy - 108), (hx + 46, hy - 108), (hx + 36, hy - 28)], black, INK, 7)
    # Spots on crown
    for sx, sy in ((hx - 54, hy - 95), (hx + 52, hy - 90), (hx - 42, hy - 65), (hx + 44, hy - 62)):
        d.ellipse((sx - 7, sy - 7, sx + 7, sy + 7), fill=dark_g)

    draw_anime_face(d, hx, hy, 42, facing=-1, eye_color=(210, 62, 138, 255), skin=face_c, mouth=mouth, cheek_marks=purple)
    return finish_ss(img)


def draw_gotenks_pose(pose):
    img = ss_canvas()
    d = ImageDraw.Draw(img)
    gold = (255, 224, 58, 255)
    gold_hi = (255, 248, 165, 255)
    navy = (32, 46, 98, 255)
    yellow = (248, 196, 42, 255)
    teal = (36, 178, 168, 255)
    white = (244, 248, 252, 255)
    skin = (254, 218, 186, 255)

    lean = 16 if pose in ("attack", "beam") else 0
    hx, hy = 310 + lean, 198

    # MASSIVE flowing waist-length SSJ3 golden hair behind body!!
    ssj3_mane = [
        (hx - 20, hy - 68), (hx - 140, hy - 105), (hx - 105, hy - 32),
        (hx - 185, hy + 25), (hx - 125, hy + 82), (hx - 195, hy + 155),
        (hx - 115, hy + 195), (hx - 148, hy + 255), (hx - 65, hy + 225),
        (hx - 25, hy + 265), (hx + 15, hy + 165), (hx + 12, hy - 10),
    ]
    poly(d, ssj3_mane, gold, INK, 7)
    poly(d, [(hx - 35, hy - 42), (hx - 132, hy + 38), (hx - 88, hy + 165), (hx - 22, hy + 72)], gold_hi, None, 0)

    if pose == "attack":
        capsule(d, (260, 345), (185, 435), 25, white)
        capsule(d, (325, 345), (270, 455), 25, white)
        poly(d, [(250, 242), (355, 242), (340, 355), (262, 355)], skin)
        poly(d, [(246, 236), (294, 236), (288, 305), (248, 305)], navy)
        poly(d, [(315, 236), (360, 236), (354, 305), (318, 305)], navy)
        poly(d, [(242, 224), (296, 230), (290, 252), (240, 246)], yellow)
        poly(d, [(314, 230), (366, 224), (368, 246), (318, 252)], yellow)
        poly(d, [(256, 336), (346, 336), (344, 366), (258, 366)], teal)
        capsule(d, (345, 258), (475, 244), 18, skin)
        d.ellipse((456, 222, 506, 272), fill=skin, outline=INK, width=7)
        mouth = "roar"
    else:
        # Baggy white Metamoran pants + boots
        capsule(d, (262 + lean, 368), (218 + lean, 468), 28, white)
        capsule(d, (218 + lean, 468), (196 + lean, 518), 19, (42, 46, 58, 255))
        capsule(d, (330 + lean, 368), (372 + lean, 468), 28, white)
        capsule(d, (372 + lean, 468), (396 + lean, 518), 19, (42, 46, 58, 255))
        # Torso + Metamoran cropped vest
        poly(d, [(254 + lean, 244), (348 + lean, 244), (336 + lean, 368), (266 + lean, 368)], skin)
        poly(d, [(248 + lean, 238), (292 + lean, 238), (288 + lean, 310), (250 + lean, 310)], navy)
        poly(d, [(312 + lean, 238), (354 + lean, 238), (350 + lean, 310), (316 + lean, 310)], navy)
        poly(d, [(242 + lean, 224), (294 + lean, 232), (288 + lean, 256), (238 + lean, 248)], yellow)
        poly(d, [(310 + lean, 232), (362 + lean, 224), (364 + lean, 248), (316 + lean, 256)], yellow)
        poly(d, [(260 + lean, 344), (344 + lean, 344), (342 + lean, 376), (262 + lean, 376)], teal)
        if pose == "charge":
            # Ghost summoning pose!
            capsule(d, (254 + lean, 258), (225 + lean, 312), 16, skin)
            capsule(d, (345 + lean, 258), (410 + lean, 272), 16, skin)
            mouth = "shock"
        elif pose == "beam":
            # Cocky victory / double-fist pose
            capsule(d, (254 + lean, 258), (208 + lean, 212), 16, skin)
            capsule(d, (345 + lean, 258), (418 + lean, 206), 16, skin)
            mouth = "grin"
        else:
            capsule(d, (252, 260), (210, 312), 16, skin)
            capsule(d, (348, 260), (402, 294), 16, skin)
            mouth = "grin"

    # Top spikes + SSJ3 prominent browless fierce face
    draw_anime_face(d, hx, hy, 40, facing=1, eye_color=(32, 208, 152, 255), skin=skin, mouth=mouth, brow_color=(188, 140, 12, 255))
    poly(d, [(hx - 36, hy - 26), (hx - 56, hy - 122), (hx - 6, hy - 86), (hx + 24, hy - 132), (hx + 44, hy - 64), (hx + 68, hy - 74), (hx + 34, hy - 22)], gold, INK, 7)
    poly(d, [(hx + 6, hy - 34), (hx + 24, hy - 28), (hx + 14, hy + 14)], gold, INK, 6)
    return finish_ss(img)


def draw_buu_pose(pose):
    img = ss_canvas()
    d = ImageDraw.Draw(img)
    pink = (244, 150, 184, 255)
    pink_sh = (212, 112, 150, 255)
    white = (246, 248, 252, 255)
    black = (34, 34, 42, 255)
    gold = (242, 198, 52, 255)

    lean = -16 if pose == "attack" else (24 if pose == "hit" else 0)
    hx, hy = 278 + lean, 180

    # Long Majin pink head tentacle curving behind!
    tent = [(hx + 10, hy - 32), (hx + 72, hy - 98), (hx + 145, hy - 72), (hx + 178, hy + 8), (hx + 150, hy + 26), (hx + 115, hy - 38), (hx + 58, hy - 54), (hx + 22, hy - 12)]
    poly(d, tent, pink, INK, 7)

    # Legs (baggy white Majin pants + dark boots)
    capsule(d, (244 + lean, 355), (202 + lean, 466), 30, white)
    capsule(d, (202 + lean, 466), (174 + lean, 518), 21, black)
    capsule(d, (322 + lean, 355), (368 + lean, 466), 30, white)
    capsule(d, (368 + lean, 466), (394 + lean, 518), 21, black)

    # Muscular pink torso
    poly(d, [(216 + lean, 218), (348 + lean, 218), (326 + lean, 360), (240 + lean, 360)], pink)
    poly(d, [(230 + lean, 244), (276 + lean, 244), (272 + lean, 286), (236 + lean, 286)], pink_sh, None, 0)
    # Majin belt + gold M buckle
    poly(d, [(234 + lean, 336), (334 + lean, 336), (330 + lean, 372), (238 + lean, 372)], black)
    d.ellipse((264 + lean, 332, 304 + lean, 374), fill=gold, outline=INK, width=6)

    if pose == "attack":
        # Stretching punch left!
        capsule(d, (226 + lean, 246), (62, 236), 22, pink)
        d.ellipse((34, 208, 92, 266), fill=pink, outline=INK, width=7)
        capsule(d, (342 + lean, 246), (402 + lean, 294), 21, pink)
        mouth = "roar"
    elif pose == "hit":
        # Hilarious shocked blasted-back pose
        capsule(d, (222 + lean, 246), (146 + lean, 185), 20, pink)
        capsule(d, (342 + lean, 246), (425 + lean, 195), 20, pink)
        mouth = "shock"
    elif pose == "charge":
        capsule(d, (224 + lean, 246), (168 + lean, 206), 21, pink)
        capsule(d, (342 + lean, 246), (404 + lean, 206), 21, pink)
        mouth = "roar"
    else:
        capsule(d, (224, 246), (176, 316), 21, pink)
        capsule(d, (342, 246), (394, 312), 21, pink)
        mouth = "grin"

    # Head with iconic black-sclera red eyes!
    draw_anime_face(d, hx, hy, 44, facing=-1, eye_color=(232, 36, 48, 255), skin=pink, sclera=(24, 22, 28, 255), mouth=mouth)
    return finish_ss(img)


def draw_ghost_frame(phase):
    img = ss_canvas(96, 96, 4)
    d = ImageDraw.Draw(img)
    cx, cy = 192, 186 + int(math.sin(phase) * 14)
    body_c = (232, 246, 255, 228)
    edge_c = (128, 178, 218, 255)
    # Ghostly wispy tail + arms
    tail_dx = int(math.cos(phase) * 18)
    poly(d, [
        (cx - 56, cy - 12), (cx + 58, cy - 12), (cx + 46, cy + 78),
        (cx - 8 + tail_dx, cy + 132), (cx - 72 + tail_dx, cy + 110), (cx - 48, cy + 62),
    ], body_c, edge_c, 7)
    # Outstretched cheeky ghost arms
    capsule(d, (cx + 32, cy + 14), (cx + 116, cy - 14), 17, body_c, edge_c, 6)
    capsule(d, (cx - 34, cy + 18), (cx - 98, cy + 44), 16, body_c, edge_c, 6)
    # Spiky ghost Gotenks hair
    poly(d, [
        (cx - 52, cy - 26), (cx - 88, cy - 78), (cx - 38, cy - 74),
        (cx - 46, cy - 136), (cx + 2, cy - 92), (cx + 42, cy - 128),
        (cx + 46, cy - 66), (cx + 84, cy - 68), (cx + 48, cy - 22),
    ], body_c, edge_c, 7)
    # Mischievous face
    d.ellipse((cx - 48, cy - 42, cx + 52, cy + 44), fill=(246, 252, 255, 242), outline=edge_c, width=6)
    # Cheeky eyes & wide grin
    for ex in (cx - 6, cx + 24):
        d.ellipse((ex - 9, cy - 14, ex + 9, cy + 2), fill=(36, 52, 74, 255))
        d.ellipse((ex - 3, cy - 10, ex + 3, cy - 4), fill=(255, 255, 255, 255))
    d.arc((cx - 12, cy + 2, cx + 38, cy + 32), 0, 180, fill=(36, 52, 74, 255), width=7)
    return finish_ss(img, 96, 96)


def draw_explosion_frame(i, total=6):
    t = i / (total - 1)
    img = ss_canvas(128, 128, 4)
    d = ImageDraw.Draw(img)
    cx, cy = 256, 256
    rad = int(80 + t * 155)
    alpha = int(255 * (1.0 if i <= 2 else max(0.12, 1.0 - (i - 2) * 0.3)))
    # Outer fiery jagged burst
    pts = []
    for k in range(16):
        ang = k * math.pi * 2 / 16 + t * 0.6
        rr = rad * (1.0 if k % 2 == 0 else 0.68)
        pts.append((cx + math.cos(ang) * rr, cy + math.sin(ang) * rr))
    d.polygon(pts, fill=(255, 118, 32, int(alpha * 0.85)))
    # Mid golden blast
    r2 = int(rad * 0.78)
    d.ellipse((cx - r2, cy - r2, cx + r2, cy + r2), fill=(255, 214, 64, alpha))
    # Blinding white-hot core
    r3 = int(rad * max(0.18, 0.56 - t * 0.25))
    d.ellipse((cx - r3, cy - r3, cx + r3, cy + r3), fill=(255, 255, 240, alpha))
    return finish_ss(img, 128, 128)


def draw_clash_spark_frame(i, total=5):
    t = i / (total - 1)
    img = ss_canvas(96, 96, 4)
    d = ImageDraw.Draw(img)
    cx, cy = 192, 192
    rad = int(55 + math.sin(t * math.pi * 0.85) * 115)
    alpha = int(255 * max(0.1, 1.0 - t * 0.82))
    pts = []
    for k in range(16):
        ang = k * math.pi * 2 / 16 + t * 0.45
        rr = rad * (1.0 if k % 2 == 0 else 0.24)
        pts.append((cx + math.cos(ang) * rr, cy + math.sin(ang) * rr))
    d.polygon(pts, fill=(255, 232, 120, alpha))
    r2 = int(rad * 0.36)
    d.ellipse((cx - r2, cy - r2, cx + r2, cy + r2), fill=(255, 255, 255, alpha))
    return finish_ss(img, 96, 96)


def make_checker_preview(img, out_path, tile=16):
    w, h = img.size
    bg = Image.new("RGBA", (w, h), (34, 38, 50, 255))
    px = bg.load()
    for y in range(h):
        for x in range(w):
            if ((x // tile) + (y // tile)) % 2 == 0:
                px[x, y] = (50, 56, 72, 255)
    bg.alpha_composite(img)
    bg.convert("RGB").save(out_path, quality=90)


def build_app_icon(ssj_sheet):
    # Crop Super Saiyan Goku bust into a glowing 4-star Dragon Ball orange-gold badge!
    pose = ssj_sheet.crop((10, 4, 134, 128))
    size = 256
    icon = Image.new("RGBA", (size, size), (0, 0, 0, 0))
    d = ImageDraw.Draw(icon)
    d.ellipse((8, 8, size - 8, size - 8), fill=(242, 138, 22, 255), outline=(255, 234, 96, 255), width=10)
    d.ellipse((20, 20, size - 20, size - 20), fill=(36, 28, 62, 255), outline=(255, 180, 48, 255), width=4)
    mask = Image.new("L", (size, size), 0)
    ImageDraw.Draw(mask).ellipse((20, 20, size - 20, size - 20), fill=255)
    big = pose.resize((218, 218), Image.LANCZOS)
    layer = Image.new("RGBA", (size, size), (0, 0, 0, 0))
    layer.paste(big, (19, 20), big)
    icon.paste(layer, (0, 0), mask)
    icon.save(os.path.join(OUT_DIR, "app.ico"), format="ICO", sizes=[(16, 16), (24, 24), (32, 32), (48, 48), (64, 64), (128, 128), (256, 256)])
    print("Saved DragonBallBattle/Assets/app.ico")


def build_gohan_from_ssj(ssj_src_key):
    """Derive studio-grade SSJ2 Teen Gohan from Nano Banana SSJ Goku via crisp HSV gi-recolor (purple gi + red belt) + youth scale."""
    import colorsys
    fw, fh = 144, 144
    anchor_y = 132
    raw = [remove_magenta_bg(im) for im in split_2x2(SOURCES[ssj_src_key])]

    def recolor_to_gohan(rgba_img):
        w, h = rgba_img.size
        px = list(rgba_img.get_flattened_data() if hasattr(rgba_img, "get_flattened_data") else rgba_img.getdata())
        out = []
        for r, g, b, a in px:
            if a == 0:
                out.append((0, 0, 0, 0))
                continue
            hh, ss, vv = colorsys.rgb_to_hsv(r / 255.0, g / 255.0, b / 255.0)
            deg = hh * 360.0
            # Orange gi (hue 10..40, high saturation) -> Piccolo deep purple!
            if 8.0 <= deg <= 40.0 and ss >= 0.48 and vv >= 0.25:
                nr, ng, nb = colorsys.hsv_to_rgb(268.0 / 360.0, min(1.0, ss * 0.68), vv * 0.62)
                out.append((int(nr * 255), int(ng * 255), int(nb * 255), a))
            # Blue belt / wristbands (hue 195..245, sat > 0.35) -> Crimson red sash!
            elif 195.0 <= deg <= 248.0 and ss >= 0.35 and vv >= 0.18:
                nr, ng, nb = colorsys.hsv_to_rgb(356.0 / 360.0, min(1.0, ss * 1.05), min(1.0, vv * 1.15))
                out.append((int(nr * 255), int(ng * 255), int(nb * 255), a))
            else:
                out.append((r, g, b, a))
        res = Image.new("RGBA", (w, h))
        res.putdata(out)
        return res

    recolored = [recolor_to_gohan(im) for im in raw]
    # 0=idle/roar, 1=attack dash, 2=charge/kick, 3=beam (Kamehameha)
    rows = [
        ("idle", make_anim_4(fit_on_canvas(recolored[0], fw, fh, 110, anchor_y, False), "idle"), 6, True),
        ("charge", make_anim_4(fit_on_canvas(recolored[0], fw, fh, 110, anchor_y, False), "charge"), 10, True),
        ("attack", make_anim_4(fit_on_canvas(recolored[1], fw, fh, 110, anchor_y, True), "attack"), 12, True),
        ("beam", make_anim_4(fit_on_canvas(recolored[3], fw, fh, 112, anchor_y, False), "beam"), 10, True),
    ]
    return save_sheet("gohan_ssj2", fw, fh, rows)


def main():
    os.makedirs(OUT_DIR, exist_ok=True)
    os.makedirs(PREVIEW_DIR, exist_ok=True)

    # 1. Nano Banana Scene 1 sprites (Base Goku, SSJ Goku, Krillin, Frieza)
    goku_base = build_nano_fighter(
        "goku_base", "goku_base",
        [("idle", "idle", 6), ("charge", "charge", 10), ("attack", "attack", 12), ("beam", "beam", 10)],
        [False, False, True, False], target_h=124,
    )
    goku_ssj = build_nano_fighter(
        "goku_ssj", "goku_ssj",
        [("idle", "charge", 8), ("attack", "attack", 12), ("kick", "attack", 12), ("beam", "beam", 10)],
        [False, True, True, False], target_h=126,
    )
    krillin = build_nano_fighter(
        "krillin", "krillin",
        [("idle", "idle", 6), ("float", "float", 8), ("shock", "charge", 12), ("cheer", "idle", 6)],
        [False, True, True, False], target_h=102,
    )
    frieza = build_nano_fighter(
        "frieza", "frieza",
        [("idle", "float", 6), ("charge", "charge", 9), ("attack", "attack", 12), ("beam", "beam", 10)],
        [True, False, True, False], target_h=122, strict_purple=True,
    )

    # 2. Scene 2 & 3 sprites (SSJ2 Gohan derived from Nano Banana SSJ art; Cell/Gotenks/Buu/Ghost 4x AA cel-shaded, hot-swappable via Assets/)
    gohan = build_gohan_from_ssj("goku_ssj")
    cell = save_sheet("cell", 144, 144, [
        ("idle", make_anim_4(draw_cell_pose("idle"), "float"), 6, True),
        ("attack", make_anim_4(draw_cell_pose("attack"), "attack"), 12, True),
        ("beam", make_anim_4(draw_cell_pose("beam"), "beam"), 10, True),
        ("hit", make_anim_4(draw_cell_pose("hit"), "charge"), 10, True),
    ])
    gotenks = save_sheet("gotenks_ssj3", 144, 144, [
        ("idle", make_anim_4(draw_gotenks_pose("idle"), "idle"), 6, True),
        ("attack", make_anim_4(draw_gotenks_pose("attack"), "attack"), 12, True),
        ("charge", make_anim_4(draw_gotenks_pose("charge"), "charge"), 10, True),
        ("cheer", make_anim_4(draw_gotenks_pose("beam"), "idle"), 6, True),
    ])
    buu = save_sheet("buu", 144, 144, [
        ("idle", make_anim_4(draw_buu_pose("idle"), "float"), 6, True),
        ("charge", make_anim_4(draw_buu_pose("charge"), "charge"), 9, True),
        ("attack", make_anim_4(draw_buu_pose("attack"), "attack"), 12, True),
        ("hit", make_anim_4(draw_buu_pose("hit"), "charge"), 10, True),
    ])
    ghost = save_sheet("ghost", 96, 96, [
        ("float", [draw_ghost_frame(i * math.pi / 2) for i in range(4)], 8, True),
    ])
    save_sheet("explosion", 128, 128, [
        ("boom", [draw_explosion_frame(i, 6) for i in range(6)], 14, False),
    ])
    save_sheet("clash_spark", 96, 96, [
        ("spark", [draw_clash_spark_frame(i, 5) for i in range(5)], 18, False),
    ])

    build_app_icon(goku_ssj)

    make_checker_preview(goku_ssj, os.path.join(PREVIEW_DIR, "dbz_preview_goku_ssj.png"))
    make_checker_preview(frieza, os.path.join(PREVIEW_DIR, "dbz_preview_frieza.png"))
    make_checker_preview(gohan, os.path.join(PREVIEW_DIR, "dbz_preview_gohan.png"))
    make_checker_preview(cell, os.path.join(PREVIEW_DIR, "dbz_preview_cell.png"))
    make_checker_preview(gotenks, os.path.join(PREVIEW_DIR, "dbz_preview_gotenks.png"))
    make_checker_preview(buu, os.path.join(PREVIEW_DIR, "dbz_preview_buu.png"))
    make_checker_preview(ghost, os.path.join(PREVIEW_DIR, "dbz_preview_ghost.png"))
    print("All DBZ sprites built successfully!")


if __name__ == "__main__":
    main()
