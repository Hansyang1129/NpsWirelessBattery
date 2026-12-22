namespace Nansai.Nps.WirelessBattery;

/// <summary>
/// Rongyuan（荣源）2.4G 接收器族：Attack Shark / AJAZZ / EWEADN 等 88 个接收器 ID。
/// 协议事实来自 BatteryTray(MIT) 与 BatteryHub：接口 2 / FFFF:0002 / feature report 0（64 字节）。
/// 只读状态查询 F7：回帧 [0]=0 [2]=键盘% [3]=鼠标% [4]=键盘离线 [5]=鼠标离线（0=在线）。
/// 一个接收器同时带键盘和鼠标，拆成两条设备记录；全零 = 尚未填充。
/// </summary>
internal static class RongyuanSource
{
    private const ushort Page = 0xFFFF;
    private const ushort Usage = 0x0002;
    private const byte StatusCmd = 0xF7;

    private static readonly uint[] Receivers =
    {
        0x0DB0197E,0x0DB08E9A,0x145F0376,0x145F038D,0x14A5C045,0x25AA2008,0x25AA4008,0x25AA4018,
        0x31514011,0x31514014,0x31514017,0x31514021,0x31514027,0x3151402D,0x31514038,0x31515006,
        0x31515007,0x31515008,0x31515020,0x31515026,0x3151502B,0x31515031,0x31515037,0x31515038,
        0x3151503D,0x3151503F,0x31515040,0x31515042,0x31515045,0x3151504B,0x3151504E,0x31515050,
        0x31515052,0x31515055,0x3151505A,0x342DE3E0,0x342DE3E1,0x342DE3E2,0x342DE3E6,0x342DE3E7,
        0x342DE3E8,0x342DE3F5,0x342DE3F6,0x342DE3F7,0x342DE3FB,0x342DE3FC,0x342DE3FD,0x347AA302,
        0x347AA305,0x374AA205,0x374AA217,0x374AA220,0x374AA223,0x374AA226,0x374AA229,0x374AA234,
        0x374AA237,0x374AA251,0x374AA263,0x374AA268,0x374AA311,0x374AA314,0x374AA319,0x374AA322,
        0x374AA329,0x374AA355,0x379A1803,0x379A1804,0x379A1807,0x38A90002,0x38EE0000,0x38EE0002,
        0x38EE0039,0x391D1A04,0x391D1A08,0x391D1A0E,0x391D1A13,0x391D1A25,0x391D1A2B,0x391D1A34,
        0x391D2017,0x391D2A05,0x39AB7000,0x39AB7003,0x39AB7006,0x39AB7007,0x39AB7008,0x39AB7009,
        0x38EE0004,0x391D2A07,
    };

    internal static List<BatteryDevice> Poll(HidWalk interfaces)
    {
        var found = new List<BatteryDevice>();
        foreach (uint id in Receivers)
        {
            ushort vid = (ushort)(id >> 16), pid = (ushort)id;
            interfaces.ForEach(vid, Page, Usage, 9, 0, (gotPid, product, query) =>
            {
                if (gotPid != pid) return;
                var req = new byte[9];
                req[1] = StatusCmd;
                for (int attempt = 0; attempt < 3; attempt++)
                {
                    var reply = query(req, 300);
                    if (reply is null || reply.Length < 7 || reply[0] != 0
                        || (reply[2] | reply[3] | reply[4] | reply[5] | reply[6]) == 0) continue;

                    string baseName = string.IsNullOrEmpty(product) ? "Rongyuan 接收器" : product;
                    if (reply[4] == 0 && reply[2] >= 1 && reply[2] <= 100)
                        found.Add(new BatteryDevice
                        {
                            Key = $"rongyuan:{vid:X4}:{pid:X4}:kb", Name = baseName + " 键盘",
                            Via = "2.4 GHz 接收器", Kind = BatteryKind.Keyboard, Percent = reply[2],
                            Connected = true, Source = "Rongyuan 协议族",
                        });
                    if (reply[5] == 0 && reply[3] >= 1 && reply[3] <= 100)
                        found.Add(new BatteryDevice
                        {
                            Key = $"rongyuan:{vid:X4}:{pid:X4}:ms", Name = baseName + " 鼠标",
                            Via = "2.4 GHz 接收器", Kind = BatteryKind.Mouse, Percent = reply[3],
                            Connected = true, Source = "Rongyuan 协议族",
                        });
                    break;
                }
            }, featureOnly: true);
        }
        return found;
    }
}
