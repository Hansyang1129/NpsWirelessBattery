using System.Globalization;
using NotchPeninsula;
using NotchPeninsula.Plugins;
using SkiaSharp;

namespace Nansai.Nps.WirelessBattery;

/// <summary>点击岛上小条展开：设备逐行明细 + 采集状态。</summary>
internal sealed class BatteryDetailPage : IDetailPage
{
    private const float LayoutW = 440f;
    private const float Pad = 14f;
    private const float RowH = 38f;   // 名字 / 电量条 / 次行信息三层错开，不再挤成一团
    private const int MaxRows = 8;

    private readonly BatteryPlugin _plugin;
    public BatteryDetailPage(BatteryPlugin plugin) => _plugin = plugin;

    public TimeSpan AutoCollapseDelay => TimeSpan.FromSeconds(20);

    public float MeasureWidth() => LayoutW;
    public float MeasureHeight() => Pad * 2 + 22f + RowH * MaxRows + 30f;

    private static SKColor BarColor(int percent) => percent switch
    {
        >= 50 => new SKColor(0x20, 0xC9, 0xB5),
        >= 21 => new SKColor(0xEA, 0xB5, 0x4A),
        _ => new SKColor(0xEB, 0x53, 0x4C),
    };

    private static string Cut(string s, int max)
        => string.IsNullOrEmpty(s) ? "" : s.Length <= max ? s : s[..max] + "…";

    public void Draw(SKCanvas canvas, SKRect rect, WidgetFrame frame)
    {
        float layoutH = MeasureHeight();
        float scale = Math.Min(rect.Height / layoutH, 1f);
        if (float.IsNaN(scale) || scale <= 0f) scale = 1f;

        canvas.Save();
        canvas.Translate(rect.MidX, rect.MidY);
        canvas.Scale(scale);
        canvas.Translate(-LayoutW * 0.5f, -layoutH * 0.5f);

        byte alpha = frame.Alpha;
        var textColor = frame.Theme.TextColor.WithAlpha(alpha);
        var subColor = frame.Theme.SubTextColor.WithAlpha(alpha);
        bool light = frame.Theme.TextColor.Red * 299 + frame.Theme.TextColor.Green * 587
                     + frame.Theme.TextColor.Blue * 114 < 128_000;

        using var title = new SKPaint
        {
            IsAntialias = true, Typeface = FontConfig.Normal, TextSize = 14f, Color = textColor,
        };
        using var row = new SKPaint
        {
            IsAntialias = true, Typeface = FontConfig.Normal, TextSize = 11.5f, Color = textColor,
        };
        using var sub = new SKPaint
        {
            IsAntialias = true, Typeface = FontConfig.Normal, TextSize = 10.5f, Color = subColor,
        };
        using var icon = BatteryIcons.CreatePaint(textColor);
        using var barBg = new SKPaint { Color = subColor.WithAlpha((byte)(alpha / 5)) };
        using var barFg = new SKPaint();

        canvas.DrawText("无线设备电量 · 只读采集", Pad, Pad + 12f, title);

        var snap = _plugin.Snapshot;
        var devices = snap.Devices;
        int n = Math.Min(devices.Length, MaxRows);
        for (int i = 0; i < n; i++)
        {
            var d = devices[i];
            float y = Pad + 22f + RowH * i;
            bool low = !d.Charging && !d.Asleep && d.Percent >= 0 && d.Percent <= 20;
            row.Color = low ? new SKColor(235, 83, 76).WithAlpha(alpha) : textColor;
            BatteryIcons.Draw(canvas, d.Kind, Pad, y + 9.5f, 18f, icon);
            canvas.DrawText(Cut(d.Name, 22), Pad + 24f, y + 14f, row);
            string amount = d.AmountText + (d.Asleep && !d.Charging ? " 睡(上次)" : "");
            float width = row.MeasureText(amount);
            float left = LayoutW - Pad - Math.Max(52f, width + (d.Charging ? 14f : 0f));
            canvas.DrawText(amount, left, y + 14f, row);
            if (d.Charging) BatteryIcons.DrawBolt(canvas, left + width, y + 9.5f, 14f, icon);

            float barY = y + 19f;
            canvas.DrawRect(new SKRect(Pad + 24f, barY, LayoutW - Pad - 58f, barY + 2f), barBg);
            if (d.Percent > 0)
            {
                barFg.Color = BarColor(d.Percent).WithAlpha(alpha);
                canvas.DrawRect(new SKRect(Pad + 24f, barY,
                    Pad + 24f + (LayoutW - Pad * 2 - 82f) * Math.Clamp(d.Percent, 0, 100) / 100f, barY + 2f), barFg);
            }

            sub.Color = subColor;
            canvas.DrawText(Cut($"{d.Via} · {d.Source} · {d.Key}", 60), Pad + 24f, y + 32f, sub);
        }

        if (n == 0)
        {
            sub.Color = subColor;
            canvas.DrawText("未发现报告电量的设备。连接蓝牙鼠标 / 耳机后等下一拍；", Pad, Pad + 22f + 16f, sub);
            canvas.DrawText("或到「设置 → 蓝牙和设备」确认 Windows 自己能看到电量。", Pad, Pad + 22f + 34f, sub);
        }

        sub.Color = subColor;
        float foot = Pad + 22f + RowH * MaxRows + 10f;
        canvas.DrawText(Cut(snap.Status, 60), Pad, foot, sub);
        string stamp = snap.UpdatedMs == 0 ? "" : "采样于 " +
            TimeSpan.FromMilliseconds(Environment.TickCount64 - snap.UpdatedMs).ToString(@"mm\:ss", CultureInfo.InvariantCulture) + " 前";
        canvas.DrawText(Cut(stamp + (string.IsNullOrEmpty(snap.Detail) ? "" : " · " + snap.Detail), 60), Pad, foot + 15f, sub);

        canvas.Restore();
        _ = light; // 深浅色主题都用同一组语义色，保留判定供后续扩展
    }

    public WidgetHit HitTest(float x, float y, SKRect rect) => WidgetHit.None;
    public void OnAction(string? action, float x, float y) { }
}
