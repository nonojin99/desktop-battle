#!/usr/bin/env python3
"""
Slice generated 2x2 Nano Banana sprite sheets, remove magenta/black backgrounds
with clean anti-aliased defringing, align feet/anchors consistently, and pack
into TitanDesktopBattle/Assets/*.png + *.json.
"""
import collections
import json
import math
import os
import sys
from PIL import Image, ImageChops, ImageEnhance, ImageFilter

BRAIN_DIR = "/home/antigravity/.gemini/jetski/brain/v1/default/jetski_remote_agents_3p_devbox/7ed4fc01-b27f-4421-aa3c-4b324eb1d7dd"
OUT_DIR = "/home/antigravity/nonojin99/desktop-battle/TitanDesktopBattle/Assets"
PREVIEW_DIR = os.path.join(BRAIN_DIR, "scratch")

SOURCES = {
    "titan_walk": os.path.join(BRAIN_DIR, "titan_walk_1797478139278.jpg"),
    "titan_action": os.path.join(BRAIN_DIR, "titan_action_1797478171419.jpg"),
    "scout_eren_core": os.path.join(BRAIN_DIR, "scout_core_1797478142387.jpg"),
    "scout_eren_extra": os.path.join(BRAIN_DIR, "scout_extra_1797478171475.jpg"),
    "scout_levi_core": os.path.join(BRAIN_DIR, "captain_poses_1797478190914.jpg"),
    "scout_levi_extra": os.path.join(BRAIN_DIR, "captain_extra_1797478228316.jpg"),
    "scout_mikasa_core": os.path.join(BRAIN_DIR, "scarf_scout_core_1797478223694.jpg"),
    "scout_mikasa_extra": os.path.join(BRAIN_DIR, "scarf_scout_extra_1797478260793.jpg"),
    "vfx_pack": os.path.join(BRAIN_DIR, "vfx_pack_1797478260483.jpg"),
}


def split_2x2(path):
    img = Image.open(path).convert("RGB")
    w, h = img.size
    mx, my = w // 2, h // 2
    return [
        img.crop((0, 0, mx, my)),       # 0: top-left
        img.crop((mx, 0, w, my)),       # 1: top-right
        img.crop((0, my, mx, h)),       # 2: bottom-left
        img.crop((mx, my, w, h)),       # 3: bottom-right
    ]


