using System.Drawing;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;
using Windows.Win32;
using Windows.Win32.Devices.Display;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Gdi;

namespace Pixelwright.Agent.Protection;

/// <param name="Id">Model and serial number, so it survives another port or dock.</param>
/// <param name="Source">For example \\.\DISPLAY1; two mirrored displays share it.</param>
sealed record Display(string Id, string Name, bool BuiltIn, string Source, Rectangle Bounds, int Number);

static unsafe class Displays
{
    const int BufferTooSmall = 122;

    /// <summary>Everything that shows a picture right now.</summary>
    public static List<Display> Read()
    {
        var bounds = ReadBounds();
        var result = new List<Display>();
        foreach (var path in ReadPaths())
        {
            var source = new DISPLAYCONFIG_SOURCE_DEVICE_NAME();
            source.header = Header(DISPLAYCONFIG_DEVICE_INFO_TYPE.DISPLAYCONFIG_DEVICE_INFO_GET_SOURCE_NAME, sizeof(DISPLAYCONFIG_SOURCE_DEVICE_NAME), path.sourceInfo.adapterId, path.sourceInfo.id);
            var target = new DISPLAYCONFIG_TARGET_DEVICE_NAME();
            target.header = Header(DISPLAYCONFIG_DEVICE_INFO_TYPE.DISPLAYCONFIG_DEVICE_INFO_GET_TARGET_NAME, sizeof(DISPLAYCONFIG_TARGET_DEVICE_NAME), path.targetInfo.adapterId, path.targetInfo.id);
            if (PInvoke.DisplayConfigGetDeviceInfo(&source.header) != 0 || PInvoke.DisplayConfigGetDeviceInfo(&target.header) != 0) continue;
            var name = source.viewGdiDeviceName.ToString();
            if (!bounds.TryGetValue(name, out var rectangle)) continue;
            var builtIn = target.outputTechnology is DISPLAYCONFIG_VIDEO_OUTPUT_TECHNOLOGY.DISPLAYCONFIG_OUTPUT_TECHNOLOGY_INTERNAL
                or DISPLAYCONFIG_VIDEO_OUTPUT_TECHNOLOGY.DISPLAYCONFIG_OUTPUT_TECHNOLOGY_DISPLAYPORT_EMBEDDED
                or DISPLAYCONFIG_VIDEO_OUTPUT_TECHNOLOGY.DISPLAYCONFIG_OUTPUT_TECHNOLOGY_UDI_EMBEDDED
                or DISPLAYCONFIG_VIDEO_OUTPUT_TECHNOLOGY.DISPLAYCONFIG_OUTPUT_TECHNOLOGY_LVDS;
            var id = Identify(target.monitorDevicePath.ToString(), full: false);
            // Two displays of the same model without a serial number are told apart by their port.
            if (result.Exists(d => d.Id == id)) id = Identify(target.monitorDevicePath.ToString(), full: true);
            result.Add(new(id, target.monitorFriendlyDeviceName.ToString(), builtIn, name, rectangle, result.Count + 1));
        }
        return result;
    }

    static DISPLAYCONFIG_DEVICE_INFO_HEADER Header(DISPLAYCONFIG_DEVICE_INFO_TYPE type, int size, LUID adapter, uint id) => new() { type = type, size = (uint)size, adapterId = adapter, id = id };

    static DISPLAYCONFIG_PATH_INFO[] ReadPaths()
    {
        const QUERY_DISPLAY_CONFIG_FLAGS flags = QUERY_DISPLAY_CONFIG_FLAGS.QDC_ONLY_ACTIVE_PATHS;
        // The configuration can change between the two calls.
        for (var attempt = 0; attempt < 5; attempt++)
        {
            uint paths, modes;
            if (PInvoke.GetDisplayConfigBufferSizes(flags, &paths, &modes) != 0) break;
            var path = new DISPLAYCONFIG_PATH_INFO[paths];
            var mode = new DISPLAYCONFIG_MODE_INFO[modes];
            fixed (DISPLAYCONFIG_PATH_INFO* p = path)
            fixed (DISPLAYCONFIG_MODE_INFO* m = mode)
            {
                var error = (int)PInvoke.QueryDisplayConfig(flags, &paths, p, &modes, m, null);
                if (error == 0) return path[..(int)paths];
                if (error != BufferTooSmall) break;
            }
        }
        return [];
    }

    static Dictionary<string, Rectangle> ReadBounds()
    {
        var result = new Dictionary<string, Rectangle>();
        var handle = GCHandle.Alloc(result);
        PInvoke.EnumDisplayMonitors(HDC.Null, null, &Add, GCHandle.ToIntPtr(handle));
        handle.Free();
        return result;

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
        static BOOL Add(HMONITOR monitor, HDC dc, RECT* area, LPARAM data)
        {
            var info = new MONITORINFOEXW();
            info.monitorInfo.cbSize = (uint)sizeof(MONITORINFOEXW);
            if (PInvoke.GetMonitorInfo(monitor, (MONITORINFO*)&info))
                ((Dictionary<string, Rectangle>)GCHandle.FromIntPtr(data).Target!)[info.szDevice.ToString()] = info.monitorInfo.rcMonitor;
            return true;
        }
    }

    /// <summary>\\?\DISPLAY#SAM7454#4&amp;5e832a1&amp;0&amp;UID41031#{…}: model, then the port.</summary>
    static string Identify(string path, bool full)
    {
        var parts = path.Split('#');
        if (parts.Length < 3) return path;
        var (model, port) = (parts[1], parts[2]);
        using var key = Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Enum\DISPLAY\{model}\{port}\Device Parameters");
        var serial = key?.GetValue("EDID") is byte[] { Length: >= 128 } edid ? Serial(edid) : "";
        return serial == "" || full ? $"{model}/{port}" : $"{model}-{serial}";
    }

    static string Serial(byte[] edid)
    {
        // Four descriptors of 18 bytes; type 0xFF is the serial number as text.
        for (var d = 54; d <= 108; d += 18)
            if (edid[d] == 0 && edid[d + 1] == 0 && edid[d + 3] == 0xFF)
                return new string([.. Encoding.ASCII.GetString(edid, d + 5, 13).Where(char.IsAsciiLetterOrDigit)]);
        var number = BitConverter.ToUInt32(edid, 12);
        return number is 0 or 0x01010101 ? "" : number.ToString("X8");
    }
}
