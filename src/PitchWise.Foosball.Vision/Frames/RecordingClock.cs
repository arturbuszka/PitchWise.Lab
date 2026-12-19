namespace PitchWise.Foosball.Vision.Frames;

/// <summary>
/// Places camera frames in a recording with a fixed frame rate, so that a frame's position in the recording stays
/// its camera time. Without it the recording drifts: the camera's clock runs about 0.07% fast, 0.6 s in 15 minutes,
/// and every frame the camera loses would move all later ones.
/// </summary>
/// <param name="fps">Frame rate of the recording.</param>
/// <param name="tolerance">How far a frame may be from its place, in frames. Driver times jitter by almost half a
/// frame, so 0.5 (plain rounding) keeps leaving out and repeating frames for nothing: 3.7% of them on the recording
/// of 2026-12-19, against the 0.07% that 0.75 leaves out.</param>
public sealed class RecordingClock(double fps, double tolerance = 0.75)
{
    /// <summary>Places filled so far, frames and repeats together.</summary>
    public long Length { get; private set; }

    /// <summary>Takes the next frame's place.</summary>
    /// <param name="timestamp">The frame's time from the start of the match.</param>
    /// <param name="missing">Places to fill before this frame, with the one before it.</param>
    /// <returns>False when the recording is already past this time and the frame has to be left out.</returns>
    public bool Place(TimeSpan timestamp, out long missing)
    {
        missing = 0;
        var ahead = timestamp.TotalSeconds * fps - Length;
        if (ahead < -tolerance) return false;
        if (ahead > tolerance) missing = (long)Math.Ceiling(ahead - tolerance);
        Length += missing + 1;
        return true;
    }
}