def remove_magenta_bg(rgb_img):
    """
    Remove solid neon magenta (#FF00FF) background cleanly from JPEG-compressed
    2D anime art:
    1. Identify strong magenta pixels via min(R, B) - G.
    2. Remove connected magenta components that touch the border OR have >= 12 px
       (punches out enclosed gaps between legs/arms/wire loops while keeping tiny
       interior eye highlights intact).
    3. Soft-alpha & despill a 2-pixel fringe ring around all removed background
       pixels so there is zero pink/purple halo.
    """
    w, h = rgb_img.size
    px = list(rgb_img.get_flattened_data() if hasattr(rgb_img, "get_flattened_data") else rgb_img.getdata())
    n = w * h

    # Step 1: candidate magenta mask
    is_mag = bytearray(n)
    for i, (r, g, b) in enumerate(px):
        m = (r if r < b else b) - g
        if m > 85 and r > 125 and b > 125:
            is_mag[i] = 1

    # Step 2: connected components on is_mag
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
                visited[cur - 1] = 1
                q.append(cur - 1)
            if x + 1 < w and is_mag[cur + 1] and not visited[cur + 1]:
                visited[cur + 1] = 1
                q.append(cur + 1)
            if y > 0 and is_mag[cur - w] and not visited[cur - w]:
                visited[cur - w] = 1
                q.append(cur - w)
            if y + 1 < h and is_mag[cur + w] and not visited[cur + w]:
                visited[cur + w] = 1
                q.append(cur + w)
        if touches_border or len(comp) >= 12:
            for c in comp:
                bg[c] = 1

    # Step 3: compute distance-from-bg (1..3 pixels) for soft fringe & despill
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

        # Translucent white steam blended over magenta becomes bright pink/lavender (high G + high R&B > G).
        # Convert that back into pure white/neutral steam with proportional alpha!
        if m > 16 and g >= 95 and b >= g + 14 and r >= g + 14:
            # Solve C = a * White + (1 - a) * Magenta => G = a * 255, R/B ~ 255
            steam_alpha = max(0.0, min(1.0, (g - 55.0) / 185.0))
            if d <= 2:
                steam_alpha *= max(0.25, 1.0 - m / 130.0)
            val = min(255, int(round(215 + 40 * steam_alpha)))
            a = int(round(steam_alpha * 235))
            if a <= 10:
                out[i] = (0, 0, 0, 0)
            else:
                out[i] = (val, val, min(255, val + 3), a)
            continue

        if d <= 2 and m > 12:
            # Soft edge alpha and magenta un-blending
            if d == 1 and m > 42:
                alpha_f = max(0.0, 1.0 - (m - 10.0) / 95.0)
            elif d == 1:
                alpha_f = max(0.15, 1.0 - (m - 12.0) / 140.0)
            else:
                alpha_f = max(0.4, 1.0 - max(0.0, m - 25.0) / 170.0)

            excess = m * (0.95 if d == 1 else 0.75)
            nr = max(0, int(round(r - excess)))
            nb = max(0, int(round(b - excess)))
            ng = g
            if alpha_f > 0.08 and alpha_f < 0.98 and ng > 140:
                nr = min(255, int(round(nr + (255 - nr) * 0.25)))
                nb = min(255, int(round(nb + (255 - nb) * 0.25)))
            a = int(round(alpha_f * 255))
            if a <= 8:
                out[i] = (0, 0, 0, 0)
            else:
                out[i] = (nr, ng, nb, a)
        elif d <= 3 and m > 20:
            excess = (m - 12) * 0.75
            nr = max(0, int(round(r - excess)))
            nb = max(0, int(round(b - excess)))
            out[i] = (nr, g, nb, 255)
        elif m > 30 and b > g + 25 and r > g + 25:
            # Any remaining faint purple/magenta spill inside translucent steam crevices
            excess = (m - 14) * 0.85
            nr = max(0, int(round(r - excess)))
            nb = max(0, int(round(b - excess)))
            out[i] = (nr, g, nb, 255)
        else:
            out[i] = (r, g, b, 255)

    res = Image.new("RGBA", (w, h))
    res.putdata(out)
    return res


def remove_black_vfx_bg(rgb_img, soft_cloud=False):
    """
    Convert pitch-black background VFX sprite into clean transparent RGBA.
    - For soft_cloud (steam): map luminance cleanly with light warm-gray color preserved.
    - For luminous effects (slash/spark): alpha = smooth luminance, un-darken RGB.
    """
    w, h = rgb_img.size
    px = list(rgb_img.getdata())
    out = []
    for r, g, b in px:
        mx = max(r, g, b)
        if mx <= 10:
            out.append((0, 0, 0, 0))
            continue
        if soft_cloud:
            # Steam clouds have dark outlines or soft shadows; use flood-ish smooth alpha
            a = min(255, int((mx - 10) * 255 / 195))
            if a < 10:
                out.append((0, 0, 0, 0))
            else:
                # Boost slightly toward soft cream-white so semi-transparent edges aren't murky gray
                scale = 255.0 / max(a, 60)
                nr = min(255, int(r * min(scale, 1.35)))
                ng = min(255, int(g * min(scale, 1.35)))
                nb = min(255, int(b * min(scale, 1.35)))
                out.append((nr, ng, nb, a))
        else:
            a = min(255, int((mx - 10) * 255 / 220))
            if a < 8:
                out.append((0, 0, 0, 0))
            else:
                inv = 255.0 / mx
                # Unpremultiply glowing RGB cleanly
                blend = 0.65
                nr = min(255, int(r * (1 - blend) + r * inv * blend))
                ng = min(255, int(g * (1 - blend) + g * inv * blend))
                nb = min(255, int(b * (1 - blend) + b * inv * blend))
                out.append((nr, ng, nb, a))
    res = Image.new("RGBA", (w, h))
    res.putdata(out)
    return res


