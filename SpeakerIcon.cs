using SkiaSharp;

namespace Nansai.Nps.WirelessBattery;

internal static class SpeakerIcon
{
    internal static void Draw(SKCanvas canvas, float x, float cy, float size, SKColor color)
    {
        using var paint = new SKPaint
        {
            IsAntialias = true, Color = color, Style = SKPaintStyle.Stroke, StrokeWidth = 1.6f,
        };
        canvas.Save();
        canvas.Translate(x, cy - size / 2);
        canvas.Scale(size / 24f);
        canvas.DrawRoundRect(3.2f, 6.2f, 17.6f, 11.6f, 3.2f, 3.2f, paint);
        canvas.DrawCircle(9, 12, 2.6f, paint);
        paint.Style = SKPaintStyle.Fill;
        canvas.DrawCircle(15.8f, 12, 1.4f, paint);
        canvas.Restore();
    }
}
