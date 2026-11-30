using OpenCvSharp;
using PitchWise.App.Core.Playback;
using PitchWise.Foosball;

namespace PitchWise.App.Core.Foosball;

/// <summary>
/// Foosball frames for the playback loop: decoded from the recording, overlay from the session.
/// </summary>
/// <remarks>
/// Seeking in a long-GOP video can land near rather than on the requested frame, so the overlay is
/// picked by the timestamp of the frame actually decoded: picture and overlay always belong together,
/// even when the frame shown is a neighbour of the one asked for.
/// </remarks>
public sealed class FoosballFrameRenderer : IFrameRenderer, IDisposable
{
    private readonly VideoCapture _capture;
    private readonly FoosballOverlay _overlay;
    private int _next; // index the next sequential Read returns

    private FoosballFrameRenderer(VideoCapture capture, FoosballSession session)
    {
        _capture = capture;
        Session = session;
        _overlay = new FoosballOverlay(session);
        Fps = capture.Fps;
    }

    /// <summary>Opens a <c>foosball analyze</c> folder and the recording it points to.</summary>
    public static FoosballFrameRenderer Open(string folder)
    {
        var video = AnalysisFolder.Load(folder).Video;
        var capture = new VideoCapture(video);
        if (!capture.IsOpened())
        {
            capture.Dispose();
            throw new FileNotFoundException($"Could not open the recording {video}", video);
        }
        try
        {
            return new FoosballFrameRenderer(capture, FoosballSession.Open(folder, new Size(capture.FrameWidth, capture.FrameHeight)));
        }
        catch
        {
            capture.Dispose();
            throw;
        }
    }

    public FoosballSession Session { get; }

    /// <summary>Set from the UI thread, read by the loop's; a torn read costs one frame drawn with the old toggles.</summary>
    public FoosballOverlayOptions Options { get; set; } = new();

    /// <summary>Only the analysed part: past it there is nothing to draw.</summary>
    public int FrameCount => Session.Observations.Count;

    public double Fps { get; }

    public bool Render(int index, Mat destination)
    {
        if (index < 0 || index >= FrameCount) return false;
        if (index != _next) _capture.Set(VideoCaptureProperties.PosFrames, index);
        if (!_capture.Read(destination) || destination.Empty()) return false;
        _next = index + 1;

        var shown = Session.IndexAt(TimeSpan.FromMilliseconds(_capture.Get(VideoCaptureProperties.PosMsec)));
        _overlay.Draw(destination, shown, Options);
        return true;
    }

    public void Dispose() => _capture.Dispose();
}
