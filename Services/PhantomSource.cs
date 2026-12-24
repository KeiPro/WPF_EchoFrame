using EchoFrame.Models;

namespace EchoFrame.Services;

// Deterministic, simulated echoes. All frames are generated from the same seeded speckle pattern.
public sealed class PhantomSource
{
    public const int Width = 640;
    public const int Height = 480;
    public const int FrameCount = 180;
    public const int FramesPerSecond = 30;
    public const int PixelCount = Width * Height;

    private float[]? _texture;

    public void Fill(Sample sample, int frame, byte[] pixels)
    {
        Array.Clear(pixels);
        float[] texture = _texture ??= CreateSpeckle();
        float phase = frame * (2 * MathF.PI / FrameCount);
        float drift = MathF.Sin(phase);
        float pulse = MathF.Sin(phase * 2);
        float center = sample == Sample.PhantomA ? -0.13f : 0.18f;
        float depth = sample == Sample.PhantomA ? 0.56f : 0.63f;

        for (int y = 23; y < Height; y++)
        {
            float vertical = (y - 23) / 400f;
            float halfSpan = (y - 23) * 0.79f + 5;
            int left = Math.Max(0, (int)(320 - halfSpan));
            int right = Math.Min(Width - 1, (int)(320 + halfSpan));

            for (int x = left; x <= right; x++)
            {
                float lateral = (x - 320) / 330f;
                float radius = MathF.Sqrt(vertical * vertical + lateral * lateral * 0.58f);
                float edge = Math.Clamp((1.03f - radius) * 230, 0, 1);
                if (edge == 0)
                    continue;

                float curve = MathF.Cos(lateral * 4.3f + 0.8f) * 0.032f;
                float tissue = vertical + curve + drift * 0.007f;
                float layers = 12 * MathF.Sin(tissue * 21) + 8 * MathF.Sin(tissue * 52);
                float fascia = 53 * Ridge(tissue, 0.25f, 0.012f)
                             + 40 * Ridge(tissue, 0.39f, 0.015f)
                             + 28 * Ridge(tissue, 0.76f, 0.011f);

                float dx = (lateral - center - drift * 0.025f) / 0.26f;
                float dy = (vertical - depth - pulse * 0.012f) / 0.16f;
                float target = dx * dx + dy * dy;
                float signal = (64 + layers + fascia) * (1 - vertical * 0.38f);
                float scatter = texture[(y * Width) + x];
                signal += scatter * (28 + fascia * 0.44f);

                if (target < 0.96f)
                    signal *= 0.24f;
                signal += Ridge(target, 1, 0.15f) * (42 + scatter * 12);

                float second = (lateral + center * 1.9f) / 0.17f;
                signal += Ridge(second * second + (vertical - 0.45f) * (vertical - 0.45f) * 83, 1, 0.22f) * 38;
                pixels[y * Width + x] = (byte)Math.Clamp(signal * edge, 0, 255);
            }
        }
    }

    private static float Ridge(float value, float center, float width)
        => MathF.Max(0, 1 - MathF.Abs(value - center) / width);

    private static float[] CreateSpeckle()
    {
        var random = new Random(31);
        var values = new float[PixelCount];
        for (int y = 0; y < Height; y++)
        {
            float previous = 0;
            for (int x = 0; x < Width; x++)
            {
                float noise = random.NextSingle() + random.NextSingle() - 1;
                float above = y > 0 ? values[(y - 1) * Width + x] * 0.37f : 0;
                float value = above + previous * 0.28f + noise * 1.64f;
                values[y * Width + x] = value;
                previous = value;
            }
        }
        return values;
    }
}
