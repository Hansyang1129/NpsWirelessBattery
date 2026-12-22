namespace Nansai.Nps.WirelessBattery;

/// <summary>
/// 耳机协议族（协议事实来自 HeadsetControl / Linux hid-corsair-void / BatteryHub 的整理）：
/// Corsair Void 系（VID 1B1C，FFC5:0001，请求 C9 64，回帧 64 PB LL CC SS）；
/// SteelSeries Arctis 1/7/9（VID 1038，各自命令）。
/// 只读查询，不写配置。
/// </summary>
internal static class HeadsetSource
{
    internal static List<BatteryDevice> Poll(HidWalk interfaces)
    {
        var found = new List<BatteryDevice>();
        PollCorsair(interfaces, found);
        PollSteelSeries(interfaces, found);
        return found;
    }

    private static void PollCorsair(HidWalk interfaces, List<BatteryDevice> found)
    {
        ushort[] pids =
        {
            0x1B1C,0x1B27,0x0A14,0x0A16,0x0A17,0x0A1D,0x0A1A,0x1B2A,0x1B23,
            0x1B29,0x0A55,0x0A51,0x0A52,0x0A38,0x0A4F,0x0A2B,0x0A75,0x0A56,
        };
        interfaces.ForEach(0x1B1C, 0xFFC5, 0x0001, 5, 2, (pid, product, query) =>
        {
            if (!pids.Contains(pid)) return;
            var reply = query(new byte[] { 0xC9, 0x64 }, 1000);
            if (reply is null || reply.Length < 5 || reply[0] != 0x64) return;
            if (reply[3] == 49 || reply[3] == 51 || reply[3] == 52) return; // 未连接
            if (reply[4] is < 1 or > 5) return;
            int pct = Math.Min(100, reply[2] & 0x7F);
            found.Add(new BatteryDevice
            {
                Key = $"corsair:{pid:X4}",
                Name = string.IsNullOrEmpty(product) ? "Corsair 无线耳机" : product,
                Via = "2.4 GHz 接收器", Kind = BatteryKind.Headset, Percent = pct,
                Charging = reply[4] is 4 or 5, Full = reply[4] == 4,
                Connected = true, Source = "Corsair 耳机协议",
            });
        });
    }

    private static void PollSteelSeries(HidWalk interfaces, List<BatteryDevice> found)
    {
        // (PID, 名称, 命令, 值偏移, 最低, 最高, 充电位偏移；-1 表示无)
        (ushort Pid, string Name, byte[] Cmd, int Off, int Min, int Max, int Chg)[] models =
        {
            (0x18D1,"Arctis 1 Wireless",new byte[]{0x06,0x12},3,0,100,-1),
            (0x18D4,"Arctis 1 Xbox",new byte[]{0x06,0x12},3,0,100,-1),
            (0x1250,"Arctis 7",new byte[]{0x06,0x18},2,0,100,-1),
            (0x1252,"Arctis Pro",new byte[]{0x06,0x18},2,0,100,-1),
            (0x0BDA,"Arctis 9",new byte[]{0x00,0x20},3,0x64,0x9A,4),
        };
        foreach (var g in models.Select(m => m.Pid).Distinct())
        {
            interfaces.ForEach(0x1038, 0x00FF, 0x0001, 3, 2, (pid, product, query) =>
            {
                foreach (var m in models)
                {
                    if (m.Pid != pid) continue;
                    var reply = query(m.Cmd, 1000);
                    if (reply is null || reply.Length <= m.Off) continue;
                    int raw = reply[m.Off];
                    if (raw == 0 && m.Cmd[1] == 0x12) continue;
                    int pct = m.Max > m.Min
                        ? (int)Math.Round((double)(raw - m.Min) * 100 / (m.Max - m.Min))
                        : raw;
                    found.Add(new BatteryDevice
                    {
                        Key = $"steelseries:{pid:X4}",
                        Name = string.IsNullOrEmpty(product) ? m.Name : product,
                        Via = "2.4 GHz 接收器", Kind = BatteryKind.Headset,
                        Percent = Math.Clamp(pct, 0, 100),
                        Charging = m.Chg >= 0 && reply.Length > m.Chg && reply[m.Chg] == 1,
                        Connected = true, Source = "SteelSeries 耳机协议",
                    });
                    break;
                }
            });
        }
    }
}