def tight_crop(img, alpha_thresh=18):
    """Crop tightly around non-transparent pixels."""
    a = img.getchannel("A")
    mask = a.point(lambda v: 255 if v >= alpha_thresh else 0)
    bbox = mask.getbbox()
    if not bbox:
        return img
    return img.crop(bbox)


def fit_on_canvas(sprite, fw, fh, target_h, anchor_y_px, offset_x=0, offset_y=0, center_mode=False):
    """
    Resize sprite preserving aspect ratio so its height <= target_h and width <= fw - 8,
    then place on (fw, fh) canvas:
    - center_mode=False: feet (bottom of sprite) align to anchor_y_px.
    - center_mode=True: centered vertically around fh * 0.50.
    """
    sprite = tight_crop(sprite)
    sw, sh = sprite.size
    max_w = fw - 8
    scale = min(target_h / max(1, sh), max_w / max(1, sw))
    nw = max(1, int(round(sw * scale)))
    nh = max(1, int(round(sh * scale)))
    resized = sprite.resize((nw, nh), Image.LANCZOS)

    canvas = Image.new("RGBA", (fw, fh), (0, 0, 0, 0))
    px = (fw - nw) // 2 + int(round(offset_x))
    if center_mode:
        py = (fh - nh) // 2 + int(round(offset_y))
    else:
        py = int(round(anchor_y_px - nh + offset_y))
    canvas.paste(resized, (px, py), resized)
    return canvas


