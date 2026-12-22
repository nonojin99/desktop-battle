#!/usr/bin/env python3
"""
Pack 100% Nano Banana Warcraft sprites (Onyxia, Deathwing, Illidan Stormrage, Sylvanas Windrunner)
plus crisp 4x AA VFX sprite sheets (fire_burst, fel_slash, dark_volley, magma_crack) and app.ico
into WarcraftBattle/Assets/.
"""
import collections
import glob
import json
import math
import os
from PIL import Image, ImageDraw, ImageEnhance

BRAIN_DIR = "/home/antigravity/.gemini/jetski/brain/v1/default/jetski_remote_agents_3p_devbox/7ed4fc01-b27f-4421-aa3c-4b324eb1d7dd"
OUT_DIR = "/home/antigravity/nonojin99/desktop-battle/WarcraftBattle/Assets"
PREVIEW_DIR = os.path.join(BRAIN_DIR, "scratch")


def find_source(prefix):
    exact = {
        "wc_onyxia_nb": os.path.join(BRAIN_DIR, "wc_onyxia_nb_1797842661233.jpg"),
        "wc_deathwing_nb": os.path.join(BRAIN_DIR, "wc_deathwing_nb_1797842673060.jpg"),
        "wc_illidan_nb": os.path.join(BRAIN_DIR, "wc_illidan_nb_1797842664663.jpg"),
        "wc_sylvanas_nb": os.path.join(BRAIN_DIR, "wc_sylvanas_nb_1797842662445.jpg"),
    }
    if prefix in exact and os.path.exists(exact[prefix]):
        return exact[prefix]
    matches = sorted(glob.glob(os.path.join(BRAIN_DIR, f"{prefix}_*.*")))
    if not matches:
        raise FileNotFoundError(f"Could not find generated image for {prefix} in {BRAIN_DIR}")
    return matches[-1]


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


def _flood_and_defringe(rgb_img, is_key_fn, score_fn, despill_fn, min_hole=14):
    w, h = rgb_img.size
    px = list(rgb_img.get_flattened_data() if hasattr(rgb_img, "get_flattened_data") else rgb_img.getdata())
    n = w * h

    is_key = bytearray(n)
    for i, (r, g, b) in enumerate(px):
        if is_key_fn(r, g, b):
            is_key[i] = 1

    visited = bytearray(n)
    bg = bytearray(n)
    q = collections.deque()

    for idx in range(n):
        if not is_key[idx] or visited[idx]:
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
            if x > 0 and is_key[cur - 1] and not visited[cur - 1]:
                visited[cur - 1] = 1
                q.append(cur - 1)
            if x + 1 < w and is_key[cur + 1] and not visited[cur + 1]:
                visited[cur + 1] = 1
                q.append(cur + 1)
            if y > 0 and is_key[cur - w] and not visited[cur - w]:
                visited[cur - w] = 1
                q.append(cur - w)
            if y + 1 < h and is_key[cur + w] and not visited[cur + w]:
                visited[cur + w] = 1
                q.append(cur + w)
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
        m = score_fn(r, g, b)
        if d <= 2 and m > 14:
            if d == 1 and m > 44:
                alpha_f = max(0.0, 1.0 - (m - 12.0) / 96.0)
            elif d == 1:
                alpha_f = max(0.18, 1.0 - (m - 14.0) / 145.0)
            else:
                alpha_f = max(0.45, 1.0 - max(0.0, m - 26.0) / 170.0)
            nr, ng, nb = despill_fn(r, g, b, m, 0.94 if d == 1 else 0.75)
            a = int(round(alpha_f * 255))
            out[i] = (0, 0, 0, 0) if a <= 8 else (nr, ng, nb, a)
        elif d <= 3 and m > 22:
            nr, ng, nb = despill_fn(r, g, b, m - 14, 0.70)
            out[i] = (nr, ng, nb, 255)
        else:
            out[i] = (r, g, b, 255)

    res = Image.new("RGBA", (w, h))
    res.putdata(out)
    return res


def remove_magenta_bg(rgb_img, strict_purple_safe=True):
    m_th = 110 if strict_purple_safe else 88
    rb_th = 155 if strict_purple_safe else 128
    return _flood_and_defringe(
        rgb_img,
        is_key_fn=lambda r, g, b: ((r if r < b else b) - g) > m_th and r > rb_th and b > rb_th,
        score_fn=lambda r, g, b: (r if r < b else b) - g,
        despill_fn=lambda r, g, b, m, k: (max(0, int(round(r - m * k))), g, max(0, int(round(b - m * k)))),
        min_hole=18 if strict_purple_safe else 12,
    )


