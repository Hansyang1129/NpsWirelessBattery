using System.Globalization;

namespace Nansai.Nps.WirelessBattery;

/// <summary>三条通道的聚合器。排序：蓝牙 → HID → XInput；同 key 只留第一条。</summary>
internal sealed class BatterySource
{
    private const long GraceMs = 10 * 60 * 1000; // 设备短时无响应时保留最后读数

    private readonly Dictionary<string, (int Percent, long At)> _last = new(StringComparer.Ordinal);

    internal volatile bool Stopping;

    private List<BatteryDevice> Collect(Func<List<BatteryDevice>> poll)
    {
        if (Stopping) return new();
        try { return poll(); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { return new(); }
    }

    internal BatterySnapshot Poll(bool demo = false, bool betop = true)
    {
        // 即使设备不再出现也要清掉过期项。有效期边界及回填规则不变。
        long cutoff = Environment.TickCount64 - GraceMs;
        foreach (var entry in _last)
            if (entry.Value.At < cutoff) _last.Remove(entry.Key);
        if (demo) return Demo();

        var devices = new List<BatteryDevice>();
        int bt = 0, hid = 0, xin = 0;

        var bluetooth = Collect(BluetoothSource.Poll);
        var containers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var d in bluetooth)
        {
            containers.Add(d.Key[3..]);
            devices.Add(d);
            bt++;
        }

        // 每轮仅建立一次 HID 接口列表；下轮重新枚举，不保留设备路径或句柄。
        var interfaces = HidWalk.Scan();
        var hidDevices = Collect(() => HidSource.Poll(interfaces, containers));
        foreach (var d in hidDevices) { devices.Add(d); hid++; }

        var xinput = Collect(XInputSource.Poll);
        foreach (var d in xinput) { devices.Add(d); xin++; }

        // 北通 2.4G：VID 20BC 的 FF80:0001 厂商接口，发只读 02 15 查询
        if (betop)
            devices.AddRange(Collect(() => BetopSource.Poll(interfaces)));

        // 协议库：来自各开源项目的协议事实整理（数据化，不搬 GPL 代码）
        devices.AddRange(Collect(() => CompxSource.Poll(interfaces)));    // CompX report 8（103 PID）
        devices.AddRange(Collect(() => RongyuanSource.Poll(interfaces))); // Rongyuan F7（88 接收器）
        devices.AddRange(Collect(() => SonixSource.Poll(interfaces)));    // SONiX 20 01（40 键盘）
        devices.AddRange(Collect(() => HeadsetSource.Poll(interfaces)));  // Corsair/SteelSeries 耳机
        devices.AddRange(Collect(() => LogitechSource.Poll(interfaces))); // Logitech HID++ 2.0
        devices.AddRange(Collect(() => AulaSource.Poll(interfaces)));      // AULA/MCHOSE BY 键盘
        devices.AddRange(Collect(() => RazerSource.Poll(interfaces)));     // Razer 2.4 GHz 鼠标

        // 按 key 去重；哪一个通道先报就留哪个（优先级即上面的顺序）
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var unique = new List<BatteryDevice>(devices.Count);
        foreach (var d in devices)
            if (seen.Add(d.Key)) unique.Add(d);

        long now = Environment.TickCount64;
        for (int i = 0; i < unique.Count; i++)
        {
            var d = unique[i];
            if (d.Percent >= 0)
            {
                _last[d.Key] = (d.Percent, now);
                continue;
            }
            // 已连接的蓝牙音箱可能不报告电量，不能把缺失值显示为休眠或上次的读数。
            if (d.Kind == BatteryKind.Speaker) continue;
            // 数值暂时读不到时沿用最近一次，标明「休眠」；超过 10 分钟就放弃旧值
            if (_last.TryGetValue(d.Key, out var old) && now - old.At <= GraceMs)
                unique[i] = new BatteryDevice
                {
                    Key = d.Key, Name = d.Name, Via = d.Via, Kind = d.Kind,
                    Percent = old.Percent, LevelText = d.LevelText, Detail = d.Detail,
                    Charging = d.Charging, Full = d.Full, Asleep = true,
                    Connected = d.Connected, Source = d.Source,
                };
        }

        string status = unique.Count == 0
            ? "未发现报告电量的设备"
            : string.Create(CultureInfo.InvariantCulture, $"{unique.Count} 台 · 蓝牙 {bt} / HID {hid} / 手柄 {xin}");

        return new BatterySnapshot
        {
            Devices = unique.ToArray(),
            Status = status,
            Detail = $"蓝牙 {bt} · HID {hid} · XInput {xin}",
            UpdatedMs = now,
            Scanned = devices.Count,
        };
    }

    /// <summary>演示数据：无设备时也能看到岛上排版。只由设置项显式开启，绝不参与提醒。</summary>
    private static BatterySnapshot Demo() => new()
    {
        Devices = new[]
        {
            new BatteryDevice { Key = "demo:headset", Name = "演示 · vivo TWS 3 Pro", Via = "Bluetooth LE", Kind = BatteryKind.Headset, Percent = 78, Source = "演示" },
            new BatteryDevice { Key = "demo:mouse", Name = "演示 · 无线鼠标", Via = "Bluetooth", Kind = BatteryKind.Mouse, Percent = 42, Charging = true, Source = "演示" },
            new BatteryDevice { Key = "demo:keyboard", Name = "演示 · 无线键盘", Via = "HID", Kind = BatteryKind.Keyboard, Percent = 15, Source = "演示" },
            new BatteryDevice { Key = "demo:pad", Name = "演示 · Xbox 手柄", Via = "Xbox Wireless", Kind = BatteryKind.Gamepad, Percent = 65, LevelText = "中", Source = "演示" },
        },
        Status = "演示模式（4 台示例设备）",
        Detail = "演示数据，不是真实读数",
        UpdatedMs = Environment.TickCount64,
        Scanned = 4,
    };
}
