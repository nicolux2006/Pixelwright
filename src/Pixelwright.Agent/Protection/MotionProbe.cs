using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using Pixelwright.Core;
using Pixelwright.Core.Protection;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Direct3D;
using Windows.Win32.Graphics.Direct3D11;
using Windows.Win32.Graphics.Dxgi;
using Windows.Win32.Graphics.Dxgi.Common;

namespace Pixelwright.Agent.Protection;

/// <summary>
/// Looks at the protected displays for three seconds. Runs in a short-lived second process
/// (--probe), so the agent never loads Direct3D. Only coarse brightness samples exist in memory;
/// nothing is stored or sent anywhere.
/// </summary>
static unsafe class MotionProbe
{
    const int Failed = 10, Intervals = 6, IntervalMs = 500, Threshold = 6, MaxSeconds = 12;
    const int WaitTimeout = unchecked((int)0x887A0027);

    public static string Area(Rectangle r) => $"{r.X},{r.Y},{r.Width},{r.Height}";
    public static Rectangle ParseArea(string text) => text.Split(',').Select(int.Parse).ToArray() is [var x, var y, var w, var h] ? new(x, y, w, h) : throw new FormatException(text);

    /// <summary>Starts the second process; the answer comes on another thread. A failure counts as a still picture.</summary>
    public static Process? Start(int brightness, IEnumerable<Rectangle> areas, Action<Motion> done)
    {
        var process = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, ["--probe", brightness.ToString(), .. areas.Select(Area)]) { UseShellExecute = false });
        if (process is null) return null;
        process.EnableRaisingEvents = true;
        process.Exited += (_, _) =>
        {
            var code = Failed;
            // Ended on purpose or already gone: the answer is ignored anyway.
            try { code = process.ExitCode; } catch (InvalidOperationException) { }
            process.Dispose();
            if (code is >= Failed) Log.Write($"looking at the picture failed: {code}");
            done(code is 1 or 2 ? (Motion)code : Motion.None);
        };
        return process;
    }

    public static int Run(int brightness, string[] areas)
    {
        new Thread(() => { Thread.Sleep(MaxSeconds * 1000); Environment.Exit(Failed + 1); }) { IsBackground = true }.Start();
        var wanted = areas.Select(ParseArea).ToHashSet();
        var outputs = new List<Output>();
        try
        {
            Collect(wanted, outputs);
            if (outputs.Count == 0) return Failed;
            foreach (var o in outputs) o.Sample(first: true, 1000);
            for (var i = 0; i < Intervals; i++)
            {
                Thread.Sleep(IntervalMs);
                foreach (var o in outputs) o.Sample(first: false, 0);
            }
            var threshold = outputs.Max(o => o.Result);
            return (int)threshold;
        }
        catch (COMException e) { Log.Write($"looking at the picture: {e.HResult:x8}"); return Failed; }

        void Collect(HashSet<Rectangle> wanted, List<Output> outputs)
        {
            var threshold = Math.Max(2, Threshold * brightness / 100);
            IDXGIFactory1* factory;
            var id = IDXGIFactory1.IID_Guid;
            PInvoke.CreateDXGIFactory1(&id, (void**)&factory).ThrowOnFailure();
            IDXGIAdapter1* adapter;
            for (uint a = 0; factory->EnumAdapters1(a, &adapter).Succeeded; a++)
            {
                IDXGIOutput* output;
                for (uint o = 0; adapter->EnumOutputs(o, &output).Succeeded; o++)
                {
                    DXGI_OUTPUT_DESC description;
                    output->GetDesc(&description);
                    if (wanted.Contains((Rectangle)description.DesktopCoordinates)) outputs.Add(new Output((IDXGIAdapter*)adapter, output, threshold));
                }
            }
        }
    }

    /// <summary>COM objects are not released, the process ends anyway.</summary>
    sealed class Output
    {
        readonly ID3D11DeviceContext* _context;
        readonly IDXGIOutputDuplication* _duplication;
        readonly ID3D11Texture2D* _copy;
        readonly int _width, _height, _threshold;
        readonly MotionAnalyzer _analyzer;
        bool _copied;
        byte[] _metadata = new byte[4096];
        /// <summary>Only for the diagnosis of test copies.</summary>
        byte[]? _previous;

        public Motion Result => _analyzer.Result;

        public Output(IDXGIAdapter* adapter, IDXGIOutput* output, int threshold)
        {
            ID3D11Device* device;
            ID3D11DeviceContext* context;
            PInvoke.D3D11CreateDevice(adapter, D3D_DRIVER_TYPE.D3D_DRIVER_TYPE_UNKNOWN, HMODULE.Null, 0, null, 0, PInvoke.D3D11_SDK_VERSION, &device, null, &context).ThrowOnFailure();
            IDXGIOutput1* output1;
            var id = IDXGIOutput1.IID_Guid;
            output->QueryInterface(&id, (void**)&output1).ThrowOnFailure();
            IDXGIOutputDuplication* duplication;
            output1->DuplicateOutput((Windows.Win32.System.Com.IUnknown*)device, &duplication).ThrowOnFailure();
            DXGI_OUTDUPL_DESC d;
            duplication->GetDesc(&d);
            (_width, _height, _threshold) = ((int)d.ModeDesc.Width, (int)d.ModeDesc.Height, threshold);
            var description = new D3D11_TEXTURE2D_DESC
            {
                Width = d.ModeDesc.Width, Height = d.ModeDesc.Height, MipLevels = 1, ArraySize = 1, Format = DXGI_FORMAT.DXGI_FORMAT_B8G8R8A8_UNORM,
                SampleDesc = new() { Count = 1 }, Usage = D3D11_USAGE.D3D11_USAGE_STAGING, CPUAccessFlags = D3D11_CPU_ACCESS_FLAG.D3D11_CPU_ACCESS_READ,
            };
            ID3D11Texture2D* copy;
            device->CreateTexture2D(&description, null, &copy).ThrowOnFailure();
            _context = context;
            _duplication = duplication;
            _copy = copy;
            _analyzer = new(_width / MotionAnalyzer.Step, _height / MotionAnalyzer.Step);
        }

        public void Sample(bool first, uint timeout)
        {
            DXGI_OUTDUPL_FRAME_INFO info;
            IDXGIResource* resource;
            var result = _duplication->AcquireNextFrame(timeout, &info, &resource);
            if (result.Value == WaitTimeout) { if (!first) _analyzer.Add(null, _threshold); return; }
            result.ThrowOnFailure();
            // No present time: only the mouse pointer moved.
            // The very first picture can still be empty; then the next one is the first to compare with.
            var changed = info.LastPresentTime != 0 && info.AccumulatedFrames > 0;
            if (changed)
            {
                ID3D11Texture2D* frame;
                var id = ID3D11Texture2D.IID_Guid;
                resource->QueryInterface(&id, (void**)&frame).ThrowOnFailure();
                if (!_copied || Changed(info) is not { } area) _context->CopyResource((ID3D11Resource*)_copy, (ID3D11Resource*)frame);
                else if (!area.IsEmpty)
                {
                    var box = new D3D11_BOX { left = (uint)area.Left, top = (uint)area.Top, right = (uint)area.Right, bottom = (uint)area.Bottom, back = 1 };
                    _context->CopySubresourceRegion((ID3D11Resource*)_copy, 0, box.left, box.top, 0, (ID3D11Resource*)frame, 0, &box);
                }
                frame->Release();
                _copied = true;
            }
            resource->Release();
            _duplication->ReleaseFrame();
            var samples = changed ? Read() : null;
            if (InstanceName.DataFolder is not null) Log.Write($"probe: frames {info.AccumulatedFrames}, present {info.LastPresentTime != 0}, metadata {info.TotalMetadataBufferSize}, samples changed {(samples is null || _previous is null ? 0 : samples.Zip(_previous).Count(v => Math.Abs(v.First - v.Second) >= _threshold))}");
            _previous = samples ?? _previous;
            _analyzer.Add(samples, _threshold);
        }

        /// <summary>Smallest area around everything that changed, or null if unknown.</summary>
        Rectangle? Changed(in DXGI_OUTDUPL_FRAME_INFO info)
        {
            if (info.TotalMetadataBufferSize == 0) return null;
            if (_metadata.Length < info.TotalMetadataBufferSize) _metadata = new byte[info.TotalMetadataBufferSize];
            Rectangle? all = null;
            uint size;
            fixed (byte* buffer = _metadata)
            {
                if (_duplication->GetFrameMoveRects((uint)_metadata.Length, (DXGI_OUTDUPL_MOVE_RECT*)buffer, &size).Failed) return null;
                for (var i = 0; i < size / sizeof(DXGI_OUTDUPL_MOVE_RECT); i++) Include(((DXGI_OUTDUPL_MOVE_RECT*)buffer)[i].DestinationRect);
                if (_duplication->GetFrameDirtyRects((uint)_metadata.Length, (RECT*)buffer, &size).Failed) return null;
                for (var i = 0; i < size / sizeof(RECT); i++) Include(((RECT*)buffer)[i]);
            }
            return Rectangle.Intersect(all ?? Rectangle.Empty, new(0, 0, _width, _height));

            void Include(Rectangle r) => all = all is { } a ? Rectangle.Union(a, r) : r;
        }

        byte[] Read()
        {
            const int step = MotionAnalyzer.Step;
            int columns = _width / step, rows = _height / step;
            var samples = new byte[columns * rows];
            D3D11_MAPPED_SUBRESOURCE map;
            _context->Map((ID3D11Resource*)_copy, 0, D3D11_MAP.D3D11_MAP_READ, 0, &map).ThrowOnFailure();
            for (var y = 0; y < rows; y++)
            {
                var line = (byte*)map.pData + (long)y * step * map.RowPitch;
                for (var x = 0; x < columns; x++)
                {
                    var pixel = line + x * step * 4;
                    samples[y * columns + x] = (byte)((pixel[0] + 2 * pixel[1] + pixel[2]) / 4);
                }
            }
            _context->Unmap((ID3D11Resource*)_copy, 0);
            return samples;
        }
    }
}

