#!/usr/bin/env python3
"""
Generate high-detail 4x supersampled cel-shaded 2D anime sprites for Attack on Titan:
1) thunder_spear.png + .json (128x48, row 0 = flying with animated rocket jet flame, row 1 = embedded pulsing warhead)
2) explosion.png + .json (160x160, 6-frame WIT/MAPPA-style cel-shaded fiery explosion + dark smoke)
"""
import json
import math
import os
import random
from PIL import Image, ImageDraw

OUT_DIR = "/home/antigravity/nonojin99/desktop-battle/TitanDesktopBattle/Assets"
PREVIEW_DIR = "/home/antigravity/.gemini/jetski/brain/v1/default/jetski_remote_agents_3p_devbox/7ed4fc01-b27f-4421-aa3c-4b324eb1d7dd/scratch"
INK = (22, 24, 30, 255)


def poly(d, pts, fill, outline=INK, width=6):
    d.polygon(pts, fill=fill)
    if outline and width > 0:
        d.line(list(pts) + [pts[0]], fill=outline, width=width, joint="curve")


def draw_thunder_spear_frame(mode, f):
    """
    4x supersampled 128x48 -> 512x192 canvas, pointing RIGHT (tip at x ~ 496, y = 96).
    Authentic Attack on Titan Thunder Spear silhouette:
    - Sharp steel penetration spike + conical dark-steel warhead
    - Heavy cylindrical gunmetal warhead casing with specular steel ridge + crimson hazard bands
    - Raised locking flange collar + rear tapered rocket body
    - 4 flared triangular stabilizer fins + brass rocket exhaust nozzle
    - Animated multi-layer rocket flame (flying) OR pulsing crimson charge glow (embedded)
    """
    S = 4
    W, H = 128 * S, 48 * S
    cy = H // 2
    img = Image.new("RGBA", (W, H), (0, 0, 0, 0))
    d = ImageDraw.Draw(img)

    # 1. Rocket exhaust jet flame (behind nozzle x=188 going left to x=12..48)
    if mode == "fly":
        flicker = [1.0, 0.84, 1.12, 0.92][f % 4]
        tail_x = max(10, int(186 - 165 * flicker))
        w_out = int(34 * (0.9 + 0.16 * (f % 2)))
        # Outer orange-red thrust plume
        poly(d, [
            (196, cy - 16), (132, cy - w_out), (tail_x, cy),
            (132, cy + w_out), (196, cy + 16),
        ], (255, 108, 28, 220), None, 0)
        # Mid blazing golden jet
        mid_x = max(36, int(188 - 118 * flicker))
        poly(d, [
            (194, cy - 12), (146, cy - int(w_out * 0.65)), (mid_x, cy),
            (146, cy + int(w_out * 0.65)), (194, cy + 12),
        ], (255, 218, 66, 245), None, 0)
        # Hot white-cyan shock diamond core
        core_x = max(92, int(190 - 68 * flicker))
        poly(d, [
            (192, cy - 7), (160, cy - 12), (core_x, cy), (160, cy + 12), (192, cy + 7),
        ], (255, 255, 242, 255), None, 0)
    else:
        # Embedded pulsing detonation charge halo around warhead collar
        pulse = [0.55, 0.95, 1.0, 0.65][f % 4]
        rad = int(38 + 22 * pulse)
        d.ellipse((356 - rad, cy - rad, 356 + rad, cy + rad), fill=(255, 78, 28, int(110 * pulse)))
        r2 = int(20 + 10 * pulse)
        d.ellipse((356 - r2, cy - r2, 356 + r2, cy + r2), fill=(255, 224, 110, int(175 * pulse)))

    # 2. Rear stabilizer fins (top & bottom swept metallic fins + center edge fin)
    fin_dark = (68, 78, 92, 255)
    fin_light = (132, 146, 164, 255)
    poly(d, [(204, cy - 14), (176, cy - 58), (222, cy - 54), (254, cy - 16)], fin_light, INK, 6)
    poly(d, [(204, cy + 14), (176, cy + 58), (222, cy + 54), (254, cy + 16)], fin_dark, INK, 6)

    # 3. Brass rocket exhaust nozzle
    poly(d, [(186, cy - 18), (206, cy - 13), (206, cy + 13), (186, cy + 18)], (178, 138, 68, 255), INK, 6)

    # 4. Rear propulsion tube (slim gunmetal barrel)
    poly(d, [(206, cy - 15), (326, cy - 17), (326, cy + 17), (206, cy + 15)], (86, 98, 114, 255), INK, 6)
    d.rectangle((210, cy - 12, 322, cy - 4), fill=(158, 174, 194, 255))  # metallic highlight
    d.rectangle((210, cy + 6, 322, cy + 13), fill=(52, 60, 72, 255))     # underside shadow

    # 5. Center horizontal fin ridge (gives 3D 4-fin silhouette!)
    poly(d, [(196, cy - 4), (256, cy - 5), (256, cy + 5), (196, cy + 4)], (195, 208, 222, 255), INK, 4)

    # 6. Heavy Explosive Warhead Casing (wider cylindrical section x=326..424)
    poly(d, [(326, cy - 24), (424, cy - 22), (424, cy + 22), (326, cy + 24)], (118, 132, 148, 255), INK, 6)
    # Specular metallic highlight & shadow band
    d.rectangle((330, cy - 19, 420, cy - 8), fill=(196, 212, 228, 255))
    d.rectangle((330, cy + 9, 420, cy + 19), fill=(62, 70, 84, 255))

    # Iconic Crimson/Red explosive hazard bands + brass clamp rings
    d.rectangle((334, cy - 22, 348, cy + 22), fill=(192, 152, 74, 255))  # brass ring
    d.rectangle((356, cy - 22, 376, cy + 22), fill=(212, 46, 42, 255))   # red explosive band 1
    d.rectangle((388, cy - 21, 404, cy + 21), fill=(212, 46, 42, 255))   # red explosive band 2
    d.line([(334, cy - 22), (334, cy + 22)], fill=INK, width=4)
    d.line([(348, cy - 22), (348, cy + 22)], fill=INK, width=4)
    d.line([(356, cy - 22), (356, cy + 22)], fill=INK, width=4)
    d.line([(376, cy - 22), (376, cy + 22)], fill=INK, width=4)

    # Embedded glowing warning slit right on the explosive band
    if mode == "embedded":
        glow_c = (255, 238, 130, 255) if (f % 2 == 0) else (255, 92, 42, 255)
        d.rounded_rectangle((360, cy - 9, 372, cy + 9), radius=4, fill=glow_c, outline=INK, width=3)

    # 7. Armor-Piercing Conical Steel Warhead Tip + Sharp Lightning-Rod Spike!
    poly(d, [(424, cy - 22), (474, cy - 6), (474, cy + 6), (424, cy + 22)], (168, 184, 202, 255), INK, 6)
    poly(d, [(428, cy - 17), (470, cy - 5), (428, cy - 3)], (232, 242, 252, 255), None, 0)
    # Razor sharp protruding harpoon/piercing spike tip
    poly(d, [(472, cy - 8), (504, cy), (472, cy + 8)], (236, 244, 252, 255), INK, 5)
    # Barbed anchor hooks right behind the piercing tip (iconic AoT Thunder Spear!)
    poly(d, [(444, cy - 16), (422, cy - 32), (434, cy - 15)], (190, 204, 218, 255), INK, 4)
    poly(d, [(444, cy + 16), (422, cy + 32), (434, cy + 15)], (120, 132, 148, 255), INK, 4)

    return img.resize((128, 48), Image.LANCZOS)


