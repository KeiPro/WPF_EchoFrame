using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using EchoFrame.Models;
using EchoFrame.Services;

namespace EchoFrame.ViewModels;

public sealed class ViewerViewModel : INotifyPropertyChanged, IDisposable
{
    private readonly FrameRenderer _renderer = new();
    private readonly BookmarkStore _bookmarkStore;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(12) };
    private readonly Stopwatch _playClock = new();
    private readonly WriteableBitmap _raw = CreateBitmap();
    private readonly WriteableBitmap _adjusted = CreateBitmap();
    private RenderRequest? _pending;
    private long _revision;
    private bool _rendering;
    private bool _disposed;
    private bool _playing;
    private int _playStart;
    private int _frame;
    private int _sample;
    private int _viewMode = 1;
    private int _brightness = ToneSettings.Default.Brightness;
    private int _contrast = ToneSettings.Default.Contrast;
    private bool _smooth;
    private double _latency;
    private string? _error;

    private IReadOnlyList<FrameBookmark> _bookmarks = Array.Empty<FrameBookmark>();
    private FrameBookmark? _selectedBookmark;
    private string _bookmarkNote = "";
    private string _bookmarkStatus = "";

    public ViewerViewModel() : this(BookmarkStore.DefaultPath) { }

    internal ViewerViewModel(string bookmarkPath)
    {
        _bookmarkStore = new BookmarkStore(bookmarkPath);
        AddBookmarkCommand = new RelayCommand(AddBookmark);
        OpenBookmarkCommand = new RelayCommand(OpenBookmark);
        RemoveBookmarkCommand = new RelayCommand(RemoveBookmark);
        try
        {
            _bookmarks = _bookmarkStore.Load();
        }
        catch (Exception error) when (IsBookmarkStorageError(error))
        {
            BookmarkStatus = "북마크 파일을 읽지 못했습니다.";
        }
        TogglePlayCommand = new RelayCommand(() => IsPlaying = !IsPlaying);
        PreviousCommand = new RelayCommand(() => Frame = Math.Max(0, Frame - 1));
        NextCommand = new RelayCommand(() => Frame = Math.Min(LastFrame, Frame + 1));
        ResetToneCommand = new RelayCommand(ResetTone);
        OriginalCommand = new RelayCommand(() => ViewMode = 0);
        AdjustedCommand = new RelayCommand(() => ViewMode = 1);
        CompareCommand = new RelayCommand(() => ViewMode = 2);
        _timer.Tick += AdvancePlayback;
        QueueFrame(interactive: true);
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    public event Action<RenderRequest, double>? FramePresented;
    public BitmapSource OriginalImage => _raw;
    public BitmapSource AdjustedImage => _adjusted;
    public ICommand TogglePlayCommand { get; }
    public ICommand PreviousCommand { get; }
    public ICommand NextCommand { get; }
    public ICommand ResetToneCommand { get; }
    public ICommand OriginalCommand { get; }
    public ICommand AdjustedCommand { get; }
    public ICommand CompareCommand { get; }
    public ICommand AddBookmarkCommand { get; }
    public ICommand OpenBookmarkCommand { get; }
    public ICommand RemoveBookmarkCommand { get; }
    public RenderRequest? DisplayedRequest { get; private set; }
    public IReadOnlyList<FrameBookmark> Bookmarks { get => _bookmarks; private set => Set(ref _bookmarks, value); }
    public int BookmarkNoteLimit => FrameBookmark.NoteLimit;
    public string BookmarkNote { get => _bookmarkNote; set => Set(ref _bookmarkNote, value); }
    public string BookmarkStatus { get => _bookmarkStatus; private set => Set(ref _bookmarkStatus, value); }
    public bool HasBookmarkSelection => SelectedBookmark is not null;
    public FrameBookmark? SelectedBookmark
    {
        get => _selectedBookmark;
        set
        {
            if (Set(ref _selectedBookmark, value))
                Notify(nameof(HasBookmarkSelection));
        }
    }

    public int LastFrame => PhantomSource.FrameCount - 1;
    public int PendingCount => _pending.HasValue ? 1 : 0;
    public bool HasFrame { get; private set; }
    public double LastLatency => _latency;
    public string LatencyLabel => HasFrame ? $"{_latency:F1} ms" : "—";
    public string StateLabel => _error ?? (IsPlaying ? "재생 중" : HasFrame ? "일시정지" : "준비 중");
    public string FrameLabel => $"{Frame + 1:000} / {PhantomSource.FrameCount:000}";
    public string TimeLabel => TimeSpan.FromSeconds(Frame / (double)PhantomSource.FramesPerSecond).ToString(@"mm\:ss\.ff");
    public string PlayLabel => IsPlaying ? "❚❚  일시정지" : "▶  재생";

    public int SampleIndex
    {
        get => _sample;
        set
        {
            if (value is < 0 or > 1 || !Set(ref _sample, value))
                return;
            IsPlaying = false;
            UpdateFrame(0);
            QueueFrame(interactive: true);
        }
    }

    public int Frame
    {
        get => _frame;
        set
        {
            IsPlaying = false;
            if (UpdateFrame(Math.Clamp(value, 0, LastFrame)))
                QueueFrame(interactive: true);
        }
    }

    public bool IsPlaying
    {
        get => _playing;
        set
        {
            if (!Set(ref _playing, value))
                return;
            if (value)
            {
                _playStart = Frame;
                _playClock.Restart();
                _timer.Start();
            }
            else
            {
                _timer.Stop();
                _playClock.Stop();
            }
            Notify(nameof(PlayLabel));
            Notify(nameof(StateLabel));
        }
    }

    public int ViewMode
    {
        get => _viewMode;
        private set
        {
            if (!Set(ref _viewMode, value))
                return;
            Notify(nameof(ShowOriginal));
            Notify(nameof(ShowAdjusted));
            Notify(nameof(IsOriginal));
            Notify(nameof(IsAdjusted));
            Notify(nameof(IsCompare));
        }
    }

    public bool IsOriginal => ViewMode == 0;
    public bool IsAdjusted => ViewMode == 1;
    public bool IsCompare => ViewMode == 2;
    public bool ShowOriginal => IsOriginal || IsCompare;
    public bool ShowAdjusted => IsAdjusted || IsCompare;

    public int Brightness
    {
        get => _brightness;
        set { if (Set(ref _brightness, Math.Clamp(value, -60, 60))) QueueFrame(interactive: true); }
    }

    public int Contrast
    {
        get => _contrast;
        set { if (Set(ref _contrast, Math.Clamp(value, -50, 100))) QueueFrame(interactive: true); }
    }

    public bool Smooth
    {
        get => _smooth;
        set { if (Set(ref _smooth, value)) QueueFrame(interactive: true); }
    }

    private void AddBookmark()
    {
        if (DisplayedRequest is not RenderRequest displayed)
        {
            BookmarkStatus = "영상이 준비되면 추가할 수 있습니다.";
            return;
        }

        string note = BookmarkNote.Trim();
        var bookmark = new FrameBookmark(Guid.NewGuid(), displayed.Sample, displayed.Frame, displayed.Tone,
            note[..Math.Min(note.Length, FrameBookmark.NoteLimit)]);
        if (UpdateBookmarks(() => _bookmarkStore.Add(bookmark), "북마크를 저장했습니다."))
            BookmarkNote = "";
    }

    private void OpenBookmark()
    {
        if (SelectedBookmark is not FrameBookmark bookmark)
            return;

        IsPlaying = false;
        Set(ref _sample, (int)bookmark.Sample, nameof(SampleIndex));
        UpdateFrame(bookmark.Frame);
        Set(ref _brightness, bookmark.Tone.Brightness, nameof(Brightness));
        Set(ref _contrast, bookmark.Tone.Contrast, nameof(Contrast));
        Set(ref _smooth, bookmark.Tone.Smooth, nameof(Smooth));
        QueueFrame(interactive: true);
        BookmarkStatus = $"{bookmark.FrameLabel}로 이동했습니다.";
    }

    private void RemoveBookmark()
    {
        if (SelectedBookmark is FrameBookmark bookmark)
            UpdateBookmarks(() => _bookmarkStore.Remove(bookmark.Id), "북마크를 삭제했습니다.");
    }

    private bool UpdateBookmarks(Func<List<FrameBookmark>> change, string success)
    {
        try
        {
            Bookmarks = change();
            SelectedBookmark = null;
            BookmarkStatus = success;
            return true;
        }
        catch (Exception error) when (IsBookmarkStorageError(error))
        {
            BookmarkStatus = "북마크를 저장하지 못했습니다. 잠시 후 다시 시도하세요.";
            return false;
        }
    }

    private static bool IsBookmarkStorageError(Exception error) =>
        error is IOException or UnauthorizedAccessException or JsonException;

    private void ResetTone()
    {
        Set(ref _brightness, ToneSettings.Default.Brightness, nameof(Brightness));
        Set(ref _contrast, ToneSettings.Default.Contrast, nameof(Contrast));
        Set(ref _smooth, ToneSettings.Default.Smooth, nameof(Smooth));
        QueueFrame(interactive: true);
    }

    private void AdvancePlayback(object? sender, EventArgs e)
    {
        int elapsedFrames = (int)(_playClock.Elapsed.TotalSeconds * PhantomSource.FramesPerSecond);
        if (UpdateFrame((_playStart + elapsedFrames) % PhantomSource.FrameCount))
            QueueFrame(interactive: false);
    }

    private bool UpdateFrame(int frame)
    {
        if (!Set(ref _frame, frame, nameof(Frame)))
            return false;
        Notify(nameof(FrameLabel));
        Notify(nameof(TimeLabel));
        return true;
    }

    private void QueueFrame(bool interactive)
    {
        if (_disposed)
            return;
        // Playback can skip elapsed frames. An explicit user change invalidates older work.
        if (interactive)
            _revision++;
        _pending = new RenderRequest((Sample)SampleIndex, Frame,
            new ToneSettings(Brightness, Contrast, Smooth), _revision, Stopwatch.GetTimestamp());
        if (!_rendering)
            _ = DrainFramesAsync();
    }

    private async Task DrainFramesAsync()
    {
        _rendering = true;
        try
        {
            var rect = new Int32Rect(0, 0, PhantomSource.Width, PhantomSource.Height);
            while (!_disposed && _pending is RenderRequest request)
            {
                _pending = null;
                var buffers = await Task.Run(() => _renderer.Render(request));
                // The continuation returns to the WPF dispatcher.
                if (_disposed || request.Revision != _revision)
                    continue;

                _raw.WritePixels(rect, buffers.Raw, PhantomSource.Width, 0);
                _adjusted.WritePixels(rect, buffers.Adjusted, PhantomSource.Width, 0);
                DisplayedRequest = request;
                _latency = Stopwatch.GetElapsedTime(request.QueuedAt).TotalMilliseconds;
                HasFrame = true;
                _error = null;
                Notify(nameof(LatencyLabel));
                Notify(nameof(StateLabel));
                FramePresented?.Invoke(request, _latency);
            }
        }
        catch (Exception exception)
        {
            Debug.WriteLine(exception);
            _pending = null;
            _error = "영상 처리 오류 · 프레임을 다시 선택하세요";
            IsPlaying = false;
            Notify(nameof(StateLabel));
        }
        finally
        {
            _rendering = false;
        }
    }

    public void Dispose()
    {
        _disposed = true;
        _timer.Stop();
        _timer.Tick -= AdvancePlayback;
        _pending = null;
    }

    private static WriteableBitmap CreateBitmap() =>
        new(PhantomSource.Width, PhantomSource.Height, 96, 96, PixelFormats.Gray8, null);

    private bool Set<T>(ref T field, T value, [CallerMemberName] string? property = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
            return false;
        field = value;
        Notify(property);
        return true;
    }

    private void Notify([CallerMemberName] string? property = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property));
}
