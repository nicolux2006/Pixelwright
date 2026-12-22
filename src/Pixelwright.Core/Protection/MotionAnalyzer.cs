namespace Pixelwright.Core.Protection;

/// <summary>
/// Tells video from things like a clock, a progress bar or a blinking cursor. Works on coarse
/// brightness samples taken at regular intervals; they are compared and thrown away.
/// </summary>
public sealed class MotionAnalyzer(int width, int height)
{
    /// <summary>Distance of the samples in pixels, and samples per side of a cell (64 pixels).</summary>
    public const int Step = 8, CellSize = 8;
    /// <summary>Share of samples in a cell that must change.</summary>
    const double StrongShare = 0.25, WeakShare = 0.05;
    /// <summary>Part of the intervals in which a cell must change. A clock changes once a second, video always.</summary>
    const double Persistence = 0.65;
    /// <summary>Cells needed, about 256 x 192 pixels.</summary>
    const int MinCells = 12;

    readonly int _columns = width / CellSize, _rows = height / CellSize;
    readonly int[] _strong = new int[(width / CellSize) * (height / CellSize)], _weak = new int[(width / CellSize) * (height / CellSize)];
    byte[]? _last;
    int _intervals;

    /// <param name="samples">Brightness, row by row, or null if nothing at all changed since the last call.</param>
    /// <param name="threshold">Smallest difference that counts, lower while the picture is dimmed.</param>
    public void Add(byte[]? samples, int threshold)
    {
        if (_last is null) { _last = samples; return; }
        _intervals++;
        if (samples is null) return;
        for (var row = 0; row < _rows; row++)
            for (var column = 0; column < _columns; column++)
            {
                var changed = 0;
                for (var y = 0; y < CellSize; y++)
                {
                    var line = (row * CellSize + y) * width + column * CellSize;
                    for (var x = 0; x < CellSize; x++) if (Math.Abs(samples[line + x] - _last[line + x]) >= threshold) changed++;
                }
                var share = changed / (double)(CellSize * CellSize);
                if (share >= StrongShare) _strong[row * _columns + column]++;
                if (share >= WeakShare) _weak[row * _columns + column]++;
            }
        _last = samples;
    }

    public Motion Result => Covers(_strong) ? Motion.Strong : Covers(_weak) ? Motion.Weak : Motion.None;

    /// <summary>Counts only cells in blocks of 3 x 3 changing cells, so long thin things never add up.</summary>
    bool Covers(int[] counts)
    {
        if (_intervals == 0) return false;
        var needed = Persistence * _intervals;
        var covered = new HashSet<int>();
        for (var row = 0; row + 3 <= _rows; row++)
            for (var column = 0; column + 3 <= _columns; column++)
            {
                var live = 0;
                for (var i = 0; i < 9; i++) if (counts[(row + i / 3) * _columns + column + i % 3] >= needed) live++;
                if (live < 8) continue;
                for (var i = 0; i < 9; i++) covered.Add((row + i / 3) * _columns + column + i % 3);
            }
        return covered.Count >= MinCells;
    }
}
