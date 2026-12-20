using System.Runtime.InteropServices;

namespace Nansai.Nps.WirelessBattery;

/// <summary>
/// 通道三：XInput 手柄（含 Xbox Wireless / USB / 蓝牙）。只有粗粒度档位，明确标出来，不冒充百分比精度。
/// 动态加载 xinput1_4 / xinput9_1_0，缺 DLL 的机器静默跳过。
/// </summary>
internal static class XInputSource
{
    private const uint LoadLibrarySearchSystem32 = 0x00000800;
    private const int MaxUsers = 4;

    private static bool _tried;
    private static Native.XInputGetStateFn? _state;
    private static Native.XInputGetBatteryFn? _battery;

    private static void Ensure()
    {
        if (_tried) return;
        _tried = true;
        foreach (string dll in new[] { "xinput1_4.dll", "xinput9_1_0.dll" })
        {
            IntPtr mod = Native.LoadLibraryEx(dll, IntPtr.Zero, LoadLibrarySearchSystem32);
            if (mod == IntPtr.Zero) continue;
            IntPtr s = Native.GetProcAddress(mod, "XInputGetState");
            IntPtr b = Native.GetProcAddress(mod, "XInputGetBatteryInformation");
            if (s != IntPtr.Zero && b != IntPtr.Zero)
            {
                _state = Marshal.GetDelegateForFunctionPointer<Native.XInputGetStateFn>(s);
                _battery = Marshal.GetDelegateForFunctionPointer<Native.XInputGetBatteryFn>(b);
                return;
            }
        }
    }

    internal static List<BatteryDevice> Poll()
    {
        var found = new List<BatteryDevice>();
        Ensure();
        if (_state is null || _battery is null) return found;

        IntPtr stateBuf = Marshal.AllocHGlobal(256); // XINPUT_STATE 只有 20 字节，开大一点防版本差异
        try
        {
            for (uint user = 0; user < MaxUsers; user++)
            {
                if (_state(user, stateBuf) != 0) continue;

                _battery(user, 0, out var pad);
                bool padValid = Valid(pad);
                if (padValid)
                {
                    found.Add(Make(user, "gamepad", pad, "手柄"));
                }

                _battery(user, 1, out var headset);
                // 手柄会把手柄自己的电量回显成「耳机」查询，不能算一台设备
                if (!Valid(headset)) continue;
                if (padValid && headset.BatteryType == pad.BatteryType && headset.BatteryLevel == pad.BatteryLevel) continue;
                found.Add(Make(user, "headset", headset, "手柄耳机"));
            }
        }
        catch { /* XInput 偶发加载失败不该拖垮采样 */ }
        finally { Marshal.FreeHGlobal(stateBuf); }
        return found;
    }

    private static bool Valid(Native.XInputBatteryInformation info)
        => info.BatteryType is 0x02 or 0x03 or 0x04;

    private static BatteryDevice Make(uint user, string suffix, Native.XInputBatteryInformation info, string label)
    {
        int pct = info.BatteryLevel switch { 0 => 5, 1 => 35, 2 => 65, 3 => 100, _ => -1 };
        string tier = info.BatteryLevel switch { 0 => "空", 1 => "低", 2 => "中", 3 => "满", _ => "未知" };
        return new BatteryDevice
        {
            Key = $"xinput:{user}:{suffix}",
            Name = $"Xbox {label} #{user + 1}",
            Via = "Xbox Wireless",
            Kind = suffix == "gamepad" ? BatteryKind.Gamepad : BatteryKind.Headset,
            Percent = pct,
            LevelText = tier,
            Detail = "XInput 粗粒度档位（空 / 低 / 中 / 满），不是精确百分比",
            Connected = true,
            Source = "XInput",
        };
    }
}
