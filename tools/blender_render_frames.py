"""
Blender에서 애니메이션 한 동작을 투명 배경 PNG 프레임으로 렌더합니다. (Blender 4.x, 헤드리스)

예:
  blender -b knight.blend -P blender_render_frames.py -- \
      --object Armature --action climb --frames 4 --size 64 64 --out frames/knight/climb

  - 장면에 정사영(Orthographic) 측면 카메라가 있어야 합니다. 모든 동작을 같은 카메라로 렌더해야
    프레임마다 캐릭터 크기와 발 위치가 같아집니다.
  - --object/--action 을 주면 그 오브젝트(보통 Armature)에 동작을 걸고, 동작 길이에서 --frames 장을 고르게 뽑습니다.
  - 픽셀 아트 느낌이 필요하면 --size 를 2~4배로 렌더한 뒤 pack_spritesheet.py 에서 줄이는 편이 깔끔해요.
"""
import argparse
import os
import sys

import bpy


def parse_args():
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    p = argparse.ArgumentParser()
    p.add_argument("--object", help="동작을 걸 오브젝트 이름 (예: Armature)")
    p.add_argument("--action", help="Blender Action 이름 (예: climb)")
    p.add_argument("--frames", type=int, required=True, help="뽑을 프레임 수")
    p.add_argument("--size", type=int, nargs=2, required=True, metavar=("W", "H"))
    p.add_argument("--out", required=True, help="PNG를 저장할 폴더")
    p.add_argument("--loop", action="store_true", help="반복 동작이면 마지막 프레임(=첫 프레임)을 빼고 뽑기")
    return p.parse_args(argv)


def main():
    args = parse_args()
    scene = bpy.context.scene

    if scene.camera is None:
        raise SystemExit("장면에 카메라가 없어요. 정사영 측면 카메라를 하나 두고 다시 실행해 주세요.")

    start, end = scene.frame_start, scene.frame_end
    if args.object and args.action:
        obj = bpy.data.objects[args.object]
        action = bpy.data.actions[args.action]
        if obj.animation_data is None:
            obj.animation_data_create()
        obj.animation_data.action = action
        start, end = (int(round(v)) for v in action.frame_range)

    r = scene.render
    r.resolution_x, r.resolution_y = args.size
    r.resolution_percentage = 100
    r.film_transparent = True
    r.image_settings.file_format = "PNG"
    r.image_settings.color_mode = "RGBA"

    os.makedirs(args.out, exist_ok=True)
    span = end - start
    steps = args.frames if args.loop else max(1, args.frames - 1)
    for i in range(args.frames):
        frame = start + span * i / steps
        scene.frame_set(int(frame), subframe=frame - int(frame))
        r.filepath = os.path.join(os.path.abspath(args.out), f"{i:03d}.png")
        bpy.ops.render.render(write_still=True)
    print(f"{args.frames}장 저장: {args.out}")


main()