def remove_green_bg(rgb_img, min_hole=16):
    return _flood_and_defringe(
        rgb_img,
        is_key_fn=lambda r, g, b: (g - (r if r > b else b)) > 88 and g > 135,
        score_fn=lambda r, g, b: g - (r if r > b else b),
        despill_fn=lambda r, g, b, m, k: (r, max(0, int(round(g - m * k))), b),
        min_hole=min_hole,
    )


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
        return [base, subtle_transform(base, dy=1, scale_x=1.01, scale_y=0.99), base, subtle_transform(base, dy=-2, scale_x=0.99, scale_y=1.01)]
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
            subtle_transform(base, dy=-3, angle=-3),
            subtle_transform(base, dy=2, angle=3),
            subtle_transform(base, dy=-2, angle=-2),
            subtle_transform(base, dy=3, angle=2),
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
    print(f"Saved {name}: {sheet.width}x{sheet.height} ({fw}x{fh})")
    return sheet


def build_fighter(name, src_prefix, fw, fh, anchor_y, target_h, anim_names, center_flags, key="green", strict_purple=True, min_hole=16):
    src_path = find_source(src_prefix)
    print(f"Processing {name} from {os.path.basename(src_path)} ...")
    remover = (lambda im: remove_green_bg(im, min_hole=min_hole)) if key == "green" else (lambda im: remove_magenta_bg(im, strict_purple_safe=strict_purple))
    raw = [remover(im) for im in split_2x2(src_path)]
    rows = []
    for idx, (aname, mode, fps) in enumerate(anim_names):
        base = fit_on_canvas(raw[idx], fw, fh, target_h, anchor_y, center_mode=center_flags[idx])
        rows.append((aname, make_anim_4(base, mode), fps, True))
    return save_sheet(name, fw, fh, rows)


def draw_fire_burst_frame(i, total=6):
    t = i / (total - 1)
    img = Image.new("RGBA", (512, 512), (0, 0, 0, 0))
    d = ImageDraw.Draw(img)
    cx, cy = 256, 256
    rad = int(85 + t * 155)
    alpha = int(255 * (1.0 if i <= 2 else max(0.10, 1.0 - (i - 2) * 0.28)))
    # Outer crimson-orange jagged dragonfire plume
    pts = []
    for k in range(18):
        ang = k * math.pi * 2 / 18 + t * 0.7
        rr = rad * (1.02 if k % 2 == 0 else 0.64)
        pts.append((cx + math.cos(ang) * rr, cy + math.sin(ang) * rr))
    d.polygon(pts, fill=(220, 48, 18, int(alpha * 0.88)))
    # Mid vivid orange-gold flame
    r2 = int(rad * 0.78)
    pts2 = []
    for k in range(14):
        ang = k * math.pi * 2 / 14 - t * 0.5
        rr = r2 * (1.0 if k % 2 == 0 else 0.74)
        pts2.append((cx + math.cos(ang) * rr, cy + math.sin(ang) * rr))
    d.polygon(pts2, fill=(255, 138, 28, alpha))
    # Hot yellow-white core
    r3 = int(rad * max(0.18, 0.52 - t * 0.24))
    d.ellipse((cx - r3, cy - r3, cx + r3, cy + r3), fill=(255, 244, 178, alpha))
    return img.resize((128, 128), Image.LANCZOS)


def draw_fel_slash_frame(i, total=5):
    t = i / (total - 1)
    img = Image.new("RGBA", (512, 512), (0, 0, 0, 0))
    d = ImageDraw.Draw(img)
    cx, cy = 256, 256
    alpha = int(255 * max(0.14, 1.0 - max(0.0, t - 0.3) * 1.15))
    # Sweeping neon fel-green crescent blade arc
    outer_r = int(170 + t * 55)
    inner_r = int(outer_r * (0.58 + t * 0.20))
    start_ang = -110 + t * 28
    end_ang = 95 + t * 28
    outer_pts = []
    inner_pts = []
    steps = 28
    for s in range(steps + 1):
        u = s / steps
        ang = math.radians(start_ang + (end_ang - start_ang) * u)
        taper = math.sin(u * math.pi)
        ro = outer_r + taper * 14
        ri = outer_r - (outer_r - inner_r) * taper
        outer_pts.append((cx + math.cos(ang) * ro, cy + math.sin(ang) * ro))
        inner_pts.append((cx + math.cos(ang) * ri, cy + math.sin(ang) * ri))
    poly = outer_pts + list(reversed(inner_pts))
    d.polygon(poly, fill=(40, 220, 65, int(alpha * 0.72)))
    # Bright neon inner crescent
    core_outer = []
    core_inner = []
    for s in range(steps + 1):
        u = s / steps
        ang = math.radians(start_ang + 8 + (end_ang - start_ang - 16) * u)
        taper = math.sin(u * math.pi)
        ro = outer_r - 2 + taper * 10
        ri = outer_r - (outer_r - inner_r) * 0.56 * taper
        core_outer.append((cx + math.cos(ang) * ro, cy + math.sin(ang) * ro))
        core_inner.append((cx + math.cos(ang) * ri, cy + math.sin(ang) * ri))
    d.polygon(core_outer + list(reversed(core_inner)), fill=(165, 255, 110, alpha))
    # Cross gleam sparks
    for k in range(4):
        ang = math.radians(-40 + k * 42 + t * 50)
        d1 = outer_r * 0.85
        d2 = outer_r * (1.06 + t * 0.08)
        d.line(
            (cx + math.cos(ang) * d1, cy + math.sin(ang) * d1, cx + math.cos(ang) * d2, cy + math.sin(ang) * d2),
            fill=(235, 255, 220, int(alpha * 0.85)),
            width=8,
        )
    return img.resize((128, 128), Image.LANCZOS)


