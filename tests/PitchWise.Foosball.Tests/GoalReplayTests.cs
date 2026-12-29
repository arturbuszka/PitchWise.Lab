using PitchWise.Foosball.Host;

namespace PitchWise.Foosball.Tests;

public sealed class GoalReplayTests
{
    private const string Match = "2026-12-29_20-00-00";
    private static readonly LiveOptions Options = LiveOptions.Load(Path.Combine(AppContext.BaseDirectory, "live.json"));

    [Theory]
    [InlineData(26, 31, 3, 4.5)] // 4 s before the goal to 1 s after it
    [InlineData(29.4, 31, 0, 1.1)] // the match began just before the goal
    [InlineData(26, 30.3, 3, 4.3)] // and ended just after it
    public void ShowsTheGoalAsFarAsTheClipGoes(double clipFrom, double clipTo, double from, double to)
    {
        var replay = GoalReplay.Of(new GoalClip(2, 30, TableSide.Right, "goal-02.mp4", clipFrom, clipTo), Match, Options);

        Assert.Equal(new GoalReplay($"clips/{Match}/2", from, to, 0.25, TableSide.Right), replay);
    }
}
