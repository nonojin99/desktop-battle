using System;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace TitanDesktopBattle.Engine
{
    /// <summary>
    /// 외부 PNG 및 내장 리소스가 모두 없을 때 사용하는 경량 임시 스프라이트 생성기.
    /// </summary>
    public static class PlaceholderArt
    {
        public static BitmapSource Build(SheetDef def)
        {
            int fw = def.FrameWidth, fh = def.FrameHeight;
            int cols = def.Anims.Max(a => a.Frames);
            int rows = def.Anims.Max(a => a.Row) + 1;

            var visual = new DrawingVisual();
            using (DrawingContext dc = visual.RenderOpen())
            {
                foreach (var anim in def.Anims)
                {
                    for (int f = 0; f < anim.Frames; f++)
                    {
                        dc.PushTransform(new TranslateTransform(f * fw, anim.Row * fh));
                        dc.PushClip(new RectangleGeometry(new Rect(0, 0, fw, fh)));
                        DrawFrame(dc, def, anim, f);
                        dc.Pop();
                        dc.Pop();
                    }
                }
            }

            var bitmap = new RenderTargetBitmap(cols * fw, rows * fh, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            bitmap.Freeze();
            return bitmap;
        }

        private static void DrawFrame(DrawingContext dc, SheetDef def, AnimDef anim, int f)
        {
            int n = Math.Max(1, anim.Frames);
            double t = n > 1 ? (double)f / (n - 1) : 0;
            double fw = def.FrameWidth, fh = def.FrameHeight;

            if (def.Name == "titan")
            {
                double op = anim.Name == "dissolve" ? Math.Max(0.15, 1 - t * 0.85) : 1.0;
                double yShift = anim.Name is "collapse" or "dissolve" ? 40 : Math.Sin(t * Math.PI * 2) * 4;
                dc.PushOpacity(op);
                dc.DrawRoundedRectangle(Solid("#B84A39"), MakePen("#2B1614", 3), new Rect(fw * 0.3, fh * 0.25 + yShift, fw * 0.4, fh * 0.65 - yShift * 0.5), 24, 24);
                dc.DrawEllipse(Solid("#E5C7AE"), MakePen("#2B1614", 3), new Point(fw * 0.44, fh * 0.2 + yShift), 26, 28);
                dc.Pop();
            }
            else if (def.Name.StartsWith("scout"))
            {
                dc.DrawRoundedRectangle(Solid("#2D5A3C"), MakePen("#16231B", 2), new Rect(fw * 0.34, fh * 0.32, fw * 0.32, fh * 0.45), 10, 10);
                dc.DrawEllipse(Solid("#F3D7BE"), MakePen("#16231B", 2), new Point(fw * 0.5, fh * 0.25), 14, 14);
                dc.DrawLine(MakePen("#E2EBF2", 3), new Point(fw * 0.58, fh * 0.5), new Point(fw * 0.88, fh * 0.38));
            }
            else if (def.Name == "steam")
            {
                dc.PushOpacity(Math.Max(0.1, 1 - t * 0.85));
                dc.DrawEllipse(Solid("#EEF3F8"), null, new Point(fw * 0.5, fh * 0.5), fw * (0.18 + t * 0.25), fh * (0.18 + t * 0.25));
                dc.Pop();
            }
            else if (def.Name == "slash")
            {
                dc.PushOpacity(Math.Max(0.1, 1 - t * 0.7));
                dc.DrawEllipse(null, MakePen("#F4FBFF", 8), new Point(fw * 0.5, fh * 0.5), fw * 0.34, fh * 0.34);
                dc.Pop();
            }
            else
            {
                dc.PushOpacity(Math.Max(0.1, 1 - t * 0.8));
                dc.DrawEllipse(Solid("#FFF3B0"), null, new Point(fw * 0.5, fh * 0.5), fw * (0.15 + t * 0.2), fh * (0.15 + t * 0.2));
                dc.Pop();
            }
        }

        private static SolidColorBrush Solid(string hex)
        {
            var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            b.Freeze();
            return b;
        }

        private static Pen MakePen(string hex, double thickness)
        {
            var p = new Pen(Solid(hex), thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            p.Freeze();
            return p;
        }
    }
}
