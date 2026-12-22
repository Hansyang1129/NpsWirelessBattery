using SkiaSharp;

namespace Nansai.Nps.WirelessBattery;

/// <summary>24×24 SVG 坐标。只缩放画布，复用宿主的 DPI 变换和前景色。</summary>
internal static class BatteryIcons
{
    private static readonly SKPath Headband = SKPath.ParseSvgPathData(
        "M3.4 14.4 C3.4 7.8 7.2 3.6 12 3.6 C16.8 3.6 20.6 7.8 20.6 14.4");
    private static readonly SKPath Bolt = SKPath.ParseSvgPathData(
        "M13.7 1.8 L4.8 13.6 H11 L10.3 22.2 L19.2 10.4 H13 Z");

    internal static SKPaint CreatePaint(SKColor color) => new()
    {
        IsAntialias = true, Color = color, StrokeCap = SKStrokeCap.Round,
        StrokeJoin = SKStrokeJoin.Round,
    };

    internal static void Draw(SKCanvas canvas, BatteryKind kind, float x, float cy, float size, SKPaint paint)
    {
        canvas.Save();
        canvas.Translate(x, cy - size / 2);
        canvas.Scale(size / 24f);
        paint.Style = SKPaintStyle.Stroke;
        paint.StrokeWidth = 1.6f;
        switch (kind)
        {
            case BatteryKind.Keyboard:
                canvas.DrawRoundRect(1.8f, 6.6f, 20.4f, 10.8f, 2.6f, 2.6f, paint);
                canvas.DrawLine(8.2f, 14.9f, 15.8f, 14.9f, paint);
                paint.Style = SKPaintStyle.Fill;
                for (int i = 0; i < 5; i++)
                    canvas.DrawCircle(5.2f + i * 3.4f, 10.6f, 0.85f, paint);
                break;
            case BatteryKind.Mouse:
                canvas.DrawRoundRect(7, 2.4f, 10, 19.2f, 5, 5, paint);
                canvas.DrawLine(12, 3, 12, 8.8f, paint);
                paint.StrokeWidth = 2.6f;
                canvas.DrawLine(12, 5.4f, 12, 7.4f, paint);
                break;
            case BatteryKind.Headset:
                canvas.DrawPath(Headband, paint);
                canvas.DrawRoundRect(1.6f, 13.6f, 4.2f, 6.4f, 2.1f, 2.1f, paint);
                canvas.DrawRoundRect(18.2f, 13.6f, 4.2f, 6.4f, 2.1f, 2.1f, paint);
                break;
            case BatteryKind.Gamepad:
                canvas.DrawRoundRect(1.6f, 7.6f, 20.8f, 8.8f, 4.4f, 4.4f, paint);
                paint.Style = SKPaintStyle.Fill;
                canvas.DrawCircle(7.6f, 12, 1.5f, paint);
                canvas.DrawCircle(16.4f, 12, 1.5f, paint);
                break;
            case BatteryKind.Speaker:
                canvas.DrawRoundRect(4.6f, 3.2f, 14.8f, 17.6f, 3.2f, 3.2f, paint);
                canvas.DrawRoundRect(3.2f, 6.4f, 2.6f, 11.2f, 1.3f, 1.3f, paint);
                canvas.DrawArc(new SKRect(8.6f, 6.6f, 17.4f, 17.4f), -55f, 110f, false, paint);
                canvas.DrawArc(new SKRect(6.6f, 4.4f, 19.4f, 19.6f), -50f, 100f, false, paint);
                break;
            case BatteryKind.Phone:
                canvas.DrawRoundRect(6, 2.4f, 12, 19.2f, 2.6f, 2.6f, paint);
                canvas.DrawLine(10.4f, 18.6f, 13.6f, 18.6f, paint);
                break;
            default:
                canvas.DrawRoundRect(2, 6.6f, 17.8f, 10.8f, 2.4f, 2.4f, paint);
                canvas.DrawLine(22.2f, 10.4f, 22.2f, 13.6f, paint);
                break;
        }
        canvas.Restore();
    }

    internal static void DrawBolt(SKCanvas canvas, float x, float cy, float size, SKPaint paint)
    {
        canvas.Save();
        canvas.Translate(x, cy - size / 2);
        canvas.Scale(size / 24f);
        paint.Style = SKPaintStyle.Fill;
        canvas.DrawPath(Bolt, paint);
        canvas.Restore();
    }
}
