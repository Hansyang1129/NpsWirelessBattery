namespace Nansai.Nps.WirelessBattery;

/// <summary>
/// Razer 无线鼠标：90 字节协议帧前加 report id 0，只查询电量和充电状态。
/// 协议事实参考 OpenRazer、battery-hub、razer-battery-report 和 mouse-protocol。
/// </summary>
internal static class RazerSource
{
    private const ushort Vid = 0x1532;
    private const int Len = 1 + 90;
    private const byte Battery = 0x80;
    private const byte Charging = 0x84;
    private const byte Success = 0x02;
    private const byte Failure = 0x03;
    private const byte Timeout = 0x04;
    private const byte Unsupported = 0x05;

    // 44 个 PID 的 transaction id 配置，不代表全部经过实机验证。
    private static byte TransactionId(ushort pid) => pid switch
    {
        0x0024 => 0x03,
        0x0059 or 0x005A or 0x006F or 0x0070 or 0x0072 or 0x0073 => 0x3F,
        0x0062 or 0x0077 or 0x0080 or 0x0086 or 0x0088 or 0x008F or 0x009A or
        0x00A8 or 0x00AA or 0x00AB or 0x00AF or 0x00B0 or 0x00B4 or 0x00B8 or
        0x00B9 or 0x00BF or 0x00C0 or 0x00C1 or 0x00C5 or 0x00CD or 0x00D1 or
        0x00D4 or 0x00D7 or 0x00DB or 0x00DE or 0x00DF => 0x1F,
        0x001F or 0x0025 or 0x0032 or 0x003E or 0x003F or 0x0044 or 0x0045 or
        0x007A or 0x007B or 0x0083 or 0x00E6 => 0xFF,
        _ => 0xFF,
    };

    internal static List<BatteryDevice> Poll(HidWalk interfaces)
    {
        var found = new List<BatteryDevice>();
        var seen = new HashSet<ushort>();
        interfaces.ForEachInterface(Vid, (pid, product, path) =>
        {
            if (seen.Contains(pid) || !IsControl(path)) return;
            seen.Add(pid);
            found.Add(Read(pid, product, path));
        });
        return found;
    }

    private static bool IsControl(string path)
    {
        IntPtr h = Native.CreateFile(path, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
        if (h == IntPtr.Zero || h == new IntPtr(-1)) return false;
        try
        {
            if (!Native.HidD_GetPreparsedData(h, out var pp) || pp == IntPtr.Zero) return false;
            try
            {
                return Native.HidP_GetCaps(pp, out var caps) == Native.HidP_StatusSuccess
                    && caps.FeatureReportByteLength == Len;
            }
            finally { Native.HidD_FreePreparsedData(pp); }
        }
        finally { Native.CloseHandle(h); }
    }

    private static BatteryDevice Read(ushort pid, string product, string path)
    {
        string name = product.StartsWith("Razer ", StringComparison.OrdinalIgnoreCase) ? product[6..] : product;
        // 部分 0083 接收器的 USB 产品字符串漏了一个 i。
        if (pid == 0x0083 && name == "Basilsk X HyperSpeed") name = "Basilisk X HyperSpeed";

        BatteryDevice Make(string detail, int percent = -1, bool? charging = null)
            => new()
            {
                Key = $"razer:{pid:X4}",
                Name = name.Length == 0 ? "Razer Mouse" : name,
                Via = "2.4 GHz 接收器", Kind = BatteryKind.Mouse, Source = "Razer HID",
                Percent = percent, Connected = percent >= 0,
                Charging = charging == true, Detail = detail,
            };

        // Synapse 占用读权限时，先用只写句柄收发 Feature Report。
        const uint Write = 0x40000000, ReadWrite = 0xC0000000;
        IntPtr h = Native.CreateFile(path, Write, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
        if (h == new IntPtr(-1))
            h = Native.CreateFile(path, ReadWrite, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
        if (h == IntPtr.Zero || h == new IntPtr(-1)) return Make("打开失败");
        try
        {
            byte tid = TransactionId(pid);
            var level = Query(h, tid, Battery);
            // 只有 BatterySource 回填上次电量时才标记休眠。
            if (level is null || level[1] is Failure or Timeout) return Make("设备未应答");
            if (level[1] == Unsupported) return Make("该型号不支持电量查询");

            // 百分比与充电状态分别取各自应答的第二个参数。0083 可能不支持充电查询。
            int percent = Percent(level[10]);
            var charge = Query(h, tid, Charging);
            if (charge is null || charge[1] != Success) return Make("充电状态未知", percent);
            return Make("2.4G · OpenRazer 协议", percent, charging: charge[10] != 0);
        }
        finally { Native.CloseHandle(h); }
    }

    private static int Percent(byte raw) => (int)Math.Round(raw / 255.0 * 100);

    private static byte[] Request(byte tid, byte command)
    {
        var r = new byte[Len];
        r[2] = tid;
        r[6] = 2;
        r[7] = 0x07;
        r[8] = command;
        for (int i = 3; i < 89; i++) r[89] ^= r[i];
        return r;
    }

    private static byte[]? Query(IntPtr h, byte tid, byte command)
    {
        if (!HidQuery.HidD_SetFeature(h, Request(tid, command), Len)) return null;
        for (int i = 0; i < 8; i++)
        {
            Thread.Sleep(40);
            var reply = new byte[Len];
            if (Native.HidD_GetFeature(h, reply, Len) && reply[2] == tid
                && reply[1] is Success or Failure or Timeout or Unsupported) return reply;
        }
        return null;
    }
}
