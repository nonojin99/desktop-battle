"""
동작별 PNG 프레임 폴더들을 CloudWhaleBattle용 스프라이트시트(.png)와 배치 정보(.json)로 묶습니다.
한 동작 = 한 행, 왼쪽부터 프레임 순서. 결과를 CloudWhaleBattle/Assets 에 넣으면 임시 그림 대신 쓰입니다.

예:
  python pack_spritesheet.py --name knight --frame 64 64 --out ../CloudWhaleBattle/Assets \
      --anim idle=frames/knight/idle:5:loop \
      --anim launch=frames/knight/launch:10:once \
      --anim swing=frames/knight/swing:8:loop \
      --anim climb=frames/knight/climb:8:loop \
      --anim pry=frames/knight/pry:10:loop \
      --anim fall=frames/knight/fall:10:loop \
      --anim cheer=frames/knight/cheer:6:loop

  --anim 형식: 이름=폴더:fps:loop|once
  프레임 크기가 다르면 비율을 지켜 줄인 뒤 아래쪽 가운데(발끝 기준)에 맞춥니다.
"""
import argparse
import json
import os

from PIL import Image


def parse_anim(text):
    name, rest = text.split("=", 1)
    folder, fps, mode = rest.rsplit(":", 2)
    if mode not in ("loop", "once"):
        raise SystemExit(f"--anim '{text}': 마지막 값은 loop 또는 once 여야 해요.")
    return name, folder, float(fps), mode == "loop"


def load_frames(folder, fw, fh):
    files = sorted(f for f in os.listdir(folder) if f.lower().endswith(".png"))
    if not files:
        raise SystemExit(f"{folder} 에 PNG가 없어요.")
    frames = []
    for f in files:
        img = Image.open(os.path.join(folder, f)).convert("RGBA")
        if img.size != (fw, fh):
            ratio = min(fw / img.width, fh / img.height)
            img = img.resize((max(1, round(img.width * ratio)), max(1, round(img.height * ratio))), Image.LANCZOS)
            canvas = Image.new("RGBA", (fw, fh), (0, 0, 0, 0))
            canvas.paste(img, ((fw - img.width) // 2, fh - img.height), img)
            img = canvas
        frames.append(img)
    return frames


def main():
    p = argparse.ArgumentParser()
    p.add_argument("--name", required=True, help="시트 이름: whale, knight, scale, puff, spark")
    p.add_argument("--frame", type=int, nargs=2, required=True, metavar=("W", "H"))
    p.add_argument("--anim", action="append", required=True, help="이름=폴더:fps:loop|once (여러 번)")
    p.add_argument("--out", required=True)
    args = p.parse_args()

    fw, fh = args.frame
    anims = [parse_anim(a) for a in args.anim]
    rows = [(name, load_frames(folder, fw, fh), fps, loop) for name, folder, fps, loop in anims]
    cols = max(len(frames) for _, frames, _, _ in rows)

    sheet = Image.new("RGBA", (cols * fw, len(rows) * fh), (0, 0, 0, 0))
    meta = {"name": args.name, "frameWidth": fw, "frameHeight": fh, "anims": []}
    for row, (name, frames, fps, loop) in enumerate(rows):
        for i, frame in enumerate(frames):
            sheet.paste(frame, (i * fw, row * fh))
        meta["anims"].append({"name": name, "row": row, "frames": len(frames), "fps": fps, "loop": loop})

    os.makedirs(args.out, exist_ok=True)
    sheet.save(os.path.join(args.out, f"{args.name}.png"))
    with open(os.path.join(args.out, f"{args.name}.json"), "w", encoding="utf-8") as f:
        json.dump(meta, f, ensure_ascii=False, indent=2)
    print(f"{args.name}.png {sheet.width}x{sheet.height}, 동작 {len(rows)}개 → {args.out}")


if __name__ == "__main__":
    main()
