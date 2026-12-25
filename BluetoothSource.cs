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
        public uint Cod;
        public BatteryKind Category, ServiceKind;
        public bool Le;
        public int Percent = -1;
        public bool FromService, Audio, Excluded;
    }

    internal static List<BatteryDevice> Poll()
    {
        var found = new List<BatteryDevice>();
        var containers = new Dictionary<string, ContainerInfo>(StringComparer.OrdinalIgnoreCase);
        var services = new List<(Native.SpDevInfoData Node, bool Hid)>();

        IntPtr di = Native.SetupDiGetClassDevsAll(IntPtr.Zero, IntPtr.Zero, IntPtr.Zero,
            Native.DIGCF_ALLCLASSES | Native.DIGCF_PRESENT);
        if (di == IntPtr.Zero || di == new IntPtr(-1)) return found;

        try
        {
            var instanceId = new System.Text.StringBuilder(512);
            var dd = new Native.SpDevInfoData { cbSize = (uint)Marshal.SizeOf<Native.SpDevInfoData>() };
            for (uint i = 0; Native.SetupDiEnumDeviceInfo(di, i, ref dd); i++)
            {
              try
              {
                string inst = DevProp.InstanceId(di, ref dd, instanceId);
                bool le = inst.StartsWith("BTHLE\\DEV_", StringComparison.OrdinalIgnoreCase);
                if (!le && !inst.StartsWith("BTHENUM\\DEV_", StringComparison.OrdinalIgnoreCase))
                {
                    // 服务可能比主节点先枚举到。先留在本次设备信息集中，不用它判断连接状态。
                    bool hid = inst.StartsWith("HID\\{00001812-", StringComparison.OrdinalIgnoreCase)
                        || inst.StartsWith("HID\\{00001124-", StringComparison.OrdinalIgnoreCase);
                    if (hid || inst.StartsWith("BTHENUM\\{", StringComparison.OrdinalIgnoreCase)
                        || inst.StartsWith("BTHHFENUM\\", StringComparison.OrdinalIgnoreCase)
                        || inst.StartsWith("BTHLEDEVICE\\", StringComparison.OrdinalIgnoreCase)
                        || inst.StartsWith("SWD\\MMDEVAPI\\", StringComparison.OrdinalIgnoreCase))
                        services.Add((dd, hid));
                    continue;
                }

                // 只有主节点能确认在线。配对记录、服务节点及缓存的百分比都不能证明连接。
                if (!Usable(dd) || !DevProp.Bool(di, ref dd, Native.PropIsConnected, out bool connected)
                    || !connected) continue;
                string container = Container(di, ref dd) ?? inst;
                string name = StripServiceSuffix(DevProp.String(di, ref dd, Native.PropFriendlyName) ?? "");
                uint cod = DevProp.UInt32(di, ref dd, Native.PropClassOfDevice) ?? 0;

                if (!containers.TryGetValue(container, out var info))
                    containers[container] = info = new ContainerInfo();
                if (name.Length > info.Name.Length) info.Name = name;
                if (info.Cod == 0) info.Cod = cod;
                if (info.Category == BatteryKind.Other) info.Category = Category(di, ref dd, info);
                if (info.Percent < 0)
                {
                    info.Le = le;
                    if (DevProp.Byte(di, ref dd, Native.PropBatteryLevel, out byte pct)) info.Percent = pct;
                }
              }
              catch (Exception ex) when (ex is not OutOfMemoryException) { continue; }
            }

            // 在同一设备信息集中补查。只接受匹配在线主节点的容器，不按名称或枚举顺序配对。
            long deadline = Environment.TickCount64 + 250;
            foreach (var (node, hid) in services)
            {
              try
              {
                if (containers.Count == 0 || Environment.TickCount64 >= deadline) break;
                dd = node;
                string? key = Container(di, ref dd);
                if (key == null || !containers.TryGetValue(key, out var info)) continue;
                bool classify = info.Category == BatteryKind.Other && info.ServiceKind == BatteryKind.Other
                    && ClassKind(info.Cod) == BatteryKind.Other;
                if ((!classify && info.Percent >= 0) || !Usable(dd)) continue;
                if (classify)
                {
                    info.ServiceKind = ClassKind(DevProp.UInt32(di, ref dd, Native.PropClassOfDevice) ?? 0);
                    if (info.ServiceKind == BatteryKind.Other)
                        info.ServiceKind = Category(di, ref dd, info);
                    if (hid && info.ServiceKind == BatteryKind.Other)
                        info.ServiceKind = HidKind(DevProp.String(di, ref dd, Native.PropCompatibleIds, true));
                }
                if (info.Percent < 0 && DevProp.Byte(di, ref dd, Native.PropBatteryLevel, out byte pct))
                {
                    info.Percent = pct;
                    info.FromService = true;
                }
              }
              catch (Exception ex) when (ex is not OutOfMemoryException) { continue; }
            }
        }
        finally { Native.SetupDiDestroyDeviceInfoList(di); }

        // 同一容器只显示一次。手机保留原有主节点电量要求。
        foreach (var (key, info) in containers)
        {
            var kind = KindOf(info);
            if (kind == BatteryKind.Other || (kind == BatteryKind.Phone && (info.Percent < 0 || info.FromService)))
                continue;
            found.Add(new BatteryDevice
            {
                Key = "bt:" + key,
                Name = string.IsNullOrEmpty(info.Name) ? "Bluetooth device" : info.Name,
                Via = info.Le ? "Bluetooth LE" : "Bluetooth",
                Kind = kind,
                Percent = info.Percent,
                Connected = true,
                Source = info.Percent < 0 ? "电量未知" : info.FromService ? "Windows 蓝牙服务属性" : "Windows 蓝牙属性",
            });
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

    private static bool Usable(Native.SpDevInfoData node)
        => Native.CM_Get_DevNode_Status(out uint status, out _, node.DevInst, 0) == 0
            && (status & Native.DN_HAS_PROBLEM) == 0;

    private static string? Container(IntPtr di, ref Native.SpDevInfoData node)
    {
        Guid id = DevProp.Guid(di, ref node, Native.PropContainerId) ?? Guid.Empty;
        // 本机系统容器可能被许多无关节点共享。
        return id == Guid.Empty || id == SystemContainer ? null : id.ToString("B").ToUpperInvariant();
    }

    private static readonly Guid SystemContainer = new("00000000-0000-0000-ffff-ffffffffffff");

    private static BatteryKind Category(IntPtr di, ref Native.SpDevInfoData node, ContainerInfo info)
    {
        var categories = DevProp.String(di, ref node, Native.PropCategory, true);
        if (string.IsNullOrEmpty(categories)) return BatteryKind.Other;
        foreach (string category in categories.Split('\0'))
        {
            bool Is(string value) => category.StartsWith(value, StringComparison.OrdinalIgnoreCase)
                && (category.Length == value.Length || category[value.Length] == '.');
            if (Is("Audio")) info.Audio = true;
            if (Is("Display") || Is("PrintFax") || Is("Vehicle") || Is("Audio.CarAudio"))
                info.Excluded = true;
            if (Is("Communication.Phone")) return BatteryKind.Phone;
            if (Is("Input.Keyboard")) return BatteryKind.Keyboard;
            if (Is("Input.Mouse")) return BatteryKind.Mouse;
            if (Is("Input.Gaming") || Is("Input.Gamepad")) return BatteryKind.Gamepad;
            if (Is("Communication.Headset") || Is("Audio.Headphones") || Is("Audio.Headset")) return BatteryKind.Headset;
            if (Is("Audio.Speakers")) return BatteryKind.Speaker;
        }
        return BatteryKind.Other;
    }

    private static BatteryKind HidKind(string? ids)
    {
        if (ids == null) return BatteryKind.Other;
        foreach (string id in ids.Split('\0'))
        {
            if (id.Equals("HID_DEVICE_SYSTEM_KEYBOARD", StringComparison.OrdinalIgnoreCase)) return BatteryKind.Keyboard;
            if (id.Equals("HID_DEVICE_SYSTEM_MOUSE", StringComparison.OrdinalIgnoreCase)) return BatteryKind.Mouse;
            if (id.Equals("HID_DEVICE_SYSTEM_GAME", StringComparison.OrdinalIgnoreCase)) return BatteryKind.Gamepad;
        }
        return BatteryKind.Other;
    }

    private static BatteryKind ClassKind(uint cod)
    {
        uint major = (cod >> 8) & 0x1F, minor = (cod >> 2) & 0x3F;
        if (major == 0x02) return BatteryKind.Phone;
        // Bluetooth Audio/Video：Loudspeaker 与 Headset、Hands-Free、Headphones 分开。
        if (major == 0x04 && minor == 0x05) return BatteryKind.Speaker;
        if (major == 0x04 && minor is 0x01 or 0x02 or 0x06) return BatteryKind.Headset;
        if (major == 0x05)
        {
            if ((minor & 0x0F) == 0x01 || (minor & 0x0F) == 0x02) return BatteryKind.Gamepad;
            if ((minor >> 4) == 1) return BatteryKind.Keyboard;
            if ((minor >> 4) == 2) return BatteryKind.Mouse;
        }
        return BatteryKind.Other;
    }

    private static BatteryKind KindOf(ContainerInfo info)
    {
        var kind = ClassKind(info.Cod);
        if (kind != BatteryKind.Other) return kind;
        uint major = (info.Cod >> 8) & 0x1F, minor = (info.Cod >> 2) & 0x3F;
        // 不将电视、车载音响、打印机等因服务名称相似而识别为外设。
        if (major is not (0 or 4 or 5 or 31) || (major == 4 && minor is not (0 or 7 or 10)))
            return BatteryKind.Other;
        if (info.Category == BatteryKind.Phone) return BatteryKind.Phone;
        if (info.Excluded) return BatteryKind.Other;
        if (info.Category != BatteryKind.Other) return info.Category;
        if (info.ServiceKind != BatteryKind.Other && info.ServiceKind != BatteryKind.Phone) return info.ServiceKind;

        string s = info.Name.ToLowerInvariant();
        if (s.Contains("mouse") || s.Contains("鼠标")) return BatteryKind.Mouse;
        if (s.Contains("keyboard") || s.Contains("键盘")) return BatteryKind.Keyboard;
        if (s.Contains("headset") || s.Contains("headphone") || s.Contains("buds") || s.Contains("耳机")
            || s.Contains("earphone") || s.Contains("tws")) return BatteryKind.Headset;
        if (s.Contains("game controller") || s.Contains("gamepad") || s.Contains("手柄")) return BatteryKind.Gamepad;
        if ((major == 4 || info.Audio) && (s.Contains("音箱") || s.Contains("音响") || s.Contains("speaker") && !s.Contains("speakerphone")))
            return BatteryKind.Speaker;
        return BatteryKind.Other;
    }
}
