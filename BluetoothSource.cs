using System.Runtime.InteropServices;

namespace Nansai.Nps.WirelessBattery;

/// <summary>
/// 通道一：Windows 自己保存的蓝牙电量（DEVPKEY_Device_BatteryLevel，0..100）。
/// 这是最通用的一条：耳机 / 鼠标 / 键盘 / 手柄只要在「设置 → 蓝牙和设备」里有电量，这里就能读到。
/// 只读属性，不连设备、不发任何命令。
/// </summary>
internal static class BluetoothSource
{
    private sealed class ContainerInfo
    {
        public string Name = "";
        public bool Connected;
        public uint Cod;
        public string Category = "";
        public bool Le;
    }

    internal static List<BatteryDevice> Poll()
    {
        var found = new List<BatteryDevice>();
        var containers = new Dictionary<string, ContainerInfo>(StringComparer.OrdinalIgnoreCase);

        IntPtr di = Native.SetupDiGetClassDevsAll(IntPtr.Zero, IntPtr.Zero, IntPtr.Zero,
            Native.DIGCF_ALLCLASSES | Native.DIGCF_PRESENT);
        if (di == IntPtr.Zero || di == new IntPtr(-1)) return found;

        try
        {
            var dd = new Native.SpDevInfoData { cbSize = (uint)Marshal.SizeOf<Native.SpDevInfoData>() };
            for (uint i = 0; Native.SetupDiEnumDeviceInfo(di, i, ref dd); i++)
            {
                string inst = DevProp.InstanceId(di, ref dd);
                bool le = inst.StartsWith("BTHLE\\DEV_", StringComparison.OrdinalIgnoreCase);
                if (!le && !inst.StartsWith("BTHENUM\\DEV_", StringComparison.OrdinalIgnoreCase)) continue;

                // 有驱动报错的节点（未配对 / 已禁用）不读数
                if (Native.CM_Get_DevNode_Status(out uint status, out _, dd.DevInst, 0) == 0
                    && (status & 0x20) != 0) continue;

                string container = DevProp.Guid(di, ref dd, Native.PropContainerId)?.ToString("B").ToUpperInvariant() ?? inst;
                string name = StripServiceSuffix(DevProp.String(di, ref dd, Native.PropFriendlyName) ?? "");
                DevProp.Bool(di, ref dd, Native.PropIsConnected, out bool connected);
                uint cod = DevProp.UInt32(di, ref dd, Native.PropClassOfDevice) ?? 0;
                string cat = DevProp.String(di, ref dd, Native.PropCategory) ?? "";

                if (!containers.TryGetValue(container, out var info))
                    containers[container] = info = new ContainerInfo();
                if (name.Length > info.Name.Length) info.Name = name;
                info.Connected |= connected;
                if (info.Cod == 0) info.Cod = cod;
                if (info.Category.Length < cat.Length) info.Category = cat;
                info.Le |= le;

                if (!DevProp.Byte(di, ref dd, Native.PropBatteryLevel, out byte pct)) continue;
                found.Add(new BatteryDevice
                {
                    Key = "bt:" + container,
                    Name = name,
                    Via = le ? "Bluetooth LE" : "Bluetooth",
                    Kind = KindOf(cod, cat, name),
                    Percent = pct,
                    Connected = connected,
                    Source = "Windows 蓝牙属性",
                });
            }
        }
        finally { Native.SetupDiDestroyDeviceInfoList(di); }

        // 同一物理设备可能有多个节点（Hands-Free / A2DP / LE）：电价值在其中一个上，
        // 友好名与连接状态在另一个上，扫完以后统一回填。
        for (int i = 0; i < found.Count; i++)
        {
            var d = found[i];
            string container = d.Key[3..];
            if (!containers.TryGetValue(container, out var info)) continue;
            string name = string.IsNullOrEmpty(d.Name) ? info.Name : d.Name;
            found[i] = new BatteryDevice
            {
                Key = d.Key,
                Name = string.IsNullOrEmpty(name) ? "Bluetooth device" : name,
                Via = d.Via,
                Kind = d.Kind == BatteryKind.Other ? KindOf(info.Cod, info.Category, name) : d.Kind,
                Percent = d.Percent,
                Connected = d.Connected || info.Connected,
                Source = d.Source,
            };
        }
        return found;
    }

    private static string StripServiceSuffix(string n)
    {
        foreach (string suf in new[] { " Hands-Free AG", " Hands-Free", " Avrcp Transport", " Stereo", " Audio Gateway" })
            if (n.Length > suf.Length && n.EndsWith(suf, StringComparison.OrdinalIgnoreCase))
                return n[..^suf.Length];
        return n;
    }

    private static BatteryKind KindOf(uint cod, string category, string name)
    {
        uint major = (cod >> 8) & 0x1F, minor = (cod >> 2) & 0x3F;
        if (major == 0x02) return BatteryKind.Phone;
        if (major == 0x04) return BatteryKind.Headset;
        if (major == 0x05)
        {
            if ((minor & 0x0F) == 0x01 || (minor & 0x0F) == 0x02) return BatteryKind.Gamepad;
            if ((minor >> 4) == 1) return BatteryKind.Keyboard;
            if ((minor >> 4) == 2) return BatteryKind.Mouse;
        }
        if (category.StartsWith("Communication.Phone", StringComparison.OrdinalIgnoreCase)) return BatteryKind.Phone;
        if (category.Equals("Input.Keyboard", StringComparison.OrdinalIgnoreCase)) return BatteryKind.Keyboard;
        if (category.Equals("Input.Mouse", StringComparison.OrdinalIgnoreCase)) return BatteryKind.Mouse;
        if (category.Equals("Input.Gaming", StringComparison.OrdinalIgnoreCase)) return BatteryKind.Gamepad;
        if (category.StartsWith("Communication.Headset", StringComparison.OrdinalIgnoreCase)
            || category.Equals("Audio.Headphones", StringComparison.OrdinalIgnoreCase)) return BatteryKind.Headset;

        string s = name.ToLowerInvariant();
        if (s.Contains("mouse") || s.Contains("鼠标")) return BatteryKind.Mouse;
        if (s.Contains("keyboard") || s.Contains("键盘")) return BatteryKind.Keyboard;
        if (s.Contains("headset") || s.Contains("headphone") || s.Contains("buds") || s.Contains("耳机")) return BatteryKind.Headset;
        if (s.Contains("controller") || s.Contains("gamepad") || s.Contains("手柄")) return BatteryKind.Gamepad;
        return BatteryKind.Other;
    }
}
