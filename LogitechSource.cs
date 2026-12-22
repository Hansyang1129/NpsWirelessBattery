using System.Runtime.InteropServices;

namespace Nansai.Nps.WirelessBattery;

/// <summary>
/// Logitech HID++ 2.0（VID 046D）：不需要逐型号表，通过 root feature 发现电池 feature。
/// 协议事实来自 Solaar / HeadsetControl / BatteryHub：
/// 短 report 0x10(7B) / 长 0x11(20B)，[report][device][feature][func&lt;&lt;4|sw][params]。
/// 0x1004 unified battery get_status(fn1) → [soc][level][status]；0x1000 battery status(fn0)。
/// 只读查询。仅对明确列出的接收器/直连设备发帧。
/// </summary>
internal static class LogitechSource
{
    private const ushort Vid = 0x046D;
    private static readonly byte[] SwIds = { 0x0D, 0x0E, 0x0C, 0x09 };
    private static int _sw;

    // 常见 Unifying / Bolt / LIGHTSPEED 接收器（只对这些发 feature discovery）
    private static readonly ushort[] Receivers =
    {
        0xC52B,0xC532,0xC526,0xC548,0xC54F,0xC541,0xC53A,0xC52A,0xC52C,0xC525,
    };

    internal static List<BatteryDevice> Poll(HidWalk interfaces)
    {
        var found = new List<BatteryDevice>();
        foreach (ushort pid in Receivers)
        {
            interfaces.ForEach(Vid, 0xFF00, 0x0001, 20, 20, (gotPid, product, query) =>
            {
                if (gotPid != pid) return;
                using var pp = new Hidpp(query);
                // 已配对设备索引 1..6；接收器本身是 0xFF
                for (byte idx = 1; idx <= 6; idx++)
                {
                    int f = pp.FeatureIndex(idx, 0x1004);
                    if (f == 0) f = pp.FeatureIndex(idx, 0x1000);
                    if (f == 0) continue;
                    byte[]? p = pp.Call(idx, (byte)f, f == 0x1004 ? (byte)1 : (byte)0);
                    if (p is null || p.Length < 3) continue;

                    int pct = -1;
                    bool charging = false, full = false;
                    if (f == 0x1004)
                    {
                        if (p[0] > 0 && p[0] <= 100) pct = p[0];
                        else if (p[1] != 0) pct = (p[1] & 8) != 0 ? 100 : (p[1] & 4) != 0 ? 60 : (p[1] & 2) != 0 ? 20 : 5;
                        charging = p[2] is >= 1 and <= 3;
                        full = p[2] == 3;
                    }
                    else
                    {
                        pct = p[0] > 0 && p[0] <= 100 ? p[0] : -1;
                        charging = p[2] == 1;
                    }
                    if (pct < 0) continue;
                    found.Add(new BatteryDevice
                    {
                        Key = $"logitech:{pid:X4}:{idx}",
                        Name = string.IsNullOrEmpty(product) ? "Logitech 无线设备" : product,
                        Via = "2.4 GHz 接收器", Kind = BatteryKind.Mouse, Percent = pct,
                        Charging = charging, Full = full, Connected = true,
                        Source = "HID++ 2.0",
                    });
                }
            });
        }
        return found;
    }

    private sealed class Hidpp : IDisposable
    {
        private readonly Func<byte[], int, byte[]?> _query;

        internal Hidpp(Func<byte[], int, byte[]?> query) => _query = query;

        internal int FeatureIndex(byte idx, ushort feature)
        {
            byte[]? r = Call(idx, 0, 0, new[] { (byte)(feature >> 8), (byte)feature });
            return r is { Length: > 0 } ? r[0] : 0;
        }

        internal byte[]? Call(byte idx, byte feature, byte func, byte[]? extra = null)
        {
            byte sw = SwIds[Interlocked.Increment(ref _sw) % SwIds.Length];
            var msg = new byte[20];
            msg[0] = 0x11; msg[1] = idx; msg[2] = feature;
            msg[3] = (byte)((func << 4) | (sw & 0x0F));
            if (extra is not null) Array.Copy(extra, 0, msg, 4, Math.Min(extra.Length, 16));
            var reply = _query(msg, 500);
            if (reply is null || reply.Length < 7) return null;
            if (reply[2] == 0xFF || reply[2] == 0x8F) return null; // error
            if (reply[2] != feature || (reply[3] & 0xF0) != (func << 4)) return null;
            return reply[4..];
        }

        public void Dispose() { }
    }
}
