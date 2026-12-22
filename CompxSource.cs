namespace Nansai.Nps.WirelessBattery;

/// <summary>
/// CompX "report 8" 协议族（来自 BatteryHub C++ kysona.cpp / Rust compx.rs，协议事实整理）。
/// 17 字节 report 08：请求 [08][cmd][0..][selector=0][checksum]；checksum = 0x55 - sum(bytes[0..15])。
/// cmd 03 = 在线状态（reply[6]==1 连上）；cmd 04 = 电量（reply[6]=百分比，[7]=充电，[8..9]=mV）。
/// 只读查询，不写配置。VID/PID 表直接取自 Rust 版 compx.rs 的 PRODUCTS。
/// </summary>
internal static class CompxSource
{
    private const ushort Page = 0xFF02;
    private const ushort Usage = 0x0002;
    private const int Len = 17;
    private const byte Report = 0x08;
    private const byte CmdStatus = 0x03;
    private const byte CmdPower = 0x04;

    // (VID, PID, 名称, 分组；同分组的接收器/线缆合并为一条)
    private static readonly (ushort Vid, ushort Pid, string Name, string Group)[] Products =
    {
        (0x3554,0xFB0A,"Dark Project Novus","darkproject-novus"),(0x3554,0xF553,"Wireless mouse","f553"),
        (0x3554,0xF5BC,"Dark Project ME5 Pro","me5pro"),(0x3554,0xF54F,"Redragon M916","m916"),
        (0x3554,0xF54D,"Redragon M916","m916"),(0x3554,0xF508,"Pulsar mouse","pulsar1k"),
        (0x3554,0xF509,"Pulsar mouse","pulsar4k"),(0x3554,0xF507,"Pulsar mouse","pulsar1k"),
        (0x3554,0xF57C,"Kysona M600","m600"),(0x3554,0xF5D5,"Kysona M600","m600"),
        (0x3554,0xF57D,"Kysona M600","m600"),(0x373B,0x1085,"VXE R1 SE+","r1se"),
        (0x3554,0xF58F,"VXE R1 SE+","r1se"),(0x3554,0xF58A,"VXE Dragonfly R1","r1pro"),
        (0x3554,0xF58C,"VXE Dragonfly R1","r1pro"),(0x3554,0xF510,"LAMZU mouse","lamzu4k"),
        (0x3554,0xF50F,"LAMZU mouse","lamzu4k"),(0x3554,0xF527,"Zaopin mouse","zaopin8k"),
        (0x3554,0xF524,"Zaopin mouse","zaopin1k"),(0x3554,0xF526,"Zaopin mouse","zaopin1k"),
        (0x373B,0x10C9,"ATK mouse","atk10c9"),(0x373B,0x1278,"ATK mouse","atk8k"),
        (0x373B,0x1279,"ATK A9 Air+","atk1279"),(0x3710,0x5406,"Pulsar TenZ","pulsar-xs1"),
        (0x3710,0x5501,"Pulsar Link 8K","pulsar-link8k"),(0x3710,0x3415,"Pulsar TenZ","pulsar-xs1"),
        (0x3554,0xFB44,"Attack Shark R11 Ultra","r11ultra"),(0x3554,0xFB43,"Attack Shark R11 Ultra","r11ultra"),
        (0x3554,0xF505,"VGN Dragonfly","vgn4k"),(0x3554,0xF506,"VGN Dragonfly","vgn4k"),
        (0x3770,0x0200,"Hitscan Hyperlight","hitscan"),(0x3770,0x0300,"Hitscan Hyperlight","hitscan"),
        (0x3770,0x0100,"Hitscan Hyperlight","hitscan"),(0x3554,0xF517,"Wireless mouse","f517"),
        (0x3554,0xF58E,"VXE R1 SE+","r1se"),(0x3554,0xF54B,"GravaStar Mercury X","mercuryx"),
        (0x373B,0x1286,"ATK X1 Ultimate","atk1286"),(0x373B,0x104D,"VXE MAD R","madr"),
        (0x373B,0x1040,"VXE MAD R","madr"),(0x373B,0x103F,"VXE MAD R","madr"),
        (0x3554,0xF53E,"Dark Project Nexus","f53e"),(0x3554,0xF539,"ARDOR Alpha","f539"),
        (0x3554,0xF567,"AJAZZ AJ199 4K","f567"),(0x3554,0xFB16,"Lofree Hypace","hypace"),
        (0x3554,0xFB14,"Lofree Hypace","hypace"),(0x3554,0xF55D,"Redragon mouse","f55d"),
        (0x3554,0xFB3F,"IO Aurora Pro","fb3f"),(0x3554,0xFB50,"VGN DragonFly F1 SE","fb50"),
        (0x3554,0xFB5C,"Kreo Anzu","fb5c"),(0x3554,0xF503,"VGN Dragonfly F1","f503"),
        (0x3554,0xF5E4,"Monka mouse","f5e4"),(0x379A,0x3328,"HATOR Quasar 3 PRO","quasar3pro"),
        (0x3554,0xFB40,"IO Aurora Pro","fb40"),(0x3554,0xFB2A,"Akko mouse","fb2a"),
        (0x379A,0x0CEC,"HATOR Quasar 3 Ultra","quasar3ultra"),(0x379A,0x3319,"HATOR Quasar 3 Ultima","quasar3ultima"),
        (0x373B,0x11F4,"ATK A9 NB Ultra","atk11f4"),(0x373B,0x101A,"ATK mouse","atk101a"),
        (0x3554,0xFB23,"DELUX mouse","fb23"),(0x379A,0x3901,"HATOR Pulsar 3 Ultra","pulsar3ultra"),
    };

    private static byte Checksum(byte[] b)
    {
        byte s = 0x55;
        for (int i = 0; i < Len - 1; i++) unchecked { s -= b[i]; }
        return s;
    }

    private static byte[] Request(byte cmd)
    {
        var r = new byte[Len];
        r[0] = Report; r[1] = cmd; r[5] = 0;
        r[Len - 1] = Checksum(r);
        return r;
    }

    private static bool Valid(byte[] r, byte cmd)
        => r.Length >= Len && r[0] == Report && r[1] == cmd && r[Len - 1] == Checksum(r);

    internal static List<BatteryDevice> Poll(HidWalk interfaces)
    {
        var found = new List<BatteryDevice>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var g in Products.Select(p => p.Vid).Distinct())
        {
            interfaces.ForEach(g, Page, Usage, Len, Len, (pid, path, query) =>
            {
                foreach (var p in Products)
                {
                    if (p.Vid != g || p.Pid != pid || !seen.Add(p.Group)) continue;
                    var statusReq = Request(CmdStatus);
                    var status = query(statusReq, 300);
                    if (status is not null && Valid(status, CmdStatus) && status[6] == 0)
                    { seen.Remove(p.Group); continue; } // 鼠标未连上

                    var powerReq = Request(CmdPower);
                    var power = query(powerReq, 300);
                    if (power is null || !Valid(power, CmdPower) || power[6] > 100 || power[7] > 1)
                    { seen.Remove(p.Group); continue; }

                    found.Add(new BatteryDevice
                    {
                        Key = "compx:" + p.Group,
                        Name = p.Name,
                        Via = "2.4 GHz 接收器",
                        Kind = BatteryKind.Mouse,
                        Percent = power[6],
                        Charging = power[7] == 1,
                        MilliVolts = (power[8] << 8) | power[9],
                        Connected = true,
                        Source = "CompX 协议族",
                    });
                    break;
                }
            });
        }
        return found;
    }
}
