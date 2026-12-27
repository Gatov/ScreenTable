namespace FitnessGame.Models;

/// <summary>Something she can do every day. All amounts are per minute.</summary>
/// <param name="Calories">Burned at 62 kg; scales with body weight.</param>
/// <param name="Load">How tiring it is, 0..1.</param>
/// <param name="Works">Minutes of training each muscle gets out of one minute.</param>
public record Exercise(string Name, string Emoji, string Description, double Calories, double Load,
    double Strength, double Endurance, double Flexibility, double Mood, params (Muscle Muscle, double Share)[] Works)
{
    public const double MaxMinutes = 120;

    public static readonly Exercise Hike = new("Hike", "🥾", "Endurance, mood, some legs", 5, 0.4, 0, 0.6, 0, 0.15, (Muscle.Legs, 0.35), (Muscle.Glutes, 0.3));

    public static IReadOnlyList<Exercise> All { get; } = new[]
    {
        Hike,
        new("Cardio", "🏃‍♀️", "Burns the most, tires the most", 9, 0.9, 0, 1, 0, 0, (Muscle.Legs, 0.25), (Muscle.Abs, 0.2)),
        new("Yoga", "🧘‍♀️", "Flexibility and mood", 3, 0.15, 0, 0, 1, 0.2, (Muscle.Abs, 0.2), (Muscle.Back, 0.15), (Muscle.Glutes, 0.15)),
        new("Chest", "🏋️‍♀️", "Bench and push-ups, lifts the bust", 5.5, 0.8, 1, 0, 0, 0, (Muscle.Chest, 1), (Muscle.Arms, 0.25)),
        new("Back", "🚣‍♀️", "Rows and pull-ups", 5.5, 0.8, 1, 0, 0, 0, (Muscle.Back, 1), (Muscle.Arms, 0.25)),
        new("Arms", "💪", "Curls and presses", 4.5, 0.7, 0.8, 0, 0, 0, (Muscle.Arms, 1)),
        new("Abs", "🔥", "Planks and crunches, tightens the waist", 4.5, 0.6, 0.4, 0, 0, 0, (Muscle.Abs, 1)),
        new("Legs", "🦵", "Squats and lunges", 6.5, 1, 1, 0.1, 0, 0, (Muscle.Legs, 1), (Muscle.Glutes, 0.4)),
        new("Glutes", "🍑", "Hip thrusts and kickbacks", 5.5, 0.8, 0.7, 0, 0, 0, (Muscle.Glutes, 1), (Muscle.Legs, 0.3)),
    };
}
