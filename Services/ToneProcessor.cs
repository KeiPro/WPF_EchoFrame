using EchoFrame.Models;

namespace EchoFrame.Services;

public static class ToneProcessor
{
    public static void Apply(byte[] source, byte[] destination, ToneSettings settings)
    {
        Span<byte> lookup = stackalloc byte[256];
        double scale = 1 + settings.Contrast / 100.0;
        lookup[0] = 0; // Keep the area outside the sector black.
        for (int i = 1; i < lookup.Length; i++)
            lookup[i] = (byte)Math.Clamp((i - 128) * scale + 128 + settings.Brightness, 0, 255);

        if (settings.Smooth)
        {
            SmoothAndApply(source, destination, lookup);
            return;
        }
        for (int i = 0; i < source.Length; i++)
            destination[i] = lookup[source[i]];
    }

    private static void SmoothAndApply(byte[] source, byte[] destination, ReadOnlySpan<byte> lookup)
    {
        int width = PhantomSource.Width;
        for (int y = 0; y < PhantomSource.Height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                int index = y * width + x;
                int center = source[index];
                if (center == 0 || x == 0 || x == width - 1 || y == 0 || y == PhantomSource.Height - 1)
                {
                    destination[index] = lookup[center];
                    continue;
                }
                int average = (4 * center + source[index - 1] + source[index + 1]
                    + source[index - width] + source[index + width]) / 8;
                destination[index] = lookup[average];
            }
        }
    }
}
