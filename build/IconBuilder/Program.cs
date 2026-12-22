// Renders the SVG sources in assets/ to icon files.
// IconBuilder ico <out.ico> <size>=<svg> ...      one image per size
// IconBuilder png <out.png> <size> <svg>
// IconBuilder sheet <out.png> <svg> ...           preview on light and dark, small sizes enlarged
using SkiaSharp;
using Svg.Skia;

switch (args)
{
    case ["ico", var output, .. var images]:
        WriteIco(output, [.. images.Select(i => i.Split('=')).Select(p => (Size: int.Parse(p[0]), Png: Encode(Render(p[1], int.Parse(p[0])))))]);
        return 0;
    case ["png", var output, var size, var svg]:
        File.WriteAllBytes(output, Encode(Render(svg, int.Parse(size))));
        return 0;
    case ["sheet", var output, .. var svgs]:
        File.WriteAllBytes(output, Encode(Sheet(svgs)));
        return 0;
    default:
        Console.Error.WriteLine("usage: ico|png|sheet");
        return 2;
}

static SKBitmap Render(string path, int size)
{
    using var svg = new SKSvg();
    var picture = svg.Load(path) ?? throw new InvalidDataException(path);
    var bitmap = new SKBitmap(new SKImageInfo(size, size, SKColorType.Bgra8888, SKAlphaType.Premul));
    using var canvas = new SKCanvas(bitmap);
    canvas.Clear(SKColors.Transparent);
    canvas.Scale(size / picture.CullRect.Width);
    canvas.DrawPicture(picture);
    return bitmap;
}

static byte[] Encode(SKBitmap bitmap)
{
    using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
    return data.ToArray();
}

static void WriteIco(string path, (int Size, byte[] Png)[] images)
{
    using var writer = new BinaryWriter(File.Create(path));
    writer.Write((ushort)0);
    writer.Write((ushort)1);
    writer.Write((ushort)images.Length);
    var offset = 6 + 16 * images.Length;
    foreach (var (size, png) in images)
    {
        writer.Write((byte)(size == 256 ? 0 : size));
        writer.Write((byte)(size == 256 ? 0 : size));
        writer.Write((ushort)0);
        writer.Write((ushort)1);
        writer.Write((ushort)32);
        writer.Write(png.Length);
        writer.Write(offset);
        offset += png.Length;
    }
    foreach (var (_, png) in images) writer.Write(png);
}

static SKBitmap Sheet(string[] svgs)
{
    int[] sizes = [16, 20, 24, 32, 48];
    var Nearest = new SKSamplingOptions(SKFilterMode.Nearest);
    const int Zoom = 5, Cell = 250, Row = 260;
    var sheet = new SKBitmap(Cell * (sizes.Length + 1), Row * svgs.Length * 2);
    using var canvas = new SKCanvas(sheet);
    for (var s = 0; s < svgs.Length; s++)
        for (var dark = 0; dark < 2; dark++)
        {
            var y = (s * 2 + dark) * Row;
            canvas.DrawRect(0, y, sheet.Width, Row, new SKPaint { Color = dark == 1 ? new SKColor(0x20, 0x20, 0x20) : new SKColor(0xF3, 0xF3, 0xF3) });
            for (var i = 0; i < sizes.Length; i++)
            {
                using var image = Render(svgs[s], sizes[i]);
                canvas.DrawBitmap(image, SKRect.Create(i * Cell + 5, y + 5, Math.Min(sizes[i] * Zoom, 240), Math.Min(sizes[i] * Zoom, 240)), Nearest, null);
                if (sizes[i] < 48) canvas.DrawBitmap(image, i * Cell + 200, y + 200, Nearest, null);
            }
            using var large = Render(svgs[s], 230);
            canvas.DrawBitmap(large, sizes.Length * Cell + 10, y + 15, Nearest, null);
        }
    return sheet;
}
