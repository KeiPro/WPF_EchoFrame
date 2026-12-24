using EchoFrame.Models;

namespace EchoFrame.Services;

// The view model calls this from one worker at a time. The UI copies both arrays
// to its bitmaps before starting the next worker.
public sealed class FrameRenderer
{
    private readonly PhantomSource _source = new();
    private readonly byte[] _raw = new byte[PhantomSource.PixelCount];
    private readonly byte[] _adjusted = new byte[PhantomSource.PixelCount];
    private (Sample Sample, int Frame)? _lastFrame;

    public (byte[] Raw, byte[] Adjusted) Render(RenderRequest request)
    {
        var key = (request.Sample, request.Frame);
        if (_lastFrame != key)
        {
            _source.Fill(request.Sample, request.Frame, _raw);
            _lastFrame = key;
        }
        ToneProcessor.Apply(_raw, _adjusted, request.Tone);
        return (_raw, _adjusted);
    }
}
