namespace EchoFrame.Models;

public enum Sample
{
    PhantomA,
    PhantomB
}

public readonly record struct ToneSettings(int Brightness, int Contrast, bool Smooth)
{
    public static ToneSettings Default => new(8, 18, false);
}

public readonly record struct RenderRequest(
    Sample Sample, int Frame, ToneSettings Tone, long Revision, long QueuedAt);
