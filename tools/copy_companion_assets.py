#!/usr/bin/env python3
"""
Flat asset packer for DesktopCompanion.

Copies DBZ and AoT character sprites, VFX sprites, and key SFX/BGM WAVs flat
into src/DesktopCompanion/Assets/ (NO subdirectories so EmbeddedResource names
are identical on Linux and Windows cross-compilation).

Also generates:
  - src/DesktopCompanion/Assets/app.ico (16/32/48/64/256 multi-size ICO from dbz_goku_ssj frame 0)
  - src/DesktopCompanion/Assets/skins.json (verified against actual copied assets & anim names)
  - src/DesktopCompanion/Assets/vfx_rules.default.json (Stage 3 default trigger rules)
"""

from __future__ import annotations

import json
import os
import shutil
import struct
import sys
from pathlib import Path
from typing import Any

from PIL import Image

REPO_ROOT = Path(__file__).resolve().parent.parent
DBZ_ASSETS = REPO_ROOT / "DragonBallBattle" / "Assets"
AOT_ASSETS = REPO_ROOT / "TitanDesktopBattle" / "Assets"
WC_ASSETS = REPO_ROOT / "WarcraftBattle" / "Assets"
OUT_DIR = REPO_ROOT / "src" / "DesktopCompanion" / "Assets"

LOGICAL_INTENTS = (
    "idle",
    "walk",
    "sit",
    "hang",
    "jump",
    "fall",
    "drag",
    "attack",
    "charge",
    "cheer",
    "beam",
    "hit",
)