def subtle_transform(frame, dx=0, dy=0, scale_x=1.0, scale_y=1.0, angle=0.0, opacity=1.0, brighten=1.0):
    """Apply subtle secondary motion to an already-placed frame (same canvas size)."""
    fw, fh = frame.size
    img = frame
    if scale_x != 1.0 or scale_y != 1.0:
        nw = max(1, int(round(fw * scale_x)))
        nh = max(1, int(round(fh * scale_y)))
        scaled = img.resize((nw, nh), Image.LANCZOS)
        tmp = Image.new("RGBA", (fw, fh), (0, 0, 0, 0))
        # Anchor near bottom-center for ground feel
        tmp.paste(scaled, ((fw - nw) // 2, fh - nh), scaled)
        img = tmp
    if angle != 0.0:
        img = img.rotate(angle, resample=Image.BICUBIC, expand=False, center=(fw / 2, fh * 0.6))
    if dx != 0 or dy != 0:
        tmp = Image.new("RGBA", (fw, fh), (0, 0, 0, 0))
        tmp.paste(img, (int(round(dx)), int(round(dy))), img)
        img = tmp
    if brighten != 1.0:
        r, g, b, a = img.split()
        rgb = Image.merge("RGB", (r, g, b))
        rgb = ImageEnhance.Brightness(rgb).enhance(brighten)
        r2, g2, b2 = rgb.split()
        img = Image.merge("RGBA", (r2, g2, b2, a))
    if opacity < 1.0:
        r, g, b, a = img.split()
        a = a.point(lambda v: int(round(v * opacity)))
        img = Image.merge("RGBA", (r, g, b, a))
    return img


def save_sheet(name, fw, fh, anim_rows):
    """
    anim_rows: list of (anim_name, frames_list, fps, loop)
    """
    cols = max(len(frames) for _, frames, _, _ in anim_rows)
    rows = len(anim_rows)
    sheet = Image.new("RGBA", (cols * fw, rows * fh), (0, 0, 0, 0))
    meta = {"name": name, "frameWidth": fw, "frameHeight": fh, "anims": []}
    for r_idx, (aname, frames, fps, loop) in enumerate(anim_rows):
        for c_idx, fr in enumerate(frames):
            sheet.paste(fr, (c_idx * fw, r_idx * fh))
        meta["anims"].append({
            "name": aname,
            "row": r_idx,
            "frames": len(frames),
            "fps": fps,
            "loop": loop,
        })
    os.makedirs(OUT_DIR, exist_ok=True)
    png_path = os.path.join(OUT_DIR, f"{name}.png")
    json_path = os.path.join(OUT_DIR, f"{name}.json")
    sheet.save(png_path, optimize=True)
    with open(json_path, "w", encoding="utf-8") as f:
        json.dump(meta, f, ensure_ascii=False, indent=2)
    print(f"Saved {name}: {sheet.width}x{sheet.height} ({rows} anims, max {cols} cols)")
    return sheet


def make_checker_preview(img, out_path, tile=16):
    w, h = img.size
    bg = Image.new("RGBA", (w, h), (38, 42, 52, 255))
    px = bg.load()
    for y in range(h):
        for x in range(w):
            if ((x // tile) + (y // tile)) % 2 == 0:
                px[x, y] = (54, 60, 74, 255)
    bg.alpha_composite(img)
    bg.convert("RGB").save(out_path, quality=92)


def build_titan():
    fw, fh = 256, 256
    anchor_y = 242  # feet near bottom (242/256 = 0.945)

    walk_raw = [remove_magenta_bg(im) for im in split_2x2(SOURCES["titan_walk"])]
    act_raw = [remove_magenta_bg(im) for im in split_2x2(SOURCES["titan_action"])]

    # Walk poses: TL (left stride), TR (passing tall), BR (stomp crouch), BL (right stride)
    w0 = fit_on_canvas(walk_raw[0], fw, fh, 224, anchor_y)
    w1 = fit_on_canvas(walk_raw[1], fw, fh, 228, anchor_y, offset_y=-3)
    w2 = fit_on_canvas(walk_raw[3], fw, fh, 214, anchor_y, offset_y=2)
    w3 = fit_on_canvas(walk_raw[2], fw, fh, 224, anchor_y)
    walk_frames = [w0, w1, w2, w3]

    # Roar / swat upward
    roar_base = fit_on_canvas(act_raw[0], fw, fh, 234, anchor_y)
    roar_frames = [
        subtle_transform(roar_base, dy=3, scale_x=1.02, scale_y=0.98),
        subtle_transform(roar_base, dx=-3, dy=-2, scale_x=1.01, scale_y=1.02),
        subtle_transform(roar_base, dx=3, dy=-1, scale_x=1.0, scale_y=1.01),
        roar_base,
    ]

    # Hit / recoil clutching nape
    hit_base = fit_on_canvas(act_raw[1], fw, fh, 224, anchor_y)
    hit_frames = [
        subtle_transform(hit_base, dx=-7, dy=-3, brighten=1.35),
        subtle_transform(hit_base, dx=5, dy=1, brighten=1.12),
        subtle_transform(hit_base, dx=-3, dy=2),
        hit_base,
    ]

    # Collapse: recoil -> falling to knees -> low knees -> steaming skeleton
    kneel_base = fit_on_canvas(act_raw[2], fw, fh, 186, anchor_y)
    skel_base = fit_on_canvas(act_raw[3], fw, fh, 162, anchor_y)
    collapse_frames = [
        subtle_transform(hit_base, dx=-4, dy=4, angle=-5),
        subtle_transform(kneel_base, dy=-8, scale_y=1.04),
        kneel_base,
        subtle_transform(kneel_base, dy=4, scale_x=1.03, scale_y=0.97),
    ]

    # Dissolve: skeleton evaporating into steam
    dissolve_frames = [
        subtle_transform(skel_base, brighten=1.08, opacity=1.0),
        subtle_transform(skel_base, dy=-2, brighten=1.18, opacity=0.92),
        subtle_transform(skel_base, dy=-4, brighten=1.28, opacity=0.76),
        subtle_transform(skel_base, dy=-7, brighten=1.38, opacity=0.56),
        subtle_transform(skel_base, dy=-10, brighten=1.45, opacity=0.34),
        subtle_transform(skel_base, dy=-14, brighten=1.55, opacity=0.14),
    ]

    return save_sheet("titan", fw, fh, [
        ("walk", walk_frames, 5.5, True),
        ("roar", roar_frames, 7.0, False),
        ("hit", hit_frames, 11.0, False),
        ("collapse", collapse_frames, 5.0, False),
        ("dissolve", dissolve_frames, 5.0, False),
    ])


def build_scout(name, core_key, extra_key):
    fw, fh = 128, 128
    anchor_y = 114  # feet at 114/128 = 0.890625

    core_raw = [remove_magenta_bg(im) for im in split_2x2(SOURCES[core_key])]
    extra_raw = [remove_magenta_bg(im) for im in split_2x2(SOURCES[extra_key])]

    # Core: 0=idle, 1=launch, 2=zip1, 3=slash1
    # Extra: 0=zip2, 1=slash2, 2=fall, 3=salute
    idle_base = fit_on_canvas(core_raw[0], fw, fh, 102, anchor_y)
    launch_base = fit_on_canvas(core_raw[1], fw, fh, 92, anchor_y)
    zip1_base = fit_on_canvas(core_raw[2], fw, fh, 98, anchor_y, center_mode=True)
    zip2_base = fit_on_canvas(extra_raw[0], fw, fh, 98, anchor_y, center_mode=True)
    slash1_base = fit_on_canvas(core_raw[3], fw, fh, 104, anchor_y, center_mode=True)
    slash2_base = fit_on_canvas(extra_raw[1], fw, fh, 104, anchor_y, center_mode=True)
    fall_base = fit_on_canvas(extra_raw[2], fw, fh, 102, anchor_y, center_mode=True)
    salute_base = fit_on_canvas(extra_raw[3], fw, fh, 102, anchor_y)

    idle_frames = [
        idle_base,
        subtle_transform(idle_base, dy=1, scale_x=1.01, scale_y=0.99),
        subtle_transform(idle_base, dy=0, scale_x=1.00, scale_y=1.01),
        subtle_transform(idle_base, dy=-1, scale_x=0.99, scale_y=1.01),
    ]

    launch_frames = [
        subtle_transform(idle_base, dy=2, scale_x=1.02, scale_y=0.97),
        subtle_transform(launch_base, dy=2, scale_x=1.03, scale_y=0.96),
        launch_base,
        subtle_transform(launch_base, dx=3, dy=-3, angle=-6),
    ]

    zip_frames = [
        zip1_base,
        subtle_transform(zip1_base, dy=-2, angle=-2),
        zip2_base,
        subtle_transform(zip2_base, dy=2, angle=2),
    ]

    slash_frames = [
        slash1_base,
        subtle_transform(slash1_base, angle=-14, brighten=1.12),
        slash2_base,
        subtle_transform(slash2_base, angle=12, brighten=1.15),
    ]

    fall_frames = [
        fall_base,
        subtle_transform(fall_base, dy=-2, angle=-3),
        subtle_transform(fall_base, dy=1, angle=2),
        subtle_transform(fall_base, dy=-1, angle=-1),
    ]

    salute_frames = [
        salute_base,
        subtle_transform(salute_base, dy=-1, scale_y=1.01),
        salute_base,
        subtle_transform(salute_base, dy=1, scale_y=0.99),
    ]

    return save_sheet(name, fw, fh, [
        ("idle", idle_frames, 5.0, True),
        ("launch", launch_frames, 12.0, False),
        ("zip", zip_frames, 10.0, True),
        ("slash", slash_frames, 14.0, True),
        ("fall", fall_frames, 8.0, True),
        ("salute", salute_frames, 5.0, True),
    ])


def build_vfx():
    raw = split_2x2(SOURCES["vfx_pack"])
    puff_src = tight_crop(remove_black_vfx_bg(raw[0], soft_cloud=True), 12)
    plume_src = tight_crop(remove_black_vfx_bg(raw[1], soft_cloud=True), 12)
    slash_src = tight_crop(remove_black_vfx_bg(raw[2], soft_cloud=False), 12)
    spark_src = tight_crop(remove_black_vfx_bg(raw[3], soft_cloud=False), 12)

    # Steam sheet: 128x128 (row 0 = puff, row 1 = plume)
    puff_frames = []
    for i in range(6):
        t = i / 5.0
        size = int(round(54 + t * 66))
        fr = fit_on_canvas(puff_src, 128, 128, size, 128, center_mode=True)
        op = 1.0 - t * 0.85 if i > 0 else 0.85
        fr = subtle_transform(fr, dy=-t * 14, angle=t * 18, opacity=op)
        puff_frames.append(fr)

    plume_frames = []
    for i in range(6):
        t = i / 5.0
        size = int(round(72 + t * 50))
        fr = fit_on_canvas(plume_src, 128, 128, size, 122, center_mode=False)
        op = min(1.0, (i + 1) * 0.45) * (1.0 - max(0.0, (t - 0.35) / 0.65) * 0.9)
        fr = subtle_transform(fr, dy=-t * 18, opacity=max(0.08, op))
        plume_frames.append(fr)

    steam_sheet = save_sheet("steam", 128, 128, [
        ("puff", puff_frames, 9.0, False),
        ("plume", plume_frames, 7.0, False),
    ])

    # Slash sheet: 128x128
    slash_frames = []
    for i in range(5):
        t = i / 4.0
        size = int(round(78 + t * 44))
        fr = fit_on_canvas(slash_src, 128, 128, size, 128, center_mode=True)
        op = 1.0 if i <= 2 else max(0.15, 1.0 - (i - 2) * 0.4)
        fr = subtle_transform(fr, angle=-25 + t * 55, opacity=op, brighten=1.25 - t * 0.25)
        slash_frames.append(fr)

    slash_sheet = save_sheet("slash", 128, 128, [
        ("slash", slash_frames, 18.0, False),
    ])

    # Spark sheet: 64x64
    spark_frames = []
    for i in range(5):
        t = i / 4.0
        size = int(round(28 + math.sin(t * math.pi * 0.85) * 32))
        fr = fit_on_canvas(spark_src, 64, 64, max(16, size), 64, center_mode=True)
        op = 1.0 - t * 0.82
        fr = subtle_transform(fr, angle=t * 35, opacity=max(0.12, op), brighten=1.2)
        spark_frames.append(fr)

    spark_sheet = save_sheet("spark", 64, 64, [
        ("spark", spark_frames, 18.0, False),
    ])

    return steam_sheet, slash_sheet, spark_sheet


def main():
    os.makedirs(PREVIEW_DIR, exist_ok=True)
    titan = build_titan()
    eren = build_scout("scout_eren", "scout_eren_core", "scout_eren_extra")
    mikasa = build_scout("scout_mikasa", "scout_mikasa_core", "scout_mikasa_extra")
    levi = build_scout("scout_levi", "scout_levi_core", "scout_levi_extra")
    steam, slash, spark = build_vfx()

    make_checker_preview(titan, os.path.join(PREVIEW_DIR, "preview_titan.png"))
    make_checker_preview(eren, os.path.join(PREVIEW_DIR, "preview_eren.png"))
    make_checker_preview(mikasa, os.path.join(PREVIEW_DIR, "preview_mikasa.png"))
    make_checker_preview(levi, os.path.join(PREVIEW_DIR, "preview_levi.png"))
    make_checker_preview(steam, os.path.join(PREVIEW_DIR, "preview_steam.png"))
    make_checker_preview(slash, os.path.join(PREVIEW_DIR, "preview_slash.png"))
    make_checker_preview(spark, os.path.join(PREVIEW_DIR, "preview_spark.png"))
    print("All sprites and previews built successfully!")


if __name__ == "__main__":
    main()