def draw_dark_volley_frame(i, total=5):
    t = i / (total - 1)
    img = Image.new("RGBA", (384, 384), (0, 0, 0, 0))
    d = ImageDraw.Draw(img)
    cx, cy = 192, 192
    rad = int(52 + math.sin(t * math.pi * 0.88) * 112)
    alpha = int(255 * max(0.10, 1.0 - t * 0.78))
    # Outer dark-violet banshee burst star
    pts = []
    for k in range(16):
        ang = k * math.pi * 2 / 16 - t * 0.65
        rr = rad * (1.05 if k % 2 == 0 else 0.34)
        pts.append((cx + math.cos(ang) * rr, cy + math.sin(ang) * rr))
    d.polygon(pts, fill=(138, 62, 232, int(alpha * 0.90)))
    # Ghostly teal halo ring
    rt = int(rad * 0.72)
    d.ellipse((cx - rt, cy - rt, cx + rt, cy + rt), outline=(92, 240, 214, int(alpha * 0.85)), width=max(4, int(20 * (1.0 - t * 0.6))))
    # Bright violet-white core
    rc = int(rad * 0.34)
    d.ellipse((cx - rc, cy - rc, cx + rc, cy + rc), fill=(242, 224, 255, alpha))
    return img.resize((96, 96), Image.LANCZOS)


def draw_magma_crack_frame(i, total=6):
    t = i / (total - 1)
    img = Image.new("RGBA", (512, 512), (0, 0, 0, 0))
    d = ImageDraw.Draw(img)
    cx, cy = 256, 390
    alpha = int(255 * (1.0 if i <= 2 else max(0.12, 1.0 - (i - 2) * 0.28)))
    # Erupting molten column rising from base
    col_h = int(110 + math.sin(min(1.0, t * 1.15) * math.pi * 0.5) * 265)
    col_w = int(68 + t * 52)
    # Dark obsidian outer shards
    for s in (-1, 1):
        shard = [
            (cx + s * col_w * 0.35, cy + 40),
            (cx + s * (col_w * 1.15 + t * 30), cy - col_h * 0.42),
            (cx + s * (col_w * 0.72), cy - col_h * 0.76),
            (cx + s * col_w * 0.15, cy + 20),
        ]
        d.polygon(shard, fill=(58, 34, 28, int(alpha * 0.90)))
    # Molten red-orange magma plume
    plume = [
        (cx - col_w * 0.85, cy + 40),
        (cx - col_w * 0.55, cy - col_h * 0.68),
        (cx - col_w * 0.18, cy - col_h),
        (cx + col_w * 0.12, cy - col_h * 0.92),
        (cx + col_w * 0.58, cy - col_h * 0.64),
        (cx + col_w * 0.88, cy + 40),
    ]
    d.polygon(plume, fill=(238, 72, 12, alpha))
    # Bright yellow-orange lava core
    core = [
        (cx - col_w * 0.46, cy + 36),
        (cx - col_w * 0.24, cy - col_h * 0.58),
        (cx, cy - col_h * 0.84),
        (cx + col_w * 0.28, cy - col_h * 0.54),
        (cx + col_w * 0.48, cy + 36),
    ]
    d.polygon(core, fill=(255, 206, 54, alpha))
    # Incandescent white-gold base crack
    d.ellipse((cx - col_w, cy - 18, cx + col_w, cy + 52), fill=(255, 240, 165, alpha))
    # Lava droplets
    for k in range(8):
        ang = math.radians(-160 + k * 20)
        dist = 80 + t * (190 + (k % 3) * 35)
        dx = cx + math.cos(ang) * dist * 0.85
        dy = (cy - 40) + math.sin(ang) * dist + t * t * 110
        rr = max(6, int(18 * (1.0 - t * 0.45)))
        d.ellipse((dx - rr, dy - rr, dx + rr, dy + rr), fill=(255, 168, 36, alpha))
    return img.resize((128, 128), Image.LANCZOS)