# Skin definitions. intentMap preferences are validated strictly against the
# actual animation names present in each skin's copied JSON.
SKIN_SPECS: list[dict[str, Any]] = [
    {
        "id": "dbz_goku_ssj",
        "sourceDir": DBZ_ASSETS,
        "sourceStem": "goku_ssj",
        "required": True,
        "displayName": "초사이어인 손오공 (SSJ Goku)",
        "series": "dbz",
        "accentArgb": "#FFFFD54F",
        "travelStyle": "Teleport",
        "defaultScale": 1.0,
        "intentMap": {
            "idle": "idle",
            "walk": "idle",
            "sit": "idle",
            "hang": "idle",
            "jump": "kick",
            "fall": "idle",
            "drag": "idle",
            "attack": "attack",
            "charge": "idle",
            "cheer": "beam",
            "beam": "beam",
            "hit": "kick",
        },
    },
    {
        "id": "dbz_goku_base",
        "sourceDir": DBZ_ASSETS,
        "sourceStem": "goku_base",
        "required": True,
        "displayName": "손오공 (Base Goku)",
        "series": "dbz",
        "accentArgb": "#FFFF8A3D",
        "travelStyle": "Teleport",
        "defaultScale": 1.0,
        "intentMap": {
            "idle": "idle",
            "walk": "idle",
            "sit": "idle",
            "hang": "idle",
            "jump": "attack",
            "fall": "idle",
            "drag": "idle",
            "attack": "attack",
            "charge": "charge",
            "cheer": "charge",
            "beam": "beam",
            "hit": "charge",
        },
    },
    {
        "id": "dbz_gohan_ssj2",
        "sourceDir": DBZ_ASSETS,
        "sourceStem": "gohan_ssj2",
        "required": True,
        "displayName": "초사이어인2 손오반 (SSJ2 Gohan)",
        "series": "dbz",
        "accentArgb": "#FFFFE066",
        "travelStyle": "Teleport",
        "defaultScale": 1.0,
        "intentMap": {
            "idle": "idle",
            "walk": "idle",
            "sit": "idle",
            "hang": "idle",
            "jump": "attack",
            "fall": "idle",
            "drag": "idle",
            "attack": "attack",
            "charge": "charge",
            "cheer": "charge",
            "beam": "beam",
            "hit": "charge",
        },
    },
    {
        "id": "dbz_gotenks_ssj3",
        "sourceDir": DBZ_ASSETS,
        "sourceStem": "gotenks_ssj3",
        "required": True,
        "displayName": "초사이어인3 오천크스 (SSJ3 Gotenks)",
        "series": "dbz",
        "accentArgb": "#FFFFC107",
        "travelStyle": "Teleport",
        "defaultScale": 1.0,
        "intentMap": {
            "idle": "idle",
            "walk": "idle",
            "sit": "idle",
            "hang": "idle",
            "jump": "attack",
            "fall": "idle",
            "drag": "idle",
            "attack": "attack",
            "charge": "charge",
            "cheer": "cheer",
            "beam": "charge",
            "hit": "charge",
        },
    },
    {
        "id": "dbz_frieza",
        "sourceDir": DBZ_ASSETS,
        "sourceStem": "frieza",
        "required": True,
        "displayName": "프리저 (Frieza)",
        "series": "dbz",
        "accentArgb": "#FFBA68C8",
        "travelStyle": "Teleport",
        "defaultScale": 1.0,
        "intentMap": {
            "idle": "idle",
            "walk": "idle",
            "sit": "idle",
            "hang": "idle",
            "jump": "attack",
            "fall": "idle",
            "drag": "idle",
            "attack": "attack",
            "charge": "charge",
            "cheer": "charge",
            "beam": "beam",
            "hit": "charge",
        },
    },
    {
        "id": "dbz_cell",
        "sourceDir": DBZ_ASSETS,
        "sourceStem": "cell",
        "required": True,
        "displayName": "퍼펙트 셀 (Perfect Cell)",
        "series": "dbz",
        "accentArgb": "#FF66BB6A",
        "travelStyle": "Teleport",
        "defaultScale": 1.0,
        "intentMap": {
            "idle": "idle",
            "walk": "idle",
            "sit": "idle",
            "hang": "idle",
            "jump": "attack",
            "fall": "idle",
            "drag": "hit",
            "attack": "attack",
            "charge": "beam",
            "cheer": "idle",
            "beam": "beam",
            "hit": "hit",
        },
    },
    {
        "id": "dbz_buu",
        "sourceDir": DBZ_ASSETS,
        "sourceStem": "buu",
        "required": True,
        "displayName": "마인 부우 (Majin Buu)",
        "series": "dbz",
        "accentArgb": "#FFF48FB1",
        "travelStyle": "Teleport",
        "defaultScale": 1.0,
        "intentMap": {
            "idle": "idle",
            "walk": "idle",
            "sit": "idle",
            "hang": "idle",
            "jump": "attack",
            "fall": "idle",
            "drag": "hit",
            "attack": "attack",
            "charge": "charge",
            "cheer": "charge",
            "beam": "charge",
            "hit": "hit",
        },
    },
    {
        "id": "dbz_krillin",
        "sourceDir": DBZ_ASSETS,
        "sourceStem": "krillin",
        "required": False,
        "displayName": "크리링 (Krillin)",
        "series": "dbz",
        "accentArgb": "#FFFF7043",
        "travelStyle": "Teleport",
        "defaultScale": 1.0,
        "intentMap": {
            "idle": "idle",
            "walk": "float",
            "sit": "idle",
            "hang": "float",
            "jump": "float",
            "fall": "shock",
            "drag": "shock",
            "attack": "shock",
            "charge": "float",
            "cheer": "cheer",
            "beam": "cheer",
            "hit": "shock",
        },
    },
    {
        "id": "aot_scout_levi",
        "sourceDir": AOT_ASSETS,
        "sourceStem": "scout_levi",
        "required": True,
        "displayName": "리바이 병장 (Captain Levi)",
        "series": "aot",
        "accentArgb": "#FF4DB6AC",
        "travelStyle": "OdmWireZip",
        "defaultScale": 1.0,
        "intentMap": {
            "idle": "idle",
            "walk": "idle",
            "sit": "idle",
            "hang": "zip",
            "jump": "launch",
            "fall": "fall",
            "drag": "fall",
            "attack": "slash",
            "charge": "launch",
            "cheer": "salute",
            "beam": "slash",
            "hit": "fall",
        },
    },
    {
        "id": "aot_scout_eren",
        "sourceDir": AOT_ASSETS,
        "sourceStem": "scout_eren",
        "required": True,
        "displayName": "에렌 예거 (Eren Yeager)",
        "series": "aot",
        "accentArgb": "#FF81C784",
        "travelStyle": "OdmWireZip",
        "defaultScale": 1.0,
        "intentMap": {
            "idle": "idle",
            "walk": "idle",
            "sit": "idle",
            "hang": "zip",
            "jump": "launch",
            "fall": "fall",
            "drag": "fall",
            "attack": "slash",
            "charge": "launch",
            "cheer": "salute",
            "beam": "slash",
            "hit": "fall",
        },
    },
    {
        "id": "aot_scout_mikasa",
        "sourceDir": AOT_ASSETS,
        "sourceStem": "scout_mikasa",
        "required": True,
        "displayName": "미카사 아커만 (Mikasa Ackerman)",
        "series": "aot",
        "accentArgb": "#FFE57373",
        "travelStyle": "OdmWireZip",
        "defaultScale": 1.0,
        "intentMap": {
            "idle": "idle",
            "walk": "idle",
            "sit": "idle",
            "hang": "zip",
            "jump": "launch",
            "fall": "fall",
            "drag": "fall",
            "attack": "slash",
            "charge": "launch",
            "cheer": "salute",
            "beam": "slash",
            "hit": "fall",
        },
    },
    {
        "id": "wc_onyxia",
        "sourceDir": WC_ASSETS,
        "sourceStem": "onyxia",
        "required": True,
        "displayName": "오닉시아 (Onyxia)",
        "series": "wc",
        "accentArgb": "#FFFF5722",
        "travelStyle": "Teleport",
        "defaultScale": 1.15,
        "intentMap": {
            "idle": "idle",
            "walk": "idle",
            "sit": "idle",
            "hang": "idle",
            "jump": "attack",
            "fall": "idle",
            "drag": "charge",
            "attack": "attack",
            "charge": "charge",
            "cheer": "charge",
            "beam": "beam",
            "hit": "charge",
        },
    },
    {
        "id": "wc_deathwing",
        "sourceDir": WC_ASSETS,
        "sourceStem": "deathwing",
        "required": True,
        "displayName": "데스윙 (Deathwing)",
        "series": "wc",
        "accentArgb": "#FFFF6D00",
        "travelStyle": "Teleport",
        "defaultScale": 1.20,
        "intentMap": {
            "idle": "idle",
            "walk": "idle",
            "sit": "idle",
            "hang": "idle",
            "jump": "attack",
            "fall": "idle",
            "drag": "charge",
            "attack": "attack",
            "charge": "charge",
            "cheer": "charge",
            "beam": "beam",
            "hit": "charge",
        },
    },
    {
        "id": "wc_illidan",
        "sourceDir": WC_ASSETS,
        "sourceStem": "illidan",
        "required": True,
        "displayName": "일리단 스톰레이지 (Illidan)",
        "series": "wc",
        "accentArgb": "#FF39FF14",
        "travelStyle": "Teleport",
        "defaultScale": 1.0,
        "intentMap": {
            "idle": "idle",
            "walk": "idle",
            "sit": "idle",
            "hang": "idle",
            "jump": "attack",
            "fall": "idle",
            "drag": "charge",
            "attack": "attack",
            "charge": "charge",
            "cheer": "charge",
            "beam": "beam",
            "hit": "charge",
        },
    },
    {
        "id": "wc_sylvanas",
        "sourceDir": WC_ASSETS,
        "sourceStem": "sylvanas",
        "required": True,
        "displayName": "실바나스 윈드러너 (Sylvanas)",
        "series": "wc",
        "accentArgb": "#FFB388FF",
        "travelStyle": "Teleport",
        "defaultScale": 1.0,
        "intentMap": {
            "idle": "idle",
            "walk": "idle",
            "sit": "idle",
            "hang": "idle",
            "jump": "attack",
            "fall": "idle",
            "drag": "charge",
            "attack": "attack",
            "charge": "charge",
            "cheer": "charge",
            "beam": "beam",
            "hit": "charge",
        },
    },
]

