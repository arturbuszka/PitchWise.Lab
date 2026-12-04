using System.Globalization;
using System.Text.Json.Serialization;
using PitchWise.Engine;

namespace PitchWise.Foosball;

/// <summary>When a ball past the goal line counts as a goal, read from the <c>goal</c> section of <c>rules.json</c>.</summary>
/// <param name="GoalLineMargin">The ball's centre this far in front of the goal line (metres) has crossed it, as in <see cref="ShotOptions"/>.</param>
/// <param name="GoalMouthMargin">Beyond each goal post that still counts as in the goal mouth, in metres.</param>
/// <param name="HoldSeconds">How long a crossed ball must stay off the table. On the test table a goal sits in the goal's
/// shallow pocket for 0.6-1.3 s; a bounce at the post, a ball over the goal or a hand is back within 0.16 s.</param>
/// <param name="ReturnDistance">A ball measured this far in front of the line (metres) is back on the table: no goal.</param>
/// <param name="RearmDistance">After a goal, the ball must come this far back onto the table before that goal counts again,
/// or a ball lying in the pocket and lifted out would score twice.</param>
/// <param name="ScorerSeconds">A shot of the scoring player that started at most this long before the crossing is the goal's author.</param>
public sealed record GoalOptions(
    [property: JsonRequired] double GoalLineMargin,
    [property: JsonRequired] double GoalMouthMargin,
    [property: JsonRequired] double HoldSeconds,
    [property: JsonRequired] double ReturnDistance,
    [property: JsonRequired] double RearmDistance,
    [property: JsonRequired] double ScorerSeconds)
{
    public static GoalOptions Load(string path)
    {
        var options = RulesFile.Load(path).Goal;
        if (options.GoalMouthMargin < 0 || options.HoldSeconds < 0 || options.ScorerSeconds < 0)
            throw new InvalidDataException($"{path}: goal margins and times must not be negative");
        if (options.ReturnDistance <= options.GoalLineMargin || options.RearmDistance < options.ReturnDistance)
            throw new InvalidDataException(
                $"{path}: goal distances must satisfy goalLineMargin < returnDistance <= rearmDistance");
        return options;
    }
}

/// <param name="Seconds">When the ball's centre first crossed the goal line.</param>
/// <param name="Scorer">The player who scored: Left scores at x = Length, Right at x = 0.</param>
/// <param name="FigureId">Author, see <see cref="FigureIdentity"/>; null without a shot of the scorer just before.</param>
/// <param name="ShotKmh">The author's shot speed.</param>
public sealed record Goal(double Seconds, TableSide Scorer, int? FigureId, int? RodIndex, double? ShotKmh);

/// <summary>
/// A goal seen from above: the measured ball crosses the goal line within the goal mouth and does not come back
/// onto the table for <see cref="GoalOptions.HoldSeconds"/>. A lost ball does not cancel it, so a goal into a
/// deep goal (the ball vanishes) counts as well. The author is the scorer's latest shot from <see cref="ShotRule"/>,
/// whatever its outcome: a soft shot that stopped at the goalkeeper and rolled in was judged Blocked.
/// </summary>
/// <remarks>
/// The shot rule must run first on each frame: a shot crossing the line is finished on that frame, and the goal
/// is only declared <see cref="GoalOptions.HoldSeconds"/> later, so its author is known by then.
/// </remarks>
public sealed class GoalRule(GoalOptions options, ShotRule shots, TableModel table) : IGameRule
{
    private readonly List<Goal> _goals = [];
    private (TableSide Scorer, double Crossing)? _candidate;
    private bool _leftArmed = true, _rightArmed = true;

    public string Name => GameEventType.Goal;

    public IReadOnlyList<Goal> Goals => _goals;

    public IEnumerable<GameEvent> OnFrame(WorldState state)
    {
        var t = state.TimestampSeconds;
        var ball = state.Ball;
        if (ball.Confidence > 0 && !ball.Interpolated)
        {
            if (_candidate is { } back && InFront(ball.X, back.Scorer) > options.ReturnDistance) _candidate = null;
            if (InFront(ball.X, TableSide.Left) > options.RearmDistance) _leftArmed = true;
            if (InFront(ball.X, TableSide.Right) > options.RearmDistance) _rightArmed = true;

            if (_candidate is null)
                foreach (var side in (ReadOnlySpan<TableSide>)[TableSide.Left, TableSide.Right])
                    if (Armed(side) && InFront(ball.X, side) <= options.GoalLineMargin
                        && Math.Abs(ball.Y - table.Width / 2) <= table.GoalWidth / 2 + options.GoalMouthMargin)
                        _candidate = (side, t);
        }

        if (_candidate is not { } candidate || t - candidate.Crossing < options.HoldSeconds) return [];
        _candidate = null;
        if (candidate.Scorer == TableSide.Left) _leftArmed = false;
        else _rightArmed = false;
        return [Score(candidate.Scorer, candidate.Crossing)];
    }

    private GameEvent Score(TableSide scorer, double crossing)
    {
        var shot = shots.Shots.LastOrDefault(s => s.Side == scorer
            && s.StartSeconds <= crossing && s.StartSeconds >= crossing - options.ScorerSeconds);
        _goals.Add(new Goal(crossing, scorer, shot?.FigureId, shot?.RodIndex, shot?.Kmh));
        var label = scorer == TableSide.Left ? "L goal" : "R goal";
        if (shot is not null) label += string.Create(CultureInfo.InvariantCulture, $", {shot.Kmh:F1} km/h");
        return new GameEvent(GameEventType.Goal, crossing, 1.0, label, shot?.FigureId, FigureIdentity.TeamOf(scorer));
    }

    private bool Armed(TableSide scorer) => scorer == TableSide.Left ? _leftArmed : _rightArmed;

    /// <summary>How far in front of the goal <paramref name="scorer"/> shoots at the ball is; negative behind its line.</summary>
    private double InFront(double x, TableSide scorer) => scorer == TableSide.Left ? table.Length - x : x;
}
