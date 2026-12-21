namespace Nansai.Nps.WirelessBattery;

/// <summary>
/// AULA / MCHOSE 键盘族（BY receiver）：20 字节 report 0x13，只读电量命令 0x4A。
/// 请求 [13][4A][packets][0...][checksum=sum]；回帧 [13][4A|0x80][..][5]=百分比 [6]&0x10=充电。
/// 协议事实来自 BatteryHub C++/Rust 与 VigilWatt 文档；仅对列出的接收器发查询。
/// </summary>
internal static class AulaSource
{
    private const ushort Page = 0xFF02;
    private const ushort Usage = 0x0002;
    private const int Len = 20;
    private const byte Report = 0x13;
    private const byte CmdBattery = 0x4A;

    private static readonly (ushort Vid, ushort Pid, string Name)[] Receivers =
    {
        (0x3554,0xFA09,"AULA / MCHOSE 键盘"),(0x3554,0xFB40,"AULA / MCHOSE 键盘"),
        (0x41E4,0x2001,"MCHOSE G87"),(0x41E4,0x2004,"MCHOSE G98"),
        (0x258A,0x01BB,"MCHOSE G98 Pro"),(0x05AC,0x024F,"MCHOSE 键盘"),
    };

    private static byte[] Request()
    {
        var r = new byte[Len];
        r[0] = Report; r[1] = CmdBattery; r[2] = 1;
        byte sum = 0;
        for (int i = 0; i < Len - 1; i++) unchecked { sum += r[i]; }
        r[Len - 1] = sum;
        return r;
    }

    internal static List<BatteryDevice> Poll(HidWalk interfaces)
    {
        var found = new List<BatteryDevice>();
        var req = Request();
        foreach (var g in Receivers.Select(r => r.Vid).Distinct())
        {
            interfaces.ForEach(g, Page, Usage, Len, Len, (pid, product, query) =>
            {
                foreach (var r in Receivers)
                {
                    if (r.Vid != g || r.Pid != pid) continue;
                    var reply = query(req, 800);
                    if (reply is null || reply.Length < Len || reply[0] != Report
                        || (reply[1] & 0x7F) != CmdBattery) continue;
                    bool echo = true;
                    for (int i = 4; i < Len - 1; i++) if (reply[i] != 0) { echo = false; break; }
                    if (echo) continue;
                    int pct = reply[5];
                    if (pct is < 1 or > 100) continue;
                    found.Add(new BatteryDevice
                    {
                        Key = $"aula:{g:X4}:{pid:X4}",
                        Name = string.IsNullOrEmpty(product) ? r.Name : product,
                        Via = "2.4 GHz 接收器", Kind = BatteryKind.Keyboard, Percent = pct,
                        Charging = (reply[6] & 0x10) != 0, Connected = true,
                        Source = "AULA/BY 协议族",
                    });
                    break;
                }
            });
        }
        return found;
    }
}
