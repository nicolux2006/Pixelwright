using Pixelwright.Core.Protection;
using Windows.Win32;
using Windows.Win32.System.Power;
using Windows.Win32.UI.Input.KeyboardAndMouse;

namespace Pixelwright.Agent;

static unsafe class Clock
{
    const uint DisplayRequired = 2;

    public static TimeSpan Now => TimeSpan.FromMilliseconds(Environment.TickCount64);

    /// <summary>Time of the last input of any kind in this session.</summary>
    public static TimeSpan LastInput
    {
        get
        {
            var info = new LASTINPUTINFO { cbSize = (uint)sizeof(LASTINPUTINFO) };
            var now = Environment.TickCount64;
            // The tick count in there has 32 bits; an event may be a little newer than "now".
            return TimeSpan.FromMilliseconds(PInvoke.GetLastInputInfo(&info) ? now - Math.Max(0, unchecked((int)((uint)now - info.dwTime))) : now);
        }
    }

    public static Reading Read() => new(LastInput, IsDisplayRequired());

    /// <summary>Pixelwright itself never asks for the display, so this is another program.</summary>
    static bool IsDisplayRequired()
    {
        uint state;
        return PInvoke.CallNtPowerInformation(POWER_INFORMATION_LEVEL.SystemExecutionState, null, 0, &state, sizeof(uint)) == 0 && (state & DisplayRequired) != 0;
    }

    /// <summary>Null without a battery.</summary>
    public static int? BatteryPercent
    {
        get
        {
            SYSTEM_POWER_STATUS s;
            return PInvoke.GetSystemPowerStatus(&s) && s.BatteryLifePercent <= 100 ? s.BatteryLifePercent : null;
        }
    }

    public static bool OnBattery
    {
        get
        {
            SYSTEM_POWER_STATUS s;
            return PInvoke.GetSystemPowerStatus(&s) && s.ACLineStatus == 0;
        }
    }
}