# Optional VFX sprite sheets (copied flat if present)
VFX_SHEETS: list[tuple[Path, str, str]] = [
    (DBZ_ASSETS, "clash_spark", "dbz_vfx_clash_spark"),
    (DBZ_ASSETS, "explosion", "dbz_vfx_explosion"),
    (DBZ_ASSETS, "ghost", "dbz_vfx_ghost"),
    (AOT_ASSETS, "aot_vfx", "aot_vfx"),
    (AOT_ASSETS, "explosion", "aot_vfx_explosion"),
    (AOT_ASSETS, "slash", "aot_vfx_slash"),
    (AOT_ASSETS, "spark", "aot_vfx_spark"),
    (AOT_ASSETS, "steam", "aot_vfx_steam"),
    (AOT_ASSETS, "thunder_spear", "aot_vfx_thunder_spear"),
    (WC_ASSETS, "fire_burst", "wc_vfx_fire_burst"),
    (WC_ASSETS, "fel_slash", "wc_vfx_fel_slash"),
    (WC_ASSETS, "dark_volley", "wc_vfx_dark_volley"),
    (WC_ASSETS, "magma_crack", "wc_vfx_magma_crack"),
]

# Key SFX/BGM WAV files copied flat with sfx_dbz_*, sfx_aot_*, and sfx_wc_* prefixes
AUDIO_FILES: list[tuple[Path, str, str, int | None]] = [
    # DBZ SFX
    (DBZ_ASSETS, "sfx_teleport.wav", "sfx_dbz_teleport.wav", None),
    (DBZ_ASSETS, "sfx_aura.wav", "sfx_dbz_aura.wav", None),
    (DBZ_ASSETS, "sfx_charge.wav", "sfx_dbz_charge.wav", None),
    (DBZ_ASSETS, "sfx_clash.wav", "sfx_dbz_clash.wav", None),
    (DBZ_ASSETS, "sfx_beam.wav", "sfx_dbz_beam.wav", None),
    (DBZ_ASSETS, "sfx_explosion.wav", "sfx_dbz_explosion.wav", None),
    (DBZ_ASSETS, "sfx_lightning.wav", "sfx_dbz_lightning.wav", None),
    (DBZ_ASSETS, "sfx_ghost.wav", "sfx_dbz_ghost.wav", None),
    # Optional compact DBZ BGM (only copied if <= 2.5 MB)
    (DBZ_ASSETS, "bgm_default.wav", "sfx_dbz_bgm.wav", int(2.5 * 1024 * 1024)),
    # AoT SFX
    (AOT_ASSETS, "sfx_wire.wav", "sfx_aot_wire.wav", None),
    (AOT_ASSETS, "sfx_gas.wav", "sfx_aot_gas.wav", None),
    (AOT_ASSETS, "sfx_slash.wav", "sfx_aot_slash.wav", None),
    (AOT_ASSETS, "sfx_impact.wav", "sfx_aot_impact.wav", None),
    (AOT_ASSETS, "sfx_explosion.wav", "sfx_aot_explosion.wav", None),
    (AOT_ASSETS, "sfx_spear.wav", "sfx_aot_spear.wav", None),
    (AOT_ASSETS, "sfx_transform.wav", "sfx_aot_transform.wav", None),
    (AOT_ASSETS, "sfx_flare.wav", "sfx_aot_flare.wav", None),
    (AOT_ASSETS, "sfx_stomp.wav", "sfx_aot_stomp.wav", None),
    (AOT_ASSETS, "sfx_roar.wav", "sfx_aot_roar.wav", None),
    (AOT_ASSETS, "sfx_collapse.wav", "sfx_aot_collapse.wav", None),
    # Warcraft SFX
    (WC_ASSETS, "sfx_dragon_roar.wav", "sfx_wc_dragon_roar.wav", None),
    (WC_ASSETS, "sfx_fire_breath.wav", "sfx_wc_fire_breath.wav", None),
    (WC_ASSETS, "sfx_cataclysm.wav", "sfx_wc_cataclysm.wav", None),
    (WC_ASSETS, "sfx_fel_slash.wav", "sfx_wc_fel_slash.wav", None),
    (WC_ASSETS, "sfx_dark_arrow.wav", "sfx_wc_dark_arrow.wav", None),
    (WC_ASSETS, "sfx_banshee_wail.wav", "sfx_wc_banshee_wail.wav", None),
]


