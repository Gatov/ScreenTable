using FitnessGame.Models;

namespace FitnessGame.Services;

/// <summary>
/// Picks what the doll is seen doing. Everything in the plan gets its turn, more often the more of it there is.
/// This is only for show: it runs in real time, while the days of the game go by much faster.
/// </summary>
public class Routine
{
    const double MealSeconds = 6.2, ExerciseSeconds = 9, RestSeconds = 3;

    readonly Dictionary<Act, double> _due = new();
    double _left;

    public Act Current { get; private set; } = Act.Rest;

    /// <summary>Shows this at once, for a plan that has just been changed.</summary>
    public void Show(Act act)
    {
        Current = act;
        _left = Seconds(act);
    }

    public void Advance(double seconds, GameEngine engine)
    {
        _left -= seconds;
        // Do not go on with something that was just taken off the plan
        if (_left > 0 && (Current == Act.Rest || Plan(engine).Any(p => p.Act == Current))) return;
        Show(Next(engine));
    }

    Act Next(GameEngine engine)
    {
        var plan = Plan(engine).ToList();
        foreach (var gone in _due.Keys.Except(plan.Select(p => p.Act)).ToList()) _due.Remove(gone);
        // Everyone earns their share each turn; whoever has waited longest goes and pays for it
        foreach (var (act, share) in plan) _due[act] = _due.GetValueOrDefault(act) + share;
        var next = plan.MaxBy(p => _due[p.Act]).Act;
        _due[next] -= 1;
        return next;
    }

    /// <summary>Share of the turns for everything she could do. The shares add up to 1.</summary>
    static IEnumerable<(Act Act, double Share)> Plan(GameEngine engine)
    {
        double servings = engine.Diet.Values.Sum(), minutes = engine.TrainingMinutes;
        double eating = servings > 0 ? 0.35 : 0, training = 0.5 * minutes / (minutes + 30);
        foreach (var (food, amount) in engine.Diet)
            if (amount > 0) yield return (Act.Of(food), eating * amount / servings);
        foreach (var (exercise, amount) in engine.Training)
            if (amount > 0) yield return (Act.Of(exercise), training * amount / minutes);
        yield return (Act.Rest, 1 - eating - training);
    }

    static double Seconds(Act act) => act == Act.Rest ? RestSeconds : act.Move == "eat" ? MealSeconds : ExerciseSeconds;
}
