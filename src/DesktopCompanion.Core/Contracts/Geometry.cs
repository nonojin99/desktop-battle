namespace DesktopCompanion.Core.Contracts;

/// <summary>
/// A 2D point or vector in canonical virtual-desktop physical pixels (ScreenPx).
/// Negative coordinates are valid on secondary monitors positioned left of or above the primary monitor.
/// </summary>
public readonly record struct PxPoint(double X, double Y)
{
    public static PxPoint Zero => new(0.0, 0.0);

    public double LengthSquared => (X * X) + (Y * Y);

    public double Length => Math.Sqrt(LengthSquared);

    public double DistanceTo(PxPoint other)
    {
        double dx = other.X - X;
        double dy = other.Y - Y;
        return Math.Sqrt((dx * dx) + (dy * dy));
    }

    public PxPoint Normalized()
    {
        double len = Length;
        return len > 1e-9 ? new PxPoint(X / len, Y / len) : Zero;
    }

    public static PxPoint Lerp(PxPoint a, PxPoint b, double t) =>
        new(a.X + ((b.X - a.X) * t), a.Y + ((b.Y - a.Y) * t));

    public static PxPoint operator +(PxPoint a, PxPoint b) => new(a.X + b.X, a.Y + b.Y);
    public static PxPoint operator -(PxPoint a, PxPoint b) => new(a.X - b.X, a.Y - b.Y);
    public static PxPoint operator -(PxPoint a) => new(-a.X, -a.Y);
    public static PxPoint operator *(PxPoint a, double scalar) => new(a.X * scalar, a.Y * scalar);
    public static PxPoint operator *(double scalar, PxPoint a) => new(a.X * scalar, a.Y * scalar);
    public static PxPoint operator /(PxPoint a, double scalar) => new(a.X / scalar, a.Y / scalar);
}

/// <summary>
/// An axis-aligned rectangle in canonical virtual-desktop physical pixels (ScreenPx).
/// </summary>
public readonly record struct PxRect(double Left, double Top, double Right, double Bottom)
{
    public static PxRect Empty => new(0.0, 0.0, 0.0, 0.0);

    public double X => Left;
    public double Y => Top;
    public double Width => Math.Max(0.0, Right - Left);
    public double Height => Math.Max(0.0, Bottom - Top);
    public bool IsEmpty => Right <= Left || Bottom <= Top;
    public double Area => Width * Height;

    public PxPoint TopLeft => new(Left, Top);
    public PxPoint BottomRight => new(Right, Bottom);
    public PxPoint Center => new((Left + Right) * 0.5, (Top + Bottom) * 0.5);

    public static PxRect FromXYWH(double x, double y, double width, double height) =>
        new(x, y, x + width, y + height);

    public static PxRect FromLTRB(double left, double top, double right, double bottom) =>
        new(left, top, right, bottom);

    public bool Contains(PxPoint point) =>
        !IsEmpty &&
        point.X >= Left && point.X <= Right &&
        point.Y >= Top && point.Y <= Bottom;

    public bool Intersects(PxRect other) =>
        !IsEmpty && !other.IsEmpty &&
        Left < other.Right && Right > other.Left &&
        Top < other.Bottom && Bottom > other.Top;

    public PxRect Intersect(PxRect other)
    {
        double l = Math.Max(Left, other.Left);
        double t = Math.Max(Top, other.Top);
        double r = Math.Min(Right, other.Right);
        double b = Math.Min(Bottom, other.Bottom);
        return r > l && b > t ? new PxRect(l, t, r, b) : Empty;
    }

    public PxRect Inflate(double dx, double dy) =>
        new(Left - dx, Top - dy, Right + dx, Bottom + dy);
}

/// <summary>
/// A horizontal walkable ledge or surface segment in ScreenPx coordinates.
/// </summary>
public readonly record struct PxSegment(
    double Y,
    double X0,
    double X1,
    nint Hwnd = 0,
    bool IsTaskbar = false,
    bool IsVisibleEdge = true)
{
    public double Length => Math.Max(0.0, X1 - X0);
    public double MidX => (X0 + X1) * 0.5;
    public double Left => X0;
    public double Right => X1;

    public bool ContainsX(double x, double margin = 0.0) =>
        x >= X0 - margin && x <= X1 + margin;
}

/// <summary>
/// Physical monitor metadata in ScreenPx with Per-Monitor v2 DPI scaling.
/// </summary>
public sealed record MonitorInfo(
    nint Handle,
    string DeviceName,
    PxRect BoundsPx,
    PxRect WorkAreaPx,
    int Dpi,
    double Scale,
    bool IsPrimary)
{
    public static MonitorInfo Create(
        nint handle,
        string deviceName,
        PxRect boundsPx,
        PxRect workAreaPx,
        int dpi = 96,
        bool isPrimary = false)
    {
        int clampedDpi = Math.Max(48, dpi);
        return new MonitorInfo(handle, deviceName, boundsPx, workAreaPx, clampedDpi, clampedDpi / 96.0, isPrimary);
    }

    public bool Contains(PxPoint pointPx) => BoundsPx.Contains(pointPx);

    public PxPoint ToLocalDip(PxPoint pointPx)
    {
        double s = Scale > 0.0 ? Scale : 1.0;
        return new PxPoint((pointPx.X - BoundsPx.Left) / s, (pointPx.Y - BoundsPx.Top) / s);
    }

    public PxPoint FromLocalDip(PxPoint localDip)
    {
        double s = Scale > 0.0 ? Scale : 1.0;
        return new PxPoint(BoundsPx.Left + (localDip.X * s), BoundsPx.Top + (localDip.Y * s));
    }
}
