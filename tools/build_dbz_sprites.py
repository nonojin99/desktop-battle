#!/usr/bin/env python3
"""
Pack 100% Nano Banana studio-grade DBZ sprites (all 3 sagas: Namek Frieza, Cell Games, Buu Saga)
plus crisp 4x AA explosion/clash_spark VFX and app.ico into DragonBallBattle/Assets/.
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
    "gohan_ssj2": os.path.join(BRAIN_DIR, "dbz_gohan_ssj2_nb_1797497067067.jpg"),
    "cell": os.path.join(BRAIN_DIR, "dbz_cell_nb_1797497078269.jpg"),
    "gotenks_ssj3": os.path.join(BRAIN_DIR, "dbz_gotenks_ssj3_nb_1797497072257.jpg"),
    "buu_ghost": os.path.join(BRAIN_DIR, "dbz_buu_ghost_nb_1797497076949.jpg"),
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
                visited[cur - 1] = 1; q.append(cur - 1)
            if x + 1 < w and is_key[cur + 1] and not visited[cur + 1]:
                visited[cur + 1] = 1; q.append(cur + 1)
            if y > 0 and is_key[cur - w] and not visited[cur - w]:
                visited[cur - w] = 1; q.append(cur - w)
            if y + 1 < h and is_key[cur + w] and not visited[cur + w]:
                visited[cur + w] = 1; q.append(cur + w)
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


def remove_magenta_bg(rgb_img, strict_purple_safe=False):
    m_th = 110 if strict_purple_safe else 88
    rb_th = 155 if strict_purple_safe else 128
    return _flood_and_defringe(
        rgb_img,
        is_key_fn=lambda r, g, b: ((r if r < b else b) - g) > m_th and r > rb_th and b > rb_th,
        score_fn=lambda r, g, b: (r if r < b else b) - g,
        despill_fn=lambda r, g, b, m, k: (max(0, int(round(r - m * k))), g, max(0, int(round(b - m * k)))),
        min_hole=18 if strict_purple_safe else 12,
    )


def remove_green_bg(rgb_img):
    return _flood_and_defringe(
        rgb_img,
        is_key_fn=lambda r, g, b: (g - (r if r > b else b)) > 88 and g > 135,
        score_fn=lambda r, g, b: g - (r if r > b else b),
        despill_fn=lambda r, g, b, m, k: (r, max(0, int(round(g - m * k))), b),
        min_hole=16,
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


def build_nano_fighter(name, src_key, anim_names, center_flags, target_h=124, key="magenta", strict_purple=False):
    fw, fh = 144, 144
    anchor_y = 132
    remover = remove_green_bg if key == "green" else (lambda im: remove_magenta_bg(im, strict_purple_safe=strict_purple))
    raw = [remover(im) for im in split_2x2(SOURCES[src_key])]
    rows = []
    for idx, (aname, mode, fps) in enumerate(anim_names):
        base = fit_on_canvas(raw[idx], fw, fh, target_h, anchor_y, center_mode=center_flags[idx])
        rows.append((aname, make_anim_4(base, mode), fps, True))
    return save_sheet(name, fw, fh, rows)


def build_buu_and_ghost():
    fw, fh = 144, 144
    anchor_y = 132
    raw = [remove_green_bg(im) for im in split_2x2(SOURCES["buu_ghost"])]
    # 0=Buu hover idle, 1=Buu stretching punch attack, 2=Buu hilarious blasted hit recoil, 3=Kamikaze Ghost!
    buu_idle = fit_on_canvas(raw[0], fw, fh, 128, anchor_y, center_mode=True)
    buu_atk = fit_on_canvas(raw[1], fw, fh, 126, anchor_y, center_mode=True)
    buu_hit = fit_on_canvas(raw[2], fw, fh, 124, anchor_y, center_mode=True)
    buu_sheet = save_sheet("buu", fw, fh, [
        ("idle", make_anim_4(buu_idle, "float"), 6, True),
        ("charge", make_anim_4(buu_idle, "charge"), 9, True),
        ("attack", make_anim_4(buu_atk, "attack"), 12, True),
        ("hit", make_anim_4(buu_hit, "charge"), 10, True),
    ])

    # Kamikaze Ghost: 96x96 with gentle playful bobbing + slight ghostly translucency
    ghost_base = fit_on_canvas(raw[3], 96, 96, 86, 96, center_mode=True)
    ghost_frames = [
        subtle_transform(ghost_base, dy=-3, angle=-5, opacity=0.92),
        subtle_transform(ghost_base, dy=0, angle=2, opacity=0.88),
        subtle_transform(ghost_base, dy=3, angle=6, opacity=0.92),
        subtle_transform(ghost_base, dy=0, angle=-2, opacity=0.88),
    ]
    ghost_sheet = save_sheet("ghost", 96, 96, [("float", ghost_frames, 8, True)])
    return buu_sheet, ghost_sheet


def draw_explosion_frame(i, total=6):
    t = i / (total - 1)
    img = Image.new("RGBA", (512, 512), (0, 0, 0, 0))
    d = ImageDraw.Draw(img)
    cx, cy = 256, 256
    rad = int(80 + t * 155)
    alpha = int(255 * (1.0 if i <= 2 else max(0.12, 1.0 - (i - 2) * 0.3)))
    pts = []
    for k in range(16):
        ang = k * math.pi * 2 / 16 + t * 0.6
        rr = rad * (1.0 if k % 2 == 0 else 0.68)
        pts.append((cx + math.cos(ang) * rr, cy + math.sin(ang) * rr))
    d.polygon(pts, fill=(255, 118, 32, int(alpha * 0.85)))
    r2 = int(rad * 0.78)
    d.ellipse((cx - r2, cy - r2, cx + r2, cy + r2), fill=(255, 214, 64, alpha))
    r3 = int(rad * max(0.18, 0.56 - t * 0.25))
    d.ellipse((cx - r3, cy - r3, cx + r3, cy + r3), fill=(255, 255, 240, alpha))
    return img.resize((128, 128), Image.LANCZOS)


def draw_clash_spark_frame(i, total=5):
    t = i / (total - 1)
    img = Image.new("RGBA", (384, 384), (0, 0, 0, 0))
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
    return img.resize((96, 96), Image.LANCZOS)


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


def build_app_icon(ssj_sheet):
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


def main():
    os.makedirs(OUT_DIR, exist_ok=True)
    os.makedirs(PREVIEW_DIR, exist_ok=True)

    # Scene 1: Namek Frieza Saga (100% Nano Banana)
    build_nano_fighter(
        "goku_base", "goku_base",
        [("idle", "idle", 6), ("charge", "charge", 10), ("attack", "attack", 12), ("beam", "beam", 10)],
        [False, False, True, False], target_h=124, key="magenta",
    )
    goku_ssj = build_nano_fighter(
        "goku_ssj", "goku_ssj",
        [("idle", "charge", 8), ("attack", "attack", 12), ("kick", "attack", 12), ("beam", "beam", 10)],
        [False, True, True, False], target_h=126, key="magenta",
    )
    build_nano_fighter(
        "krillin", "krillin",
        [("idle", "idle", 6), ("float", "float", 8), ("shock", "charge", 12), ("cheer", "idle", 6)],
        [False, True, True, False], target_h=102, key="magenta",
    )
    build_nano_fighter(
        "frieza", "frieza",
        [("idle", "float", 6), ("charge", "charge", 9), ("attack", "attack", 12), ("beam", "beam", 10)],
        [True, False, True, False], target_h=122, key="magenta", strict_purple=True,
    )

    # Scene 2: Cell Games (100% Nano Banana — real one-handed SSJ2 Teen Gohan & Perfect Cell!)
    gohan = build_nano_fighter(
        "gohan_ssj2", "gohan_ssj2",
        [("idle", "idle", 6), ("charge", "charge", 10), ("attack", "attack", 12), ("beam", "beam", 10)],
        [False, False, True, False], target_h=114, key="green",
    )
    cell = build_nano_fighter(
        "cell", "cell",
        [("idle", "float", 6), ("attack", "attack", 12), ("beam", "beam", 10), ("hit", "charge", 10)],
        [True, True, False, True], target_h=130, key="magenta", strict_purple=True,
    )

    # Scene 3: Buu Saga (100% Nano Banana — SSJ3 Gotenks, Super Buu & Kamikaze Ghost!)
    gotenks = build_nano_fighter(
        "gotenks_ssj3", "gotenks_ssj3",
        [("idle", "idle", 6), ("attack", "attack", 12), ("charge", "charge", 10), ("cheer", "idle", 6)],
        [False, True, False, False], target_h=114, key="magenta",
    )
    buu, ghost = build_buu_and_ghost()

    save_sheet("explosion", 128, 128, [("boom", [draw_explosion_frame(i, 6) for i in range(6)], 14, False)])
    save_sheet("clash_spark", 96, 96, [("spark", [draw_clash_spark_frame(i, 5) for i in range(5)], 18, False)])
    build_app_icon(goku_ssj)

    make_checker_preview(gohan, os.path.join(PREVIEW_DIR, "nb_preview_gohan.png"))
    make_checker_preview(cell, os.path.join(PREVIEW_DIR, "nb_preview_cell.png"))
    make_checker_preview(gotenks, os.path.join(PREVIEW_DIR, "nb_preview_gotenks.png"))
    make_checker_preview(buu, os.path.join(PREVIEW_DIR, "nb_preview_buu.png"))
    make_checker_preview(ghost, os.path.join(PREVIEW_DIR, "nb_preview_ghost.png"))
    print("All 100% Nano Banana DBZ sprites built successfully!")


if __name__ == "__main__":
    main()
