using PitchWise.Engine;

namespace PitchWise.Foosball.Vision.Tracking;

/// <summary>Packs one tracked frame into the engine's input. Everything in it is in table metres.</summary>
public static class ObservationBuilder
{
    /// <param name="rods">One state per rod, in the order of <see cref="TableModel.Rods"/>, as <see cref="RodTracker"/> returns them.</param>
    /// <param name="timestamp">Frame time from the stream, which is also the match time.</param>
    public static FrameObservation Build(long frameIndex, TimeSpan timestamp, BallTrack ball, IReadOnlyList<RodState> rods)
    {
        var players = new List<PlayerObservation>();
        for (var r = 0; r < rods.Count; r++)
        {
            var rod = rods[r];
            // A rod of unknown position has no figures anywhere; inventing them would hand out possession.
            if (rod.Confidence <= 0) continue;
            for (var f = 0; f < rod.FigureYs.Count; f++)
                players.Add(new PlayerObservation(
                    FigureIdentity.Id(r, f), FigureIdentity.RoleOf(rod.Rod.Role), FigureIdentity.TeamOf(rod.Rod.Owner),
                    rod.Rod.X, rod.FigureYs[f], rod.Confidence));
        }
        // The raw observation, not the filtered state: WorldStateBuilder runs its own filter.
        return new FrameObservation(checked((int)frameIndex), timestamp.TotalSeconds, players, ball.Observation, NormalizedCoords: false);
    }
}