/// <summary>Checks whether areas of the screen are really black (--inspect). Used for the endurance test.</summary>
static unsafe class ScreenInspector
{
    public static int Run(string[] areas)
    {
        long lit = 0, all = 0;
        foreach (var area in areas.Select(MotionProbe.ParseArea))
        {
            var pixels = Capture(area);
            all += pixels.Length;
            foreach (var p in pixels) if ((p & 0xFFFFFF) != 0) lit++;
        }
        Log.Write($"screen check: {lit} of {all} pixels are not black");
        return lit == 0 ? 0 : 1;
    }

    static uint[] Capture(Rectangle area)
    {
        var pixels = new uint[area.Width * area.Height];
        var screen = PInvoke.GetDC(HWND.Null);
        var memory = PInvoke.CreateCompatibleDC(screen);
        var info = new Windows.Win32.Graphics.Gdi.BITMAPINFO();
        info.bmiHeader = new() { biSize = (uint)sizeof(Windows.Win32.Graphics.Gdi.BITMAPINFOHEADER), biWidth = area.Width, biHeight = -area.Height, biPlanes = 1, biBitCount = 32 };
        void* bits;
        var bitmap = PInvoke.CreateDIBSection(screen, &info, Windows.Win32.Graphics.Gdi.DIB_USAGE.DIB_RGB_COLORS, &bits, HANDLE.Null, 0);
        var old = PInvoke.SelectObject(memory, (Windows.Win32.Graphics.Gdi.HGDIOBJ)bitmap.Value);
        PInvoke.BitBlt(memory, 0, 0, area.Width, area.Height, screen, area.X, area.Y, Windows.Win32.Graphics.Gdi.ROP_CODE.SRCCOPY);
        new Span<uint>(bits, pixels.Length).CopyTo(pixels);
        PInvoke.SelectObject(memory, old);
        PInvoke.DeleteObject((Windows.Win32.Graphics.Gdi.HGDIOBJ)bitmap.Value);
        PInvoke.DeleteDC(memory);
        PInvoke.ReleaseDC(HWND.Null, screen);
        return pixels;
    }
}