def copy_sprite_pair(src_dir: Path, src_stem: str, dst_stem: str) -> tuple[Path, Path, dict[str, Any]]:
    src_png = src_dir / f"{src_stem}.png"
    src_json = src_dir / f"{src_stem}.json"
    if not src_png.is_file() or not src_json.is_file():
        raise FileNotFoundError(f"Missing sprite pair: {src_png} / {src_json}")

    dst_png = OUT_DIR / f"{dst_stem}.png"
    dst_json = OUT_DIR / f"{dst_stem}.json"
    shutil.copy2(src_png, dst_png)

    with src_json.open("r", encoding="utf-8") as f:
        meta = json.load(f)
    meta["name"] = dst_stem
    with dst_json.open("w", encoding="utf-8", newline="\n") as f:
        json.dump(meta, f, indent=2, ensure_ascii=False)
        f.write("\n")

    return dst_png, dst_json, meta


def compute_foot_anchor_ratio(png_path: Path, meta: dict[str, Any]) -> float:
    fh = int(meta.get("frameHeight", 0) or 0)
    fw = int(meta.get("frameWidth", 0) or 0)
    if fh > 0 and "anchorY" in meta:
        val = float(meta["anchorY"]) / float(fh)
        return round(max(0.5, min(1.0, val)), 4)

    if fw > 0 and fh > 0:
        with Image.open(png_path) as raw:
            img = raw.convert("RGBA")
            frame0 = img.crop((0, 0, min(fw, img.width), min(fh, img.height)))
            bbox = frame0.getbbox()
            if bbox is not None:
                return round(max(0.5, min(1.0, bbox[3] / float(fh))), 4)

    return 0.92


