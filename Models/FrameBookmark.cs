namespace EchoFrame.Models;

public sealed record FrameBookmark(Guid Id, Sample Sample, int Frame, ToneSettings Tone, string Note)
{
    public const int NoteLimit = 60;
    public string ClipName => Sample == Sample.PhantomA ? "Phantom A" : "Phantom B";
    public string FrameLabel => $"{ClipName} · {Frame + 1:000} 프레임";
}