def make_checker_preview(img, out_path, tile=16):
    w, h = img.size
    bg = Image.new("RGBA", (w, h), (34, 38, 50, 255))
    px = bg.load()
    for y in range(h):
        for x in range(w):
            if ((x // tile) + (y // tile)) % 2 == 0:
                px[x, y] = (50, 56, 72, 255)
    bg.alpha_composite(img)
    bg.convert("RGB").save(out_path, quality=92)


def build_app_icon(onyxia_sheet):
    # First idle frame from 192x160 Onyxia sheet
    pose = tight_crop(onyxia_sheet.crop((0, 0, 192, 160)))
    size = 256
    icon = Image.new("RGBA", (size, size), (0, 0, 0, 0))
    d = ImageDraw.Draw(icon)
    # Fiery bronze/obsidian Warcraft emblem border
    d.ellipse((8, 8, size - 8, size - 8), fill=(185, 58, 18, 255), outline=(255, 196, 68, 255), width=10)
    d.ellipse((20, 20, size - 20, size - 20), fill=(24, 18, 34, 255), outline=(255, 118, 32, 255), width=4)
    mask = Image.new("L", (size, size), 0)
    ImageDraw.Draw(mask).ellipse((20, 20, size - 20, size - 20), fill=255)
    sw, sh = pose.size
    sc = min(204 / max(1, sw), 204 / max(1, sh))
    nw, nh = max(1, int(round(sw * sc))), max(1, int(round(sh * sc)))
    big = pose.resize((nw, nh), Image.LANCZOS)
    layer = Image.new("RGBA", (size, size), (0, 0, 0, 0))
    layer.paste(big, ((size - nw) // 2, (size - nh) // 2 + 4), big)
    icon.paste(layer, (0, 0), mask)
    icon.save(
        os.path.join(OUT_DIR, "app.ico"),
        format="ICO",
        sizes=[(16, 16), (24, 24), (32, 32), (48, 48), (64, 64), (128, 128), (256, 256)],
    )
    print("Saved app.ico")


def main():
    os.makedirs(OUT_DIR, exist_ok=True)
    os.makedirs(PREVIEW_DIR, exist_ok=True)

    onyxia = build_fighter(
        "onyxia", "wc_onyxia_nb", 192, 160, 146, 138,
        [("idle", "float", 6), ("charge", "charge", 9), ("attack", "attack", 11), ("beam", "beam", 10)],
        [True, False, True, False], key="green", min_hole=18,
    )
    deathwing = build_fighter(
        "deathwing", "wc_deathwing_nb", 208, 172, 158, 148,
        [("idle", "float", 6), ("charge", "charge", 9), ("attack", "attack", 11), ("beam", "beam", 10)],
        [True, False, True, False], key="green", min_hole=18,
    )
    illidan = build_fighter(
        "illidan", "wc_illidan_nb", 144, 144, 132, 126,
        [("idle", "float", 6), ("charge", "charge", 10), ("attack", "attack", 12), ("beam", "beam", 10)],
        [True, False, True, False], key="magenta", strict_purple=True,
    )
    sylvanas = build_fighter(
        "sylvanas", "wc_sylvanas_nb", 144, 144, 132, 126,
        [("idle", "idle", 6), ("charge", "charge", 10), ("attack", "attack", 12), ("beam", "beam", 10)],
        [False, False, False, False], key="green", min_hole=12,
    )

    save_sheet("fire_burst", 128, 128, [("boom", [draw_fire_burst_frame(i, 6) for i in range(6)], 14, False)])
    save_sheet("fel_slash", 128, 128, [("slash", [draw_fel_slash_frame(i, 5) for i in range(5)], 16, False)])
    save_sheet("dark_volley", 96, 96, [("impact", [draw_dark_volley_frame(i, 5) for i in range(5)], 16, False)])
    save_sheet("magma_crack", 128, 128, [("erupt", [draw_magma_crack_frame(i, 6) for i in range(6)], 13, False)])
    build_app_icon(onyxia)

    make_checker_preview(onyxia, os.path.join(PREVIEW_DIR, "wc_preview_onyxia.png"))
    make_checker_preview(deathwing, os.path.join(PREVIEW_DIR, "wc_preview_deathwing.png"))
    make_checker_preview(illidan, os.path.join(PREVIEW_DIR, "wc_preview_illidan.png"))
    make_checker_preview(sylvanas, os.path.join(PREVIEW_DIR, "wc_preview_sylvanas.png"))
    print("All 100% Nano Banana Warcraft sprites and VFX built successfully!")


if __name__ == "__main__":
    main()