def generate_app_ico(goku_png: Path, goku_meta: dict[str, Any], out_ico: Path) -> None:
    fw = int(goku_meta["frameWidth"])
    fh = int(goku_meta["frameHeight"])
    idle_row = 0
    for anim in goku_meta.get("anims", []):
        if anim.get("name") == "idle":
            idle_row = int(anim.get("row", 0))
            break

    with Image.open(goku_png) as raw:
        sheet = raw.convert("RGBA")
        frame0 = sheet.crop((0, idle_row * fh, fw, (idle_row + 1) * fh))

    bbox = frame0.getbbox()
    cropped = frame0.crop(bbox) if bbox is not None else frame0
    cw, ch = cropped.size

    # Center the character cleanly in a square canvas with a slight breathing margin, preserving alpha.
    pad = max(2, int(round(max(cw, ch) * 0.06)))
    side = max(cw, ch) + pad * 2
    square = Image.new("RGBA", (side, side), (0, 0, 0, 0))
    offset_x = (side - cw) // 2
    offset_y = (side - ch) // 2
    square.paste(cropped, (offset_x, offset_y), cropped)

    master = square.resize((256, 256), Image.LANCZOS)
    sizes = [(16, 16), (32, 32), (48, 48), (64, 64), (256, 256)]
    master.save(out_ico, format="ICO", sizes=sizes)

    # Verify ICO header contains all 5 requested icon entries
    data = out_ico.read_bytes()
    if len(data) < 6:
        raise RuntimeError("Generated app.ico is truncated")
    reserved, img_type, count = struct.unpack_from("<HHH", data, 0)
    if reserved != 0 or img_type != 1 or count != len(sizes):
        raise RuntimeError(
            f"Unexpected ICO header: reserved={reserved}, type={img_type}, count={count} (expected {len(sizes)})"
        )


def build_default_vfx_rules() -> dict[str, Any]:
    return {
        "schemaVersion": 1,
        "globalCooldownSec": 1.2,
        "maxConcurrentCinematic": 1,
        "rules": [
            {
                "id": "hotkey_thunder_spear",
                "enabled": True,
                "when": {"type": "hotkey", "keys": "Ctrl+Alt+1"},
                "effect": "aot.thunder_spear",
                "anchor": "cursor",
                "priority": "cinematic",
                "sfx": "sfx_aot_spear.wav",
                "cooldownSec": 1.5,
            },
            {
                "id": "hotkey_kamehameha",
                "enabled": True,
                "when": {"type": "hotkey", "keys": "Ctrl+Alt+2"},
                "effect": "dbz.kamehameha",
                "anchor": "character",
                "priority": "cinematic",
                "sfx": "sfx_dbz_beam.wav",
                "cooldownSec": 2.0,
            },
            {
                "id": "hotkey_levi_slash",
                "enabled": True,
                "when": {"type": "hotkey", "keys": "Ctrl+Alt+3"},
                "effect": "aot.levi_slash_combo",
                "anchor": "character",
                "priority": "cinematic",
                "sfx": "sfx_aot_slash.wav",
                "cooldownSec": 1.5,
            },
            {
                "id": "save_sparkle",
                "enabled": True,
                "when": {"type": "keyChord", "chord": "Ctrl+S"},
                "effect": "core.save_sparkle",
                "anchor": "foregroundWindowTop",
                "priority": "normal",
                "sfx": "sfx_dbz_clash.wav",
                "cooldownSec": 3.0,
            },
            {
                "id": "undo_spam_teleport",
                "enabled": True,
                "when": {"type": "keyChord", "chord": "Ctrl+Z", "count": 5, "withinSec": 2.0},
                "effect": "dbz.instant_transmission",
                "anchor": "character",
                "priority": "normal",
                "sfx": "sfx_dbz_teleport.wav",
                "cooldownSec": 5.0,
            },
            {
                "id": "cpu_high_aura",
                "enabled": True,
                "when": {"type": "system", "alert": "CpuHigh"},
                "effect": "dbz.ki_aura",
                "anchor": "character",
                "priority": "ambient",
                "sfx": "sfx_dbz_aura.wav",
                "cooldownSec": 600.0,
            },
            {
                "id": "ac_connected_lightning",
                "enabled": True,
                "when": {"type": "system", "alert": "AcConnected"},
                "effect": "aot.transform_lightning",
                "anchor": "character",
                "priority": "normal",
                "sfx": "sfx_aot_transform.wav",
                "cooldownSec": 30.0,
            },
            {
                "id": "window_close_steam",
                "enabled": True,
                "when": {"type": "window", "event": "destroyed", "minAreaPx": 200000},
                "effect": "aot.steam_burst",
                "anchor": "window",
                "priority": "ambient",
                "sfx": "sfx_aot_gas.wav",
                "cooldownSec": 20.0,
            },
            {
                "id": "audio_beat_shockwave",
                "enabled": False,
                "when": {"type": "beat", "minStrength": 0.6},
                "effect": "core.shockwave",
                "anchor": "character",
                "priority": "ambient",
                "cooldownSec": 0.4,
            },
        ],
    }


