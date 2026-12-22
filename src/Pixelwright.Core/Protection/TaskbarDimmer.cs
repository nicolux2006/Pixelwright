namespace Pixelwright.Core.Protection;

/// <summary>The taskbar is dark while nobody needs it: neither the pointer nor the Start menu is near.</summary>
public sealed class TaskbarDimmer
{
    TimeSpan _lastUse;

    public bool Dark { get; private set; }

    public void Reset(TimeSpan now) => (_lastUse, Dark) = (now, false);

    /// <returns>True if <see cref="Dark"/> has changed.</returns>
    public bool Update(bool inUse, TimeSpan delay, TimeSpan now)
    {
        if (inUse) _lastUse = now;
        var dark = !inUse && now - _lastUse >= delay;
        if (dark == Dark) return false;
        Dark = dark;
        return true;
    }
}