def draw_anime_explosion_frame(i, total=6):
    """4x supersampled 160x160 cel-shaded anime fiery explosion with billowing smoke + jagged fireball + embers."""
    S = 4
    W = H = 160 * S
    cx, cy = W // 2, H // 2
    t = i / (total - 1)
    rng = random.Random(500 + i * 17)
    img = Image.new("RGBA", (W, H), (0, 0, 0, 0))
    d = ImageDraw.Draw(img)

    fade = 1.0 if i <= 2 else max(0.14, 1.0 - (i - 2) * 0.28)
    base_r = 95 + t * 185

    # 1. Outer billowing dark smoke puffs (more visible in later frames)
    smoke_a = int(fade * (120 + t * 115))
    for k in range(10):
        ang = k * math.pi * 2 / 10 + t * 0.35
        dist = base_r * (0.62 + 0.24 * math.sin(k * 2.3))
        pr = int((46 + 44 * t) * (0.85 + 0.3 * (k % 2)))
        px = cx + math.cos(ang) * dist
        py = cy + math.sin(ang) * dist - t * 24
        d.ellipse((px - pr, py - pr, px + pr, py + pr),
                  fill=(54, 48, 52, smoke_a),
                  outline=(28, 22, 26, int(smoke_a * 0.9)), width=6)

    # 2. Fiery jagged crimson-orange outer blast cloud
    fire_a = int(fade * 245)
    pts = []
    for k in range(18):
        ang = k * math.pi * 2 / 18 + t * 0.45
        rr = base_r * (1.04 if k % 2 == 0 else 0.72) * (0.92 + 0.14 * rng.random())
        pts.append((cx + math.cos(ang) * rr, cy + math.sin(ang) * rr))
    poly(d, pts, (238, 72, 24, fire_a), (78, 22, 14, int(fire_a * 0.85)), 7)

    # 3. Billowing bright golden-orange inner fire lobes
    for k in range(7):
        ang = k * math.pi * 2 / 7 - t * 0.3
        dist = base_r * (0.28 + 0.16 * (k % 2))
        pr = int(base_r * (0.44 - t * 0.08))
        px = cx + math.cos(ang) * dist
        py = cy + math.sin(ang) * dist
        d.ellipse((px - pr, py - pr, px + pr, py + pr), fill=(255, 168, 36, fire_a))

    # 4. Blinding white-yellow hot core (strongest on frames 0..3)
    if i <= 4:
        core_r = int(base_r * max(0.18, 0.56 - t * 0.34))
        core_a = int(min(255, fade * 255 * (1.15 - t * 0.45)))
        d.ellipse((cx - core_r, cy - core_r, cx + core_r, cy + core_r), fill=(255, 244, 152, core_a))
        w_r = int(core_r * 0.62)
        d.ellipse((cx - w_r, cy - w_r, cx + w_r, cy + w_r), fill=(255, 255, 245, core_a))

    # 5. Flying hot debris embers / shrapnel streaks
    for k in range(12):
        ang = k * math.pi * 2 / 12 + 0.2 * i
        d1 = base_r * (0.72 + t * 0.36)
        d2 = d1 + 24 + 18 * (1 - t)
        x1, y1 = cx + math.cos(ang) * d1, cy + math.sin(ang) * d1
        x2, y2 = cx + math.cos(ang) * d2, cy + math.sin(ang) * d2
        d.line([(x1, y1), (x2, y2)], fill=(255, 222, 110, int(fade * 240)), width=6)

    return img.resize((160, 160), Image.LANCZOS)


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


def make_checker_preview(img, out_path, tile=16):
    w, h = img.size
    bg = Image.new("RGBA", (w, h), (34, 38, 48, 255))
    px = bg.load()
    for y in range(h):
        for x in range(w):
            if ((x // tile) + (y // tile)) % 2 == 0:
                px[x, y] = (50, 56, 70, 255)
    bg.alpha_composite(img)
    bg.convert("RGB").save(out_path, quality=92)


def main():
    os.makedirs(PREVIEW_DIR, exist_ok=True)
    spear = save_sheet("thunder_spear", 128, 48, [
        ("fly", [draw_thunder_spear_frame("fly", f) for f in range(4)], 18.0, True),
        ("embedded", [draw_thunder_spear_frame("embedded", f) for f in range(4)], 12.0, True),
    ])
    boom = save_sheet("explosion", 160, 160, [
        ("boom", [draw_anime_explosion_frame(i, 6) for i in range(6)], 14.0, False),
    ])
    make_checker_preview(spear, os.path.join(PREVIEW_DIR, "aot_preview_thunder_spear.png"))
    make_checker_preview(boom, os.path.join(PREVIEW_DIR, "aot_preview_explosion.png"))


if __name__ == "__main__":
    main()