def verify_flat_assets_and_skins(skins_doc: dict[str, Any], vfx_rules: dict[str, Any]) -> None:
    # 1. Verify strictly flat directory (no subdirectories)
    subdirs = [p for p in OUT_DIR.iterdir() if p.is_dir()]
    if subdirs:
        raise RuntimeError(f"Assets directory must be flat; found subdirectories: {subdirs}")

    # 2. Verify defaultSkinId
    skins = skins_doc.get("skins", [])
    skin_ids = [s["id"] for s in skins]
    if skins_doc.get("defaultSkinId") != "dbz_goku_ssj":
        raise RuntimeError("defaultSkinId must be 'dbz_goku_ssj'")
    if "dbz_goku_ssj" not in skin_ids:
        raise RuntimeError("defaultSkinId 'dbz_goku_ssj' not found in skins list")
    if len(skin_ids) != len(set(skin_ids)):
        raise RuntimeError("Duplicate skin IDs detected in skins.json")

    # 3. Verify every referenced file and mapped animation in skins.json
    for skin in skins:
        sid = skin["id"]
        sheet_path = OUT_DIR / skin["sheetAsset"]
        meta_path = OUT_DIR / skin["metaAsset"]
        if not sheet_path.is_file():
            raise RuntimeError(f"Skin '{sid}' missing sheetAsset: {sheet_path}")
        if not meta_path.is_file():
            raise RuntimeError(f"Skin '{sid}' missing metaAsset: {meta_path}")

        with meta_path.open("r", encoding="utf-8") as f:
            meta = json.load(f)
        valid_anims = {a["name"] for a in meta.get("anims", [])}
        if not valid_anims:
            raise RuntimeError(f"Skin '{sid}' has no animations in {meta_path}")

        intent_map = skin.get("intentMap", {})
        for intent in LOGICAL_INTENTS:
            if intent not in intent_map:
                raise RuntimeError(f"Skin '{sid}' missing logical intent '{intent}' in intentMap")
            target_anim = intent_map[intent]
            if target_anim not in valid_anims:
                raise RuntimeError(
                    f"Skin '{sid}' maps intent '{intent}' -> '{target_anim}', "
                    f"which does not exist in {meta_path.name} (available: {sorted(valid_anims)})"
                )

    # 4. Verify optional SFX references in vfx_rules.default.json exist
    for rule in vfx_rules.get("rules", []):
        sfx = rule.get("sfx")
        if sfx and not (OUT_DIR / sfx).is_file():
            raise RuntimeError(f"VFX rule '{rule['id']}' references missing SFX asset: {sfx}")

    # 5. Verify app.ico exists
    if not (OUT_DIR / "app.ico").is_file():
        raise RuntimeError("Missing generated app.ico")


