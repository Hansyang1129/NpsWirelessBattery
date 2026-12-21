namespace Nansai.Nps.WirelessBattery;

/// <summary>
/// SONiX 2.4G 键盘族：AULA / AJAZZ / EPOMAKER / RK / Nuphy 等 40 个接收器。
/// 协议事实来自 sonix-keyboard-studio / ak820-rs / BrimDeck / BatteryHub：
/// 接口 3 / FF60:0061 / 33 字节 report（report id 0 + 32 字节）。
/// 只读查询 20 01 ... checksum(byte31=sum[1..30])；回帧 20 01 00 LL，LL=百分比。
/// 无充电指示。只对明确列出的接收器发查询。
/// </summary>
internal static class SonixSource
{
    private const ushort Page = 0xFF60;
    private const ushort Usage = 0x0061;
    private const int Len = 33;

    // (VID, PID)；-1 表示任意接口（只按 FF60:0061 集合判定）
    private static readonly (ushort Vid, ushort Pid)[] Dongles =
    {
        (0x05AC,0x024F),(0x0C45,0xFEFE),(0x0C45,0xFDFD),(0x342D,0xE479),(0x342D,0xE489),
        (0x342D,0xE485),(0x342D,0xE4BC),(0x342D,0xE4C2),(0x342D,0xE407),(0x388D,0x0003),
        (0x0DB0,0x0CA0),(0x36B0,0x30BD),(0x342D,0xE51A),(0x342D,0xE487),(0x342D,0xE537),
        (0x19F5,0x3245),(0x362D,0xD028),(0x362D,0xD030),(0x362D,0xD101),(0x342D,0xE49F),
        (0x0DB0,0x8A8F),(0x373B,0x111F),(0x55D4,0x0664),(0xFFFE,0x003D),(0xFFFE,0x0047),
        (0x373B,0x1053),(0x6D66,0x8888),(0x373B,0x1151),(0x373B,0x1193),(0x373B,0x11FF),
        (0x6D66,0x8572),(0x36B0,0x3122),(0x342D,0xE4C5),(0x342D,0xE471),(0x19F5,0x32F5),
        (0x36B0,0x3035),(0x36B0,0x3005),(0x342D,0xEA80),(0x36B0,0x2003),(0x362D,0xD107),
    };

    private static byte[] Request()
    {
        var r = new byte[Len];
        r[1] = 0x20; r[2] = 0x01;
        byte sum = 0;
        for (int i = 1; i < Len - 1; i++) unchecked { sum += r[i]; }
        r[Len - 1] = sum;
        return r;
    }

    internal static List<BatteryDevice> Poll(HidWalk interfaces)
    {
        var found = new List<BatteryDevice>();
        var req = Request();
        foreach (var g in Dongles.Select(d => d.Vid).Distinct())
        {
            interfaces.ForEach(g, Page, Usage, Len, Len, (pid, product, query) =>
            {
                if (!Dongles.Any(d => d.Vid == g && d.Pid == pid)) return;
                var reply = query(req, 800);
                _ = pid;
                if (reply is null || reply.Length < 4 || reply[0] != 0x20 || reply[1] != 0x01 || reply[2] != 0x00) return;
                int pct = reply[3];
                if (pct <= 0 || pct > 100) return; // 0 = 键盘关闭 / 非 2.4G 模式
                found.Add(new BatteryDevice
                {
                    Key = $"sonix:{g:X4}:{pid:X4}",
                    Name = string.IsNullOrEmpty(product) ? "SONiX 键盘" : product,
                    Via = "2.4 GHz 接收器", Kind = BatteryKind.Keyboard, Percent = pct,
                    Connected = true, Source = "SONiX 协议族",
                });
            });
        }
        return found;
    }
}
