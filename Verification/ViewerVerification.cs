using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using EchoFrame.Models;
using EchoFrame.Services;
using EchoFrame.Views;

namespace EchoFrame.Verification;

internal static class ViewerVerification
{
    private const double LatencyGoalMs = 50;
    private const double PlaybackGoalFps = 27;
    private const double AllocationReductionGoal = 95;

    public static async Task<int> RunAsync(MainWindow window, string directory)
    {
        Directory.CreateDirectory(directory);
        var viewer = window.Viewer;
        RenderRequest last = default;
        viewer.FramePresented += (request, _) => last = request;
        await WaitUntil(() => viewer.HasFrame);
        // Warm the worker and presentation path before measuring.
        window.SmoothToggle.SetCurrentValue(CheckBox.IsCheckedProperty, true);
        await WaitUntil(() => last.Tone.Smooth);

        var commits = new List<RenderRequest>();
        void RecordFrame(RenderRequest request, double _) => commits.Add(request);
        viewer.FramePresented += RecordFrame;
        var run = Stopwatch.StartNew();
        var playButton = new System.Windows.Automation.Peers.ButtonAutomationPeer(window.PlayButton);
        var invoke = (System.Windows.Automation.Provider.IInvokeProvider)
            playButton.GetPattern(System.Windows.Automation.Peers.PatternInterface.Invoke);
        invoke.Invoke();
        await WaitUntil(() => viewer.IsPlaying);
        await Task.Delay(TimeSpan.FromSeconds(6.1));
        invoke.Invoke();
        await WaitUntil(() => !viewer.IsPlaying);
        run.Stop();
        viewer.FramePresented -= RecordFrame;
        double playbackFps = commits.Count / run.Elapsed.TotalSeconds;

        var samples = new List<double>();
        void RecordLatency(RenderRequest request, double latency)
        {
            if (request.Tone.Brightness == viewer.Brightness)
                samples.Add(latency);
        }

        // Use the bound WPF control. The observation ends when WritePixels returns.
        viewer.FramePresented += RecordLatency;
        for (int i = 0; i < 40; i++)
        {
            int expected = i % 2 == 0 ? 20 : -20;
            window.BrightnessSlider.SetCurrentValue(Slider.ValueProperty, (double)expected);
            await WaitUntil(() => last.Tone.Brightness == expected);
        }
        viewer.FramePresented -= RecordLatency;
        if (samples.Count != 40)
            throw new InvalidOperationException($"Expected 40 latency samples, got {samples.Count}.");
        samples.Sort();
        double p95 = samples[(int)Math.Ceiling(samples.Count * 0.95) - 1];

        window.SamplePicker.SetCurrentValue(ComboBox.SelectedIndexProperty, 1);
        window.Timeline.SetCurrentValue(Slider.ValueProperty, 73d);
        await WaitUntil(() => last.Sample == Sample.PhantomB && last.Frame == 73);
        bool seekAndSamplePassed = viewer.SampleIndex == 1 && viewer.Frame == 73 && !viewer.IsPlaying;

        int maxPending = 0;
        bool staleCommit = false;
        void CheckStale(RenderRequest request, double _) =>
            staleCommit |= request.Tone.Brightness != viewer.Brightness;

        viewer.FramePresented += CheckStale;
        for (int i = 0; i < 90; i++)
        {
            window.BrightnessSlider.SetCurrentValue(Slider.ValueProperty, (double)(i - 45));
            maxPending = Math.Max(maxPending, viewer.PendingCount);
        }
        await WaitUntil(() => last.Tone.Brightness == 44);
        viewer.FramePresented -= CheckStale;
        bool coalescingPassed = maxPending == 1 && !staleCommit;

        viewer.ResetToneCommand.Execute(null);
        await WaitUntil(() => last.Tone == ToneSettings.Default);
        string exported = Path.Combine(directory, "verification-frame.png");
        MainWindow.SavePng(viewer.AdjustedImage, exported);
        bool pngPassed;
        using (var stream = File.OpenRead(exported))
        {
            var decoded = BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            var originalPixels = new byte[PhantomSource.PixelCount];
            var savedPixels = new byte[PhantomSource.PixelCount];
            viewer.AdjustedImage.CopyPixels(originalPixels, PhantomSource.Width, 0);
            decoded.CopyPixels(savedPixels, PhantomSource.Width, 0);
            pngPassed = decoded.PixelWidth == PhantomSource.Width && decoded.PixelHeight == PhantomSource.Height
                        && originalPixels.AsSpan().SequenceEqual(savedPixels)
                        && savedPixels.Max() > 80;
        }

        var allocation = MeasureAllocation();
        bool passed = playbackFps >= PlaybackGoalFps && p95 <= LatencyGoalMs &&
                      allocation.ReductionPercent >= AllocationReductionGoal && allocation.EqualPixels &&
                      seekAndSamplePassed && coalescingPassed && pngPassed;

        window.SamplePicker.SetCurrentValue(ComboBox.SelectedIndexProperty, 0);
        window.Timeline.SetCurrentValue(Slider.ValueProperty, 67d);
        window.BrightnessSlider.SetCurrentValue(Slider.ValueProperty, 18d);
        window.ContrastSlider.SetCurrentValue(Slider.ValueProperty, 36d);
        window.SmoothToggle.SetCurrentValue(CheckBox.IsCheckedProperty, true);
        viewer.CompareCommand.Execute(null);
        await WaitUntil(() => last.Sample == Sample.PhantomA && last.Frame == 67 && last.Tone.Smooth);
        const string note = "어두운 영역의 경계 비교";
        window.BookmarkNoteBox.SetCurrentValue(TextBox.TextProperty, note);
        int bookmarkCount = viewer.Bookmarks.Count;
        Invoke(window.AddBookmarkButton);
        await WaitUntil(() => viewer.Bookmarks.Count == bookmarkCount + 1);
        var bookmark = viewer.Bookmarks[0];
        var store = new BookmarkStore(Path.Combine(directory, "bookmarks.json"));
        bool persisted = store.Load().FirstOrDefault() == bookmark &&
            bookmark.Note == note && bookmark.Sample == Sample.PhantomA && bookmark.Frame == 67 &&
            bookmark.Tone == new ToneSettings(18, 36, true);
        using (var freshViewer = new ViewModels.ViewerViewModel(Path.Combine(directory, "bookmarks.json")))
            persisted &= freshViewer.Bookmarks.FirstOrDefault() == bookmark;

        window.SamplePicker.SetCurrentValue(ComboBox.SelectedIndexProperty, 1);
        window.Timeline.SetCurrentValue(Slider.ValueProperty, 14d);
        viewer.ResetToneCommand.Execute(null);
        await WaitUntil(() => last.Sample == Sample.PhantomB && last.Frame == 14 && last.Tone == ToneSettings.Default);
        window.BookmarkList.SetCurrentValue(ListBox.SelectedItemProperty, bookmark);
        Invoke(window.OpenBookmarkButton);
        await WaitUntil(() => last.Sample == bookmark.Sample && last.Frame == bookmark.Frame && last.Tone == bookmark.Tone);
        bool bookmarkRestorePassed = viewer.SampleIndex == 0 && viewer.Frame == 67 && viewer.Brightness == 18 &&
            viewer.Contrast == 36 && viewer.Smooth && !viewer.IsPlaying;

        string comparisonPath = Path.Combine(directory, "EchoFrame-Comparison.png");
        MainWindow.SavePng(window.CreateComparison(last), comparisonPath);
        bool comparisonPassed;
        using (var stream = File.OpenRead(comparisonPath))
        {
            var decoded = BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            comparisonPassed = decoded.PixelWidth == ComparisonImage.Width && decoded.PixelHeight == ComparisonImage.Height &&
                RegionMatches(decoded, ComparisonImage.Margin, viewer.OriginalImage) &&
                RegionMatches(decoded, ComparisonImage.RightImageX, viewer.AdjustedImage);
        }

        await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        window.Capture(Path.Combine(directory, "EchoFrame.png"));

        Invoke(window.RemoveBookmarkButton);
        await WaitUntil(() => viewer.Bookmarks.Count == bookmarkCount);
        bool bookmarkDeletePassed = store.Load().All(item => item.Id != bookmark.Id);
        passed &= persisted && bookmarkRestorePassed && bookmarkDeletePassed && comparisonPassed;

        var report = new
        {
            Passed = passed,
            Runtime = RuntimeInformation.FrameworkDescription,
            OS = RuntimeInformation.OSDescription,
            LogicalProcessors = Environment.ProcessorCount,
            FrameSize = "640x480 Gray8",
            Playback = new { Frames = commits.Count, Seconds = run.Elapsed.TotalSeconds, Fps = playbackFps, GoalFps = PlaybackGoalFps },
            Slider = new { P95Ms = p95, MaxMs = samples[^1], GoalMs = LatencyGoalMs, SamplesMs = samples },
            Allocation = new { allocation.Allocating, allocation.Reuse, allocation.ReductionPercent, allocation.EqualPixels },
            AllocationGoalPercent = AllocationReductionGoal,
            SeekAndSamplePassed = seekAndSamplePassed,
            CoalescingPassed = coalescingPassed,
            MaximumPending = maxPending,
            PngRoundTripPassed = pngPassed,
            BookmarkPersistedAndReloaded = persisted,
            BookmarkRestorePassed = bookmarkRestorePassed,
            BookmarkDeletePassed = bookmarkDeletePassed,
            ComparisonPngPixelsPassed = comparisonPassed
        };
        File.WriteAllText(Path.Combine(directory, "benchmark.json"),
            JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
        return passed ? 0 : 2;
    }

    private static void Invoke(Button button)
    {
        var peer = new ButtonAutomationPeer(button);
        ((IInvokeProvider)peer.GetPattern(PatternInterface.Invoke)).Invoke();
    }

    private static bool RegionMatches(BitmapSource composite, int x, BitmapSource source)
    {
        const int stride = PhantomSource.Width * 4;
        var actual = new byte[stride * PhantomSource.Height];
        var expected = new byte[actual.Length];
        var compositeBgra = new FormatConvertedBitmap(composite, PixelFormats.Bgra32, null, 0);
        var sourceBgra = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
        compositeBgra.CopyPixels(new Int32Rect(x, ComparisonImage.ImageTop, PhantomSource.Width, PhantomSource.Height),
            actual, stride, 0);
        sourceBgra.CopyPixels(expected, stride, 0);
        return actual.AsSpan().SequenceEqual(expected);
    }

    private static (long Allocating, long Reuse, double ReductionPercent, bool EqualPixels) MeasureAllocation()
    {
        var source = new byte[PhantomSource.PixelCount];
        new PhantomSource().Fill(Sample.PhantomA, 73, source);
        var reuseBuffer = new byte[PhantomSource.PixelCount];
        var settings = new ToneSettings(14, 26, true);
        ToneProcessor.Apply(source, reuseBuffer, settings);

        const int iterations = 120;
        var baseline = Array.Empty<byte>();
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < iterations; i++)
        {
            baseline = new byte[PhantomSource.PixelCount];
            ToneProcessor.Apply(source, baseline, settings);
        }
        long allocating = GC.GetAllocatedBytesForCurrentThread() - before;

        before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < iterations; i++)
            ToneProcessor.Apply(source, reuseBuffer, settings);
        long reuse = GC.GetAllocatedBytesForCurrentThread() - before;
        return (allocating, reuse, (allocating - reuse) * 100.0 / allocating,
            baseline.AsSpan().SequenceEqual(reuseBuffer));
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        var clock = Stopwatch.StartNew();
        while (!condition())
        {
            if (clock.Elapsed > TimeSpan.FromSeconds(5))
                throw new TimeoutException("The expected viewer state was not reached.");
            await Task.Delay(8);
        }
    }
}