def main() -> int:
    OUT_DIR.mkdir(parents=True, exist_ok=True)

    # Clean existing files in OUT_DIR so stale assets don't linger
    for existing in list(OUT_DIR.iterdir()):
        if existing.is_dir():
            shutil.rmtree(existing)
        else:
            existing.unlink()

    skins_entries: list[dict[str, Any]] = []
    goku_ssj_png: Path | None = None
    goku_ssj_meta: dict[str, Any] | None = None

    # 1. Copy character sprites and build skins.json metadata
    for spec in SKIN_SPECS:
        src_dir: Path = spec["sourceDir"]
        src_stem: str = spec["sourceStem"]
        skin_id: str = spec["id"]
        if not (src_dir / f"{src_stem}.png").is_file() or not (src_dir / f"{src_stem}.json").is_file():
            if spec["required"]:
                raise FileNotFoundError(f"Required skin sprite missing: {src_dir / src_stem}")
            print(f"[skip] optional skin not present: {skin_id}")
            continue

        dst_png, dst_json, meta = copy_sprite_pair(src_dir, src_stem, skin_id)
        foot_anchor_ratio = compute_foot_anchor_ratio(dst_png, meta)

        if skin_id == "dbz_goku_ssj":
            goku_ssj_png = dst_png
            goku_ssj_meta = meta

        skins_entries.append(
            {
                "id": skin_id,
                "displayName": spec["displayName"],
                "series": spec["series"],
                "sheetAsset": dst_png.name,
                "metaAsset": dst_json.name,
                "accentArgb": spec["accentArgb"],
                "travelStyle": spec["travelStyle"],
                "defaultScale": spec["defaultScale"],
                "footAnchorRatio": foot_anchor_ratio,
                "intentMap": spec["intentMap"],
            }
        )

    # 2. Copy optional VFX sprite sheets flat
    copied_vfx = 0
    for src_dir, src_stem, dst_stem in VFX_SHEETS:
        if (src_dir / f"{src_stem}.png").is_file() and (src_dir / f"{src_stem}.json").is_file():
            copy_sprite_pair(src_dir, src_stem, dst_stem)
            copied_vfx += 1

    # 3. Copy key SFX / compact BGM WAVs flat
    copied_wav = 0
    for src_dir, src_name, dst_name, max_bytes in AUDIO_FILES:
        src_file = src_dir / src_name
        if not src_file.is_file():
            continue
        size = src_file.stat().st_size
        if max_bytes is not None and size > max_bytes:
            print(f"[skip] {src_name} ({size / (1024 * 1024):.2f} MB) exceeds limit")
            continue
        shutil.copy2(src_file, OUT_DIR / dst_name)
        copied_wav += 1

    # 4. Generate app.ico from dbz_goku_ssj idle frame 0
    if goku_ssj_png is None or goku_ssj_meta is None:
        raise RuntimeError("dbz_goku_ssj was not copied; cannot generate app.ico")
    generate_app_ico(goku_ssj_png, goku_ssj_meta, OUT_DIR / "app.ico")

    # 5. Write skins.json
    skins_doc = {
        "defaultSkinId": "dbz_goku_ssj",
        "skins": skins_entries,
    }
    skins_path = OUT_DIR / "skins.json"
    with skins_path.open("w", encoding="utf-8", newline="\n") as f:
        json.dump(skins_doc, f, indent=2, ensure_ascii=False)
        f.write("\n")

    # 6. Write vfx_rules.default.json
    vfx_rules = build_default_vfx_rules()
    vfx_rules_path = OUT_DIR / "vfx_rules.default.json"
    with vfx_rules_path.open("w", encoding="utf-8", newline="\n") as f:
        json.dump(vfx_rules, f, indent=2, ensure_ascii=False)
        f.write("\n")

    # 7. Verify everything
    verify_flat_assets_and_skins(skins_doc, vfx_rules)

    all_files = sorted(p for p in OUT_DIR.iterdir() if p.is_file())
    total_bytes = sum(p.stat().st_size for p in all_files)
    total_mb = total_bytes / (1024 * 1024)
    print(
        f"[ok] Packed {len(all_files)} flat files into {OUT_DIR.relative_to(REPO_ROOT)} "
        f"({total_mb:.2f} MB total): {len(skins_entries)} skins, {copied_vfx} VFX sheets, {copied_wav} WAVs, app.ico, skins.json, vfx_rules.default.json."
    )
    return 0


if __name__ == "__main__":
    sys.exit(main())
