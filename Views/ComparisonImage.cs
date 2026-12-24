using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using EchoFrame.Models;
using EchoFrame.Services;

namespace EchoFrame.Views;

internal static class ComparisonImage
{
    internal const int Margin = 24;
    internal const int ImageTop = 112;
    internal const int RightImageX = Margin * 2 + PhantomSource.Width;
    internal const int Width = RightImageX + PhantomSource.Width + Margin;
    internal const int Height = ImageTop + PhantomSource.Height + Margin;

    public static BitmapSource Create(BitmapSource original, BitmapSource adjusted, RenderRequest frame)
    {
        var visual = new DrawingVisual();
        using (DrawingContext drawing = visual.RenderOpen())
        {
            var background = new SolidColorBrush(Color.FromRgb(14, 24, 33));
            drawing.DrawRectangle(background, null, new Rect(0, 0, Width, Height));

            string sample = frame.Sample == Sample.PhantomA ? "Phantom A" : "Phantom B";
            Label(drawing, $"EchoFrame  /  {sample}  /  {frame.Frame + 1:000} 프레임", 25, Margin, 15);
            string smooth = frame.Tone.Smooth ? "켜짐" : "꺼짐";
            Label(drawing, $"합성 초음파  ·  밝기 {frame.Tone.Brightness:+0;-0;0}  ·  대비 {frame.Tone.Contrast:+0;-0;0}  ·  노이즈 완화 {smooth}",
                15, Margin, 52);
            Label(drawing, "원본", 16, Margin, 83);
            Label(drawing, "보정", 16, RightImageX, 83);
            drawing.DrawImage(original, new Rect(Margin, ImageTop, PhantomSource.Width, PhantomSource.Height));
            drawing.DrawImage(adjusted, new Rect(RightImageX, ImageTop, PhantomSource.Width, PhantomSource.Height));
        }

        var image = new RenderTargetBitmap(Width, Height, 96, 96, PixelFormats.Pbgra32);
        image.Render(visual);
        image.Freeze();
        return image;
    }

    private static void Label(DrawingContext drawing, string text, double size, double x, double y)
    {
        var label = new FormattedText(text, CultureInfo.GetCultureInfo("ko-KR"), FlowDirection.LeftToRight,
            new Typeface("Malgun Gothic"), size, Brushes.White, 1);
        drawing.DrawText(label, new Point(x, y));
    }
}
