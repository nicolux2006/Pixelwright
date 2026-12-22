namespace Pixelwright.Core.Protection;

/// <summary>Ignores tiny mouse movements, for example when somebody bumps into the desk.</summary>
public sealed class PointerFilter(int threshold)
{
    static readonly TimeSpan Window = TimeSpan.FromMilliseconds(700);
    int _x, _y;
    TimeSpan _start = TimeSpan.MinValue;

    /// <returns>True if somebody really moves the mouse.</returns>
    public bool Moved(int dx, int dy, TimeSpan now)
    {
        if (_start == TimeSpan.MinValue || now - _start > Window) (_x, _y, _start) = (0, 0, now);
        // Back and forth cancels out, a real movement has a direction.
        _x += dx;
        _y += dy;
        return Math.Abs(_x) + Math.Abs(_y) >= threshold;
    }
}
