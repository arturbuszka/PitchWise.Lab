namespace PitchWise.Foosball.Vision.Frames;

/// <summary>How a set of times spreads, in milliseconds.</summary>
public sealed record Spread(double P50, double P99, double Max)
{
    /// <summary>Null for no values. Sorts the list.</summary>
    public static Spread? Of(List<double> values)
    {
        if (values.Count == 0) return null;
        values.Sort();
        return new Spread(values[(int)(0.5 * (values.Count - 1))], values[(int)(0.99 * (values.Count - 1))], values[^1]);
    }
}

/// <summary>How the camera kept up during a match, from <see cref="LiveFrameSource"/>.</summary>
/// <param name="Frames">Frames the camera gave.</param>
/// <param name="Dropped">Frames missing between them, by their timestamps: lost before they reached the program.</param>
/// <param name="DroppedAt">Second of the match, from the camera's first frame, and frames lost in it; only seconds with losses.</param>
/// <param name="Decode">Decoding the camera's JPEG; null when the source does not say.</param>
/// <param name="Arrival">From the frame's capture to the camera thread having it decoded, which must stay under a frame period
/// or frames pile up in the driver; null without capture times.</param>
public sealed record CameraReport(long Frames, long Dropped, IReadOnlyDictionary<int, long> DroppedAt, Spread? Decode, Spread? Arrival);
