using NotchPeninsula;
using NotchPeninsula.Plugins;
using SkiaSharp;

namespace Nansai.Nps.WirelessBattery;

/// <summary>
/// 岛上小条：按图标、电量和充电状态测宽，多个设备共用一道细边框。
/// </summary>
internal sealed class BatteryWidget : IWidget
{
    private const float Padding = 6f;
    private const float Gap = 8f;
    private const float IconSize = 18f;
    private const float TextGap = 2f;
    private const float BoltSize = 14f;
    private const float TextSize = 12.5f;

    private readonly BatteryPlugin _plugin;
    private readonly BatteryDetailPage _detail;

    public BatteryWidget(BatteryPlugin plugin)
    {
        _plugin = plugin;
        _detail = new BatteryDetailPage(plugin);
    }

    public string Id => BatteryPlugin.WidgetIdValue;
    public string DisplayName => "无线设备电量";
    public IDetailPage? DetailPage => _detail;

    private static SKPaint CreateText() => new()
    {
        IsAntialias = true, Typeface = FontConfig.Normal, TextSize = TextSize,
    };

    private static string Label(BatteryDevice d)
        => d.Asleep && !d.Charging ? d.AmountText + "睡" : d.AmountText;

    private static float Measure(ReadOnlySpan<BatteryDevice> devices, SKPaint text)
    {
        if (devices.IsEmpty) return 0;
        float width = 2 * Padding + (devices.Length - 1) * Gap;
        foreach (var d in devices)
            width += IconSize + TextGap + text.MeasureText(Label(d)) + (d.Charging ? BoltSize : 0);
        return MathF.Ceiling(width);
    }

    public float MeasureWidth(float availableHeight)
    {
        if (!_plugin.Visible) return 0;
        var devices = _plugin.Snapshot.Devices;
        using var text = CreateText();
        return Measure(devices.AsSpan(0, Math.Min(_plugin.MaxCells, devices.Length)), text);
    }

    public void Draw(SKCanvas canvas, SKRect rect, WidgetFrame frame)
    {
        if (!_plugin.Visible || rect.Width <= 0 || rect.Height <= 0) return;
        byte alpha = frame.Alpha;
        var devices = _plugin.Snapshot.Devices;
        int n = Math.Min(_plugin.MaxCells, devices.Length);
        if (n == 0) return;

        using var text = CreateText();
        float width = Measure(devices.AsSpan(0, n), text);
        // 宿主重测前可能仍给出旧宽度。优先保留完整的前几台，避免把所有设备压成一团。
        while (n > 1 && rect.Width < width * 0.8f)
            width = Measure(devices.AsSpan(0, --n), text);
        float scale = Math.Min(1f, Math.Min(rect.Width / width, rect.Height / 22f));
        float cy = Math.Clamp(frame.TextOffsetY, -1f, 1f);
        var bounds = new SKRect();
        text.MeasureText("100%", ref bounds);
        float baseline = cy - bounds.MidY;

        var foreground = frame.Theme.TextColor.WithAlpha(alpha);
        using var icon = BatteryIcons.CreatePaint(foreground);
        using var border = new SKPaint
        {
            IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1f,
            Color = frame.Theme.TextColor.WithAlpha((byte)(alpha / 10)),
        };

        canvas.Save();
        canvas.Translate(rect.MidX - width * scale / 2f, rect.MidY);
        canvas.Scale(scale);
        canvas.DrawRoundRect(new SKRect(0.5f, -10.5f, width - 0.5f, 10.5f), 6f, 6f, border);
        float x = Padding;
        for (int i = 0; i < n; i++)
        {
            var d = devices[i];
            BatteryIcons.Draw(canvas, d.Kind, x, cy, IconSize, icon);
            x += IconSize + TextGap;

            bool low = !d.Charging && !d.Asleep && d.Percent >= 0 && d.Percent <= 20;
            text.Color = low ? new SKColor(235, 83, 76).WithAlpha(alpha) : foreground;
            string label = Label(d);
            canvas.DrawText(label, x, baseline, text);
            x += text.MeasureText(label);
            if (d.Charging)
            {
                BatteryIcons.DrawBolt(canvas, x, cy, BoltSize, icon);
                x += BoltSize;
            }
            x += Gap;
        }
        canvas.Restore();
    }

    public WidgetHit HitTest(float x, float y, SKRect rect)
        => _plugin.Visible && x >= 0 && x <= rect.Width && y >= 0 && y <= rect.Height
            ? new WidgetHit("open")
            : WidgetHit.None;

    public void OnLeftClick(string? action, float x, float y)
    {
        if (action == "open") _plugin.Host?.OpenDetailPage(Id);
    }

    public void OnRightClick() => _plugin.Host?.OpenDetailPage(Id);
    public void OnActivate(IPluginHost host) { }
    public void OnDeactivate() { }
}
